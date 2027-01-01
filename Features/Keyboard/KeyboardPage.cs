namespace HonorMagicBookHelper;

/// <summary>
/// Keyboard: backlight level, auto-off timeout and schedule.
///
/// Schedule times are set in whole hours only (<see cref="HourStepper"/> 0–23).
/// Two integers are stored, and the scheduler fires on the hour boundary:
/// a picker with minutes would allow setting 18:30, which would silently
/// fire at 18:00 - an error the user would not see.
/// </summary>
internal sealed class KeyboardPage : ControlPanelPage
{
    private readonly BacklightScheduleService _schedule;
    private readonly Card _backlightCard;
    private readonly List<Control> _levelControls = [];
    private readonly List<Control> _timeoutControls = [];
    private readonly Control _timeoutRule;
    private readonly WinKeyLockService _winKeyLock;
    private readonly List<(KeyboardBacklightLevel Level, RadioButton Button)> _levelButtons = [];
    private readonly List<(ushort Seconds, RadioButton Button)> _timeoutButtons = [];
    private readonly List<(KeyboardBacklightLevel Level, RadioButton Button)> _scheduleLevelButtons = [];
    // Not readonly: the schedule blocks are built by separate methods after
    // the header. The field is assigned a value exactly once in the page's lifetime.
    private CheckBox _scheduleEnabled = null!;
    private Control _scheduleRule = null!;
    private HourStepper _onHour = null!;
    private HourStepper _offHour = null!;
    private TableLayoutPanel _scheduleTimes = null!;
    private Label _backlightTitleStatus = null!;
    private Label _levelStatus = null!;
    private Label _timeoutStatus = null!;
    private Label _scheduleStatus = null!;
    private Card? _fnLockSection;
    private readonly List<(FnLockMode Mode, RadioButton Button)> _fnLockButtons = [];
    private Label? _fnLockStatus;
    private Card _winKeySection = null!;
    private readonly List<(WinKeyLockMode Mode, RadioButton Button)> _winKeyButtons = [];
    private CheckBox _winKeyShortcut = null!;
    private Label _winKeyStatus = null!;
    private Card _hotkeySection = null!;
    private Label _hotkeyStatus = null!;
    private Label _panelKeyNote = null!;
    private Label _hotkeysDisabledNote = null!;
    private readonly List<(HotkeyKey Key, FlatPickerButton Button)> _hotkeyButtons = [];
    private bool _updating;
    private bool _busy;
    // A schedule change that arrived while another hardware command was in flight.
    // The registry already holds the new values; only the notification to the
    // schedule service would be lost, and with it the timer.
    private bool _scheduleApplyPending;
    private bool? _pendingScheduleToggleTarget;

    internal KeyboardPage(ControlPanelForm owner) : base(owner)
    {
        _schedule = owner.BacklightSchedule;
        _winKeyLock = owner.WinKeyLock;

        BuildHeader(
            L.T("Клавиатура", "Keyboard", "键盘"));

        // One card with three groups instead of three cards: the page is the tallest
        // of the panel, and every extra card costs a border, a padding and a title row.
        var card = _backlightCard = CreateCard();
        BuildLevelSection(card);
        _timeoutRule = CreateRule();
        card.Controls.Add(_timeoutRule);
        var firstTimeout = card.Controls.Count;
        BuildTimeoutSection(card);
        _timeoutControls.AddRange(card.Controls.Cast<Control>().Skip(firstTimeout).Where(c => c != _timeoutStatus));
        var firstSchedule = card.Controls.Count;
        card.Controls.Add(CreateRule());
        BuildScheduleSection(card);
        _levelControls.AddRange(card.Controls.Cast<Control>().Skip(firstSchedule).TakeWhile(c => c != _scheduleRule));
        RefreshBacklightVisibility(DeviceState.Read().Controls, HardwareSettings.BacklightScheduleEnabled);

        if (FnLockController.IsSupported())
            BuildFnLockSection(insertBeforeHotkeys: false);

        // Function key mappings sit directly below F1–F12 mode so all top-row key settings
        // stay together; Windows key lock sits at the bottom.
        BuildHotkeySection();
        BuildWinKeySection();
    }

