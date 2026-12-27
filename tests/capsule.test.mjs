import assert from 'node:assert/strict'
import test from 'node:test'
import { EventEmitter, once } from 'node:events'
import { PassThrough } from 'node:stream'
import fs from 'node:fs'
import path from 'node:path'
import os from 'node:os'
import { createCapsule } from '../backend/capsule.js'
import { createServer } from '../server.js'
import { createMemorySettingsStore } from '../backend/settings-store.js'
import { createDemoScanner } from '../backend/demo-fixture.js'
import { createScanner } from '../backend/session-parser.js'

const id = '00000000-0000-4000-8000-000000000001'
const other = '00000000-0000-4000-8000-000000000002'

test('replayed parent header in a newer subagent file cannot replace the open thread', async t => {
  const home = fs.mkdtempSync(path.join(os.tmpdir(), 'monitor-fork-'))
  t.after(() => fs.rmSync(home, { recursive: true, force: true }))
  fs.mkdirSync(path.join(home, 'sessions'))
  const parent = { type: 'session_meta', payload: { id, source: 'vscode', creator_account_id: 'a' } }
  const child = { type: 'session_meta', payload: { id: other, session_id: id, source: { subagent: {} }, creator_account_id: 'b' } }
  function write(owner, headers, total, age) {
    const file = path.join(home, 'sessions', 'rollout-test-' + owner + '.jsonl')
    const row = { type: 'event_msg', payload: { type: 'token_count', info: {
      last_token_usage: { total_tokens: total }, model_context_window: 1000
    } } }
    fs.writeFileSync(file, [...headers, row].map(x => JSON.stringify(x)).join('\n') + '\n')
    fs.utimesSync(file, new Date(), new Date(Date.now() - age))
  }
  write(id, [parent], 250, 3000)
  write(other, [child, parent], 20, 0)
  const { sessions } = await createScanner(home).scan()
  const a = sessions.find(s => s.id === id), b = sessions.find(s => s.id === other)
  assert.equal(a.contextMeasurement.total, 250)
  assert.equal(b.contextMeasurement.total, 20)
  assert.equal(b.source, 'subagent')
  assert.notEqual(a.accountTag, b.accountTag)
})
function fake() {
  const children = []
  const capsule = createCapsule({ supported: true, exists: () => true,
    launch(exe, args, options) {
      assert.match(exe, /UsageCapsule\.exe$/)
      assert.equal(options.windowsHide, true)
      const proc = Object.assign(new EventEmitter(), { args, stdin: new PassThrough(), stdout: new PassThrough() })
      children.push(proc)
      return proc
    }
  })
  return { capsule, children }
}

test('capsule pipe accepts only known states and valid IDs, serializes rapid restarts', () => {
  const { capsule, children } = fake()
  capsule.configure(true, 45321)
  capsule.configure(true)
  assert.equal(children.length, 1)
  const [first] = children
  assert.deepEqual(first.args, ['--monitor', '45321'])
  first.stdout.write('ready ' + id.slice(0, 6))
  assert.equal(capsule.status().sessionId, null)
  first.stdout.write(id.slice(6) + '\r\nready invalid\nready unexpected data\n')
  assert.equal(capsule.status().sessionId, id)
  first.stdout.write('unmatched \n')
  assert.equal(capsule.status().sessionId, null)
  capsule.configure(false)
  assert.equal(first.stdin.writableEnded, true)
  capsule.configure(true)
  first.stdout.write('ready ' + other + '\n')
  assert.equal(capsule.status().sessionId, null)
  first.emit('close', 0)
  assert.equal(children.length, 2)
  children[1].emit('close', 4)
  assert.equal(capsule.status().state, 'error')
  assert.equal(createCapsule({ supported: false }).status().state, 'unsupported')
  assert.equal(createCapsule({ supported: true, exists: () => false }).status().state, 'missing')
})

