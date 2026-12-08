# ModelBench

ModelBench 是一个 Windows 置顶悬浮球，用来显示 Agent 的自检结果：**鹈鹕骑自行车的 SVG 动画**和**糖果题的答案与判分**。Agent 通过本机 MCP 领题、独立作答并提交；桌面自动显示最新结果。这不是智商测量，也不是模型身份验证。

## 快速开始

1. 从 [v1.6.0 Release](https://github.com/mrdwy/ModelBench/releases/tag/v1.6.0) 下载 `ModelBench-v1.6.0-windows-x64.zip`，完整解压，双击 `ModelBench.exe`。
2. 在 Agent 中将本地 MCP 启动命令设为**同一个** `ModelBench.exe` 的绝对路径，参数为 `--mcp`。详见 [安装说明](INSTALL.md)。自检不需要 API Key。
3. 在本地 Agent 会话中发送：「用 ModelBench 给当前 Agent 做一次自检，把结果显示到悬浮球。」

**按住球左键**可拖动；**悬停**看结果，移开自动收起；**单击**进入设置。提交后，已展开的预览会自动刷新，收起的球也会更新状态点：浅绿表示通过，橙色表示未通过。桌面未运行时也能提交，启动后会读取上一次结果。

## 两种入口，同一个程序

| 入口 | 功能 |
| --- | --- |
| 双击 `ModelBench.exe` | 启动桌面悬浮球；可选地设置 API，从桌面直接测试外部模型 |
| `ModelBench.exe --mcp` | 以 stdio 方式运行 MCP，不弹桌面窗口；Agent 调用 `start_self_check` 取题、`submit_self_check` 提交 |

桌面 API 设置只在本次会话有效，不会写入 MCP 配置。鹈鹕测试只自动检查 SVG 和动画标记，画面仍需目视确认。自检 HTML 在隔离预览中显示，不执行其中的 JavaScript 或加载外部资源。

## 从源码构建

在 Windows x64 上准备 .NET Framework 4.8、Microsoft Edge WebView2 Runtime 和 NuGet CLI。从仓库根目录执行：

```powershell
nuget install Microsoft.Web.WebView2 -Version 1.0.4314.35 -OutputDirectory .deps -Source https://api.nuget.org/v3/index.json
.\build.ps1
```

构建结果在 `dist`。如果用户 NuGet 缓存里已存在同版本 SDK，可以跳过 `nuget install`。可用 Node.js 运行回归：

```powershell
node .\check-widget.cjs
node .\check-self.cjs
node .\check-mcp.cjs
```

回归使用本机隔离数据和模拟 API，不需要真实 Key。
