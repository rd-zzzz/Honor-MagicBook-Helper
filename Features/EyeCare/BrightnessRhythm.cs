using System.Runtime.InteropServices;

namespace HonorMagicBookHelper;

internal enum NaturalLightStartFailure
{
    BrightnessUnavailable,
    BrightnessOutOfRange,
    PowerUnavailable,
    BatterySaver,
    BatteryTooLow
}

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
    internal const int Minimum = 53;
    internal const int Maximum = 93;
    internal const int MaxRise = 5;
    internal const int MinBatteryPercent = 60;
    private const int CycleSeconds = 60;

    /// <summary>
    /// How often the slider is read back during the active cycle. Fifteen seconds cuts WMI
    /// wakeups threefold while still picking up a manual brightness change inside every minute.
    /// </summary>
    private const int ReadIntervalMilliseconds = 15_000;
    private const int PausedIntervalMilliseconds = 60_000;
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
    private int _generation;
    private int _ticking;
    private readonly ManualResetEventSlim _tickDone = new(initialState: true);

    internal BrightnessRhythm()
    {
        _timer = new System.Threading.Timer(_ => Tick(), null, Timeout.Infinite, Timeout.Infinite);
    }

    internal bool IsActive
    {
        get { lock (_gate) return _active; }
    }

    internal static NaturalLightStartFailure? EvaluateStartCondition(
        int? brightness, bool powerAvailable, bool batterySaver, bool onAc, int batteryPercent)
    {
        if (brightness is not { } level)
            return NaturalLightStartFailure.BrightnessUnavailable;
        if (level < Minimum || level >= Maximum)
            return NaturalLightStartFailure.BrightnessOutOfRange;
        if (!powerAvailable)
            return NaturalLightStartFailure.PowerUnavailable;
        if (batterySaver)
            return NaturalLightStartFailure.BatterySaver;
        if (!onAc && batteryPercent is 255 or < MinBatteryPercent)
            return NaturalLightStartFailure.BatteryTooLow;
        return null;
    }

    internal void Start() => _ = Start(validateConditions: false, out _, out _);

    internal bool Start(bool validateConditions, out NaturalLightStartFailure? failure, out int? brightness)
    {
        failure = null;
        brightness = null;
        int generation;
        lock (_gate)
        {
            if (_disposed)
            {
                failure = NaturalLightStartFailure.BrightnessUnavailable;
                return false;
            }
            if (_active)
                return true;
            generation = _generation;
        }

        // Read WMI brightness outside _gate so Stop/Dispose are never blocked by a slow provider.
        brightness = BrightnessController.Read();
        if (validateConditions)
        {
            var powerAvailable = GetSystemPowerStatus(out var status);
            failure = EvaluateStartCondition(
                brightness,
                powerAvailable,
                powerAvailable && (status.SystemStatus & 1) != 0,
                powerAvailable && status.AcLineStatus == 1,
                powerAvailable ? status.BatteryLifePercent : 255);
            if (failure is not null)
                return false;
        }
        if (brightness is not { } level)
        {
            if (!validateConditions)
                AppLog.Info("Brightness rhythm could not start: initial brightness read failed");
            failure = NaturalLightStartFailure.BrightnessUnavailable;
            return false;
        }

        lock (_gate)
        {
            if (_disposed || generation != _generation)
            {
                failure = NaturalLightStartFailure.BrightnessUnavailable;
                return false;
            }
            if (_active)
                return true;

            _baseline = level;
            _written = level;
            _cycleStart = Environment.TickCount64;
            // The read above was taken a moment ago: the first tick must not repeat it.
            _lastRead = Environment.TickCount64;
            _active = true;
            _timer.Change(0, Timeout.Infinite);
            AppLog.Info($"Brightness rhythm started at {level} %");
            return true;
        }
    }

    /// <summary>Restores the level the rhythm started from, unless the person changed it since.</summary>
    internal void Stop()
    {
        var pending = DetachForRestore(dispose: false);
        // DI-E2: wait outside _gate for any in-flight tick to finish writing before restoring baseline.
        _tickDone.Wait(500);
        RestoreOutsideLock(pending);
    }

    public void Dispose()
    {
        var pending = DetachForRestore(dispose: true);
        _tickDone.Wait(500);
        _timer.Dispose();
        RestoreOutsideLock(pending);
        _tickDone.Dispose();
    }

    private (bool Restore, int Baseline, int Written) DetachForRestore(bool dispose)
    {
        lock (_gate)
        {
            if (dispose && _disposed)
                return (false, 0, 0);

            _generation++;
            var restore = _active && _driving;
            var baseline = _baseline;
            var written = _written;
            _active = false;
            _driving = false;
            if (dispose)
                _disposed = true;
            if (!_disposed || dispose)
                _timer.Change(Timeout.Infinite, Timeout.Infinite);
            return (restore, baseline, written);
        }
    }

    private static void RestoreOutsideLock((bool Restore, int Baseline, int Written) pending)
    {
        if (!pending.Restore)
            return;

        // Only undo what this component wrote: if the person set another level in the meantime,
        // putting the remembered baseline back would be the surprise, not the help.
        if (BrightnessController.Read() == pending.Written)
            BrightnessController.Set(pending.Baseline);
    }

    private void Tick()
    {
        if (Interlocked.Exchange(ref _ticking, 1) != 0)
            return;
        _tickDone.Reset();

        var paused = false;
        try
        {
            int generation;
            int baseline;
            int written;
            long cycleStart;
            long lastRead;
            bool driving;
            lock (_gate)
            {
                if (_disposed || !_active)
                    return;
                generation = _generation;
                baseline = _baseline;
                written = _written;
                cycleStart = _cycleStart;
                lastRead = _lastRead;
                driving = _driving;
            }

            if (!ShouldRun(out var reason))
            {
                paused = true;
                if (driving)
                {
                    if (BrightnessController.Set(baseline))
                    {
                        lock (_gate)
                        {
                            if (!_disposed && _active && generation == _generation)
                            {
                                _written = baseline;
                                _driving = false;
                            }
                        }
                        AppLog.Info($"Brightness rhythm paused: {reason}");
                    }
                }
                return;
            }

            var now = Environment.TickCount64;
            if (now - lastRead >= ReadIntervalMilliseconds)
            {
                lastRead = now;
                var current = BrightnessController.Read();
                if (current is not { } level)
                {
                    lock (_gate)
                    {
                        if (!_disposed && _active && generation == _generation)
                            _lastRead = lastRead;
                    }
                    return;
                }

                // Somebody moved the slider: the new level becomes the baseline and the cycle
                // restarts, instead of the rhythm yanking the value back a second later.
                if (level != written)
                {
                    baseline = level;
                    written = level;
                    cycleStart = now;
                }

                lock (_gate)
                {
                    if (_disposed || !_active || generation != _generation)
                        return;
                    _lastRead = lastRead;
                    _baseline = baseline;
                    _written = written;
                    _cycleStart = cycleStart;
                }
            }

            if (baseline < Minimum || baseline >= Maximum)
            {
                if (driving)
                {
                    lock (_gate)
                    {
                        if (!_disposed && _active && generation == _generation)
                        {
                            // Nothing was written while the baseline is out of range, so the level
                            // that is on screen is still the last one read.
                            _driving = false;
                            _written = baseline;
                        }
                    }
                }
                return;
            }

            var target = ComputeTarget(baseline, (Environment.TickCount64 - _cycleStart) / 1000.0);
            if (target == written)
                return;

            // DI-E1: read live brightness right before writing a stepped target so a manual
            // slider/hotkey change inside the 15s poll gap becomes the new baseline instead of
            // being overwritten by the old curve.
            var live = BrightnessController.Read();
            if (live is not { } liveLevel)
                return;
            if (liveLevel != written)
            {
                lock (_gate)
                {
                    if (!_disposed && _active && generation == _generation)
                    {
                        _baseline = liveLevel;
                        _written = liveLevel;
                        _cycleStart = Environment.TickCount64;
                        _lastRead = _cycleStart;
                        _driving = false;
                    }
                }
                return;
            }

            lock (_gate)
            {
                if (_disposed || !_active || generation != _generation)
                    return;
            }

            if (BrightnessController.Set(target))
            {
                lock (_gate)
                {
                    if (!_disposed && _active && generation == _generation)
                    {
                        _written = target;
                        _driving = true;
                    }
                }
            }
        }
        finally
        {
            lock (_gate)
            {
                if (!_disposed && _active)
                    ArmNextLocked(Environment.TickCount64, paused);
            }
            Interlocked.Exchange(ref _ticking, 0);
            _tickDone.Set();
        }
    }

    private void ArmNextLocked(long now, bool paused)
    {
        var delay = ComputeNextDelayMilliseconds(now, _cycleStart, _lastRead, _baseline, paused);
        _timer.Change(delay, Timeout.Infinite);
    }

    /// <summary>
    /// Arms a one-shot timer for the earlier of the next 15 s manual-slider poll or the next
    /// integer brightness step transition, and backs off to 60 s while paused.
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
    internal static double RiseAt(double elapsedSeconds)
    {
        var seconds = ((elapsedSeconds % CycleSeconds) + CycleSeconds) % CycleSeconds;
        var phase = seconds < 30 ? 0 : seconds < 40 ? (seconds - 30) / 10 : (60 - seconds) / 20;
        return (1 - Math.Cos(phase * Math.PI)) / 2;
    }

    internal static int ComputeTarget(int baseline, double elapsedSeconds)
        => baseline + (int)Math.Round(Math.Min(MaxRise, Maximum - baseline) * RiseAt(elapsedSeconds));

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
