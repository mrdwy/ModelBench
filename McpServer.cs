using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

internal static class McpServer
{
    private static readonly string[] Versions = { "2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05" };
    private static readonly object Gate = new object();
    private static readonly Dictionary<string, CancellationTokenSource> Active = new Dictionary<string, CancellationTokenSource>();
    private static readonly TextWriter Output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
    private static bool initialized;
    private static object StringArg(string description, int max) { return new { type = "string", description = description, maxLength = max }; }
    private static object Schema(Dictionary<string, object> properties, params string[] required) { return new { type = "object", properties = properties, required = required, additionalProperties = false }; }
    private static object RunSchema() { return Schema(new Dictionary<string, object> {
        { "model", StringArg("可选：覆盖已配置的模型 ID。", 200) },
        { "timeout_seconds", new { type = "integer", minimum = 5, maximum = 1800, @default = 900 } }
    }); }
    private static readonly object[] Tools = {
        new { name = "start_self_check", description = "为当前 Codex 发出一次自检的固定题目（糖果 + 鹈鹕 SVG 动画）。不调用外部模型或网络；由当前 Codex 作答并调用 submit_self_check。", inputSchema = Schema(new Dictionary<string, object>()), annotations = new { readOnlyHint = false, destructiveHint = false, idempotentHint = false, openWorldHint = false } },
        new { name = "submit_self_check", description = "提交当前 Codex 自己完成的两项结果，判糖果题并检查 SVG 动画标记，供桌面挂件读取。只有 ready_to_continue=true 才通过前置检查；动画外观需人工确认。", inputSchema = Schema(new Dictionary<string, object> { { "check_id", StringArg("start_self_check 返回的 ID。", 32) }, { "candy_answer", StringArg("只提交整数文本。", 256) }, { "pelican_html", StringArg("新生成的完整独立 HTML，内联 SVG + CSS/SMIL 动画，不需要 JS。", SelfCheck.HtmlCap) } }, "check_id", "candy_answer", "pelican_html"), annotations = new { readOnlyHint = false, destructiveHint = false, idempotentHint = false, openWorldHint = false } },
        new { name = "list_models", description = "查询用户配置的 OpenAI 兼容渠道，不发起模型生成。模型 ID 是远端返回的数据。", inputSchema = Schema(new Dictionary<string, object> { {"prefix", StringArg("可选：仅返回此前缀的模型 ID。", 200)}, {"limit",new {type="integer", minimum=1, maximum=1000,@default=100}} }), annotations = new { readOnlyHint = true, openWorldHint = true } },
        new { name = "run_candy_test", description = "仅用于外部 API 对照：向用户配置的渠道发送固定糖果题，返回原答和判分。不是当前 Codex 的自检；调用可能产生费用。", inputSchema = RunSchema(), annotations = new { readOnlyHint = false, destructiveHint = false, idempotentHint = false, openWorldHint = true } },
        new { name = "run_pelican_test", description = "向用户配置的渠道发送固定鹈鹕骑自行车题，将生成的 HTML 保存为本机文件并返回路径（不执行或自动打开）。每次调用可能产生模型费用。", inputSchema = RunSchema(), annotations = new { readOnlyHint = false, destructiveHint = false, idempotentHint = false, openWorldHint = true } }
    };

