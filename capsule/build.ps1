param([string]$OutputFile = (Join-Path $PSScriptRoot 'UsageCapsule.exe'))
$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
$refs = @('System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll', 'System.Web.Extensions.dll', 'WPF/WindowsBase.dll', 'WPF/UIAutomationClient.dll', 'WPF/UIAutomationTypes.dll')
$argsList = @('/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/codepage:65001', "/win32manifest:$PSScriptRoot/app.manifest", "/out:$OutputFile")
foreach ($ref in $refs) { $argsList += '/reference:' + (Join-Path $framework $ref) }
$argsList += "/resource:$PSScriptRoot/src/strings.tsv,CodexCapsule.strings.tsv"
$argsList += "/resource:$PSScriptRoot/../backend/relay-query.py,monitor.relay"
$argsList += @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs' | ForEach-Object FullName)
& $compiler @argsList
exit $LASTEXITCODE
