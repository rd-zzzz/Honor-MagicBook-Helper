namespace HonorMagicBookHelper;

internal static class PowerUnlockMenu
{
    internal static void Build(NativePopupMenu menu, Action modeChanged)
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

        menu.AddItem(
            L.T("Производительный режим", "Performance mode", "高性能模式"),
            async () => await ApplyModeAsync(modeChanged),
            @checked: HardwareSettings.PerformanceModeActive,
            tooltip: L.T(
                "Также переключается клавишами Fn+P.",
                "Also toggled with Fn+P.",
                "也可按 Fn+P 切换。"));
    }

    /// <summary>The tray item and the function-key action share one switch.</summary>
    internal static Task ApplyModeAsync(Action modeChanged)
    {
        // The menu may have stayed open while PC Manager was enabling HUNTER.
        if (HardwareSettings.HunterModeActive)
            return Task.CompletedTask;

        var target = !HardwareSettings.PerformanceModeActive;
        if (target && !PerformanceModePolicy.CanEnable(out var reason))
        {
            MessageBox.Show(reason, "Honor MagicBook Helper", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return Task.CompletedTask;
        }

        if (target)
            WindowsPowerModeService.RememberCurrentBeforePerformance();

        return HardwareCommand.ApplyAsync(
            () => PrivilegedHardware.TryRunPowerUnlockTaskAsync(target),
            "--set-power-unlock",
            target.ToString(),
            L.T("Не удалось изменить режим производительности.",
                "Could not change performance mode.",
                "无法切换性能模式。"),
            () =>
            {
                HardwareSettings.PerformanceModeActive = target;
                HardwareSettings.PreferredPerformanceMode = target;
                WindowsPowerModeService.SyncForPerformanceMode(target, "menu");
                modeChanged();
            });
    }
}