test('overlay participates in overview ETag, honors settings, refuses web origins and stops with server', async t => {
  const { capsule, children } = fake()
  const store = createMemorySettingsStore({ capsuleEnabled: true })
  const server = createServer({ demo: false, scanner: createDemoScanner(), store, capsule })
  server.listen(0, '127.0.0.1')
  await once(server, 'listening')
  t.after(() => { if (server.listening) server.close() })
  const url = 'http://127.0.0.1:' + server.address().port + '/api/'
  const [first] = children
  assert.equal(first.args[1], String(server.address().port))
  const settings = value => fetch(url + 'settings', { method: 'POST', body: JSON.stringify({ capsuleEnabled: value }) })
  first.stdout.write('ready ' + id + '\n')
  const r = await fetch(url + 'overview')
  assert.equal((await r.json()).capsule.sessionId, id)
  const etag = r.headers.get('etag')
  first.stdout.write('background ' + other + '\n')
  const next = await fetch(url + 'overview', { headers: { 'If-None-Match': etag } })
  assert.equal(next.status, 200)
  assert.equal((await next.json()).capsule.sessionId, other)
  assert.equal((await fetch(url + 'capsule', { headers: { Origin: 'https://example.com' } })).status, 403)
  assert.equal((await (await settings('false')).json()).capsuleEnabled, true)
  await settings(false)
  assert.equal(first.stdin.writableEnded, true)
  assert.equal((await (await fetch(url + 'capsule')).json()).sessionId, null)
  first.emit('close', 0)
  await settings(true)
  const closed = once(server, 'close')
  server.close()
  await closed
  assert.equal(children[1].stdin.writableEnded, true)
  children[1].emit('close', 0)
})

test('demo cannot launch the native reader or access its selected thread', async t => {
  const { capsule, children } = fake()
  const server = createServer({ demo: true, capsule })
  server.listen(0, '127.0.0.1')
  await once(server, 'listening')
  t.after(() => server.close())
  const url = 'http://127.0.0.1:' + server.address().port + '/api/'
  await fetch(url + 'settings', { method: 'POST', body: '{"capsuleEnabled":true}' })
  assert.equal(await (await fetch(url + 'capsule')).json(), null)
  assert.equal(children.length, 0)
})

test('recent request is separate from billing, and stale readings stay hidden across changes', async t => {
  const home = fs.mkdtempSync(path.join(os.tmpdir(), 'monitor-meter-'))
  t.after(() => fs.rmSync(home, { recursive: true, force: true }))
  fs.mkdirSync(path.join(home, 'sessions'))
  const file = path.join(home, 'sessions', 'rollout-test-' + id + '.jsonl')
  const scanner = createScanner(home)
  function row(type, payload) {
    fs.appendFileSync(file, JSON.stringify({ timestamp: new Date().toISOString(), type, payload }) + '\n')
  }
  const turn = (turn_id, model) => row('turn_context', { turn_id, model })
  const usage = (used, cumulative) => row('event_msg', { type: 'token_count', info: {
    last_token_usage: { input_tokens: used - 10, output_tokens: 10, total_tokens: used },
    total_token_usage: { total_tokens: cumulative }, model_context_window: 1000
  } })
  const read = async () => (await scanner.scan()).sessions[0].contextMeasurement
  row('session_meta', { id, source: 'vscode' })
  turn('a', 'gpt-6')
  usage(310, 2030)
  const s = (await scanner.scan()).sessions[0]
  assert.equal(s.lastInputTokens, 300)
  assert.equal(s.contextMeasurement.usedPercent, 31)
  assert.equal(s.contextMeasurement.freeTokens, 690)
  assert.equal(s.contextMeasurement.segments.reduce((n, p) => n + p.tokens, 0), 310)
  assert.equal(s.usage.totalTokens, 2030)
  row('compacted', {})
  usage(310, 2030)
  assert.equal((await read()).pending, true)
  usage(90, 2120)
  row('event_msg', { type: 'context_compacted' })
  assert.equal((await read()).total, 90)
  turn('b', 'gpt-6.3-astra')
  usage(90, 2120)
  assert.equal((await read()).pending, true)
  usage(150, 2270)
  assert.equal((await read()).total, 150)
  row('event_msg', { type: 'thread_rolled_back' })
  usage(150, 2270)
  assert.equal((await read()).pending, true)
})
