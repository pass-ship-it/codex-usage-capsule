import assert from 'node:assert/strict'
import { spawn } from 'node:child_process'
import { randomBytes } from 'node:crypto'
import fs from 'node:fs'
import os from 'node:os'
import path from 'node:path'
import { createInterface } from 'node:readline'
import test from 'node:test'
import vm from 'node:vm'
import { createSidebar } from '../backend/sidebar.js'
import { createDemoScanner } from '../backend/demo-fixture.js'
import { createMemorySettingsStore } from '../backend/settings-store.js'

const root = path.resolve(import.meta.dirname, '..')
const read = file => fs.readFileSync(path.join(root, file), 'utf8')
const config = JSON.parse(read('.mcp.json')).mcpServers['usage-capsule']
function connect(t) {
  const child = spawn(process.execPath, config.args, { cwd: root, windowsHide: true,
    env: { ...process.env, CODEX_USAGE_MONITOR_DEMO: '1' }, stdio: ['pipe', 'pipe', 'inherit'] })
  t.after(() => child.stdin.end())
  const replies = createInterface({ input: child.stdout, crlfDelay: Infinity })[Symbol.asyncIterator]()
  let seq = 0
  return async (method, params = {}) => {
    const id = ++seq
    child.stdin.write(JSON.stringify({ jsonrpc: '2.0', id, method, params }) + '\n')
    const line = await replies.next()
    const response = JSON.parse(line.value)
    assert.equal(response.id, id)
    return response
  }
}

