import assert from 'node:assert/strict'
import test from 'node:test'
import { selectMonitorSession } from '../src/utils/sessionSelection.js'

const streaming = { id: 'a', source: 'vscode', isActive: true, name: 'Chat' }
const reading = { id: 'b', source: 'vscode', isActive: false, name: 'Chat' }
const cli = { id: 'c', source: 'cli', isActive: false }
const overview = {
  sessions: [streaming, reading, cli],
  settings: { capsuleEnabled: true },
  capsule: { available: true, enabled: true, state: 'ready', sessionId: reading.id }
}

test('automatic selection follows the foreground ID even while another thread streams', () => {
  assert.deepEqual(selectMonitorSession(overview), { session: reading, auto: reading, followForeground: true })
  const switched = { ...overview, capsule: { ...overview.capsule, sessionId: streaming.id } }
  assert.deepEqual(selectMonitorSession(switched), { session: streaming, auto: streaming, followForeground: true })
  const narrow = { ...overview, capsule: { ...overview.capsule, state: 'narrow' } }
  assert.equal(selectMonitorSession(narrow).session, reading)
  assert.equal(selectMonitorSession({ ...overview, capsule: { ...overview.capsule, state: 'background' } }).session, reading)
})

test('manual pins take precedence until released or removed from the index', () => {
  assert.deepEqual(selectMonitorSession(overview, cli.id), { session: cli, auto: reading, followForeground: true })
  assert.equal(selectMonitorSession(overview, '').session, reading)
  assert.equal(selectMonitorSession(overview, 'removed').session, reading)
})

test('disabled, stale, ambiguous or missing matches cannot mark an active thread as foreground', () => {
  const fallback = { session: streaming, auto: streaming, followForeground: false }
  const states = ['waiting', 'unmatched', 'starting', 'disabled', 'stopped', 'error', 'missing', 'unsupported']
  for (const patch of [...states.map(state => ({ state })),
    { sessionId: null }, { sessionId: 'unindexed' }, { available: false }, { enabled: false }]) {
    const snapshot = { ...overview, capsule: { ...overview.capsule, ...patch } }
    assert.deepEqual(selectMonitorSession(snapshot), fallback)
  }
  assert.deepEqual(selectMonitorSession(overview, '', false), fallback)
})

test('without a capsule, retain desktop preference, CLI fallback and the empty state', () => {
  assert.equal(selectMonitorSession({ sessions: [cli, reading] }).session, reading)
  assert.equal(selectMonitorSession({ sessions: [cli] }).session, cli)
  assert.deepEqual(selectMonitorSession(null), { session: undefined, auto: undefined, followForeground: false })
})
