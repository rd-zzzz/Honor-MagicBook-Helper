namespace HonorMagicBookHelper;

/// <summary>
/// Display and eye comfort: the gamma-ramp warm mode, its colour temperature and the schedule.
///
/// Unlike every other setting in the panel this one needs no privileged task and no UAC, so
/// the status line reports the driver's answer immediately instead of polling for a result.
/// With HDR or automatic colour management on, Windows ignores the curve; the section says so
/// in its description and the status line repeats it when the readback fails.
/// </summary>
internal sealed class EyeCarePage : ControlPanelPage
{
    private readonly EyeCareService _eyeCare;
    private readonly CheckBox _enabled;
    private readonly TableLayoutPanel _temperatureGroup;
    private readonly List<(EyeCareTemperature Temperature, RadioButton Button)> _temperatures = [];
    private readonly CheckBox _scheduleEnabled;
    private readonly HourStepper _onHour;
    private readonly HourStepper _offHour;
    private readonly Label _status;
    private readonly Label _scheduleStatus;
    private bool _updating;

    internal EyeCarePage(ControlPanelForm owner) : base(owner)
    {
        _eyeCare = owner.EyeCare;

        BuildHeader(
            L.T("Экран и зрение", "Display & eye comfort", "屏幕与护眼"),
            L.T("Тёплый экран без дополнительных драйверов и без прав администратора.",
                "A warmer screen without extra drivers and without administrator rights.",
                "无需额外驱动、无需管理员权限，把屏幕调暖。"));

        var section = CreateSection(
            L.T("Защита зрения", "Eye comfort", "护眼模式"),
            L.T("Убирает часть синего и делает картинку теплее. Кривые гаммы выполняет драйвер дисплея: при включённом HDR или автоматическом управлении цветом Windows их игнорирует.",
                "Removes part of the blue and makes the picture warmer. The display driver applies the curves: with HDR or Windows automatic colour management on, Windows ignores them.",
                "减少蓝色成分、把画面调暖。曲线由显示驱动执行；开启 HDR 或 Windows 自动色彩管理时，系统会忽略它们。"),
            out var status, PanelIcon.Sun);
        _status = status;

        var buttons = new List<RadioButton>();
        foreach (var (temperature, russian, english, chinese, tint) in new[]
                 {
                     (EyeCareTemperature.Cool, "Холодный", "Cool", "冷", (Color?)AppTheme.Info),
                     (EyeCareTemperature.Standard, "Нейтральный", "Neutral", "标准", null),
                     (EyeCareTemperature.Warm, "Тёплый", "Warm", "暖", (Color?)AppTheme.Accent)
                 })
        {
            var button = CreateChoice(L.T(russian, english, chinese), tint);
            button.CheckedChanged += (_, _) =>
            {
                if (_updating || !button.Checked)
                    return;

                ShowOutcome(_status, _eyeCare.SetTemperature(temperature));
            };
            _temperatures.Add((temperature, button));
            buttons.Add(button);
        }

        // The group is built before the switch that enables it: the switch handler reads it,
        // and a field assigned later in the constructor reads as possibly null to the compiler.
        _temperatureGroup = CreateLabeledChoiceGroup(
            L.T("Цветовая температура", "Colour temperature", "色温"), buttons);

        _enabled = CreateSwitch(
            L.T("Включить защиту зрения", "Enable eye comfort", "启用护眼模式"), PanelIcon.Sun);
        _enabled.CheckedChanged += (_, _) =>
        {
            if (_updating)
                return;

            var outcome = _eyeCare.SetEnabled(_enabled.Checked);
            _temperatureGroup.Enabled = _enabled.Checked;
            ShowOutcome(_status, outcome);
        };
        section.Controls.Add(_enabled);
        section.Controls.Add(CreateSwitchRule());
        section.Controls.Add(_temperatureGroup);

        var schedule = CreateSection(
            L.T("Расписание", "Schedule", "定时"),
            L.T("Включает защиту зрения в целые часы. Интервал может пересекать полночь; одинаковые часы означают «весь день».",
                "Turns eye comfort on and off on the hour. The interval may cross midnight; equal hours mean all day.",
                "在整点自动开启和关闭护眼；区间可以跨越午夜，起止时间相同表示全天。"),
            out var scheduleStatus, PanelIcon.Calendar);
        _scheduleStatus = scheduleStatus;

        _scheduleEnabled = CreateSwitch(
            L.T("Включить расписание", "Enable schedule", "启用定时"), PanelIcon.Calendar);
        _scheduleEnabled.CheckedChanged += (_, _) =>
        {
            if (_updating)
                return;

            HardwareSettings.EyeCareScheduleEnabled = _scheduleEnabled.Checked;
            SetScheduleEditingEnabled(_scheduleEnabled.Checked);
            ShowOutcome(_scheduleStatus, _eyeCare.RefreshSchedule());
        };
        schedule.Controls.Add(_scheduleEnabled);
        schedule.Controls.Add(CreateSwitchRule());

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
        schedule.Controls.Add(times);

        _onHour.ValueChanged += (_, _) =>
        {
            if (_updating)
                return;

            HardwareSettings.EyeCareOnHour = _onHour.Value;
            ShowOutcome(_scheduleStatus, _eyeCare.RefreshSchedule());
        };
        _offHour.ValueChanged += (_, _) =>
        {
            if (_updating)
                return;

            HardwareSettings.EyeCareOffHour = _offHour.Value;
            ShowOutcome(_scheduleStatus, _eyeCare.RefreshSchedule());
        };
    }

