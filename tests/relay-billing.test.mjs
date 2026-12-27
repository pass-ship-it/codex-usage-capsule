import assert from 'node:assert/strict'
import test from 'node:test'
import { relayBilling } from '../backend/relay-billing.js'
import { conversationStats, conversationStrip } from '../backend/conversation.mjs'
import { offlineConversation } from '../backend/session-ui.mjs'

const thread = '00000000-0000-4000-8000-000000000001'
const chat = { id: thread, steps: [{ responseId: 'resp_1' }, { responseId: 'resp_1' },
  { responseId: 'resp_2', prompt: 'private' }] }
const result = { matched: 2, micros: 125000 }

test('relay receives only distinct response identifiers and the selected thread', () => {
  let sent
  const bill = relayBilling(chat, data => { sent = data; return result })
  assert.deepEqual(sent, { thread, ids: ['resp_1', 'resp_2'] })
  assert.deepEqual(bill, { status: 'settled', matched: 2, total: 2, settledUsd: .125 })
  assert.equal(relayBilling(chat, () => ({ ...result, micros: 0 })).settledUsd, 0)
})

test('missing legacy and malformed response IDs cannot yield a complete charge', () => {
  const bill = relayBilling({ ...chat, unidentifiedRequests: 1, steps: [...chat.steps, { responseId: 'x)' }] }, () => result)
  assert.deepEqual(bill, { status: 'partial', matched: 2, total: 4, settledUsd: .125 })
  assert.equal(relayBilling({ id: thread, steps: [] }, assert.fail).status, 'pending')
  assert.equal(relayBilling({ id: thread, steps: [{}] }, assert.fail).status, 'unavailable')
})

test('unreachable or malformed relay never implies free usage or echoes errors', () => {
  for (const invalid of [null, { matched: 0, micros: 0 }, { matched: 3, micros: 1 },
    { matched: 1, micros: -1 }, { matched: 1, micros: .5 }, { matched: 1, micros: 1e20 },
    { ...result, supplement: { matched: 2, total: 1, micros: 0 } }]) {
    const bill = relayBilling(chat, () => invalid)
    assert.equal(bill.status, 'unavailable')
    assert.equal(bill.settledUsd, null)
  }
  assert.deepEqual(relayBilling(chat, () => { throw new Error('sensitive path') }),
    { status: 'unavailable', matched: 0, total: 2, settledUsd: null })
})

test('relay-only deductions are included once, labelled and stripped of identifying fields', () => {
  const supplement = { matched: 2, total: 2, micros: 162329, key: 'secret' }
  const bill = relayBilling(chat, () => ({ ...result, supplement }))
  const s = { ...chat, relayBilling: bill }
  assert.deepEqual(conversationStats(s).relayBilling, { status: 'settled', matched: 4, total: 4,
    settledUsd: .287329, supplement: { matched: 2, total: 2, settledUsd: .162329 } })
  assert.match(conversationStrip(s).text, /实扣 \$0\.29.*含中转补记 \$0\.16/)
  assert.match(offlineConversation(s), /其中中转补记 2\/2/)
  assert.doesNotMatch(offlineConversation(s), /secret|resp_1|private/)
  assert.equal(relayBilling(chat, () => ({ ...result, supplement: { ...supplement, total: 3 } })).status, 'partial')
})
