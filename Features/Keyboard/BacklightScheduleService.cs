namespace HonorMagicBookHelper;

internal sealed class BacklightScheduleService : IDisposable
{
    private readonly SemaphoreSlim _applyLock = new(1, 1);
    private readonly Lock _timerLock = new();
    private readonly System.Threading.Timer _timer;
    private DateTime? _manualOverrideUntil;
    private int _manualOverrideGeneration;
    private volatile bool _disposed;
    private volatile bool _pendingSettingsChange;

    internal BacklightScheduleService()
    {
        _timer = new System.Threading.Timer(OnTimer, null, Timeout.Infinite, Timeout.Infinite);
    }

    internal void Start() => _ = ApplyIfNeededAsync();

    /// <summary>True while a manual level choice is in effect, up to the next schedule boundary.</summary>
    internal bool ManualOverrideActive
    {
        get
        {
            lock (_timerLock)
                return _manualOverrideUntil is { } until && until > DateTime.Now;
        }
    }

    internal void PrepareResumeRestore()
    {
        lock (_timerLock)
            _manualOverrideUntil = null;
    }

    internal KeyboardBacklightLevel? DesiredResumeLevel()
        => _disposed || ManualOverrideActive ? null : DesiredLevel(DateTime.Now);

    internal KeyboardBacklightLevel? DesiredStartupLevel()
        => _disposed ? null : DesiredLevel(DateTime.Now);

    internal static bool ShouldRestoreBacklightAtStartup(
        KeyboardBacklightLevel? desiredLevel,
        int? snapshotBacklightMode,
        bool hasStoredTimeout)
    {
        if (desiredLevel is { } level)
        {
            var expectedRaw = level switch
            {
                KeyboardBacklightLevel.Off => 0x02,
                KeyboardBacklightLevel.Low => 0x03,
                KeyboardBacklightLevel.High => 0x04,
                _ => (int?)null
            };
            // Always reapply when the user explicitly configured a timeout (such as 0 = always on),
            // because the EC does not expose a timeout getter and cold boot can reset its timer.
            return snapshotBacklightMode != expectedRaw || hasStoredTimeout;
        }

        return hasStoredTimeout;
    }

    internal async Task FinishResumeRestoreAsync(KeyboardBacklightLevel? appliedLevel, bool restored)
    {
        int generation;
        lock (_timerLock)
        {
            if (_disposed || (_manualOverrideUntil is { } until && until > DateTime.Now))
                return;

            generation = _manualOverrideGeneration;
        }

        if (restored && appliedLevel is { } level && !ManualOverrideActive)
            HardwareSettings.KeyboardBacklight = level;

        lock (_timerLock)
        {
            if (generation == _manualOverrideGeneration)
                _manualOverrideUntil = null;
        }

        // Avoid forcing an extra child launch when the level already matches the schedule;
        // ApplyIfNeededAsync still arms the next boundary timer and only writes if the hour flipped.
        await ApplyIfNeededAsync(force: false);
    }

    private static KeyboardBacklightLevel? DesiredLevel(DateTime now)
    {
        if (HardwareSettings.BacklightScheduleEnabled)
            return ShouldBeOn(now)
                ? HardwareSettings.BacklightScheduleLevel
                : KeyboardBacklightLevel.Off;

        // Prefer the user's explicit choice so a cold-boot sensor read of firmware Off
        // never erases the level to restore. When neither has ever been stored, leave the
        // firmware alone instead of forcing the backlight off.
        return HardwareSettings.PreferredKeyboardBacklight ?? HardwareSettings.KeyboardBacklight;
    }

    /// <summary>The schedule settings were changed from the menu - a UAC prompt is appropriate here.</summary>
    internal async Task SettingsChangedAsync()
    {
        ClearManualOverride();
        _pendingSettingsChange = true;
        // Wait for an in-flight inline write instead of dropping the update and letting a
        // later background timer tick see _pendingSettingsChange and prompt for UAC.
        await ApplyIfNeededAsync(force: true, Elevation.Interactive, waitForLock: true);
    }

    /// <summary>
    /// Interactive schedule change from the control panel: reports the real hardware outcome
    /// instead of swallowing failures behind a background-style catch.
    /// </summary>
    internal async Task<(HardwareApplyOutcome Outcome, string? Error)> ApplySettingsInlineAsync()
    {
        if (_disposed)
            return (HardwareApplyOutcome.Failed, null);

        ClearManualOverride();
        await _applyLock.WaitAsync();
        try
        {
            if (_disposed)
                return (HardwareApplyOutcome.Failed, null);

            _pendingSettingsChange = false;
            if (!HardwareSettings.BacklightScheduleEnabled)
            {
                StopTimer();
                return (HardwareApplyOutcome.Applied, null);
            }

            var now = DateTime.Now;
            var level = ShouldBeOn(now)
                ? HardwareSettings.BacklightScheduleLevel
                : KeyboardBacklightLevel.Off;

            var (outcome, error) = await HardwareCommand.ApplyInlineAsync(
                () => PrivilegedHardware.TryRunBacklightTaskAsync(level),
                "--set-keyboard-backlight",
                level.ToString());
            if (outcome == HardwareApplyOutcome.Applied && !ManualOverrideActive)
                HardwareSettings.KeyboardBacklight = level;

            ScheduleNextCheck(DateTime.Now);
            if (_pendingSettingsChange && !_disposed)
            {
                // A tray-side change arrived while this inline write held _applyLock: follow up
                // under the same lock release path without escalating a background timer later.
                _pendingSettingsChange = false;
                ScheduleNextCheck(DateTime.Now);
            }
            return (outcome, error);
        }
        finally
        {
            _applyLock.Release();
        }
    }

