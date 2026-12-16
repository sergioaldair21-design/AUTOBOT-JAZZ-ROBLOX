using AutoBotJazzRoblox.Core;
using AutoBotJazzRoblox.Native;

namespace AutoBotJazzRoblox.UI;

public sealed class MainForm : Form
{
    private const int HotkeyStartStopId = 1;
    private const int HotkeyOverlayId = 2;
    private const uint VkF6 = 0x75;
    private const uint VkF7 = 0x76;

    private readonly BotConfig _config;
    private readonly BotEngine _engine;
    private readonly OverlayForm _overlay;
    private readonly System.Windows.Forms.Timer _uiTimer;

    private readonly Button _btnToggle;
    private readonly Button _btnCalibrate;
    private readonly Button _btnAutoDetect;
    private readonly CheckBox _chkOverlay;
    private readonly CheckBox _chkTopMost;
    private readonly CheckBox _chkAutoPauseSolo;
    private readonly CheckBox _chkAutoTiming;
    private readonly CheckBox _chkDiagnostic;
    private readonly Button _btnResetTiming;
    private readonly Label _lblLearning;
    private readonly Label _lblDiag;
    private readonly NumericUpDown _numScanDist;
    private readonly NumericUpDown _numTimingTrim;
    private readonly NumericUpDown _numHeadContrast;
    private readonly NumericUpDown _numFps;
    private readonly Label _lblStatus;
    private readonly Label _lblStats;
    private readonly Label[] _laneBadges = new Label[4];

