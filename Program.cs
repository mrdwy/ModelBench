using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

[assembly: AssemblyTitle("ModelBench · 模型测试台")]
[assembly: AssemblyDescription("Windows 桌面模型测试台 · 鹦鹉测试与糖果测试")]
[assembly: AssemblyVersion("1.6.0.0")]
[assembly: AssemblyFileVersion("1.6.0.0")]

internal static class Bootstrap
{
    internal static readonly Assembly Exe = Assembly.GetExecutingAssembly();
    internal static readonly string Data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ModelBench");
    [STAThread] private static int Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--mcp") return McpServer.Run();
        if (args.Length != 0) return 2;
        return RunDesktop();
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static int RunDesktop()
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        try { Application.Run(new FloatingBall()); return 0; }
        catch (Exception ex) { MessageBox.Show("无法启动 ModelBench。请先完整解压程序目录，保留 EXE 旁边的三个 WebView2 DLL，并确认 Windows 已安装 .NET Framework 4.8 和 Microsoft Edge WebView2 Runtime。\n\n" + ex.GetBaseException().Message, "ModelBench", MessageBoxButtons.OK, MessageBoxIcon.Error); return 1; }
    }
    internal static byte[] Bytes(string name)
    {
        using (var stream = Exe.GetManifestResourceStream(name))
        using (var buffer = new MemoryStream()) { stream.CopyTo(buffer); return buffer.ToArray(); }
    }
}

internal sealed class BenchWindow : Form
{
    private const string Ui = "https://modelbench.local/";
    private const string Preview = "https://animation.modelbench.local/";
    private const string MainPolicy = "default-src 'none'; style-src 'self'; script-src 'self'; img-src 'self' data:; frame-src https://animation.modelbench.local; form-action 'none'; base-uri 'none'; frame-ancestors 'none'";
    private const string PreviewPolicy = "sandbox allow-scripts; default-src 'none'; script-src 'unsafe-inline' blob:; style-src 'unsafe-inline'; img-src data: blob:; media-src data: blob:; font-src data:; connect-src 'none'; frame-src 'none'; form-action 'none'; base-uri 'none'; worker-src 'none'; frame-ancestors https://modelbench.local";
    private const string SelfCheckPolicy = "sandbox; default-src 'none'; style-src 'unsafe-inline'; img-src data:; form-action 'none'; base-uri 'none'; frame-ancestors https://modelbench.local";
    private readonly WebView2 web = new WebView2();
    private readonly Label waiting = new Label();
    private readonly Dictionary<string, byte[]> assets = new Dictionary<string, byte[]> {
        {"index.html", Bootstrap.Bytes("index.html")}, {"ui.js", Bootstrap.Bytes("ui.js")}, {"ui.css", Bootstrap.Bytes("ui.css")}, {"reference.html", Bootstrap.Bytes("reference.html")}
    };
    private readonly Dictionary<string, string> htmlById = new Dictionary<string, string>();
    private readonly Queue<string> previewOrder = new Queue<string>();
    private readonly Queue<string> selfPreviewOrder = new Queue<string>();
    private SelfCheckResult latestSelfCheck;
    private CancellationTokenSource active;
    private CancellationTokenSource listing;
    private bool closing;
    private bool compact = true;
    private bool pageReady;
    private bool settingsOnReady;
    private bool settingsTopMost = true;
    private readonly Action collapse;
    private readonly Action openSettings;

    protected override bool ShowWithoutActivation { get { return compact; } }

    internal BenchWindow(Action collapse, Action openSettings)
    {
        this.collapse = collapse;
        this.openSettings = openSettings;
        Text = "ModelBench · 模型测试台";
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        BackColor = Color.FromArgb(247, 245, 239);
        TopMost = true;
        waiting.Dock = DockStyle.Fill; waiting.TextAlign = ContentAlignment.MiddleCenter;
        waiting.Text = "正在启动模型测试台…";
        waiting.Font = new Font("Microsoft YaHei UI", 11);
        web.Dock = DockStyle.Fill;
        web.DefaultBackgroundColor = BackColor;
        Controls.Add(web); Controls.Add(waiting); waiting.BringToFront();
        Shown += StartWeb;
    }

