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

    internal static bool ShouldCommitAutoSwitch(
        int startAutoGeneration,
        int currentAutoGeneration,
        bool autoSwitchEnabled,
        WindowsPowerMode? startTarget,
        WindowsPowerMode? currentTarget)
        => autoSwitchEnabled
            && startAutoGeneration == currentAutoGeneration
            && startTarget.HasValue
            && startTarget == currentTarget;

    internal static void RememberCurrentBeforePerformance()
    {
        if (!WindowsPowerModeController.IsOverlaySupported || !WindowsPowerModeController.IsBalancedSchemeActive())
        {
            HardwareSettings.WindowsPowerModeBeforePerformance = null;
            return;
        }

        var current = WindowsPowerModeController.GetCurrentMode();
        if (current is null)
        {
            // A transient query failure must not erase a saved restore value.
            if (HardwareSettings.WindowsPowerModeBeforePerformance.HasValue)
                return;
            HardwareSettings.WindowsPowerModeBeforePerformance = null;
            return;
        }
        if (current == WindowsPowerMode.BestPerformance)
        {
            // A firmware event and a delayed poll may both report the same transition
            // after the overlay was already switched. Keep the original mode saved by
            // the first event instead of overwriting it with null.
            if (HardwareSettings.WindowsPowerModeBeforePerformance.HasValue)
                return;
            HardwareSettings.WindowsPowerModeBeforePerformance = null;
            return;
        }

        // While not in the performance overlay, refresh any stale snapshot from a
        // previous failed attempt so leaving performance restores the actual mode
        // that was active immediately before the successful enable.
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
    /// Whether entering BIOS high performance should also write the Windows overlay. A
    /// non-Balanced scheme (such as PC Manager's Honor Performance plan) has no overlay, and
    /// older Windows builds have no overlay API at all; neither is a failure of high performance.
    /// </summary>
    internal static bool CanApplyOverlayForPerformanceMode(bool overlaySupported, bool balancedSchemeActive)
        => overlaySupported && balancedSchemeActive;

    /// <summary>
    /// Syncs the Windows overlay after BIOS performance mode has entered or left high
    /// performance. Returns false only when the overlay write itself failed, leaving the
    /// restore snapshot intact so a later retry can recover it.
    /// </summary>
    internal static bool SyncForPerformanceMode(bool performanceActive, string trigger)
    {
        if (performanceActive)
        {
            if (!CanApplyOverlayForPerformanceMode(
                    WindowsPowerModeController.IsOverlaySupported,
                    WindowsPowerModeController.IsBalancedSchemeActive()))
                return true;

            if (TrySetOverlayIfBalanced(WindowsPowerMode.BestPerformance, trigger))
                return true;

            // The plan can change between the check and the write. A switch to a non-Balanced
            // plan means the overlay no longer applies, not that high performance failed.
            return !WindowsPowerModeController.IsBalancedSchemeActive();
        }

        var overlayActive = WindowsPowerModeController.IsOverlaySupported
            && WindowsPowerModeController.IsBalancedSchemeActive();
        var current = overlayActive ? WindowsPowerModeController.GetCurrentMode() : null;
        if (current == WindowsPowerMode.BestPerformance)
        {
            var restore = ResolveRestoreMode(
                HardwareSettings.WindowsPowerModeAutoSwitch,
                SystemInformation.PowerStatus.PowerLineStatus,
                HardwareSettings.WindowsPowerModeOnBattery,
                HardwareSettings.WindowsPowerModeOnAc,
                HardwareSettings.WindowsPowerModeBeforePerformance);
            if (!TrySetOverlayIfBalanced(restore, trigger))
            {
                if (!WindowsPowerModeController.IsBalancedSchemeActive())
                {
                    HardwareSettings.WindowsPowerModeBeforePerformance = null;
                    return true;
                }

                AppLog.Error($"Could not restore Windows power mode to {restore} ({trigger}); keeping restore snapshot");
                return false;
            }
        }

        HardwareSettings.WindowsPowerModeBeforePerformance = null;
        return true;
    }
}
