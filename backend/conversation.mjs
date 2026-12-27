import { conversationUsd, fmtUsd, hitRate } from './format.mjs'

const dash = '—'
const count = n => Number.isSafeInteger(n) && n >= 0 ? String(n) : dash
const compact = new Intl.NumberFormat('en-US', { notation: 'compact', maximumFractionDigits: 1 })

// Only the aggregate is safe to export. A missing or inconsistent settlement
// must never turn into a zero charge or a model-price estimate.
function relaySummary({ status, settledUsd, matched, total, supplement }) {
  const countsOk = Number.isSafeInteger(total) && Number.isSafeInteger(matched) &&
    matched >= 0 && matched <= total
  const amountOk = Number.isFinite(settledUsd) && settledUsd >= 0
  if (countsOk && matched > 0 && amountOk &&
      (status === 'settled' && matched === total || status === 'partial' && matched < total)) {
    const safe = { status, settledUsd, matched, total }
    if (supplement) {
      const { matched: m, total: n, settledUsd: usd } = supplement
      if (Number.isSafeInteger(m) && Number.isSafeInteger(n) && m >= 0 && m <= n && n > 0 &&
          n <= total && m <= matched && n - m <= total - matched &&
          (m === 0 ? usd === null : Number.isFinite(usd) && usd >= 0 && usd <= settledUsd)) {
        safe.supplement = { matched: m, total: n, settledUsd: usd }
      }
    }
    return safe
  }
  return {
    status: countsOk && !matched && status === 'pending' ? 'pending' : 'unavailable',
    settledUsd: null, matched: 0, total: countsOk ? total : 0
  }
}

export function conversationStats(s) {
  const tokens = s.usage?.totalTokens
  const percent = s.contextMeasurement?.usedPercent
  return {
    turns: s.turnCount ?? s.turns?.length ?? 0,
    steps: s.requestCount ?? (s.steps?.length || null),
    tokPerSecond: Number.isFinite(s.streamTps) ? Math.round(s.streamTps) : null,
    tokens: Number.isSafeInteger(tokens) ? tokens : null,
    cachePercent: s.usage?.inputTokens > 0 ? Math.round(hitRate(s.usage)) : null,
    estimatedUsd: conversationUsd(s),
    ...(s.relayBilling == null ? {} : { relayBilling: relaySummary(s.relayBilling) }),
    contextPercent: Number.isFinite(percent) ? Math.max(0, Math.min(100, Math.round(percent))) : null
  }
}

export function relayDisplay({ status, settledUsd, matched, total, supplement }, en) {
  const badge = {
    settled: en ? 'Billed' : '实扣',
    partial: en ? 'Partial' : '部分',
    pending: en ? 'Pending' : '待结算',
    unavailable: en ? 'N/A' : '不可用'
  }[status]
  const money = fmtUsd(settledUsd)
  const coverage = total && status !== 'unavailable' ? `${matched}/${total}` : null
  const label = en ? 'Weekly deduction · ' + badge :
    (status === 'settled' ? '中转周额度实扣' : '周额度扣减 · ' + badge)
  const costLabel = label + (settledUsd == null ? '' : ' ' + money) +
    (coverage ? ' (' + coverage + (en ? ' requests settled)' : ' 笔已结算)') : '') +
    (supplement?.matched ? (en ? ' incl. relay-only ' : ' 含中转补记 ') + fmtUsd(supplement.settledUsd) : '')
  return { money, badge, coverage, label, costLabel }
}

