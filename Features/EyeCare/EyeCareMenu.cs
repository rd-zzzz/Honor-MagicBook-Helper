namespace HonorMagicBookHelper;

internal static class EyeCareMenu
{
    /// <summary>
    /// The tray copy of the page: the same choices, applied immediately. Nothing here waits
    /// for the privileged task, so the menu can call the service directly.
    /// </summary>
    internal static void Build(NativePopupMenu menu, EyeCareService eyeCare)
    {
        var enabled = HardwareSettings.EyeCareEnabled;
        menu.AddItem(
            L.T("Защита зрения", "Eye comfort", "护眼模式"),
            () => _ = Task.Run(() => eyeCare.SetEnabled(!HardwareSettings.EyeCareEnabled)),
            @checked: enabled,
            tooltip: eyeCare.Error is { } error
                ? error
                : L.T(
                    "Убирает часть синего, экран становится теплее.",
                    "Cuts some of the blue for a warmer screen.",
                    "降低蓝光，让屏幕偏暖。"));

        menu.AddItem(
            L.T("Природный свет", "Natural light", "类自然光护眼"),
            () => eyeCare.SetNaturalLight(!HardwareSettings.EyeCareNaturalLight),
            @checked: HardwareSettings.EyeCareNaturalLight,
            tooltip: L.T(
                "Подсветка слегка плавает. Работает от сети или при заряде выше 60 %.",
                "The backlight drifts slightly. Active on AC power or above 60 % battery.",
                "背光轻微起伏。接通电源或电量高于 60% 时生效。"));

        var temperature = menu.AddSubMenu(
            L.T("Цветовая температура", "Colour temperature", "色温"));
        AddTemperature(temperature, eyeCare, EyeCareTemperature.Cool,
            L.T("Холодный", "Cool", "冷"));
        AddTemperature(temperature, eyeCare, EyeCareTemperature.Standard,
            L.T("Нейтральный", "Neutral", "标准"));
        AddTemperature(temperature, eyeCare, EyeCareTemperature.Warm,
            L.T("Тёплый", "Warm", "暖"));

        // The colour modes need an Intel 3D LUT; on anything else the items are not built at
        // all, so the menu never offers a switch that cannot do anything.
        if (!PixelTransformation.IsAvailable())
            return;

        var mode = HardwareSettings.EyeCareColorMode;
        menu.AddItem(
            L.T("Режим электронной книги", "E-book mode", "电子书模式"),
            () => _ = Task.Run(() => eyeCare.SetColorMode(
                mode == EyeCareColorMode.Ebook ? EyeCareColorMode.Off : EyeCareColorMode.Ebook)),
            @checked: mode == EyeCareColorMode.Ebook,
            tooltip: L.T(
                "Бумажные тона.",
                "Paper tones.",
                "让画面接近纸张。"));

        menu.AddItem(
            L.T("Комфортный показ", "Comfort display", "舒视显示"),
            () => _ = Task.Run(() => eyeCare.SetColorMode(
                mode == EyeCareColorMode.Comfort ? EyeCareColorMode.Off : EyeCareColorMode.Comfort)),
            @checked: mode == EyeCareColorMode.Comfort,
            tooltip: L.T(
                "Чуть мягче цвет и контраст.",
                "Slightly softer colour and contrast.",
                "略微降低饱和度和对比度。"));

        if (!ColorModeController.IsColorSpaceAvailable())
            return;

        var space = HardwareSettings.EyeCareColorSpace;
        var colorSpace = menu.AddSubMenu(
            L.T("Цветовой режим", "Colour mode", "色彩模式"),
            L.T("Переключает калибровку цвета экрана.",
                "Switches the screen's colour calibration.",
                "切换屏幕的色彩校准。"));
        foreach (var entry in ColorModeController.Modes.Prepend(
                     new ColorSpaceMode(EyeCareColorSpace.Native, "HonorNative.icc",
                         0, 0, 0, 0, 0, 0, 0, 0, 2.2)))
        {
            if (!ColorModeController.IsModeAvailable(entry.Space))
                continue;

            var value = entry.Space;
            colorSpace.AddItem(
                ColorModeController.ModeName(value),
                () => _ = Task.Run(() => eyeCare.SetColorSpace(value)),
                @checked: space == value);
        }
    }

    private static void AddTemperature(
        NativePopupMenu menu, EyeCareService eyeCare, EyeCareTemperature temperature, string caption)
    {
        var selected = temperature;
        menu.AddItem(
            caption,
            () => _ = Task.Run(() => eyeCare.SetTemperature(selected)),
            enabled: HardwareSettings.EyeCareEnabled,
            @checked: HardwareSettings.EyeCareTemperature == temperature);
    }
}
