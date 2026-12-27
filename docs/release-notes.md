## 在 Codex 左侧打开用量面板

下载 **codex-usage-capsule-1.6.0-win-x64.zip**，核对 `SHA256SUMS.txt` 后完整解压。使用支持插件应用和自定义边栏的 Codex 桌面端，准备好 Node.js 22.12+ 和支持 `codex plugin` 的 Codex CLI。在解压目录运行

```powershell
node scripts/install-codex-plugin.mjs --no-build --sidebar
```

选择 **更多 → 自定义边栏 → 勾选「用量面板」 → 完成**。没有看到入口时请完全退出并重新打开 Codex。面板提供实时监控、用量统计、调用明细和控制中心。Codex 管理本地 Node.js 进程。面板不另外弹窗，不调用模型，金额按单价估算。

独立浮层仍可单独运行。双击 `capsule\UsageCapsule.exe` 即可，需要 .NET Framework 4.8。美元实扣仅适用于配置了兼容中转站的浮层。程序未签名。

## Open the dashboard in Codex

Verify and extract the **win-x64.zip** asset. With Node.js 22.12+ and the Codex CLI on PATH, run the command above. On compatible desktop versions select **More → Customize sidebar → 用量面板 → Done**. Restart Codex if needed. Browse sessions, calls and cost estimates without a separate window or HTTP service.

For the standalone strip, run `capsule\UsageCapsule.exe` on Windows x64 with .NET Framework 4.8. The unsigned strip works without Node.js. Verified USD deductions require a compatible relay profile. No credentials or relay configuration are included.

[中文说明](https://github.com/pass-ship-it/codex-usage-capsule/blob/v1.6.0/README.zh-CN.md) · [Setup and privacy](https://github.com/pass-ship-it/codex-usage-capsule/blob/v1.6.0/SECURITY.md) · [Credits and licenses](https://github.com/pass-ship-it/codex-usage-capsule/blob/v1.6.0/NOTICE.md)
