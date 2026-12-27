import assert from 'node:assert/strict'
import { execFileSync } from 'node:child_process'
import { mkdtempSync, mkdirSync, writeFileSync, rmSync } from 'node:fs'
import os from 'node:os'
import path from 'node:path'
import test from 'node:test'
import { readConversation } from '../backend/session-parser.js'
import { conversationStrip, conversationStats } from '../backend/conversation.mjs'
import { offlineConversation } from '../backend/session-ui.mjs'
import { createMemorySettingsStore } from '../backend/settings-store.js'

const id = '00000000-0000-4000-8000-000000000001'
const second = '00000000-0000-4000-8000-000000000002'
function fixture(t) {
  const home = mkdtempSync(path.join(os.tmpdir(), 'usd-chat-'))
  t.after(() => rmSync(home, { recursive: true, force: true }))
  mkdirSync(path.join(home, 'sessions'))
  mkdirSync(path.join(home, 'usage-monitor'))
  writeFileSync(path.join(home, 'usage-monitor/settings.json'), '{"currency":"CNY","exchangeRate":88}')
  const line = (type, payload) => JSON.stringify({ type, payload })
  function put(owner, model, filename = owner) {
    const usage = { input_tokens: 100000, cached_input_tokens: 50000, cache_write_input_tokens: 10000,
      output_tokens: 2000, reasoning_output_tokens: 1000, total_tokens: 102000 }
    const step = line('token_usage_record', { turn_id: 't', response_id: 'repeat', model, usage })
    writeFileSync(path.join(home, 'sessions', 'rollout-test-' + filename + '.jsonl'), [
      line('session_meta', { id: owner, base_instructions: { text: 'private hidden data' } }),
      line('turn_context', { turn_id: 't', model }),
      line('response_item', { type: 'additional_tools', tools: [{ name: 'secret-tool' }] }),
      line('response_item', { type: 'message', role: 'user', content: 'not-to-be-exported' }),
      step, step, line('event_msg', { type: 'token_count', info: {
        last_token_usage: usage, total_token_usage: usage, model_context_window: 204000 } })
    ].join('\n') + '\n')
  }
  put(id, 'gpt-6.3-astra')
  put(second, 'unlisted-model')
  return { home, put }
}

test('single-thread USD uses per-request cache read/write prices and ignores duplicate snapshots', async t => {
  const { home } = fixture(t)
  const s = await readConversation(id, {}, home)
  const stats = conversationStats(s)
  assert.equal(stats.estimatedUsd, .52)
  assert.equal(stats.steps, 1)
  assert.equal(stats.cachePercent, 50)
  assert.equal(stats.contextPercent, 50)
  const parts = s.contextMeasurement.estimatedParts
  assert.ok(parts.system && parts.tools && parts.messages)
  assert.equal(Object.values(parts).reduce((a, b) => a + b, 0), 102000)
  assert.match(conversationStrip(s).text, /\$0\.52/)
  const tiny = conversationStrip({ ...s, costUsd: .0000001 }).svg
  assert.ok(tiny.includes('&lt;0.0001'))
  assert.equal(conversationStats(await readConversation(second, {}, home)).estimatedUsd, null)
})

test('offline output contains only aggregate values, no local paths or chat data', t => {
  const { home } = fixture(t)
  const run = (...flags) => execFileSync(process.execPath, [path.resolve(import.meta.dirname, '../bin/codex-usage-monitor.js'),
    'conversation', '--lang', 'zh-CN', ...flags], { encoding: 'utf8', env: { ...process.env,
    CODEX_HOME: home, CODEX_THREAD_ID: id, USAGE_PORT: 'invalid', CODEX_USAGE_MONITOR_DEMO: '0' } })
  const html = run('--html')
  for (const term of ['会话统计', 'Token 用量', '本会话', '上下文已用', '$0.52']) assert.ok(html.includes(term))
  for (const term of ['private hidden data', 'secret-tool', 'not-to-be-exported', id, home, '¥', 'fetch(', '127.0.0.1']) assert.ok(!html.includes(term))
  assert.equal(JSON.parse(run('--thread', second, '--json')).estimatedUsd, null)
  const defaults = execFileSync(process.execPath, [path.resolve(import.meta.dirname, '../bin/codex-usage-monitor.js'),
    '--json'], { encoding: 'utf8', env: { ...process.env, CODEX_HOME: home, CODEX_THREAD_ID: id, USAGE_PORT: 'invalid' } })
  assert.equal(JSON.parse(defaults).estimatedUsd, .52)
  assert.equal(createMemorySettingsStore().get().capsuleEnabled, false)
})

test('offline mode does not silently select a different thread or report empty data as free', async t => {
  const { home, put } = fixture(t)
  await assert.rejects(readConversation('../bad', {}, home), /UUID/)
  put(second, 'gpt-6.3-astra', id)
  await assert.rejects(readConversation(id, {}, home), /owner mismatch/)
  const empty = { turns: [], usage: { totalTokens: 0 }, costUsd: 0 }
  assert.equal(conversationStats(empty).estimatedUsd, null)
  assert.doesNotMatch(offlineConversation(empty, { lang: 'en' }), /\$0\.00/)
})
