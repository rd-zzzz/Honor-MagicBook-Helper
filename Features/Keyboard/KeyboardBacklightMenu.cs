namespace HonorMagicBookHelper;

/// <summary>
/// The «Keyboard» tray submenu: backlight level, auto-off timeout, night schedule,
/// F1–F12 mode (when supported), and Windows key lock. Groups are separated by dividers.
/// </summary>
internal static class KeyboardBacklightMenu
{
    private static readonly (KeyboardBacklightLevel Level, string Ru, string En, string Zh)[] Levels =
    [
        (KeyboardBacklightLevel.Off, "Выключена", "Off", "关闭"),
        (KeyboardBacklightLevel.Low, "Слабая", "Weak", "弱"),
        (KeyboardBacklightLevel.High, "Сильная", "Strong", "强")
    ];

    private static readonly (ushort Seconds, string Ru, string En, string Zh)[] Timeouts =
    [
        (0, "Не выключать", "Never", "常亮"),
        (15, "15 секунд", "15 seconds", "15 秒"),
        (30, "30 секунд", "30 seconds", "30 秒"),
        (60, "1 минута", "1 minute", "1 分钟"),
        (300, "5 минут", "5 minutes", "5 分钟")
    ];

    private static readonly (FnLockMode Mode, string Ru, string En, string Zh)[] FnLockModes =
    [
        (FnLockMode.Multimedia, "Клавиши F1–F12", "Press F1–F12", "F1–F12 直接触发"),
        (FnLockMode.FunctionKeys, "Fn + F1–F12", "Press Fn + F1–F12", "Fn + F1–F12 触发")
    ];

    private static readonly (WinKeyLockMode Mode, string Ru, string En, string Zh)[] WinKeyModes =
    [
        (WinKeyLockMode.Normal, "Обычный режим", "Enabled", "正常启用"),
        (WinKeyLockMode.BlockStandalone, "Без одиночного", "Keep combos", "仅禁单按"),
        (WinKeyLockMode.BlockAll, "Отключена", "Block all", "完全禁用")
    ];

    internal static void Build(
        NativePopupMenu menu,
        BacklightScheduleService scheduleService,
        WinKeyLockService winKeyLock,
        Action<string, PanelIcon?> notify)
    {
        AddHeader(menu, "Подсветка", "Backlight", "背光");
        var level = HardwareSettings.KeyboardBacklight;
        foreach (var (value, ru, en, zh) in Levels)
            menu.AddItem(
                L.T(ru, en, zh),
                async () => await ApplyLevelAsync(value, scheduleService),
                @checked: level == value);

        menu.AddSeparator();

        AddHeader(menu, "Таймаут", "Timeout", "熄灭时间");
        var timeout = DeviceState.Read().KeyboardBacklightTimeout ?? HardwareSettings.KeyboardBacklightTimeout;
        foreach (var (seconds, ru, en, zh) in Timeouts)
            menu.AddItem(
                L.T(ru, en, zh),
                async () => await ApplyTimeoutAsync(seconds),
                @checked: timeout == seconds);

        menu.AddSeparator();

        AddHeader(menu, "Расписание", "Schedule", "计划");
        BuildScheduleItems(menu, scheduleService, notify);

        if (FnLockController.IsSupported())
        {
            menu.AddSeparator();
            AddHeader(menu, "Режим F1–F12", "F1–F12 mode", "F1–F12 快捷键模式");
            var fnLock = DeviceState.Read().FnLock;
            foreach (var (mode, ru, en, zh) in FnLockModes)
                menu.AddItem(
                    L.T(ru, en, zh),
                    async () => await ApplyFnLockAsync(mode, notify),
                    @checked: fnLock == mode);
        }

        menu.AddSeparator();
        AddHeader(menu, "Клавиша Windows", "Windows key", "Windows 键");
        var winKeyMode = winKeyLock.Mode;
        foreach (var (mode, ru, en, zh) in WinKeyModes)
            menu.AddItem(
                L.T(ru, en, zh),
                () =>
                {
                    if (!winKeyLock.TrySetMode(mode, showNotification: true, out var error))
                        notify(error ?? L.T("Не удалось изменить режим клавиши Windows", "Could not change Windows key mode", "无法更改 Windows 键状态"), null);
                },
                @checked: winKeyMode == mode);
    }

    private static void AddHeader(NativePopupMenu menu, string russian, string english, string chinese)
        => menu.AddItem(L.T(russian, english, chinese), null, enabled: false);

