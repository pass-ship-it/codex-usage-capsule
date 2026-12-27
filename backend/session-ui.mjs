import { conversationStats, conversationStrip, relayDisplay } from './conversation.mjs'
import { fmtUsd } from './format.mjs'

const esc = value => String(value).replaceAll('&', '&amp;').replaceAll('<', '&lt;').replaceAll('"', '&quot;')
const dash = '—'
const exact = n => Number.isFinite(n) ? n.toLocaleString('en-US') : dash
const tok = n => Number.isFinite(n) ? exact(n) + ' tok' : dash
const compact = n => !Number.isFinite(n) ? dash : n < 1000 ? exact(n) :
  n >= 1e6 ? +(n / 1e6).toFixed(2) + 'M' : +(n / 1000).toFixed(1) + 'K'
const colors = ['#adb1b8', '#b59aff', '#609dff', '#757b86']
const icons = [
  '<path d="M2 12a6 6 0 1 1 10 0M7 8l3-3"/><circle cx="7" cy="8" r=".7"/>',
  '<ellipse cx="7" cy="3" rx="5.6" ry="2.3"/><path d="M1.4 3v8a5.6 2.3 0 0 0 11.2 0V3M1.4 7a5.6 2.3 0 0 0 11.2 0"/>',
  '<circle cx="7" cy="7" r="6"/><path d="M7 3v8m2-6H6.4a1 1 0 0 0 0 2h1.2a1 1 0 0 1 0 2H5"/>',
  '<circle cx="7" cy="7" r="5.5"/><path d="M7 1.5V7h5.5"/>'
]

// No session names, identifiers, log strings or user prompts in the offline view.
function cards(session, en) {
  const t = (zh, english) => en ? english : zh
  const a = conversationStats(session), u = session.usage || {}
  const secs = ms => Number.isFinite(ms) ? (ms / 1000).toFixed(1) + t('秒', ' s') : dash
  const duration = ms => {
    if (!Number.isFinite(ms) || ms < 60000) return secs(ms)
    const seconds = Math.floor(ms / 1000)
    return Math.floor(seconds / 60) + t('分', 'm ') + seconds % 60 + t('秒', 's')
  }
  const hit = u.inputTokens ? +(u.cachedInputTokens / u.inputTokens * 100).toFixed(1) + '%' : dash
  const ctx = session.contextMeasurement
  const parts = ctx?.estimatedParts
  const pct = a.contextPercent == null ? dash : a.contextPercent + '%'
  const head = (i, label, value) =>
    `<span class="us-head"><svg viewBox="0 0 14 14" width="14" height="14" fill="none" stroke="currentColor" stroke-width="1.1" aria-hidden="true">${icons[i]}</svg>${esc(label)}<b>${esc(value)}</b></span>`
  const row = (label, value, prefix = '') =>
    `<span class="us-row">${prefix}${esc(label)}<span>${esc(value)}</span></span>`
  const names = [t('系统提示词', 'System prompts'), t('工具定义', 'Tool definitions'), t('对话消息', 'Messages'), t('其他', 'Other')]
  const values = [parts?.system, parts?.tools, parts?.messages, parts?.other]
  const meter = values.map((v, i) => v > 0 && ctx?.capacity > 0 ?
    `<i style="width:${Math.min(100, v * 100 / ctx.capacity)}%;background:${colors[i]}"></i>` : '').join('')
  const legend = values.map((v, i) => row(names[i], v == null ? dash : (v ? '~' : '') + compact(v),
    `<i style="background:${colors[i]}"></i>`)).join('')
  const rate = a.estimatedUsd == null ? t('缺少用量或模型定价', 'Usage or rates unavailable') :
    t('按模型单价估算 · 非实际账单', 'Model-rate estimate · not billed')
  function costCard() {
    if (!a.relayBilling) {
      return head(2, t('本会话', 'This chat'), fmtUsd(a.estimatedUsd)) +
        row(compact(u.totalTokens) + ' tok', t('缓存命中 ', 'Cache hit ') + hit) +
        row(t('最近计量轮次', 'Last metered turn'), fmtUsd(session.costIncomplete ? null : session.turns?.at(-1)?.costUsd)) +
        `<span class="us-rate">${rate}</span>`
    }
    const { label, money, coverage } = relayDisplay(a.relayBilling, en)
    const extra = a.relayBilling.supplement
    const note = {
      settled: t('本对话已从中转周额度扣减的金额', 'Deducted from the weekly quota for this chat.'),
      partial: t('仅统计已核实的扣减，其他请求尚未核实。', 'Only verified deductions are included.'),
      pending: t('等待中转站结算本对话的请求。', 'Waiting for the relay to settle these requests.'),
      unavailable: t('暂时无法核实本对话的周额度扣减。', 'Weekly quota deductions could not be verified.')
    }[a.relayBilling.status]
    return head(2, label, money) +
      (coverage ? row(t('已结算请求', 'Settled requests'), coverage) : '') +
      (extra ? row(t('其中中转补记', 'Includes relay-only') + ' ' + extra.matched + '/' + extra.total,
        fmtUsd(extra.settledUsd)) : '') +
      `<span class="${a.relayBilling.status === 'settled' ? 'us-rate' : 'us-note'}">${note}</span>`
  }
  return [
    head(0, t('会话统计', 'Session'), a.turns + t(' 轮 ', ' turns ') + (a.steps ?? dash) + t(' 步', ' steps')) +
      row(t('模型用时', 'Model time'), duration(session.modelMs)) +
      row(t('工具调用用时', 'Tool time'), duration(session.toolMs)) +
      row(t('首 Token 平均（TTFT）', 'Mean TTFT'), secs(session.meanTtftMs)) +
      row(t('输出速度（TPS）', 'Reply speed'), a.tokPerSecond == null ? dash : a.tokPerSecond + ' tok/s'),
    head(1, t('Token 用量', 'Tokens'), tok(u.totalTokens)) +
      row(t('缓存命中', 'Cache hit'), hit) +
      row(t('未缓存输入', 'Uncached input'), tok(u.inputTokens >= u.cachedInputTokens ? u.inputTokens - u.cachedInputTokens : null)) +
      row(t('缓存读取', 'Cache reads'), tok(u.cachedInputTokens)) +
      row(t('输出', 'Output'), tok(u.outputTokens)),
    costCard(),
    head(3, t('上下文已用 ', 'Context ') + pct, ctx?.capacity ? compact(ctx.total) + ' / ' + compact(ctx.capacity) : dash) +
      `<span class="us-meter">${meter}</span>` + (parts ? legend :
        row(t('分项估算', 'Breakdown'), t('等待读数', 'Pending')))
  ]
}

