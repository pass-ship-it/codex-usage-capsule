#!/usr/bin/env node
import { execFileSync } from 'node:child_process'
import { randomUUID } from 'node:crypto'
import fs from 'node:fs'
import os from 'node:os'
import path from 'node:path'
import { parseArgs } from 'node:util'

const root = path.resolve(import.meta.dirname, '..')
const manifest = '.codex-plugin/plugin.json'
const bundles = ['app.js', 'app.css']
if (process.platform === 'win32') bundles.push('capsule/UsageCapsule.exe')
const files = [manifest, '.mcp.json', 'assets/logo.svg', 'hooks/hooks.json', 'skills/codex-usage-monitor/SKILL.md',
  'bin/sidebar-mcp.cjs', 'backend/sidebar.js', 'backend/sidebar-bridge.js',
  'bin/ensure-server.js', 'bin/codex-usage-monitor.js', 'backend/pricing.js', 'backend/session-parser.js',
  'backend/settings-store.js', 'backend/quota-pace.js', 'backend/demo-fixture.js', 'backend/format.mjs', 'backend/consumption.mjs',
  'backend/reset-radar.js', 'backend/reset-radar-url.js', 'backend/update-checker.js', 'backend/capsule.js', 'capsule/LICENSE',
  'backend/conversation.mjs', 'backend/context-parts.js', 'backend/session-ui.mjs',
  'backend/relay-billing.js', 'backend/relay-query.py',
  'server.js', 'index.html', ...bundles, 'Start.ps1', 'scripts/dock-follower.ps1', 'LICENSE', 'README.md', 'README.zh-CN.md', 'SECURITY.md', 'NOTICE.md', 'THIRD_PARTY_NOTICES.txt', 'package.json']

function checkBundles(options) {
  const built = () => bundles.every(file => fs.statSync(path.join(root, file), { throwIfNoEntry: false })?.isFile())
  if (built()) return
  if (!options['no-build']) {
    console.log('Building app.js and app.css: pnpm run build')
    if (options['dry-run']) return
    execFileSync('pnpm', ['run', 'build'], { cwd: root, stdio: 'inherit', shell: process.platform === 'win32' })
  }
  if (!built()) throw new Error('Missing app.js or app.css. Run pnpm install && pnpm run build first.')
}

function marketplaceUpdate(file, dest, name, sidebar) {
  const dir = path.dirname(file)
  // Codex resolves .agents/plugins/marketplace.json paths from the containing home/repo.
  const rootDir = path.basename(dir) === 'plugins' && path.basename(path.dirname(dir)) === '.agents'
    ? path.resolve(dir, '../..') : dir
  const relative = path.relative(rootDir, dest)
  if (path.isAbsolute(relative) || relative === '..' || relative.startsWith('..' + path.sep)) {
    throw new Error(`For --register, place --dir under the marketplace root: ${rootDir}`)
  }
  const catalog = fs.existsSync(file) ? JSON.parse(fs.readFileSync(file, 'utf8')) :
    { name: sidebar ? 'usage-local' : 'local', interface: { displayName: sidebar ? 'Codex 用量工具' : 'Local' }, plugins: [] }
  if (sidebar && catalog.name !== 'usage-local') throw new Error('Existing marketplace is unrelated')
  if (!Array.isArray(catalog?.plugins)) throw new Error('Invalid marketplace: expected a plugins array')
  catalog.name ??= 'local'
  const existing = catalog.plugins.find(entry => entry?.name === name)
  const entry = existing ?? { name }
  entry.source = { source: 'local', path: './' + relative.split(path.sep).join('/') }
  entry.category ??= 'Developer Tools'
  entry.policy ??= { installation: 'AVAILABLE', authentication: 'ON_INSTALL' }
  if (!existing) catalog.plugins.push(entry)
  return catalog
}

function writeJson(file, value) {
  fs.mkdirSync(path.dirname(file), { recursive: true })
  const tmp = `${file}.${randomUUID()}.tmp`
  try {
    fs.writeFileSync(tmp, JSON.stringify(value, null, 2) + '\n', { flag: 'wx', flush: true })
    fs.renameSync(tmp, file)
  } finally { fs.rmSync(tmp, { force: true }) }
}

