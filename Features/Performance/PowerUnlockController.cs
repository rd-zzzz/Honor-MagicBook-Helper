namespace HonorMagicBookHelper;

internal sealed class PowerUnlockController
{
    private const ulong PowerUnlockSetCommand = 0x00000F04;

    internal static bool CanWrite(HardwareCapabilities? capabilities = null)
    {
        var resolved = capabilities ?? HardwareCapabilitiesReader.ReadCurrent(
            snapshotFresh: false,
            sampledAtUtc: null,
            hunterModeActive: HardwareSettings.HunterModeActive);
        return resolved.Get(HardwareFeature.PerformanceMode).CanWrite;
    }

    internal static bool ShouldShowEntry(HardwareCapabilities? capabilities = null)
    {
        var resolved = capabilities ?? HardwareCapabilitiesReader.ReadCurrent(
            snapshotFresh: false,
            sampledAtUtc: null,
            hunterModeActive: HardwareSettings.HunterModeActive);
        return resolved.ShouldExpose(HardwareFeature.PerformanceMode);
    }

    internal static bool CanAutoSwitchBios(HardwareCapabilities? capabilities = null)
    {
        var resolved = capabilities ?? DeviceState.Read().Capabilities;
        return PerformanceModePolicy.CanWriteBiosPerformance(resolved, requireFresh: true);
    }

    internal static string UnverifiedWriteError()
        => L.T(
            "Запись режима производительности BIOS не подтверждена для этой модели.",
            "BIOS performance mode write is not verified for this model.",
            "此机型尚未确认支持写入 BIOS 高性能模式。");

    internal void SetEnabled(bool enabled)
    {
        if (!CanWrite(DeviceState.Read().Capabilities))
            throw new PrivilegedCommandException(UnverifiedWriteError());

        var command = PowerUnlockSetCommand | ((enabled ? 1UL : 0UL) << 16);
        try
        {
            HonorWmi.Call(command);
            HardwareCapabilitiesReader.RecordPerformanceWriteOutcome(PerformanceWriteEvidence.ConfirmedWrite);
        }
        catch (HonorWmiCommandException)
        {
            HardwareCapabilitiesReader.RecordPerformanceWriteOutcome(PerformanceWriteEvidence.ExplicitlyRejected);
            throw;
        }
    }
}
