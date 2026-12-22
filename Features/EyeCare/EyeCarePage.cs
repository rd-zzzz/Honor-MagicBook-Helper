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
    private readonly TableLayoutPanel _scheduleTimes;
    private readonly HourStepper _onHour;
    private readonly HourStepper _offHour;
    private Label _status = null!;
    private Label _scheduleStatus = null!;
    private Label? _modeStatus;
    private bool _updating;
    private int _eyeCareGeneration;
    private int _colorModeGeneration;
    private int _scheduleGeneration;

    internal EyeCarePage(ControlPanelForm owner) : base(owner)
    {
        _eyeCare = owner.EyeCare;

        BuildHeader(
            L.T("Экран и зрение", "Eye comfort", "屏幕与护眼"));

        var section = CreateSection(
            L.T("Защита зрения", "Eye comfort", "护眼模式"),
            L.T("Убирает часть синего, экран становится теплее.",
                "Cuts some of the blue for a warmer screen.",
                "降低蓝光，让屏幕偏暖。"),
            PanelIcon.Sun);

        // Read once per refresh: the same warning PC Manager shows. It is a line rather
        // than a disabled control because the curve can still be written, it is just not
        // composed by Windows.
        _hdrNotice = new Label
        {
            Text = L.T(
                "Включены HDR или автоматическое управление цветом, поэтому защита зрения не действует.",
                "HDR or automatic colour management is on, so eye comfort has no effect.",
                "HDR 或自动色彩管理已开启，护眼暂不生效。"),
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Danger,
            BackColor = AppTheme.Card,
            AutoSize = false,
            Height = LineHeight(AppTheme.LegendFont) * 2,
            Margin = new Padding(0, 0, 0, Owner.Scale(Metrics.Space4)),
            Visible = false
        };
        section.Controls.Add(_hdrNotice);

        var buttons = new List<RadioButton>();
        foreach (var (temperature, russian, english, chinese, tone) in new[]
                 {
                     (EyeCareTemperature.Cool, "Холодный", "Cool", "冷", Tone.Info),
                     (EyeCareTemperature.Standard, "Нейтральный", "Neutral", "标准", Tone.Accent),
                     (EyeCareTemperature.Warm, "Тёплый", "Warm", "暖", Tone.Accent)
                 })
        {
            var button = CreateChoice(L.T(russian, english, chinese), tone);
            button.CheckedChanged += async (_, _) =>
            {
                if (_updating || !button.Checked)
                    return;

                var generation = ++_eyeCareGeneration;
                if (await _eyeCare.SetTemperatureAsync(temperature) is { } outcome
                    && !IsDisposed && generation == _eyeCareGeneration)
                    ShowOutcome(_status, outcome, false);
            };
            _temperatures.Add((temperature, button));
            buttons.Add(button);
        }

        // The group is built before the switch that enables it: the switch handler reads it,
        // and a field assigned later in the constructor reads as possibly null to the compiler.
        _temperatureGroup = CreateLabeledChoiceGroup(
            L.T("Цветовая температура", "Colour temperature", "色温"), buttons);

        _enabled = CreateSwitch(
            L.T("Включить защиту зрения", "Enable eye comfort", "启用护眼模式"), PanelIcon.Power);
        _enabled.CheckedChanged += async (_, _) =>
        {
            if (_updating)
                return;

            var enabled = _enabled.Checked;
            _temperatureGroup.Enabled = enabled;
            var generation = ++_eyeCareGeneration;
            if (await _eyeCare.SetEnabledAsync(enabled) is { } outcome
                && !IsDisposed && generation == _eyeCareGeneration)
                ShowOutcome(_status, outcome, false);
        };
        section.Controls.Add(_enabled);
        section.Controls.Add(CreateSwitchRule());
        section.Controls.Add(_temperatureGroup);
        section.Controls.Add(CreateSwitchRule());

        _naturalLight = CreateSwitch(
            L.T("Природный свет", "Natural light", "类自然光护眼"), PanelIcon.Moon);
        _naturalLight.CheckedChanged += async (_, _) =>
        {
            if (_updating)
                return;

            var generation = ++_eyeCareGeneration;
            var outcome = await _eyeCare.SetNaturalLightAsync(_naturalLight.Checked);
            if (IsDisposed || outcome is not { } applied)
                return;

            if (_naturalLight.Checked != HardwareSettings.EyeCareNaturalLight)
            {
                _updating = true;
                _naturalLight.Checked = HardwareSettings.EyeCareNaturalLight;
                _updating = false;
            }
            if (generation == _eyeCareGeneration)
                ShowOutcome(_status, applied, false);
        };
        section.Controls.Add(_naturalLight);
        AddNaturalLightHint(section);

        _status = CreateStatusLabel();
        section.Controls.Add(_status);

        // Schedule controls eye comfort directly, so it sits inside the same card just like
        // the keyboard backlight schedule sits inside the backlight card.
        section.Controls.Add(CreateRule());
        section.Controls.Add(CreateGroupCaption(L.T("Расписание", "Schedule", "定时")));
        section.Controls.Add(CreateDescription(L.T(
            "Включает защиту зрения по часам. Одинаковые часы означают весь день.",
            "Turns eye comfort on and off on the hour. Equal hours mean all day.",
            "到整点自动开关护眼。起止相同即全天。")));

        _scheduleEnabled = CreateSwitch(
            L.T("Включить расписание", "Enable schedule", "启用定时"));
        _scheduleEnabled.CheckedChanged += async (_, _) =>
        {
            if (_updating)
                return;

            HardwareSettings.EyeCareScheduleEnabled = _scheduleEnabled.Checked;
            SetScheduleEditingEnabled(_scheduleEnabled.Checked);
            var generation = ++_scheduleGeneration;
            if (await _eyeCare.RefreshScheduleAsync() is { } outcome
                && !IsDisposed && generation == _scheduleGeneration)
                ShowOutcome(_scheduleStatus, outcome, false);
        };
        section.Controls.Add(_scheduleEnabled);
        section.Controls.Add(CreateSwitchRule());

        _scheduleTimes = CreateScheduleTimeRow(out _onHour, out _offHour);
        section.Controls.Add(_scheduleTimes);

        _onHour.ValueChanged += async (_, _) =>
        {
            if (_updating)
                return;

            HardwareSettings.EyeCareOnHour = _onHour.Value;
            var generation = ++_scheduleGeneration;
            if (await _eyeCare.RefreshScheduleAsync() is { } outcome
                && !IsDisposed && generation == _scheduleGeneration)
                ShowOutcome(_scheduleStatus, outcome, false);
        };
        _offHour.ValueChanged += async (_, _) =>
        {
            if (_updating)
                return;

            HardwareSettings.EyeCareOffHour = _offHour.Value;
            var generation = ++_scheduleGeneration;
            if (await _eyeCare.RefreshScheduleAsync() is { } outcome
                && !IsDisposed && generation == _scheduleGeneration)
                ShowOutcome(_scheduleStatus, outcome, false);
        };

        _scheduleStatus = CreateStatusLabel();
        section.Controls.Add(_scheduleStatus);

        if (PixelTransformation.IsAvailable())
        {
            var modes = CreateSection(
                L.T("Режимы экрана", "Screen modes", "显示模式"),
                L.T("Бумажные тона или чуть более мягкий цвет.",
                    "Paper tones, or slightly softer colour.",
                    "让画面接近纸张，或略微柔和。"),
                PanelIcon.Palette);

            var modeChoices = new List<RadioButton>();
            _modeStatus = CreateStatusLabel();
            foreach (var (mode, russian, english, chinese) in new[]
                     {
                         (EyeCareColorMode.Off, "Выключено", "Off", "关闭"),
                         (EyeCareColorMode.Ebook, "Электронная книга", "E-book", "电子书"),
                         (EyeCareColorMode.Comfort, "Комфортный показ", "Comfort display", "舒视显示")
                     })
            {
                var value = mode;
                var button = CreateChoice(L.T(russian, english, chinese));
                button.CheckedChanged += async (_, _) =>
                {
                    if (_updating || !button.Checked)
                        return;

                    var generation = ++_colorModeGeneration;
                    if (await _eyeCare.SetColorModeAsync(value) is { } outcome
                        && !IsDisposed && generation == _colorModeGeneration)
                    {
                        ShowOutcome(_modeStatus!, outcome, true);
                        SyncColorModes();
                    }
                };
                _modeButtons.Add((mode, button));
                modeChoices.Add(button);
            }

            // The section title already names the choice; a caption column would only take
            // width from three labels that are not short in Russian.
            modes.Controls.Add(CreateChoiceGroup(modeChoices));
            modes.Controls.Add(_modeStatus);
        }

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
                "接通电源或电量高于 60% 时生效。"),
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
        // The whole row, not only the steppers: the captions used to stay at full contrast
        // next to controls that could not be used.
        _scheduleTimes.Enabled = enabled;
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
            SetStatus(label, error, AppTheme.Danger);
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
}
