namespace HonorMagicBookHelper;

internal sealed class BacklightScheduleService : IDisposable
{
    private readonly SemaphoreSlim _applyLock = new(1, 1);
    private readonly Lock _timerLock = new();
    private const int RetryDelayMilliseconds = 5000;
    private readonly System.Threading.Timer _timer;
    private readonly System.Threading.Timer _retryTimer;
    private DateTime? _manualOverrideUntil;
    private int _manualOverrideGeneration;
    private volatile bool _disposed;
    private volatile bool _pendingSettingsChange;

    internal BacklightScheduleService()
    {
        _timer = new System.Threading.Timer(OnTimer, null, Timeout.Infinite, Timeout.Infinite);
        _retryTimer = new System.Threading.Timer(OnRetryTimer, null, Timeout.Infinite, Timeout.Infinite);
    }

    internal void Start() => _ = ApplyIfNeededAsync();

    /// <summary>True while a manual level choice is in effect, up to the next schedule boundary.</summary>
    internal bool ManualOverrideActive
    {
        get
        {
            lock (_timerLock)
                return IsManualOverrideActive(DateTime.Now, _manualOverrideUntil);
        }
    }

    internal void PrepareResumeRestore()
    {
        lock (_timerLock)
        {
            // IN-K02: only clear an expired/invalid override; preserve an active manual
            // choice across display-off, lock screen, or sleep until the next boundary.
            if (_manualOverrideUntil is { } until
                && !IsManualOverrideActive(DateTime.Now, until))
                _manualOverrideUntil = null;
        }
    }

    internal KeyboardBacklightLevel? DesiredResumeLevel()
    {
        if (_disposed)
            return null;
        // IN-K02: keep restoring the user's manual level after wake instead of skipping
        // hardware restoration or snapping back to the schedule level.
        if (ManualOverrideActive)
            return HardwareSettings.PreferredKeyboardBacklight ?? HardwareSettings.KeyboardBacklight;
        return DesiredLevel(DateTime.Now);
    }

    internal KeyboardBacklightLevel? DesiredStartupLevel()
        => _disposed ? null : DesiredLevel(DateTime.Now);

    internal static bool ShouldRestoreBacklightAtStartup(
        KeyboardBacklightLevel? desiredLevel,
        int? snapshotBacklightMode,
        bool hasStoredTimeout,
        int? snapshotBacklightTimeout = null,
        ushort? storedTimeout = null)
    {
        var timeoutNeedsRestore = hasStoredTimeout
            && (!snapshotBacklightTimeout.HasValue
                || !storedTimeout.HasValue
                || snapshotBacklightTimeout.Value != storedTimeout.Value);
        if (desiredLevel is { } level)
        {
            var expectedRaw = level switch
            {
                KeyboardBacklightLevel.Off => 0x02,
                KeyboardBacklightLevel.Low => 0x03,
                KeyboardBacklightLevel.High => 0x04,
                _ => (int?)null
            };
            // When 0x1206 is unavailable (snapshotBacklightTimeout is null), reapply conservatively
            // so a cold-boot EC reset cannot drop an explicit timeout such as 0 = always on.
            return snapshotBacklightMode != expectedRaw || timeoutNeedsRestore;
        }

        return timeoutNeedsRestore;
    }

