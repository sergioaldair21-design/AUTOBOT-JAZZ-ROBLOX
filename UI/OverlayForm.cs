using AutoBotJazzRoblox.Core;
using AutoBotJazzRoblox.Native;

namespace AutoBotJazzRoblox.UI;

public sealed class OverlayForm : Form
{
    private readonly BotConfig _config;
    private readonly BotEngine _engine;
    private readonly System.Windows.Forms.Timer _refreshTimer;

    protected override bool ShowWithoutActivation => true;

    public OverlayForm(BotConfig config, BotEngine engine)
    {
        _config = config;
        _engine = engine;

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        Bounds = SystemInformation.VirtualScreen;
        BackColor = Color.Magenta;
        TransparencyKey = Color.Magenta;
        DoubleBuffered = true;

        _refreshTimer = new System.Windows.Forms.Timer { Interval = 33 };
        _refreshTimer.Tick += (_, _) =>
        {
            if (Visible) Invalidate();
        };
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        nint exStyle = Win32.GetWindowLongPtr(Handle, Win32.GWL_EXSTYLE);
        exStyle |= Win32.WS_EX_LAYERED
                 | Win32.WS_EX_TRANSPARENT
                 | Win32.WS_EX_TOPMOST
                 | Win32.WS_EX_NOACTIVATE
                 | Win32.WS_EX_TOOLWINDOW;
        Win32.SetWindowLongPtr(Handle, Win32.GWL_EXSTYLE, exStyle);
        Win32.SetWindowDisplayAffinity(Handle, Win32.WDA_EXCLUDEFROMCAPTURE);
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        _refreshTimer.Enabled = Visible;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);

        var g = e.Graphics;
        var origin = Bounds.Location;
        int scanDist = Math.Clamp(_config.ScanDistancePx, 40, 600);
        int gateGap = _config.GetGateGapPx();

        using var labelFont = new Font("Segoe UI", 9f, FontStyle.Bold);
        using var labelBg = new SolidBrush(Color.FromArgb(180, 18, 18, 22));

        for (int i = 0; i < _config.Lanes.Length; i++)
        {
            var lane = _config.Lanes[i];
            bool active = _engine.IsLaneActive(i);
            bool holding = _engine.IsLaneHolding(i);

            Color baseColor = ColorTranslator.FromHtml(lane.OverlayColorHex);
            Color borderColor = holding ? Color.Cyan : (active ? Color.Lime : baseColor);

            int cx = lane.X - origin.X;
            int hitY = lane.Y - origin.Y;
            int yB = Math.Max(12, hitY - scanDist);
            int yA = Math.Max(6, yB - gateGap);

            // Line A (upper entry gate)
            using (var penA = new Pen(Color.FromArgb(170, baseColor), 1.4f))
            {
                penA.DashStyle = System.Drawing.Drawing2D.DashStyle.Dash;
                g.DrawLine(penA, cx - 14, yA, cx + 14, yA);
            }

            // Connector guide A -> B
            using (var guidePen = new Pen(Color.FromArgb(90, baseColor), 1f))
            {
                g.DrawLine(guidePen, cx, yA, cx, yB);
            }

            // Line B (lower speed gate box)
            var gateRect = new Rectangle(cx - 10, yB - 4, 21, 9);
            using (var penB = new Pen(baseColor, 1.8f))
            {
                g.DrawRectangle(penB, gateRect);
            }

            // Hit-line receptor marker at bottom
            var hitRect = new Rectangle(cx - 8, hitY - 8, 17, 17);
            if (active)
            {
                using var fill = new SolidBrush(Color.FromArgb(140, holding ? Color.Cyan : Color.Lime));
                g.FillEllipse(fill, hitRect);
            }

            using var hitPen = new Pen(borderColor, active ? 2.5f : 1.6f);
            g.DrawEllipse(hitPen, hitRect);

            string text = holding ? $"{lane.Name}·H" : lane.Name;
            var textSize = g.MeasureString(text, labelFont);
            var textPos = new PointF(cx - textSize.Width / 2f, hitRect.Bottom + 3);
            g.FillRectangle(labelBg, textPos.X - 2, textPos.Y, textSize.Width + 4, textSize.Height);
            using var textBrush = new SolidBrush(borderColor);
            g.DrawString(text, labelFont, textBrush, textPos);
        }

        if (_config.AutoTimingEnabled || _config.DiagnosticMode)
        {
            Rectangle fb = FeedbackReader.GetFeedbackBounds(_config);
            var localFb = new Rectangle(fb.X - origin.X, fb.Y - origin.Y, fb.Width, fb.Height);
            using var fbPen = new Pen(Color.FromArgb(140, Color.LightSkyBlue), 1.2f);
            fbPen.DashStyle = System.Drawing.Drawing2D.DashStyle.Dot;
            g.DrawRectangle(fbPen, localFb);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _refreshTimer.Stop();
            _refreshTimer.Dispose();
        }
        base.Dispose(disposing);
    }
}
