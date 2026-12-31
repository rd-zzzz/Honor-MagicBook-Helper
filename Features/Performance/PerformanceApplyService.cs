using System.Windows.Forms;

namespace HonorMagicBookHelper;

internal enum PerformanceApplyKind { Applied, WindowsOnly, PowerModeSyncFailed, ConditionsChanged, Rejected }

internal readonly record struct PerformanceApplyResult(
    PerformanceApplyKind Kind,
    HardwareApplyOutcome Outcome,
    string? Error);

/// <summary>
/// Shared EC performance unlock and Windows power-mode binding core. Keeps the post-elevation
/// condition checks and rollback intact for both the battery page and overview tiles.
/// </summary>
internal static class PerformanceApplyService
{
    private static readonly SemaphoreSlim _performanceGate = new(1, 1);

    public static async Task<PerformanceApplyResult> ApplyPerformanceAsync(
        bool enablePerformance,
        WindowsPowerMode? targetWindowsMode,
        string trigger,
        bool manual,
        Action notifyPerformanceModeChanged,
        Action requestReadback,
        Func<PerformanceProbeIntent, Task<PerformanceReadiness>> preparePerformance,
        Func<bool> pageAlive)
    {
        if (!await _performanceGate.WaitAsync(0))
            return new PerformanceApplyResult(PerformanceApplyKind.Rejected, HardwareApplyOutcome.Busy, null);

        try
        {
            var startPerformanceGen = HardwareSettings.PerformancePreferenceGeneration;
            var startAutoGen = HardwareSettings.AutoPowerModeGeneration;
            var startLine = SystemInformation.PowerStatus.PowerLineStatus;
            bool StillCurrent() => pageAlive()
                && startLine == SystemInformation.PowerStatus.PowerLineStatus
                && startPerformanceGen == HardwareSettings.PerformancePreferenceGeneration
                && startAutoGen == HardwareSettings.AutoPowerModeGeneration
                && (manual || WindowsPowerModeService.ShouldCommitAutoSwitch(
                    startAutoGen, HardwareSettings.AutoPowerModeGeneration,
                    HardwareSettings.WindowsPowerModeAutoSwitch, targetWindowsMode,
                    WindowsPowerModeService.ResolveTargetForPowerLine(
                        HardwareSettings.WindowsPowerModeAutoSwitch, SystemInformation.PowerStatus.PowerLineStatus,
                        HardwareSettings.WindowsPowerModeOnBattery, HardwareSettings.WindowsPowerModeOnAc)));

            var preflight = await ResolveBeforeBiosWriteAsync(
                enablePerformance,
                targetWindowsMode,
                manual,
                preparePerformance,
                StillCurrent,
                () => DeviceState.Read().Capabilities,
                () => HardwareSettings.HunterModeActive,
                () => PerformanceModePolicy.CanEnable(out var r) ? (true, string.Empty) : (false, r),
                overlay => WindowsPowerModeService.TrySetOverlayIfBalanced(overlay, trigger),
                notifyPerformanceModeChanged);
            if (preflight is not null)
                return preflight.Value;

            if (enablePerformance)
                WindowsPowerModeService.RememberCurrentBeforePerformance();

            var (outcome, error) = await HardwareCommand.ApplyInlineAsync(
                () => PrivilegedHardware.TryRunPowerUnlockTaskAsync(enablePerformance),
                PrivilegedHardware.PowerUnlockElevationArgument,
                enablePerformance.ToString());

            if (outcome == HardwareApplyOutcome.Applied)
            {
                // BP-03 / BP-04: re-check power policy, HUNTER, and preference/auto-switch
                // generation after awaiting elevation; roll back EC if the conditions changed.
                var currentTarget = !manual
                    ? WindowsPowerModeService.ResolveTargetForPowerLine(
                        HardwareSettings.WindowsPowerModeAutoSwitch,
                        SystemInformation.PowerStatus.PowerLineStatus,
                        HardwareSettings.WindowsPowerModeOnBattery,
                        HardwareSettings.WindowsPowerModeOnAc)
                    : targetWindowsMode;
                var autoStillValid = manual || WindowsPowerModeService.ShouldCommitAutoSwitch(
                    startAutoGen,
                    HardwareSettings.AutoPowerModeGeneration,
                    HardwareSettings.WindowsPowerModeAutoSwitch,
                    targetWindowsMode,
                    currentTarget);
                if (PreferenceSuperseded(startPerformanceGen, HardwareSettings.PerformancePreferenceGeneration))
                {
                    HardwareCommand.RunAppliedCallbackSafely(requestReadback);
                    return new PerformanceApplyResult(PerformanceApplyKind.ConditionsChanged, HardwareApplyOutcome.Failed, null);
                }
                var powerStillValid = !enablePerformance
                    || (SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Online
                        && PerformanceModePolicy.CanEnable(out _)
                        && !HardwareSettings.HunterModeActive);

                if (enablePerformance && (!powerStillValid || !autoStillValid))
                {
                    var rollback = await RollbackInvalidEnableAsync(
                        trigger, requestReadback, startPerformanceGen);
                    HardwareCommand.RunAppliedCallbackSafely(notifyPerformanceModeChanged);
                    return rollback;
                }

                HardwareSettings.PerformanceModeActive = enablePerformance;
                if (manual)
                    HardwareSettings.PreferredPerformanceMode = enablePerformance;

                var winApplied = true;
                if (targetWindowsMode is { } explicitMode)
                {
                    if (!manual && !autoStillValid)
                    {
                        winApplied = false;
                    }
                    else
                    {
                        // BP-06: write the target overlay before clearing the restore snapshot so a
                        // failed write leaves recovery metadata intact.
                        winApplied = !WindowsPowerModeController.IsBalancedSchemeActive()
                            || WindowsPowerModeService.TrySetOverlayIfBalanced(explicitMode, trigger);
                        if (!enablePerformance && winApplied)
                            HardwareSettings.WindowsPowerModeBeforePerformance = null;
                    }
                }
                else
                {
                    winApplied = WindowsPowerModeService.SyncForPerformanceMode(enablePerformance, trigger);
                }

                notifyPerformanceModeChanged();

                return winApplied
                    ? new PerformanceApplyResult(PerformanceApplyKind.Applied, HardwareApplyOutcome.Applied, null)
                    : new PerformanceApplyResult(
                        PerformanceApplyKind.PowerModeSyncFailed,
                        HardwareApplyOutcome.Applied,
                        PowerModeSyncError());
            }

            if (enablePerformance && outcome != HardwareApplyOutcome.Busy && !HardwareSettings.PerformanceModeActive
                && startPerformanceGen == HardwareSettings.PerformancePreferenceGeneration
                && startAutoGen == HardwareSettings.AutoPowerModeGeneration)
                HardwareSettings.WindowsPowerModeBeforePerformance = null;

            return ResolveAfterBiosFailure(outcome, error, targetWindowsMode, StillCurrent,
                () => HardwareSettings.HunterModeActive, () => PerformanceModePolicy.CanEnable(out _),
                overlay => WindowsPowerModeService.TrySetOverlayIfBalanced(overlay, trigger),
                notifyPerformanceModeChanged);
        }
        finally
        {
            _performanceGate.Release();
        }
    }

