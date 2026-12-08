using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

internal sealed class FloatingBall : Form
{
    private readonly Timer hoverTimer = new Timer { Interval = 40 };
    private readonly Timer resultTimer = new Timer { Interval = 1000 };
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly ContextMenuStrip menu = new ContextMenuStrip();
    private BenchWindow bench;
    private SelfCheckResult latestSelfCheck;
    private Rectangle workArea;
    private long enteredAt = -1;
    private long leftAt = -1;
    private bool panelOpen;
    private bool waitForLeave;
    private bool hovered;
    private bool leftPressed;
    private bool dragging;
    private Point pressPoint;
    private Point pressLocation;

    internal FloatingBall()
    {
        Text = "ModelBench 悬浮球";
        AccessibleName = Text;
        AccessibleRole = AccessibleRole.PushButton;
        StartPosition = FormStartPosition.Manual;
        FormBorderStyle = FormBorderStyle.None;
        AutoScaleMode = AutoScaleMode.None;
        ShowInTaskbar = false;
        TopMost = true;
        DoubleBuffered = true;
        Cursor = Cursors.Hand;
        ClientSize = new Size(44, 44);
        menu.Items.Add("设置", null, delegate { OpenSettings(); });
        menu.Items.Add("退出 ModelBench", null, delegate { Close(); });
        menu.Opening += delegate { FoldPanel(); };
        ContextMenuStrip = menu;
        hoverTimer.Tick += delegate { CheckPointer(); };
        resultTimer.Tick += delegate { RefreshResult(); };
    }

    protected override bool ShowWithoutActivation { get { return true; } }

    protected override void OnLoad(EventArgs args)
    {
        PlaceBall();
        RefreshResult();
        resultTimer.Start();
        hoverTimer.Start();
        base.OnLoad(args);
    }

    private void PlaceBall()
    {
        workArea = Screen.PrimaryScreen.WorkingArea;
        int diameter = Math.Max(1, (int)Math.Round(44 * DeviceDpi / 96.0));
        int margin = (int)Math.Round(12 * DeviceDpi / 96.0);
        Bounds = new Rectangle(workArea.Right - diameter - margin,
            workArea.Top + (workArea.Height - diameter) / 2, diameter, diameter);
    }

    private void ClampToScreen(Screen screen, Point location)
    {
        workArea = screen.WorkingArea;
        Location = ClampLocation(location, Size, workArea);
    }

    internal static Point ClampLocation(Point location, Size size, Rectangle area)
    {
        return new Point(
            Math.Max(area.Left, Math.Min(location.X, area.Right - size.Width)),
            Math.Max(area.Top, Math.Min(location.Y, area.Bottom - size.Height)));
    }

    protected override void OnSizeChanged(EventArgs args)
    {
        if (ClientSize.Width > 0 && ClientSize.Height > 0)
        {
            using (var circle = new GraphicsPath())
            {
                circle.AddEllipse(ClientRectangle);
                var oldRegion = Region;
                Region = new Region(circle);
                if (oldRegion != null) oldRegion.Dispose();
            }
        }
        base.OnSizeChanged(args);
    }

    protected override void OnPaint(PaintEventArgs args)
    {
        base.OnPaint(args);
        args.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        args.Graphics.ScaleTransform(ClientSize.Width / 44f, ClientSize.Height / 44f);
        using (var fill = new SolidBrush(hovered || panelOpen ? Color.FromArgb(70, 115, 87) : Color.FromArgb(41, 75, 57)))
            args.Graphics.FillEllipse(fill, 0, 0, 44, 44);
        using (var edge = new Pen(Color.FromArgb(112, 153, 134), 1))
            args.Graphics.DrawEllipse(edge, 1, 1, 42, 42);
        using (var bars = new Pen(Color.FromArgb(237, 245, 231), 2.8f))
        {
            bars.StartCap = bars.EndCap = LineCap.Round;
            args.Graphics.DrawLine(bars, 15, 27, 15, 22);
            args.Graphics.DrawLine(bars, 22, 27, 22, 17);
            args.Graphics.DrawLine(bars, 29, 27, 29, 13);
        }
        if (latestSelfCheck != null)
        {
            using (var border = new SolidBrush(Color.FromArgb(41, 75, 57)))
                args.Graphics.FillEllipse(border, 29, 28, 10, 10);
            using (var status = new SolidBrush(latestSelfCheck.ready_to_continue ? Color.PaleGreen : Color.SandyBrown))
                args.Graphics.FillEllipse(status, 30, 29, 8, 8);
        }
    }

    protected override void OnMouseDown(MouseEventArgs args)
    {
        base.OnMouseDown(args);
        if (args.Button != MouseButtons.Left || !OverBall(PointToScreen(args.Location))) return;
        pressPoint = PointToScreen(args.Location);
        pressLocation = Location;
        dragging = false;
        leftPressed = true;
        Capture = true;
    }

