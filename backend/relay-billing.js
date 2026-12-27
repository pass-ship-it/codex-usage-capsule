'use strict'
const fs = require('node:fs')
const path = require('node:path')
const { spawnSync } = require('node:child_process')

// Called only by an explicit local 'conversation --relay' command. Never expose
// administrative SSH access via the dashboard, session hooks, or a web request.
function queryRelay({ thread, ids }) {
  const file = path.join(__dirname, '../data/relay.json')
  const { destination, identity, knownHosts } = JSON.parse(fs.readFileSync(file, 'utf8'))
  if (typeof destination !== 'string' || !/^[a-z_][a-z0-9_-]*@[a-z0-9][a-z0-9.-]*$/i.test(destination) ||
      ![identity, knownHosts].every(p => typeof p === 'string' && path.isAbsolute(p) &&
        !/[\s%"']/.test(p) && fs.statSync(p).isFile())) throw new Error('Invalid relay profile')

  const win = process.platform === 'win32'
  const ssh = win ? path.join(process.env.SystemRoot, 'System32/OpenSSH/ssh.exe') : '/usr/bin/ssh'
  const args = ['-T', '-F', win ? 'NUL' : '/dev/null', '-o', 'BatchMode=yes', '-o', 'IdentitiesOnly=yes',
    '-o', 'StrictHostKeyChecking=yes', '-o', 'UserKnownHostsFile=' + knownHosts.replaceAll('\\', '/'),
    '-o', 'UpdateHostKeys=no', '-o', 'ClearAllForwardings=yes', '-o', 'ForwardAgent=no',
    '-o', 'ConnectTimeout=6', '-i', identity, destination, 'python3 -I -B -X utf8 -']
  const script = fs.readFileSync(path.join(__dirname, 'relay-query.py'), 'utf8')
  const data = JSON.stringify({ thread, ids })
  const result = spawnSync(ssh, args, { windowsHide: true, timeout: 15000, maxBuffer: 16384,
    encoding: 'utf8', input: script + '\nmain(json.loads(' + JSON.stringify(data) + '))\n' })
  if (result.status !== 0 || result.error) throw new Error('Relay unavailable')
  return JSON.parse(result.stdout)
}

function relayBilling(session, query = queryRelay) {
  const thread = session.id
  const ids = new Set()
  let missing = session.unidentifiedRequests || 0
  for (const { responseId } of session.steps) {
    if (typeof responseId === 'string' && /^resp_[a-z0-9_-]{1,160}$/i.test(responseId)) ids.add(responseId)
    else missing++
  }
  let total = ids.size + missing
  const unknown = { status: 'unavailable', settledUsd: null, matched: 0, total }
  if (!total) return { ...unknown, status: 'pending' }
  if (!ids.size || ids.size > 10000 || !/^[a-f0-9]{8}-(?:[a-f0-9]{4}-){3}[a-f0-9]{12}$/i.test(thread)) return unknown
  try {
    const result = query({ thread, ids: [...ids] })
    const valid = ({ matched, micros }, n) => Number.isSafeInteger(matched) && matched >= 0 && matched <= n &&
      Number.isSafeInteger(micros) && micros >= 0 && (matched > 0 || micros === 0)
    if (!valid(result, ids.size)) return unknown
    let { matched, micros } = result
    let supplement
    const extra = result.supplement
    if (extra != null) {
      if (!Number.isSafeInteger(extra.total) || extra.total < 1 || !valid(extra, extra.total) ||
          !Number.isSafeInteger(total + extra.total) || !Number.isSafeInteger(micros + extra.micros)) return unknown
      total += extra.total
      matched += extra.matched
      micros += extra.micros
      supplement = { matched: extra.matched, total: extra.total, settledUsd: extra.matched ? extra.micros / 1e6 : null }
    }
    if (!matched) return { ...unknown, total }
    return { status: matched === total ? 'settled' : 'partial', settledUsd: micros / 1e6, matched, total,
      ...(supplement ? { supplement } : {}) }
  } catch {
    // SSH diagnostic messages can contain server and local credential paths.
    return unknown
  }
}

module.exports = { relayBilling }
