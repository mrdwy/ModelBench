using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.WinForms;

internal static class DragSmoke
{
    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr flags, IntPtr coords);

    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();

    [STAThread] private static int Main(string[] args)
    {
        string app = Path.GetFullPath(args[0]);
        string isolated = Path.Combine(Path.GetTempPath(), "ModelBench-drag-" + Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("MODELBENCH_SELF_CHECK_DIR", Path.Combine(isolated, "results"));
        Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", Path.Combine(isolated, "webview"));
        var assembly = Assembly.LoadFrom(app);
        var ballType = assembly.GetType("FloatingBall");
        int code = 1;
        using (var ball = (Form)Activator.CreateInstance(ballType, true))
        {
            ball.Show();
            ((Timer)ballType.GetField("hoverTimer", Private).GetValue(ball)).Stop();
            var area = Screen.FromControl(ball).WorkingArea;
            var start = ball.PointToScreen(new Point(ball.Width / 2, ball.Height / 2));
            var drop = new Point(area.Left + ball.Width / 2, area.Top + area.Height / 3 + ball.Height / 2);
            Mouse(ball, 0x201, start, true);
            Mouse(ball, 0x200, drop, true);
            Mouse(ball, 0x202, drop, false);
            var moved = ball.Location;
            Check(ball.Visible && moved == new Point(area.Left, area.Top + area.Height / 3), "drag must move without opening settings");
            var panelBounds = assembly.GetType("BenchWindow").GetMethod("PanelBounds", BindingFlags.Static | BindingFlags.NonPublic);
            var preview = (Rectangle)panelBounds.Invoke(null, new object[] { ball.Bounds, area, ball.DeviceDpi });
            Check(preview.Left > ball.Right && area.Contains(preview), "left-edge preview must fit to the right");
            Mouse(ball, 0x201, drop, true);
            Mouse(ball, 0x202, drop, false);
            Check(!ball.Visible, "click must open settings");
            ballType.GetMethod("ReturnToBall", Private).Invoke(ball, null);
            Check(ball.Visible && ball.Location == moved, "closing settings must preserve location");
            Console.WriteLine("PASS: native mouse messages move the ball, preserve click, keep the new position and place the preview on-screen.");
            ball.BeginInvoke((Action)(async delegate {
                try { await VerifyRefresh(ball, area, app); code = 0; }
                catch (Exception ex) { Console.Error.WriteLine(ex); }
                finally { ball.Close(); }
            }));
            Application.Run(ball);
        }
        return code;
    }

    private static async Task VerifyRefresh(Form ball, Rectangle area, string app)
    {
        var panel = (Form)ball.GetType().GetField("bench", Private).GetValue(ball);
        var web = (WebView2)panel.GetType().GetField("web", Private).GetValue(panel);
        var show = panel.GetType().GetMethod("ShowPanel", Private);
        show.Invoke(panel, new object[] { ball.Bounds, area, ball.DeviceDpi });
        var ready = panel.GetType().GetField("pageReady", Private);
        await WaitFor(() => Task.FromResult((bool)ready.GetValue(panel)), "WebView startup: " + ((Label)panel.GetType().GetField("waiting", Private).GetValue(panel)).Text);
        string first = await Task.Run(() => Submit(app, "29"));
        await WaitFor(() => HasPreview(web, first, "自检通过"), "visible preview did not update");
        panel.GetType().GetMethod("HideToBall", Private).Invoke(panel, null);
        string second = await Task.Run(() => Submit(app, "28"));
        await WaitFor(() => Task.FromResult((ball.AccessibleDescription ?? "").Contains("未通过")), "collapsed badge did not update");
        show.Invoke(panel, new object[] { ball.Bounds, area, ball.DeviceDpi });
        await WaitFor(() => HasPreview(web, second, "糖果答错"), "reopened preview did not update");
        string candy = await web.CoreWebView2.ExecuteScriptAsync("document.querySelector('#tab-candy').click();document.querySelector('#output-stage strong').textContent;");
        Check(candy == "\"28\"", "candy result did not update");
        Console.WriteLine("PASS: MCP submission replaced live preview, collapsed badge and candy score.");
    }

    private static async Task<bool> HasPreview(WebView2 web, string id, string summary)
    {
        string src = Json.Serialize("https://animation.modelbench.local/self-" + id + ".html");
        string script = "document.querySelector('#output-stage iframe')?.src === " + src +
            " && document.querySelector('#self-summary').textContent.includes(" + Json.Serialize(summary) + ")";
        return await web.CoreWebView2.ExecuteScriptAsync(script) == "true";
    }

    private static async Task WaitFor(Func<Task<bool>> test, string reason)
    {
        var timer = Stopwatch.StartNew();
        while (timer.ElapsedMilliseconds < 12000)
        {
            if (await test()) return;
            await Task.Delay(80);
        }
        throw new TimeoutException(reason);
    }

    private static Dictionary<string, object> Rpc(Process process, int id, string method, object parameters)
    {
        process.StandardInput.WriteLine(Json.Serialize(new { jsonrpc = "2.0", id = id, method = method, @params = parameters }));
        process.StandardInput.Flush();
        var line = process.StandardOutput.ReadLineAsync();
        Check(line.Wait(5000) && line.Result != null, "MCP timeout: " + method);
        return (Dictionary<string, object>)Json.Deserialize<Dictionary<string, object>>(line.Result)["result"];
    }

    private static string Submit(string app, string candy)
    {
        const string html = "<!doctype html><html><svg viewBox='0 0 40 30'><circle cy='15' r='8'><animate attributeName='cx' from='9' to='31' dur='1s' repeatCount='indefinite'/></circle></svg></html>";
        var startup = new ProcessStartInfo(app, "--mcp") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8 };
        using (var process = Process.Start(startup))
        {
            Rpc(process, 1, "initialize", new { protocolVersion = "2025-11-25" });
            var issued = Rpc(process, 2, "tools/call", new { name = "start_self_check", arguments = new Dictionary<string, object>() });
            var id = (string)((Dictionary<string, object>)issued["structuredContent"])["check_id"];
            var submission = Rpc(process, 3, "tools/call", new { name = "submit_self_check", arguments = new { check_id = id, candy_answer = candy, pelican_html = html } });
            Check(!(bool)submission["isError"], "MCP submission failed");
            process.StandardInput.Close();
            Check(process.WaitForExit(4000), "MCP did not exit after consuming input");
            return id;
        }
    }

    private static void Mouse(Form ball, int message, Point point, bool down)
    {
        var client = ball.PointToClient(point);
        int coords = (client.X & 0xffff) | ((client.Y & 0xffff) << 16);
        SendMessage(ball.Handle, message, new IntPtr(down ? 1 : 0), new IntPtr(coords));
    }

    private static void Check(bool value, string reason)
    {
        if (!value) throw new InvalidOperationException(reason);
    }
}
