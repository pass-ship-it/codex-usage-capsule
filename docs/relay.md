# Optional relay billing / 可选的中转站对账

普通用户无需配置。仅支持与下述 Relay Kit 2.0 数据结构兼容、且你有权查询的服务器。OpenAI 订阅用户的百分比额度不能直接换算成美元。此功能会将对话 ID、响应 ID 和固定的 Python 查询脚本通过 SSH 发送到你指定的主机，不发送聊天正文。独立浮层会在服务商匹配时自动查询，CLI 仅在显式使用 `conversation --relay` 时查询。配置文件和私钥不要上传。

The adapter expects a trusted **Codex Relay Kit 2.0** host running Python 3 with SQLite. The remote user must be able to inspect the Docker volume `codex-relay-kit-data` and read its `store.db`. Review [the query](../backend/relay-query.py) and [security notes](../SECURITY.md) first. Use an account with narrowly scoped permissions. Docker daemon access can amount to root access. Do not grant unrestricted Docker access just for monitoring. The query uses SQLite read-only mode and returns aggregate totals.

On Windows install the system OpenSSH client. Verify the server's host key independently and prepare a trusted known-hosts file. Use an existing dedicated identity for non-interactive SSH. Keep both files outside this checkout. The profile accepts absolute paths without spaces, quotes or percent signs.

Create `data/relay.json` in the distribution root, **one directory above** `capsule/` alongside `package.json` (the full path is `<root>/data/relay.json`). Replace every placeholder. Use the local session's `model_provider` name for `overlayProvider`.

```json
{
  "destination": "monitor@relay.example.org",
  "identity": "C:/Keys/relay",
  "knownHosts": "C:/Keys/known_hosts",
  "overlayProvider": "your-provider"
}
```

Restart the strip. It only reconciles matching providers. The CLI reads the profile in its own installation directory when explicitly invoked with `node bin/codex-usage-monitor.js conversation --relay --json`. Do not run that command for an unrelated provider. Remove the profile and restart to opt out.

The query pairs local response IDs to unique request and reservation records, then sums verified weekly USD deductions. It can include additional successful requests tied to the same verified chat, key and relay session. That subtotal is already included. The value is a relay quota deduction, not an OpenAI invoice. Missing IDs, ambiguous matches, timeouts or an incompatible schema can yield partial, previous, or unavailable values.
