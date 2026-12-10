namespace HonorMagicBookHelper;

internal static class BatteryProtectionMenu
{
    internal static void Build(NativePopupMenu menu)
    {
        // Until the mode is known, no item should look selected.
        var currentMode = HardwareSettings.BatteryProtection;

        menu.AddItem(
            L.T("Отключено", "Disabled", "关闭"),
            async () => await ApplyModeAsync(BatteryProtectionMode.Disabled),
            @checked: currentMode == BatteryProtectionMode.Disabled);
        menu.AddSeparator();
        menu.AddItem(
            L.T("Дом (до 70%)", "Home (up to 70%)", "居家（上限 70%）"),
            async () => await ApplyModeAsync(BatteryProtectionMode.Home),
            @checked: currentMode == BatteryProtectionMode.Home);
        menu.AddItem(
            L.T("Офис (до 90%)", "Office (up to 90%)", "办公（上限 90%）"),
            async () => await ApplyModeAsync(BatteryProtectionMode.Office),
            @checked: currentMode == BatteryProtectionMode.Office);
        menu.AddItem(
            L.T("Путешествия (до 100%)", "Travel (up to 100%)", "出行（上限 100%）"),
            async () => await ApplyModeAsync(BatteryProtectionMode.Travel),
            @checked: currentMode == BatteryProtectionMode.Travel);
    }

    private static Task ApplyModeAsync(BatteryProtectionMode mode)
        => HardwareCommand.ApplyAsync(
            () => PrivilegedHardware.TryRunBatteryTaskAsync(mode),
            "--set-battery-mode",
            mode.ToString(),
            L.T("Не удалось запустить настройку батареи.",
                "Could not start battery configuration.",
                "无法应用电池充电设置。"),
            () =>
            {
                HardwareSettings.BatteryProtection = mode;
                // The user's choice is needed after wake-up too: polling the sensors
                // would overwrite BatteryProtection with whatever is left in the EC.
                HardwareSettings.PreferredBatteryProtection = mode;
            });
}