    protected override void OnMouseMove(MouseEventArgs args)
    {
        base.OnMouseMove(args);
        if (leftPressed) UpdateDrag(PointToScreen(args.Location));
    }

    private void UpdateDrag(Point pointer)
    {
        int dx = pointer.X - pressPoint.X, dy = pointer.Y - pressPoint.Y;
        if (!dragging)
        {
            Size threshold = SystemInformation.DragSize;
            if (Math.Abs(dx) < Math.Max(1, threshold.Width / 2) &&
                Math.Abs(dy) < Math.Max(1, threshold.Height / 2)) return;
            dragging = true;
            FoldPanel();
        }
        ClampToScreen(Screen.FromPoint(pointer), new Point(pressLocation.X + dx, pressLocation.Y + dy));
    }

    protected override void OnMouseUp(MouseEventArgs args)
    {
        base.OnMouseUp(args);
        if (args.Button != MouseButtons.Left || !leftPressed) return;
        Point pointer = PointToScreen(args.Location);
        UpdateDrag(pointer);
        bool click = !dragging && OverBall(pointer);
        EndDrag();
        Capture = false;
        if (click) OpenSettings();
    }

    protected override void OnMouseCaptureChanged(EventArgs args)
    {
        base.OnMouseCaptureChanged(args);
        if (!Capture && leftPressed) EndDrag();
    }

    private void EndDrag()
    {
        leftPressed = dragging = false;
        enteredAt = leftAt = -1;
    }

    private bool OverBall(Point pointer)
    {
        return Region != null && Region.IsVisible(PointToClient(pointer));
    }

    private void CheckPointer()
    {
        if (leftPressed) return;
        var screen = Screen.FromRectangle(Bounds);
        if (workArea != screen.WorkingArea) { FoldPanel(); ClampToScreen(screen, Location); }
        Point pointer = Cursor.Position;
        bool inside = OverBall(pointer);
        if (hovered != inside) { hovered = inside; Invalidate(); }
        if (menu.Visible || MouseButtons != MouseButtons.None) { enteredAt = leftAt = -1; return; }
        if (waitForLeave)
        {
            if (!inside) waitForLeave = false;
            return;
        }
        long now = clock.ElapsedMilliseconds;
        if (!panelOpen)
        {
            if (!inside) { enteredAt = -1; return; }
            if (enteredAt < 0) enteredAt = now;
            if (now - enteredAt >= 120)
            {
                panelOpen = true;
                leftAt = -1;
                Bench().ShowPanel(Bounds, workArea, DeviceDpi);
                Invalidate();
            }
            return;
        }
        Rectangle panel = bench.Bounds;
        bool leftSide = panel.Right <= Left;
        var bridge = Rectangle.FromLTRB(leftSide ? panel.Right : Right, Math.Max(Top, panel.Top), leftSide ? Left : panel.Left,
            Math.Min(Bottom, panel.Bottom));
        if (inside || panel.Contains(pointer) || bridge.Contains(pointer)) leftAt = -1;
        else if (leftAt < 0) leftAt = now;
        else if (now - leftAt >= 240) FoldPanel();
    }

    private BenchWindow Bench()
    {
        if (bench == null) bench = new BenchWindow(ReturnToBall, OpenSettings);
        RefreshResult();
        return bench;
    }

    private void RefreshResult()
    {
        var result = SelfCheck.ReadLatest();
        if (result == null) return;
        if (bench != null) bench.UpdateSelfCheck(result);
        if (latestSelfCheck != null && latestSelfCheck.check_id == result.check_id) return;
        latestSelfCheck = result;
        AccessibleDescription = result.ready_to_continue ? "最新 MCP 自检通过" : "最新 MCP 自检未通过";
        Invalidate();
    }

    private void FoldPanel()
    {
        enteredAt = leftAt = -1;
        if (!panelOpen) return;
        panelOpen = false;
        bench.HideToBall();
        Invalidate();
    }

    private void OpenSettings()
    {
        hoverTimer.Stop();
        panelOpen = false;
        Hide();
        Bench().ShowSettings(workArea, DeviceDpi);
    }

    private void ReturnToBall()
    {
        bench.HideToBall();
        ClampToScreen(Screen.FromRectangle(Bounds), Location);
        Show();
        waitForLeave = OverBall(Cursor.Position);
        enteredAt = leftAt = -1;
        hoverTimer.Start();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            hoverTimer.Dispose();
            resultTimer.Dispose();
            if (bench != null) bench.Dispose();
            menu.Dispose();
        }
        base.Dispose(disposing);
    }
}