    internal void ShowPanel(Rectangle anchor, Rectangle area, int dpi)
    {
        compact = true;
        settingsOnReady = false;
        FormBorderStyle = FormBorderStyle.None;
        TopMost = true;
        MinimumSize = new Size(0, 0);
        Bounds = PanelBounds(anchor, area, dpi);
        if (pageReady) Post(new { type = "size", compact = true });
        if (!Visible) Show();
    }

    internal static Rectangle PanelBounds(Rectangle anchor, Rectangle area, int dpi)
    {
        double scale = dpi / 96.0;
        int gap = Math.Max(1, (int)(6 * scale)), desired = (int)(322 * scale);
        int left = anchor.Left - area.Left - gap, right = area.Right - anchor.Right - gap;
        bool useLeft = left >= desired || left >= right;
        int width = Math.Min(desired, Math.Max(1, useLeft ? left : right));
        int height = Math.Min((int)(254 * scale), Math.Max(1, area.Height));
        int x = useLeft ? anchor.Left - width - gap : anchor.Right + gap;
        var size = new Size(width, height);
        return new Rectangle(FloatingBall.ClampLocation(new Point(x, anchor.Top), size, area), size);
    }

    internal void ShowSettings(Rectangle area, int dpi)
    {
        compact = false;
        settingsOnReady = !pageReady;
        FormBorderStyle = FormBorderStyle.Sizable;
        if (WindowState != FormWindowState.Normal) WindowState = FormWindowState.Normal;
        TopMost = settingsTopMost;
        double scale = dpi / 96.0;
        int width = Math.Min((int)(1100 * scale), Math.Max(1, area.Width - 24));
        int height = Math.Min((int)(780 * scale), Math.Max(1, area.Height - 24));
        MinimumSize = new Size(Math.Min((int)(425 * scale), width), Math.Min((int)(350 * scale), height));
        Bounds = new Rectangle(area.Left + (area.Width - width) / 2, area.Top + (area.Height - height) / 2, width, height);
        if (!Visible) Show();
        Activate();
        if (pageReady) Post(new { type = "size", compact = false, top = TopMost, openSettings = true });
    }