    internal async Task FinishResumeRestoreAsync(KeyboardBacklightLevel? appliedLevel, bool restored)
    {
        bool hadOverride;
        int generation;
        lock (_timerLock)
        {
            if (_disposed)
                return;

            hadOverride = IsManualOverrideActive(DateTime.Now, _manualOverrideUntil);
            generation = _manualOverrideGeneration;
        }

        if (restored)
        {
            if (hadOverride)
                return;
            if (appliedLevel is { } level)
                TryCommitBacklightIfNoOverride(level);

            lock (_timerLock)
            {
                if (generation == _manualOverrideGeneration)
                    _manualOverrideUntil = null;
            }

            await ApplyIfNeededAsync(force: false, waitForLock: true);
            return;
        }

        // The wake restore failed. Retry the level that is actually desired now, including
        // schedule-disabled and manual-override cases that ApplyIfNeededAsync skips.
        var desired = DesiredResumeLevel();
        if (desired is { } target)
        {
            try
            {
                if (!await PrivilegedHardware.TryRunScheduledBacklightAsync(target, Elevation.Never))
                {
                    ScheduleRetryAfterFailure();
                }
                else if (!_disposed)
                {
                    await ReconcileManualAfterScheduledWriteAsync(target, Elevation.Never);
                }
            }
            catch (Exception exception)
            {
                AppLog.Error("Backlight resume retry failed", exception);
                ScheduleRetryAfterFailure();
            }
        }
        if (!_disposed)
            await ApplyIfNeededAsync(force: false, waitForLock: true);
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
    /// Formats a non-applied schedule outcome for tray notifications, keeping Busy, Declined
    /// and Failed distinct from a silent log entry.
    /// </summary>
    internal static string FormatMenuOutcome(HardwareApplyOutcome outcome, string? error) => outcome switch
    {
        HardwareApplyOutcome.Declined => L.T(
            "Отменено, нужны права администратора.",
            "Cancelled, administrator rights are required.",
            "已取消，需要管理员权限。"),
        HardwareApplyOutcome.Busy => error ?? L.T(
            "Другая настройка ещё применяется. Изменение расписания не сохранено.",
            "Another setting is still being applied. The schedule change was not saved.",
            "另一项设置正在应用，定时更改未保存。"),
        _ => L.T("Не удалось применить расписание: ", "Could not apply the schedule: ", "无法应用定时设置：")
            + (error ?? string.Empty)
    };

    /// <summary>Re-arms or stops the schedule timer to match persisted settings after a rollback.</summary>
    internal void RestoreScheduleTimer()
    {
        if (!HardwareSettings.BacklightScheduleEnabled)
        {
            StopTimer();
            return;
        }

        ScheduleNextCheck(DateTime.Now);
    }

    /// <summary>
    /// Interactive schedule change from the control panel or tray menu: reports the real
    /// hardware outcome instead of swallowing failures behind a background-style catch.
    /// </summary>
    internal async Task<T> RunManualAsync<T>(Func<Task<T>> apply)
    {
        await _applyLock.WaitAsync();
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return await apply();
        }
        finally
        {
            _applyLock.Release();
        }
    }

    internal Task RunManualAsync(Func<Task> apply)
        => RunManualAsync(async () => { await apply(); return true; });

    internal async Task<(HardwareApplyOutcome Outcome, string? Error)> ChangeParameterAsync<T>(
        Func<T> read, Action<T> write, T value)
    {
        if (_disposed)
            return (HardwareApplyOutcome.Failed, null);

        await _applyLock.WaitAsync();
        try
        {
            if (_disposed)
                return (HardwareApplyOutcome.Failed, null);
            return await ChangeParameterCoreAsync(read, write, value, ApplySettingsInlineCoreAsync, RestoreScheduleTimer);
        }
        finally
        {
            _applyLock.Release();
        }
    }

    /// <summary>Runs the schedule apply body. The caller must already hold <see cref="_applyLock"/>.</summary>
    internal static async Task<(HardwareApplyOutcome Outcome, string? Error)> ChangeParameterCoreAsync<T>(
        Func<T> read, Action<T> write, T value,
        Func<Task<(HardwareApplyOutcome Outcome, string? Error)>> apply, Action restoreTimer)
    {
        var previous = read();
        var applied = false;
        try
        {
            write(value);
            var result = await apply();
            applied = result.Outcome == HardwareApplyOutcome.Applied;
            return result;
        }
        finally
        {
            if (!applied && EqualityComparer<T>.Default.Equals(read(), value))
            {
                try
                {
                    write(previous);
                }
                catch (Exception exception)
                {
                    AppLog.Error("Could not restore the previous backlight schedule setting", exception);
                }
            }
            try
            {
                restoreTimer();
            }
            catch (Exception exception)
            {
                AppLog.Error("Could not reconcile the backlight schedule timer", exception);
            }
        }
    }

    private async Task<(HardwareApplyOutcome Outcome, string? Error)> ApplySettingsInlineCoreAsync()
    {
        if (_disposed)
            return (HardwareApplyOutcome.Failed, null);

        DateTime? previousOverrideUntil;
        int previousOverrideGeneration;
        lock (_timerLock)
        {
            previousOverrideUntil = _manualOverrideUntil;
            previousOverrideGeneration = _manualOverrideGeneration;
            _manualOverrideUntil = null;
        }

        var applied = false;
        try
        {
            _pendingSettingsChange = false;
            if (!HardwareSettings.BacklightScheduleEnabled)
            {
                applied = true;
                return (HardwareApplyOutcome.Applied, null);
            }

            var level = ShouldBeOn(DateTime.Now)
                ? HardwareSettings.BacklightScheduleLevel
                : KeyboardBacklightLevel.Off;

            var result = await HardwareCommand.ApplyInlineAsync(
                () => PrivilegedHardware.TryRunScheduledBacklightAsync(level, Elevation.Interactive),
                PrivilegedHardware.ScheduledBacklightElevation,
                level.ToString());
            applied = result.Outcome == HardwareApplyOutcome.Applied;
            if (applied)
            {
                await ReconcileManualAfterScheduledWriteAsync(level, Elevation.Never);
                if (!_disposed && DesiredLevel(DateTime.Now) != level)
                    _ = ApplyIfNeededAsync(force: true, waitForLock: true);
            }
            return result;
        }
        finally
        {
            // Preserve any active manual override when the new schedule did not apply.
            lock (_timerLock)
            {
                if (!applied && _manualOverrideGeneration == previousOverrideGeneration
                    && previousOverrideUntil is { } until && until > DateTime.Now)
                    _manualOverrideUntil = until;
            }
        }
    }

