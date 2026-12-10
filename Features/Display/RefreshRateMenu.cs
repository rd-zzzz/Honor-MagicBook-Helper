namespace HonorMagicBookHelper;

internal static class RefreshRateMenu
{
    /// <summary>
    /// Builds the submenu. The list of refresh rates comes from the panel: at 3120x2080
    /// there are two of them, but on another model or at another resolution there may be
    /// more, and the menu items must match what the display supports.
    /// </summary>
    internal static void Build(NativePopupMenu menu, Action onChanged)
    {
        var mode = RefreshRateController.Query();
        IReadOnlyList<uint> rates = mode is { } current
            ? RefreshRateController.AvailableRates(current)
            : Array.Empty<uint>();

        menu.AddItem(
            L.T("Переключать частоту", "Switch refresh rate", "自动切换刷新率"),
            () =>
            {
                HardwareSettings.RefreshRateSwitch = !HardwareSettings.RefreshRateSwitch;
                onChanged();
            },
            @checked: HardwareSettings.RefreshRateSwitch,
            tooltip: mode is { } active
                ? L.T($"Сейчас {active.Width}×{active.Height} при {active.Hertz} Гц.",
                    $"Currently {active.Width}×{active.Height} at {active.Hertz} Hz.",
                    $"当前 {active.Width}×{active.Height}，{active.Hertz} Hz。")
                : L.T("Встроенный экран не найден, частота не переключается.",
                    "Internal display not found, so the refresh rate is left alone.",
                    "未找到内置屏幕，不会自动切换刷新率。"));

        if (rates.Count > 0)
        {
            var batterySub = menu.AddSubMenu(
                L.T("От батареи", "On battery", "电池供电"),
                L.T("Чем ниже частота, тем дольше работает батарея.",
                    "A lower rate saves battery.",
                    "数值越低越省电。"));
            AddRates(batterySub, rates, HardwareSettings.BatteryRefreshRate,
                value => HardwareSettings.BatteryRefreshRate = value, onChanged);

            var acSub = menu.AddSubMenu(
                L.T("От сети", "On AC power", "接通电源"));
            AddRates(acSub, rates, HardwareSettings.AcRefreshRate,
                value => HardwareSettings.AcRefreshRate = value, onChanged);
        }

        menu.AddItem(
            L.T("Не менять в полноэкранном режиме", "Skip in full screen", "全屏时跳过"),
            () => HardwareSettings.SkipRefreshRateInFullScreen = !HardwareSettings.SkipRefreshRateInFullScreen,
            enabled: rates.Count > 0,
            @checked: HardwareSettings.SkipRefreshRateInFullScreen,
            tooltip: L.T("Игры и видео на весь экран сохраняют свою частоту.",
                "Full-screen games and video keep their refresh rate.",
                "全屏游戏或播放视频时保持当前刷新率。"));
    }

    private static void AddRates(
        NativePopupMenu menu, IReadOnlyList<uint> rates, uint selected,
        Action<uint> apply, Action onChanged)
    {
        foreach (var rate in rates)
        {
            var hertz = rate;
            menu.AddItem(
                $"{rate} Hz",
                () =>
                {
                    apply(hertz);
                    onChanged();
                },
                @checked: selected == rate);
        }
    }
}