const css = `
:host{display:block;font:12px/1.5 "Segoe UI","Microsoft YaHei UI",sans-serif;font-variant-numeric:tabular-nums}
*{box-sizing:border-box}
.us-box{container-type:inline-size;position:relative;background:var(--bar);color:var(--ink);box-shadow:inset 0 1px var(--line),inset 0 -1px var(--line)}
.us-wide,.us-thin{display:block;position:relative;margin:auto;max-width:100%}
.us-thin{display:none}
@container(max-width:570px){.us-wide{display:none}.us-thin{display:block}}
.us-bar{display:block;width:100%;height:auto}
button{position:absolute;appearance:none;border:0;background:none;border-radius:5px;padding:0;cursor:pointer}
button:hover,button:focus-visible,button[aria-expanded=true]{background:var(--hover)}
button:focus-visible{outline:1px solid #639bff}
.us-pop{position:absolute;z-index:5;display:flex;flex-direction:column;gap:6px;top:calc(100% + 6px);width:min(293px,calc(100% - 8px));padding:13px 15px 14px;border-radius:13px;border:1px solid var(--line);background:var(--paper);box-shadow:0 6px 24px #0003;text-align:left;font-size:12px;line-height:18px}
.us-pop[hidden]{display:none}
.us-head,.us-row{display:flex;align-items:center;gap:6px;white-space:nowrap}
.us-head{font-weight:600;padding-bottom:8px;margin-bottom:2px;border-bottom:1px solid var(--line)}
.us-head b,.us-row span{margin-left:auto;color:var(--ink);font-variant-numeric:tabular-nums}
.us-head b{font-weight:650}.us-row{color:var(--sub)}
.us-note{color:var(--sub);font-size:11px}
.us-rate{color:var(--green);border:1px solid #3abd8733;background:#35ad7c14;border-radius:6px;padding:5px 7px;font-size:11px;margin-top:3px}
.us-rate:before{content:"";display:inline-block;width:5px;height:5px;border-radius:50%;background:currentColor;margin-right:6px;vertical-align:2px}
.us-row i{width:8px;height:8px;border-radius:2px}.us-meter{display:flex;width:100%;background:var(--line);height:5px;border-radius:3px;overflow:hidden;margin:2px 0 7px}
.us-meter i+i{border-left:1px solid var(--paper)}
`

