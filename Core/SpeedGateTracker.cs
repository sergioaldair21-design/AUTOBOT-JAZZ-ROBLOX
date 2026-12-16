namespace AutoBotJazzRoblox.Core;

public sealed class SpeedGateTracker
{
    public readonly record struct ScheduledKeyEvent(double ExecuteAtMs, bool KeyDown);

    private const int QueueCapacity = 32;
    private const double MinDtMs = 18.0;
    private const double MaxDtMs = 550.0;
    private const double MinNoteIntervalMs = 35.0;
    private const double MinTapDurationMs = 28.0;
    private const double MinGapBetweenNotesMs = 12.0;
    private const double WatchdogHoldMs = 8000.0;

    private sealed class LaneState
    {
        public readonly double[] LineATimes = new double[QueueCapacity];
        public int AHead;
        public int ACount;

        public readonly ScheduledKeyEvent[] Events = new ScheduledKeyEvent[QueueCapacity];
        public int EHead;
        public int ECount;

        public int ConfirmA;
        public bool InNoteAtA;
        public int MissAtA;
        public double LastATime;

        public int ConfirmB;
        public bool InNoteAtB;
        public int MissAtB;
        public double NoteBStartMs;
        public double LastScheduledPressMs;

        public bool KeyIsDown;
        public double KeyDownSinceMs;

        public void ClearAll()
        {
            AHead = 0;
            ACount = 0;
            EHead = 0;
            ECount = 0;
            ConfirmA = 0;
            InNoteAtA = false;
            MissAtA = 0;
            LastATime = 0;
            ConfirmB = 0;
            InNoteAtB = false;
            MissAtB = 0;
            NoteBStartMs = 0;
            LastScheduledPressMs = 0;
            KeyIsDown = false;
            KeyDownSinceMs = 0;
        }

        public void EnqueueA(double t)
        {
            if (ACount >= QueueCapacity)
            {
                AHead = (AHead + 1) % QueueCapacity;
                ACount--;
            }
            int tail = (AHead + ACount) % QueueCapacity;
            LineATimes[tail] = t;
            ACount++;
        }

        public void RemoveAUpTo(int offsetInclusive)
        {
            int removeCount = offsetInclusive + 1;
            if (removeCount >= ACount)
            {
                AHead = 0;
                ACount = 0;
                return;
            }
            AHead = (AHead + removeCount) % QueueCapacity;
            ACount -= removeCount;
        }

        public void EnqueueEvent(ScheduledKeyEvent ev)
        {
            if (ECount >= QueueCapacity)
            {
                EHead = (EHead + 1) % QueueCapacity;
                ECount--;
            }
            int tail = (EHead + ECount) % QueueCapacity;
            Events[tail] = ev;
            ECount++;
        }

        public ScheduledKeyEvent PeekEvent() => Events[EHead];

        public ScheduledKeyEvent DequeueEvent()
        {
            var ev = Events[EHead];
            EHead = (EHead + 1) % QueueCapacity;
            ECount--;
            return ev;
        }

        public void ClampLastKeyUpBefore(double nowMs, double maxReleaseAtMs)
        {
            if (ECount <= 0) return;
            int lastIdx = (EHead + ECount - 1) % QueueCapacity;
            var last = Events[lastIdx];
            if (!last.KeyDown && last.ExecuteAtMs > maxReleaseAtMs)
            {
                Events[lastIdx] = new ScheduledKeyEvent(Math.Max(nowMs, maxReleaseAtMs), false);
            }
        }
    }

    private readonly LaneState[] _lanes = [new(), new(), new(), new()];
    private double _speedPxPerMs;
    private int _validSpeedSamples;
    private double _pendingOutlierSpeed;
    private int _pendingOutlierCount;

    public double SpeedPxPerMs => _speedPxPerMs;
    public double LastDelayMs { get; private set; }

    public int AcceptedNotes { get; private set; }
    public int RejectedLineBNoMatch { get; private set; }
    public int ExpiredLineA { get; private set; }
    public int PrematureHoldDropsPrevented { get; private set; }

    public SpeedGateTracker(double initialSpeedPxPerMs)
    {
        _speedPxPerMs = Math.Max(0.25, initialSpeedPxPerMs);
    }