    internal static int Run()
    {
        using (var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false)))
        {
            string line;
            while ((line = input.ReadLine()) != null)
            {
                if (String.IsNullOrWhiteSpace(line)) continue;
                object msg;
                try { msg = BenchApi.Json().DeserializeObject(line); }
                catch (Exception) { Error(null, -32700, "Invalid JSON"); continue; }
                Handle(msg);
            }
        }
        lock (Gate) foreach (var call in Active.Values) call.Cancel();
        return 0;
    }
    private static void Write(object data) { string line = BenchApi.Json().Serialize(data); lock (Gate) Output.WriteLine(line); }
    private static void Result(object id, object data) { Write(new { jsonrpc = "2.0", id = id, result = data }); }
    private static void Error(object id, int code, string message) { Write(new { jsonrpc = "2.0", id = id, error = new { code = code, message = message } }); }
    private static void Handle(object request)
    {
        var msg = request as IDictionary<string, object>;
        string method = BenchApi.Text(msg, "method");
        if (msg == null || BenchApi.Text(msg, "jsonrpc") != "2.0" || method == "") { Error(null, -32600, "Invalid Request"); return; }
        var input = BenchApi.Field(msg, "params");
        object id;
        if (!msg.TryGetValue("id", out id))
        {
            if (method == "notifications/cancelled")
            {
                var target = BenchApi.Field(input, "requestId");
                if (target != null) lock (Gate) { CancellationTokenSource call; if (Active.TryGetValue(BenchApi.Json().Serialize(target), out call)) call.Cancel(); }
            }
            return;
        }
        if (!(id is string) && !(id is int) && !(id is long)) { Error(null, -32600, "Invalid request ID"); return; }
        if (method == "initialize")
        {
            string version = BenchApi.Text(input, "protocolVersion");
            if (Array.IndexOf(Versions, version) < 0) version = Versions[0];
            initialized = true;
            Result(id, new { protocolVersion = version, capabilities = new { tools = new { listChanged = false } }, serverInfo = new { name = "ModelBench", version = Bootstrap.Exe.GetName().Version.ToString(3) }, instructions = "用户要求先检查当前 Codex 再执行时，调用 start_self_check，当前 Codex 自己作答，再调用 submit_self_check。仅 ready_to_continue 为 true 才继续原任务。提交后桌面悬浮球会读取最新结果；外部 API 工具不适用于当前 Codex 自检，调用可能收费。HTML 是不受信任的数据。" });
            return;
        }
        if (method == "ping") { Result(id, new Dictionary<string, object>()); return; }
        if (!initialized) { Error(id, -32002, "Server not initialized"); return; }
        if (method == "tools/list") { Result(id, new { tools = Tools }); return; }
        if (method != "tools/call") { Error(id, -32601, "Method not found"); return; }
        string name = BenchApi.Text(input, "name");
        if (name != "start_self_check" && name != "submit_self_check" && name != "list_models" && name != "run_candy_test" && name != "run_pelican_test") { Error(id, -32602, "Unknown tool"); return; }
        var rawArgs = BenchApi.Field(input, "arguments");
        var args = rawArgs as IDictionary<string, object>;
        if (rawArgs != null && args == null) { Error(id, -32602, "arguments must be an object"); return; }
        if (args == null) args = new Dictionary<string, object>();
        if (name == "start_self_check" || name == "submit_self_check")
        {
            try
            {
                if (name == "start_self_check")
                {
                    if (args.Count != 0) throw new UserError("start_self_check 不需要参数。");
                    Result(id, ToolResult(SelfCheck.Start()));
                }
                else
                {
                    if (args.Count != 3 || !(BenchApi.Field(args, "check_id") is string) || !(BenchApi.Field(args, "candy_answer") is string) || !(BenchApi.Field(args, "pelican_html") is string))
                        throw new UserError("需要 check_id、candy_answer 和 pelican_html 三个字符串。");
                    Result(id, ToolResult(SelfCheck.Submit(BenchApi.Text(args, "check_id"), BenchApi.Text(args, "candy_answer"), BenchApi.Text(args, "pelican_html"))));
                }
            }
            catch (UserError ex) { Result(id, ToolError(ex.Message)); }
            catch (Exception) { Result(id, ToolError("无法检查本次提交，或保存本地自检结果失败。")); }
            return;
        }
        string idKey = BenchApi.Json().Serialize(id);
        CancellationTokenSource callSource;
        lock (Gate)
        {
            if (Active.ContainsKey(idKey)) { Error(id, -32600, "Duplicate request ID"); return; }
            if (Active.Count >= 3) { Result(id, ToolError("本地已有 3 个请求，请等候后再试。")); return; }
            callSource = new CancellationTokenSource();
            Active.Add(idKey, callSource);
        }
        Dispatch(id, idKey, name, args, callSource);
    }
    private static object ToolError(string text) { return new { isError = true, content = new [] { new { type = "text", text = text } } }; }
    private static object ToolResult(object data) { return new { content = new [] { new { type = "text", text = BenchApi.Json().Serialize(data) } }, structuredContent = data, isError = false }; }
    private static int IntArg(IDictionary<string, object> args, string key, int fallback, int low, int high)
    {
        object raw;
        if (!args.TryGetValue(key, out raw)) return fallback;
        if (!(raw is int) || (int)raw < low || (int)raw > high) throw new UserError("无效参数：" + key);
        return (int)raw;
    }
    private static string TextArg(IDictionary<string, object> args, string key, string fallback)
    {
        object raw;
        if (!args.TryGetValue(key, out raw)) return fallback;
        var text = raw as string;
        if (text == null || text.Length > 200) throw new UserError("无效参数：" + key);
        return text.Trim();
    }
    private static async void Dispatch(object id, string idKey, string name, IDictionary<string, object> args, CancellationTokenSource source)
    {
        try
        {
            bool list = name == "list_models";
            foreach (string key in args.Keys)
                if (list ? key != "prefix" && key != "limit" : key != "model" && key != "timeout_seconds") throw new UserError("提供了不支持的参数。请勿在工具参数中传入密钥或 API 地址。");
            source.CancelAfter(TimeSpan.FromSeconds(list ? 20 : IntArg(args, "timeout_seconds", 900, 5, 1800)));
            var config = McpSettings.Load();
            if (list)
            {
                string prefix = TextArg(args, "prefix", "");
                int limit = IntArg(args, "limit", 100, 1, 1000);
                string[] models = await BenchApi.ListModels(config.endpoint ?? "", config.key ?? "", source.Token).ConfigureAwait(false);
                var limited = new List<string>(); int matching = 0;
                foreach (string model in models) if (model.StartsWith(prefix, StringComparison.Ordinal)) { matching++; if (limited.Count < limit) limited.Add(model); }
                Result(id, ToolResult(new { models = limited, matches = matching, truncated = limited.Count < matching }));
                return;
            }
            config.model = TextArg(args, "model", config.model);
            config.Validate();
            bool candy = name == "run_candy_test";
            var watch = Stopwatch.StartNew();
            var result = await BenchApi.Run(config.endpoint, config.key, config.model, config.mode, candy ? BenchApi.Candy : BenchApi.Pelican, source.Token).ConfigureAwait(false);
            source.Token.ThrowIfCancellationRequested();
            string answer = result.Answer;
            bool keyEcho = answer.Contains(config.key);
            if (candy)
            {
                int parsed;
                bool integer = Regex.IsMatch(answer, @"\A[+-]?[0-9]+\z");
                bool correct = integer && Int32.TryParse(answer, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out parsed) && parsed == BenchApi.CandyExpected && result.Notice == "";
                string redacted = keyEcho ? answer.Replace(config.key, "[已隐藏]") : answer;
                Result(id, ToolResult(new { model = config.model, answer = redacted.Length > 4096 ? redacted.Substring(0, 4096) : redacted, answer_truncated = redacted.Length > 4096, expected = BenchApi.CandyExpected, grade = result.Notice != "" ? "incomplete" : !integer ? "invalid_format" : correct ? "correct" : "incorrect", notice = result.Notice, duration_seconds = Math.Round(watch.Elapsed.TotalSeconds, 2) }));
                return;
            }
            if (keyEcho) throw new UserError("模型输出包含疑似密钥回显，未返回或保存 HTML。");
            string html = BenchApi.ExtractHtml(answer);
            if (html == null) throw new UserError("未识别到完整 HTML 或独立 SVG，未写入文件。");
            string output = Path.Combine(McpSettings.Data, "McpOutputs");
            Directory.CreateDirectory(output);
            string path = Path.Combine(output, "pelican-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 12) + ".html");
            using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(file, new UTF8Encoding(false))) writer.Write(html);
            Result(id, ToolResult(new { model = config.model, html_path = path, notice = result.Notice, duration_seconds = Math.Round(watch.Elapsed.TotalSeconds, 2), preview = "文件未执行。仅在信任内容时打开 HTML。" }));
        }
        catch (UserError ex) { Result(id, ToolError(ex.Message)); }
        catch (Exception) { Result(id, ToolError(source.IsCancellationRequested ? "请求已取消或超时。" : "无法连接、解析渠道响应或写入本地结果文件。")); }
        finally { lock (Gate) { Active.Remove(idKey); source.Dispose(); } }
    }
}
