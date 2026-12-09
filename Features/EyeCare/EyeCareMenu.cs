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
            () => eyeCare.SetEnabled(!HardwareSettings.EyeCareEnabled),
            @checked: enabled,
            tooltip: eyeCare.Error is { } error
                ? error
                : L.T(
                    "Тёплый экран за счёт кривых гаммы дисплея. Не действует при включённом HDR или автоматическом управлении цветом.",
                    "A warmer screen through the display gamma curves. Has no effect with HDR or automatic colour management on.",
                    "通过显示伽马曲线把屏幕调暖；开启 HDR 或自动色彩管理时不生效。"));

        menu.AddItem(
            L.T("Природный свет", "Natural light", "类自然光护眼"),
            () => eyeCare.SetNaturalLight(!HardwareSettings.EyeCareNaturalLight),
            @checked: HardwareSettings.EyeCareNaturalLight,
            tooltip: L.T(
                "Подсветка плавно меняется в пределах 5 %: от сети или при заряде выше 60 %.",
                "The backlight drifts within 5 %: on AC power or above 60 % battery.",
                "背光在 5% 以内缓慢起伏：仅在接通电源或电量高于 60% 时生效。"));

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

        // The colour modes need an Intel 3D LUT; on anything else the items are not built at
        // all, so the menu never offers a switch that cannot do anything.
        if (!PixelTransformation.IsAvailable())
            return;

        var mode = HardwareSettings.EyeCareColorMode;
        menu.AddItem(
            L.T("Режим электронной книги", "E-book mode", "电子书模式"),
            () => eyeCare.SetColorMode(
                mode == EyeCareColorMode.Ebook ? EyeCareColorMode.Off : EyeCareColorMode.Ebook),
            @checked: mode == EyeCareColorMode.Ebook,
            tooltip: L.T(
                "Бумажные тона вместо цвета. Заменяет комфортный показ: оба режима используют одну таблицу цветов.",
                "Paper tones instead of colour. Replaces comfort display: both use one colour table.",
                "把画面转成纸质色调。与舒视显示互斥：两者使用同一张颜色表。"));

        menu.AddItem(
            L.T("Комфортный показ", "Comfort display", "舒视显示"),
            () => eyeCare.SetColorMode(
                mode == EyeCareColorMode.Comfort ? EyeCareColorMode.Off : EyeCareColorMode.Comfort),
            @checked: mode == EyeCareColorMode.Comfort,
            tooltip: L.T(
                "Слегка приглушает цвет и смягчает контраст. Заменяет режим электронной книги.",
                "Softens the colour and the contrast a little. Replaces e-book mode.",
                "略微降低饱和度和对比度。与电子书模式互斥。"));

        if (!ColorModeController.IsColorSpaceAvailable())
            return;

        var space = HardwareSettings.EyeCareColorSpace;
        var colorSpace = menu.AddSubMenu(
            L.T("Цветовое пространство", "Colour space", "色彩空间"),
            L.T("Ограничивает матрицу экрана до sRGB или P3 и переключает профиль Windows.",
                "Clamps the panel matrix to sRGB or P3 and switches the Windows profile.",
                "把屏幕色域限制到 sRGB 或 P3，并同步 Windows 色彩配置。"));
        AddSpace(colorSpace, eyeCare, EyeCareColorSpace.Native,
            L.T("Родной", "Native", "原生"), space);
        AddSpace(colorSpace, eyeCare, EyeCareColorSpace.Srgb, "sRGB", space);
        AddSpace(colorSpace, eyeCare, EyeCareColorSpace.P3, "P3", space);
    }

    private static void AddSpace(
        NativePopupMenu menu, EyeCareService eyeCare, EyeCareColorSpace space, string caption,
        EyeCareColorSpace selected)
    {
        var value = space;
        menu.AddItem(
            caption,
            () => eyeCare.SetColorSpace(value),
            @checked: selected == space);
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
