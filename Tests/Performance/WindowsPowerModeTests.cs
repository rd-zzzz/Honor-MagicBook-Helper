namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static void VerifyWindowsPowerModeBinding()
    {
        AssertEqual(WindowsPowerModeService.NormalizeBatteryMode(WindowsPowerMode.BestPerformance),
            WindowsPowerMode.Balanced,
            "Battery clamps legacy BestPerformance to Balanced");
        AssertEqual(WindowsPowerModeService.NormalizeBatteryMode(WindowsPowerMode.BestPowerEfficiency),
            WindowsPowerMode.BestPowerEfficiency,
            "Battery preserves BestPowerEfficiency");

        AssertEqual(
            WindowsPowerModeService.ResolveTargetForPowerLine(
                false, PowerLineStatus.Online, WindowsPowerMode.BestPowerEfficiency, WindowsPowerMode.BestPerformance),
            null,
            "AutoSwitch off resolves null");
        AssertEqual(
            WindowsPowerModeService.ResolveTargetForPowerLine(
                true, PowerLineStatus.Online, WindowsPowerMode.BestPowerEfficiency, WindowsPowerMode.BestPerformance),
            WindowsPowerMode.BestPerformance,
            "AC rule allows BestPerformance");
        AssertEqual(
            WindowsPowerModeService.ResolveTargetForPowerLine(
                true, PowerLineStatus.Offline, WindowsPowerMode.BestPerformance, WindowsPowerMode.BestPerformance),
            WindowsPowerMode.Balanced,
            "Battery rule never selects BestPerformance");

        AssertEqual(
            WindowsPowerModeService.ResolveRestoreMode(
                true, PowerLineStatus.Offline, WindowsPowerMode.BestPowerEfficiency, WindowsPowerMode.Balanced, WindowsPowerMode.Balanced),
            WindowsPowerMode.BestPowerEfficiency,
            "Restore on battery uses battery auto rule");
        AssertEqual(
            WindowsPowerModeService.ResolveRestoreMode(
                true, PowerLineStatus.Online, WindowsPowerMode.BestPowerEfficiency, WindowsPowerMode.Balanced, WindowsPowerMode.BestPowerEfficiency),
            WindowsPowerMode.Balanced,
            "Restore on AC uses non-performance AC auto rule");
        AssertEqual(
            WindowsPowerModeService.ResolveRestoreMode(
                true, PowerLineStatus.Online, WindowsPowerMode.BestPowerEfficiency, WindowsPowerMode.BestPerformance, WindowsPowerMode.BestPowerEfficiency),
            WindowsPowerMode.BestPowerEfficiency,
            "Restore when AC rule is BestPerformance uses previous mode instead");
        AssertEqual(
            WindowsPowerModeService.ResolveRestoreMode(
                false, PowerLineStatus.Online, WindowsPowerMode.BestPowerEfficiency, WindowsPowerMode.Balanced, WindowsPowerMode.BestPerformance),
            WindowsPowerMode.Balanced,
            "Restore never falls back to BestPerformance");

        Assert(
            WindowsPowerModeService.ShouldRetryAcPerformanceOnStatusChange(
                false, true, WindowsPowerMode.BestPerformance, PowerLineStatus.Offline, PowerLineStatus.Online, true),
            "Offline -> Online triggers AC BestPerformance");
        Assert(
            !WindowsPowerModeService.ShouldRetryAcPerformanceOnStatusChange(
                false, true, WindowsPowerMode.BestPerformance, PowerLineStatus.Online, PowerLineStatus.Online, true),
            "1% charge tick does not re-enable manual off");
        Assert(
            WindowsPowerModeService.ShouldRetryAcPerformanceOnStatusChange(
                true, true, WindowsPowerMode.BestPerformance, PowerLineStatus.Online, PowerLineStatus.Online, true),
            "Pending AC BestPerformance retries once charge reaches 20%");
        Assert(
            !WindowsPowerModeService.ShouldRetryAcPerformanceOnStatusChange(
                true, true, WindowsPowerMode.BestPerformance, PowerLineStatus.Online, PowerLineStatus.Online, false),
            "Pending AC BestPerformance stays deferred below 20%");

        Assert(!WindowsPowerModeService.CanApplyOverlayForPerformanceMode(false, false),
            "No overlay API and no Balanced scheme: overlay is skipped");
        Assert(!WindowsPowerModeService.CanApplyOverlayForPerformanceMode(false, true),
            "No overlay API on a Balanced scheme: overlay is skipped");
        Assert(!WindowsPowerModeService.CanApplyOverlayForPerformanceMode(true, false),
            "Non-Balanced plan such as Honor Performance: overlay is skipped");
        Assert(WindowsPowerModeService.CanApplyOverlayForPerformanceMode(true, true),
            "Supported overlay on a Balanced scheme: overlay is applied");
    }

    private static void VerifyAutoSwitchGeneration()
    {
        // auto power mode commit guard rejects stale generation, disabled switch, or changed target.
        Assert(WindowsPowerModeService.ShouldCommitAutoSwitch(1, 1, true, WindowsPowerMode.BestPerformance, WindowsPowerMode.BestPerformance),
            "unchanged auto-switch state commits");
        Assert(!WindowsPowerModeService.ShouldCommitAutoSwitch(1, 2, true, WindowsPowerMode.BestPerformance, WindowsPowerMode.BestPerformance),
            "rule edit during await aborts commit");
        Assert(!WindowsPowerModeService.ShouldCommitAutoSwitch(1, 1, false, WindowsPowerMode.BestPerformance, WindowsPowerMode.BestPerformance),
            "disabling auto-switch during await aborts commit");
        Assert(!WindowsPowerModeService.ShouldCommitAutoSwitch(1, 1, true, WindowsPowerMode.BestPerformance, WindowsPowerMode.Balanced),
            "target change during await aborts commit");
    }
}