    public MainForm()
    {
        var primary = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
        _config = BotConfig.Load(primary.Width, primary.Height);
        _engine = new BotEngine(_config);
        _overlay = new OverlayForm(_config, _engine);

        Text = "AutoBot Jazz Roblox";
        ClientSize = new Size(370, 505);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(24, 24, 30);
        ForeColor = Color.WhiteSmoke;
        Font = new Font("Segoe UI", 9.5f);
        TopMost = _config.AlwaysOnTop;

        _lblStatus = new Label
        {
            Text = "● DETENIDO",
            Location = new Point(16, 14),
            Size = new Size(160, 24),
            Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
            ForeColor = Color.IndianRed
        };

        _lblStats = new Label
        {
            Text = "0 FPS | Delay: -- ms",
            Location = new Point(165, 16),
            Size = new Size(189, 22),
            TextAlign = ContentAlignment.MiddleRight,
            ForeColor = Color.Silver,
            Font = new Font("Consolas", 8.8f)
        };

        _btnToggle = new Button
        {
            Text = "Iniciar Bot (F6)",
            Location = new Point(16, 46),
            Size = new Size(338, 44),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(46, 139, 87),
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 11f, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        _btnToggle.FlatAppearance.BorderSize = 0;
        _btnToggle.Click += (_, _) => ToggleBot();

        _btnCalibrate = new Button
        {
            Text = "Calibrar Carriles (4 clics)",
            Location = new Point(16, 100),
            Size = new Size(210, 34),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(52, 56, 70),
            ForeColor = Color.White,
            Cursor = Cursors.Hand
        };
        _btnCalibrate.FlatAppearance.BorderSize = 0;
        _btnCalibrate.Click += (_, _) => RunCalibration();

        _btnAutoDetect = new Button
        {
            Text = "Auto (16:9)",
            Location = new Point(234, 100),
            Size = new Size(120, 34),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(52, 56, 70),
            ForeColor = Color.White,
            Cursor = Cursors.Hand
        };
        _btnAutoDetect.FlatAppearance.BorderSize = 0;
        _btnAutoDetect.Click += (_, _) => ResetAutoPositions();

        _chkOverlay = new CheckBox
        {
            Text = "Mostrar Overlay (F7)",
            Location = new Point(18, 146),
            Size = new Size(170, 24),
            Checked = _config.ShowOverlay
        };
        _chkOverlay.CheckedChanged += (_, _) =>
        {
            _config.ShowOverlay = _chkOverlay.Checked;
            _config.Save();
            UpdateOverlayVisibility();
        };

        _chkTopMost = new CheckBox
        {
            Text = "Siempre visible",
            Location = new Point(200, 146),
            Size = new Size(150, 24),
            Checked = _config.AlwaysOnTop
        };
        _chkTopMost.CheckedChanged += (_, _) =>
        {
            _config.AlwaysOnTop = _chkTopMost.Checked;
            TopMost = _config.AlwaysOnTop;
            _config.Save();
        };

        _chkAutoPauseSolo = new CheckBox
        {
            Text = "Auto-pausa en Solos",
            Location = new Point(18, 174),
            Size = new Size(170, 24),
            Checked = _config.AutoPauseOnSolo
        };
        _chkAutoPauseSolo.CheckedChanged += (_, _) =>
        {
            _config.AutoPauseOnSolo = _chkAutoPauseSolo.Checked;
            _config.Save();
        };

        _chkDiagnostic = new CheckBox
        {
            Text = "Diagnóstico",
            Location = new Point(200, 174),
            Size = new Size(150, 24),
            Checked = _config.DiagnosticMode
        };
        _chkDiagnostic.CheckedChanged += (_, _) =>
        {
            _config.DiagnosticMode = _chkDiagnostic.Checked;
            if (_lblDiag is not null) _lblDiag.Visible = _config.DiagnosticMode;
            _config.Save();
            _overlay.Invalidate();
        };

        _chkAutoTiming = new CheckBox
        {
            Text = "Autocalibrar Timing",
            Location = new Point(18, 200),
            Size = new Size(175, 24),
            Checked = _config.AutoTimingEnabled
        };
        _chkAutoTiming.CheckedChanged += (_, _) =>
        {
            _config.AutoTimingEnabled = _chkAutoTiming.Checked;
            _config.Save();
            _overlay.Invalidate();
        };

        _btnResetTiming = new Button
        {
            Text = "Reset",
            Location = new Point(284, 200),
            Size = new Size(70, 24),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(52, 56, 70),
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 8.5f),
            Cursor = Cursors.Hand
        };
        _btnResetTiming.FlatAppearance.BorderSize = 0;
        _btnResetTiming.Click += (_, _) =>
        {
            _engine.ResetAdaptiveTiming();
            RefreshTelemetry();
        };

        _lblLearning = new Label
        {
            Text = "Aprendido: +0.0 ms | Err: -- ms",
            Location = new Point(18, 226),
            Size = new Size(336, 18),
            ForeColor = Color.LightSkyBlue,
            Font = new Font("Consolas", 8.5f)
        };

        int yRow = 250;
        _numScanDist = AddSettingRow("Altura Escáner (px):", yRow, 60, 500, _config.ScanDistancePx);
        _numScanDist.Increment = 10;
        _numScanDist.ValueChanged += (_, _) =>
        {
            _config.ScanDistancePx = (int)_numScanDist.Value;
            _config.Save();
            _engine.RequestCaptureRebuild();
            _overlay.Invalidate();
        };

        yRow += 34;
        _numTimingTrim = AddSettingRow("Ajuste Timing (ms):", yRow, -80, 80, _config.TimingTrimMs);
        _numTimingTrim.Increment = 2;
        _numTimingTrim.ValueChanged += (_, _) =>
        {
            _config.TimingTrimMs = (int)_numTimingTrim.Value;
            _config.Save();
        };

        yRow += 34;
        _numHeadContrast = AddSettingRow("Contraste Nota (Luma):", yRow, 10, 60, (int)Math.Round(_config.HeadContrastMinLuma));
        _numHeadContrast.ValueChanged += (_, _) =>
        {
            _config.HeadContrastMinLuma = (float)_numHeadContrast.Value;
            _config.Save();
        };

        yRow += 34;
        _numFps = AddSettingRow("FPS objetivo:", yRow, 60, 500, _config.TargetFps);
        _numFps.Increment = 30;
        _numFps.ValueChanged += (_, _) =>
        {
            _config.TargetFps = (int)_numFps.Value;
            _config.Save();
        };

        // Live lane indicators
        int badgeW = 76;
        int gap = 11;
        for (int i = 0; i < 4; i++)
        {
            var lane = _config.Lanes[i];
            var badge = new Label
            {
                Text = lane.Name,
                Location = new Point(16 + i * (badgeW + gap), 392),
                Size = new Size(badgeW, 38),
                TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font("Segoe UI", 12f, FontStyle.Bold),
                BackColor = Color.FromArgb(38, 40, 48),
                ForeColor = ColorTranslator.FromHtml(lane.OverlayColorHex),
                BorderStyle = BorderStyle.FixedSingle
            };
            _laneBadges[i] = badge;
            Controls.Add(badge);
        }

        _lblDiag = new Label
        {
            Text = "OK:0 | RechB:0 | ExpA:0 | HoldSave:0",
            Location = new Point(16, 438),
            Size = new Size(338, 18),
            ForeColor = Color.DarkGray,
            Font = new Font("Consolas", 8.2f),
            TextAlign = ContentAlignment.MiddleCenter,
            Visible = _config.DiagnosticMode
        };

        var lblHint = new Label
        {
            Text = "Atajos globales: F6 Iniciar/Detener | F7 Overlay",
            Location = new Point(16, 464),
            Size = new Size(338, 18),
            ForeColor = Color.Gray,
            Font = new Font("Segoe UI", 8.2f),
            TextAlign = ContentAlignment.MiddleCenter
        };

        Controls.AddRange([
            _lblStatus, _lblStats, _btnToggle, _btnCalibrate, _btnAutoDetect,
            _chkOverlay, _chkTopMost, _chkAutoPauseSolo, _chkDiagnostic,
            _chkAutoTiming, _btnResetTiming, _lblLearning, _lblDiag, lblHint
        ]);

        _uiTimer = new System.Windows.Forms.Timer { Interval = 50 };
        _uiTimer.Tick += (_, _) => RefreshTelemetry();
        _uiTimer.Start();

        UpdateOverlayVisibility();
    }

