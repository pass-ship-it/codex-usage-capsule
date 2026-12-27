# Privacy and security

The standalone Windows strip reads the active Codex application's accessible controls and local session index and logs. It uses them for matching and usage calculations. Local logs may include prompts, answers, tool output and identifiers. Keep them private. Language preferences may be stored under `%LOCALAPPDATA%\CodexUsageMonitor\Capsule`.

The strip does not need a server or model API. The optional dashboard listens on loopback with Host, Origin and Sec-Fetch-Site checks. Local processes can access local services. Use a trusted computer and keep the dashboard off public networks. Session titles, exports, diagnostics and screenshots can disclose personal data.

## Optional network activity

- With a matching [relay profile](docs/relay.md), the standalone strip automatically connects via SSH to your configured host. It sends a fixed Python query and the conversation and response IDs. The CLI does this only with `conversation --relay`. The query reads the database and returns billing aggregates. Prompt and response text are excluded. Protect the profile, host key file, and identity file. Removing the profile and restarting the strip disables reconciliation.
- The optional dashboard can contact codex-reset.com for Reset Radar (including the system timezone) or a configured HTTPS feed when enabled. The original data source is Tibo Reset Radar, CC BY 4.0.
- A manual update check contacts GitHub Releases for this fork. It does not install updates.

Keep the distribution and parent directories writable only by trusted users. Verify release hashes before running unsigned binaries. Do not include real relay profiles, IDs, session logs, service addresses, tokens or private keys in bug reports.

## Reporting a vulnerability

Use GitHub private vulnerability reporting if available. Otherwise open a minimal issue requesting a private reporting channel, with no exploit or personal details. Include the version and a synthetic reproduction in the private report.
