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
    private readonly SemaphoreSlim _oneTimeLock = new(1, 1);
    private bool _disposed;

    internal static void StartOneTimeFullCharge(BatteryProtectionMode restoreMode)
    {
        HardwareSettings.OneTimeFullChargeRestoreMode = restoreMode;
        HardwareSettings.OneTimeFullChargeBootStamp = CurrentBootStamp();
        HardwareSettings.BatteryProtection = BatteryProtectionMode.Disabled;
    }

    internal static void ClearOneTimeFullCharge()
    {
        HardwareSettings.OneTimeFullChargeRestoreMode = null;
        HardwareSettings.OneTimeFullChargeBootStamp = null;
    }

    /// <summary>
    /// Restores the saved charge limit once the charger is unplugged or after a reboot.
    /// Reaching 100% while still on AC intentionally keeps the limit off so the machine
    /// stays topped up until it is actually unplugged or shut down.
    /// </summary>
    internal async Task<bool> CheckOneTimeFullChargeRestoreAsync(
        string trigger, Action<BatteryProtectionMode>? onRestored = null)
    {
        if (_disposed || HardwareSettings.OneTimeFullChargeRestoreMode is not { } restoreMode)
            return false;

        var unplugged = SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Offline;
        var rebooted = HasRebootedSince(HardwareSettings.OneTimeFullChargeBootStamp);
        if (!unplugged && !rebooted)
            return false;

        if (!PrivilegedHardware.AreTasksAvailable() || !await _oneTimeLock.WaitAsync(0))
            return false;

        try
        {
            if (_disposed || HardwareSettings.OneTimeFullChargeRestoreMode is not { } pending)
                return false;

            AppLog.Info($"Ending one-time full charge ({trigger}: unplugged={unplugged}, rebooted={rebooted}), restoring {pending}");
            if (!await PrivilegedHardware.TryRunBatteryTaskSilentlyAsync(pending))
            {
                AppLog.Error($"Could not restore charge limit {pending} after one-time full charge; will retry on the next power event");
                return false;
            }

            ClearOneTimeFullCharge();
            HardwareSettings.BatteryProtection = pending;
            HardwareSettings.PreferredBatteryProtection = pending;
            onRestored?.Invoke(pending);
            return true;
        }
        catch (Exception exception)
        {
            AppLog.Error("Restoring charge limit after one-time full charge failed", exception);
            return false;
        }
        finally
        {
            _oneTimeLock.Release();
        }
    }

    private static string CurrentBootStamp()
    {
        var tick = Environment.TickCount64;
        var bootUtcTicks = DateTime.UtcNow.Ticks - tick * TimeSpan.TicksPerMillisecond;
        return $"{bootUtcTicks}|{tick}";
    }

    private static bool HasRebootedSince(string? stamp)
    {
        if (string.IsNullOrEmpty(stamp))
            return true;

        var parts = stamp.Split('|');
        if (parts.Length != 2
            || !long.TryParse(parts[0], out var savedBootUtcTicks)
            || !long.TryParse(parts[1], out var savedTick))
            return true;

        var currentTick = Environment.TickCount64;
        if (currentTick < savedTick)
            return true;

        var currentBootUtcTicks = DateTime.UtcNow.Ticks - currentTick * TimeSpan.TicksPerMillisecond;
        return Math.Abs(currentBootUtcTicks - savedBootUtcTicks) > TimeSpan.FromMinutes(2).Ticks;
    }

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

                // While one-time full charge is active and still plugged in, keep 0-100% instead
                // of reverting back to the saved preferred range on wake-up.
                var target = HardwareSettings.OneTimeFullChargeRestoreMode.HasValue
                    ? BatteryProtectionMode.Disabled
                    : HardwareSettings.PreferredBatteryProtection;
                if (target is not { } current)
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
