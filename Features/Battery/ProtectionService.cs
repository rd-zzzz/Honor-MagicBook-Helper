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
    private readonly SemaphoreSlim _oneTimeLock = new(1, 1);
    private bool _disposed;

    internal static void StartOneTimeFullCharge(BatteryProtectionMode restoreMode)
    {
        HardwareSettings.OneTimeFullChargeRestoreMode = restoreMode;
        HardwareSettings.OneTimeFullChargeBootStamp = CurrentBootStamp();
        HardwareSettings.PreferredBatteryProtection = restoreMode;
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
        string trigger,
        Action<BatteryProtectionMode>? onRestored = null,
        Action<BatteryProtectionMode>? onFailed = null)
    {
        if (_disposed || HardwareSettings.OneTimeFullChargeRestoreMode is not { } restoreMode)
            return false;

        var unplugged = SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Offline;
        var rebooted = HasRebootedSince(HardwareSettings.OneTimeFullChargeBootStamp);
        if (!unplugged && !rebooted)
            return false;

        if (!PrivilegedHardware.AreTasksAvailable())
        {
            AppLog.Info($"Skipped one-time full charge restore ({trigger}): privileged tasks are not registered for this path");
            onFailed?.Invoke(restoreMode);
            return false;
        }

        if (!await _oneTimeLock.WaitAsync(0))
        {
            AppLog.Info($"Skipped one-time full charge restore ({trigger}): restore is already running");
            return false;
        }

        try
        {
            if (_disposed || HardwareSettings.OneTimeFullChargeRestoreMode is not { } pending)
                return false;

            AppLog.Info($"Ending one-time full charge ({trigger}: unplugged={unplugged}, rebooted={rebooted}), restoring {pending}");
            if (!await PrivilegedHardware.TryRunBatteryTaskSilentlyAsync(pending))
            {
                AppLog.Error($"Could not restore charge limit {pending} after one-time full charge; will retry on the next power event");
                onFailed?.Invoke(pending);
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
            onFailed?.Invoke(restoreMode);
            return false;
        }
        finally
        {
            _oneTimeLock.Release();
        }
    }

    private const string BootIdKeyPath = @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management\PrefetchParameters";
    private const string BootIdValueName = "BootId";

    private static int? ReadWindowsBootId()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(BootIdKeyPath);
            return key?.GetValue(BootIdValueName) is int bootId ? bootId : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string CurrentBootStamp()
    {
        if (ReadWindowsBootId() is { } bootId)
            return $"bootid:{bootId}";

        var tick = Environment.TickCount64;
        var bootUtcTicks = DateTime.UtcNow.Ticks - tick * TimeSpan.TicksPerMillisecond;
        return $"{bootUtcTicks}|{tick}";
    }

    private static bool HasRebootedSince(string? stamp)
    {
        if (string.IsNullOrEmpty(stamp))
            return true;

        if (stamp.StartsWith("bootid:", StringComparison.Ordinal))
        {
            if (!int.TryParse(stamp.AsSpan(7), out var savedBootId))
                return true;

            return ReadWindowsBootId() is not { } currentBootId || currentBootId != savedBootId;
        }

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

    internal BatteryProtectionMode? DesiredResumeMode()
    {
        if (_disposed || HardwareSettings.PreferredBatteryProtection is not { } preferred)
            return null;

        // While one-time full charge is active and still plugged in, keep 0-100% instead
        // of reverting back to the saved preferred range on wake-up.
        return HardwareSettings.OneTimeFullChargeRestoreMode.HasValue
            ? BatteryProtectionMode.Disabled
            : preferred;
    }

    internal void NoteRestoredMode(BatteryProtectionMode mode)
        => HardwareSettings.BatteryProtection = mode;

    /// <summary>
    /// Returns the preferred charge mode when the startup sensor snapshot shows drifted thresholds,
    /// so startup recovery can batch it with backlight and Fn Lock in a single privileged launch
    /// before the snapshot can age out.
    /// </summary>
    internal BatteryProtectionMode? StartupDriftedMode(HardwareSensorSnapshot? snapshot)
    {
        if (_disposed || HardwareSettings.PreferredBatteryProtection is null || DesiredResumeMode() is not { } current)
            return null;

        if (snapshot is not { IsFresh: true } fresh)
        {
            AppLog.Info("Skipping startup charge limit check: no fresh sensor snapshot");
            return null;
        }

        var expected = BatteryProtectionController.Thresholds(current);
        return (fresh.ChargeStart, fresh.ChargeEnd) == expected ? null : current;
    }

    public void Dispose()
    {
        _disposed = true;
        // The semaphore is not released: a pass may still be running and its
        // finally block will call Release.
    }
}
