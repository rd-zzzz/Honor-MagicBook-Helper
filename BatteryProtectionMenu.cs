namespace HonorPCHelper;

internal static class BatteryProtectionMenu
{
    internal static void Build(NativePopupMenu menu, BatteryProtectionService service)
    {
        // Пока режим неизвестен, ни один пункт не должен выглядеть выбранным.
        var currentMode = HardwareSettings.BatteryProtection;

        menu.AddItem(
            L.T("Отключено", "Disabled", "关闭"),
            async () => await ApplyModeAsync(service, BatteryProtectionMode.Disabled),
            @checked: currentMode == BatteryProtectionMode.Disabled,
            tooltip: L.T(
                "Разрешить обычную зарядку до 100 %.",
                "Allow normal charging to 100%.",
                "允许正常充到 100%。"));
        menu.AddSeparator();
        menu.AddItem(
            L.T("Дом (до 70%)", "Home (up to 70%)", "居家（上限 70%）"),
            async () => await ApplyModeAsync(service, BatteryProtectionMode.Home),
            @checked: currentMode == BatteryProtectionMode.Home,
            tooltip: L.T(
                "Зарядка останавливается на 70 %.",
                "Charging stops at 70%.",
                "充到 70% 后停止充电。"));
        menu.AddItem(
            L.T("Офис (до 90%)", "Office (up to 90%)", "办公（上限 90%）"),
            async () => await ApplyModeAsync(service, BatteryProtectionMode.Office),
            @checked: currentMode == BatteryProtectionMode.Office,
            tooltip: L.T(
                "Зарядка останавливается на 90 %.",
                "Charging stops at 90%.",
                "充到 90% 后停止充电。"));
        menu.AddItem(
            L.T("Путешествия (до 100%)", "Travel (up to 100%)", "出行（上限 100%）"),
            async () => await ApplyModeAsync(service, BatteryProtectionMode.Travel),
            @checked: currentMode == BatteryProtectionMode.Travel,
            tooltip: L.T(
                "Зарядка останавливается на 100 %.",
                "Charging stops at 100%.",
                "充到 100% 后停止充电。"));
        menu.AddSeparator();
        menu.AddItem(
            L.T("Не разряжать до предела", "Keep the current level above the limit", "高于上限时不放电"),
            async () => await ToggleHoldAsync(service),
            @checked: HardwareSettings.BatteryHoldAboveLimit,
            tooltip: L.T(
                "Когда заряд выше предела режима, прошивка разряжает батарею до предела и только потом переходит на адаптер. С этим пунктом при питании от сети верхний порог ставится на 2 % ниже текущего уровня: прошивка разряжает батарею только до него и держит. Пороги режима возвращаются, когда заряд опустится до предела, адаптер отключат или приложение закроют. Если прошивка всё же заряжает батарею, пункт выключается сам.",
                "With the level above the limit, the firmware drains the battery down to the limit before switching to the adapter. While the adapter is connected, this sets the upper threshold 2% below the current level, so the battery drains only that far and then stays there. The normal thresholds return once the level reaches the limit, the adapter is unplugged or the app closes. If the firmware keeps charging anyway, the switch turns itself off.",
                "电量高于上限时，固件会把电池放电到上限才转用电源。开启后，接通电源且电量高于上限时，上限临时改为当前电量减 2%，电池放电到该水平后保持不变；电量降到上限以下、拔掉电源或程序退出时恢复原阈值。若固件仍在充电，开关会自动关闭。"));
    }

    private static async Task ToggleHoldAsync(BatteryProtectionService service)
    {
        var enabled = !HardwareSettings.BatteryHoldAboveLimit;
        HardwareSettings.BatteryHoldAboveLimit = enabled;
        // Действие человека: сверить пороги с EC сразу, а не ждать следующего
        // события питания. Выключение не трогает EC, пока удержания нет, -
        // иначе один только щелчок по пункту просил бы права администратора.
        if (enabled || service.IsHolding)
            await service.EnforceAsync(enabled ? Elevation.Interactive : Elevation.Never, verify: true);
    }

    private static Task ApplyModeAsync(BatteryProtectionService service, BatteryProtectionMode mode)
    {
        var failedMessage = L.T("Не удалось запустить настройку батареи.",
            "Could not start battery configuration.",
            "无法应用电池充电设置。");

        // С включённым удержанием пороги считаются заранее: запись обычных
        // порогов режима, а следом порогов удержания заставила бы прошивку на
        // пару секунд начать разряд.
        if (service.Target(mode) is { } target)
            return HardwareCommand.ApplyAsync(
                () => PrivilegedHardware.TryRunBatteryThresholdsAsync(target.Start, target.End),
                "--set-battery-thresholds",
                $"{target.Start},{target.End}",
                failedMessage,
                () => service.NoteModeApplied(mode, target));

        return HardwareCommand.ApplyAsync(
            () => PrivilegedHardware.TryRunBatteryTaskAsync(mode),
            "--set-battery-mode",
            mode.ToString(),
            failedMessage,
            () => service.NoteModeApplied(mode, null));
    }
}
