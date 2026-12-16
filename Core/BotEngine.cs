using System.Diagnostics;
using AutoBotJazzRoblox.Native;

namespace AutoBotJazzRoblox.Core;

public sealed class BotEngine : IDisposable
{
    private readonly BotConfig _config;
    private readonly AdaptiveTimingController _adaptiveTiming;
    private readonly SpeedGateTracker _tracker;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly object _sync = new();

    private Thread? _worker;
    private Thread? _feedbackWorker;
    private volatile bool _stopRequested;
    private volatile bool _isRunning;
    private volatile bool _rebuildCaptureRequested;

    private double _currentFps;
    private double _lastCaptureMs;
    private double _measuredSpeedPxPerMs;
    private double _scheduledDelayMs;
    private int _isPausedForSolo;
    private readonly int[] _laneActive = new int[4];
    private readonly int[] _laneHolding = new int[4];

    public bool IsRunning => _isRunning;
    public bool IsPausedForSolo => Volatile.Read(ref _isPausedForSolo) != 0;
    public double CurrentFps => Volatile.Read(ref _currentFps);
    public double LastCaptureMs => Volatile.Read(ref _lastCaptureMs);
    public double MeasuredSpeedPxPerMs => Volatile.Read(ref _measuredSpeedPxPerMs);
    public double ScheduledDelayMs => Volatile.Read(ref _scheduledDelayMs);

    public double LearnedOffsetMs => _adaptiveTiming.LearnedOffsetMs;
    public double LastErrorMs => _adaptiveTiming.LastErrorMs;
    public bool IsLearningPaused => _adaptiveTiming.IsInconsistentPaused;

    public int DiagAccepted => _tracker.AcceptedNotes;
    public int DiagRejectedB => _tracker.RejectedLineBNoMatch;
    public int DiagExpiredA => _tracker.ExpiredLineA;
    public int DiagHoldSaved => _tracker.PrematureHoldDropsPrevented;

    public bool IsLaneActive(int index) =>
        (uint)index < 4 && Volatile.Read(ref _laneActive[index]) != 0;

    public bool IsLaneHolding(int index) =>
        (uint)index < 4 && Volatile.Read(ref _laneHolding[index]) != 0;

    public BotEngine(BotConfig config)
    {
        _config = config;
        _adaptiveTiming = new AdaptiveTimingController(config);
        int screenH = Screen.PrimaryScreen?.Bounds.Height ?? 1080;
        _tracker = new SpeedGateTracker(Math.Max(0.35, screenH * 0.00075));
    }

    public void ResetAdaptiveTiming() => _adaptiveTiming.Reset();

    public void RequestCaptureRebuild()
    {
        _rebuildCaptureRequested = true;
    }

    public void Start()
    {
        lock (_sync)
        {
            if (_isRunning) return;

            _stopRequested = false;
            _isRunning = true;
            _rebuildCaptureRequested = false;
            Volatile.Write(ref _isPausedForSolo, 0);

            int screenH = Screen.PrimaryScreen?.Bounds.Height ?? 1080;
            _tracker.Reset(Math.Max(0.35, screenH * 0.00075));
            _tracker.ResetDiagnostics();

            _worker = new Thread(RunLoop)
            {
                Name = "AutoBotJazzEngine",
                IsBackground = true,
                Priority = ThreadPriority.AboveNormal
            };
            _worker.Start();

            _feedbackWorker = new Thread(RunFeedbackLoop)
            {
                Name = "AutoBotJazzFeedback",
                IsBackground = true,
                Priority = ThreadPriority.BelowNormal
            };
            _feedbackWorker.Start();
        }
    }

    public void Stop()
    {
        Thread? workerToJoin;
        Thread? fbToJoin;
        lock (_sync)
        {
            if (!_isRunning && _worker is null) return;
            _stopRequested = true;
            workerToJoin = _worker;
            fbToJoin = _feedbackWorker;
        }

        if (workerToJoin is not null && workerToJoin.IsAlive)
        {
            workerToJoin.Join(1000);
        }
        if (fbToJoin is not null && fbToJoin.IsAlive)
        {
            fbToJoin.Join(500);
        }

        lock (_sync)
        {
            _worker = null;
            _feedbackWorker = null;
            _isRunning = false;
        }

        Volatile.Write(ref _isPausedForSolo, 0);
        ReleaseAllLanes();
    }

