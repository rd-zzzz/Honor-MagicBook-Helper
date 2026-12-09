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
    private readonly CheckBox? _ebook;
    private readonly CheckBox? _comfort;

    private readonly CheckBox _scheduleEnabled;
    private readonly HourStepper _onHour;
    private readonly HourStepper _offHour;
    private readonly Label _status;
    private readonly Label _scheduleStatus;
    // Not readonly: the card is built by a method the constructor calls, and a readonly
    // field cannot be assigned there. It is assigned exactly once.
    private Label _windowsThemeStatus = null!;
    private readonly List<(bool Dark, RadioButton Button)> _windowsThemes = [];
    private bool _updating;

    internal EyeCarePage(ControlPanelForm owner) : base(owner)
    {
        _eyeCare = owner.EyeCare;

        BuildHeader(
            L.T("Экран и зрение", "Display & eye comfort", "屏幕与护眼"),
            L.T("Тёплый экран, ритм подсветки и режимы чтения — без драйверов и без прав администратора.",
                "A warmer screen, a backlight rhythm and reading modes - without extra drivers or administrator rights.",
                "暖色屏幕、背光律动与阅读模式，无需额外驱动和管理员权限。"));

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

        if (PixelTransformation.IsAvailable())
        {
            var modes = CreateSection(
                L.T("Режимы экрана", "Screen modes", "显示模式"),
                L.T("Электронная книга переводит экран в бумажные тона, комфортный показ слегка приглушает цвет. Оба режима меняют одну и ту же таблицу цветов, поэтому включается только один.",
                    "E-book turns the screen to paper tones, comfort display softens the colour a little. Both program the same colour table, so only one can be on.",
                    "电子书把画面转成纸质色调，舒视显示略微柔和色彩。两者改写同一张颜色表，因此只能开启其中一个。"),
                out var modeStatus, PanelIcon.Backlight);

            _ebook = CreateSwitch(
                L.T("Режим электронной книги", "E-book mode", "电子书模式"), PanelIcon.BacklightOff);
            _ebook.CheckedChanged += (_, _) =>
            {
                if (_updating)
                    return;

                ShowOutcome(modeStatus,
                    _eyeCare.SetColorMode(_ebook.Checked ? EyeCareColorMode.Ebook : EyeCareColorMode.Off),
                    true);
                SyncColorSwitches();
            };
            modes.Controls.Add(_ebook);

            _comfort = CreateSwitch(
                L.T("Комфортный показ", "Comfort display", "舒视显示"), PanelIcon.BacklightLow);
            _comfort.CheckedChanged += (_, _) =>
            {
                if (_updating)
                    return;

                ShowOutcome(modeStatus,
                    _eyeCare.SetColorMode(_comfort.Checked ? EyeCareColorMode.Comfort : EyeCareColorMode.Off),
                    true);
                SyncColorSwitches();
            };
            modes.Controls.Add(_comfort);

        }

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
            ShowOutcome(_scheduleStatus, _eyeCare.RefreshSchedule(), false);
        };
        _offHour.ValueChanged += (_, _) =>
        {
            if (_updating)
                return;

            HardwareSettings.EyeCareOffHour = _offHour.Value;
            ShowOutcome(_scheduleStatus, _eyeCare.RefreshSchedule(), false);
        };

        BuildWindowsThemeSection();
    }

    /// <summary>
    /// Windows' own light and dark mode - a different setting from this panel's theme.
    /// It belongs here rather than on the settings page because it is about how the screen
    /// looks, not about how this application looks. The two buttons mirror the Windows page
    /// it drives: Settings → Personalization → Colors.
    /// </summary>
    private void BuildWindowsThemeSection()
    {
        var section = CreateSection(
            L.T("Тема Windows", "Windows theme", "Windows 主题"),
            L.T("Меняет оформление самой Windows: панель задач, меню «Пуск» и приложения. На оформление этой панели не влияет.",
                "Changes Windows itself: the taskbar, the Start menu and the applications. It does not change the look of this panel.",
                "改变 Windows 本身的外观：任务栏、开始菜单和其它应用。不影响这个面板的外观。"),
            out var status, PanelIcon.Theme);
        _windowsThemeStatus = status;

        var choices = new List<RadioButton>();
        foreach (var (dark, russian, english, chinese, icon) in new[]
                 {
                     (true, "Тёмная", "Dark", "深色", PanelIcon.Moon),
                     (false, "Светлая", "Light", "浅色", PanelIcon.Sun)
                 })
        {
            var button = CreateChoice(L.T(russian, english, chinese), icon: icon);
            button.CheckedChanged += (_, _) =>
            {
                if (_updating || !button.Checked)
                    return;

                ApplyWindowsTheme(dark);
            };
            _windowsThemes.Add((dark, button));
            choices.Add(button);
        }

        section.Controls.Add(CreateChoiceGroup(choices));
    }

    private void ApplyWindowsTheme(bool dark)
    {
        try
        {
            if (SystemTheme.IsDark == dark)
                return;

            SystemTheme.SetDark(dark);
            SetApplied(_windowsThemeStatus);

            // When this panel follows the system, its own palette has to follow too -
            // otherwise the choice would repaint everything except the window it was made in.
            if (AppTheme.Mode == AppThemeMode.System && AppTheme.RefreshFromSystem())
                Owner.RebuildForAppearanceChange();
        }
        catch (Exception exception)
        {
            AppLog.Error("Windows theme switch failed", exception);
            SetStatus(_windowsThemeStatus, exception.Message, AppTheme.Warning);
            RefreshWindowsTheme();
        }
    }

    private void RefreshWindowsTheme()
    {
        var dark = SystemTheme.IsDark;
        foreach (var (value, button) in _windowsThemes)
            button.Checked = value == dark;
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
            SyncColorSwitches();

            var scheduled = HardwareSettings.EyeCareScheduleEnabled;
            _scheduleEnabled.Checked = scheduled;
            _onHour.Value = HardwareSettings.EyeCareOnHour;
            _offHour.Value = HardwareSettings.EyeCareOffHour;
            SetScheduleEditingEnabled(scheduled);

            RefreshWindowsTheme();
        }
        finally
        {
            _updating = false;
        }
    }

    /// <summary>Keeps the two switches showing the one stored value, without re-applying it.</summary>
    private void SyncColorSwitches()
    {
        var mode = HardwareSettings.EyeCareColorMode;
        var wasUpdating = _updating;
        _updating = true;
        try
        {
            if (_ebook is not null)
                _ebook.Checked = mode == EyeCareColorMode.Ebook;
            if (_comfort is not null)
                _comfort.Checked = mode == EyeCareColorMode.Comfort;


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
            SetStatus(label, colorMode
                ? L.T("Режим включён.", "Mode on.", "已切换到该模式。")
                : L.T("Включено.", "On.", "已开启。"), AppTheme.Accent);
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