function install() {
  const { values } = parseArgs({ options: {
    dir: { type: 'string' }, name: { type: 'string' }, sidebar: { type: 'boolean' },
    marketplace: { type: 'string' }, register: { type: 'boolean' },
    'no-build': { type: 'boolean' }, 'dry-run': { type: 'boolean' }
  } })
  const { sidebar } = values
  if (sidebar && (values.dir || values.name || values.marketplace)) throw new Error('Use --sidebar without custom installation paths')
  const name = values.name ?? (sidebar ? 'codex-usage-capsule' : 'codex-usage-monitor')
  if (!/^[a-z0-9]+(?:-[a-z0-9]+)*$/.test(name)) throw new Error('Use a kebab-case plugin name')
  const home = process.env.CODEX_HOME || path.join(os.homedir(), '.codex')
  const localRoot = path.resolve(home, 'usage-capsule-market')
  const dest = sidebar ? path.join(localRoot, 'plugin') : path.resolve(values.dir ?? path.join(home, 'plugins', name))
  const marketplace = sidebar ? path.join(localRoot, '.agents/plugins/marketplace.json') :
    path.resolve(values.marketplace ?? path.join(os.homedir(), '.agents/plugins/marketplace.json'))
  const catalog = (values.register || sidebar) && marketplaceUpdate(marketplace, dest, name, sidebar)
  if (dest === root) throw new Error('Choose an installation directory separate from the source')
  if (fs.existsSync(dest) && fs.readdirSync(dest).length) {
    const prior = path.join(dest, manifest)
    if (!fs.existsSync(prior) || JSON.parse(fs.readFileSync(prior, 'utf8')).name !== name) {
      throw new Error(`Refusing to overwrite an unrelated directory: ${dest}`)
    }
  }
  checkBundles(values)
  if (values['dry-run']) {
    console.log(JSON.stringify({ dest, name, files, marketplace: catalog ? marketplace : null }, null, 2))
    return
  }
  for (const file of files) {
    const source = path.join(root, file), target = path.join(dest, file)
    fs.mkdirSync(path.dirname(target), { recursive: true })
    if (file === manifest) writeJson(target, { ...JSON.parse(fs.readFileSync(source, 'utf8')), name })
    else if (file === '.mcp.json') {
      // The desktop host may have a different PATH and working directory.
      const config = JSON.parse(fs.readFileSync(source, 'utf8'))
      const server = config.mcpServers['usage-capsule']
      server.command = process.execPath
      server.cwd = dest
      server.args = [path.join(dest, 'bin', 'sidebar-mcp.cjs')]
      writeJson(target, config)
    } else fs.copyFileSync(source, target)
    if (file.startsWith('bin/')) fs.chmodSync(target, 0o755)
  }
  console.log(`Installed ${name} at ${dest}`)
  if (!values.dir && !sidebar) {
    const currentVersion = JSON.parse(fs.readFileSync(path.join(root, manifest), 'utf8')).version
    const cacheRoot = path.join(home, 'plugins', 'cache')
    if (currentVersion && fs.existsSync(cacheRoot)) {
      for (const market of fs.readdirSync(cacheRoot, { withFileTypes: true })) {
        if (!market.isDirectory()) continue
        const verDir = path.join(cacheRoot, market.name, name, currentVersion)
        if (!fs.existsSync(path.join(verDir, manifest))) continue
        for (const file of files) {
          if (file === manifest) continue
          const source = path.join(dest, file), target = path.join(verDir, file)
          fs.mkdirSync(path.dirname(target), { recursive: true })
          fs.copyFileSync(source, target)
          if (file.startsWith('bin/')) fs.chmodSync(target, 0o755)
        }
        console.log(`Synced cached plugin copy at ${verDir}`)
      }
    }
  }
  if (catalog) {
    writeJson(marketplace, catalog)
    if (sidebar) {
      const cli = (...args) => JSON.parse(execFileSync(process.platform === 'win32' ? 'codex.exe' : 'codex',
        ['plugin', ...args, '--json'], { encoding: 'utf8', windowsHide: true, timeout: 60000 }))
      const prior = cli('marketplace', 'list').marketplaces.find(entry => entry.name === catalog.name)
      if (prior && path.relative(fs.realpathSync.native(prior.root), fs.realpathSync.native(localRoot)) !== '') {
        throw new Error('The usage-local marketplace already points at another directory')
      }
      if (!prior) cli('marketplace', 'add', localRoot)
      const installed = cli('add', name + '@' + catalog.name)
      console.log('Installed ' + installed.pluginId + ' v' + installed.version + '. Choose More → Customize sidebar → 用量面板.')
      return
    }
    console.log(`Registered in ${marketplace}. Enable ${name} in Codex /plugins and start a new session.`)
  }
}

try { install() } catch (error) {
  console.error(error.message)
  process.exitCode = 1
}
