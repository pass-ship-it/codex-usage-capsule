'use strict'
const fs = require('node:fs')
const path = require('node:path')
const { spawn } = require('node:child_process')
const { createInterface } = require('node:readline')

const executable = path.resolve(__dirname, '../capsule/UsageCapsule.exe')
const uuid = /^[a-f\d]{8}-(?:[a-f\d]{4}-){3}[a-f\d]{12}$/i

// The server owns one native overlay. Its private pipes carry only state and
// session UUIDs. The UI cannot supply a path, command or thread to the child.
function createCapsule({ supported = process.platform === 'win32', exists = fs.existsSync, launch = spawn } = {}) {
  const unavailable = !supported ? 'unsupported' : !exists(executable) ? 'missing' : null
  let child, closing, port, enabled = false, state = 'disabled', sessionId = null
  function status() {
    return { available: !unavailable, enabled, state: unavailable || state, sessionId }
  }
  function start() {
    state = 'starting'
    let proc
    try {
      proc = launch(executable, ['--monitor', String(port)], {
        windowsHide: true, stdio: ['pipe', 'pipe', 'ignore']
      })
    } catch { state = 'error'; return }
    child = proc
    proc.stdin.on('error', () => {})
    proc.stdout.on('error', () => {})
    const lines = createInterface({ input: proc.stdout })
    lines.on('error', () => {})
    lines.on('line', line => {
      if (child !== proc || closing) return
      const [next, id, extra] = line.split(' ')
      const known = next === 'ready' || next === 'narrow' || next === 'background'
      if (extra !== undefined || (!known && next !== 'waiting' && next !== 'unmatched') ||
          (id && (!known || !uuid.test(id))) || (known && next !== 'narrow' && !id)) return
      state = next
      sessionId = id || null
    })
    proc.once('error', () => { if (child === proc) state = 'error' })
    proc.once('close', code => {
      lines.close()
      if (child !== proc) return
      child = null
      sessionId = null
      const restart = closing && enabled
      clearTimeout(closing)
      closing = null
      state = !enabled ? 'disabled' : code === 0 ? 'stopped' : 'error'
      if (restart) start()
    })
  }
  function configure(value, localPort = port) {
    if (unavailable) return
    port = localPort
    enabled = value === true && Number.isInteger(port) && port > 0 && port <= 65535
    if (enabled) {
      if (closing) state = 'starting'
      else if (!child) start()
      return
    }
    state = 'disabled'
    sessionId = null
    if (!child || closing) return
    const proc = child
    proc.stdin.end()
    closing = setTimeout(() => { if (child === proc) proc.kill() }, 2000)
    closing.unref()
  }
  return { status, configure }
}

module.exports = { createCapsule }