    internal static PerformanceApplyResult ResolveAfterBiosFailure(
        HardwareApplyOutcome outcome, string? error, WindowsPowerMode? target,
        Func<bool> stillCurrent, Func<bool> readHunter, Func<bool> canEnable,
        Func<WindowsPowerMode, bool> applyOverlay, Action notify)
    {
        if (outcome == HardwareApplyOutcome.PerformanceRejected && target is { } overlay && stillCurrent()
            && PerformanceModePolicy.CanApplyOverlayFallback(overlay, readHunter(), canEnable())
            && applyOverlay(overlay))
        {
            notify();
            return new PerformanceApplyResult(PerformanceApplyKind.WindowsOnly, outcome, error);
        }

        return new PerformanceApplyResult(PerformanceApplyKind.Rejected, outcome, error);
    }

    internal static string WindowsOnlyMessage() => L.T(
        "Изменён только режим питания Windows.",
        "Only the Windows power mode was applied.",
        "仅应用了 Windows 电源模式。");

    internal static async Task<PerformanceApplyResult?> ResolveBeforeBiosWriteAsync(
        bool enablePerformance,
        WindowsPowerMode? targetWindowsMode,
        bool manual,
        Func<PerformanceProbeIntent, Task<PerformanceReadiness>> preparePerformance,
        Func<bool> pageAlive,
        Func<HardwareCapabilities?> readCapabilities,
        Func<bool> readHunter,
        Func<(bool Allowed, string Reason)> readCanEnable,
        Func<WindowsPowerMode, bool> applyOverlay,
        Action notifyPerformanceModeChanged)
    {
        var intent = manual ? PerformanceProbeIntent.Interactive
            : enablePerformance ? PerformanceProbeIntent.AutomaticEnable : PerformanceProbeIntent.AutomaticExit;
        var readiness = await preparePerformance(intent);
        if (!pageAlive() || readiness == PerformanceReadiness.Superseded)
            return new PerformanceApplyResult(PerformanceApplyKind.ConditionsChanged, HardwareApplyOutcome.Failed, null);

        var capabilities = readCapabilities();
        if (readiness != PerformanceReadiness.Ready || !PowerUnlockController.ShouldShowEntry(capabilities))
        {
            if (targetWindowsMode is { } overlay
                && PerformanceModePolicy.CanApplyOverlayFallback(overlay, readHunter(), readCanEnable().Allowed)
                && applyOverlay(overlay))
            {
                notifyPerformanceModeChanged();
                return new PerformanceApplyResult(PerformanceApplyKind.WindowsOnly, HardwareApplyOutcome.Failed,
                    PowerUnlockController.WriteUnavailableError(capabilities));
            }
            return new PerformanceApplyResult(
                PerformanceApplyKind.Rejected,
                HardwareApplyOutcome.Failed,
                PowerUnlockController.WriteUnavailableError(capabilities));
        }

        if (enablePerformance)
        {
            var (allowed, reason) = readCanEnable();
            if (!allowed)
                return new PerformanceApplyResult(PerformanceApplyKind.Rejected, HardwareApplyOutcome.Failed, reason);
        }

        return null;
    }