// Render only validated numbers and constant labels. Never include thread IDs, paths,
// message text or account information in a shared status image.
export function conversationStrip(s, { lang = 'zh-CN', dark = true, narrow = false } = {}) {
  const en = lang === 'en'
  const stats = conversationStats(s)
  const { turns, steps, tokPerSecond, tokens, cachePercent, estimatedUsd, contextPercent } = stats
  const pct = n => n == null ? dash : count(n) + '%'
  const rounds = en ? count(turns) + (turns === 1 ? ' turn' : ' turns') + ' ' + count(steps) + ' steps'
    : count(turns) + ' 轮 ' + count(steps) + ' 步'
  const timing = rounds + ' · ' + count(tokPerSecond) + ' tok/s'
  const volume = (tokens == null ? dash : compact.format(tokens)) + ' tok · ' +
    (en ? 'Cache ' : '缓存命中 ') + pct(cachePercent)
  const { money, badge, costLabel } = stats.relayBilling ? relayDisplay(stats.relayBilling, en) : {
    money: fmtUsd(estimatedUsd),
    badge: estimatedUsd == null ? (en ? 'N/A' : '缺价') : (en ? 'Est.' : '估算'),
    costLabel: estimatedUsd == null ? (en ? 'Cost unavailable' : '用量或定价不完整') :
      (en ? 'Estimated conversation cost ' : '本对话累计估算 ') + fmtUsd(estimatedUsd)
  }
  const context = (en ? 'Context ' : '上下文 ') + pct(contextPercent)
  const text = [timing, volume, costLabel, context].join('  ·  ')
  const fg = dark ? '#bbc0c7' : '#515862'
  const ink = dark ? '#f0f2f4' : '#191e24'
  const stroke = dark ? '#a7adb5' : '#606976'
  const bg = dark ? '#151517' : '#fafafb'
  const line = dark ? '#343439' : '#e2e4e7'
  const incomplete = stats.relayBilling && stats.relayBilling.status !== 'settled'
  const badgeInk = incomplete ? (dark ? '#f4c27a' : '#855014') : (dark ? '#64dda0' : '#126642')
  const badgeBg = incomplete ? (dark ? '#3c3020' : '#fff1d9') : (dark ? '#143328' : '#dcf5e7')
  const escape = value => value.replaceAll('&', '&amp;').replaceAll('<', '&lt;').replaceAll('"', '&quot;')
  const label = (x, value, color = fg, weight = 400) =>
    `<text x="${x}" y="4.2" fill="${color}" font-weight="${weight}">${escape(value)}</text>`
  const icon = path => `<g fill="none" stroke="${stroke}" stroke-width="1.15" stroke-linecap="round" stroke-linejoin="round">${path}</g>`
  const gauge = icon('<path d="M2 4a6 6 0 1 1 10 0M7 0l3-3"/><circle cx="7" cy="0" r=".7"/>')
  const db = icon('<ellipse cx="7" cy="-4.1" rx="5.6" ry="2.3"/><path d="M1.4-4v8a5.6 2.3 0 0 0 11.2 0v-8M1.4 0a5.6 2.3 0 0 0 11.2 0"/>')
  const ring = `<circle cx="7" r="5.7" stroke="${dark ? '#43464c' : '#d6dae0'}" stroke-width="2" fill="none"/>` +
    `<circle cx="7" r="5.7" stroke="${contextPercent >= 90 ? '#e59547' : stroke}" stroke-width="2" fill="none" pathLength="100" transform="rotate(-90 7 0)" stroke-dasharray="${contextPercent ?? 0} 100"/>`
  const widthOf = value => Math.ceil(Array.from(value).reduce((n, c) =>
    n + (c.charCodeAt(0) > 255 ? 12 : ' .·,'.includes(c) ? 3.6 : /[%MW]/.test(c) ? 10.6 : 6.9), 0))
  const badgeWidth = Math.max(39, 18 + Math.ceil(widthOf(badge) * .875))
  const w1 = widthOf(timing) + 20, w2 = widthOf(volume) + 20, w3 = widthOf(money) + 9 + badgeWidth, w4 = 53
  const gap = 20, pad = 15
  const width = 2 * pad + (narrow ? Math.max(w1 + w3, w2 + w4) + gap : w1 + w2 + w3 + w4 + 3 * gap)
  const height = narrow ? 60 : 34
  const y = narrow ? 17 : height / 2
  const group = (x, top, content) => `<g transform="translate(${x} ${top})">${content}</g>`
  const chip = `<rect x="0" y="-8" width="${badgeWidth}" height="16" rx="5" fill="${badgeBg}"/><circle cx="7" r="2" fill="${badgeInk}"/><text x="13" y="3.7" fill="${badgeInk}" font-size="10.5" font-weight="600">${badge}</text>`
  const svg = `<svg xmlns="http://www.w3.org/2000/svg" width="${width}" height="${height}" viewBox="0 0 ${width} ${height}" role="img" aria-label="${escape(text)}"><title>${escape(text)}</title>
<rect width="100%" height="100%" fill="${bg}"/><path d="M0 .5H${width}M0 ${height - .5}H${width}" stroke="${line}"/>
<g font-family="Segoe UI, Microsoft YaHei UI, sans-serif" font-size="12" style="font-variant-numeric:tabular-nums">
${group(pad, y, gauge + label(20, timing))}
${group(narrow ? pad : pad + w1 + gap, narrow ? 43 : y, db + label(20, volume))}
${group(narrow ? width - pad - w3 : pad + w1 + w2 + 2 * gap, y, label(0, money, ink, 600) + group(widthOf(money) + 8, 0, chip))}
${group(width - pad - w4, narrow ? 43 : y, ring + label(21, pct(contextPercent)))}
</g></svg>`
  const areas = [
    [pad, y, w1],
    [narrow ? pad : pad + w1 + gap, narrow ? 43 : y, w2],
    [narrow ? width - pad - w3 : pad + w1 + w2 + 2 * gap, y, w3],
    [width - pad - w4, narrow ? 43 : y, w4]
  ]
  return { text, svg, width, height, areas }
}
