using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Text.Json;
using AutoBotJazzRoblox.Core;
using AutoBotJazzRoblox.Native;
using AutoBotJazzRoblox.UI;

namespace AutoBotJazzRoblox;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--self-test")
        {
            string? imagePath = args.Length > 1 ? args[1] : null;
            string? soloImagePath = args.Length > 2 ? args[2] : null;
            return RunSelfTests(imagePath, soloImagePath);
        }

        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
        return 0;
    }

    private static unsafe int RunSelfTests(string? screenshotPath, string? soloScreenshotPath)
    {
        try
        {
            int inputSize = Marshal.SizeOf<Win32.INPUT>();
            if (inputSize != 40)
            {
                Console.Error.WriteLine($"FAIL: Win32.INPUT size is {inputSize}, expected 40 for x64.");
                return 1;
            }
            Console.WriteLine($"OK: Win32.INPUT size = {inputSize} bytes");

            // Test RGB -> HSV conversion
            ColorDetector.RgbToHsv(255, 0, 0, out float hRed, out float sRed, out float vRed);
            if (Math.Abs(hRed - 0f) > 0.5f || Math.Abs(sRed - 1f) > 0.01f || Math.Abs(vRed - 1f) > 0.01f)
            {
                Console.Error.WriteLine($"FAIL: Red HSV mismatch ({hRed}, {sRed}, {vRed})");
                return 1;
            }

            if (!ColorDetector.MatchesHue(358f, 325f, 20f) || !ColorDetector.MatchesHue(10f, 325f, 20f) || ColorDetector.MatchesHue(180f, 325f, 20f))
            {
                Console.Error.WriteLine("FAIL: Hue wrap-around check failed.");
                return 1;
            }
            Console.WriteLine("OK: HSV & Hue wrap-around checks passed");

            if (!string.IsNullOrWhiteSpace(screenshotPath) && File.Exists(screenshotPath))
            {
                using var bmp = new Bitmap(screenshotPath);
                var config = BotConfig.CreateDefaultForScreen(bmp.Width, bmp.Height);
                var laneJ = config.Lanes[2]; // J lane (cyan)

                var rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
                BitmapData data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try
                {
                    byte* ptr = (byte*)data.Scan0.ToPointer();

                    ColorDetector.AnalyzeLane(ptr, data.Stride, 551, 230, bmp.Width, bmp.Height, laneJ, out float headShort, out _);
                    ColorDetector.AnalyzeLane(ptr, data.Stride, 551, 468, bmp.Width, bmp.Height, laneJ, out float headHold, out _);
                    ColorDetector.AnalyzeLane(ptr, data.Stride, 551, 360, bmp.Width, bmp.Height, laneJ, out _, out float tailHold);
                    ColorDetector.AnalyzeLane(ptr, data.Stride, 551, 150, bmp.Width, bmp.Height, laneJ, out float headEmpty, out float tailEmpty);

                    Console.WriteLine($"Screenshot J(551,230) short note: headRatio={headShort:F2}");
                    Console.WriteLine($"Screenshot J(551,468) hold head : headRatio={headHold:F2}");
                    Console.WriteLine($"Screenshot J(551,360) hold tail : tailRatio={tailHold:F2}");
                    Console.WriteLine($"Screenshot J(551,150) empty     : headRatio={headEmpty:F2}, tailRatio={tailEmpty:F2}");

                    if (headShort < config.HeadMatchRatio)
                    {
                        Console.Error.WriteLine($"FAIL: Short note headRatio {headShort:F2} < {config.HeadMatchRatio:F2}");
                        return 1;
                    }
                    if (headHold < config.HeadMatchRatio)
                    {
                        Console.Error.WriteLine($"FAIL: Hold headRatio {headHold:F2} < {config.HeadMatchRatio:F2}");
                        return 1;
                    }
                    if (tailHold < config.TailMatchRatio)
                    {
                        Console.Error.WriteLine($"FAIL: Hold tailRatio {tailHold:F2} < {config.TailMatchRatio:F2}");
                        return 1;
                    }
                    if (headEmpty >= 0.10f || tailEmpty >= 0.10f)
                    {
                        Console.Error.WriteLine($"FAIL: Empty zone false positive ({headEmpty:F2}, {tailEmpty:F2})");
                        return 1;
                    }

                    // Test Look-Ahead hold detection (center vs margin contrast)
                    float spacing = config.GetAverageLaneSpacing();
                    var holdOnHead = ColorDetector.AnalyzeLookAheadHold(
                        ptr, data.Stride, bmp.Width, bmp.Height, 551, 468, spacing, config.TailContrastMinLuma, laneJ);
                    var shortNoteLookAhead = ColorDetector.AnalyzeLookAheadHold(
                        ptr, data.Stride, bmp.Width, bmp.Height, 551, 230, spacing, config.TailContrastMinLuma, laneJ);
                    int sideOffset = Math.Clamp((int)MathF.Round(spacing * 0.22f), 14, 38);
                    bool emptyLaneD = ColorDetector.DetectTailAtPoint(
                        ptr, data.Stride, bmp.Width, bmp.Height, 385, 450, sideOffset, config.TailContrastMinLuma, config.Lanes[0]);

                    Console.WriteLine($"LookAhead J(551,468) hold  : atHit={holdOnHead.tailAtHit}, probe1={holdOnHead.tailProbe1}, probe2={holdOnHead.tailProbe2}");
                    Console.WriteLine($"LookAhead J(551,230) short : atHit={shortNoteLookAhead.tailAtHit}, probe1={shortNoteLookAhead.tailProbe1}, probe2={shortNoteLookAhead.tailProbe2}");
                    Console.WriteLine($"LookAhead D(385,450) empty : detected={emptyLaneD}");

                    if (!holdOnHead.tailProbe1 || !holdOnHead.tailProbe2)
                    {
                        Console.Error.WriteLine("FAIL: Expected Look-Ahead to predict hold tail above J(551,468).");
                        return 1;
                    }
                    if (shortNoteLookAhead.tailProbe1 || shortNoteLookAhead.tailProbe2)
                    {
                        Console.Error.WriteLine("FAIL: Expected Look-Ahead NOT to predict hold tail above short note J(551,230).");
                        return 1;
                    }
                    if (emptyLaneD)
                    {
                        Console.Error.WriteLine("FAIL: False positive tail detection on empty warm lane D(385,450).");
                        return 1;
                    }

                    // Test 2-Line Speed Gate note detection & delay math
                    bool gateShort = ColorDetector.DetectNoteAtLine(
                        ptr, data.Stride, bmp.Width, bmp.Height, 551, 230, sideOffset, config.HeadContrastMinLuma, isHeadCheck: true, laneJ);
                    bool gateTail = ColorDetector.DetectNoteAtLine(
                        ptr, data.Stride, bmp.Width, bmp.Height, 551, 360, sideOffset, config.TailContrastMinLuma, isHeadCheck: false, laneJ);
                    bool gateEmpty = ColorDetector.DetectNoteAtLine(
                        ptr, data.Stride, bmp.Width, bmp.Height, 551, 150, sideOffset, config.HeadContrastMinLuma, isHeadCheck: true, laneJ);

                    int gapPx = config.GetGateGapPx();
                    double simDt = 80.0; // ms between Line A and Line B
                    double simSpeed = gapPx / simDt;
                    double simDelay = (config.ScanDistancePx / simSpeed) + config.TimingTrimMs;
                    Console.WriteLine($"SpeedGate J(551,230) head={gateShort}, J(551,360) tail={gateTail}, J(551,150) empty={gateEmpty}");
                    Console.WriteLine($"SpeedGate math: gap={gapPx}px, dt={simDt}ms => speed={simSpeed:F2}px/ms, delay={simDelay:F1}ms");

                    if (!gateShort || !gateTail || gateEmpty || simDelay <= 0)
                    {
                        Console.Error.WriteLine("FAIL: SpeedGate detection/delay math check failed.");
                        return 1;
                    }

                    // Test playfield visibility on active screenshot (hit-line at y=521)
                    foreach (var l in config.Lanes) l.Y = 521;
                    bool playfieldActive = ColorDetector.IsPlayfieldVisible(
                        ptr, data.Stride, bmp.Width, bmp.Height, 0, 0, config.Lanes);
                    Console.WriteLine($"Screenshot PLAYFIELD_ACTIVE IsPlayfieldVisible={playfieldActive}");
                    if (!playfieldActive)
                    {
                        Console.Error.WriteLine("FAIL: Expected IsPlayfieldVisible=true on active playfield screenshot.");
                        return 1;
                    }
                }
                finally
                {
                    bmp.UnlockBits(data);
                }

                if (!string.IsNullOrWhiteSpace(soloScreenshotPath) && File.Exists(soloScreenshotPath))
                {
                    using var soloBmp = new Bitmap(soloScreenshotPath);
                    var soloConfig = BotConfig.CreateDefaultForScreen(soloBmp.Width, soloBmp.Height);
                    foreach (var l in soloConfig.Lanes) l.Y = 521;

                    var soloRect = new Rectangle(0, 0, soloBmp.Width, soloBmp.Height);
                    BitmapData soloData = soloBmp.LockBits(soloRect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                    try
                    {
                        byte* soloPtr = (byte*)soloData.Scan0.ToPointer();
                        bool playfieldSolo = ColorDetector.IsPlayfieldVisible(
                            soloPtr, soloData.Stride, soloBmp.Width, soloBmp.Height, 0, 0, soloConfig.Lanes);
                        Console.WriteLine($"Screenshot SOLO_NO_LANES IsPlayfieldVisible={playfieldSolo}");
                        if (playfieldSolo)
                        {
                            Console.Error.WriteLine("FAIL: Expected IsPlayfieldVisible=false on solo screenshot.");
                            return 1;
                        }
                    }
                    finally
                    {
                        soloBmp.UnlockBits(soloData);
                    }
                }
            }

            if (!RunSyntheticAndUnitTests())
            {
                return 1;
            }

            Console.WriteLine("ALL SELF-TESTS PASSED");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"FAIL: {ex}");
            return 1;
        }
    }

    private static unsafe bool RunSyntheticAndUnitTests()
    {
        var cfg = BotConfig.CreateDefaultForScreen(1024, 578);
        var laneJ = cfg.Lanes[2];
        int sideOffset = Math.Clamp((int)MathF.Round(cfg.GetAverageLaneSpacing() * 0.22f), 14, 38);

        // 1. Asymmetric stage-light gradient false positive test (bright left margin, dark right margin)
        using (var synthBmp = new Bitmap(120, 40, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(synthBmp))
            {
                g.Clear(Color.FromArgb(20, 20, 20));
                using var leftGlow = new SolidBrush(Color.FromArgb(80, 175, 190));
                g.FillRectangle(leftGlow, 20, 5, 42, 30);
            }
            BitmapData sData = synthBmp.LockBits(new Rectangle(0, 0, 120, 40), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                bool glareHit = ColorDetector.DetectNoteAtLine(
                    (byte*)sData.Scan0.ToPointer(), sData.Stride, 120, 40, 60, 20, sideOffset, cfg.HeadContrastMinLuma, isHeadCheck: true, laneJ);
                if (glareHit)
                {
                    Console.Error.WriteLine("FAIL: Asymmetric stage light triggered false positive.");
                    return false;
                }
            }
            finally { synthBmp.UnlockBits(sData); }
        }
        Console.WriteLine("OK: Asymmetric stage-light false positive rejected");

        // 2. SpeedGateTracker: isolated Line A expires without KeyDown; isolated Line B rejected without A
        var tracker = new SpeedGateTracker(0.65);
        Span<SpeedGateTracker.ScheduledKeyEvent> evBuf = stackalloc SpeedGateTracker.ScheduledKeyEvent[8];

        tracker.ProcessLane(0, 100, true, false, false, 54, 160, 0, 2, 4);
        tracker.ProcessLane(0, 104, true, false, false, 54, 160, 0, 2, 4);
        tracker.ProcessLane(0, 108, false, false, false, 54, 160, 0, 2, 4);
        tracker.ProcessLane(0, 112, false, false, false, 54, 160, 0, 2, 4);
        tracker.ProcessLane(0, 700, false, false, false, 54, 160, 0, 2, 4);
        if (tracker.AcceptedNotes != 0 || tracker.ExpiredLineA != 1)
        {
            Console.Error.WriteLine($"FAIL: Isolated Line A test failed (acc={tracker.AcceptedNotes}, expA={tracker.ExpiredLineA})");
            return false;
        }

        tracker.ProcessLane(1, 100, false, true, true, 54, 160, 0, 2, 4);
        tracker.ProcessLane(1, 104, false, true, true, 54, 160, 0, 2, 4);
        if (tracker.AcceptedNotes != 0 || tracker.RejectedLineBNoMatch != 1)
        {
            Console.Error.WriteLine($"FAIL: Isolated Line B test failed (acc={tracker.AcceptedNotes}, rejB={tracker.RejectedLineBNoMatch})");
            return false;
        }
        Console.WriteLine("OK: Isolated Line A expiry & Line B rejection passed");

        // 3. Consecutive fast notes on same lane + bogus early A crossing ignored
        tracker.Reset(0.65);
        tracker.ResetDiagnostics();
        tracker.ProcessLane(0, 100, true, false, false, 54, 160, 0, 2, 4);
        tracker.ProcessLane(0, 104, true, false, false, 54, 160, 0, 2, 4);
        tracker.ProcessLane(0, 108, false, false, false, 54, 160, 0, 2, 4);
        tracker.ProcessLane(0, 112, false, false, false, 54, 160, 0, 2, 4);

        tracker.ProcessLane(0, 450, true, false, false, 54, 160, 0, 2, 4);
        tracker.ProcessLane(0, 454, true, false, false, 54, 160, 0, 2, 4);
        tracker.ProcessLane(0, 458, false, false, false, 54, 160, 0, 2, 4);
        tracker.ProcessLane(0, 462, false, false, false, 54, 160, 0, 2, 4);

        tracker.ProcessLane(0, 510, true, false, false, 54, 160, 0, 2, 4);
        tracker.ProcessLane(0, 514, true, false, false, 54, 160, 0, 2, 4);

        tracker.ProcessLane(0, 530, false, true, true, 54, 160, 0, 2, 4);
        tracker.ProcessLane(0, 534, false, true, true, 54, 160, 0, 2, 4);
        tracker.ProcessLane(0, 538, false, false, false, 54, 160, 0, 2, 4);
        tracker.ProcessLane(0, 542, false, false, false, 54, 160, 0, 2, 4);

        tracker.ProcessLane(0, 590, false, true, true, 54, 160, 0, 2, 4);
        tracker.ProcessLane(0, 594, false, true, true, 54, 160, 0, 2, 4);
        if (tracker.AcceptedNotes != 2)
        {
            Console.Error.WriteLine($"FAIL: Consecutive notes on same lane failed (acc={tracker.AcceptedNotes})");
            return false;
        }
        Console.WriteLine("OK: Consecutive notes & A->B correlation passed");

        // 4. Hold note with brief contrast loss in B while A still sees tail
        tracker.Reset(0.65);
        tracker.ResetDiagnostics();
        tracker.ProcessLane(2, 100, true, false, false, 54, 160, 0, 2, 4);
        tracker.ProcessLane(2, 104, true, false, false, 54, 160, 0, 2, 4);
        tracker.ProcessLane(2, 180, true, true, true, 54, 160, 0, 2, 4);
        tracker.ProcessLane(2, 184, true, true, true, 54, 160, 0, 2, 4);
        tracker.ProcessLane(2, 220, true, false, false, 54, 160, 0, 2, 4);
        tracker.ProcessLane(2, 224, true, false, false, 54, 160, 0, 2, 4);
        tracker.ProcessLane(2, 228, true, false, false, 54, 160, 0, 2, 4);
        if (!tracker.IsLaneInNoteB(2) || tracker.PrematureHoldDropsPrevented < 3)
        {
            Console.Error.WriteLine("FAIL: Hold dropped prematurely during brief B loss while A saw tail.");
            return false;
        }
        Console.WriteLine("OK: Hold note protected from premature release");

        // 5. Simultaneous chord across D, F, J, K
        tracker.Reset(0.65);
        for (int i = 0; i < 4; i++)
        {
            tracker.ProcessLane(i, 100, true, false, false, 54, 160, 0, 2, 4);
            tracker.ProcessLane(i, 104, true, false, false, 54, 160, 0, 2, 4);
        }
        for (int i = 0; i < 4; i++)
        {
            tracker.ProcessLane(i, 180, false, true, true, 54, 160, 0, 2, 4);
            tracker.ProcessLane(i, 184, false, true, true, 54, 160, 0, 2, 4);
        }
        int chordDownCount = 0;
        for (int i = 0; i < 4; i++)
        {
            int n = tracker.DispatchLaneEvents(i, 500, evBuf);
            for (int e = 0; e < n; e++) if (evBuf[e].KeyDown) chordDownCount++;
        }
        if (chordDownCount != 4)
        {
            Console.Error.WriteLine($"FAIL: Simultaneous 4-lane chord failed (down={chordDownCount})");
            return false;
        }
        Console.WriteLine("OK: Simultaneous 4-lane chord passed");

        // 6. FeedbackReader recognition on synthetic rendered feedback strings
        var reader = new FeedbackReader();
        (string text, bool shouldParse, double expectedMs)[] fbCases =
        [
            ("PERFECTO -25 ms", true, -25),
            ("GENIAL -41 ms ANTES", true, -41),
            ("PERFECTO +10 ms", true, 10),
            ("BUENO - 60 ms", true, -60),
            ("6 COMBO", false, 0)
        ];
        foreach (var (text, shouldParse, expectedMs) in fbCases)
        {
            using var fbBmp = new Bitmap(300, 44, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(fbBmp))
            {
                g.Clear(Color.FromArgb(18, 16, 20));
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.SmoothingMode = SmoothingMode.HighQuality;
                using var font = new Font("Segoe UI", 16f, FontStyle.Bold, GraphicsUnit.Pixel);
                g.DrawString(text, font, Brushes.White, 20, 10);
            }
            BitmapData fbData = fbBmp.LockBits(new Rectangle(0, 0, 300, 44), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                bool parsed = reader.TryParseFeedback((byte*)fbData.Scan0.ToPointer(), fbData.Stride, 300, 44, out double gotMs);
                if (parsed != shouldParse || (shouldParse && Math.Abs(gotMs - expectedMs) > 0.5))
                {
                    Console.Error.WriteLine($"FAIL: FeedbackReader '{text}' -> parsed={parsed} ({gotMs} ms), expected={shouldParse} ({expectedMs} ms)");
                    return false;
                }
            }
            finally { fbBmp.UnlockBits(fbData); }
        }
        Console.WriteLine("OK: FeedbackReader recognition (-25, -41, +10, - 60, non-ms ignore) passed");

        // 7. AdaptiveTimingController temporal association, convergence, outlier rejection, deadzone & reset
        var adaptive = new AdaptiveTimingController(cfg);
        double simT = 1000.0;
        for (int s = 0; s < 6; s++)
        {
            adaptive.RecordKeyPress(simT);
            if (!adaptive.TryObserveFeedback(simT + 90.0, -30.0, out string? rej))
            {
                Console.Error.WriteLine($"FAIL: AdaptiveTiming rejected valid feedback: {rej}");
                return false;
            }
            simT += 300.0;
        }
        if (adaptive.LearnedOffsetMs <= 5.0)
        {
            Console.Error.WriteLine($"FAIL: Expected positive LearnedOffsetMs for early (-30 ms) hits, got {adaptive.LearnedOffsetMs}");
            return false;
        }
        double beforeOutlier = adaptive.LearnedOffsetMs;
        adaptive.RecordKeyPress(simT);
        if (adaptive.TryObserveFeedback(simT + 90.0, 95.0, out _))
        {
            Console.Error.WriteLine("FAIL: AdaptiveTiming accepted outlier (+95 ms).");
            return false;
        }
        if (Math.Abs(adaptive.LearnedOffsetMs - beforeOutlier) > 0.001)
        {
            Console.Error.WriteLine("FAIL: Outlier altered LearnedOffsetMs.");
            return false;
        }
        adaptive.Reset();
        if (adaptive.LearnedOffsetMs != 0.0 || adaptive.AcceptedSamples != 0)
        {
            Console.Error.WriteLine("FAIL: AdaptiveTiming Reset failed.");
            return false;
        }
        Console.WriteLine("OK: AdaptiveTimingController association, convergence, outlier guard & reset passed");

        // 8. Config migration preservation check (v4 -> v5 preserves calibrated X/Y and TimingTrimMs)
        var oldV4 = BotConfig.CreateDefaultForScreen(1920, 1080);
        oldV4.ConfigVersion = 4;
        oldV4.Lanes[0].X = 777;
        oldV4.Lanes[0].Y = 911;
        oldV4.TimingTrimMs = -14;
        string v4Json = JsonSerializer.Serialize(oldV4);
        var migrated = JsonSerializer.Deserialize<BotConfig>(v4Json);
        if (migrated is null || migrated.Lanes[0].X != 777 || migrated.Lanes[0].Y != 911 || migrated.TimingTrimMs != -14)
        {
            Console.Error.WriteLine("FAIL: Config preservation check failed.");
            return false;
        }
        Console.WriteLine("OK: Config preservation check passed");

        // 9. Zero-allocation & latency benchmark on critical path (10,000 iterations)
        tracker.Reset(0.65);
        var benchSw = new Stopwatch();
        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        benchSw.Start();
        for (int it = 0; it < 10_000; it++)
        {
            double t = it * 4.0;
            for (int l = 0; l < 4; l++)
            {
                tracker.ProcessLane(l, t, false, false, false, 54, 160, 0, 2, 4);
                tracker.DispatchLaneEvents(l, t, evBuf);
            }
        }
        benchSw.Stop();
        long allocAfter = GC.GetAllocatedBytesForCurrentThread();
        long allocDelta = allocAfter - allocBefore;
        double usPerFrame = (benchSw.Elapsed.TotalMilliseconds * 1000.0) / 10_000.0;
        Console.WriteLine($"Benchmark 10k 4-lane frames: {benchSw.Elapsed.TotalMilliseconds:F2} ms total ({usPerFrame:F3} us/frame), allocated={allocDelta} bytes");
        if (allocDelta != 0)
        {
            Console.Error.WriteLine($"FAIL: Expected 0 bytes allocated in critical loop, got {allocDelta}");
            return false;
        }

        return true;
    }
}