    internal override void RefreshState()
    {
        if (IsDisposed)
            return;

        _updating = true;
        try
        {
            _enabled.Checked = HardwareSettings.EyeCareEnabled;
            var temperature = HardwareSettings.EyeCareTemperature;
            foreach (var (value, button) in _temperatures)
                button.Checked = value == temperature;
            _temperatureGroup.Enabled = _enabled.Checked;

            var scheduled = HardwareSettings.EyeCareScheduleEnabled;
            _scheduleEnabled.Checked = scheduled;
            _onHour.Value = HardwareSettings.EyeCareOnHour;
            _offHour.Value = HardwareSettings.EyeCareOffHour;
            SetScheduleEditingEnabled(scheduled);
        }
        finally
        {
            _updating = false;
        }
    }

    private void SetScheduleEditingEnabled(bool enabled)
    {
        _onHour.Enabled = enabled;
        _offHour.Enabled = enabled;
    }

    /// <summary>
    /// The driver's own answer, not the stored wish: "on" appears only after the readback of
    /// the curve matched, which is what keeps a person from hunting a setting that silently
    /// does nothing in HDR.
    /// </summary>
    private void ShowOutcome(Label label, EyeCareOutcome outcome)
    {
        if (outcome.Error is { } error)
        {
            SetStatus(label, error, AppTheme.Warning);
            return;
        }

        if (outcome.Applied)
        {
            SetStatus(label, L.T("Включено.", "On.", "已开启。"), AppTheme.Accent);
            return;
        }

        SetStatus(label, _eyeCare.IsScheduledOff
            ? L.T("Вне расписания: включится само по времени.",
                "Outside the schedule: it will turn on by time.",
                "不在定时区间内，到时间会自动开启。")
            : L.T("Выключено.", "Off.", "已关闭。"));
    }

    private HourStepper CreateHourInput() => new()
    {
        Minimum = 0,
        Maximum = 23,
        Width = Owner.Scale(Metrics.HourStepperWidth),
        Height = Owner.Scale(Metrics.HourStepperHeight),
        Margin = new Padding(
            Owner.Scale(Metrics.Space6), Owner.Scale(Metrics.Space2),
            Owner.Scale(Metrics.Space4), Owner.Scale(Metrics.Space2))
    };

    private Label CreateInlineLabel(string text) => new()
    {
        Text = text,
        Font = AppTheme.BaseFont,
        ForeColor = AppTheme.Foreground,
        AutoSize = true,
        Margin = new Padding(
            0,
            Math.Max(0, (Owner.Scale(Metrics.HourStepperHeight) - AppTheme.BaseFont.Height) / 2),
            0,
            0)
    };

    private Label CreateSpacer(int width) => new()
    {
        Text = string.Empty,
        Width = Owner.Scale(width),
        Height = Owner.Scale(Metrics.SpacerHeight),
        Margin = Padding.Empty
    };

    private PanelIconView CreateTimeIcon(PanelIcon icon) => new(icon)
    {
        Size = new Size(Owner.Scale(Metrics.IconInline), Owner.Scale(Metrics.IconInline)),
        ForeColor = AppTheme.Muted,
        BackColor = AppTheme.Card,
        Margin = new Padding(
            0,
            Math.Max(0, (Owner.Scale(Metrics.HourStepperHeight) - Owner.Scale(Metrics.IconInline)) / 2),
            Owner.Scale(Metrics.IconGap),
            0)
    };
}
