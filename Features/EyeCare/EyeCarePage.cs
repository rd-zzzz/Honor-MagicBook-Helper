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
    private readonly Control _scheduleRule;
    private readonly TableLayoutPanel _scheduleTimes;
    private readonly HourStepper _onHour;
    private readonly HourStepper _offHour;
    private Label _status = null!;
    private Label _scheduleStatus = null!;
    private Label? _modeStatus;
    private Card? _restoreProfileCard;
    private Label? _restoreProfileDescription;
    private FlatActionButton? _restoreProfileButton;
    private Label? _restoreProfileStatus;
    private bool _restoreProfileBusy;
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
            PanelIcon.Eye);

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
            {
                if (applied.Error is not null)
                    SetStatus(_status, applied.Error, AppTheme.Danger);
                else if (_naturalLight.Checked)
                    SetApplied(_status);
                else
                    SetStatus(_status, L.T("Природный свет выключен.", "Natural light is off.", "类自然光已关闭。"));
            }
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
        _scheduleRule = CreateSwitchRule();
        section.Controls.Add(_scheduleRule);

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
                L.T("Бумажные тона или мягкий цвет.",
                    "Paper tones or softer colour.",
                    "让画面接近纸张或更柔和。"),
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

            // Shown whenever the Intel 3D LUT is available and the OEM HonorNative.icc profile
            // itself is missing (including when EDID chromaticity provides an approximate fallback).
            if (!DisplayColorProfile.HasNativeIccPrimaries())
                BuildBiosColorRestoreSection();
        }

        _eyeCare.ScheduleBoundaryChanged += OnScheduleBoundaryChanged;
        RefreshState();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _eyeCare.ScheduleBoundaryChanged -= OnScheduleBoundaryChanged;
        base.Dispose(disposing);
    }

    private void OnScheduleBoundaryChanged()
    {
        if (IsDisposed || !IsHandleCreated)
            return;
        try
        {
            BeginInvoke(() =>
            {
                if (!IsDisposed)
                    RefreshScheduleStatusLine();
            });
        }
        catch (InvalidOperationException)
        {
        }
    }

    private void RefreshScheduleStatusLine()
    {
        if (HardwareSettings.EyeCareEnabled
            && HardwareSettings.EyeCareScheduleEnabled
            && !EyeCareSchedule.IsActive(DateTime.Now, HardwareSettings.EyeCareOnHour, HardwareSettings.EyeCareOffHour))
        {
            SetStatus(_status, L.T(
                "Вне расписания, защита зрения временно не действует.",
                "Outside schedule; eye comfort is paused.",
                "当前不在定时区间内，护眼暂不生效。"));
        }
        else if (_status.Text.Length > 0 && HardwareSettings.EyeCareEnabled)
        {
            ShowOutcome(_status, new EyeCareOutcome(_eyeCare.IsApplied, _eyeCare.Error), false);
        }
    }

    private void BuildBiosColorRestoreSection()
    {
        var buttonText = L.T("Восстановить из BIOS", "Restore from BIOS", "从 BIOS 恢复");
        var button = CreateActionButton(
            buttonText,
            ActionButtonWidth(buttonText),
            variant: ActionButtonVariant.Secondary,
            icon: PanelIcon.Restore);
        button.Click += async (_, _) => await RestoreBiosColorProfileAsync();
        _restoreProfileButton = button;

        _restoreProfileCard = CreateSectionWithAction(
            L.T("Заводской профиль цвета", "Factory colour profile", "出厂校色文件"),
            L.T("Без него цветовые режимы скрыты. Можно восстановить из BIOS.",
                "Colour modes are hidden without it. Try restoring from BIOS.",
                "缺失时色彩模式不可用，可尝试从 BIOS 恢复。"),
            button,
            out _restoreProfileDescription,
            PanelIcon.Restore,
            bottomMargin: Owner.Scale(Metrics.Space4));

        _restoreProfileStatus = CreateStatusLabel();
        _restoreProfileCard.Controls.Add(_restoreProfileStatus);
    }

    private async Task RestoreBiosColorProfileAsync()
    {
        if (_restoreProfileBusy || _restoreProfileButton is null || _restoreProfileStatus is null)
            return;

        _restoreProfileBusy = true;
        _restoreProfileButton.Enabled = false;
        SetBusy(_restoreProfileStatus, L.T("Восстанавливается…", "Restoring…", "正在恢复…"));
        try
        {
            var (outcome, error) = await HardwareCommand.ApplyInlineAsync(
                PrivilegedHardware.TryRunBiosColorProfileRestoreTaskAsync,
                BiosColorCalibration.RestoreInteractiveArgument,
                "restore");
            if (IsDisposed)
                return;

            if (outcome == HardwareApplyOutcome.Applied)
            {
                DisplayColorProfile.InvalidateCache();
                if (DisplayColorProfile.HasNativeIccPrimaries())
                {
                    _restoreProfileButton.Visible = false;
                    if (_restoreProfileDescription is not null)
                    {
                        _restoreProfileDescription.Text = L.T(
                            "Восстановлено. Цветовые режимы теперь доступны.",
                            "Restored. Colour modes are now available.",
                            "已恢复，色彩模式现已可用。");
                        _restoreProfileDescription.ForeColor = AppTheme.Accent;
                        SetStatus(_restoreProfileStatus, string.Empty);
                    }
                    else
                    {
                        SetStatus(_restoreProfileStatus, L.T(
                            "Восстановлено. Цветовые режимы теперь доступны.",
                            "Restored. Colour modes are now available.",
                            "已恢复，色彩模式现已可用。"), AppTheme.Accent);
                    }
                    _restoreProfileCard?.PerformLayout();
                    return;
                }

                SetStatus(_restoreProfileStatus, L.T(
                    "Файл восстановлен, но не прошёл проверку. Подробности в журнале.",
                    "The file was restored but could not be verified. See the log for details.",
                    "文件已写入但校验未通过，详情见日志。"), AppTheme.Danger);
                _restoreProfileButton.Enabled = true;
                return;
            }

            SetStatus(_restoreProfileStatus, DescribeOutcome(outcome, error),
                outcome == HardwareApplyOutcome.Declined ? null : AppTheme.Danger);
            _restoreProfileButton.Enabled = true;
        }
        finally
        {
            _restoreProfileBusy = false;
        }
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
                "Работает при яркости 53–92 % от сети или при заряде от 60 %.",
                "Active at 53–92% brightness on AC or at least 60% battery.",
                "亮度 53%–92% 且接通电源或电量 60% 以上生效。"),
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
        // Hide schedule parameters immediately when disabled so inactive steppers do not
        // hold blank vertical space; call Arrange explicitly because VisibleChanged does not
        // fire while the parent page is hidden.
        _scheduleRule.Visible = enabled;
        _scheduleTimes.Visible = enabled;
        (_scheduleTimes.Parent as Card)?.Arrange();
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
            ? L.T("Вне расписания, включится по времени.",
                "Outside the schedule, it will turn on by time.",
                "不在定时区间内，到时间会自动开启。")
            : L.T("Выключено.", "Off.", "已关闭。"));
    }
}
