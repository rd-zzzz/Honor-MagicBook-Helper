namespace HonorMagicBookHelper;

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
    /// escape.
    /// </summary>
    internal async Task ApplyAsync(string trigger)
    {
        if (!HardwareSettings.RefreshRateSwitch)
            return;

        if (Interlocked.Exchange(ref _inProgress, 1) != 0)
            return;

        try
        {
            var now = Environment.TickCount64;
            if (now - Interlocked.Read(ref _lastApply) < DebounceMilliseconds)
                return;
            Interlocked.Exchange(ref _lastApply, now);

            if (RefreshRatePolicy.Target() is not { } target)
                return;

            if (RefreshRateController.Query() is not { } mode)
            {
                AppLog.Info($"Refresh rate: no single display to switch ({trigger})");
                return;
            }

            var available = RefreshRateController.AvailableRates(mode);
            if (available.Count == 0)
            {
                AppLog.Info($"Refresh rate: no modes reported for {mode.Width}x{mode.Height} ({trigger})");
                return;
            }

            var hertz = RefreshRateController.Nearest(available, target);
            if (mode.Hertz == hertz)
                return;

            for (var attempt = 1; attempt <= Attempts; attempt++)
            {
                if (await Task.Run(() => RefreshRateController.TrySet(mode, hertz)))
                {
                    AppLog.Info($"Refresh rate {mode.Hertz} -> {hertz} Hz at {mode.Width}x{mode.Height} ({trigger})");
                    return;
                }

                AppLog.Info($"Refresh rate switch to {hertz} Hz failed, attempt {attempt} ({trigger})");
                await Task.Delay(RetryDelayMilliseconds);
            }
        }
        catch (Exception exception)
        {
            AppLog.Error("Refresh rate switching failed", exception);
        }
        finally
        {
            Interlocked.Exchange(ref _inProgress, 0);
        }
    }
}
