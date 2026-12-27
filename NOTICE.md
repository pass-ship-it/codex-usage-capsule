# Sources and modifications

Codex Usage Capsule 1.6.0 is an independent derivative distributed under [GPL-3.0-only](LICENSE).

- [Codex Usage Monitor](https://github.com/linqopsx/codex-usage-monitor/tree/d40d40ab33f39c55bfe07dce60f1094af487e932) by linqopsx and contributors, v1.4.0, GPL-3.0-only. Source of the dashboard, backend, CLI and plugin foundation.
- [CodexCapsule](https://github.com/Shaa-Yyu/CodexCapsule/tree/0d8980c907a905e2e1a1e370088971d22eb712b6) by Shaa-Yyu, copyright 2026, [MIT](capsule/LICENSE). Source of Windows overlay components, local usage parsing, and localization. The original MIT notice is retained.
- The dashboard incorporates other libraries and icons under their respective [licenses](THIRD_PARTY_NOTICES.txt).

On 2026-12-27 pass-ship-it prepared this modified distribution. Changes include integrating the Windows overlay, implementing conversation selection, native rendering, usage and context details, optional SSH reconciliation, changing startup behavior and update links, and adding build scripts, tests and documentation. Earlier entries in [CHANGELOG.md](CHANGELOG.md) refer to the upstream project.

Version 1.6.0 adds a Codex sidebar entry, an embedded dashboard with a local MCP server, a plugin installer and related tests. The Windows release includes the corresponding source and build instructions. Source for this version is also available at [v1.6.0](https://github.com/pass-ship-it/codex-usage-capsule/tree/v1.6.0). This release is independent of OpenAI and the upstream maintainers.