    internal void SetManualOverride()
    {
        if (!HardwareSettings.BacklightScheduleEnabled)
            return;

        var now = DateTime.Now;
        lock (_timerLock)
        {
            _manualOverrideUntil = GetNextBoundary(now);
            _manualOverrideGeneration++;
            ScheduleNextCheckLocked(now);
        }
    }

    private void ClearManualOverride()
    {
        lock (_timerLock)
            _manualOverrideUntil = null;
    }

    /// <summary>
    /// Brings the backlight in line with the schedule. On the timer, at startup and after
    /// wake-up this happens without human involvement, so by default
    /// the command goes only through the background task, without a UAC prompt.
    /// </summary>
    internal async Task ApplyIfNeededAsync(
        bool force = false,
        Elevation elevation = Elevation.Never,
        bool waitForLock = false)
    {
        if (_disposed)
            return;

        if (waitForLock)
            await _applyLock.WaitAsync();
        else if (!await _applyLock.WaitAsync(0))
            return;

        try
        {
            if (_disposed)
                return;
            do
            {
                var rerun = _pendingSettingsChange;
                _pendingSettingsChange = false;

                if (!HardwareSettings.BacklightScheduleEnabled)
                {
                    StopTimer();
                    return;
                }

                var now = DateTime.Now;
                lock (_timerLock)
                {
                    if (_manualOverrideUntil is { } until && now < until)
                    {
                        ScheduleNextCheckLocked(now);
                        return;
                    }

                    _manualOverrideUntil = null;
                }
                var level = ShouldBeOn(now)
                    ? HardwareSettings.BacklightScheduleLevel
                    : KeyboardBacklightLevel.Off;

                try
                {
                    var needed = force || rerun || HardwareSettings.KeyboardBacklight != level;
                    if (needed && await PrivilegedHardware.TryRunBacklightTaskAsync(level, elevation)
                        && !ManualOverrideActive)
                    {
                        // A manual choice made while the command was in flight wins. The
                        // restore path below checks this too - without it, a person who
                        // pressed Fn+Space during a slow privileged command would see the
                        // stored level jump back to the schedule's.
                        HardwareSettings.KeyboardBacklight = level;
                    }
                }
                catch (Exception exception)
                {
                    AppLog.Error("Backlight schedule hardware command failed", exception);
                }

                // The command may have crossed a boundary: schedule from the current time,
                // not from the moment the level was computed.
                ScheduleNextCheck(DateTime.Now);
            }
            while (_pendingSettingsChange && !_disposed);
        }
        finally
        {
            _applyLock.Release();
        }
    }

    public void Dispose()
    {
        lock (_timerLock)
        {
            if (_disposed)
                return;
            _disposed = true;
            _timer.Dispose();
        }
    }

    private async void OnTimer(object? state)
    {
        try
        {
            await ApplyIfNeededAsync(force: true);
            if (!_disposed && HardwareSettings.BacklightScheduleEnabled)
                ScheduleNextCheck(DateTime.Now);
        }
        catch (Exception exception)
        {
            AppLog.Error("Backlight schedule failed", exception);
        }
    }

    private void StopTimer()
    {
        lock (_timerLock)
        {
            if (!_disposed)
                _timer.Change(Timeout.Infinite, Timeout.Infinite);
        }
    }

    private void ScheduleNextCheck(DateTime now)
    {
        lock (_timerLock)
            ScheduleNextCheckLocked(now);
    }

    private void ScheduleNextCheckLocked(DateTime now)
    {
        if (_disposed || !HardwareSettings.BacklightScheduleEnabled)
            return;

        DateTime next;
        if (_manualOverrideUntil is { } until && until > now)
        {
            next = until;
        }
        else if (HardwareSettings.BacklightOnHour == HardwareSettings.BacklightOffHour)
        {
            // Equal hours mean all-day backlight with no scheduled boundary transition.
            _timer.Change(Timeout.Infinite, Timeout.Infinite);
            return;
        }
        else
        {
            next = GetNextBoundary(now);
        }

        // Subtract in UTC so a DST transition between now and the next boundary does not
        // shift the timer by an hour.
        var due = next.ToUniversalTime() - now.ToUniversalTime();
        _timer.Change(due < TimeSpan.FromMilliseconds(100) ? TimeSpan.FromMilliseconds(100) : due, Timeout.InfiniteTimeSpan);
    }

    private static bool ShouldBeOn(DateTime now)
    {
        var onHour = HardwareSettings.BacklightOnHour;
        var offHour = HardwareSettings.BacklightOffHour;
        return onHour < offHour
            ? now.Hour >= onHour && now.Hour < offHour
            : now.Hour >= onHour || now.Hour < offHour;
    }

    private static DateTime GetNextBoundary(DateTime now)
    {
        var on = now.Date.AddHours(HardwareSettings.BacklightOnHour);
        var off = now.Date.AddHours(HardwareSettings.BacklightOffHour);
        if (on <= now)
            on = on.AddDays(1);
        if (off <= now)
            off = off.AddDays(1);
        return on < off ? on : off;
    }
}
