namespace HonorMagicBookHelper;

/// <summary>The outcome of one pass, so the panel can tell a switch from a no-op.</summary>
internal enum RefreshRateApplyOutcome
{
    Applied,
    NoChange,
    Skipped,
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

    private int _inProgress;
    private long _lastApply = -DebounceMilliseconds;

    /// <summary>
    /// A single pass: compare the current mode with the desired one and switch if they
    /// differ. Called from event handlers, so it does not let exceptions
    /// escape. The outcome is returned for the panel, which has to say whether the
    /// click actually changed anything.
    /// </summary>
    internal async Task<RefreshRateApplyOutcome> ApplyAsync(string trigger, bool force = false)
    {
        if (!HardwareSettings.RefreshRateSwitch)
            return RefreshRateApplyOutcome.Skipped;

        if (Interlocked.Exchange(ref _inProgress, 1) != 0)
            return RefreshRateApplyOutcome.Busy;

        try
        {
            var now = Environment.TickCount64;
            // The debounce folds the burst of power events into one switch, but a click
            // in the panel is a person's decision: it must not be dropped by a window
            // meant for event storms.
            if (!force && now - Interlocked.Read(ref _lastApply) < DebounceMilliseconds)
                return RefreshRateApplyOutcome.Skipped;

            if (RefreshRatePolicy.Target() is not { } target)
                return RefreshRateApplyOutcome.Skipped;

            if (RefreshRateController.Query() is not { } mode)
            {
                AppLog.Info($"Refresh rate: no single display to switch ({trigger})");
                return RefreshRateApplyOutcome.Skipped;
            }

            var available = RefreshRateController.AvailableRates(mode);
            if (available.Count == 0)
            {
                AppLog.Info($"Refresh rate: no modes reported for {mode.Width}x{mode.Height} ({trigger})");
                return RefreshRateApplyOutcome.Skipped;
            }

            var hertz = RefreshRateController.Nearest(available, target);
            if (mode.Hertz == hertz)
                return RefreshRateApplyOutcome.NoChange;

            Interlocked.Exchange(ref _lastApply, now);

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
        catch (Exception exception)
        {
            AppLog.Error("Refresh rate switching failed", exception);
            return RefreshRateApplyOutcome.Failed;
        }
        finally
        {
            Interlocked.Exchange(ref _inProgress, 0);
        }
    }
}
