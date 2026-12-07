namespace HonorMagicBookHelper;

/// <summary>
/// Keyboard: backlight level, auto-off timeout and schedule.
///
/// Schedule times are set in whole hours only (NumericUpDown 0–23).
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
    private NumericUpDown _onHour = null!;
    private NumericUpDown _offHour = null!;
    private Label _scheduleHint = null!;
    private Label _backlightTitleStatus = null!;
    private Label _levelStatus = null!;
    private Label _timeoutStatus = null!;
    private Label _scheduleStatus = null!;
    private bool _updating;
    private bool _busy;

    internal KeyboardPage(ControlPanelForm owner) : base(owner)
    {
        _schedule = owner.BacklightSchedule;

        BuildHeader(
            L.T("Клавиатура", "Keyboard", "键盘"),
            L.T("Подсветка, время до отключения и ночное расписание.",
                "Backlight, idle timeout and a night schedule.",
                "调整背光亮度、熄灭时间和定时计划。"));

        BuildLevelSection();
        BuildTimeoutSection();
        BuildScheduleSection();
    }

    private void BuildLevelSection()
    {
        var section = CreateSection(
            L.T("Подсветка", "Backlight", "背光"), null, out _backlightTitleStatus, Glyphs.Brightness);
        var row = CreateRow();
        foreach (var (level, ru, en, zh) in new[]
                 {
                     (KeyboardBacklightLevel.Off, "Выключена", "Off", "关闭"),
                     (KeyboardBacklightLevel.Low, "Слабая", "Weak", "弱"),
                     (KeyboardBacklightLevel.High, "Сильная", "Strong", "强")
                 })
        {
            var button = CreateChoice(L.T(ru, en, zh), 96, 40, TintFor(level));
            button.CheckedChanged += (_, _) =>
            {
                if (!_updating && button.Checked)
                    _ = ApplyLevelAsync(level);
            };
            _levelButtons.Add((level, button));
            row.Controls.Add(button);
        }
        section.Controls.Add(row);

        _levelStatus = CreateStatusLabel();
        section.Controls.Add(_levelStatus);
    }

    private void BuildTimeoutSection()
    {
        var section = CreateSection(
            L.T("Отключать через", "Turn off after", "熄灭时间"),
            L.T("Сколько простоя прошивка ждёт перед тем, как погасить подсветку.",
                "How long the firmware waits before turning the backlight off.",
                "空闲多久后由固件熄灭背光。"),
            Glyphs.Clock);
        var row = CreateRow();
        foreach (var seconds in new ushort[] { 0, 15, 30, 60, 300 })
        {
            var value = seconds;
            var button = CreateChoice(TimeoutName(value), 96, 40);
            button.CheckedChanged += (_, _) =>
            {
                if (!_updating && button.Checked)
                    _ = ApplyTimeoutAsync(value);
            };
            _timeoutButtons.Add((value, button));
            row.Controls.Add(button);
        }
        section.Controls.Add(row);

        _timeoutStatus = CreateStatusLabel();
        section.Controls.Add(_timeoutStatus);
    }

    private void BuildScheduleSection()
    {
        var section = CreateSection(
            L.T("Расписание", "Schedule", "定时排程"),
            L.T("Включает и выключает подсветку в целые часы. Ручной выбор уровня приостанавливает расписание до ближайшей границы.",
                "Turns the backlight on and off on the hour. A manual level choice pauses the schedule until the next boundary.",
                "在整点自动开启和关闭背光；手动更改亮度会让计划暂停到下一个时间点。"),
            Glyphs.Calendar);

        _scheduleEnabled = CreateCheckBox(L.T("Включить расписание", "Enable schedule", "启用定时排程"));
        _scheduleEnabled.CheckedChanged += (_, _) =>
        {
            if (_updating)
                return;
            HardwareSettings.BacklightScheduleEnabled = _scheduleEnabled.Checked;
            SetScheduleEditingEnabled(_scheduleEnabled.Checked);
            _ = ApplyScheduleAsync();
        };
        section.Controls.Add(_scheduleEnabled);

        var times = CreateRow();
        _onHour = CreateHourInput();
        _offHour = CreateHourInput();
        times.Controls.Add(CreateInlineLabel(L.T("Включать в", "Turn on at", "开启时间")));
        times.Controls.Add(_onHour);
        times.Controls.Add(CreateInlineLabel(TimeSuffix));
        times.Controls.Add(CreateSpacer(28));
        times.Controls.Add(CreateInlineLabel(L.T("Выключать в", "Turn off at", "关闭时间")));
        times.Controls.Add(_offHour);
        times.Controls.Add(CreateInlineLabel(TimeSuffix));
        section.Controls.Add(times);

        _onHour.ValueChanged += (_, _) =>
        {
            if (_updating)
                return;
            HardwareSettings.BacklightOnHour = (int)_onHour.Value;
            UpdateScheduleHint();
            _ = ApplyScheduleAsync();
        };
        _offHour.ValueChanged += (_, _) =>
        {
            if (_updating)
                return;
            HardwareSettings.BacklightOffHour = (int)_offHour.Value;
            UpdateScheduleHint();
            _ = ApplyScheduleAsync();
        };

        var levels = CreateRow();
        levels.Controls.Add(CreateInlineLabel(L.T("Уровень", "Level", "排程档位")));
        foreach (var (level, ru, en, zh) in new[]
                 {
                     (KeyboardBacklightLevel.Low, "Слабая", "Weak", "弱"),
                     (KeyboardBacklightLevel.High, "Сильная", "Strong", "强")
                 })
        {
            var button = CreateChoice(L.T(ru, en, zh), 84, 34);
            button.Margin = new Padding(0, 0, Owner.Scale(8), 0);
            button.CheckedChanged += (_, _) =>
            {
                if (_updating || !button.Checked)
                    return;
                HardwareSettings.BacklightScheduleLevel = level;
                _ = ApplyScheduleAsync();
            };
            _scheduleLevelButtons.Add((level, button));
            levels.Controls.Add(button);
        }
        section.Controls.Add(levels);

        _scheduleHint = new Label
        {
            AutoSize = false,
            Height = LineHeight(AppTheme.LegendFont),
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Muted,
            BackColor = AppTheme.Background,
            Margin = new Padding(0, Owner.Scale(2), 0, 0)
        };
        section.Controls.Add(_scheduleHint);

        _scheduleStatus = CreateStatusLabel();
        section.Controls.Add(_scheduleStatus);
    }

    private const string TimeSuffix = ":00";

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

    private NumericUpDown CreateHourInput() => new()
    {
        Minimum = 0,
        Maximum = 23,
        Width = Owner.Scale(64),
        Font = AppTheme.BaseFont,
        BackColor = AppTheme.Surface,
        ForeColor = AppTheme.Foreground,
        BorderStyle = BorderStyle.FixedSingle,
        TextAlign = HorizontalAlignment.Center,
        Margin = new Padding(Owner.Scale(6), Owner.Scale(3), Owner.Scale(4), Owner.Scale(3))
    };

    private Label CreateInlineLabel(string text) => new()
    {
        Text = text,
        Font = AppTheme.BaseFont,
        ForeColor = AppTheme.Foreground,
        AutoSize = true,
        Margin = new Padding(0, Owner.Scale(9), 0, 0)
    };

    private Label CreateSpacer(int width) => new()
    {
        Text = string.Empty,
        Width = Owner.Scale(width),
        Height = Owner.Scale(10),
        Margin = Padding.Empty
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
        UpdateScheduleHint();

        _updating = false;
    }

    private void SetScheduleEditingEnabled(bool enabled)
    {
        _onHour.Enabled = enabled;
        _offHour.Enabled = enabled;
        foreach (var (_, button) in _scheduleLevelButtons)
            button.Enabled = enabled;
    }

    private void UpdateScheduleHint()
    {
        _scheduleHint.Text = string.Format(
            L.T(
                "{0:00}:00 включает, {1:00}:00 выключает. Интервал может пересекать полночь.",
                "{0:00}:00 turns on, {1:00}:00 turns off. The interval may cross midnight.",
                "{0:00}:00 开灯、{1:00}:00 关灯；跨零点时区间自动跨越午夜。"),
            HardwareSettings.BacklightOnHour,
            HardwareSettings.BacklightOffHour);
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
        _busy = false;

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
        _busy = false;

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
            return;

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
            _busy = false;
        }
    }
}
