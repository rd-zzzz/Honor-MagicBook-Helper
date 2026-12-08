namespace HonorMagicBookHelper;

/// <summary>
/// Display: switching the refresh rate to follow the power source.
///
/// If the internal display is not identified (several monitors connected or
/// projection is active), the section stays in place but is unavailable, and the reason is written
/// permanently. In the tray menu the same phrase lives in a tooltip, and it can only be seen
/// by hovering the pointer; here it does not have to be looked for.
/// </summary>
internal sealed class DisplayPage : ControlPanelPage
{
    private readonly CheckBox _switch;
    private readonly CheckBox _skipFullScreen;
    private readonly Label _titleStatus;
    private readonly Label _modeLabel;
    private readonly Label _notice;
    // Created at the end of building the section, while the handlers above already reference it.
    private Label _status = null!;
    private readonly List<(uint Rate, RadioButton Button)> _batteryRates = [];
    private readonly List<(uint Rate, RadioButton Button)> _acRates = [];
    private readonly Label _savedUnavailable;
    private bool _updating;

    internal DisplayPage(ControlPanelForm owner) : base(owner)
    {
        BuildHeader(
            L.T("Дисплей", "Display", "显示"),
            L.T("Частота обновления встроенного экрана.",
                "The refresh rate of the internal display.",
                "内置屏幕的刷新率。"));

        var mode = RefreshRateController.Query();
        var rates = mode is { } current
            ? RefreshRateController.AvailableRates(current)
            : [];

        var section = CreateSection(
            L.T("Автоматическое переключение", "Automatic switching", "自动切换刷新率"),
            null,
            out _titleStatus,
            PanelIcon.RefreshRate);

        _notice = new Label
        {
            AutoSize = false,
            Height = LineHeight(AppTheme.LegendFont) * 2,
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Warning,
            BackColor = AppTheme.Background,
            Margin = new Padding(0, 0, 0, Owner.Scale(Metrics.Space4))
        };
        section.Controls.Add(_notice);

        _switch = CreateSwitch(L.T("Включить", "Enable", "启用"), PanelIcon.RefreshRate);
        _switch.CheckedChanged += async (_, _) =>
        {
            if (_updating)
                return;
            HardwareSettings.RefreshRateSwitch = _switch.Checked;
            if (!_switch.Checked)
            {
                SetStatus(_status, L.T(
                    "Автоматическое переключение выключено.",
                    "Automatic switching is off.",
                    "自动切换已关闭。"));
                return;
            }
            await ApplyRefreshRateAsync();
        };
        section.Controls.Add(_switch);
        section.Controls.Add(CreateSwitchRule());

        _modeLabel = new Label
        {
            AutoSize = false,
            Height = LineHeight(AppTheme.LegendFont),
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Muted,
            BackColor = AppTheme.Background,
            Margin = new Padding(0, 0, 0, Owner.Scale(Metrics.Space6))
        };
        section.Controls.Add(_modeLabel);

        // With no rates there is nothing to put into a row, and an empty group would
        // still occupy its height: the page would show two captions with a blank strip
        // beside them. The notice above already says why the section is unavailable.
        if (rates.Count > 0)
        {
            section.Controls.Add(CreateRateRow(
                L.T("От батареи", "On battery", "使用电池"), PanelIcon.Battery, rates, _batteryRates,
                rate => HardwareSettings.BatteryRefreshRate = rate));

            section.Controls.Add(CreateRateRow(
                L.T("От сети", "On AC power", "接通电源"), PanelIcon.Plug, rates, _acRates,
                rate => HardwareSettings.AcRefreshRate = rate));
        }

        _savedUnavailable = new Label
        {
            AutoSize = false,
            Height = LineHeight(AppTheme.LegendFont),
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Muted,
            BackColor = AppTheme.Background,
            Margin = new Padding(0, 0, 0, Owner.Scale(Metrics.Space2))
        };
        section.Controls.Add(_savedUnavailable);

        _skipFullScreen = CreateCheckBox(
            L.T("Не менять в полноэкранном режиме", "Skip in full screen", "全屏时跳过"),
            PanelIcon.Fullscreen);
        _skipFullScreen.CheckedChanged += (_, _) =>
        {
            if (!_updating)
                HardwareSettings.SkipRefreshRateInFullScreen = _skipFullScreen.Checked;
        };
        section.Controls.Add(_skipFullScreen);

        section.Controls.Add(new Label
        {
            Text = L.T(
                "Игры и видео на весь экран сохраняют свою частоту.",
                "Full-screen games and video keep their refresh rate.",
                "全屏游戏或播放视频时保持当前刷新率。"),
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Muted,
            AutoSize = false,
            Height = LineHeight(AppTheme.LegendFont),
            // Indented to the label of the check box above it: icon, gap, box, gap.
            Margin = new Padding(Owner.Scale(Metrics.CheckBoxTextIndent), 0, 0, Owner.Scale(Metrics.Space6))
        });

        _status = CreateStatusLabel();
        section.Controls.Add(_status);

        ApplyAvailability(mode, rates);
        RefreshState();
    }

