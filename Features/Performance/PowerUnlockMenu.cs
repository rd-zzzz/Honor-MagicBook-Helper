namespace HonorMagicBookHelper;

internal static class PowerUnlockMenu
{
    internal static void Build(NativePopupMenu menu, Action modeChanged, Action requestReadback,
        Func<Task<PerformanceReadiness>> preparePerformance)
    {
        if (HardwareSettings.HunterModeActive)
        {
            // How to enable HUNTER and exit it is known only to PC Manager:
            // the smart mode command on top of HUNTER has not been verified.
            menu.AddItem(
                L.T("Производительный режим: HUNTER", "Performance mode: HUNTER", "高性能模式：HUNTER"),
                null,
                enabled: false,
                tooltip: L.T(
                    "Включён режим HUNTER. Его переключает HONOR PC Manager.",
                    "HUNTER mode is on. It is switched in HONOR PC Manager.",
                    "已进入 HUNTER 模式，可在荣耀电脑管家中切换。"));
            return;
        }

        if (!PowerUnlockController.ShouldShowEntry())
            return;

        menu.AddItem(
            L.T("Производительный режим", "Performance mode", "高性能模式"),
            async () => await ApplyModeAsync(modeChanged, requestReadback, preparePerformance),
            @checked: HardwareSettings.PerformanceModeActive,
            tooltip: L.T(
                "Также переключается клавишами Fn+P.",
                "Also toggled with Fn+P.",
                "也可按 Fn+P 切换。"));
    }

    /// <summary>The tray item and the function-key action share one switch.</summary>
    internal static async Task ApplyModeAsync(Action modeChanged, Action requestReadback,
        Func<Task<PerformanceReadiness>> preparePerformance)
    {
        // The menu may have stayed open while PC Manager was enabling HUNTER.
        if (HardwareSettings.HunterModeActive)
            return;

        var target = !HardwareSettings.PerformanceModeActive;
        var readiness = await preparePerformance();
        if (readiness == PerformanceReadiness.Superseded)
            return;
        var capabilities = DeviceState.Read().Capabilities;
        if (readiness != PerformanceReadiness.Ready || !PowerUnlockController.ShouldShowEntry(capabilities))
        {
            MessageBox.Show(
                PowerUnlockController.WriteUnavailableError(capabilities),
                "Honor MagicBook Helper",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        if (target == HardwareSettings.PerformanceModeActive)
        {
            modeChanged();
            return;
        }
        if (target && !PerformanceModePolicy.CanEnable(out var reason))
        {
            MessageBox.Show(reason, "Honor MagicBook Helper", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var performanceGen = HardwareSettings.PerformancePreferenceGeneration;
        if (target)
            WindowsPowerModeService.RememberCurrentBeforePerformance();

        var applied = false;
        await HardwareCommand.ApplyAsync(
            () => PrivilegedHardware.TryRunPowerUnlockTaskAsync(target),
            PrivilegedHardware.PowerUnlockElevationArgument,
            target.ToString(),
            L.T("Не удалось изменить режим производительности.",
                "Could not change performance mode.",
                "无法切换性能模式。"),
            () => applied = true);

        if (!applied)
        {
            // PA-02: never leave a stale pre-performance snapshot behind after a failed or cancelled enable.
            if (target && !HardwareSettings.PerformanceModeActive)
                HardwareSettings.WindowsPowerModeBeforePerformance = null;
            return;
        }

        // PA-01: re-verify power, battery threshold, HUNTER and preference generation after awaiting elevation.
        if (target && (SystemInformation.PowerStatus.PowerLineStatus != PowerLineStatus.Online
                || !PerformanceModePolicy.CanEnable(out _)
                || HardwareSettings.HunterModeActive
                || HardwareSettings.PerformancePreferenceGeneration != performanceGen))
        {
            var rollback = await PerformanceApplyService.RollbackInvalidEnableAsync("menu", requestReadback);
            HardwareCommand.RunAppliedCallbackSafely(modeChanged);
            if (rollback.Error is { } error)
                MessageBox.Show(error, "Honor MagicBook Helper", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        HardwareSettings.PerformanceModeActive = target;
        HardwareSettings.PreferredPerformanceMode = target;
        _ = WindowsPowerModeService.SyncForPerformanceMode(target, "menu");
        modeChanged();
    }
}
