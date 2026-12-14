namespace HonorMagicBookHelper;

/// <summary>
/// Automatically switches the Windows power mode overlay when the charger is plugged in
/// or unplugged. Uses only existing power-status events - no background polling.
/// </summary>
internal static class WindowsPowerModeService
{
    internal static void ApplyForCurrentPowerSource(string trigger)
    {
        if (!HardwareSettings.WindowsPowerModeAutoSwitch || !WindowsPowerModeController.IsOverlaySupported)
            return;

        // Windows ignores the overlay on non-Balanced schemes; never overwrite a custom plan
        // silently behind the user's back.
        if (!WindowsPowerModeController.IsBalancedSchemeActive())
            return;

        var status = SystemInformation.PowerStatus.PowerLineStatus;
        if (status is not (PowerLineStatus.Online or PowerLineStatus.Offline))
            return;

        var target = status == PowerLineStatus.Online
            ? HardwareSettings.WindowsPowerModeOnAc
            : HardwareSettings.WindowsPowerModeOnBattery;
        if (WindowsPowerModeController.GetCurrentMode() == target)
            return;

        if (WindowsPowerModeController.TrySetMode(target))
            AppLog.Info($"Windows power mode -> {target} ({trigger})");
    }
}