    internal static Task<PerformanceApplyResult> RollbackInvalidEnableAsync(
        string trigger, Action requestReadback, int? expectedPreferenceGeneration = null)
        => RollbackInvalidEnableAsync(
            () => PrivilegedHardware.TryRunPowerUnlockTaskAsync(false, Elevation.Never),
            active => HardwareSettings.PerformanceModeActive = active,
            () => WindowsPowerModeService.SyncForPerformanceMode(false, trigger),
            requestReadback,
            expectedPreferenceGeneration);

    internal static async Task<PerformanceApplyResult> RollbackInvalidEnableAsync(
        Func<Task<bool>> tryDisable,
        Action<bool> publishActive,
        Func<bool> restoreWindowsMode,
        Action requestReadback,
        int? expectedPreferenceGeneration = null)
    {
        // The enable was confirmed. Keep that state until the rollback or a readback confirms otherwise.
        HardwareCommand.RunAppliedCallbackSafely(() => publishActive(true));
        bool disabled = false;
        try
        {
            disabled = await tryDisable();
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not roll back the performance mode enable", exception);
        }

        if (!disabled)
        {
            AppLog.Info("Performance mode rollback was not confirmed; keeping the Windows power mode snapshot");
            HardwareCommand.RunAppliedCallbackSafely(requestReadback);
            return new PerformanceApplyResult(PerformanceApplyKind.Rejected, HardwareApplyOutcome.Busy, L.T(
                "Условия изменились. Не удалось подтвердить выход из производительного режима.",
                "Conditions changed. Leaving high performance mode could not be confirmed.",
                "条件已变化，无法确认已退出高性能模式。"));
        }

        if (expectedPreferenceGeneration is { } expected
            && PreferenceSuperseded(expected, HardwareSettings.PerformancePreferenceGeneration))
        {
            // A newer enable/disable took ownership while the old rollback was awaiting
            // the firmware. Do not let the obsolete continuation overwrite its state.
            AppLog.Info("Performance rollback completion was superseded by a newer preference change");
            HardwareCommand.RunAppliedCallbackSafely(requestReadback);
            return new PerformanceApplyResult(PerformanceApplyKind.ConditionsChanged, HardwareApplyOutcome.Failed, null);
        }

        HardwareCommand.RunAppliedCallbackSafely(() => publishActive(false));
        try
        {
            if (restoreWindowsMode())
                return new PerformanceApplyResult(PerformanceApplyKind.ConditionsChanged, HardwareApplyOutcome.Failed, null);
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not restore the Windows power mode after rolling back high performance", exception);
        }

        return new PerformanceApplyResult(PerformanceApplyKind.PowerModeSyncFailed, HardwareApplyOutcome.Failed, PowerModeSyncError());
    }

    internal static bool PreferenceSuperseded(int before, int after) => before != after;

    internal static string PowerModeSyncError()
        => L.T("Не удалось применить режим питания.", "Could not apply the power mode.", "无法应用电源模式。");
}
