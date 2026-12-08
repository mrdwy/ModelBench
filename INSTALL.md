# 安装与配置

## Windows 桌面

1. 确认系统为 Windows x64，已安装 [.NET Framework 4.8](https://dotnet.microsoft.com/download/dotnet-framework/net48) 或兼容的更高版本，以及 [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/#download-section)。
2. 下载 Release 的 `ModelBench-v1.6.0-windows-x64.zip`，解压到固定目录，例如 `C:\Tools\ModelBench`。不要在压缩包内直接运行，也不要单独移动 EXE。三个 WebView2 DLL 必须与 EXE 保持在同一目录。
3. 如果已有旧版在运行，先退出；再双击新版 `ModelBench.exe`。启动时悬浮球默认在主屏幕右侧，可按住左键拖动。

## 接入 Codex 或其他 Agent

在 **与悬浮球同一台 Windows 电脑、同一个 Windows 用户** 下启动 Agent。选择本地 **stdio** MCP，命令是解压目录下的 `ModelBench.exe`，参数是 `--mcp`，不要填 URL 或 API Key。

Codex 可在用户 `config.toml` 中配置以下内容，路径用实际解压位置替换。若已有 `[mcp_servers.modelbench]`，请改原来的 `command` 和 `args`，不要重复添加。

```toml
[mcp_servers.modelbench]
command = 'C:\Tools\ModelBench\ModelBench.exe'
args = ["--mcp"]
```

也可以用 Codex CLI 添加（已有同名条目时，建议按上面的办法编辑）：

```powershell
codex mcp add modelbench -- 'C:\Tools\ModelBench\ModelBench.exe' --mcp
codex mcp get modelbench
```

重启 Agent 后开本地会话，发送：「用 ModelBench 自检，自己完成糖果题和鹈鹕动画，通过 MCP 提交，把结果展示到悬浮球。」Codex 用户还可选装本仓库 `skills/modelbench-self-check`，将该目录放到 `~/.codex/skills/`。

Codex 的配置字段和命令见 [官方 MCP 文档](https://developers.openai.com/codex/mcp)。

## 排查

- **双击没打开窗口**：确认运行的是完整解压目录里的 `ModelBench.exe`，DLL 都在同一目录。如果 Windows 或组织策略明确拦截，请先核对文件来源与管理员策略，不要关闭安全防护。
- **MCP 未加载**：核对命令是否使用绝对路径，参数是否为 `--mcp`，然后重启 Agent。旧版 `ModelBench.Mcp.exe` 不再需要。
- **球上没有结果**：确认 Agent 调用了 `submit_self_check` 且工具返回成功。默认结果保存在当前用户的 `%LOCALAPPDATA%\ModelBench\SelfChecks`；桌面和 MCP 应使用同一份本地目录。
- **想从桌面直接调 API**：单击球进入设置，填写地址、Key、接口格式和模型 ID（也可用「拉取模型」），点击「应用设置」。这与 Agent 自检是两条独立流程。
