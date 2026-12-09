namespace HonorMagicBookHelper;

/// <summary>
/// Display and eye comfort: the gamma-ramp warm mode, the backlight rhythm, the colour modes
/// that need a 3D LUT (e-book, comfort display) and the schedule.
///
/// None of it needs a privileged task, so the status lines report the driver's answer
/// immediately instead of polling for a result. With HDR or automatic colour management on,
/// Windows ignores the gamma curve; the cards say so and the readback failure is reported.
/// </summary>
internal sealed class EyeCarePage : ControlPanelPage
{
    private readonly EyeCareService _eyeCare;
    private readonly CheckBox _enabled;
    private readonly TableLayoutPanel _temperatureGroup;
    private readonly List<(EyeCareTemperature Temperature, RadioButton Button)> _temperatures = [];
    private readonly CheckBox _naturalLight;
    private readonly Label _hdrNotice;
    private readonly List<(EyeCareColorMode Mode, RadioButton Button)> _modeButtons = [];

    private readonly CheckBox _scheduleEnabled;
    private readonly HourStepper _onHour;
    private readonly HourStepper _offHour;
    private Label _status = null!;
    private Label _scheduleStatus = null!;
    private bool _updating;

    internal EyeCarePage(ControlPanelForm owner) : base(owner)
    {
        _eyeCare = owner.EyeCare;

        BuildHeader(
            L.T("Экран и зрение", "Eye comfort", "屏幕与护眼"),
            L.T("Тёплый экран, ритм подсветки и режимы чтения — без драйверов и без прав администратора.",
                "A warmer screen, a backlight rhythm and reading modes - without extra drivers or administrator rights.",
                "暖色屏幕、背光律动与阅读模式，无需额外驱动和管理员权限。"));

        var section = CreateSection(
            L.T("Защита зрения", "Eye comfort", "护眼模式"),
            L.T("Убирает часть синего и делает картинку теплее. Кривые гаммы выполняет драйвер дисплея: при включённом HDR или автоматическом управлении цветом Windows их игнорирует.",
                "Removes part of the blue and makes the picture warmer. The display driver applies the curves: with HDR or Windows automatic colour management on, Windows ignores them.",
                "减少蓝色成分、把画面调暖。曲线由显示驱动执行；开启 HDR 或 Windows 自动色彩管理时，系统会忽略它们。"),
            PanelIcon.Sun);

        // Read once per refresh: the same warning PC Manager shows. It is a line rather
        // than a disabled control because the curve can still be written, it is just not
        // composed by Windows.
        _hdrNotice = new Label
        {
            Text = L.T(
                "Сейчас включены HDR или автоматическое управление цветом: Windows игнорирует кривую, поэтому экран не изменится.",
                "HDR or automatic colour management is on: Windows ignores the gamma curve, so the screen will not change.",
                "当前开启了 HDR 或自动色彩管理：Windows 会忽略伽马曲线，屏幕不会变化。"),
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Warning,
            BackColor = AppTheme.Card,
            AutoSize = false,
            Height = LineHeight(AppTheme.LegendFont) * 2,
            Margin = new Padding(0, 0, 0, Owner.Scale(Metrics.Space4)),
            Visible = false
        };
        section.Controls.Add(_hdrNotice);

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

                ShowOutcome(_status, _eyeCare.SetTemperature(temperature), false);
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
            ShowOutcome(_status, outcome, false);
        };
        section.Controls.Add(_enabled);
        section.Controls.Add(CreateSwitchRule());
        section.Controls.Add(_temperatureGroup);
        section.Controls.Add(CreateSwitchRule());

        _naturalLight = CreateSwitch(
            L.T("Природный свет", "Natural light", "类自然光护眼"), PanelIcon.Moon);
        _naturalLight.CheckedChanged += (_, _) =>
        {
            if (_updating)
                return;

            ShowOutcome(_status, _eyeCare.SetNaturalLight(_naturalLight.Checked), false);
        };
        section.Controls.Add(_naturalLight);
        AddNaturalLightHint(section);

        _status = CreateStatusLabel();
        section.Controls.Add(_status);

        if (PixelTransformation.IsAvailable())
        {
            var modes = CreateSection(
                L.T("Режимы экрана", "Screen modes", "显示模式"),
                L.T("Электронная книга переводит экран в бумажные тона, комфортный показ слегка приглушает цвет. Оба режима меняют одну и ту же таблицу цветов, поэтому это один выбор из трёх, а не два независимых переключателя.",
                    "E-book turns the screen to paper tones, comfort display softens the colour a little. Both program the same colour table, so this is one choice of three rather than two independent switches.",
                    "电子书把画面转成纸质色调，舒视显示略微柔和色彩。两者改写同一张颜色表，所以这里是三选一，而不是两个独立开关。"),
                PanelIcon.Palette);

            var modeChoices = new List<RadioButton>();
            var modeStatus = CreateStatusLabel();
            foreach (var (mode, russian, english, chinese) in new[]
                     {
                         (EyeCareColorMode.Off, "Выключено", "Off", "关闭"),
                         (EyeCareColorMode.Ebook, "Электронная книга", "E-book", "电子书"),
                         (EyeCareColorMode.Comfort, "Комфортный показ", "Comfort display", "舒视显示")
                     })
            {
                var value = mode;
                var button = CreateChoice(L.T(russian, english, chinese));
                button.CheckedChanged += (_, _) =>
                {
                    if (_updating || !button.Checked)
                        return;

                    ShowOutcome(modeStatus, _eyeCare.SetColorMode(value), true);
                    SyncColorModes();
                };
                _modeButtons.Add((mode, button));
                modeChoices.Add(button);
            }

            // The section title already names the choice; a caption column would only take
            // width from three labels that are not short in Russian.
            modes.Controls.Add(CreateChoiceGroup(modeChoices));
            modes.Controls.Add(modeStatus);
        }

