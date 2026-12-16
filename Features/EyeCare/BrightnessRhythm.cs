using System.Runtime.InteropServices;

namespace HonorMagicBookHelper;

/// <summary>
/// The "natural light" rhythm PC Manager calls 类自然光护眼: the backlight rises a few percent
/// and falls back over a minute, so the panel never sits at one brightness for hours.
///
/// The shape and the limits are Honor's own: interval 60 s, rise at most 5 points, only between
/// 53 % and 93 %, and only on AC power or with at least 60 % battery (from its
/// <c>NatualLight</c> block). A manual brightness change is adopted as the new baseline instead
/// of being fought, which is what keeps the feature from feeling like a stuck slider.
/// </summary>
internal sealed class BrightnessRhythm : IDisposable
{
    private const int Minimum = 53;
    private const int Maximum = 93;
    private const int MaxRise = 5;
    private const int MinBatteryPercent = 60;
    private const int CycleSeconds = 60;

    /// <summary>
    /// How often the slider is read back. It is a WMI round trip, and at one second it was
    /// 3,600 of them an hour for a value only a person can change; five seconds still
    /// notices a manual move well inside the minute-long cycle.
    /// </summary>
    private const int ReadIntervalMilliseconds = 5_000;
    private const int PausedIntervalMilliseconds = 15_000;
    private const int MinTimerDelayMilliseconds = 100;

    private readonly System.Threading.Timer _timer;
    private readonly Lock _gate = new();
    private int _baseline;
    private int _written;
    private long _cycleStart;
    private long _lastRead;
    private bool _active;
    private bool _driving;
    private bool _disposed;

    internal BrightnessRhythm()
    {
        _timer = new System.Threading.Timer(_ => Tick(), null, Timeout.Infinite, Timeout.Infinite);
    }

    internal bool IsActive
    {
        get { lock (_gate) return _active; }
    }

    internal void Start()
    {
        lock (_gate)
        {
            if (_disposed || _active)
                return;

            var current = BrightnessController.Read();
            if (current is not { } level)
                return;

            _baseline = level;
            _written = level;
            _cycleStart = Environment.TickCount64;
            // The read above was taken a moment ago: the first tick must not repeat it.
            _lastRead = Environment.TickCount64;
            _active = true;
            _timer.Change(0, Timeout.Infinite);
            AppLog.Info($"Brightness rhythm started at {level} %");
        }
    }

    /// <summary>Restores the level the rhythm started from, unless the person changed it since.</summary>
    internal void Stop()
    {
        lock (_gate)
        {
            RestoreLocked();
            _timer.Change(Timeout.Infinite, Timeout.Infinite);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            RestoreLocked();
            _disposed = true;
            _timer.Change(Timeout.Infinite, Timeout.Infinite);
        }

        _timer.Dispose();
    }

    private void Tick()
    {
        lock (_gate)
        {
            if (_disposed || !_active)
                return;

            var paused = false;
            try
            {
                if (!ShouldRun(out var reason))
                {
                    paused = true;
                    if (_driving)
                    {
                        SetLocked(_baseline);
                        _driving = false;
                        AppLog.Info($"Brightness rhythm paused: {reason}");
                    }

                    return;
                }

                var now = Environment.TickCount64;
                if (now - _lastRead >= ReadIntervalMilliseconds)
                {
                    _lastRead = now;
                    var current = BrightnessController.Read();
                    if (current is not { } level)
                        return;

                    // Somebody moved the slider: the new level becomes the baseline and the cycle
                    // restarts, instead of the rhythm yanking the value back a second later.
                    if (level != _written)
                    {
                        _baseline = level;
                        _written = level;
                        _cycleStart = now;
                    }
                }

                if (_baseline < Minimum || _baseline >= Maximum)
                {
                    if (_driving)
                    {
                        // Nothing was written while the baseline is out of range, so the level
                        // that is on screen is still the last one read.
                        _driving = false;
                        _written = _baseline;
                    }

                    return;
                }

                var target = _baseline + (int)Math.Round(Math.Min(MaxRise, Maximum - _baseline) * Rise());
                if (target == _written)
                    return;

                if (SetLocked(target))
                    _driving = true;
            }
            finally
            {
                if (!_disposed && _active)
                    ArmNextLocked(Environment.TickCount64, paused);
            }
        }
    }

    private void ArmNextLocked(long now, bool paused)
    {
        var delay = ComputeNextDelayMilliseconds(now, _cycleStart, _lastRead, _baseline, paused);
        _timer.Change(delay, Timeout.Infinite);
    }

