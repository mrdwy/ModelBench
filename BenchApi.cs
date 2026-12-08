using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

internal static class BenchApi
{
    internal const string Pelican = "创建一个HTML，内容是SVG绘制一个鹈鹕骑自行车的2D动画，\n你不需要任何测试。";
    internal const string Candy = "在一个黑色的袋子里放有三种口味的糖果，每种糖果有两种不同的形状（圆形和五角星形，不同的形状靠手感可以分辨）。现已知不同口味的糖和不同形状的数量统计如下表。参赛者需要在活动前决定摸出的糖果数目，那么，最少取出多少个糖果才能保证手中同时拥有不同形状的苹果味和桃子味的糖？（同时手中有圆形苹果味匹配五角星桃子味糖果，或者有圆形桃子味匹配五角星苹果味糖果都满足要求）\n形状 | 苹果味 | 桃子味 | 西瓜味\n圆形 | 7 | 9 | 8\n五角星形 | 7 | 6 | 4\n不许联网，自己计算。只回答最少取出的糖果总数，使用一个整数，不要解释。";
    internal const int Cap = 16 * 1024 * 1024;
    internal const int CandyExpected = 29;
    private static readonly HttpClient Client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = Timeout.InfiniteTimeSpan };

    internal static JavaScriptSerializer Json() { return new JavaScriptSerializer { MaxJsonLength = Cap, RecursionLimit = 96 }; }
    internal static object Field(object value, string key)
    {
        var map = value as IDictionary<string, object>; object item;
        return map != null && map.TryGetValue(key, out item) ? item : null;
    }
    internal static string Text(object value, string key) { return Field(value, key) as string ?? ""; }
    private static IEnumerable Items(object value) { return value as IList ?? new object[0]; }

    private static UriBuilder Address(string entered)
    {
        Uri uri;
        if (!Uri.TryCreate(entered.Trim(), UriKind.Absolute, out uri) ||
            (uri.Scheme != "https" && !(uri.Scheme == "http" && uri.IsLoopback)) ||
            uri.UserInfo.Length != 0 || uri.Fragment.Length != 0)
            throw new UserError("请输入 HTTPS API 地址；本机 localhost / 127.0.0.1 可使用 HTTP。地址不能含账号密码或 # 片段。");
        return new UriBuilder(uri);
    }

    internal static Uri Endpoint(string entered, string mode)
    {
        var b = Address(entered);
        string path = b.Path.TrimEnd('/');
        string suffix = mode == "responses" ? "/responses" : "/chat/completions";
        if (path == "") b.Path = "/v1" + suffix;
        else if (path.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)) b.Path = path + suffix;
        else if ((path.EndsWith("/responses", StringComparison.OrdinalIgnoreCase) || path.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)) &&
            !path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            throw new UserError("API 地址与所选接口类型不一致，请检查 /responses 或 /chat/completions。");
        return b.Uri;
    }

    internal static Uri ModelsEndpoint(string entered)
    {
        var b = Address(entered);
        string path = b.Path.TrimEnd('/');
        foreach (string suffix in new [] { "/chat/completions", "/responses" })
            if (path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) { path = path.Substring(0, path.Length - suffix.Length); break; }
        if (path == "") path = "/v1";
        b.Path = path.EndsWith("/models", StringComparison.OrdinalIgnoreCase) ? path : path + "/models";
        return b.Uri;
    }

    internal static void ValidateKey(string key)
    {
        if (key.Length == 0 || key.Length > 4096 || Regex.IsMatch(key, @"[^!-~]")) throw new UserError("请填写有效的 API Key（不能含空白字符）。");
    }

    internal static async Task<string[]> ListModels(string url, string key, CancellationToken ct)
    {
        ValidateKey(key);
        using (var req = new HttpRequestMessage(HttpMethod.Get, ModelsEndpoint(url)))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            object doc = await ReadJson(req, ct, true).ConfigureAwait(false);
            var entries = Field(doc, "data") as IList;
            if (entries == null) throw new UserError("模型列表未返回标准的 data 数组，可继续手填模型 ID。");
            var models = new SortedSet<string>(StringComparer.Ordinal);
            foreach (object entry in entries)
            {
                string id = Text(entry, "id");
                if (id.Length > 0 && id.Length <= 200 && id == id.Trim() && !Regex.IsMatch(id, @"\p{Cc}") && !id.Contains(key)) models.Add(id);
            }
            var result = new string[Math.Min(models.Count, 10000)];
            int i = 0;
            foreach (var id in models) { if (i == result.Length) break; result[i++] = id; }
            return result;
        }
    }

    internal static async Task<ApiOutput> Run(string url, string key, string model, string mode, string prompt, CancellationToken ct)
    {
        ValidateKey(key);
        if (model.Length == 0 || model.Length > 200) throw new UserError("请填写该渠道实际支持的模型 ID。");
        var endpoint = Endpoint(url, mode);
        var body = new Dictionary<string, object> { { "model", model } };
        if (mode == "responses") { body.Add("input", prompt); body.Add("store", false); }
        else { body.Add("messages", new [] { new { role = "user", content = prompt } }); }
        using (var req = new HttpRequestMessage(HttpMethod.Post, endpoint))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            req.Content = new StringContent(Json().Serialize(body), Encoding.UTF8, "application/json");
            var output = Parse(await ReadJson(req, ct, false).ConfigureAwait(false), mode);
            if (key.Length >= 8 && output.Answer.Contains(key)) throw new UserError("模型输出疑似包含密钥回显，未保留或显示结果。");
            return output;
        }
    }

    private static async Task<object> ReadJson(HttpRequestMessage req, CancellationToken ct, bool models)
    {
            using (var resp = await Client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                if (!resp.IsSuccessStatusCode)
                {
                    int code = (int)resp.StatusCode;
                    string reason = code == 401 || code == 403 ? "请检查密钥及渠道权限。" : code == 404 ? (models ? "渠道可能不提供 /models，可手填模型 ID。" : "请检查 API 地址、接口类型及模型 ID。") : code == 429 ? "可能达到限流或余额限制，请检查渠道。" : code >= 300 && code < 400 ? "未跟随重定向，请填写最终接口地址。" : "请检查接口类型或渠道服务状态。";
                    throw new UserError("API 返回 HTTP " + code + "。" + reason);
                }
                if (resp.Content.Headers.ContentLength > Cap) throw new UserError("API 响应超过 16 MiB，已停止读取。");
                using (ct.Register(() => resp.Dispose()))
                using (var input = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using (var data = new MemoryStream())
                {
                    var buf = new byte[16384]; int read;
                    while ((read = await input.ReadAsync(buf, 0, buf.Length, ct).ConfigureAwait(false)) != 0)
                    {
                        if (data.Length + read > Cap) throw new UserError("API 响应超过 16 MiB，已停止读取。");
                        data.Write(buf, 0, read);
                    }
                    ct.ThrowIfCancellationRequested();
                    object doc;
                    try { doc = Json().DeserializeObject(Encoding.UTF8.GetString(data.ToArray()).TrimStart('\uFEFF')); }
                    catch (ArgumentException) { throw new UserError("API 没有返回有效的 JSON。请检查地址是否指向 API，而非网页。"); }
                    catch (InvalidOperationException) { throw new UserError("API 返回的 JSON 无法解析。"); }
                    return doc;
                }
            }
    }

    internal static ApiOutput Parse(object doc, string mode)
    {
        var text = new StringBuilder(); string notice = "";
        if (mode == "responses")
        {
            string status = Text(doc, "status");
            if (status == "failed" || status == "cancelled") throw new UserError("渠道报告生成失败或已取消。");
            if (status == "incomplete") notice = "渠道报告输出不完整。";
            foreach (object output in Items(Field(doc, "output")))
                if (Text(output, "type") == "message")
                    foreach (object part in Items(Field(output, "content")))
                        if (Text(part, "type") == "output_text") text.Append(Text(part, "text"));
            if (text.Length == 0) text.Append(Text(doc, "output_text"));
        }
        else
        {
            foreach (object choice in Items(Field(doc, "choices")))
            {
                if (Text(choice, "finish_reason") == "length") notice = "渠道报告输出达到长度限制。";
                object content = Field(Field(choice, "message"), "content");
                if (content is string) text.Append((string)content);
                else foreach (object part in Items(content))
                    if (Text(part, "type") == "text" || Text(part, "type") == "output_text") text.Append(Text(part, "text"));
                break;
            }
        }
        string answer = text.ToString().Trim();
        if (answer.Length == 0) throw new UserError("未收到模型文本。请确认接口类型，并检查模型是否拒答或输出为空。");
        if (answer.Length > 3 * 1024 * 1024) throw new UserError("模型文本过大（超过 3 MiB 字符上限），未保留或预览。");
        return new ApiOutput { Answer = answer, Notice = notice };
    }

    internal static string ExtractHtml(string text)
    {
        foreach (Match fence in Regex.Matches(text, "```[ \\t]*(?:html)?[ \\t]*\\r?\\n([\\s\\S]*?)```", RegexOptions.IgnoreCase))
        {
            string candidate = HtmlBody(fence.Groups[1].Value);
            if (candidate != null) return candidate;
        }
        return HtmlBody(text);
    }
    private static string HtmlBody(string text)
    {
        var start = Regex.Match(text, @"<!doctype\s+html\b|<html(?=[\s>])", RegexOptions.IgnoreCase);
        var end = Regex.Match(text, @"</html\s*>", RegexOptions.IgnoreCase | RegexOptions.RightToLeft);
        if (start.Success && end.Success && end.Index >= start.Index) return text.Substring(start.Index, end.Index + end.Length - start.Index);
        string plain = text.Trim();
        if (Regex.IsMatch(plain, @"\A<svg(?=[\s>])", RegexOptions.IgnoreCase) && Regex.IsMatch(plain, @"</svg\s*>\z", RegexOptions.IgnoreCase))
            return "<!doctype html><html><meta charset=\"utf-8\"><body style=\"margin:0\">" + plain + "</body></html>";
        return null;
    }
}
internal sealed class ApiOutput { internal string Answer; internal string Notice; }
internal sealed class UserError : Exception { internal UserError(string message) : base(message) {} }