    internal void HideToBall()
    {
        settingsOnReady = false;
        if (pageReady && !compact) Post(new { type = "size", compact = true });
        compact = true;
        Hide();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; if (!compact) collapse(); }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !closing)
        {
            closing = true;
            if (active != null) active.Cancel();
            if (listing != null) listing.Cancel();
        }
        base.Dispose(disposing);
    }

    private async void StartWeb(object sender, EventArgs args)
    {
        try
        {
            var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Bootstrap.Data, "WebView"),
                    new CoreWebView2EnvironmentOptions("--disable-background-networking --no-pings"));
            if (closing) return;
            await web.EnsureCoreWebView2Async(env);
            if (closing) return;
            var core = web.CoreWebView2;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsBuiltInErrorPageEnabled = false;
            core.NavigationStarting += delegate(object s, CoreWebView2NavigationStartingEventArgs e) { e.Cancel = e.Uri != Ui + "index.html"; };
            core.FrameNavigationStarting += delegate(object s, CoreWebView2NavigationStartingEventArgs e) { e.Cancel = !IsPreview(e.Uri) && e.Uri != "about:blank"; };
            core.NewWindowRequested += delegate(object s, CoreWebView2NewWindowRequestedEventArgs e) { e.Handled = true; };
            core.PermissionRequested += delegate(object s, CoreWebView2PermissionRequestedEventArgs e) { e.State = CoreWebView2PermissionState.Deny; };
            core.DownloadStarting += delegate(object s, CoreWebView2DownloadStartingEventArgs e) { e.Cancel = true; e.Handled = true; };
            core.LaunchingExternalUriScheme += delegate(object s, CoreWebView2LaunchingExternalUriSchemeEventArgs e) { e.Cancel = true; };
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
            core.WebResourceRequested += Serve;
            core.WebMessageReceived += OnMessage;
            core.NavigationCompleted += delegate(object s, CoreWebView2NavigationCompletedEventArgs e)
            {
                if (e.IsSuccess) { waiting.Visible = false; web.BringToFront(); }
                else if (waiting.Visible) waiting.Text = "界面加载失败：" + e.WebErrorStatus;
            };
            core.Navigate(Ui + "index.html");
        }
        catch (Exception ex) { if (!closing) waiting.Text = "无法加载界面。请检查 Microsoft Edge WebView2 Runtime。\n\n" + ex.GetBaseException().Message; }
    }

    private bool IsPreview(string uri)
    {
        if (uri == Preview + "reference.html") return true;
        return uri.StartsWith(Preview, StringComparison.Ordinal) && htmlById.ContainsKey(uri.Substring(Preview.Length));
    }
    private void Serve(object sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        var env = web.CoreWebView2.Environment;
        var url = e.Request.Uri;
        byte[] bytes = null; string mime = "text/html"; string policy = PreviewPolicy;
        if (e.Request.Method == "GET" && url.StartsWith(Ui, StringComparison.Ordinal))
        {
            string path = url.Substring(Ui.Length);
            if (path == "index.html" || path == "ui.js" || path == "ui.css")
            {
                bytes = assets[path]; policy = MainPolicy;
                if (path == "ui.js") mime = "text/javascript";
                if (path == "ui.css") mime = "text/css";
            }
        }
        else if (e.Request.Method == "GET" && IsPreview(url))
        {
            string path = url.Substring(Preview.Length);
            bytes = path == "reference.html" ? assets[path] : Encoding.UTF8.GetBytes(htmlById[path]);
            if (path.StartsWith("self-", StringComparison.Ordinal)) policy = SelfCheckPolicy;
        }
        if (bytes == null)
            e.Response = env.CreateWebResourceResponse(new MemoryStream(new byte[0]), 403, "Blocked", "Cache-Control: no-store\r\nContent-Type: text/plain");
        else
            e.Response = env.CreateWebResourceResponse(new MemoryStream(bytes, false), 200, "OK", "Content-Type: " + mime + "; charset=utf-8\r\nContent-Security-Policy: " + policy + "\r\nX-Content-Type-Options: nosniff\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nPermissions-Policy: camera=(), microphone=(), geolocation=(), display-capture=(), usb=(), serial=(), bluetooth=()");
    }
    private void Post(object data)
    {
        if (!closing && web.CoreWebView2 != null) web.CoreWebView2.PostWebMessageAsJson(BenchApi.Json().Serialize(data));
    }
    internal bool UpdateSelfCheck(SelfCheckResult result)
    {
        if (closing) return false;
        if (latestSelfCheck != null && latestSelfCheck.check_id == result.check_id) return true;
        if (pageReady && !PostSelfCheck(result)) return false;
        latestSelfCheck = result;
        return true;
    }
    private bool PostSelfCheck(SelfCheckResult result)
    {
        try
        {
            string id = "";
            if (!String.IsNullOrEmpty(result.html_path))
            {
                id = "self-" + result.check_id + ".html";
                if (!htmlById.ContainsKey(id))
                {
                    var preview = new FileInfo(SelfCheck.PreviewPath(result.check_id));
                    if (!preview.Exists || preview.Length > SelfCheck.HtmlCap * 4) return false;
                    var html = File.ReadAllText(preview.FullName, Encoding.UTF8);
                    if (html.Length > SelfCheck.HtmlCap) return false;
                    htmlById[id] = html;
                    selfPreviewOrder.Enqueue(id);
                    while (selfPreviewOrder.Count > 10) htmlById.Remove(selfPreviewOrder.Dequeue());
                }
            }
            Post(new { type = "selfCheck", result = result, previewId = id });
            return true;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (ArgumentException) { }
        catch (InvalidOperationException) { }
        return false;
    }
    private async void OnMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (closing || e.Source != Ui + "index.html") return;
        object msg;
        try { msg = BenchApi.Json().DeserializeObject(e.WebMessageAsJson); } catch (Exception) { return; }
        string action = BenchApi.Text(msg, "action");
        if (action == "ready")
        {
            pageReady = true;
            Post(new { type = "init", top = TopMost, compact = compact, openSettings = settingsOnReady, pelican = BenchApi.Pelican, candy = BenchApi.Candy });
            settingsOnReady = false;
            if (latestSelfCheck != null && !PostSelfCheck(latestSelfCheck)) latestSelfCheck = null;
            return;
        }
        if (action == "pin" && !compact) { TopMost = settingsTopMost = !TopMost; Post(new { type = "pin", top = TopMost }); return; }
        if (action == "size")
        {
            if (compact && Visible) openSettings();
            else if (!compact) collapse();
            return;
        }
        if (action == "cancel") { if (active != null) active.Cancel(); return; }
        if (action == "listModels")
        {
            int requestId;
            if (!Int32.TryParse(BenchApi.Text(msg, "requestId"), out requestId)) return;
            if (listing != null) listing.Cancel();
            var call = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            listing = call;
            var models = new string[0]; string errorText = "";
            try { models = await BenchApi.ListModels(BenchApi.Text(msg, "endpoint").Trim(), BenchApi.Text(msg, "key").Trim(), call.Token); }
            catch (UserError ex) { errorText = ex.Message; }
            catch (Exception) { errorText = call.IsCancellationRequested ? "拉取超时，可重试或手填模型 ID。" : "无法拉取模型，请检查地址、网络或证书。也可手填模型 ID。"; }
            finally { if (listing == call) listing = null; call.Dispose(); }
            Post(new { type = "models", requestId = requestId, models = models, error = errorText });
            return;
        }
        if (action == "openSource" || action == "saveHtml")
        {
            string id = BenchApi.Text(msg, "id"); string html;
            if (id == "reference.html") html = Encoding.UTF8.GetString(assets["reference.html"]);
            else if (!htmlById.TryGetValue(id, out html)) return;
            if (action == "openSource") { Post(new { type = "source", id = id, html = html }); return; }
            using (var dialog = new SaveFileDialog { Filter = "HTML 文件 (*.html)|*.html", DefaultExt = "html", AddExtension = true, FileName = id == "reference.html" ? "pelican-reference.html" : "pelican-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".html", Title = "保存原始 HTML（在外部浏览器打开时不受本应用的预览限制）" })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                try { File.WriteAllText(dialog.FileName, html, new UTF8Encoding(false)); Post(new { type = "toast", text = "HTML 已保存。请只在外部浏览器打开您信任的源码。" }); }
                catch (Exception) { Post(new { type = "toast", text = "保存失败，请检查文件权限后重试。" }); }
            }
            return;
        }
        if (action != "run" || active != null) return;
        string kind = BenchApi.Text(msg, "kind"), mode = BenchApi.Text(msg, "mode");
        if ((kind != "pelican" && kind != "candy") || (mode != "chat" && mode != "responses")) return;
        string model = BenchApi.Text(msg, "model").Trim();
        var run = new CancellationTokenSource(TimeSpan.FromMinutes(30));
        active = run;
        var started = DateTimeOffset.Now;
        var timer = Stopwatch.StartNew();
        string answer = "", htmlId = "", notice = "", error = "", state = "ok";
        try
        {
            var response = await BenchApi.Run(BenchApi.Text(msg, "endpoint"), BenchApi.Text(msg, "key").Trim(), model, mode, kind == "pelican" ? BenchApi.Pelican : BenchApi.Candy, run.Token);
            run.Token.ThrowIfCancellationRequested();
            answer = response.Answer; notice = response.Notice;
            if (kind == "pelican")
            {
                string html = BenchApi.ExtractHtml(answer);
                if (html == null) { state = "format"; notice = (notice + " 未识别到完整 HTML 或独立 SVG，可查看模型原文。").Trim(); }
                else
                {
                    htmlId = Guid.NewGuid().ToString("N") + ".html";
                    htmlById.Add(htmlId, html); previewOrder.Enqueue(htmlId);
                    while (previewOrder.Count > 10) htmlById.Remove(previewOrder.Dequeue());
                    answer = "";
                }
            }
            else if (notice != "") state = "format";
        }
        catch (UserError ex) { state = "error"; error = ex.Message; }
        catch (Exception)
        {
            state = run.IsCancellationRequested ? "cancelled" : "error";
            error = run.IsCancellationRequested ? "已取消，或已达到 30 分钟等待上限。" : "无法连接或读取接口。请检查地址、网络、代理或证书。";
        }
        finally
        {
            active = null; run.Dispose();
            if (!closing) Post(new { type = "result", kind = kind, model = model, started = started.ToString("yyyy-MM-dd HH:mm:ss"), elapsed = Math.Round(timer.Elapsed.TotalSeconds, 1), state = state, id = htmlId, answer = answer, notice = notice, error = error });
        }
    }
}