export function stripMarkup(session, { lang = 'zh-CN', dark = true } = {}) {
  const en = lang === 'en'
  const panels = cards(session, en)
  const labels = en ? ['Session', 'Token usage', 'Chat cost in USD', 'Context'] : ['会话统计', 'Token 用量', '本会话美元费用', '上下文构成']
  const palette = dark
    ? '--bar:#151517;--paper:#292a2f;--line:#ffffff20;--ink:#eff0f2;--sub:#bcbfc6;--green:#67e2a2;--hover:#ffffff0c'
    : '--bar:#fafafb;--paper:#fff;--line:#1011161e;--ink:#20242d;--sub:#58616c;--green:#0f7748;--hover:#171a2110'
  function layout(narrow) {
    const { svg, width, height, areas } = conversationStrip(session, { lang, dark, narrow })
    const buttons = areas.map(([x, y, w], i) => {
      const key = (narrow ? 'n' : 'w') + i
      const left = 100 * (x - 8) / width, center = 100 * (x + w / 2) / width
      const position = `left:${left}%;width:${100 * (w + 16) / width}%;top:${100 * (y - 13) / height}%;height:${2600 / height}%`
      return `<button style="${position}" aria-label="${labels[i]}" aria-expanded="false" aria-controls="${key}"></button><span hidden class="us-pop" id="${key}" role="tooltip" style="left:clamp(4px,calc(${center}% - 146px),max(4px,100% - 297px))">${panels[i]}</span>`
    }).join('')
    return `<div class="${narrow ? 'us-thin' : 'us-wide'}" style="width:${width}px">${svg.replace('<svg ', '<svg class="us-bar" ')}${buttons}</div>`
  }
  return `<style>${css}</style><div class="us-box" style="${palette}">${layout(false)}${layout(true)}</div>`
}

// Same interactions in the dashboard and in an offline snapshot. No timers
// poll for data, and no document handlers survive a component unmount.
export function bindStrip(root) {
  let pinned, active, timer
  const controller = new AbortController()
  const listen = (el, event, f) => el.addEventListener(event, f, { signal: controller.signal })
  function show(button) {
    clearTimeout(timer)
    active = button
    for (const b of root.querySelectorAll('button')) {
      b.setAttribute('aria-expanded', String(b === button))
      b.nextElementSibling.hidden = b !== button
    }
  }
  function close() { pinned = null; show(null) }
  function leave() { if (!pinned) timer = setTimeout(close, 150) }
  for (const b of root.querySelectorAll('button')) {
    listen(b, 'pointerenter', () => { if (!pinned) show(b) })
    listen(b, 'focus', () => { if (!pinned) show(b) })
    listen(b, 'click', () => { if (pinned === b) close(); else { pinned = b; show(b) } })
    listen(b, 'pointerleave', leave)
    listen(b, 'blur', leave)
    listen(b.nextElementSibling, 'pointerenter', () => clearTimeout(timer))
    listen(b.nextElementSibling, 'pointerleave', leave)
  }
  listen(document, 'pointerdown', e => { if (active && !e.composedPath().includes(root)) close() })
  listen(document, 'keydown', e => { if (e.key === 'Escape' && active) close() })
  listen(window, 'resize', close)
  return () => { clearTimeout(timer); controller.abort() }
}

export function offlineConversation(session, options = {}) {
  const title = options.lang === 'en' ? 'Chat usage · Snapshot' : '本对话用量 · 快照'
  const when = new Date().toLocaleString(options.lang === 'en' ? 'en-US' : 'zh-CN', { hour12: false })
  const help = options.lang === 'en' ? 'Hover for details · Click to pin' : '悬停查看详情 · 点击固定'
  return `<!doctype html><html lang="${options.lang === 'en' ? 'en' : 'zh-CN'}"><meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1"><meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; base-uri 'none'; form-action 'none'">
<title>${title}</title><style>body{margin:0;background:${options.dark ? '#101012' : '#f3f4f6'};color:${options.dark ? '#d8d8dd' : '#24262b'};font:13px/1.5 "Segoe UI",sans-serif}main{max-width:610px;margin:clamp(24px,18vh,140px) auto 0;padding:0 8px 215px}header{display:flex;align-items:center;justify-content:space-between;gap:6px;flex-wrap:wrap;padding:0 4px 9px}small{color:${options.dark ? '#a5a7af' : '#5e6066'}}</style>
<main><header><b>${title}</b><small>${esc(when)} · ${help}</small></header><div id="strip"><template>${stripMarkup(session,options)}</template></div></main>
<script>const host=document.getElementById('strip'), root=host.attachShadow({mode:'open'});root.append(host.querySelector('template').content);(${bindStrip.toString()})(root)</script></html>`
}
