'use strict'
// The .NET Framework compiler ships with Windows. No script policy changes are needed.
const { execFileSync } = require('node:child_process')
const fs = require('node:fs')
const path = require('node:path')
if (process.platform !== 'win32') process.exit(0)
const framework = path.join(process.env.SystemRoot, 'Microsoft.NET/Framework64/v4.0.30319')
const references = ['System', 'System.Core', 'System.Drawing', 'System.Windows.Forms',
  'System.Web.Extensions', 'WPF/WindowsBase', 'WPF/UIAutomationClient', 'WPF/UIAutomationTypes']
const files = fs.readdirSync(path.join(__dirname, 'src')).filter(f => f.endsWith('.cs')).sort()
execFileSync(path.join(framework, 'csc.exe'), [
  '/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/codepage:65001',
  '/win32manifest:app.manifest', '/out:UsageCapsule.exe', '/resource:src/strings.tsv,CodexCapsule.strings.tsv',
  '/resource:../backend/relay-query.py,monitor.relay',
  ...references.map(name => '/reference:' + path.join(framework, name + '.dll')),
  ...files.map(name => path.join('src', name))
], { cwd: __dirname, stdio: 'inherit', windowsHide: true })
