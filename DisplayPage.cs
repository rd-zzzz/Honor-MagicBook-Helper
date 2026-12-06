namespace HonorPCHelper;

/// <summary>
/// Дисплей: переключение частоты вслед за источником питания.
///
/// Если внутренний экран не определён (подключено несколько мониторов или
/// проекция), блок остаётся на месте, но недоступен, а причина написана
/// постоянно. В меню трея эта же фраза живёт в подсказке, и увидеть её можно
/// только наведя указатель; здесь её не нужно искать.
/// </summary>
internal sealed class DisplayPage : ControlPanelPage
{
    private readonly CheckBox _switch;
    private readonly CheckBox _skipFullScreen;
    private readonly Label _titleStatus;
    private readonly Label _modeLabel;
    private readonly Label _notice;
    // Создаётся в конце построения раздела, а обработчики выше на неё ссылаются.
    private Label _status = null!;
    private readonly List<(uint Rate, RadioButton Button)> _batteryRates = [];
    private readonly List<(uint Rate, RadioButton Button)> _acRates = [];
    private readonly Label _savedUnavailable;
    private bool _updating;

    internal DisplayPage(ControlPanelForm owner) : base(owner)
    {
        BuildHeader(
            L.T("Дисплей", "Display", "显示"),
            L.T("Частота обновления встроенного экрана при работе от батареи и от сети.",
                "Refresh rate of the internal display on battery and on AC power.",
                "设置电池供电和接通电源时的屏幕刷新率。"));

        var mode = RefreshRateController.Query();
        var rates = mode is { } current
            ? RefreshRateController.AvailableRates(current)
            : [];

        var section = CreateSection(
            L.T("Автоматическое переключение", "Automatic switching", "自动切换刷新率"),
            null,
            out _titleStatus);

        _notice = new Label
        {
            AutoSize = false,
            Height = LineHeight(AppTheme.LegendFont) * 2,
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Warning,
            BackColor = AppTheme.Background,
            Margin = new Padding(0, 0, 0, Owner.Scale(4))
        };
        section.Controls.Add(_notice);

        _switch = CreateCheckBox(L.T("Включить", "Enable", "启用"));
        _switch.CheckedChanged += (_, _) =>
        {
            if (_updating)
                return;
            HardwareSettings.RefreshRateSwitch = _switch.Checked;
            SetStatus(_status, L.T("Применено", "Applied", "已应用"), AppTheme.Accent);
            Owner.ApplyRefreshRateSetting();
        };
        section.Controls.Add(_switch);

        _modeLabel = new Label
        {
            AutoSize = false,
            Height = LineHeight(AppTheme.LegendFont),
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Muted,
            BackColor = AppTheme.Background,
            Margin = new Padding(0, 0, 0, Owner.Scale(6))
        };
        section.Controls.Add(_modeLabel);

        section.Controls.Add(CreateRateRow(
            L.T("От батареи", "On battery", "使用电池"), rates, _batteryRates,
            rate => HardwareSettings.BatteryRefreshRate = rate));

        section.Controls.Add(CreateRateRow(
            L.T("От сети", "On AC power", "接通电源"), rates, _acRates,
            rate => HardwareSettings.AcRefreshRate = rate));

        _savedUnavailable = new Label
        {
            AutoSize = false,
            Height = LineHeight(AppTheme.LegendFont),
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Muted,
            BackColor = AppTheme.Background,
            Margin = new Padding(0, 0, 0, Owner.Scale(2))
        };
        section.Controls.Add(_savedUnavailable);

        _skipFullScreen = CreateCheckBox(
            L.T("Не менять в полноэкранном режиме", "Skip in full screen", "全屏时跳过"));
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
            Margin = new Padding(Owner.Scale(18), 0, 0, Owner.Scale(6))
        });

        _status = CreateStatusLabel();
        section.Controls.Add(_status);

        ApplyAvailability(mode, rates);
        RefreshState();
    }

    private FlowLayoutPanel CreateRateRow(
        string caption, IReadOnlyList<uint> rates,
        List<(uint Rate, RadioButton Button)> target, Action<uint> save)
    {
        var row = CreateRow();
        row.Margin = new Padding(0, 0, 0, Owner.Scale(4));

        var label = new Label
        {
            Text = caption,
            Font = AppTheme.BaseFont,
            ForeColor = AppTheme.Foreground,
            AutoSize = false,
            Width = Owner.Scale(96),
            Height = Owner.Scale(34),
            TextAlign = ContentAlignment.MiddleLeft,
            Margin = new Padding(0, 0, Owner.Scale(4), 0)
        };
        row.Controls.Add(label);

        foreach (var rate in rates)
        {
            var value = rate;
            var button = CreateChoice($"{value} Hz", 84, 34);
            button.CheckedChanged += (_, _) =>
            {
                if (_updating || !button.Checked)
                    return;
                save(value);
                SetStatus(_status, L.T("Применено", "Applied", "已应用"), AppTheme.Accent);
                Owner.ApplyRefreshRateSetting();
            };
            target.Add((value, button));
            row.Controls.Add(button);
        }

        var container = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = AppTheme.Background,
            Margin = Padding.Empty
        };
        container.Controls.Add(row);
        return container;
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

        // Сохранённое значение может отсутствовать в списке доступных
        // (например, экран переключили в другое разрешение): тогда ни одна
        // кнопка не выбрана, и об этом сказано прямо.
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
