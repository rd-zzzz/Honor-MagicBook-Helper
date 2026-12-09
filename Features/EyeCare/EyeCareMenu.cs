namespace HonorMagicBookHelper;

internal static class EyeCareMenu
{
    /// <summary>
    /// The tray copy of the page: the same two choices, applied immediately. Nothing here
    /// waits for the privileged task, so the menu can call the service directly.
    /// </summary>
    internal static void Build(NativePopupMenu menu, EyeCareService eyeCare)
    {
        var enabled = HardwareSettings.EyeCareEnabled;
        menu.AddItem(
            L.T("Защита зрения", "Eye comfort", "护眼模式"),
            () => eyeCare.SetEnabled(!HardwareSettings.EyeCareEnabled),
            @checked: enabled,
            tooltip: eyeCare.Error is { } error
                ? error
                : L.T(
                    "Тёплый экран за счёт кривых гаммы дисплея. Не действует при включённом HDR или автоматическом управлении цветом.",
                    "A warmer screen through the display gamma curves. Has no effect with HDR or automatic colour management on.",
                    "通过显示伽马曲线把屏幕调暖；开启 HDR 或自动色彩管理时不生效。"));

        var temperature = menu.AddSubMenu(
            L.T("Цветовая температура", "Colour temperature", "色温"),
            L.T("Насколько тёплым будет экран при включённой защите зрения.",
                "How warm the screen gets while eye comfort is on.",
                "护眼模式开启时屏幕的暖色程度。"));
        AddTemperature(temperature, eyeCare, EyeCareTemperature.Cool,
            L.T("Холодный", "Cool", "冷"));
        AddTemperature(temperature, eyeCare, EyeCareTemperature.Standard,
            L.T("Нейтральный", "Neutral", "标准"));
        AddTemperature(temperature, eyeCare, EyeCareTemperature.Warm,
            L.T("Тёплый", "Warm", "暖"));
    }

    private static void AddTemperature(
        NativePopupMenu menu, EyeCareService eyeCare, EyeCareTemperature temperature, string caption)
    {
        var selected = temperature;
        menu.AddItem(
            caption,
            () => eyeCare.SetTemperature(selected),
            enabled: HardwareSettings.EyeCareEnabled,
            @checked: HardwareSettings.EyeCareTemperature == temperature);
    }
}
