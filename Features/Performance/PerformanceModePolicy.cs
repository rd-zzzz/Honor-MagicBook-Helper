namespace HonorMagicBookHelper;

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
}
