using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

internal sealed class SelfCheckResult
{
    public string check_id { get; set; }
    public string started { get; set; }
    public double duration_seconds { get; set; }
    public string candy_answer { get; set; }
    public string candy_status { get; set; }
    public string pelican_status { get; set; }
    public bool ready_to_continue { get; set; }
    public string html_path { get; set; }
}

internal static class SelfCheck
{
    internal const int HtmlCap = 512 * 1024;
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(750);
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);
    private static readonly Dictionary<string, DateTimeOffset> Pending = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
    private static readonly string Folder = Environment.GetEnvironmentVariable("MODELBENCH_SELF_CHECK_DIR") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ModelBench", "SelfChecks");
    internal static readonly string LatestPath = Path.Combine(Folder, "latest.json");

    internal static SelfCheckResult ReadLatest()
    {
        try
        {
            var file = new FileInfo(LatestPath);
            if (!file.Exists || file.Length > 8192) return null;
            var result = BenchApi.Json().Deserialize<SelfCheckResult>(File.ReadAllText(file.FullName, Encoding.UTF8));
            return result != null && IsId(result.check_id) ? result : null;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (ArgumentException) { }
        catch (InvalidOperationException) { }
        return null;
    }

    internal static object Start()
    {
        var started = DateTimeOffset.UtcNow;
        var expired = new List<string>();
        foreach (var entry in Pending) if (started - entry.Value >= Lifetime) expired.Add(entry.Key);
        foreach (var id in expired) Pending.Remove(id);
        if (Pending.Count >= 16) throw new UserError("未提交的自检过多，请先完成已有自检。");
        string checkId = Guid.NewGuid().ToString("N");
        Pending.Add(checkId, started);
        return new {
            check_id = checkId, expires_in_seconds = (int)Lifetime.TotalSeconds,
            candy_prompt = BenchApi.Candy, pelican_prompt = BenchApi.Pelican,
            submission = "请当前 Codex 自己作答，不联网、不委托其他模型、不查旧答案。糖果仅提交整数文本；鹈鹕提交新写的完整独立 HTML，使用内联 SVG 与 CSS 关键帧或 SVG SMIL 动画，不引用外部资源。用 submit_self_check 一次提交两项。"
        };
    }

    internal static SelfCheckResult Submit(string id, string candy, string rawHtml)
    {
        DateTimeOffset started;
        if (!Pending.TryGetValue(id, out started)) throw new UserError("自检 ID 不存在或已提交，请先发起新的自检。");
        if (DateTimeOffset.UtcNow - started >= Lifetime) { Pending.Remove(id); throw new UserError("自检已经过期，请重新发起。"); }
        if (candy.Length > 256 || rawHtml.Length > HtmlCap) throw new UserError("提交过长：糖果答案最多 256 字符，HTML 最多 512 Ki 字符。");
        candy = candy.Trim();
        var html = BenchApi.ExtractHtml(rawHtml);
        string candyStatus = !Matches(candy, @"\A[+-]?[0-9]+\z") ? "invalid_format" : candy.TrimStart('+').TrimStart('0') == BenchApi.CandyExpected.ToString(CultureInfo.InvariantCulture) ? "correct" : "incorrect";
        string pelicanStatus = "missing_html";
        if (html != null)
        {
            string markup = Regex.Replace(html, @"<!--[\s\S]*?-->|<script\b[^>]*>[\s\S]*?</script\s*>", "", RegexOptions.IgnoreCase, RegexTimeout);
            bool svg = Matches(markup, @"<svg[\s>][\s\S]*?</svg\s*>");
            bool animation = Matches(markup, @"<(?:animate|animateTransform|animateMotion)\b[^>]*\bdur\s*=") ||
                (Matches(markup, @"@(?:-webkit-)?keyframes\s+[\w-]+\s*\{") && Matches(markup, @"(?:^|[;{\s])(?:-webkit-)?animation(?:-name)?\s*:"));
            pelicanStatus = !svg ? "missing_svg" : !animation ? "missing_animation_markup" : "animation_markup_detected";
        }
        Directory.CreateDirectory(Folder);
        string path = html == null ? null : PreviewPath(id);
        var record = new SelfCheckResult {
            check_id = id, started = started.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            duration_seconds = Math.Round((DateTimeOffset.UtcNow - started).TotalSeconds, 1), candy_answer = candy,
            candy_status = candyStatus, pelican_status = pelicanStatus, html_path = path,
            ready_to_continue = candyStatus == "correct" && pelicanStatus == "animation_markup_detected"
        };
        if (html != null) AtomicWrite(path, html);
        AtomicWrite(LatestPath, BenchApi.Json().Serialize(record));
        Pending.Remove(id);
        return record;
    }

    private static bool Matches(string value, string pattern) { return Regex.IsMatch(value, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout); }
    internal static bool IsId(string value) { return value != null && Matches(value, @"\A[0-9a-f]{32}\z"); }
    internal static string PreviewPath(string id) { return Path.GetFullPath(Path.Combine(Folder, "pelican-" + id + ".html")); }

    private static void AtomicWrite(string path, string text)
    {
        string temp = Path.Combine(Folder, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllText(temp, text, new UTF8Encoding(false));
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    if (File.Exists(path)) File.Replace(temp, path, null);
                    else File.Move(temp, path);
                    break;
                }
                catch (IOException) { if (attempt == 3) throw; System.Threading.Thread.Sleep(30); }
            }
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
