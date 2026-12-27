# Privacy and security

The standalone Windows strip reads the active Codex application's accessible controls and local session index and logs. It uses them for matching and usage calculations. Local logs may include prompts, answers, tool output and identifiers. Keep them private. Language preferences may be stored under `%LOCALAPPDATA%\CodexUsageMonitor\Capsule`.

The strip does not need a server or model API. The optional browser dashboard listens on loopback with Host, Origin and Sec-Fetch-Site checks. Local processes can access local services. Use a trusted computer and keep the dashboard off public networks. Session titles, exports, diagnostics and screenshots can disclose personal data.

## Codex sidebar

The `--sidebar` installer copies the runtime into `usage-capsule-market` under your Codex home and registers it through the Codex CLI. Keep that directory and the Node.js installation private and trusted. Codex can start the local Node.js MCP process when it loads plugins. The process communicates over standard input and output and scans sessions on request. The embedded dashboard opens no listening port and makes no model requests.

The app-only tools return usage data to the host in tool result metadata. This can include session titles, IDs, project names and usage details. Only use a trusted host. The dashboard can save local display, refresh, pricing and quota preferences shared with the browser dashboard. The embedded tools do not expose relay queries, network settings, update checks or service controls.

## Optional network activity

- With a matching [relay profile](docs/relay.md), the standalone strip automatically connects via SSH to your configured host. It sends a fixed Python query and the conversation and response IDs. The CLI does this only with `conversation --relay`. The query reads the database and returns billing aggregates. Prompt and response text are excluded. Protect the profile, host key file, and identity file. Removing the profile and restarting the strip disables reconciliation.
- The optional browser dashboard can contact codex-reset.com for Reset Radar (including the system timezone) or a configured HTTPS feed when enabled. The original data source is Tibo Reset Radar, CC BY 4.0.
- A manual update check contacts GitHub Releases for this fork. It does not install updates.

Keep the distribution and parent directories writable only by trusted users. Verify release hashes before running unsigned binaries. Do not include real relay profiles, IDs, session logs, service addresses, tokens or private keys in bug reports.

## Reporting a vulnerability

Use GitHub private vulnerability reporting if available. Otherwise open a minimal issue requesting a private reporting channel, with no exploit or personal details. Include the version and a synthetic reproduction in the private report.