    internal async Task<(HardwareApplyOutcome Outcome, string? Error)> SetEnabledInlineAsync(bool enabled)
    {
        if (_disposed)
            return (HardwareApplyOutcome.Failed, null);

        if (!await _applyLock.WaitAsync(0))
            return (HardwareApplyOutcome.Busy, L.T(
                "Предыдущее изменение подсветки ещё выполняется.",
                "The previous backlight change is still running.",
                "上一项背光设置仍在应用中。"));
        try
        {
            if (_disposed)
                return (HardwareApplyOutcome.Failed, null);

            return await ApplyScheduleChangeWithTimerAsync(enabled);
        }
        finally
        {
            _applyLock.Release();
        }
    }

    private Task<(HardwareApplyOutcome Outcome, string? Error)> ApplyScheduleChangeWithTimerAsync(bool? enabled)
        => ApplyScheduleChangeWithTimerAsync(
            enabled,
            () => HardwareSettings.BacklightScheduleEnabled,
            value => HardwareSettings.BacklightScheduleEnabled = value,
            ApplySettingsInlineCoreAsync,
            RestoreScheduleTimer);

    // The caller holds _applyLock through persistence, rollback, and timer reconciliation.
    internal static async Task<(HardwareApplyOutcome Outcome, string? Error)> ApplyScheduleChangeWithTimerAsync(
        bool? enabled,
        Func<bool> readEnabled,
        Action<bool> writeEnabled,
        Func<Task<(HardwareApplyOutcome Outcome, string? Error)>> apply,
        Action restoreTimer)
    {
        var previous = enabled.HasValue && readEnabled();
        var applied = false;
        try
        {
            if (enabled is { } requested)
                writeEnabled(requested);

            var result = await apply();
            applied = result.Outcome == HardwareApplyOutcome.Applied;
            return result;
        }
        finally
        {
            if (enabled.HasValue && !applied)
            {
                try
                {
                    writeEnabled(previous);
                }
                catch (Exception exception)
                {
                    AppLog.Error("Could not restore the previous backlight schedule setting", exception);
                }
            }

            try
            {
                // Reconcile against the effective setting even if rollback or an auxiliary write failed.
                restoreTimer();
            }
            catch (Exception exception)
            {
                AppLog.Error("Could not reconcile the backlight schedule timer", exception);
            }
        }
    }

    /// <summary>
    /// A failed inline write rolls the persisted switch back; any parameter/toggle change queued
    /// while it was in flight must be dropped instead of running as a misleading "applied" pass.
    /// </summary>
    internal static bool ShouldDiscardPendingApply(HardwareApplyOutcome outcome)
        => outcome != HardwareApplyOutcome.Applied;

    internal static DateTime? ComputeManualOverrideUntil(
        bool scheduleEnabled,
        int onHour,
        int offHour,
        DateTime now)
    {
        if (!scheduleEnabled)
            return null;
        // IN-K03: all-day schedule (on == off) has no boundary transition to reset a manual choice.
        return onHour == offHour ? DateTime.MaxValue : GetNextBoundary(now, onHour, offHour);
    }

    internal bool TryCommitBacklightIfNoOverride(KeyboardBacklightLevel level)
    {
        // IN-K04: check override and commit cached backlight atomically under _timerLock.
        lock (_timerLock)
        {
            if (IsManualOverrideActive(DateTime.Now, _manualOverrideUntil))
                return false;

            HardwareSettings.KeyboardBacklight = level;
            return true;
        }
    }

    private async Task ReconcileManualAfterScheduledWriteAsync(KeyboardBacklightLevel scheduled, Elevation elevation)
    {
        if (TryCommitBacklightIfNoOverride(scheduled))
            return;

        KeyboardBacklightLevel? manual;
        lock (_timerLock)
        {
            if (_disposed || !IsManualOverrideActive(DateTime.Now, _manualOverrideUntil))
                return;
            manual = HardwareSettings.PreferredKeyboardBacklight ?? HardwareSettings.KeyboardBacklight;
        }
        if (manual is not { } target || target == scheduled)
            return;

        try
        {
            if (!await PrivilegedHardware.TryRunScheduledBacklightAsync(target, elevation))
            {
                AppLog.Error($"Could not restore manual backlight level {target} after a scheduled write");
                return;
            }
            lock (_timerLock)
            {
                if (!_disposed && IsManualOverrideActive(DateTime.Now, _manualOverrideUntil)
                    && (HardwareSettings.PreferredKeyboardBacklight ?? HardwareSettings.KeyboardBacklight) == target)
                    HardwareSettings.KeyboardBacklight = target;
            }
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not restore manual backlight level after a scheduled write", exception);
        }
    }

