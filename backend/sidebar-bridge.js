// Runs inside the Codex MCP App sandbox, before the shared dashboard bundle.
;(() => {
  'use strict'
  const pending = new Map()
  let serial = 0
  let hostOrigin
  const send = message => window.parent.postMessage({ jsonrpc: '2.0', ...message }, hostOrigin || '*')
  const rpc = (method, params, signal) => new Promise((resolve, reject) => {
    signal?.throwIfAborted()
    const id = ++serial
    const abort = () => complete(null, signal.reason)
    const timeout = setTimeout(() => complete(null, Error('Codex connection timed out')), 60000)
    function complete(result, error) {
      pending.delete(id)
      clearTimeout(timeout)
      signal?.removeEventListener('abort', abort)
      if (error) reject(error)
      else resolve(result)
    }
    pending.set(id, complete)
    signal?.addEventListener('abort', abort, { once: true })
    send({ id, method, params })
  })

  window.addEventListener('message', ({ source, origin, data }) => {
    if (source !== window.parent || (hostOrigin && hostOrigin !== origin) || data?.jsonrpc !== '2.0') return
    if (data.method === 'ui/resource-teardown' && data.id != null) {
      send({ id: data.id, result: {} })
      return
    }
    if (data.method || !pending.has(data.id)) return
    if (!hostOrigin && /^https?:\/\//.test(origin)) hostOrigin = origin
    pending.get(data.id)(data.result, data.error ? Error(data.error.message || 'Codex request failed') : null)
  })

  const ready = rpc('ui/initialize', {
    appInfo: { name: 'usage-capsule', version: '1.6.0' },
    appCapabilities: { availableDisplayModes: ['inline', 'fullscreen'] },
    protocolVersion: '2026-01-26'
  }).then(() => send({ method: 'ui/notifications/initialized', params: {} }))
  // Initialization errors are displayed by the first data request, even if the tab starts hidden.
  ready.catch(() => {})

  async function tool(name, args, signal) {
    await ready
    const result = await rpc('tools/call', { name, arguments: args }, signal)
    if (result?.isError || !result?._meta?.usageDashboard) throw Error('Dashboard data unavailable')
    return result._meta.usageDashboard
  }

  async function request(route, { signal, headers, body } = {}) {
    if (route === 'settings') {
      const { payload } = await tool('usage_dashboard_settings', { patch: JSON.parse(body) }, signal)
      return payload
    }
    const etag = headers?.['If-None-Match']
    const read = args => tool('usage_dashboard_read', args, signal)
    const first = await read(etag ? { route, etag } : { route })
    if (first.payload) return first.payload
    if (!Number.isInteger(first.count) || first.count < 1 || first.count > 171) throw Error('Invalid page count')
    const blobs = []
    for (let index = 0; index < first.count; index++) {
      const part = index === 0 ? first : await read({ route: 'page', key: first.key, index })
      blobs.push(Uint8Array.from(atob(part.gzip), c => c.charCodeAt(0)))
    }
    const stream = new Blob(blobs).stream().pipeThrough(new DecompressionStream('gzip'))
    return new Response(stream).json()
  }

  async function exportFile(query) {
    const { data } = await request('export?' + query)
    const result = await rpc('ui/download-file', { contents: [{ type: 'resource', resource: {
      uri: 'ui://usage-capsule/' + data.name, mimeType: data.mimeType, text: data.text
    } }] })
    if (result?.isError) throw Error('Download declined')
  }

  window.__usageApp = Object.freeze({ request, exportFile })
})()
