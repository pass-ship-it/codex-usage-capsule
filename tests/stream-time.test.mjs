import assert from 'node:assert/strict'
import fs from 'node:fs'
import os from 'node:os'
import path from 'node:path'
import test from 'node:test'
import { createScanner, readConversation } from '../backend/session-parser.js'

const id = '11111111-1111-4111-8111-111111111111'
const row = (type, payload) => JSON.stringify({ type, payload }) + '\n'
const event = (type, turn_id, extra) => row('event_msg', { type, turn_id, ...extra })
const item = (type, start, end, turn = 'a', tokens, key = 'm') => event('item_completed', turn, {
  item: { type, id: key }, started_at_ms: start, completed_at_ms: end, content_token_count: tokens
})
const usage = turn_id => row('token_usage_record', {
  turn_id, response_id: turn_id, model: 'gpt-5', usage: { input_tokens: 10, output_tokens: 50 }
})

function fixture(t) {
  const home = fs.mkdtempSync(path.join(os.tmpdir(), 'codex-monitor-timing-'))
  const prior = process.env.CODEX_HOME
  process.env.CODEX_HOME = home
  t.after(() => {
    if (prior == null) delete process.env.CODEX_HOME
    else process.env.CODEX_HOME = prior
    fs.rmSync(home, { recursive: true, force: true })
  })
  fs.mkdirSync(path.join(home, 'sessions'))
  const file = path.join(home, 'sessions', 'rollout-' + id + '.jsonl')
  fs.writeFileSync(file, row('session_meta', { id }) + event('task_started', 'a'))
  return {
    append: (...rows) => fs.appendFileSync(file, rows.join('')),
    read: () => readConversation(id, {}, home),
    scanner: createScanner(home)
  }
}

function timing({ modelMs, toolMs, streamTps, meanTtftMs }) {
  return { modelMs, toolMs, streamTps, meanTtftMs }
}

test('an active turn has no invented duration, stream speed or first token delay', async t => {
  const { read, append } = fixture(t)
  const missing = { modelMs: null, toolMs: null, streamTps: null, meanTtftMs: null }
  const active = await read()
  assert.equal(active.turnCount, 1)
  assert.deepEqual(timing(active), missing)
  append(usage('a'), event('item_started', 'a', { item: { type: 'Reasoning' }, started_at_ms: 1 }),
    item('Reasoning', undefined, 30), item('CommandExecution', 20, 10),
    item('AgentMessage', -1, 100, 'a', 99), item('Unknown', 10, 200))
  assert.deepEqual(timing(await read()), missing)
  append(item('Reasoning', 40, 80, 'a', 10), item('AgentMessage', 70, 150),
    item('AgentMessage', 150, 150, 'a', 8), item('FileChange', 150, 150))
  assert.deepEqual(timing(await read()), { ...missing, modelMs: 110, toolMs: 0 })
})

test('parallel, repeated and out-of-order events merge independently across incremental scans', async t => {
  const { append, read, scanner } = fixture(t)
  const message = item('AgentMessage', 1000, 2000, 'a', 90)
  append(usage('a'), message, message, item('Reasoning', 800, 1200),
    item('CommandExecution', 5000, 6000), item('McpToolCall', 4800, 5800), item('WebSearch', 900, 1300))
  const first = (await scanner.scan()).sessions[0]
  assert.deepEqual(timing(first), { modelMs: 1200, toolMs: 1600, streamTps: 90, meanTtftMs: null })
  append(message, item('DynamicToolCall', 1100, 5000), item('ImageView', 980, 1010),
    item('Extension', 7000, 7050), item('ImageGeneration', 0, 100), item('CollabAgentToolCall', 7000, 7050))
  const next = await scanner.scan()
  assert.equal(next.incrementalFiles, 1)
  const updated = timing(next.sessions[0])
  assert.deepEqual(updated, { modelMs: 1200, toolMs: 5250, streamTps: 90, meanTtftMs: null })
  assert.deepEqual(updated, timing((await scanner.scan()).sessions[0]))
  assert.deepEqual(updated, timing(await read()))
  assert.equal(first.toolMs, 1600)
})

test('stream samples use turn plus message ID, TTFT uses the first valid delay in each completed turn', async t => {
  const { append, read } = fixture(t)
  const start = 1_800_000_000_000
  append(usage('a'), item('AgentMessage', start, start + 1000, 'a', 90),
    event('task_complete', 'a', { started_at_ms: start, completed_at_ms: start + 9000 }),
    event('task_complete', 'a', { time_to_first_token_ms: 500 }),
    event('task_complete', 'a', { time_to_first_token_ms: 1200 }),
    event('task_started', 'b', { started_at_ms: start + 10000 }), usage('b'),
    item('AgentMessage', start + 10000, start + 10500, 'b', 15))
  const active = await read()
  assert.equal(active.turns[0].completedAt, new Date(start + 9000).toISOString())
  assert.equal(active.turns[1].startedAt, new Date(start + 10000).toISOString())
  assert.equal(active.turns[0].ttftMs, 500)
  assert.deepEqual(timing(active), { modelMs: 1500, toolMs: null, streamTps: 70, meanTtftMs: 500 })
  append(event('task_complete', 'b', { time_to_first_token_ms: 0 }),
    event('task_complete', 'c', { time_to_first_token_ms: 100 }),
    event('task_complete', 'd', { time_to_first_token_ms: -1 }),
    event('turn_aborted', 'e', { time_to_first_token_ms: 500 }))
  assert.equal((await read()).meanTtftMs, 200)
})
