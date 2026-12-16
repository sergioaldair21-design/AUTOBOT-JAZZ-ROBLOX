namespace AutoBotJazzRoblox.Core;

public sealed class AdaptiveTimingController
{
    private const int PressHistorySize = 32;
    private const int ErrorWindowSize = 7;

    private readonly BotConfig _config;
    private readonly object _sync = new();

    private readonly double[] _pressTimes = new double[PressHistorySize];
    private int _pressHead;
    private int _pressCount;

    private readonly double[] _errorWindow = new double[ErrorWindowSize];
    private int _errorHead;
    private int _errorCount;

    private double _learnedOffsetMs;
    private double _lastErrorMs;
    private double _lastAcceptedObsMs = -1000.0;
    private double _lastObservedErrorMs;
    private int _isInconsistentPaused;
    private int _acceptedSamples;

    public double LearnedOffsetMs => Volatile.Read(ref _learnedOffsetMs);
    public double LastErrorMs => Volatile.Read(ref _lastErrorMs);
    public bool IsInconsistentPaused => Volatile.Read(ref _isInconsistentPaused) != 0;
    public int AcceptedSamples => Volatile.Read(ref _acceptedSamples);

    public AdaptiveTimingController(BotConfig config)
    {
        _config = config;
    }

    public void RecordKeyPress(double nowMs)
    {
        lock (_sync)
        {
            int idx = (_pressHead + _pressCount) % PressHistorySize;
            if (_pressCount < PressHistorySize)
            {
                _pressTimes[idx] = nowMs;
                _pressCount++;
            }
            else
            {
                _pressTimes[_pressHead] = nowMs;
                _pressHead = (_pressHead + 1) % PressHistorySize;
            }
        }
    }

    public bool TryObserveFeedback(double obsMs, double errorMs, out string? rejectReason)
    {
        if (errorMs < -180.0 || errorMs > 180.0)
        {
            rejectReason = "out_of_range";
            return false;
        }

        lock (_sync)
        {
            if (obsMs - _lastAcceptedObsMs < 110.0 && Math.Abs(errorMs - _lastObservedErrorMs) < 3.0)
            {
                rejectReason = "duplicate_frame";
                return false;
            }

            // Associate with recent key press in [obsMs - 350, obsMs - 20]
            int matchGroups = 0;
            double lastMatchTime = -1000.0;
            for (int i = 0; i < _pressCount; i++)
            {
                double t = _pressTimes[(_pressHead + i) % PressHistorySize];
                double age = obsMs - t;
                if (age >= 20.0 && age <= 350.0)
                {
                    if (matchGroups == 0 || Math.Abs(t - lastMatchTime) > 25.0)
                    {
                        matchGroups++;
                        lastMatchTime = t;
                    }
                }
            }

            if (matchGroups == 0)
            {
                rejectReason = "no_recent_press";
                return false;
            }

            if (matchGroups > 1)
            {
                rejectReason = "ambiguous_press";
                return false;
            }

            // Check outlier against existing window before accepting
            if (_errorCount >= 4)
            {
                double currentMedian = ComputeMedianLocked();
                if (Math.Abs(errorMs - currentMedian) > 40.0)
                {
                    rejectReason = "outlier";
                    return false;
                }
            }

            int eIdx = (_errorHead + _errorCount) % ErrorWindowSize;
            if (_errorCount < ErrorWindowSize)
            {
                _errorWindow[eIdx] = errorMs;
                _errorCount++;
            }
            else
            {
                _errorWindow[_errorHead] = errorMs;
                _errorHead = (_errorHead + 1) % ErrorWindowSize;
            }

            _lastAcceptedObsMs = obsMs;
            _lastObservedErrorMs = errorMs;
            Volatile.Write(ref _lastErrorMs, errorMs);
            Interlocked.Increment(ref _acceptedSamples);

            if (_errorCount >= 3)
            {
                double median = ComputeMedianLocked();
                double mad = ComputeMadLocked(median);

                if (mad > 35.0)
                {
                    Volatile.Write(ref _isInconsistentPaused, 1);
                    rejectReason = null;
                    return true;
                }

                Volatile.Write(ref _isInconsistentPaused, 0);

                if (Math.Abs(median) > _config.AutoTimingDeadzoneMs)
                {
                    double step = Math.Clamp(-median * _config.AutoTimingLearningRate, -4.0, 4.0);
                    double maxOff = Math.Max(5.0, _config.AutoTimingMaxOffsetMs);
                    double next = Math.Clamp(_learnedOffsetMs + step, -maxOff, maxOff);
                    Volatile.Write(ref _learnedOffsetMs, next);
                }
            }

            rejectReason = null;
            return true;
        }
    }

    public void Reset()
    {
        lock (_sync)
        {
            _pressHead = 0;
            _pressCount = 0;
            _errorHead = 0;
            _errorCount = 0;
            _lastAcceptedObsMs = -1000.0;
            _lastObservedErrorMs = 0.0;
            Volatile.Write(ref _learnedOffsetMs, 0.0);
            Volatile.Write(ref _lastErrorMs, 0.0);
            Volatile.Write(ref _isInconsistentPaused, 0);
            Volatile.Write(ref _acceptedSamples, 0);
        }
    }

    private double ComputeMedianLocked()
    {
        Span<double> tmp = stackalloc double[ErrorWindowSize];
        for (int i = 0; i < _errorCount; i++)
        {
            tmp[i] = _errorWindow[(_errorHead + i) % ErrorWindowSize];
        }
        tmp[.._errorCount].Sort();
        int mid = _errorCount / 2;
        return (_errorCount & 1) == 1 ? tmp[mid] : (tmp[mid - 1] + tmp[mid]) * 0.5;
    }

    private double ComputeMadLocked(double median)
    {
        Span<double> devs = stackalloc double[ErrorWindowSize];
        for (int i = 0; i < _errorCount; i++)
        {
            devs[i] = Math.Abs(_errorWindow[(_errorHead + i) % ErrorWindowSize] - median);
        }
        devs[.._errorCount].Sort();
        int mid = _errorCount / 2;
        return (_errorCount & 1) == 1 ? devs[mid] : (devs[mid - 1] + devs[mid]) * 0.5;
    }
}
