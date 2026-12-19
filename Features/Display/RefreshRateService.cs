namespace HonorMagicBookHelper;

/// <summary>The outcome of one pass, so the panel can tell a switch from a no-op.</summary>
internal enum RefreshRateApplyOutcome
{
    Applied,
    NoChange,
    Skipped,
    SkippedMultiDisplay,
    Busy,
    Failed
}

/// <summary>
/// Keeps the refresh rate in line with the power source.
///
/// The triggers are power events and display wake-up - there is no separate timer:
/// between events the power source does not change, and the person can change
/// the display mode themselves, so there is no need to impose the application's choice on them.
/// </summary>
internal sealed class RefreshRateService
{
    // The driver does not apply the mode instantly, and the shell sends StatusChange
    // in a queue: unplugging the charger produces two or three events in a row.
    private const int DebounceMilliseconds = 1_500;
    private const int RetryDelayMilliseconds = 500;
    private const int Attempts = 2;
    private const int InteractiveWaitMilliseconds = 5_000;

    private readonly SemaphoreSlim _applyLock = new(1, 1);
    private long _lastApply = -DebounceMilliseconds;

    /// <summary>
    /// A single pass: compare the current mode with the desired one and switch if they
    /// differ. Called from event handlers, so it does not let exceptions
    /// escape. Set <paramref name="allowMultiDisplay"/> only for explicit user clicks
    /// in the panel or tray menu; automatic power passes skip while external monitors
    /// are active.
    /// </summary>
    internal async Task<RefreshRateApplyOutcome> ApplyAsync(
        string trigger, bool force = false, bool allowMultiDisplay = false)
    {
        if (!HardwareSettings.RefreshRateSwitch)
            return RefreshRateApplyOutcome.Skipped;

        // Explicit user changes (force: true) wait for an in-flight automatic switch to
        // finish so the chosen rate is applied right after instead of rolling back on Busy.
        var waitMs = force ? InteractiveWaitMilliseconds : 0;
        if (!await _applyLock.WaitAsync(waitMs))
            return RefreshRateApplyOutcome.Busy;

        try
        {
            if (!HardwareSettings.RefreshRateSwitch)
                return RefreshRateApplyOutcome.Skipped;

            var now = Environment.TickCount64;
            if (!force && now - Interlocked.Read(ref _lastApply) < DebounceMilliseconds)
                return RefreshRateApplyOutcome.Skipped;

            if (!allowMultiDisplay && !RefreshRateController.IsSingleDisplay())
            {
                AppLog.Info($"Refresh rate: external display attached, skipping auto-switch ({trigger})");
                return RefreshRateApplyOutcome.SkippedMultiDisplay;
            }

            if (RefreshRateController.Query() is not { } mode)
            {
                AppLog.Info($"Refresh rate: no internal display to switch ({trigger})");
                return RefreshRateApplyOutcome.Skipped;
            }

            var available = RefreshRateController.AvailableRates(mode);
            if (available.Count == 0)
            {
                AppLog.Info($"Refresh rate: no modes reported for {mode.Width}x{mode.Height} ({trigger})");
                return RefreshRateApplyOutcome.Skipped;
            }

            if (RefreshRatePolicy.Target(available, allowMultiDisplay) is not { } target)
                return RefreshRateApplyOutcome.Skipped;

            var hertz = RefreshRateController.Nearest(available, target);
            if (mode.Hertz == hertz)
                return RefreshRateApplyOutcome.NoChange;

            Interlocked.Exchange(ref _lastApply, now);
            return await SwitchToRateAsync(mode, hertz, trigger);
        }
        catch (Exception exception)
        {
            AppLog.Error("Refresh rate switching failed", exception);
            return RefreshRateApplyOutcome.Failed;
        }
        finally
        {
            _applyLock.Release();
        }
    }

    /// <summary>Explicitly switches the internal display to <paramref name="hertz"/> immediately.</summary>
    internal async Task<RefreshRateApplyOutcome> ApplyManualAsync(uint hertz, string trigger)
    {
        if (!await _applyLock.WaitAsync(InteractiveWaitMilliseconds))
            return RefreshRateApplyOutcome.Busy;

        try
        {
            if (RefreshRateController.Query() is not { } mode)
                return RefreshRateApplyOutcome.Skipped;

            var available = RefreshRateController.AvailableRates(mode);
            if (available.Count == 0)
                return RefreshRateApplyOutcome.Skipped;

            var resolved = RefreshRateController.Nearest(available, hertz);
            if (mode.Hertz == resolved)
                return RefreshRateApplyOutcome.NoChange;

            Interlocked.Exchange(ref _lastApply, Environment.TickCount64);
            return await SwitchToRateAsync(mode, resolved, trigger);
        }
        catch (Exception exception)
        {
            AppLog.Error("Manual refresh rate switch failed", exception);
            return RefreshRateApplyOutcome.Failed;
        }
        finally
        {
            _applyLock.Release();
        }
    }

    private static async Task<RefreshRateApplyOutcome> SwitchToRateAsync(
        RefreshRateController.DisplayMode mode, uint hertz, string trigger)
    {
        for (var attempt = 1; attempt <= Attempts; attempt++)
        {
            if (await Task.Run(() => RefreshRateController.TrySet(mode, hertz)))
            {
                AppLog.Info($"Refresh rate {mode.Hertz} -> {hertz} Hz at {mode.Width}x{mode.Height} ({trigger})");
                return RefreshRateApplyOutcome.Applied;
            }

            AppLog.Info($"Refresh rate switch to {hertz} Hz failed, attempt {attempt} ({trigger})");
            await Task.Delay(RetryDelayMilliseconds);
        }

        return RefreshRateApplyOutcome.Failed;
    }
}