    private void BuildFnLockSection(bool insertBeforeHotkeys)
    {
        var section = CreateSection(
            L.T("Режим клавиш F1–F12", "F1–F12 hotkey mode", "F1–F12 快捷键模式"),
            L.T("Выбирает способ вызова быстрых действий. Подсветка клавиши Fn работает как удержание Fn.",
                "Chooses how to trigger top-row shortcuts. Lit Fn key acts as holding Fn.",
                "选择亮度与音量等快捷功能的触发方式，点亮 Fn 白灯等效于按住 Fn 键。"),
            PanelIcon.FnLock);
        _fnLockSection = section;

        var choices = new List<RadioButton>();
        foreach (var (mode, ru, en, zh, ruSub, enSub, zhSub) in new[]
                 {
                     (FnLockMode.Multimedia,
                         "Клавиши F1–F12", "Press F1–F12", "F1–F12 直接触发",
                         "С лампочкой Fn станут обычными", "Standard F1–F12 when Fn is lit", "Fn 灯亮时转为标准 F1–F12"),
                     (FnLockMode.FunctionKeys,
                         "Fn + F1–F12", "Press Fn + F1–F12", "Fn + F1–F12 触发",
                         "С лампочкой Fn включат хоткеи", "Hotkeys directly when Fn is lit", "Fn 灯亮时直接触发快捷键")
                 })
        {
            var button = CreateChoice(L.T(ru, en, zh), subText: L.T(ruSub, enSub, zhSub));
            button.CheckedChanged += (_, _) =>
            {
                if (!_updating && button.Checked)
                    _ = ApplyFnLockAsync(mode);
            };
            _fnLockButtons.Add((mode, button));
            choices.Add(button);
        }
        section.Controls.Add(CreateChoiceGroup(choices, Metrics.RowHeightWithSub));

        _fnLockStatus = CreateStatusLabel();
        section.Controls.Add(_fnLockStatus);

        if (insertBeforeHotkeys)
            PlaceBefore(section, _hotkeySection);
    }

    private void BuildWinKeySection()
    {
        var section = CreateSection(
            L.T("Клавиша Windows", "Windows key", "Windows 键"),
            null,
            PanelIcon.WinKey);
        _winKeySection = section;

        var choices = new List<RadioButton>();
        foreach (var (mode, tone, ru, en, zh) in new[]
                 {
                     (WinKeyLockMode.Normal, Tone.Accent, "Обычный", "Enabled", "正常启用"),
                     (WinKeyLockMode.BlockStandalone, Tone.Accent, "Без одиночного", "Keep combos", "仅禁单按"),
                     (WinKeyLockMode.BlockAll, Tone.Accent, "Отключена", "Block all", "完全禁用")
                 })
        {
            var button = CreateChoice(L.T(ru, en, zh), tone);
            button.CheckedChanged += (_, _) =>
            {
                if (!_updating && button.Checked)
                    ApplyWinKeyMode(mode);
            };
            _winKeyButtons.Add((mode, button));
            choices.Add(button);
        }
        section.Controls.Add(CreateChoiceGroup(choices));

        section.Controls.Add(CreateRule());
        _winKeyShortcut = CreateSwitch(
            L.T("Переключать по Ctrl + Win", "Toggle with Ctrl + Win", "用 Ctrl + Win 切换"));
        _winKeyShortcut.CheckedChanged += (_, _) =>
        {
            if (!_updating)
                ApplyWinKeyShortcut(_winKeyShortcut.Checked);
        };
        section.Controls.Add(_winKeyShortcut);

        _winKeyStatus = CreateStatusLabel();
        section.Controls.Add(_winKeyStatus);
    }

    private void BuildLevelSection(Card card)
    {
        AddSectionHeader(card,
            L.T("Подсветка", "Backlight", "背光"), null, out _backlightTitleStatus, PanelIcon.Backlight);
        var choices = new List<RadioButton>();
        foreach (var (level, icon, ru, en, zh) in new[]
                 {
                     (KeyboardBacklightLevel.Off, PanelIcon.BacklightOff, "Выключена", "Off", "关闭"),
                     (KeyboardBacklightLevel.Low, PanelIcon.BacklightLow, "Слабая", "Weak", "弱"),
                     (KeyboardBacklightLevel.High, PanelIcon.BacklightHigh, "Сильная", "Strong", "强")
                 })
        {
            var button = CreateChoice(L.T(ru, en, zh), TintFor(level), null, icon);
            button.CheckedChanged += (_, _) =>
            {
                if (!_updating && button.Checked)
                    _ = ApplyLevelAsync(level);
            };
            _levelButtons.Add((level, button));
            choices.Add(button);
        }
        var levels = CreateChoiceGroup(choices);
        card.Controls.Add(levels);
        _levelControls.Add(levels);

        _levelStatus = CreateStatusLabel();
        card.Controls.Add(_levelStatus);
    }

