namespace HonorMagicBookHelper;

/// <summary>
/// Coordinates the Windows power mode overlay with BIOS performance mode and AC/battery
/// auto-switching. High performance and Windows Best performance stay mutually linked, while
/// Balanced and Best power efficiency coexist with Standard mode.
/// </summary>
internal static class WindowsPowerModeService
{
    internal static WindowsPowerMode NormalizeBatteryMode(WindowsPowerMode mode)
        => mode == WindowsPowerMode.BestPerformance ? WindowsPowerMode.Balanced : mode;

    internal static WindowsPowerMode? ResolveTargetForPowerLine(
        bool autoSwitch,
        PowerLineStatus powerLine,
        WindowsPowerMode onBattery,
        WindowsPowerMode onAc)
    {
        if (!autoSwitch)
            return null;

        return powerLine switch
        {
            PowerLineStatus.Online => onAc,
            PowerLineStatus.Offline => NormalizeBatteryMode(onBattery),
            _ => null
        };
    }

    /// <summary>
    /// Chooses the Windows power mode to restore when leaving BIOS High performance so Windows
    /// never remains stuck on BestPerformance while Standard mode is active.
    /// </summary>
    internal static WindowsPowerMode ResolveRestoreMode(
        bool autoSwitch,
        PowerLineStatus powerLine,
        WindowsPowerMode onBattery,
        WindowsPowerMode onAc,
        WindowsPowerMode? previousBeforePerformance)
    {
        if (autoSwitch)
        {
            if (powerLine == PowerLineStatus.Offline)
                return NormalizeBatteryMode(onBattery);

            if (powerLine == PowerLineStatus.Online && onAc != WindowsPowerMode.BestPerformance)
                return onAc;
        }

        if (previousBeforePerformance is { } previous && previous != WindowsPowerMode.BestPerformance)
            return previous;

        return WindowsPowerMode.Balanced;
    }

    internal static bool ShouldRetryAcPerformanceOnStatusChange(
        bool pendingAcPerformance,
        bool autoSwitch,
        WindowsPowerMode onAc,
        PowerLineStatus previousPowerLine,
        PowerLineStatus currentPowerLine,
        bool canEnablePerformance)
    {
        if (!autoSwitch || currentPowerLine != PowerLineStatus.Online || onAc != WindowsPowerMode.BestPerformance)
            return false;

        if (previousPowerLine != PowerLineStatus.Online)
            return canEnablePerformance;

        return pendingAcPerformance && canEnablePerformance;
    }

    internal static void RememberCurrentBeforePerformance()
    {
        if (!WindowsPowerModeController.IsOverlaySupported || !WindowsPowerModeController.IsBalancedSchemeActive())
            return;

        if (WindowsPowerModeController.GetCurrentMode() is { } current && current != WindowsPowerMode.BestPerformance)
            HardwareSettings.WindowsPowerModeBeforePerformance = current;
    }

    internal static bool TrySetOverlayIfBalanced(WindowsPowerMode mode, string trigger)
    {
        if (!WindowsPowerModeController.IsOverlaySupported || !WindowsPowerModeController.IsBalancedSchemeActive())
            return false;

        if (WindowsPowerModeController.GetCurrentMode() == mode)
            return true;

        if (!WindowsPowerModeController.TrySetMode(mode))
            return false;

        AppLog.Info($"Windows power mode -> {mode} ({trigger})");
        return true;
    }

    /// <summary>
    /// Syncs the Windows overlay after BIOS performance mode has entered or left high
    /// performance. On disable, leaves non-BestPerformance choices untouched so wake or manual
    /// power-saving modes are never overwritten.
    /// </summary>
    internal static void SyncForPerformanceMode(bool performanceActive, string trigger)
    {
        if (performanceActive)
        {
            TrySetOverlayIfBalanced(WindowsPowerMode.BestPerformance, trigger);
            return;
        }

        var current = WindowsPowerModeController.IsOverlaySupported && WindowsPowerModeController.IsBalancedSchemeActive()
            ? WindowsPowerModeController.GetCurrentMode()
            : null;
        if (current == WindowsPowerMode.BestPerformance)
        {
            var restore = ResolveRestoreMode(
                HardwareSettings.WindowsPowerModeAutoSwitch,
                SystemInformation.PowerStatus.PowerLineStatus,
                HardwareSettings.WindowsPowerModeOnBattery,
                HardwareSettings.WindowsPowerModeOnAc,
                HardwareSettings.WindowsPowerModeBeforePerformance);
            TrySetOverlayIfBalanced(restore, trigger);
        }

        HardwareSettings.WindowsPowerModeBeforePerformance = null;
    }
}
