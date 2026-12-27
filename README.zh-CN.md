# Codex Usage Capsule

[English](README.md) · [下载 Windows 版](https://github.com/pass-ship-it/codex-usage-capsule/releases/latest) · [隐私说明](SECURITY.md)

在 Codex 桌面端的模型选择器旁显示当前对话的轮数、步数、生成速度和上下文占比。切换对话时自动跟随。悬停查看详情，单击固定，再次单击取消固定。

![使用模拟扣费数据的状态条](docs/status-strip.png)

## 快速使用

1. 在装有 .NET Framework 4.8 的 Windows x64 电脑上打开 Codex，进入一段已经收到回复的对话。
2. 在 [Releases](https://github.com/pass-ship-it/codex-usage-capsule/releases) 下载文件名以 `win-x64.zip` 结尾的压缩包。可在 PowerShell 运行 `Get-FileHash .\codex-usage-capsule-1.5.0-win-x64.zip`，与 `SHA256SUMS.txt` 中的值核对。
3. 完整解压到自己可写的目录，双击 **`capsule\UsageCapsule.exe`**。程序未做数字签名。单独使用浮层无需安装 Node.js 或注册插件。

右键状态条或系统托盘图标可切换语言和退出。切到其他应用时状态条隐藏，关闭全部 Codex 窗口后稍等片刻会自动退出。没有开机自启或会话启动钩子。浮层通过 Windows UI 自动化识别输入区，运行时有一个独立进程，不会修改 Codex 客户端。

看不到状态条时，先加宽窗口或收起侧栏，再看托盘提示。底栏空间不足、对话重名、本地记录缺失和客户端界面更新都可能导致无法识别。

## 关于费用

- **普通用户**可直接使用。中间显示「— 未配置中转」。悬停后，如果本地对话记录有账号额度快照，可查看剩余百分比和重置时间。
- **兼容的中转站**可以[自行配置只读对账](docs/relay.md)。中间显示这段对话从中转站周额度中实际扣减的美元金额。「部分」仅包含已核对的金额，「上次」代表之前的读数。
- 账号额度百分比不会折算成美元。面板里的 API 价格估算与中转实扣分开计算。浮层自身不会调用模型。

[未配置中转的示例](docs/no-relay.png) · [启用中转的示例](docs/relay.png) · 示意数据均由测试生成。

## 可选的面板和插件

安装 Node.js 22.12 或更高版本后，在解压目录执行以下命令。浏览器打开第一条命令返回的本地地址，默认是 `http://127.0.0.1:48731/`。独立浮层和面板管理的浮层共享一个实例，一次选用一种即可。

```powershell
node bin/codex-usage-monitor.js ensure
node bin/codex-usage-monitor.js statusline --demo --plain
node bin/codex-usage-monitor.js summary --range 7d --json
node bin/codex-usage-monitor.js stop
```

要注册本地插件，可执行 `node scripts/install-codex-plugin.mjs --no-build --name codex-usage-capsule --register`，再到 Codex 插件页启用。该命令会复制运行文件并更新本地插件市场。在 Codex 会话内执行 `node bin/codex-usage-monitor.js conversation --json` 可通过环境变量 `CODEX_THREAD_ID` 查询当前对话。只在配置可信中转站后才使用 `--relay`。

[源码构建和测试](README.md#build-and-test) · [打包说明](docs/releasing.md) · [更新记录](CHANGELOG.md)

本项目是 [Codex Usage Monitor](https://github.com/linqopsx/codex-usage-monitor) 的独立社区分支，整合了 [CodexCapsule](https://github.com/Shaa-Yyu/CodexCapsule) 的部分代码，与 OpenAI 无隶属关系。整体按 [GPL-3.0-only](LICENSE) 分发，保留 [MIT 声明](capsule/LICENSE) 和[第三方许可](THIRD_PARTY_NOTICES.txt)。详见[来源与修改记录](NOTICE.md)。
