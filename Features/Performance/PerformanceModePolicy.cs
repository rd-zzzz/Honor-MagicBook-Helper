namespace HonorMagicBookHelper;

internal enum AutoBestPerformanceStep
{
    Ignore,
    WaitForBattery,
    OverlayOnly,
    PrepareAndEnableBios
}

internal static class PerformanceModePolicy
{
    internal static bool CanEnable(out string reason)
    {
        var status = SystemInformation.PowerStatus;
        if (status.PowerLineStatus != PowerLineStatus.Online)
        {
            reason = L.T(
                "Производительный режим доступен только при подключённом источнике питания.",
                "Performance mode is available only when AC power is connected.",
                "高性能模式只能在接通电源时使用。");
            return false;
        }

        var percent = DeviceState.BatteryPercent(status);
        if (percent is < 20)
        {
            reason = L.T(
                "Для производительного режима заряд батареи должен быть не менее 20%.",
                "Performance mode requires at least 20% battery charge.",
                "高性能模式要求电池电量不低于 20%。");
            return false;
        }

        if (percent is null)
            AppLog.Info("Battery charge is unknown; performance mode allowed because AC power is connected");

        reason = string.Empty;
        return true;
    }

    internal static bool ShouldRestoreManualAtStartup(
        bool autoSwitchEnabled,
        bool? preferredPerformance,
        bool currentPerformance,
        bool hunterActive,
        bool canEnable)
        => !autoSwitchEnabled
            && preferredPerformance == true
            && !currentPerformance
            && !hunterActive
            && canEnable;

    internal static bool CanWriteBiosPerformance(HardwareCapabilities? capabilities, bool requireFresh)
        => capabilities is not null
            && capabilities.CanAuthorizeWrite(HardwareFeature.PerformanceMode, requireFresh);

    internal static bool ShouldSyncBiosWithWindowsPowerMode(bool canWriteBios, bool hunterModeActive)
        => canWriteBios && !hunterModeActive;

    internal static AutoBestPerformanceStep EvaluateAutoBestPerformance(
        bool hunterModeActive,
        bool canEnable,
        bool overlayOnly)
    {
        if (hunterModeActive)
            return AutoBestPerformanceStep.Ignore;
        if (!canEnable)
            return AutoBestPerformanceStep.WaitForBattery;
        return overlayOnly
            ? AutoBestPerformanceStep.OverlayOnly
            : AutoBestPerformanceStep.PrepareAndEnableBios;
    }

    internal static async Task<bool> TryAutomaticBiosChangeAsync(Func<Task<bool>> write)
    {
        try
        {
            return await write();
        }
        catch (PerformanceRejectedException exception)
        {
            // A definite refusal allows the caller to recheck the independent Windows target.
            AppLog.Error("Automatic BIOS performance change rejected", exception);
            return false;
        }
    }

    internal static bool CanApplyOverlayFallback(
        WindowsPowerMode target,
        bool hunterModeActive,
        bool canEnable)
        => target != WindowsPowerMode.BestPerformance || (!hunterModeActive && canEnable);

    internal static async Task ExecuteAutoBestPerformanceAsync(
        Func<bool> readHunter,
        Func<bool> readCanEnable,
        Func<PowerLineStatus> readPowerLine,
        Func<bool> readPerformanceActive,
        Func<WindowsPowerMode?> readCurrentOverlay,
        Action<bool> setPendingAc,
        Action<WindowsPowerMode> setOverlay,
        Action syncActiveOverlay,
        bool overlayOnly,
        Func<Task<PerformanceReadiness>> prepareBios,
        Func<bool> stillCurrent,
        Func<Task<bool>> enableBios)
    {
        var initial = EvaluateAutoBestPerformance(readHunter(), readCanEnable(), overlayOnly);
        if (initial == AutoBestPerformanceStep.Ignore)
            return;

        if (initial == AutoBestPerformanceStep.WaitForBattery)
        {
            HandleWaitForBattery(readPowerLine, readPerformanceActive, readCurrentOverlay, setPendingAc, setOverlay);
            return;
        }

        if (initial == AutoBestPerformanceStep.OverlayOnly)
        {
            setPendingAc(false);
            setOverlay(WindowsPowerMode.BestPerformance);
            return;
        }

        var readiness = await prepareBios();
        if (readiness == PerformanceReadiness.Superseded || !stillCurrent())
            return;

        // Re-check HUNTER and AC/battery conditions after awaiting the probe or its retry delay.
        var afterProbe = EvaluateAutoBestPerformance(readHunter(), readCanEnable(), overlayOnly: false);
        if (afterProbe == AutoBestPerformanceStep.Ignore)
            return;
        if (afterProbe == AutoBestPerformanceStep.WaitForBattery)
        {
            HandleWaitForBattery(readPowerLine, readPerformanceActive, readCurrentOverlay, setPendingAc, setOverlay);
            return;
        }

        setPendingAc(false);
        if (!ShouldSyncBiosWithWindowsPowerMode(readiness == PerformanceReadiness.Ready, readHunter()))
        {
            setOverlay(WindowsPowerMode.BestPerformance);
            return;
        }

        if (!readPerformanceActive())
        {
            if (!await enableBios()
                && stillCurrent()
                && CanApplyOverlayFallback(WindowsPowerMode.BestPerformance, readHunter(), readCanEnable()))
            {
                setOverlay(WindowsPowerMode.BestPerformance);
            }
            return;
        }

        syncActiveOverlay();
    }

    private static void HandleWaitForBattery(
        Func<PowerLineStatus> readPowerLine,
        Func<bool> readPerformanceActive,
        Func<WindowsPowerMode?> readCurrentOverlay,
        Action<bool> setPendingAc,
        Action<WindowsPowerMode> setOverlay)
    {
        if (readPowerLine() != PowerLineStatus.Online)
            return;

        setPendingAc(true);
        if (!readPerformanceActive() && readCurrentOverlay() == WindowsPowerMode.BestPowerEfficiency)
            setOverlay(WindowsPowerMode.Balanced);
    }
}