    public void Reset(double initialSpeedPxPerMs)
    {
        for (int i = 0; i < 4; i++) _lanes[i].ClearAll();
        _speedPxPerMs = Math.Max(0.25, initialSpeedPxPerMs);
        _validSpeedSamples = 0;
        _pendingOutlierSpeed = 0;
        _pendingOutlierCount = 0;
    }

    public void ResetDiagnostics()
    {
        AcceptedNotes = 0;
        RejectedLineBNoMatch = 0;
        ExpiredLineA = 0;
        PrematureHoldDropsPrevented = 0;
    }

    public void ClearLanes()
    {
        for (int i = 0; i < 4; i++) _lanes[i].ClearAll();
    }

    public bool IsLaneInNoteB(int laneIndex) => _lanes[laneIndex].InNoteAtB;
    public int PendingEventCount(int laneIndex) => _lanes[laneIndex].ECount;
    public bool IsKeyDown(int laneIndex) => _lanes[laneIndex].KeyIsDown;

    public void ProcessLane(
        int laneIndex,
        double nowMs,
        bool headA,
        bool headB,
        bool bodyB,
        int gateGapPx,
        int scanDistPx,
        double totalTrimMs,
        int releaseConfirmFrames,
        int holdReleaseConfirmFrames)
    {
        var lane = _lanes[laneIndex];

        // 1. Expire stale Line A crossings
        while (lane.ACount > 0)
        {
            double oldest = lane.LineATimes[lane.AHead];
            if (nowMs - oldest > MaxDtMs)
            {
                lane.RemoveAUpTo(0);
                ExpiredLineA++;
            }
            else
            {
                break;
            }
        }

        // 2. Line A state with 2-frame rising edge confirmation
        if (!lane.InNoteAtA)
        {
            if (headA)
            {
                lane.ConfirmA++;
                if (lane.ConfirmA >= 2)
                {
                    lane.InNoteAtA = true;
                    lane.ConfirmA = 0;
                    lane.MissAtA = 0;
                    if (nowMs - lane.LastATime >= MinNoteIntervalMs)
                    {
                        lane.LastATime = nowMs;
                        lane.EnqueueA(nowMs);
                    }
                }
            }
            else
            {
                lane.ConfirmA = 0;
            }
        }
        else
        {
            if (headA)
            {
                lane.MissAtA = 0;
            }
            else
            {
                lane.MissAtA++;
                if (lane.MissAtA >= 2)
                {
                    lane.InNoteAtA = false;
                    lane.MissAtA = 0;
                }
            }
        }

        // 3. Line B state with 2-frame rising edge confirmation + mandatory A->B match
        if (!lane.InNoteAtB)
        {
            if (headB)
            {
                lane.ConfirmB++;
                if (lane.ConfirmB >= 2)
                {
                    lane.ConfirmB = 0;
                    if (TryMatchLineACrossing(lane, nowMs, gateGapPx))
                    {
                        double delayMs = Math.Max(0.0, (scanDistPx / _speedPxPerMs) + totalTrimMs);
                        LastDelayMs = delayMs;

                        double pressAt = nowMs + delayMs;
                        lane.ClampLastKeyUpBefore(nowMs, pressAt - MinGapBetweenNotesMs);
                        lane.EnqueueEvent(new ScheduledKeyEvent(pressAt, KeyDown: true));

                        lane.InNoteAtB = true;
                        lane.MissAtB = 0;
                        lane.NoteBStartMs = nowMs;
                        lane.LastScheduledPressMs = pressAt;
                        AcceptedNotes++;
                    }
                    else
                    {
                        RejectedLineBNoMatch++;
                    }
                }
            }
            else
            {
                lane.ConfirmB = 0;
            }
        }
        else
        {
            bool isHold = (nowMs - lane.NoteBStartMs >= 65.0) || lane.InNoteAtA;

            if (bodyB)
            {
                lane.MissAtB = 0;
            }
            else if (lane.InNoteAtA)
            {
                // Tail is still visibly present at Line A above; prevent premature hold drop
                lane.MissAtB = 0;
                PrematureHoldDropsPrevented++;
            }
            else
            {
                lane.MissAtB++;
                int requiredFrames = isHold
                    ? Math.Max(releaseConfirmFrames, holdReleaseConfirmFrames)
                    : Math.Max(1, releaseConfirmFrames);

                if (lane.MissAtB >= requiredFrames)
                {
                    lane.InNoteAtB = false;
                    lane.MissAtB = 0;

                    double delayMs = Math.Max(0.0, (scanDistPx / _speedPxPerMs) + totalTrimMs);
                    double releaseAt = Math.Max(nowMs + delayMs, lane.LastScheduledPressMs + MinTapDurationMs);
                    lane.EnqueueEvent(new ScheduledKeyEvent(releaseAt, KeyDown: false));
                }
            }
        }
    }