    private NumericUpDown AddSettingRow(string labelText, int y, int min, int max, int value)
    {
        var lbl = new Label
        {
            Text = labelText,
            Location = new Point(18, y + 3),
            Size = new Size(190, 22),
            ForeColor = Color.Gainsboro
        };

        var num = new NumericUpDown
        {
            Location = new Point(234, y),
            Size = new Size(120, 26),
            Minimum = min,
            Maximum = max,
            Value = Math.Clamp(value, min, max),
            BackColor = Color.FromArgb(38, 40, 48),
            ForeColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle
        };

        Controls.Add(lbl);
        Controls.Add(num);
        return num;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Win32.RegisterHotKey(Handle, HotkeyStartStopId, 0, VkF6);
        Win32.RegisterHotKey(Handle, HotkeyOverlayId, 0, VkF7);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Win32.WM_HOTKEY)
        {
            int id = m.WParam.ToInt32();
            if (id == HotkeyStartStopId)
            {
                ToggleBot();
                return;
            }
            if (id == HotkeyOverlayId)
            {
                _chkOverlay.Checked = !_chkOverlay.Checked;
                return;
            }
        }
        base.WndProc(ref m);
    }

    private void ToggleBot()
    {
        if (_engine.IsRunning)
        {
            _engine.Stop();
        }
        else
        {
            _engine.Start();
        }
        UpdateToggleUi();
    }

    private void UpdateToggleUi()
    {
        bool running = _engine.IsRunning;
        _lblStatus.Text = running ? "● ACTIVO" : "● DETENIDO";
        _lblStatus.ForeColor = running ? Color.LimeGreen : Color.IndianRed;
        _btnToggle.Text = running ? "Detener Bot (F6)" : "Iniciar Bot (F6)";
        _btnToggle.BackColor = running
            ? Color.FromArgb(178, 52, 52)
            : Color.FromArgb(46, 139, 87);
    }

    private void UpdateOverlayVisibility()
    {
        if (_config.ShowOverlay)
        {
            if (!_overlay.Visible) _overlay.Show(this);
            _overlay.Invalidate();
        }
        else if (_overlay.Visible)
        {
            _overlay.Hide();
        }
    }

    private void RunCalibration()
    {
        bool wasRunning = _engine.IsRunning;
        if (wasRunning) _engine.Stop();
        UpdateToggleUi();

        bool wasOverlay = _overlay.Visible;
        if (wasOverlay) _overlay.Hide();

        using var cal = new CalibrationForm(_config);
        if (cal.ShowDialog(this) == DialogResult.OK)
        {
            _engine.RequestCaptureRebuild();
        }

        if (wasOverlay || _config.ShowOverlay)
        {
            _overlay.Show(this);
            _overlay.Invalidate();
        }
    }

    private void ResetAutoPositions()
    {
        var primary = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
        var defaults = BotConfig.CreateDefaultForScreen(primary.Width, primary.Height);
        for (int i = 0; i < 4; i++)
        {
            _config.Lanes[i].X = defaults.Lanes[i].X;
            _config.Lanes[i].Y = defaults.Lanes[i].Y;
        }
        _config.Save();
        _engine.RequestCaptureRebuild();
        _overlay.Invalidate();
    }

    private void RefreshTelemetry()
    {
        if (_engine.IsRunning)
        {
            _lblStats.Text = $"{_engine.CurrentFps:0} FPS | Delay: {_engine.ScheduledDelayMs:0} ms";
            if (_engine.IsPausedForSolo)
            {
                _lblStatus.Text = "● PAUSA (SOLO)";
                _lblStatus.ForeColor = Color.Goldenrod;
            }
            else
            {
                _lblStatus.Text = "● ACTIVO";
                _lblStatus.ForeColor = Color.LimeGreen;
            }
        }
        else
        {
            _lblStats.Text = "0 FPS | 0.00 ms";
            if (_btnToggle.Text.StartsWith("Detener", StringComparison.Ordinal))
            {
                UpdateToggleUi();
            }
        }

        for (int i = 0; i < 4; i++)
        {
            bool active = _engine.IsLaneActive(i);
            bool holding = _engine.IsLaneHolding(i);
            var laneColor = ColorTranslator.FromHtml(_config.Lanes[i].OverlayColorHex);
            _laneBadges[i].Text = holding ? $"{_config.Lanes[i].Name}·H" : _config.Lanes[i].Name;
            _laneBadges[i].BackColor = active ? laneColor : Color.FromArgb(38, 40, 48);
            _laneBadges[i].ForeColor = active ? Color.Black : laneColor;
        }

        string errText = _engine.LastErrorMs == 0 ? "--" : $"{_engine.LastErrorMs:+0;-0;0}";
        string learnState = _engine.IsLearningPaused ? " [PAUSA]" : "";
        _lblLearning.Text = $"Aprendido: {_engine.LearnedOffsetMs:+0.0;-0.0;+0.0} ms | Err: {errText} ms{learnState}";

        if (_config.DiagnosticMode)
        {
            _lblDiag.Text = $"OK:{_engine.DiagAccepted} | RechB:{_engine.DiagRejectedB} | ExpA:{_engine.DiagExpiredA} | Hold:{_engine.DiagHoldSaved}";
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _uiTimer.Stop();
        _engine.Stop();
        _engine.Dispose();

        Win32.UnregisterHotKey(Handle, HotkeyStartStopId);
        Win32.UnregisterHotKey(Handle, HotkeyOverlayId);

        _overlay.Close();
        _overlay.Dispose();
        base.OnFormClosing(e);
    }
}
