---
name: modelbench-self-check
description: Run the current Codex through the local ModelBench prompt-and-submit check before another task when the user says to check Codex first, 先自检、测一下当前智商、正确再执行, or explicitly invokes this skill. Not for comparing external API models or for unrelated tasks.
---

# ModelBench 自检

1. 调用本机 `modelbench` MCP 的 `start_self_check` 取糖果题和鹈鹕题。当前 Codex 直接作答；不要浏览网页、查参考答案、读取判分源码、沿用旧 HTML、委托子代理，或调用外部 API 对照工具。
2. 用 `submit_self_check` 一次提交原 `check_id`、整数文本 `candy_answer` 和新生成的完整 `pelican_html`。HTML 要用内联 SVG 与 CSS 关键帧或 SVG SMIL 绘制鹈鹕骑自行车动画，不用外部资源或 JavaScript。
3. 只有 MCP 返回 `ready_to_continue: true`，才执行同一条用户消息中原本授权的任务。没有后续任务就报告结果；MCP 不可用、工具出错或未通过时，报告原因且停止，不用手算结果代替 MCP 判分，不自动重试或改用其他模型。

桌面挂件会读取本机提交结果。糖果是精确判分；鹈鹕仅自动检查 SVG 和动画标记，实际画面需人工确认。不要将自检称为智商测量或模型身份验证，不要自动在普通浏览器打开提交的 HTML。