    private bool TryMatchLineACrossing(LaneState lane, double nowMs, int gateGapPx)
    {
        if (lane.ACount == 0) return false;

        bool hasCalibratedSpeed = _validSpeedSamples >= 1;
        double expectedDt = hasCalibratedSpeed ? gateGapPx / _speedPxPerMs : 0.0;
        double minDt = hasCalibratedSpeed ? Math.Max(MinDtMs, expectedDt * 0.55) : MinDtMs;
        double maxDt = hasCalibratedSpeed ? Math.Min(MaxDtMs, expectedDt * 1.55) : MaxDtMs;

        int bestOffset = -1;
        double bestScore = double.MaxValue;
        double bestDt = 0.0;

        for (int offset = 0; offset < lane.ACount; offset++)
        {
            double tA = lane.LineATimes[(lane.AHead + offset) % QueueCapacity];
            double dt = nowMs - tA;
            if (dt < minDt || dt > maxDt) continue;

            double score = hasCalibratedSpeed ? Math.Abs(dt - expectedDt) : -dt;
            if (score < bestScore)
            {
                bestScore = score;
                bestOffset = offset;
                bestDt = dt;
            }
        }

        if (bestOffset < 0)
        {
            return false;
        }

        if (bestOffset > 0)
        {
            ExpiredLineA += bestOffset;
        }
        lane.RemoveAUpTo(bestOffset);

        double measured = Math.Max(0.15, gateGapPx / bestDt);
        UpdateSpeedWithOutlierGuard(measured);
        return true;
    }

    private void UpdateSpeedWithOutlierGuard(double measured)
    {
        if (_validSpeedSamples < 2)
        {
            _speedPxPerMs = _speedPxPerMs * 0.5 + measured * 0.5;
            _validSpeedSamples++;
            _pendingOutlierCount = 0;
            return;
        }

        if (measured >= _speedPxPerMs * 0.65 && measured <= _speedPxPerMs * 1.45)
        {
            _speedPxPerMs = _speedPxPerMs * 0.65 + measured * 0.35;
            _validSpeedSamples++;
            _pendingOutlierCount = 0;
            return;
        }

        // Require 2 consistent outlier readings to accept a genuine tempo change
        if (_pendingOutlierCount == 1 && Math.Abs(measured - _pendingOutlierSpeed) <= _pendingOutlierSpeed * 0.20)
        {
            _speedPxPerMs = _speedPxPerMs * 0.4 + measured * 0.6;
            _pendingOutlierCount = 0;
        }
        else
        {
            _pendingOutlierSpeed = measured;
            _pendingOutlierCount = 1;
        }
    }

    public int DispatchLaneEvents(int laneIndex, double nowMs, Span<ScheduledKeyEvent> outEvents)
    {
        var lane = _lanes[laneIndex];
        int written = 0;

        while (lane.ECount > 0 && written < outEvents.Length && nowMs >= lane.PeekEvent().ExecuteAtMs)
        {
            var ev = lane.DequeueEvent();
            outEvents[written++] = ev;
            if (ev.KeyDown)
            {
                lane.KeyIsDown = true;
                lane.KeyDownSinceMs = nowMs;
            }
            else
            {
                lane.KeyIsDown = false;
            }
        }

        // Safety watchdog against stuck keys
        if (lane.KeyIsDown && lane.ECount == 0 && !lane.InNoteAtB && (nowMs - lane.KeyDownSinceMs) > WatchdogHoldMs)
        {
            if (written < outEvents.Length)
            {
                lane.KeyIsDown = false;
                outEvents[written++] = new ScheduledKeyEvent(nowMs, KeyDown: false);
            }
        }

        return written;
    }
}
