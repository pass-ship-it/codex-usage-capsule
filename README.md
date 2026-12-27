# Codex Usage Capsule

[简体中文](README.zh-CN.md) · [Windows download](https://github.com/pass-ship-it/codex-usage-capsule/releases/latest) · [Privacy](SECURITY.md) · [Changelog](CHANGELOG.md)

Follow the active Codex Desktop chat on Windows. A small overlay next to the model picker shows turns, steps, generation speed, and context use. Hover over a section to inspect it or click to pin the details.

![Example strip with simulated relay data](docs/status-strip.png)

## Start on Windows

1. Open Codex Desktop on **Windows x64** with .NET Framework 4.8. Open a conversation that has received a reply.
2. Download the **win-x64.zip** asset in [Releases](https://github.com/pass-ship-it/codex-usage-capsule/releases). Compare its SHA-256 with `SHA256SUMS.txt` using `Get-FileHash .\codex-usage-capsule-1.6.0-win-x64.zip`.
3. Extract the entire archive to a folder you control. Double-click **`capsule\UsageCapsule.exe`**. The executable is unsigned. The standalone strip needs no Node.js runtime or registration.

Right-click the strip or its tray icon for language settings and exit. It hides when Codex loses focus and exits shortly after all Codex windows close. No startup task or chat startup hook is installed. It runs as one separate process and uses Windows UI Automation. It does not patch Codex.

**No strip?** Widen the window, close a side panel, or check the tray status. The strip needs room beside the model selector. Duplicate titles, missing local records or changes to the Codex UI can prevent matching. The app avoids guessing from the last modified log.

## What the middle section means

| Setup | What you see |
| --- | --- |
| Default, no profile | A dash and “Relay not configured”. Hover to see account quota snapshots and reset times when available. |
| Compatible relay | Verified weekly quota deductions for this chat in USD. Partial means a verified subtotal. Last means an earlier reading. |

The account percentages come from Codex usage records. They are never converted to dollars. Dashboard price estimates are separate from relay deductions. The overlay itself makes no model requests.

[Optional relay setup](docs/relay.md) · [Default example](docs/no-relay.png) · [Relay example](docs/relay.png). All previews use synthetic data.

## Add the dashboard to the Codex sidebar

You can use the dashboard without starting the strip. Use a Codex Desktop version with **Customize sidebar** and support for plugin apps, Node.js 22.12+ and the Codex CLI with `codex plugin` support. On Windows, make sure `codex.exe` is on PATH. From the extracted **win-x64.zip** directory run

```powershell
node scripts/install-codex-plugin.mjs --no-build --sidebar
```

In Codex choose **More → Customize sidebar → 用量面板 → Done**. Fully quit and reopen Codex if the entry is missing. The installer adds the local `usage-local` marketplace under your Codex home and installs the plugin. To uninstall it, run `codex plugin remove codex-usage-capsule@usage-local`.

The in-app view opens on the most recently active session. You can choose a session, explore usage and calls, and change display and pricing preferences. Dashboard costs are estimates. The standalone strip supports verified relay deductions.

Codex manages a local Node.js process for the plugin. Opening or refreshing the dashboard reads local logs on demand without starting an HTTP listener, opening a floating window or making model calls. See [privacy details](SECURITY.md) before sharing screenshots or exports.

## Optional browser dashboard and CLI

With Node.js 22.12+ in PATH, run from the extracted directory. The dashboard listens on `127.0.0.1:48731` by default. Use the URL printed by the first command. The standalone strip and the optional dashboard-managed overlay share one instance, so use only one overlay at a time.

```powershell
node bin/codex-usage-monitor.js ensure
node bin/codex-usage-monitor.js statusline --demo --plain
node bin/codex-usage-monitor.js summary --range 7d --json
node bin/codex-usage-monitor.js stop
```

The original CLI filename is retained for compatibility. Inside a Codex session, `node bin/codex-usage-monitor.js conversation --json` reads `CODEX_THREAD_ID`. Add `--relay` only for a trusted, configured relay. [Status line integrations](docs/statusline-integrations.md).

## Build and test

Use Node.js 22.12+, pnpm 8.15.9 and Python 3.10+. On Windows x64 the build uses the .NET Framework C# compiler for the overlay. Other platforms build only the dashboard and CLI.

```powershell
pnpm install --frozen-lockfile
pnpm run build
pnpm run notices
pnpm test
python -B tests/relay_query_test.py
pnpm run verify:pack
```

Windows only, build the strip independently with `./capsule/build.ps1`. To test the compiled controls using synthetic data run `Start-Process .\capsule\UsageCapsule.exe -ArgumentList '--test','capsule\qa\test.txt' -Wait` and inspect `capsule/qa/test.txt`. See [release instructions](docs/releasing.md) for packaging.

## Credits

An independent community fork of [Codex Usage Monitor](https://github.com/linqopsx/codex-usage-monitor) incorporating work from [CodexCapsule](https://github.com/Shaa-Yyu/CodexCapsule). Unaffiliated with OpenAI. Distributed under [GPL-3.0-only](LICENSE). See [origins and changes](NOTICE.md), the [Capsule MIT notice](capsule/LICENSE) and [dashboard licenses](THIRD_PARTY_NOTICES.txt).
