'use strict'

// Only the notices file is written. The frontend is built entirely in memory.
const fs = require('node:fs')
const path = require('node:path')
const { createRequire } = require('node:module')
const root = path.resolve(__dirname, '..')
const destination = path.join(root, 'THIRD_PARTY_NOTICES.txt')
const esbuild = createRequire(path.join(root, 'package.json'))('esbuild')
const { metafile } = esbuild.buildSync({
  absWorkingDir: root, entryPoints: ['src/main.jsx'], outfile: 'app.js',
  bundle: true, minify: true, jsx: 'automatic',
  loader: { '.woff2': 'dataurl', '.svg': 'dataurl' },
  write: false, metafile: true,
})

// Use the last node_modules segment for nested dependencies and pnpm stores.
const directories = new Set()
function include(input) {
  const file = '/' + input.replaceAll('\\', '/')
  const prefix = '/node_modules/'
  const index = file.lastIndexOf(prefix)
  if (index < 0) return
  const start = index + prefix.length
  const parts = file.slice(start).split('/')
  const name = parts.slice(0, parts[0].startsWith('@') ? 2 : 1).join('/')
  directories.add(path.resolve(root, file.slice(1, start), name))
}
for (const output of Object.values(metafile.outputs)) {
  for (const [input, info] of Object.entries(output.inputs)) {
    if (info.bytesInOutput > 0) include(input)
  }
}
if (!directories.size) throw new Error('No bundled dependencies found')
const bundled = directories.size
// The UI entry re-exports Lucide icons and can be removed by tree shaking.
for (const input of Object.keys(metafile.inputs)) {
  if (input.includes('node_modules/@lec-space/icons/')) include(input)
}

const licenses = new Map()
const packages = new Set()
function addNotice(label, file) {
  const text = fs.readFileSync(file, 'utf8').replaceAll('\r\n', '\n').trimEnd()
  if (!text.trim()) throw new Error('Empty license for ' + label)
  if (!licenses.has(text)) licenses.set(text, new Set())
  licenses.get(text).add(label)
}
for (const dir of directories) {
  const { name, version } = JSON.parse(fs.readFileSync(path.join(dir, 'package.json'), 'utf8'))
  if (!name || !version) throw new Error('Missing package name or version')
  const label = name + '@' + version
  packages.add(label)
  const files = fs.readdirSync(dir)
  const license = files.find(file => /^licen[cs]e(?:\.(?:txt|md))?$/i.test(file))
  if (!license) throw new Error('Missing license for ' + label)
  addNotice(label, path.join(dir, license))
  for (const file of files.filter(file => /^notice(?:\.(?:txt|md))?$/i.test(file))) {
    addNotice(label + ' (NOTICE)', path.join(dir, file))
  }
  if (name === '@lec-space/icons') {
    addNotice(label + ' (Lucide and Feather UI icons)', path.join(dir, 'licenses', 'lucide-ISC-MIT.txt'))
  }
}

const sections = [...licenses].map(([body, labels]) => [...labels].sort().join('\n') + '\n\n' + body)
const divider = '='.repeat(72)
const text = [
  'Codex Usage Monitor — Third-party notices',
  '',
  'These notices cover dependencies of the bundled dashboard and its UI icons.',
  'Each license or notice applies to the packages listed directly above it.',
  'Identical texts are printed once.',
  '',
  divider,
  sections.sort().join('\n\n' + divider + '\n'),
  '',
].join('\n')
if (text.includes(root) || /\b[a-z]:[\\/]|\/(?:home|Users|tmp)\/|-----BEGIN .*PRIVATE KEY-----|\b(?:gh[pousr]_|github_pat_|sk-)[\w-]{16,}/i.test(text)) {
  throw new Error('Unexpected private path or credential-like text')
}
fs.writeFileSync(destination, text, 'utf8')
console.log(bundled + ' bundled dependencies, ' + packages.size + ' packages including icon credits, ' +
  sections.length + ' unique license texts, ' + Buffer.byteLength(text) + ' bytes')
