import assert from 'node:assert/strict'
import test from 'node:test'
import { conversationStats, conversationStrip } from '../backend/conversation.mjs'
import { offlineConversation, stripMarkup } from '../backend/session-ui.mjs'

const session = { costUsd: 10, usage: { totalTokens: 30 }, turns: [{ costUsd: 9 }] }
const billed = { status: 'settled', matched: 3, total: 3, settledUsd: 2.543 }
const withBill = changes => ({ ...session, relayBilling: { ...billed, ...changes } })

test('relay display uses weekly deductions while retaining an independent JSON estimate', () => {
  const s = withBill({ details: ['private-id'], token: 'private-token' })
  const stats = conversationStats(s)
  assert.equal(stats.estimatedUsd, 10)
  assert.deepEqual(stats.relayBilling, billed)
  const html = offlineConversation(s, { lang: 'zh-CN' })
  assert.match(html, /实扣 \$2\.54/)
  assert.match(html, /已结算请求<span>3\/3/)
  assert.doesNotMatch(html, /private-|\$10\.00|\$9\.00|按模型单价|最近计量轮次/)
  assert.match(conversationStrip(s, { lang: 'en' }).text, /Weekly deduction · Billed \$2\.54/)
  assert.match(conversationStrip(withBill({ settledUsd: 0 })).text, /实扣 \$0\.00/)
  assert.match(conversationStrip(withBill({ settledUsd: .000001 })).svg, /\$&lt;0\.0001/)
  assert.match(conversationStrip({ ...s, costIncomplete: true }).text, /实扣 \$2\.54/)
})

test('partial billing is a subtotal with coverage, never the full conversation cost', () => {
  const s = withBill({ status: 'partial', matched: 2 })
  const { text, svg } = conversationStrip(s)
  assert.match(text, /部分.*\$2\.54.*2\/3/)
  assert.match(svg, />部分<\/text>/)
  assert.doesNotMatch(stripMarkup(s), /实扣|\$10\.00|\$9\.00/)
  assert.match(stripMarkup(s), /仅统计已核实/)
  assert.match(stripMarkup(s, { lang: 'en' }), /Partial \$2\.54 \(2\/3 requests settled\)/)
})

test('pending or unavailable billing cannot fall back to an estimate or stale deduction', () => {
  for (const [status, zh, en] of [['pending', '待结算', 'Pending'], ['unavailable', '不可用', 'N/A']]) {
    const s = withBill({ status, matched: 0 })
    assert.equal(conversationStats(s).relayBilling.settledUsd, null)
    assert.ok(conversationStrip(s).text.includes(zh))
    assert.ok(conversationStrip(s, { lang: 'en' }).text.includes(en))
    assert.doesNotMatch(stripMarkup(s), /实扣|按模型单价|\$[\d<]/)
  }
})

test('contradictory or untrusted relay fields fail closed', () => {
  for (const invalid of [
    { matched: 2 }, { matched: 0, total: 0 }, { matched: 1.5, total: 1.5 },
    { matched: '3' }, { status: '<private>' }, { total: -1 },
    { settledUsd: '2.5' }, { settledUsd: null }, { settledUsd: NaN },
    { settledUsd: Infinity }, { settledUsd: -1 }, { status: 'partial', matched: 0 }
  ]) {
    const s = withBill(invalid)
    const { relayBilling } = conversationStats(s)
    assert.equal(relayBilling.status, 'unavailable')
    assert.equal(relayBilling.settledUsd, null)
    assert.doesNotMatch(stripMarkup(s), /private|实扣|\$[\d<]/)
  }
})

test('without a relay lookup the original estimate stays clearly labeled', () => {
  assert.ok(!('relayBilling' in conversationStats(session)))
  assert.match(conversationStrip(session).text, /本对话累计估算 \$10\.00/)
  assert.match(stripMarkup(session), /按模型单价估算/)
})
