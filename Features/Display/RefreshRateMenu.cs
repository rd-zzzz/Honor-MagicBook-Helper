namespace HonorMagicBookHelper;

internal static class RefreshRateMenu
{
    /// <summary>
    /// Builds the submenu. All supported progressive rates come from the built-in panel:
    /// whether the screen has two rates (60/120 Hz) or more (48/60/90/120/144/165/240 Hz),
    /// the menu mirrors what the panel reports.
    /// </summary>
    internal static void Build(NativePopupMenu menu, Action onChanged, Action<uint> applyManual)
    {
        var mode = RefreshRateController.Query();
        IReadOnlyList<uint> rates = mode is { } current
            ? RefreshRateController.AvailableRates(current)
            : Array.Empty<uint>();
        var singleDisplay = RefreshRateController.IsSingleDisplay();

        if (mode is { } live && rates.Count > 1)
        {
            var nowSub = menu.AddSubMenu(
                L.T("Текущая частота", "Current rate", "当前刷新率"),
                L.T("Переключает встроенный экран прямо сейчас, в том числе при подключении внешнего.",
                    "Switches the internal display now, including when an external display is connected.",
                    "立即切换内置屏幕刷新率，连接外接显示器时也可手动调整。"));
            AddRates(nowSub, rates, live.Hertz, applyManual, null);
        }

        menu.AddItem(
            L.T("Переключать частоту", "Switch refresh rate", "随电源自动切换"),
            () =>
            {
                HardwareSettings.RefreshRateSwitch = !HardwareSettings.RefreshRateSwitch;
                onChanged();
            },
            @checked: HardwareSettings.RefreshRateSwitch,
            tooltip: mode is { } active
                ? singleDisplay
                    ? L.T($"Сейчас {active.Width}×{active.Height} при {active.Hertz} Гц.",
                        $"Currently {active.Width}×{active.Height} at {active.Hertz} Hz.",
                        $"当前 {active.Width}×{active.Height}，{active.Hertz} Hz。")
                    : L.T($"Встроенный экран: {active.Hertz} Гц; автопереключение приостановлено при нескольких экранах.",
                        $"Internal display: {active.Hertz} Hz; automatic switching pauses while multiple displays are active.",
                        $"内置屏幕：{active.Hertz} Hz；多屏连接时暂停随电源自动切换。")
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
            AddRates(batterySub, rates, HardwareSettings.ResolveBatteryRefreshRate(rates),
                value => HardwareSettings.BatteryRefreshRate = value, onChanged);

            var acSub = menu.AddSubMenu(
                L.T("От сети", "On AC power", "接通电源"));
            AddRates(acSub, rates, HardwareSettings.ResolveAcRefreshRate(rates),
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
        Action<uint> apply, Action? onChanged)
    {
        foreach (var rate in rates)
        {
            var hertz = rate;
            menu.AddItem(
                $"{rate} Hz",
                () =>
                {
                    apply(hertz);
                    onChanged?.Invoke();
                },
                @checked: selected == rate);
        }
    }
}