    private void ReleaseAllLanes()
    {
        Span<ushort> codes = stackalloc ushort[4];
        int count = Math.Min(4, _config.Lanes.Length);
        for (int i = 0; i < count; i++)
        {
            codes[i] = _config.Lanes[i].ScanCode;
            Volatile.Write(ref _laneActive[i], 0);
            Volatile.Write(ref _laneHolding[i], 0);
        }
        KeyboardSender.ReleaseAll(codes[..count]);
    }

    private (FastScreenStripCapture gateCapture, FastScreenStripCapture hitLineCapture, int sideOffset, int[] yA, int[] yB, int[] scanDist) CreateCapturesForConfig()
    {
        float laneSpacing = _config.GetAverageLaneSpacing();
        int sideOffset = Math.Clamp((int)MathF.Round(laneSpacing * 0.22f), 14, 38);
        int gateGap = _config.GetGateGapPx();
        int reqScanDist = Math.Clamp(_config.ScanDistancePx, 40, 600);

        int[] yA = new int[4];
        int[] yB = new int[4];
        int[] scanDist = new int[4];

        int gMinX = int.MaxValue, gMinY = int.MaxValue;
        int gMaxX = int.MinValue, gMaxY = int.MinValue;

        int hMinX = int.MaxValue, hMinY = int.MaxValue;
        int hMaxX = int.MinValue, hMaxY = int.MinValue;

        for (int i = 0; i < 4; i++)
        {
            var lane = _config.Lanes[i];
            int lyB = Math.Max(12, lane.Y - reqScanDist);
            int lyA = Math.Max(6, lyB - gateGap);

            yA[i] = lyA;
            yB[i] = lyB;
            scanDist[i] = Math.Max(1, lane.Y - lyB);

            int padX = sideOffset + 8;
            gMinX = Math.Min(gMinX, lane.X - padX);
            gMaxX = Math.Max(gMaxX, lane.X + padX);
            gMinY = Math.Min(gMinY, lyA - 6);
            gMaxY = Math.Max(gMaxY, lyB + 6);

            hMinX = Math.Min(hMinX, lane.X - 8);
            hMaxX = Math.Max(hMaxX, lane.X + 8);
            hMinY = Math.Min(hMinY, lane.Y - 18);
            hMaxY = Math.Max(hMaxY, lane.Y + 18);
        }

        gMinX = Math.Max(0, gMinX);
        gMinY = Math.Max(0, gMinY);
        hMinX = Math.Max(0, hMinX);
        hMinY = Math.Max(0, hMinY);

        var gateCapture = new FastScreenStripCapture(gMinX, gMinY, Math.Max(1, gMaxX - gMinX + 1), Math.Max(1, gMaxY - gMinY + 1));
        var hitLineCapture = new FastScreenStripCapture(hMinX, hMinY, Math.Max(1, hMaxX - hMinX + 1), Math.Max(1, hMaxY - hMinY + 1));

        return (gateCapture, hitLineCapture, sideOffset, yA, yB, scanDist);
    }

    private unsafe void RunFeedbackLoop()
    {
        var reader = new FeedbackReader();
        FastScreenStripCapture? fbCapture = null;
        Rectangle lastBounds = Rectangle.Empty;

        try
        {
            while (!_stopRequested)
            {
                if (!_config.AutoTimingEnabled || IsPausedForSolo)
                {
                    Thread.Sleep(50);
                    continue;
                }

                Rectangle bounds = FeedbackReader.GetFeedbackBounds(_config);
                if (fbCapture is null || bounds != lastBounds)
                {
                    fbCapture?.Dispose();
                    fbCapture = new FastScreenStripCapture(bounds.X, bounds.Y, bounds.Width, bounds.Height);
                    lastBounds = bounds;
                }

                if (fbCapture.Capture())
                {
                    double obsMs = _clock.Elapsed.TotalMilliseconds;
                    if (reader.TryParseFeedback(fbCapture.BasePtr, fbCapture.Stride, fbCapture.Width, fbCapture.Height, out double errorMs))
                    {
                        _adaptiveTiming.TryObserveFeedback(obsMs, errorMs, out _);
                    }
                }

                Thread.Sleep(50);
            }
        }
        finally
        {
            fbCapture?.Dispose();
        }
    }

