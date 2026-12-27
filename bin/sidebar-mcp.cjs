#!/usr/bin/env node
'use strict'
// Codex launches this local stdio server. Do not start a watcher or scan logs on discovery.
const fs = require('node:fs')
const path = require('node:path')
const readline = require('node:readline')
const { version } = require('../package.json')
const root = path.resolve(__dirname, '..')
const asset = filename => fs.readFileSync(path.join(root, filename), 'utf8')
const title = '用量面板'
const uri = 'ui://usage-capsule/dashboard-' + version + '.html'
const mimeType = 'text/html;profile=mcp-app'
const icons = [{ src: 'data:image/svg+xml;base64,' + Buffer.from(asset('assets/logo.svg')).toString('base64'),
  mimeType: 'image/svg+xml', sizes: ['32x32'] }]
const serverInfo = { name: 'usage-capsule', title, version, icons }
const resource = { uri, name: 'usage-dashboard', title, mimeType }
const app = { visibility: ['app'] }
const schema = (properties, required = []) => ({ type: 'object', properties, required, additionalProperties: false })
const local = { readOnlyHint: true, destructiveHint: false, idempotentHint: true, openWorldHint: false }
const tools = [
  { name: 'open_usage_dashboard', title, icons, description: 'Open the local Codex usage dashboard.',
    inputSchema: schema({}), annotations: { ...local, title },
    _meta: { ui: { ...app, resourceUri: uri }, 'openai/ui': { entrypoints: [{ type: 'global' }] } } },
  { name: 'usage_dashboard_read', title: '读取用量统计', description: 'Read local usage data for the dashboard.',
    annotations: local, _meta: { ui: app },
    inputSchema: schema({ route: { type: 'string', maxLength: 520 }, etag: { type: 'string', maxLength: 100 },
      key: { type: 'string', maxLength: 64 }, index: { type: 'integer', minimum: 1 } }, ['route']) },
  { name: 'usage_dashboard_settings', title: '保存面板偏好', description: 'Save local display and pricing preferences.',
    annotations: { ...local, readOnlyHint: false }, _meta: { ui: app },
    inputSchema: schema({ patch: { type: 'object' } }, ['patch']) }
]

function html() {
  // Inline the exact release bundle. No localhost URL, embedding exception or CDN.
  const js = filename => asset(filename).replace(/<\/script/gi, '<\\/script')
  const css = asset('app.css').replace(/<\/style/gi, '<\\/style')
  return '<!doctype html><html lang="zh-CN" data-theme="dark"><head><meta charset="utf-8">' +
    '<meta name="viewport" content="width=device-width,initial-scale=1"><title>' + title + '</title>' +
    '<style>' + css + '</style></head><body><div id="root"></div>' +
    '<script>' + js('backend/sidebar-bridge.js') + '</script><script>' + js('app.js') + '</script></body></html>'
}

let dashboard
async function call({ name, arguments: args = {} }) {
  if (name === 'open_usage_dashboard') return { content: [{ type: 'text', text: title }] }
  if (!dashboard) dashboard = require('../backend/sidebar').createSidebar()
  const data = name === 'usage_dashboard_read' ? await dashboard.request(args) : dashboard.save(args)
  // Only the embedded UI receives the payload. Never place usage in model-visible content.
  return { content: [], _meta: { usageDashboard: data } }
}

async function dispatch(method, params = {}) {
  switch (method) {
    case 'initialize': {
      const versions = ['2025-11-25', '2025-06-18', '2025-03-26', '2024-11-05']
      return { protocolVersion: versions.includes(params.protocolVersion) ? params.protocolVersion : versions[0],
        capabilities: { tools: {}, resources: {} }, serverInfo }
    }
    case 'ping': return {}
    case 'tools/list': return { tools }
    case 'resources/list': return { resources: [resource] }
    case 'resources/templates/list': return { resourceTemplates: [] }
    case 'resources/read':
      if (params.uri !== uri) throw { code: -32002, message: 'Unknown dashboard resource' }
      return { contents: [{ uri, mimeType, text: html(), _meta: { ui: {
        prefersBorder: false, csp: { connectDomains: [], resourceDomains: [] }
      } } }] }
    case 'tools/call':
      if (!tools.some(t => t.name === params.name)) throw { code: -32602, message: 'Unknown tool' }
      try { return await call(params) }
      catch { return { isError: true, content: [{ type: 'text', text: '用量面板请求失败，请刷新后重试。' }] } }
    default: throw { code: -32601, message: 'Method not found' }
  }
}

const input = readline.createInterface({ input: process.stdin, crlfDelay: Infinity })
function send(reply) { process.stdout.write(JSON.stringify({ jsonrpc: '2.0', ...reply }) + '\n') }
input.on('line', async line => {
  let message
  try { message = JSON.parse(line) }
  catch { send({ id: null, error: { code: -32700, message: 'Parse error' } }); return }
  if (message?.jsonrpc !== '2.0' || typeof message.method !== 'string') {
    send({ id: null, error: { code: -32600, message: 'Invalid request' } })
    return
  }
  if (message.id == null) return
  const { method, params, id } = message
  try { send({ id, result: await dispatch(method, params) }) }
  catch (error) {
    send({ id, error: Number.isInteger(error.code) && error.code < 0 ? error :
      { code: -32603, message: 'Unable to load the dashboard. Check the installed bundle.' } })
  }
})