    /// <summary>
    /// Applies the saved choice and reports what actually happened. The service skips
    /// the switch when the feature is off, a full-screen application is in the way or
    /// the display is not the single internal one - claiming "applied" in those cases
    /// would leave a button that says one thing and a screen that does another.
    /// </summary>
    private async Task ApplyRefreshRateAsync()
    {
        var outcome = await Owner.ApplyRefreshRateSetting();
        if (IsDisposed)
            return;

        switch (outcome)
        {
            case RefreshRateApplyOutcome.Applied:
            case RefreshRateApplyOutcome.NoChange:
                SetApplied(_status);
                break;
            case RefreshRateApplyOutcome.Busy:
                SetStatus(_status, L.T(
                    "Переключение уже выполняется…",
                    "A switch is already in progress…",
                    "正在切换刷新率…"));
                break;
            case RefreshRateApplyOutcome.Failed:
                SetStatus(_status, L.T(
                    "Не удалось переключить частоту, подробности в журнале.",
                    "Could not switch the refresh rate. See the log for details.",
                    "无法切换刷新率，详情见日志。"), AppTheme.Warning);
                break;
            default:
                SetStatus(_status, L.T(
                    "Сохранено; частота изменится при следующем событии питания.",
                    "Saved; the rate will follow on the next power event.",
                    "已保存；将在下次电源变化时切换刷新率。"));
                break;
        }
    }

    private TableLayoutPanel CreateRateRow(
        string caption, PanelIcon icon, IReadOnlyList<uint> rates,
        List<(uint Rate, RadioButton Button)> target, Action<uint> save)
    {
        var choices = new List<RadioButton>();
        var slowest = rates.Count > 0 ? rates.Min() : 0;
        foreach (var rate in rates)
        {
            var value = rate;
            // One chevron for the lowest rate and two for everything above it: the row is
            // a scale, and the arrows say which end of it an option sits on.
            var button = CreateChoice(
                $"{value} Hz", null, null, value == slowest ? PanelIcon.SpeedSlow : PanelIcon.SpeedFast);
            button.CheckedChanged += async (_, _) =>
            {
                if (_updating || !button.Checked)
                    return;
                save(value);
                await ApplyRefreshRateAsync();
            };
            target.Add((value, button));
            choices.Add(button);
        }

        return CreateLabeledChoiceGroup(caption, choices, icon: icon);
    }

    private void ApplyAvailability(RefreshRateController.DisplayMode? mode, IReadOnlyList<uint> rates)
    {
        var available = mode is not null && rates.Count > 0;
        _switch.Enabled = available;
        _skipFullScreen.Enabled = available;
        foreach (var (_, button) in _batteryRates)
            button.Enabled = available;
        foreach (var (_, button) in _acRates)
            button.Enabled = available;

        if (mode is null)
        {
            _notice.Text = L.T(
                "Встроенный экран не найден (возможно, подключено несколько дисплеев). Частота не переключается.",
                "Internal display not found (more than one display may be connected). The refresh rate is left alone.",
                "未找到内置屏幕（可能连接了多个显示器），不会自动切换刷新率。");
        }
        else if (rates.Count == 0)
        {
            _notice.Text = L.T(
                "Экран не сообщил доступных частот в текущем разрешении.",
                "The display reported no available rates at the current resolution.",
                "屏幕未报告当前分辨率下可用的刷新率。");
        }
        else
        {
            _notice.Text = string.Empty;
        }
        _notice.Visible = _notice.Text.Length > 0;
    }

    internal override void RefreshState()
    {
        if (IsDisposed)
            return;

        _updating = true;
        _switch.Checked = HardwareSettings.RefreshRateSwitch;
        _skipFullScreen.Checked = HardwareSettings.SkipRefreshRateInFullScreen;

        var battery = HardwareSettings.BatteryRefreshRate;
        var ac = HardwareSettings.AcRefreshRate;
        foreach (var (rate, button) in _batteryRates)
            button.Checked = rate == battery;
        foreach (var (rate, button) in _acRates)
            button.Checked = rate == ac;
        _updating = false;

        var mode = RefreshRateController.Query();
        if (mode is { } display)
        {
            _titleStatus.Text = $"{display.Hertz} Hz";
            _modeLabel.Text = string.Format(
                L.T("Встроенный экран {0}×{1}, сейчас {2} Гц",
                    "Internal display {0}×{1}, currently {2} Hz",
                    "内置屏幕 {0}×{1}，当前 {2} Hz"),
                display.Width, display.Height, display.Hertz);
        }
        else
        {
            _titleStatus.Text = L.T("экран не найден", "no display", "未找到内置屏幕");
            _modeLabel.Text = string.Empty;
        }

        // The saved value may be missing from the list of available ones
        // (for example, the display was switched to another resolution): then no
        // button is selected, and this is said outright.
        var missing = new List<string>();
        if (_batteryRates.Count > 0 && _batteryRates.All(pair => pair.Rate != battery))
            missing.Add($"{L.T("от батареи", "on battery", "电池供电")} {battery} Hz");
        if (_acRates.Count > 0 && _acRates.All(pair => pair.Rate != ac))
            missing.Add($"{L.T("от сети", "on AC", "接通电源")} {ac} Hz");
        _savedUnavailable.Text = missing.Count == 0
            ? string.Empty
            : string.Format(
                L.T("Сохранённое значение сейчас недоступно: {0}.",
                    "The saved value is currently unavailable: {0}.",
                    "保存值当前不可用：{0}。"),
                string.Join(", ", missing));
    }
}