    private static bool IsManualOverrideActive(DateTime now, DateTime? until)
    {
        if (until is not { } value || value <= now)
            return false;
        var onHour = HardwareSettings.BacklightOnHour;
        var offHour = HardwareSettings.BacklightOffHour;
        // Equal hours are the all-day case whose override legitimately lives forever.
        // Otherwise a valid override can only last until the next boundary; a stale
        // DateTime.MaxValue left by an interrupted all-day edit must not poison the timer.
        return onHour == offHour || value <= GetNextBoundary(now, onHour, offHour);
    }

    internal void CommitManualBacklight(KeyboardBacklightLevel level)
    {
        var now = DateTime.Now;
        lock (_timerLock)
        {
            HardwareSettings.KeyboardBacklight = level;
            HardwareSettings.PreferredKeyboardBacklight = level;
            if (!HardwareSettings.BacklightScheduleEnabled)
                return;

            _manualOverrideUntil = ComputeManualOverrideUntil(
                true, HardwareSettings.BacklightOnHour, HardwareSettings.BacklightOffHour, now);
            _manualOverrideGeneration++;
            ScheduleNextCheckLocked(now);
        }
    }

    internal void SetManualOverride()
    {
        if (!HardwareSettings.BacklightScheduleEnabled)
            return;

        var now = DateTime.Now;
        lock (_timerLock)
        {
            _manualOverrideUntil = ComputeManualOverrideUntil(
                true, HardwareSettings.BacklightOnHour, HardwareSettings.BacklightOffHour, now);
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
                    if (_manualOverrideUntil is { } until && IsManualOverrideActive(now, until))
                    {
                        ScheduleNextCheckLocked(now);
                        return;
                    }

                    _manualOverrideUntil = null;
                }
                var level = ShouldBeOn(now)
                    ? HardwareSettings.BacklightScheduleLevel
                    : KeyboardBacklightLevel.Off;

                var needed = force || rerun || HardwareSettings.KeyboardBacklight != level;
                if (needed)
                {
                    try
                    {
                        if (!await PrivilegedHardware.TryRunScheduledBacklightAsync(level, elevation))
                        {
                            ScheduleRetryAfterFailure();
                            return;
                        }
                    }
                    catch (Exception exception)
                    {
                        AppLog.Error("Backlight schedule hardware command failed", exception);
                        ScheduleRetryAfterFailure();
                        return;
                    }

                    // A manual choice made while the command was in flight wins. Check and
                    // restore that choice under _timerLock so a concurrent override cannot lose.
                    await ReconcileManualAfterScheduledWriteAsync(level, elevation);
                    if (!_disposed && DesiredLevel(DateTime.Now) != level)
                        _pendingSettingsChange = true;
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

    private void ScheduleRetryAfterFailure()
    {
        lock (_timerLock)
        {
            if (!_disposed && HardwareSettings.BacklightScheduleEnabled)
                _retryTimer.Change(RetryDelayMilliseconds, Timeout.Infinite);
        }
    }

    private async void OnRetryTimer(object? state)
    {
        try
        {
            if (_disposed)
                return;
            await ApplyIfNeededAsync(force: true, waitForLock: true);
        }
        catch (Exception exception)
        {
            AppLog.Error("Backlight schedule retry failed", exception);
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
            _retryTimer.Dispose();
        }
    }

    private async void OnTimer(object? state)
    {
        try
        {
            await ApplyIfNeededAsync(force: true, waitForLock: true);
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
        if (HardwareSettings.BacklightOnHour == HardwareSettings.BacklightOffHour)
        {
            // Equal hours mean all-day backlight with no scheduled boundary transition,
            // even when a manual override is active.
            _timer.Change(Timeout.Infinite, Timeout.Infinite);
            return;
        }
        else if (_manualOverrideUntil is { } until && IsManualOverrideActive(now, until))
        {
            next = until;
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
        => GetNextBoundary(now, HardwareSettings.BacklightOnHour, HardwareSettings.BacklightOffHour);

    private static DateTime GetNextBoundary(DateTime now, int onHour, int offHour)
    {
        var on = now.Date.AddHours(onHour);
        var off = now.Date.AddHours(offHour);
        if (on <= now)
            on = on.AddDays(1);
        if (off <= now)
            off = off.AddDays(1);
        return on < off ? on : off;
    }
}
