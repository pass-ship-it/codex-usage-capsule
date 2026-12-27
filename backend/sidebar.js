'use strict'

const { gzip } = require('node:zlib')
const { promisify } = require('node:util')
const { createHash } = require('node:crypto')
const { createScanner } = require('./session-parser')
const { createDemoScanner } = require('./demo-fixture')
const { createSettingsStore, createMemorySettingsStore } = require('./settings-store')
const { overview, computeOverviewEtag, buildExport } = require('../server')
const compress = promisify(gzip)

// No route to the HTTP listener, shell, SSH credentials or network controls.
const preferences = new Set(['locale', 'theme', 'accentColor', 'fontScale', 'currency', 'exchangeRate',
  'refreshInterval', 'quotaDisplayMode', 'lowQuotaAlertPercent', 'pricingOverrides'])
const own = obj => Object.fromEntries(Object.entries(obj).filter(([key]) => preferences.has(key)))
const hidden = new Set(['cwd', 'codexHome', 'responseId'])
const pageSize = 192 * 1024
const digest = text => createHash('sha256').update(text).digest('hex')

function createSidebar({ demo = process.env.CODEX_USAGE_MONITOR_DEMO === '1', home,
  scanner = demo ? createDemoScanner() : createScanner(home, { usePromptTitles: false }),
  store = demo ? createMemorySettingsStore({ currency: 'USD' }) : createSettingsStore() } = {}) {
  const pages = new Map()
  let timer

  // Split large histories to stay below IPC message limits.
  async function pack(payload) {
    const text = JSON.stringify(payload, (key, value) => hidden.has(key) ? undefined : value)
    if (Buffer.byteLength(text) <= pageSize) return { payload: JSON.parse(text) }
    const encoded = (await compress(text, { level: 1 })).toString('base64')
    if (encoded.length > 32 * 1024 * 1024) throw new Error('Oversized snapshot')
    const key = digest(encoded)
    if (encoded.length > pageSize) {
      if (pages.size >= 6) pages.delete(pages.keys().next().value)
      pages.set(key, { encoded, expires: Date.now() + 90000 })
    }
    return { gzip: encoded.slice(0, pageSize), key, count: Math.ceil(encoded.length / pageSize) }
  }

  async function request({ route, etag, key, index }) {
    clearTimeout(timer)
    timer = setTimeout(() => { pages.clear(); scanner.clearCache() }, 120000)
    timer.unref()
    if (route === 'page') {
      const entry = pages.get(key)
      if (!entry || entry.expires < Date.now() || !Number.isSafeInteger(index) || index < 1 ||
          index >= Math.ceil(entry.encoded.length / pageSize)) throw new Error('Invalid page')
      return { gzip: entry.encoded.slice(index * pageSize, (index + 1) * pageSize) }
    }
    if (typeof route !== 'string' || (route !== 'overview' && route !== 'rescan' &&
        !/^session\/[a-zA-Z0-9_-]{1,100}$/.test(route) && !/^export\?[^\r\n]{1,512}$/.test(route))) {
      throw new Error('Unknown operation')
    }
    const settings = own(store.get({ fresh: true }))
    const result = await scanner.scan(settings.pricingOverrides, route === 'rescan')
    if (route === 'rescan') return { payload: { data: { sessionCount: result.sessions.length } } }
    if (route === 'overview') {
      const version = computeOverviewEtag(result, settings, demo, null)
      if (version === etag) return { payload: { notModified: true } }
      const data = overview(result, settings, { demo })
      data.pricingFingerprint = digest(data.pricingFingerprint || '')
      return pack({ data, etag: version, notModified: false })
    }
    if (route.startsWith('session/')) {
      const data = result.sessions.find(s => s.id === route.slice(8))
      if (!data) throw new Error('Unknown session')
      return pack({ data, notModified: false })
    }
    const file = buildExport(result, new URLSearchParams(route.slice(7)))
    if (file.error) throw new Error(file.error)
    return pack({ data: file, notModified: false })
  }

  function save({ patch }) {
    if (!patch || typeof patch !== 'object' || Array.isArray(patch) || !Object.keys(patch).length ||
        Object.keys(patch).some(k => !preferences.has(k)) ||
        Buffer.byteLength(JSON.stringify(patch)) > 65536) throw new Error('Invalid settings')
    return { payload: { data: own(store.save(patch)), notModified: false } }
  }

  return { request, save }
}

module.exports = { createSidebar }
