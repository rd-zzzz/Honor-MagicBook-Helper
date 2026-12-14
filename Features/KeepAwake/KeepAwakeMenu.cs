namespace HonorMagicBookHelper;

internal static class KeepAwakeMenu
{
    private static readonly (KeepAwakeDuration Duration, string Ru, string En, string Zh)[] Durations =
    [
        (KeepAwakeDuration.Indefinite, "Без ограничения", "Indefinitely", "不限时"),
        (KeepAwakeDuration.Minutes30, "30 минут", "30 minutes", "30 分钟"),
        (KeepAwakeDuration.Minutes60, "1 час", "1 hour", "1 小时"),
        (KeepAwakeDuration.Minutes120, "2 часа", "2 hours", "2 小时")
    ];

    internal static void Build(NativePopupMenu menu, KeepAwakeService service)
    {
        var active = service.IsActive;
        var current = service.ActiveDuration;

        menu.AddItem(
            L.T("Выключено", "Off", "关闭"),
            () => service.Stop("menu"),
            @checked: !active);
        menu.AddSeparator();

        foreach (var (duration, ru, en, zh) in Durations)
        {
            var value = duration;
            menu.AddItem(
                L.T(ru, en, zh),
                () =>
                {
                    HardwareSettings.KeepAwakeDuration = value;
                    service.Start(value);
                },
                @checked: active && current == value);
        }

        menu.AddSeparator();
        menu.AddItem(
            L.T("Выключать при отключении питания", "Stop when unplugged", "拔掉电源时自动关闭"),
            () => HardwareSettings.KeepAwakeStopOnUnplug = !HardwareSettings.KeepAwakeStopOnUnplug,
            @checked: HardwareSettings.KeepAwakeStopOnUnplug);
    }
}
