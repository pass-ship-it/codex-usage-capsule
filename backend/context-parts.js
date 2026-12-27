'use strict'

// Only count visible, classifiable text. The measured context total remains
// authoritative, including hidden instructions and content we cannot classify.
function estimate(value) {
  if (Array.isArray(value)) return value.reduce((n, part) => n + estimate(part?.text ?? part), 0)
  if (typeof value !== 'string') return 0
  let units = 0
  for (const char of value) {
    const cp = char.codePointAt(0)
    units += cp < 128 ? 0.25 : cp >= 0x2e80 && cp <= 0xd7ff ? 1.15 : 0.65
  }
  return units
}

function createPartsMeter() {
  let base = 0, tools = 0, instructions = 0, messages = 0
  function header(meta) {
    base = estimate(meta.base_instructions?.text)
    if (Array.isArray(meta.dynamic_tools)) tools = estimate(meta.dynamic_tools.map(t => JSON.stringify(t)))
  }
  function item(p) {
    if (p?.type === 'message') {
      if (p.role === 'system' || p.role === 'developer') instructions += estimate(p.content)
      if (p.role === 'user' || p.role === 'assistant') messages += estimate(p.content)
    } else if (p?.type === 'additional_tools' && Array.isArray(p.tools)) {
      tools += estimate(p.tools.map(t => JSON.stringify(t)))
    } else if (['custom_tool_call', 'function_call', 'custom_tool_call_output', 'function_call_output'].includes(p?.type)) {
      messages += estimate(p.arguments ?? p.input ?? p.output)
    }
  }
  function reset(p) {
    instructions = messages = 0
    if (Array.isArray(p?.replacement_history)) {
      tools = 0
      for (const entry of p.replacement_history) item(entry)
    } else {
      tools = 0
      messages = estimate(p?.message)
    }
  }
  return { header, item, reset, get: () => [base + instructions, tools, messages] }
}

function allocateContext(raw, used) {
  const total = raw.reduce((a, b) => a + b, 0)
  const scale = Math.min(1, used / Math.max(1, total))
  let allocated = 0, weight = 0
  const [system, tools, messages] = raw.map(v => {
    weight += v
    const end = Math.min(used, Math.round(weight * scale))
    const tokens = end - allocated
    allocated = end
    return v ? tokens : null
  })
  return { system, tools, messages, other: used - allocated }
}

module.exports = { createPartsMeter, allocateContext }
