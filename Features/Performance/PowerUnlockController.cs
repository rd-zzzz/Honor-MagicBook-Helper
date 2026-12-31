namespace HonorMagicBookHelper;

// The parent must distinguish a firmware refusal from a failed launch or an unknown result.
internal sealed class PerformanceRejectedException(string message) : InvalidOperationException(message)
{
    internal const int ExitCode = 3;
}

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

    internal static string WriteUnavailableError(HardwareCapabilities? capabilities = null)
    {
        var resolved = capabilities ?? HardwareCapabilitiesReader.ReadCurrent(
            snapshotFresh: false,
            sampledAtUtc: null,
            hunterModeActive: HardwareSettings.HunterModeActive);
        return WriteUnavailableError(resolved.Get(HardwareFeature.PerformanceMode).Write);
    }

    internal static string WriteUnavailableError(HardwareCapabilityState state)
        => state == HardwareCapabilityState.Unsupported
            ? L.T(
                "BIOS этой модели отклонил переключение производительного режима.",
                "This model's BIOS rejected high performance mode switching.",
                "此机型的 BIOS 不支持切换高性能模式。")
            : L.T(
                "Переключение производительного режима BIOS временно недоступно. Повторите позже.",
                "BIOS performance mode switching is temporarily unavailable. Try again later.",
                "BIOS 高性能模式切换暂不可用，请稍后重试。");

    internal static bool TryAuthorizeElevatedWrite(
        HardwareCapabilities? capabilities,
        Func<HardwareProbeOutcome> probePerformanceMode,
        Action<HardwareProbeOutcome>? recordReadOutcome,
        out HardwareCapabilityState failureState)
    {
        var state = capabilities?.Get(HardwareFeature.PerformanceMode).Write ?? HardwareCapabilityState.Unknown;
        if (state == HardwareCapabilityState.Unsupported)
        {
            failureState = HardwareCapabilityState.Unsupported;
            return false;
        }
        if (state == HardwareCapabilityState.Unavailable)
        {
            var probed = probePerformanceMode();
            recordReadOutcome?.Invoke(probed);
            if (probed != HardwareProbeOutcome.Supported)
            {
                failureState = probed == HardwareProbeOutcome.Unsupported
                    ? HardwareCapabilityState.Unsupported
                    : HardwareCapabilityState.Unavailable;
                return false;
            }
        }
        failureState = HardwareCapabilityState.Supported;
        return true;
    }

    internal void SetEnabled(bool enabled)
    {
        var capabilities = DeviceState.Read().Capabilities;
        if (!TryAuthorizeElevatedWrite(
                capabilities,
                HardwareSensorController.ProbePerformanceModeOutcome,
                HardwareCapabilitiesReader.RecordPerformanceReadOutcome,
                out var failureState))
        {
            if (failureState == HardwareCapabilityState.Unsupported)
                throw new PerformanceRejectedException(WriteUnavailableError(failureState));
            throw new PrivilegedCommandException(WriteUnavailableError(failureState));
        }

        var command = PowerUnlockSetCommand | ((enabled ? 1UL : 0UL) << 16);
        try
        {
            HonorWmi.Call(command);
            HardwareCapabilitiesReader.RecordPerformanceWriteOutcome(PerformanceWriteEvidence.ConfirmedWrite);
        }
        catch (HonorWmiCommandException exception)
        {
            HardwareCapabilitiesReader.RecordPerformanceWriteOutcome(PerformanceWriteEvidence.ExplicitlyRejected);
            throw new PerformanceRejectedException(exception.Message);
        }
    }
}