test('Codex discovers a global, app-only dashboard with a self-contained HTML resource', async t => {
  const plugin = JSON.parse(read('.codex-plugin/plugin.json'))
  assert.equal(plugin.mcpServers, './.mcp.json')
  assert.equal(config.command, 'node')
  const rpc = connect(t)
  const init = await rpc('initialize', { protocolVersion: '2025-06-18' })
  assert.equal(init.result.protocolVersion, '2025-06-18')
  assert.equal(init.result.serverInfo.version, plugin.version)
  const { tools } = (await rpc('tools/list')).result
  const entry = tools.find(tool => tool.name === 'open_usage_dashboard')
  assert.equal(entry.title, '用量面板')
  assert.deepEqual(entry._meta['openai/ui'].entrypoints, [{ type: 'global' }])
  assert.ok(tools.every(t => t._meta.ui.visibility.join(',') === 'app'))
  const uri = entry._meta.ui.resourceUri
  assert.equal((await rpc('resources/list')).result.resources[0].uri, uri)
  assert.match(uri, /^ui:\/\/usage-capsule\//)
  const resource = (await rpc('resources/read', { uri })).result.contents[0]
  assert.equal(resource.mimeType, 'text/html;profile=mcp-app')
  assert.ok(resource.text.indexOf('window.__usageApp =') < resource.text.lastIndexOf('<script>'))
  assert.match(resource.text, /ui\/notifications\/initialized/)
  assert.doesNotMatch(resource.text, /<script src=|<link rel="stylesheet"/)
  assert.ok((await rpc('resources/read', { uri: 'file:///private' })).error)
  const opened = await rpc('tools/call', { name: entry.name })
  assert.equal(opened.result.content[0].text, entry.title)
  const { result } = await rpc('tools/call', { name: 'usage_dashboard_read', arguments: { route: 'overview' } })
  assert.deepEqual(result.content, [])
  assert.equal(result.structuredContent, undefined)
  assert.ok(result._meta.usageDashboard)
  assert.ok((await rpc('tools/call', { name: 'usage_dashboard_read', arguments: { route: 'shutdown' } })).result.isError)
})

test('dashboard cannot access network controls, run commands or change other settings', async () => {
  const store = createMemorySettingsStore({ resetRadarEnabled: true, capsuleEnabled: true })
  const panel = createSidebar({ demo: true, store })
  for (const route of ['check-update', 'shutdown', 'relay', 'reset-radar', 'session/../private', 'export?format=exe']) {
    await assert.rejects(panel.request({ route }))
  }
  for (const patch of [{ autoOpenDocked: true }, { resetRadarUrl: 'https://example.org' }, { capsuleEnabled: false }, []]) {
    assert.throws(() => panel.save({ patch }))
  }
  const saved = panel.save({ patch: { theme: 'light', locale: 'zh-CN' } }).payload.data
  assert.equal(saved.theme, 'light')
  assert.ok(!('resetRadarUrl' in saved) && !('capsuleEnabled' in saved))
  assert.equal(store.get().capsuleEnabled, true)
  assert.equal(store.get().resetRadarEnabled, true)
})

function mount(sidebar) {
  const methods = []
  let listener
  const parent = {
    postMessage(message) {
      methods.push(message)
      const { id, method, params } = message
      if (id == null) return
      queueMicrotask(async () => {
        let result = {}
        if (method === 'tools/call') {
          const meta = params.name === 'usage_dashboard_read'
            ? await sidebar.request(params.arguments) : sidebar.save(params.arguments)
          result = { content: [], _meta: { usageDashboard: meta } }
        }
        listener({ source: parent, origin: 'https://host.example', data: { id, jsonrpc: '2.0', result } })
      })
    }
  }
  const window = { parent, addEventListener: (_, cb) => { listener = cb } }
  vm.runInNewContext(read('backend/sidebar-bridge.js'), { window, setTimeout, clearTimeout,
    atob, Blob, DecompressionStream, Response })
  return { ...window.__usageApp, methods }
}

test('MCP App handshake, conditional refresh, details, settings and downloadable exports', async () => {
  const ui = mount(createSidebar({ demo: true }))
  const { data, etag } = await ui.request('overview')
  assert.equal(data.demo, true)
  assert.equal(data.codexHome, undefined)
  assert.equal(data.sessions[0].cwd, undefined)
  assert.deepEqual(ui.methods.slice(0, 3).map(m => m.method), ['ui/initialize', 'ui/notifications/initialized', 'tools/call'])
  assert.equal((await ui.request('overview', { headers: { 'If-None-Match': etag } })).notModified, true)
  const { data: details } = await ui.request('session/' + data.sessions[0].id)
  assert.ok(details.turns.length && details.steps.length)
  assert.ok(!JSON.stringify(details).includes('"responseId"'))
  const { data: saved } = await ui.request('settings', { body: '{"currency":"CNY"}' })
  assert.equal(saved.currency, 'CNY')
  assert.ok((await ui.request('rescan')).data.sessionCount)
  await ui.exportFile('range=all&format=csv')
  assert.equal(ui.methods.at(-1).method, 'ui/download-file')
  assert.match(ui.methods.at(-1).params.contents[0].resource.text, /^sessionId,name,project,/)
  const controller = new AbortController()
  controller.abort()
  await assert.rejects(ui.request('overview', { signal: controller.signal }), /abort/i)
})

test('unnamed sessions never use prompt text as sidebar or export titles', async t => {
  const home = fs.mkdtempSync(path.join(os.tmpdir(), 'usage-sidebar-'))
  t.after(() => fs.rmSync(home, { recursive: true, force: true }))
  const dir = path.join(home, 'sessions')
  fs.mkdirSync(dir)
  for (const id of ['unnamed1', 'unnamed2', 'named']) {
    const rows = [
      { type: 'session_meta', payload: { id, source: 'vscode' } },
      id === 'unnamed1'
        ? { type: 'response_item', payload: { type: 'message', role: 'user', content: 'private prompt' } }
        : { type: 'event_msg', payload: { type: 'user_message', message: 'private prompt' } },
      { type: 'token_usage_record', payload: { usage: { input_tokens: 10 } } }
    ]
    fs.writeFileSync(path.join(dir, id + '.jsonl'), rows.map(row => JSON.stringify(row)).join('\n') + '\n')
  }
  fs.writeFileSync(path.join(home, 'session_index.jsonl'), JSON.stringify({ id: 'named', thread_name: 'Example title' }))
  const ui = mount(createSidebar({ demo: false, home, store: createMemorySettingsStore() }))
  const { data } = await ui.request('overview')
  const byId = Object.fromEntries(data.sessions.map(s => [s.id, s.name]))
  assert.deepEqual(byId, { unnamed1: '会话 unnamed1', unnamed2: '会话 unnamed2', named: 'Example title' })
  for (const route of ['session/unnamed1', 'export?format=csv&range=all', 'export?format=json&range=all']) {
    const result = JSON.stringify(await ui.request(route))
    assert.match(result, /unnamed1/)
    assert.doesNotMatch(result, /private prompt/)
  }
})

test('large snapshots survive paging without including local paths or network settings', async () => {
  const snapshot = await createDemoScanner().scan()
  const sample = randomBytes(260000).toString('base64')
  snapshot.sessions[0].name = sample
  snapshot.sessions[0].cwd = 'private-path'
  snapshot.pricingFingerprint = 'private-path'
  const sidebar = createSidebar({ demo: true, scanner: { scan: async () => snapshot, clearCache() {} } })
  const ui = mount(sidebar)
  const { data } = await ui.request('overview')
  assert.ok(ui.methods.some(m => m.params?.arguments?.route === 'page'))
  assert.equal(data.sessions[0].name, sample)
  assert.doesNotMatch(JSON.stringify(data), /private-path|resetRadarUrl/)
  await assert.rejects(sidebar.request({ route: 'page', key: 'missing', index: 1 }))
})
