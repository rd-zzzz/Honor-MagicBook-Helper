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
    private readonly List<(KeyboardBacklightLevel Level, RadioButton Button)> _levelButtons = [];
    private readonly List<(ushort Seconds, RadioButton Button)> _timeoutButtons = [];
    private readonly List<(KeyboardBacklightLevel Level, RadioButton Button)> _scheduleLevelButtons = [];
    // Not readonly: the schedule blocks are built by separate methods after
    // the header. The field is assigned a value exactly once in the page's lifetime.
    private CheckBox _scheduleEnabled = null!;
    private HourStepper _onHour = null!;
    private HourStepper _offHour = null!;
    private Label _backlightTitleStatus = null!;
    private Label _levelStatus = null!;
    private Label _timeoutStatus = null!;
    private Label _scheduleStatus = null!;
    private bool _updating;
    private bool _busy;
    // A schedule change that arrived while another hardware command was in flight.
    // The registry already holds the new values; only the notification to the
    // schedule service would be lost, and with it the timer.
    private bool _scheduleApplyPending;

    internal KeyboardPage(ControlPanelForm owner) : base(owner)
    {
        _schedule = owner.BacklightSchedule;

        BuildHeader(
            L.T("Клавиатура", "Keyboard", "键盘"),
            L.T("Подсветка клавиш: уровень, таймаут и расписание.",
                "Key backlight: level, timeout and schedule.",
                "键盘背光：档位、熄灭时间与定时排程。"));

        // One card with three groups instead of three cards: the page is the tallest
        // of the panel, and every extra card costs a border, a padding and a title row.
        var card = CreateCard();
        BuildLevelSection(card);
        card.Controls.Add(CreateRule());
        BuildTimeoutSection(card);
        card.Controls.Add(CreateRule());
        BuildScheduleSection(card);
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
        card.Controls.Add(CreateChoiceGroup(choices));

        _levelStatus = CreateStatusLabel();
        card.Controls.Add(_levelStatus);
    }

    private void BuildTimeoutSection(Card card)
    {
        AddSectionHeader(card,
            L.T("Отключать через", "Turn off after", "熄灭时间"),
            L.T("Сколько простоя прошивка ждёт перед тем, как погасить подсветку.",
                "How long the firmware waits before turning the backlight off.",
                "空闲多久后由固件熄灭背光。"),
            out _, PanelIcon.Clock);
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
        AddSectionHeader(card,
            L.T("Расписание", "Schedule", "定时排程"),
            L.T("Включает и выключает подсветку в целые часы. Ручной выбор уровня приостанавливает расписание до ближайшей границы; интервал может пересекать полночь.",
                "Turns the backlight on and off on the hour. A manual level choice pauses the schedule until the next boundary; the interval may cross midnight.",
                "在整点自动开启和关闭背光；手动更改亮度会让计划暂停到下一个时间点。区间可以跨越午夜。"),
            out _, PanelIcon.Calendar);

        _scheduleEnabled = CreateSwitch(
            L.T("Включить расписание", "Enable schedule", "启用定时排程"), PanelIcon.Calendar);
        _scheduleEnabled.CheckedChanged += (_, _) =>
        {
            if (_updating)
                return;
            HardwareSettings.BacklightScheduleEnabled = _scheduleEnabled.Checked;
            SetScheduleEditingEnabled(_scheduleEnabled.Checked);
            _ = ApplyScheduleAsync();
        };
        card.Controls.Add(_scheduleEnabled);
        card.Controls.Add(CreateSwitchRule());

        var times = CreateRow();
        _onHour = CreateHourInput();
        _offHour = CreateHourInput();
        times.Controls.Add(CreateTimeIcon(PanelIcon.Sun));
        times.Controls.Add(CreateInlineLabel(L.T("Включать в", "Turn on at", "开启时间")));
        times.Controls.Add(_onHour);
        times.Controls.Add(CreateSpacer(28));
        times.Controls.Add(CreateTimeIcon(PanelIcon.Moon));
        times.Controls.Add(CreateInlineLabel(L.T("Выключать в", "Turn off at", "关闭时间")));
        times.Controls.Add(_offHour);
        card.Controls.Add(times);

        _onHour.ValueChanged += (_, _) =>
        {
            if (_updating)
                return;
            HardwareSettings.BacklightOnHour = _onHour.Value;
            _ = ApplyScheduleAsync();
        };
        _offHour.ValueChanged += (_, _) =>
        {
            if (_updating)
                return;
            HardwareSettings.BacklightOffHour = _offHour.Value;
            _ = ApplyScheduleAsync();
        };

        var levelChoices = new List<RadioButton>();
        foreach (var (level, icon, ru, en, zh) in new[]
                 {
                     (KeyboardBacklightLevel.Low, PanelIcon.BacklightLow, "Слабая", "Weak", "弱"),
                     (KeyboardBacklightLevel.High, PanelIcon.BacklightHigh, "Сильная", "Strong", "强")
                 })
        {
            var button = CreateChoice(L.T(ru, en, zh), null, null, icon);
            button.CheckedChanged += (_, _) =>
            {
                if (_updating || !button.Checked)
                    return;
                HardwareSettings.BacklightScheduleLevel = level;
                _ = ApplyScheduleAsync();
            };
            _scheduleLevelButtons.Add((level, button));
            levelChoices.Add(button);
        }
        card.Controls.Add(CreateLabeledChoiceGroup(
            L.T("Уровень", "Level", "排程档位"), levelChoices));

        _scheduleStatus = CreateStatusLabel();
        card.Controls.Add(_scheduleStatus);
    }

    /// <summary>
    /// Border colour of the selected level: grey when the backlight is off, and a
    /// brighter tone the stronger it is. The fill stays neutral in every case.
    /// </summary>
    private static Color? TintFor(KeyboardBacklightLevel level) => level switch
    {
        KeyboardBacklightLevel.Off => AppTheme.Muted,
        KeyboardBacklightLevel.Low => AppTheme.Info,
        _ => AppTheme.Accent
    };

    private HourStepper CreateHourInput() => new()
    {
        Minimum = 0,
        Maximum = 23,
        Width = Owner.Scale(Metrics.HourStepperWidth),
        Height = Owner.Scale(Metrics.HourStepperHeight),
        Margin = new Padding(Owner.Scale(Metrics.Space6), Owner.Scale(Metrics.Space2), Owner.Scale(Metrics.Space4), Owner.Scale(Metrics.Space2))
    };

    /// <summary>
    /// A label centred against the stepper next to it. It stays auto-sized - a fixed size
    /// froze the width before the font was measured and clipped the caption - and the top
    /// margin puts it in the middle of the row instead of a few pixels below it.
    /// </summary>
    private Label CreateInlineLabel(string text) => new()
    {
        Text = text,
        Font = AppTheme.BaseFont,
        ForeColor = AppTheme.Foreground,
        AutoSize = true,
        Margin = new Padding(0, Math.Max(0, (Owner.Scale(Metrics.HourStepperHeight) - AppTheme.BaseFont.Height) / 2), 0, 0)
    };

    private Label CreateSpacer(int width) => new()
    {
        Text = string.Empty,
        Width = Owner.Scale(width),
        Height = Owner.Scale(Metrics.SpacerHeight),
        Margin = Padding.Empty
    };

    /// <summary>
    /// The icon in front of a time caption: it says which end of the interval the hour
    /// belongs to, which two identical steppers cannot.
    /// </summary>
    private PanelIconView CreateTimeIcon(PanelIcon icon) => new(icon)
    {
        Size = new Size(Owner.Scale(Metrics.IconInline), Owner.Scale(Metrics.IconInline)),
        ForeColor = AppTheme.Muted,
        BackColor = AppTheme.Card,
        Margin = new Padding(0, Math.Max(0, (Owner.Scale(Metrics.HourStepperHeight) - Owner.Scale(Metrics.IconInline)) / 2), Owner.Scale(Metrics.IconGap), 0)
    };

    internal override void RefreshState()
    {
        if (IsDisposed)
            return;

        var state = DeviceState.Read();
        _updating = true;

        foreach (var (level, button) in _levelButtons)
            button.Checked = state.Backlight == level;

        var timeout = HardwareSettings.KeyboardBacklightTimeout;
        foreach (var (seconds, button) in _timeoutButtons)
            button.Checked = seconds == timeout;
        _backlightTitleStatus.Text = $"{BacklightName(state.Backlight)} · {TimeoutName(timeout)}";

        var scheduleEnabled = HardwareSettings.BacklightScheduleEnabled;
        _scheduleEnabled.Checked = scheduleEnabled;
        _onHour.Value = HardwareSettings.BacklightOnHour;
        _offHour.Value = HardwareSettings.BacklightOffHour;
        foreach (var (level, button) in _scheduleLevelButtons)
            button.Checked = HardwareSettings.BacklightScheduleLevel == level;
        SetScheduleEditingEnabled(scheduleEnabled);

        _updating = false;
    }

    private void SetScheduleEditingEnabled(bool enabled)
    {
        _onHour.Enabled = enabled;
        _offHour.Enabled = enabled;
        foreach (var (_, button) in _scheduleLevelButtons)
            button.Enabled = enabled;
    }

    private async Task ApplyLevelAsync(KeyboardBacklightLevel level)
    {
        if (_busy)
            return;

        var previous = HardwareSettings.KeyboardBacklight;
        _busy = true;
        SetBusy(_levelStatus, L.T("Применяется…", "Applying…", "正在应用…"));
        var (outcome, error) = await HardwareCommand.ApplyInlineAsync(
            () => PrivilegedHardware.TryRunBacklightTaskAsync(level),
            "--set-keyboard-backlight",
            level.ToString());
        FinishBusy();

        if (IsDisposed)
            return;

        if (outcome == HardwareApplyOutcome.Applied)
        {
            HardwareSettings.KeyboardBacklight = level;
            // Otherwise the schedule would overwrite the person's choice at the next boundary.
            _schedule.SetManualOverride();
            SetApplied(_levelStatus);
            Owner.RefreshOverview();
            RefreshState();
            return;
        }

        SetStatus(_levelStatus, DescribeOutcome(outcome, error),
            outcome == HardwareApplyOutcome.Declined ? null : AppTheme.Warning);
        _updating = true;
        foreach (var (value, button) in _levelButtons)
            button.Checked = previous == value;
        _updating = false;
    }

    private async Task ApplyTimeoutAsync(ushort seconds)
    {
        if (_busy)
            return;

        var previous = HardwareSettings.KeyboardBacklightTimeout;
        _busy = true;
        SetBusy(_timeoutStatus, L.T("Применяется…", "Applying…", "正在应用…"));
        var (outcome, error) = await HardwareCommand.ApplyInlineAsync(
            () => PrivilegedHardware.TryRunBacklightTimeoutTaskAsync(seconds),
            "--set-keyboard-backlight-timeout",
            seconds.ToString());
        FinishBusy();

        if (IsDisposed)
            return;

        if (outcome == HardwareApplyOutcome.Applied)
        {
            HardwareSettings.KeyboardBacklightTimeout = seconds;
            SetApplied(_timeoutStatus);
            Owner.RefreshOverview();
            return;
        }

        SetStatus(_timeoutStatus, DescribeOutcome(outcome, error),
            outcome == HardwareApplyOutcome.Declined ? null : AppTheme.Warning);
        _updating = true;
        foreach (var (value, button) in _timeoutButtons)
            button.Checked = value == previous;
        _updating = false;
    }

    private async Task ApplyScheduleAsync()
    {
        if (_busy)
        {
            // The values are already in the registry; remember to tell the schedule
            // service once the command that holds the busy flag is done.
            _scheduleApplyPending = true;
            return;
        }

        _busy = true;
        SetBusy(_scheduleStatus, L.T("Применяется…", "Applying…", "正在应用…"));
        try
        {
            await _schedule.SettingsChangedAsync();
            if (!IsDisposed)
                SetApplied(_scheduleStatus);
        }
        catch (HardwareCommandBusyException exception)
        {
            if (!IsDisposed)
                SetStatus(_scheduleStatus, exception.Message, AppTheme.Warning);
        }
        catch (Exception exception)
        {
            AppLog.Error("Backlight schedule change from the control panel failed", exception);
            if (!IsDisposed)
                SetStatus(_scheduleStatus,
                    L.T("Не удалось изменить: ", "Could not change: ", "无法更改：") + exception.Message,
                    AppTheme.Warning);
        }
        finally
        {
            FinishBusy();
        }
    }

    /// <summary>
    /// Releases the busy flag and runs a schedule change that arrived meanwhile.
    /// Merged rather than queued: several quick changes need one trip to the
    /// schedule service, not one per change.
    /// </summary>
    private void FinishBusy()
    {
        _busy = false;
        if (IsDisposed || !_scheduleApplyPending)
            return;

        _scheduleApplyPending = false;
        _ = ApplyScheduleAsync();
    }
}