    private void BuildTimeoutSection(Card card)
    {
        card.Controls.Add(CreateGroupCaption(L.T("Отключать через", "Turn off after", "熄灭时间")));
        var choices = new List<RadioButton>();
        foreach (var seconds in new ushort[] { 0, 15, 30, 60, 300 })
        {
            var value = seconds;
            var button = CreateChoice(TimeoutName(value));
            button.CheckedChanged += (_, _) =>
            {
                if (!_updating && button.Checked)
                    _ = ApplyTimeoutAsync(value);
            };
            _timeoutButtons.Add((value, button));
            choices.Add(button);
        }
        card.Controls.Add(CreateChoiceGroup(choices));

        _timeoutStatus = CreateStatusLabel();
        card.Controls.Add(_timeoutStatus);
    }

    private void BuildScheduleSection(Card card)
    {
        card.Controls.Add(CreateGroupCaption(L.T("Расписание", "Schedule", "定时")));
        card.Controls.Add(CreateDescription(
            L.T("Включает и выключает подсветку по часам. Одинаковые часы означают весь день, ручная настройка приостанавливает расписание до следующего переключения.",
                "Turns the backlight on and off on the hour. Equal hours mean all day. A manual change pauses the schedule until the next switch.",
                "到整点自动开关背光。起止相同即全天，手动调节后暂停到下次切换。")));

        _scheduleEnabled = CreateSwitch(
            L.T("Включить расписание", "Enable schedule", "启用定时"));
        _scheduleEnabled.CheckedChanged += (_, _) =>
        {
            if (_updating)
                return;
            // BacklightScheduleEnabled is written (and rolled back on failure) inside _applyLock by SetEnabledInlineAsync.
            SetScheduleEditingEnabled(_scheduleEnabled.Checked);
            _ = ApplyScheduleAsync(_scheduleEnabled.Checked);
        };
        card.Controls.Add(_scheduleEnabled);
        _scheduleRule = CreateSwitchRule();
        card.Controls.Add(_scheduleRule);

        _scheduleTimes = CreateScheduleTimeRow(out _onHour, out _offHour);

        _onHour.ValueChanged += (_, _) =>
        {
            if (_updating)
                return;
            if (_busy)
            {
                RestoreScheduleParameterSelection();
                return;
            }
            var requested = _onHour.Value;
            _ = ApplyScheduleAsync(change: () => _schedule.ChangeParameterAsync(
                () => HardwareSettings.BacklightOnHour, value => HardwareSettings.BacklightOnHour = value, requested));
        };
        _offHour.ValueChanged += (_, _) =>
        {
            if (_updating)
                return;
            if (_busy)
            {
                RestoreScheduleParameterSelection();
                return;
            }
            var requested = _offHour.Value;
            _ = ApplyScheduleAsync(change: () => _schedule.ChangeParameterAsync(
                () => HardwareSettings.BacklightOffHour, value => HardwareSettings.BacklightOffHour = value, requested));
        };

        var levelChoices = new List<RadioButton>();
        foreach (var (level, icon, ru, en, zh) in new[]
                 {
                     (KeyboardBacklightLevel.Off, PanelIcon.BacklightOff, "Выкл", "Off", "关闭"),
                     (KeyboardBacklightLevel.Low, PanelIcon.BacklightLow, "Слабая", "Weak", "弱"),
                     (KeyboardBacklightLevel.High, PanelIcon.BacklightHigh, "Сильная", "Strong", "强")
                 })
        {
            var button = CreateChoice(L.T(ru, en, zh), icon: icon);
            button.CheckedChanged += (_, _) =>
            {
                if (_updating || !button.Checked)
                    return;
                if (_busy)
                {
                    RestoreScheduleParameterSelection();
                    return;
                }
                var requested = level;
                _ = ApplyScheduleAsync(change: () => _schedule.ChangeParameterAsync(
                    () => HardwareSettings.BacklightScheduleLevel, value => HardwareSettings.BacklightScheduleLevel = value, requested));
            };
            _scheduleLevelButtons.Add((level, button));
            levelChoices.Add(button);
        }
        // In the same grid as the times, so that the options start where the first stepper
        // starts instead of a caption column away from it.
        AddScheduleChoiceRow(_scheduleTimes, L.T("Уровень", "Level", "排程档位"), levelChoices);
        card.Controls.Add(_scheduleTimes);

        _scheduleStatus = CreateStatusLabel();
        card.Controls.Add(_scheduleStatus);
    }

