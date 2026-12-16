using AutoBotJazzRoblox.Core;

namespace AutoBotJazzRoblox.UI;

public sealed class CalibrationForm : Form
{
    private readonly BotConfig _config;
    private readonly Point[] _capturedPoints = new Point[4];
    private int _step;

    public CalibrationForm(BotConfig config)
    {
        _config = config;

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = SystemInformation.VirtualScreen;
        BackColor = Color.Black;
        Opacity = 0.30;
        TopMost = true;
        ShowInTaskbar = false;
        Cursor = Cursors.Cross;
        KeyPreview = true;
        DoubleBuffered = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape)
        {
            DialogResult = DialogResult.Cancel;
            Close();
        }
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button != MouseButtons.Left) return;

        Point screenPt = PointToScreen(e.Location);
        _capturedPoints[_step] = screenPt;
        _step++;

        if (_step >= 4)
        {
            for (int i = 0; i < 4; i++)
            {
                _config.Lanes[i].X = _capturedPoints[i].X;
                _config.Lanes[i].Y = _capturedPoints[i].Y;
            }
            _config.Save();
            DialogResult = DialogResult.OK;
            Close();
            return;
        }

        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);

        string laneName = _step < _config.Lanes.Length ? _config.Lanes[_step].Name : "?";
        string message =
            $"Paso {_step + 1}/4: Haz clic en el centro del carril [{laneName}] sobre la línea de golpeo.\n(Presiona ESC para cancelar)";

        using var font = new Font("Segoe UI", 16f, FontStyle.Bold);
        using var bgBrush = new SolidBrush(Color.FromArgb(200, 15, 15, 20));
        using var textBrush = new SolidBrush(Color.White);

        var primary = Screen.PrimaryScreen?.Bounds ?? Bounds;
        int localCenterX = (primary.Left - Bounds.Left) + primary.Width / 2;
        int localTopY = (primary.Top - Bounds.Top) + 80;

        var size = e.Graphics.MeasureString(message, font);
        var box = new RectangleF(localCenterX - size.Width / 2f - 20, localTopY - 12, size.Width + 40, size.Height + 24);
        e.Graphics.FillRectangle(bgBrush, box);
        using var pen = new Pen(Color.Gold, 2f);
        e.Graphics.DrawRectangle(pen, box.X, box.Y, box.Width, box.Height);

        var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        e.Graphics.DrawString(message, font, textBrush, box, sf);

        // Draw already captured points
        for (int i = 0; i < _step; i++)
        {
            int px = _capturedPoints[i].X - Bounds.Left;
            int py = _capturedPoints[i].Y - Bounds.Top;
            using var pPen = new Pen(Color.Lime, 2f);
            e.Graphics.DrawEllipse(pPen, px - 8, py - 8, 16, 16);
        }
    }
}