    /// <summary>
    /// Arms a one-shot timer for the earliest of the next 5 s manual-slider poll or the next
    /// integer brightness step transition, so the 30 s plateau wakes every 5 s and paused runs
    /// back off to 15 s instead of polling once per second.
    /// </summary>
    internal static int ComputeNextDelayMilliseconds(
        long now, long cycleStart, long lastRead, int baseline, bool paused)
    {
        if (paused)
            return PausedIntervalMilliseconds;

        var untilRead = Math.Max(0L, ReadIntervalMilliseconds - (now - lastRead));
        if (baseline < Minimum || baseline >= Maximum)
            return (int)Math.Clamp(untilRead, MinTimerDelayMilliseconds, ReadIntervalMilliseconds);

        var riseRange = Math.Min(MaxRise, Maximum - baseline);
        var periodMs = CycleSeconds * 1000L;
        var elapsedMs = (now - cycleStart) % periodMs;
        if (elapsedMs < 0)
            elapsedMs += periodMs;

        var untilStep = NextStepTransitionDelayMilliseconds(elapsedMs, riseRange);
        return (int)Math.Clamp(Math.Min(untilRead, untilStep), MinTimerDelayMilliseconds, ReadIntervalMilliseconds);
    }

    internal static long NextStepTransitionDelayMilliseconds(long elapsedMs, int riseRange)
    {
        if (riseRange <= 0)
            return ReadIntervalMilliseconds;

        var firstUpMs = TransitionToStepUpMilliseconds(0, riseRange);
        if (elapsedMs < 30_000)
            return firstUpMs - elapsedMs;

        var phase = elapsedMs < 40_000
            ? (elapsedMs - 30_000) / 10_000.0
            : (60_000 - elapsedMs) / 20_000.0;
        var currentStep = (int)Math.Round(riseRange * ((1.0 - Math.Cos(phase * Math.PI)) / 2.0));

        if (elapsedMs < 40_000)
        {
            if (currentStep < riseRange)
                return Math.Max(MinTimerDelayMilliseconds, TransitionToStepUpMilliseconds(currentStep, riseRange) - elapsedMs);

            return Math.Max(MinTimerDelayMilliseconds, TransitionToStepDownMilliseconds(riseRange, riseRange) - elapsedMs);
        }

        if (currentStep > 0)
            return Math.Max(MinTimerDelayMilliseconds, TransitionToStepDownMilliseconds(currentStep, riseRange) - elapsedMs);

        return Math.Max(MinTimerDelayMilliseconds, (60_000 - elapsedMs) + firstUpMs);
    }

    private static long TransitionToStepUpMilliseconds(int currentStep, int riseRange)
    {
        var threshold = Math.Clamp((currentStep + 0.5) / riseRange, 0.0, 1.0);
        var phase = Math.Acos(Math.Clamp(1.0 - 2.0 * threshold, -1.0, 1.0)) / Math.PI;
        return (long)Math.Ceiling(30_000.0 + phase * 10_000.0) + 50;
    }

    private static long TransitionToStepDownMilliseconds(int currentStep, int riseRange)
    {
        var threshold = Math.Clamp((currentStep - 0.5) / riseRange, 0.0, 1.0);
        var phase = Math.Acos(Math.Clamp(1.0 - 2.0 * threshold, -1.0, 1.0)) / Math.PI;
        return (long)Math.Ceiling(60_000.0 - phase * 20_000.0) + 50;
    }

    /// <summary>
    /// 0 for the first half of the minute, a cosine rise over ten seconds, then a slower fall
    /// over twenty: the same asymmetry Honor's IncreaseGradualTime / DecreaseGradulaTime pairs.
    /// </summary>
    private double Rise()
    {
        var seconds = (Environment.TickCount64 - _cycleStart) / 1000.0 % CycleSeconds;
        var phase = seconds < 30 ? 0 : seconds < 40 ? (seconds - 30) / 10 : (60 - seconds) / 20;
        return (1 - Math.Cos(phase * Math.PI)) / 2;
    }

    private bool ShouldRun(out string reason)
    {
        reason = string.Empty;
        if (!GetSystemPowerStatus(out var status))
        {
            reason = "power status is unavailable";
            return false;
        }

        // SystemStatusFlag bit 0: battery saver is on.
        if ((status.SystemStatus & 1) != 0)
        {
            reason = "battery saver is on";
            return false;
        }

        if (status.AcLineStatus == 1)
            return true;

        if (status.BatteryLifePercent is 255 or < MinBatteryPercent)
        {
            reason = "battery is below 60 %";
            return false;
        }

        return true;
    }

    private bool SetLocked(int level)
    {
        if (!BrightnessController.Set(level))
            return false;
        _written = level;
        return true;
    }

    private void RestoreLocked()
    {
        if (!_active)
            return;

        // Only undo what this component wrote: if the person set another level in the meantime,
        // putting the remembered baseline back would be the surprise, not the help.
        if (_driving && BrightnessController.Read() == _written)
            BrightnessController.Set(_baseline);

        _active = false;
        _driving = false;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus
    {
        internal byte AcLineStatus;
        internal byte BatteryFlags;
        internal byte BatteryLifePercent;
        internal byte SystemStatus;
        internal uint BatteryLifeTime;
        internal uint BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out PowerStatus status);
}