    /// <summary>
    /// The function keys whose action the application performs itself.
    ///
    /// The firmware keys - brightness, volume, the backlight, the touchpad - are absent on
    /// purpose: the embedded controller changes those values before any software is told
    /// about the press, so another action cannot be assigned to them.
    /// </summary>
    private void BuildHotkeySection()
    {
        _hotkeyStatus = CreateStatusLabel();
        var resetText = L.T("Сбросить", "Reset to defaults", "恢复默认");
        var reset = CreateActionButton(resetText, ActionButtonWidth(resetText));
        reset.Click += (_, _) =>
        {
            HotkeyBindings.ResetAll();
            RefreshHotkeyButtons();
            SetApplied(_hotkeyStatus);
        };

        var section = CreateSectionWithAction(
            L.T("Функциональные клавиши", "Function keys", "功能键"),
            null,
            reset,
            PanelIcon.Keyboard,
            bottomMargin: Owner.Scale(Metrics.Space6));
        _hotkeySection = section;

        // The key name keeps a column of its own and the picker fills the rest. The action
        // is read right after the key name and the chevron sits at the far right: the value
        // used to be centred in a button as wide as the card, which put it about 140 points
        // away from the key it belongs to. The rows are separated by a gap, otherwise six
        // pickers read as one block.
        var rowHeight = Owner.Scale(Metrics.RowHeight);
        var gap = Owner.Scale(Metrics.Space4);
        var rows = HotkeyBindings.Keys.Length;
        var table = new TableLayoutPanel
        {
            ColumnCount = 2,
            RowCount = rows,
            AutoSize = false,
            Height = (rowHeight + gap) * rows - gap,
            BackColor = AppTheme.Card,
            Margin = new Padding(0, 0, 0, 0),
            Padding = Padding.Empty
        };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Owner.Scale(Metrics.HotkeyCaptionWidth)));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

        var row = 0;
        foreach (var key in HotkeyBindings.Keys)
        {
            var last = row == rows - 1;
            // The key name carries the same bottom margin as the picker, so that both are
            // centred in the same strip and the two texts stay on one line.
            var margin = new Padding(0, 0, 0, last ? 0 : gap);
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, rowHeight + margin.Bottom));

            table.Controls.Add(new Label
            {
                Text = HotkeyKeyName(key),
                Font = AppTheme.BaseFont,
                ForeColor = AppTheme.Muted,
                AutoSize = false,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = margin
            }, 0, row);

            var button = new FlatPickerButton
            {
                Text = HotkeyActionName(HotkeyBindings.Resolve(key))
            };
            button.Dock = DockStyle.Fill;
            button.Margin = margin;
            button.Click += (_, _) => OpenHotkeyMenu(key, button);
            _hotkeyButtons.Add((key, button));
            table.Controls.Add(button, 1, row);
            row++;
        }

        section.Controls.Add(table);

        // Shown only once no key opens the panel: that is when someone wonders how to get it back.
        _panelKeyNote = CreateDescription(L.T(
            "Панель по-прежнему открывается из меню в трее.",
            "The panel still opens from the tray menu.",
            "面板仍可从托盘菜单打开。"));
        section.Controls.Add(_panelKeyNote);
        UpdatePanelKeyNote();

        _hotkeysDisabledNote = CreateDescription(L.T(
            "Обработка горячих клавиш отключена на странице служб HONOR.",
            "Hardware shortcut handling is turned off on the HONOR services page.",
            "已在荣耀服务页关闭硬件快捷键响应。"));
        section.Controls.Add(_hotkeysDisabledNote);
        UpdateHotkeysDisabledNote();

        section.Controls.Add(_hotkeyStatus);
    }

    /// <summary>
    /// The action list of one key. The menu is the tray menu's own control, so it follows the
    /// dark theme; the system menu would draw a light popup next to the card.
    /// </summary>
    private void OpenHotkeyMenu(HotkeyKey key, FlatPickerButton button)
    {
        using var menu = new NativePopupMenu();
        var current = HotkeyBindings.Resolve(key);
        var first = true;
        foreach (var group in HotkeyBindings.ActionGroups)
        {
            var available = group.Where(IsActionAvailable).ToArray();
            if (available.Length == 0)
                continue;
            if (!first)
                menu.AddSeparator();
            first = false;

            foreach (var action in available)
            {
                var chosen = action;
                menu.AddItem(
                    HotkeyActionName(chosen),
                    () => AssignHotkey(key, chosen, button),
                    @checked: current == chosen);
            }
        }

        var commandId = menu.Show(Owner.Handle);
        menu.GetCallback(commandId)?.Invoke();
    }

    private static bool IsActionAvailable(HotkeyAction action) => action switch
    {
        HotkeyAction.Touchscreen => TouchscreenController.IsSupported(),
        HotkeyAction.BacklightCycle => DeviceState.Read().Controls.ShowLevel,
        _ => true
    };

    private void AssignHotkey(HotkeyKey key, HotkeyAction action, FlatPickerButton button)
    {
        HotkeyBindings.Assign(key, action);
        button.Text = HotkeyActionName(action);
        UpdatePanelKeyNote();
        SetApplied(_hotkeyStatus);
    }

    private void RefreshHotkeyButtons()
    {
        foreach (var (key, button) in _hotkeyButtons)
            button.Text = HotkeyActionName(HotkeyBindings.Resolve(key));
        UpdatePanelKeyNote();
    }

    private void UpdatePanelKeyNote()
        => _panelKeyNote.Visible = !HotkeyBindings.Keys.Any(
            key => HotkeyBindings.Resolve(key) == HotkeyAction.ControlPanel);

    private void UpdateHotkeysDisabledNote()
        => _hotkeysDisabledNote.Visible = !HardwareSettings.FunctionHotkeysEnabled;

    private static string HotkeyKeyName(HotkeyKey key) => key switch
    {
        HotkeyKey.FnR => "Fn+R",
        HotkeyKey.Yoyo => "YOYO",
        _ => key.ToString()
    };

    private static string HotkeyActionName(HotkeyAction action) => action switch
    {
        HotkeyAction.MicMute => L.T("Микрофон", "Microphone", "麦克风静音"),
        HotkeyAction.Camera => L.T("Камера", "Camera", "摄像头"),
        HotkeyAction.Screenshot => L.T("Снимок экрана", "Screenshot", "截图"),
        HotkeyAction.ControlPanel => L.T("Панель управления", "Control panel", "控制面板"),
        HotkeyAction.RefreshRate => L.T("Частота обновления", "Refresh rate", "刷新率"),
        HotkeyAction.PerformanceMode => L.T("Производительный режим", "Performance mode", "高性能模式"),
        HotkeyAction.EyeCare => L.T("Защита зрения", "Eye comfort", "护眼模式"),
        HotkeyAction.BrightnessUp => L.T("Ярче", "Brightness up", "亮度 +"),
        HotkeyAction.BrightnessDown => L.T("Темнее", "Brightness down", "亮度 −"),
        HotkeyAction.BacklightCycle => L.T("Подсветка клавиатуры", "Keyboard backlight", "键盘背光"),
        HotkeyAction.Touchscreen => L.T("Сенсорный экран", "Touchscreen", "触摸屏"),
        HotkeyAction.VolumeUp => L.T("Громче", "Volume up", "音量 +"),
        HotkeyAction.VolumeDown => L.T("Тише", "Volume down", "音量 −"),
        HotkeyAction.VolumeMute => L.T("Выключить звук", "Mute", "静音"),
        HotkeyAction.PlayPause => L.T("Пауза", "Play/pause", "播放 / 暂停"),
        HotkeyAction.NextTrack => L.T("Следующий трек", "Next track", "下一曲"),
        HotkeyAction.PreviousTrack => L.T("Предыдущий трек", "Previous track", "上一曲"),
        HotkeyAction.LockScreen => L.T("Блокировка", "Lock", "锁屏"),
        HotkeyAction.ScreenOff => L.T("Погасить экран", "Screen off", "关闭屏幕"),
        HotkeyAction.Calculator => L.T("Калькулятор", "Calculator", "计算器"),
        HotkeyAction.SystemTheme => L.T("Тёмная тема Windows", "Windows dark mode", "Windows 深色模式"),
        HotkeyAction.KeepAwake => L.T("Не усыплять", "Keep awake", "保持亮屏"),
        HotkeyAction.WinKeyLock => L.T("Блокировка клавиши Windows", "Windows key lock", "禁用 Windows 键"),
        _ => L.T("Ничего", "Nothing", "无动作")
    };

    /// <summary>
    /// Tone of the selected level: grey when the backlight is off, and a
    /// brighter tone the stronger it is. The fill stays neutral in every case.
    /// </summary>
    private static Tone TintFor(KeyboardBacklightLevel level) => level switch
    {
        KeyboardBacklightLevel.Off => Tone.Muted,
        KeyboardBacklightLevel.Low => Tone.Info,
        _ => Tone.Accent
    };

    internal override void RefreshState()
    {
        if (IsDisposed)
            return;
        if (_busy)
        {
            _refreshPending = true;
            return;
        }

        var state = DeviceState.Read();
        _updating = true;

        foreach (var (level, button) in _levelButtons)
            button.Checked = state.Backlight == level;

        var timeout = DisplayedTimeout(state);
        foreach (var (seconds, button) in _timeoutButtons)
            button.Checked = seconds == timeout;
        var scheduleEnabled = HardwareSettings.BacklightScheduleEnabled;
        RefreshBacklightVisibility(state.Controls, scheduleEnabled);
        _backlightTitleStatus.Text = state.Controls.ShowLevel ? BacklightName(state.Backlight) : "";

        _scheduleEnabled.Checked = scheduleEnabled;
        _onHour.Value = HardwareSettings.BacklightOnHour;
        _offHour.Value = HardwareSettings.BacklightOffHour;
        foreach (var (level, button) in _scheduleLevelButtons)
            button.Checked = HardwareSettings.BacklightScheduleLevel == level;

        if (_fnLockSection is null && FnLockController.IsSupported())
            BuildFnLockSection(insertBeforeHotkeys: true);

        foreach (var (mode, button) in _fnLockButtons)
            button.Checked = state.FnLock == mode;

        foreach (var (mode, button) in _winKeyButtons)
            button.Checked = _winKeyLock.Mode == mode;
        _winKeyShortcut.Checked = _winKeyLock.ToggleShortcutEnabled;

        RefreshHotkeyButtons();
        UpdateHotkeysDisabledNote();

        _updating = false;
    }

    private void RefreshBacklightVisibility(CoreControlVisibility controls, bool scheduleEnabled)
    {
        foreach (var control in _levelControls)
            control.Visible = controls.ShowLevel;
        foreach (var control in _timeoutControls)
            control.Visible = controls.ShowTimeout;
        _timeoutRule.Visible = controls.ShowLevel && controls.ShowTimeout;
        if (!controls.ShowLevel)
        {
            SetStatus(_levelStatus, null);
            SetStatus(_scheduleStatus, null);
        }
        SetScheduleEditingEnabled(controls.ShowLevel && scheduleEnabled);
        if (!controls.ShowTimeout)
            SetStatus(_timeoutStatus, null);
        _backlightCard.Visible = controls.ShowLevel || controls.ShowTimeout;
    }

    private void SetScheduleEditingEnabled(bool enabled)
    {
        // Hide schedule parameters immediately when disabled so inactive steppers do not
        // hold blank vertical space; call Arrange explicitly because VisibleChanged does not
        // fire while the parent page is hidden.
        _scheduleRule.Visible = enabled;
        _scheduleTimes.Visible = enabled;
        (_scheduleTimes.Parent as Card)?.Arrange();
    }

    // Parameter handlers revert their controls instead of writing while a switch apply is in
    // flight, so a rolled-back enable/disable never leaves a queued parameter write behind.
    private void RestoreScheduleParameterSelection()
    {
        _updating = true;
        try
        {
            _onHour.Value = HardwareSettings.BacklightOnHour;
            _offHour.Value = HardwareSettings.BacklightOffHour;
            foreach (var (level, button) in _scheduleLevelButtons)
                button.Checked = HardwareSettings.BacklightScheduleLevel == level;
        }
        finally
        {
            _updating = false;
        }
    }

    private async Task ApplyLevelAsync(KeyboardBacklightLevel level)
    {
        if (_busy)
        {
            RestoreLevelSelection(DeviceState.Read().Backlight);
            return;
        }

        var previous = DeviceState.Read().Backlight;
        _busy = true;
        SetBusy(_levelStatus, L.T("Применяется…", "Applying…", "正在应用…"));
        var (outcome, error) = await KeyboardApplyService.ApplyBacklightLevelAsync(level, _schedule);
        FinishBusy();
        if (IsDisposed)
            return;

        if (outcome == HardwareApplyOutcome.Applied)
        {
            SetApplied(_levelStatus);
            Owner.RefreshOverview();
            RefreshState();
            return;
        }

        SetStatus(_levelStatus, DescribeOutcome(outcome, error),
            outcome == HardwareApplyOutcome.Declined ? null : AppTheme.Danger);
        RestoreLevelSelection(previous);
    }

    private async Task ApplyTimeoutAsync(ushort seconds)
    {
        if (_busy)
        {
            RestoreTimeoutSelection(DisplayedTimeout(DeviceState.Read()));
            return;
        }

        var previous = DisplayedTimeout(DeviceState.Read());
        _busy = true;
        SetBusy(_timeoutStatus, L.T("Применяется…", "Applying…", "正在应用…"));
        var (outcome, error) = await HardwareCommand.ApplyInlineAsync(
            () => PrivilegedHardware.TryRunBacklightTimeoutTaskAsync(seconds),
            "--set-keyboard-backlight-timeout",
            seconds.ToString());

        if (outcome == HardwareApplyOutcome.Applied)
            HardwareSettings.KeyboardBacklightTimeout = seconds;

        FinishBusy();
        if (IsDisposed)
            return;

        if (outcome == HardwareApplyOutcome.Applied)
        {
            SetApplied(_timeoutStatus);
            Owner.RefreshOverview();
            return;
        }

        SetStatus(_timeoutStatus, DescribeOutcome(outcome, error),
            outcome == HardwareApplyOutcome.Declined ? null : AppTheme.Danger);
        RestoreTimeoutSelection(previous);
    }

    private void RestoreLevelSelection(KeyboardBacklightLevel? previous)
    {
        _updating = true;
        foreach (var (value, button) in _levelButtons)
            button.Checked = previous == value;
        _updating = false;
    }

    internal static ushort DisplayedTimeout(DeviceState state)
        => state.KeyboardBacklightTimeout ?? HardwareSettings.KeyboardBacklightTimeout;

    private void RestoreTimeoutSelection(ushort previous)
    {
        _updating = true;
        foreach (var (value, button) in _timeoutButtons)
            button.Checked = value == previous;
        _updating = false;
    }

    private async Task ApplyFnLockAsync(FnLockMode mode)
    {
        if (_busy)
        {
            RestoreFnLockSelection(DeviceState.Read().FnLock);
            return;
        }

        var previous = DeviceState.Read().FnLock;
        _busy = true;
        SetBusy(_fnLockStatus!, L.T("Применяется…", "Applying…", "正在应用…"));
        var (outcome, error) = await KeyboardApplyService.ApplyFnLockAsync(
            mode, m => Owner.Notify(FnLockController.NotificationText(m), PanelIcon.FnLock));
        FinishBusy();
        if (IsDisposed)
            return;

        if (outcome == HardwareApplyOutcome.Applied)
        {
            SetApplied(_fnLockStatus!);
            RefreshState();
            return;
        }

        SetStatus(_fnLockStatus!, DescribeOutcome(outcome, error),
            outcome == HardwareApplyOutcome.Declined ? null : AppTheme.Danger);
        RestoreFnLockSelection(previous);
    }

    private void RestoreFnLockSelection(FnLockMode? previous)
    {
        _updating = true;
        foreach (var (mode, button) in _fnLockButtons)
            button.Checked = mode == previous;
        _updating = false;
    }

    private void ApplyWinKeyMode(WinKeyLockMode mode)
    {
        if (_winKeyLock.TrySetMode(mode, showNotification: true, out var error))
        {
            SetApplied(_winKeyStatus);
            return;
        }

        SetStatus(_winKeyStatus,
            L.T("Не удалось включить перехват клавиши Windows",
                "Could not enable Windows key hook",
                "无法启用 Windows 键拦截") + (string.IsNullOrEmpty(error) ? "" : $": {error}"),
            AppTheme.Danger);
        RefreshState();
    }

    private void ApplyWinKeyShortcut(bool enabled)
    {
        if (_winKeyLock.TrySetToggleShortcutEnabled(enabled, out var error))
        {
            SetApplied(_winKeyStatus);
            return;
        }

        SetStatus(_winKeyStatus,
            L.T("Не удалось включить перехват клавиши Windows",
                "Could not enable Windows key hook",
                "无法启用 Windows 键拦截") + (string.IsNullOrEmpty(error) ? "" : $": {error}"),
            AppTheme.Danger);
        RefreshState();
    }

    private async Task ApplyScheduleAsync(bool? toggleTarget = null,
        Func<Task<(HardwareApplyOutcome Outcome, string? Error)>>? change = null)
    {
        if (_busy)
        {
            if (toggleTarget is { } pendingTarget)
                _pendingScheduleToggleTarget = pendingTarget;
            _scheduleApplyPending = true;
            return;
        }

        _busy = true;
        SetBusy(_scheduleStatus, L.T("Применяется…", "Applying…", "正在应用…"));
        try
        {
            HardwareApplyOutcome outcome;
            string? error;
            if (toggleTarget is { } target)
            {
                (outcome, error) = await _schedule.SetEnabledInlineAsync(target);
            }
            else
            {
                if (change is null)
                    return;
                (outcome, error) = await change();
            }

            if (IsDisposed)
                return;

            if (outcome == HardwareApplyOutcome.Applied)
            {
                SetApplied(_scheduleStatus);
                _refreshPending = true;
                HardwareCommand.RunAppliedCallbackSafely(
                    Owner.RefreshOverview,
                    exception => AppLog.Error("Could not refresh Overview after applying the backlight schedule", exception));
            }
            else
            {
                if (BacklightScheduleService.ShouldDiscardPendingApply(outcome))
                {
                    _scheduleApplyPending = false;
                    _pendingScheduleToggleTarget = null;
                }
                SetStatus(_scheduleStatus, DescribeOutcome(outcome, error),
                    outcome == HardwareApplyOutcome.Declined ? null : AppTheme.Danger);
            }
        }
        catch (Exception exception)
        {
            AppLog.Error("Backlight schedule change from the control panel failed", exception);
            _scheduleApplyPending = false;
            _pendingScheduleToggleTarget = null;
            if (!IsDisposed)
                SetStatus(_scheduleStatus,
                    L.T("Не удалось изменить: ", "Could not change: ", "无法更改：") + exception.Message,
                    AppTheme.Danger);
        }
        finally
        {
            if (!IsDisposed)
            {
                RestoreScheduleParameterSelection();
                SyncScheduleSwitch();
            }
            FinishBusy();
        }
    }

    private void SyncScheduleSwitch()
    {
        _updating = true;
        try
        {
            var enabled = HardwareSettings.BacklightScheduleEnabled;
            _scheduleEnabled.Checked = enabled;
            SetScheduleEditingEnabled(enabled);
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not read back the backlight schedule switch", exception);
        }
        finally
        {
            _updating = false;
        }
    }

    /// <summary>
    /// Releases the busy flag and runs a schedule change that arrived meanwhile.
    /// Merged rather than queued: several quick changes need one trip to the
    /// schedule service, not one per change.
    /// </summary>
    private bool _refreshPending;

    private void FinishBusy()
    {
        _busy = false;
        if (IsDisposed)
            return;

        if (_scheduleApplyPending)
        {
            _scheduleApplyPending = false;
            var pendingToggle = _pendingScheduleToggleTarget;
            _pendingScheduleToggleTarget = null;
            _ = ApplyScheduleAsync(pendingToggle);
            return;
        }

        if (_refreshPending)
        {
            _refreshPending = false;
            RefreshState();
        }
    }
}
