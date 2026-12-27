// Codex supplies the bridge before loading the bundle. Embedded requests must
// stay on that channel, even when a tool call or the host connection fails.
export const usageApp = typeof window !== 'undefined' ? window.__usageApp : null

export async function request(route, options) {
  if (usageApp) return usageApp.request(route, options)
  const response = await fetch('/api/' + route, options)
  if (response.status === 304) return { notModified: true }
  if (!response.ok) throw new Error(`HTTP ${response.status}`)
  return { notModified: false, data: await response.json(), etag: response.headers.get('etag') }
}
