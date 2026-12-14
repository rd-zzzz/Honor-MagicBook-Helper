namespace HonorMagicBookHelper;

/// <summary>
/// The charge limits live in the battery controller, and after resume - first
/// of all after closing and opening the lid - the firmware on some models
/// resets them to 0-100 %. The service compares the thresholds with the mode
/// selected in the menu and restores them if the EC has lost them.
///
/// The check runs several times: the thresholds are reset not at the moment
/// of resume but a few seconds later, when the EC finishes initialization.
/// </summary>
internal sealed class BatteryProtectionService : IDisposable
{
    private const int CheckDelayMilliseconds = 3000;
    private const int CheckCount = 3;
    private readonly SemaphoreSlim _restoreLock = new(1, 1);
    private bool _disposed;

    internal async Task RestoreAfterResumeAsync()
    {
        if (_disposed || HardwareSettings.PreferredBatteryProtection is not { } preferred)
            return;

        // Restoration happens on its own, without human involvement, so it is
        // possible only through the background task: showing a UAC prompt after
        // every lid opening is not acceptable.
        if (!PrivilegedHardware.AreTasksAvailable() || !await _restoreLock.WaitAsync(0))
            return;

        try
        {
            for (var attempt = 0; attempt < CheckCount && !_disposed; attempt++)
            {
                await Task.Delay(CheckDelayMilliseconds);
                if (_disposed)
                    return;

                // Re-read the preferred mode on every iteration so a choice the user made
                // right after wake-up is not overwritten with the pre-change value.
                if (HardwareSettings.PreferredBatteryProtection is not { } current)
                    return;

                var expected = BatteryProtectionController.Thresholds(current);
                try
                {
                    if (await ReadThresholdsAsync() == expected)
                        continue;

                    AppLog.Info($"Charge thresholds were lost after resume, restoring {current}");
                    if (await PrivilegedHardware.TryRunBatteryTaskSilentlyAsync(current))
                    {
                        HardwareSettings.BatteryProtection = current;
                    }
                    else
                    {
                        AppLog.Error($"Charge thresholds {expected.Start}–{expected.End} were not restored after resume; the next power event will retry");
                    }
                }
                catch (Exception exception)
                {
                    AppLog.Error("Charge limit restore after resume failed", exception);
                }
            }
        }
        finally
        {
            _restoreLock.Release();
        }
    }

    /// <summary>
    /// Thresholds from the EC; (null, null) if the poll failed - then it makes
    /// sense to apply the setting again rather than consider it survived.
    /// </summary>
    private static async Task<(int? Start, int? End)> ReadThresholdsAsync()
    {
        if (!await PrivilegedHardware.TryReadSensorsSilentlyAsync()
            || !HardwareSensorSnapshot.TryParse(HardwareSettings.SensorSnapshot, out var snapshot))
            return (null, null);

        return (snapshot.ChargeStart, snapshot.ChargeEnd);
    }

    public void Dispose()
    {
        _disposed = true;
        // The semaphore is not released: a pass may still be running and its
        // finally block will call Release.
    }
}