    private unsafe void RunLoop()
    {
        int soloMissCount = 0;
        bool pausedForSolo = false;

        FastScreenStripCapture? gateCapture = null;
        FastScreenStripCapture? hitLineCapture = null;
        Span<SpeedGateTracker.ScheduledKeyEvent> dispatchBuf = stackalloc SpeedGateTracker.ScheduledKeyEvent[8];

        Win32.timeBeginPeriod(1);
        try
        {
            var setup = CreateCapturesForConfig();
            gateCapture = setup.gateCapture;
            hitLineCapture = setup.hitLineCapture;
            int sideOffset = setup.sideOffset;
            int[] yA = setup.yA;
            int[] yB = setup.yB;
            int[] scanDist = setup.scanDist;

            Volatile.Write(ref _measuredSpeedPxPerMs, _tracker.SpeedPxPerMs);
            Volatile.Write(ref _scheduledDelayMs, Math.Max(0, scanDist[0] / _tracker.SpeedPxPerMs + _config.TimingTrimMs));

            var fpsSw = Stopwatch.StartNew();
            int frameCount = 0;
            double nextTickMs = _clock.Elapsed.TotalMilliseconds;
            double nextSoloCheckMs = 0;

            while (!_stopRequested)
            {
                if (_rebuildCaptureRequested)
                {
                    _rebuildCaptureRequested = false;
                    gateCapture.Dispose();
                    hitLineCapture.Dispose();
                    setup = CreateCapturesForConfig();
                    gateCapture = setup.gateCapture;
                    hitLineCapture = setup.hitLineCapture;
                    sideOffset = setup.sideOffset;
                    yA = setup.yA;
                    yB = setup.yB;
                    scanDist = setup.scanDist;
                }

                double nowMs = _clock.Elapsed.TotalMilliseconds;

                // 10 Hz solo check on dedicated hit-line strip
                if (_config.AutoPauseOnSolo)
                {
                    if (nowMs >= nextSoloCheckMs)
                    {
                        nextSoloCheckMs = nowMs + 100.0;
                        if (hitLineCapture.Capture())
                        {
                            bool visible = ColorDetector.IsPlayfieldVisible(
                                hitLineCapture.BasePtr,
                                hitLineCapture.Stride,
                                hitLineCapture.Width,
                                hitLineCapture.Height,
                                hitLineCapture.OriginX,
                                hitLineCapture.OriginY,
                                _config.Lanes);

                            if (!pausedForSolo)
                            {
                                if (!visible)
                                {
                                    soloMissCount++;
                                    if (soloMissCount >= 4)
                                    {
                                        pausedForSolo = true;
                                        Volatile.Write(ref _isPausedForSolo, 1);
                                        _tracker.ClearLanes();
                                        ReleaseAllLanes();
                                    }
                                }
                                else
                                {
                                    soloMissCount = 0;
                                }
                            }
                            else if (visible)
                            {
                                pausedForSolo = false;
                                soloMissCount = 0;
                                Volatile.Write(ref _isPausedForSolo, 0);
                            }
                        }
                    }
                }
                else if (pausedForSolo)
                {
                    pausedForSolo = false;
                    soloMissCount = 0;
                    Volatile.Write(ref _isPausedForSolo, 0);
                }

                double t0 = _clock.Elapsed.TotalMilliseconds;
                bool ok = !pausedForSolo && gateCapture.Capture();
                double t1 = _clock.Elapsed.TotalMilliseconds;
                Volatile.Write(ref _lastCaptureMs, t1 - t0);

                if (ok)
                {
                    nowMs = t1;
                    byte* basePtr = gateCapture.BasePtr;
                    int stride = gateCapture.Stride;
                    int capW = gateCapture.Width;
                    int capH = gateCapture.Height;
                    int originX = gateCapture.OriginX;
                    int originY = gateCapture.OriginY;

                    float headLuma = _config.HeadContrastMinLuma;
                    float tailLuma = _config.TailContrastMinLuma;
                    int releaseFrames = Math.Max(1, _config.ReleaseConfirmFrames);
                    int holdReleaseFrames = Math.Max(releaseFrames, _config.HoldReleaseConfirmFrames);
                    int gateGap = _config.GetGateGapPx();
                    double learnedOffset = _config.AutoTimingEnabled ? _adaptiveTiming.LearnedOffsetMs : 0.0;
                    double totalTrimMs = _config.TimingTrimMs + learnedOffset;

                    for (int i = 0; i < 4; i++)
                    {
                        LaneConfig lane = _config.Lanes[i];
                        int localX = lane.X - originX;
                        int localYA = yA[i] - originY;
                        int localYB = yB[i] - originY;

                        bool headA = ColorDetector.DetectNoteAtLine(
                            basePtr, stride, capW, capH,
                            localX, localYA, sideOffset, headLuma, isHeadCheck: true, lane);

                        bool headB = false;
                        bool bodyB = false;

                        if (!_tracker.IsLaneInNoteB(i))
                        {
                            headB = ColorDetector.DetectNoteAtLine(
                                basePtr, stride, capW, capH,
                                localX, localYB, sideOffset, headLuma, isHeadCheck: true, lane);
                        }
                        else
                        {
                            bodyB = ColorDetector.DetectNoteAtLine(
                                basePtr, stride, capW, capH,
                                localX, localYB, sideOffset, tailLuma, isHeadCheck: false, lane);
                        }

                        _tracker.ProcessLane(
                            i,
                            nowMs,
                            headA,
                            headB,
                            bodyB,
                            Math.Max(1, yB[i] - yA[i]),
                            scanDist[i],
                            totalTrimMs,
                            releaseFrames,
                            holdReleaseFrames);
                    }

                    Volatile.Write(ref _measuredSpeedPxPerMs, _tracker.SpeedPxPerMs);
                    Volatile.Write(ref _scheduledDelayMs, _tracker.LastDelayMs);
                }

                // Dispatch scheduled key events
                if (!pausedForSolo)
                {
                    double dispatchNow = _clock.Elapsed.TotalMilliseconds;
                    for (int i = 0; i < 4; i++)
                    {
                        int count = _tracker.DispatchLaneEvents(i, dispatchNow, dispatchBuf);
                        if (count == 0) continue;

                        ushort scanCode = _config.Lanes[i].ScanCode;
                        for (int e = 0; e < count; e++)
                        {
                            var ev = dispatchBuf[e];
                            if (ev.KeyDown)
                            {
                                KeyboardSender.SendKey(scanCode, keyDown: true);
                                Volatile.Write(ref _laneActive[i], 1);
                                Volatile.Write(ref _laneHolding[i], (_tracker.PendingEventCount(i) > 0 || _tracker.IsLaneInNoteB(i)) ? 1 : 0);
                                if (_config.AutoTimingEnabled)
                                {
                                    _adaptiveTiming.RecordKeyPress(dispatchNow);
                                }
                            }
                            else
                            {
                                KeyboardSender.SendKey(scanCode, keyDown: false);
                                Volatile.Write(ref _laneActive[i], 0);
                                Volatile.Write(ref _laneHolding[i], 0);
                            }
                        }
                    }
                }

                frameCount++;
                double fpsElapsed = fpsSw.Elapsed.TotalSeconds;
                if (fpsElapsed >= 0.5)
                {
                    Volatile.Write(ref _currentFps, frameCount / fpsElapsed);
                    frameCount = 0;
                    fpsSw.Restart();
                }

                int targetFps = Math.Clamp(_config.TargetFps, 30, 1000);
                double framePeriodMs = 1000.0 / targetFps;
                nextTickMs += framePeriodMs;

                double nowAfterMs = _clock.Elapsed.TotalMilliseconds;
                if (nextTickMs < nowAfterMs - framePeriodMs * 2)
                {
                    nextTickMs = nowAfterMs;
                }

                while (!_stopRequested)
                {
                    double remaining = nextTickMs - _clock.Elapsed.TotalMilliseconds;
                    if (remaining <= 0) break;
                    if (remaining > 1.5)
                    {
                        Thread.Sleep(1);
                    }
                    else
                    {
                        Thread.SpinWait(20);
                    }
                }
            }
        }
        finally
        {
            gateCapture?.Dispose();
            hitLineCapture?.Dispose();
            ReleaseAllLanes();
            Win32.timeEndPeriod(1);
            Volatile.Write(ref _isPausedForSolo, 0);
            Volatile.Write(ref _currentFps, 0);
            _isRunning = false;
        }
    }

    public void Dispose()
    {
        Stop();
    }
}