    private static void BuildScheduleItems(
        NativePopupMenu menu,
        BacklightScheduleService scheduleService,
        Action<string, PanelIcon?> notify)
    {
        menu.AddItem(
            L.T("Включено", "Enabled", "启用"),
            async () =>
            {
                var target = !HardwareSettings.BacklightScheduleEnabled;
                var (outcome, error) = await scheduleService.SetEnabledInlineAsync(target);
                if (outcome != HardwareApplyOutcome.Applied)
                    notify(BacklightScheduleService.FormatMenuOutcome(outcome, error), null);
            },
            @checked: HardwareSettings.BacklightScheduleEnabled);

        BuildHourSubMenu(
            menu.AddSubMenu(L.T("Включать в", "Turn on at", "开启时间")),
            HardwareSettings.BacklightOnHour,
            () => HardwareSettings.BacklightOnHour,
            hour => HardwareSettings.BacklightOnHour = hour,
            scheduleService,
            notify);
        BuildHourSubMenu(
            menu.AddSubMenu(L.T("Выключать в", "Turn off at", "关闭时间")),
            HardwareSettings.BacklightOffHour,
            () => HardwareSettings.BacklightOffHour,
            hour => HardwareSettings.BacklightOffHour = hour,
            scheduleService,
            notify);

        var levelSub = menu.AddSubMenu(L.T("Уровень по расписанию", "Scheduled level", "计划亮度"));
        var scheduleLevel = HardwareSettings.BacklightScheduleLevel;
        foreach (var (value, ru, en, zh) in Levels)
        {
            levelSub.AddItem(
                L.T(ru, en, zh),
                async () =>
                {
                    var previous = HardwareSettings.BacklightScheduleLevel;
                    HardwareSettings.BacklightScheduleLevel = value;
                    var (outcome, error) = await scheduleService.ApplySettingsInlineAsync();
                    if (outcome != HardwareApplyOutcome.Applied)
                    {
                        HardwareSettings.BacklightScheduleLevel = previous;
                        scheduleService.RestoreScheduleTimer();
                        notify(BacklightScheduleService.FormatMenuOutcome(outcome, error), null);
                    }
                },
                @checked: scheduleLevel == value);
        }
    }

    private static void BuildHourSubMenu(
        NativePopupMenu menu,
        int current,
        Func<int> read,
        Action<int> save,
        BacklightScheduleService scheduleService,
        Action<string, PanelIcon?> notify)
    {
        for (var hour = 0; hour < 24; hour++)
        {
            var value = hour;
            menu.AddItem(
                $"{hour:00}:00",
                async () =>
                {
                    var previous = read();
                    save(value);
                    var (outcome, error) = await scheduleService.ApplySettingsInlineAsync();
                    if (outcome != HardwareApplyOutcome.Applied)
                    {
                        save(previous);
                        scheduleService.RestoreScheduleTimer();
                        notify(BacklightScheduleService.FormatMenuOutcome(outcome, error), null);
                    }
                },
                @checked: hour == current);
        }
    }

    private static Task ApplyLevelAsync(
        KeyboardBacklightLevel level, BacklightScheduleService scheduleService)
        => HardwareCommand.ApplyAsync(
            () => PrivilegedHardware.TryRunBacklightTaskAsync(level),
            "--set-keyboard-backlight",
            level.ToString(),
            L.T("Не удалось изменить подсветку клавиатуры.",
                "Could not change the keyboard backlight.",
                "无法更改键盘背光。"),
            () =>
            {
                HardwareSettings.KeyboardBacklight = level;
                HardwareSettings.PreferredKeyboardBacklight = level;
                scheduleService.SetManualOverride();
            });

    private static Task ApplyTimeoutAsync(ushort seconds)
        => HardwareCommand.ApplyAsync(
            () => PrivilegedHardware.TryRunBacklightTimeoutTaskAsync(seconds),
            "--set-keyboard-backlight-timeout",
            seconds.ToString(),
            L.T("Не удалось изменить таймаут подсветки клавиатуры.",
                "Could not change the keyboard backlight timeout.",
                "无法修改键盘背光熄灭时间。"),
            () => HardwareSettings.KeyboardBacklightTimeout = seconds);

    private static Task ApplyFnLockAsync(FnLockMode mode, Action<string, PanelIcon?> notify)
        => HardwareCommand.ApplyAsync(
            () => PrivilegedHardware.TryRunFnLockTaskAsync(mode),
            "--set-fn-lock",
            mode.ToString(),
            L.T("Не удалось переключить режим клавиш F1–F12.",
                "Could not switch the F1–F12 hotkey mode.",
                "无法切换 F1–F12 快捷键模式。"),
            () =>
            {
                HardwareSettings.FnLock = mode;
                HardwareSettings.PreferredFnLock = mode;
                notify(FnLockController.NotificationText(mode), PanelIcon.FnLock);
            });
}