        var schedule = CreateSection(
            L.T("Расписание", "Schedule", "定时"),
            L.T("Включает защиту зрения в целые часы. Интервал может пересекать полночь; одинаковые часы означают «весь день».",
                "Turns eye comfort on and off on the hour. The interval may cross midnight; equal hours mean all day.",
                "在整点自动开启和关闭护眼；区间可以跨越午夜，起止时间相同表示全天。"),
            PanelIcon.Calendar);

        _scheduleEnabled = CreateSwitch(
            L.T("Включить расписание", "Enable schedule", "启用定时"));
        _scheduleEnabled.CheckedChanged += (_, _) =>
        {
            if (_updating)
                return;

            HardwareSettings.EyeCareScheduleEnabled = _scheduleEnabled.Checked;
            SetScheduleEditingEnabled(_scheduleEnabled.Checked);
            ShowOutcome(_scheduleStatus, _eyeCare.RefreshSchedule(), false);
        };
        schedule.Controls.Add(_scheduleEnabled);
        schedule.Controls.Add(CreateSwitchRule());

        var times = CreateRow();
        _onHour = CreateHourInput();
        _offHour = CreateHourInput();
        times.Controls.Add(CreateTimeIcon(PanelIcon.Sun));
        times.Controls.Add(CreateInlineLabel(L.T("Включать в", "Turn on at", "开启时间")));
        times.Controls.Add(_onHour);
        times.Controls.Add(CreateSpacer(Metrics.TimeFieldsGap));
        times.Controls.Add(CreateTimeIcon(PanelIcon.Moon));
        times.Controls.Add(CreateInlineLabel(L.T("Выключать в", "Turn off at", "关闭时间")));
        times.Controls.Add(_offHour);
        schedule.Controls.Add(times);

        _onHour.ValueChanged += (_, _) =>
        {
            if (_updating)
                return;

            HardwareSettings.EyeCareOnHour = _onHour.Value;
            ShowOutcome(_scheduleStatus, _eyeCare.RefreshSchedule(), false);
        };
        _offHour.ValueChanged += (_, _) =>
        {
            if (_updating)
                return;

            HardwareSettings.EyeCareOffHour = _offHour.Value;
            ShowOutcome(_scheduleStatus, _eyeCare.RefreshSchedule(), false);
        };

        _scheduleStatus = CreateStatusLabel();
        schedule.Controls.Add(_scheduleStatus);

        RefreshState();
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

            _naturalLight.Checked = HardwareSettings.EyeCareNaturalLight;
            SyncColorModes();

            var scheduled = HardwareSettings.EyeCareScheduleEnabled;
            _scheduleEnabled.Checked = scheduled;
            _onHour.Value = HardwareSettings.EyeCareOnHour;
            _offHour.Value = HardwareSettings.EyeCareOffHour;
            SetScheduleEditingEnabled(scheduled);

            // Read live so the warning appears exactly while it is true: HDR can be turned
            // on from the Windows settings while this panel is open.
            _hdrNotice.Visible = AdvancedColor.IsEnabled();
        }
        finally
        {
            _updating = false;
        }
    }

    /// <summary>Keeps the three-way choice showing the one stored value, without re-applying it.</summary>
    private void SyncColorModes()
    {
        var mode = HardwareSettings.EyeCareColorMode;
        var wasUpdating = _updating;
        _updating = true;
        try
        {
            foreach (var (value, button) in _modeButtons)
                button.Checked = value == mode;
        }
        finally
        {
            _updating = wasUpdating;
        }
    }

    private void AddNaturalLightHint(Card section)
    {
        var hint = new Label
        {
            Text = L.T(
                "Работает от сети или при заряде выше 60 %.",
                "Active on AC power or above 60 % battery.",
                "仅在接通电源或电量高于 60% 时生效。"),
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Muted,
            BackColor = AppTheme.Card,
            AutoSize = false,
            Height = LineHeight(AppTheme.LegendFont),
            Margin = new Padding(0, 0, 0, Owner.Scale(Metrics.Space6))
        };
        section.Controls.Add(hint);
    }

    private void SetScheduleEditingEnabled(bool enabled)
    {
        _onHour.Enabled = enabled;
        _offHour.Enabled = enabled;
    }

    /// <summary>
    /// The driver's own answer, not the stored wish: "on" appears only after the readback of
    /// the curve or the LUT matched, which is what keeps a person from hunting a setting that
    /// silently does nothing in HDR.
    /// </summary>
    private void ShowOutcome(Label label, EyeCareOutcome outcome, bool colorMode)
    {
        if (outcome.Error is { } error)
        {
            SetStatus(label, error, AppTheme.Warning);
            return;
        }

        if (outcome.Applied)
        {
            // The same transient line the rest of the panel uses: a permanent "on" under
            // every card turned the page into a wall of status text.
            SetApplied(label);
            return;
        }

        if (colorMode)
        {
            SetStatus(label, L.T("Режим выключен.", "Mode off.", "已关闭该模式。"));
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
