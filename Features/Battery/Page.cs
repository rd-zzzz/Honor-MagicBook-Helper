namespace HonorMagicBookHelper;

using System.Diagnostics;
using System.Globalization;

/// <summary>
/// Power: the four charge limit modes and the high performance mode.
///
/// The charge limit is the setting that stays in the controller; performance mode is the
/// other power decision on this machine, and it has the same AC/battery constraints, so it
/// is the second card here instead of a page of its own. The condition card is the one
/// number that changes over months rather than minutes: the share of the design capacity a
/// full charge still holds.
/// </summary>
internal sealed class BatteryPage : ControlPanelPage
{
    private static readonly (BatteryProtectionMode Mode, PanelIcon Icon, string Ru, string En, string Zh, string RuSub, string EnSub, string ZhSub)[] Modes =
    [
        (BatteryProtectionMode.Disabled, PanelIcon.BatteryFull,
            "Отключено", "Off", "关闭",
            "до 100 %", "up to 100%", "充满至 100%"),
        (BatteryProtectionMode.Home, PanelIcon.Home,
            "Дом", "Home", "居家",
            "40–70 %", "40–70%", "40–70%"),
        (BatteryProtectionMode.Office, PanelIcon.Briefcase,
            "Офис", "Office", "办公",
            "70–90 %", "70–90%", "70–90%"),
        (BatteryProtectionMode.Travel, PanelIcon.Suitcase,
            "Путешествия", "Travel", "出行",
            "95–100 %", "95–100%", "95–100%")
    ];

    private readonly List<(BatteryProtectionMode Mode, RadioButton Button)> _buttons = [];
    private readonly Card _chargeCard;
    private readonly Label _titleStatus;
    private readonly RangeBar _rangeBar;
    private readonly InfoRow _conclusion;
    private readonly Button _oneTimeButton;
    private readonly Label _status;
    private Card? _batteryConditionSection;
    private Label _healthValue = null!;
    private Label _healthNote = null!;
    private Label _reportStatus = null!;
    private Button _reportButton = null!;
    private Button _enableDiagnosticsButton = null!;
    private Card? _performanceCard;
    private Label? _performanceHint;
    private Label? _performanceStatus;
    private Label? _performanceTitleStatus;
    private CheckBox? _performanceSwitch;
    private readonly List<(WindowsPowerMode Mode, RadioButton Button)> _powerModeButtons = [];
    private readonly List<(WindowsPowerMode Mode, RadioButton Button)> _batteryPowerModeButtons = [];
    private readonly List<(WindowsPowerMode Mode, RadioButton Button)> _acPowerModeButtons = [];
    private Label? _powerModeTitleStatus;
    private InfoRow? _powerPlanNote;
    private Button? _switchBalancedButton;
    private CheckBox? _powerModeAutoSwitch;
    private Control? _powerModeAutoPanel;
    private Label? _powerModeStatus;
    private readonly List<(int Percent, RadioButton Button)> _lowBatteryThresholds = [];
    private CheckBox _lowBatteryAlertSwitch = null!;
    private CheckBox _lowChargerAlertSwitch = null!;
    private Label _alertsStatus = null!;
    private Card? _lidOpenCard;
    private CheckBox? _lidOpenSwitch;
    private Label? _lidOpenStatus;
    private bool _lidOpenBusy;
    private bool _reportBusy;
    private bool _performanceBusy;
    private bool _updating;
    private bool _busy;
    private bool _probing;
    private bool _probePending;
    private int _probeGeneration;

    internal BatteryPage(ControlPanelForm owner) : base(owner)
    {
        BuildHeader(
            L.T("Батарея и производительность", "Battery & performance", "电池与性能"));

        var section = _chargeCard = CreateSection(
            L.T("Диапазон заряда", "Charge range", "充电范围"),
            L.T("Ограничение заряда продлевает срок службы батареи.",
                "Limiting the charge extends battery lifespan.",
                "限制充电上限，延长电池寿命。"),
            out _titleStatus, PanelIcon.Range);

        var choices = new List<RadioButton>();
        foreach (var (mode, icon, ru, en, zh, ruSub, enSub, zhSub) in Modes)
        {
            var button = CreateChoice(L.T(ru, en, zh), TintFor(mode), L.T(ruSub, enSub, zhSub), icon);
            button.CheckedChanged += (_, _) =>
            {
                if (!_updating && button.Checked)
                    _ = ApplyAsync(mode);
            };
            _buttons.Add((mode, button));
            choices.Add(button);
        }
        section.Controls.Add(CreateChoiceGroup(choices, Metrics.RowHeightWithSub));

        // The scale shows the same range as the button labels: "40–70 %"
        // in words and "40–70 %" on the axis - two different representations of the same fact.
        _rangeBar = new RangeBar
        {
            Height = AppTheme.LegendFont.Height * 2 + Owner.Scale(Metrics.RangeBarTopPadding),
            Margin = new Padding(0, Owner.Scale(Metrics.Space4), 0, Owner.Scale(Metrics.Space2))
        };
        section.Controls.Add(_rangeBar);

        _conclusion = CreateInfoRow(AppTheme.Accent);
        section.Controls.Add(_conclusion);

        var startOneTimeText = L.T("Зарядить до 100% один раз", "Charge to 100% once", "临时充满一次");
        var cancelOneTimeText = L.T("Отменить и вернуть лимит", "Cancel and restore limit", "取消临时充满");
        var oneTimeWidth = ActionButtonWidth(startOneTimeText, cancelOneTimeText);
        var oneTimeRow = CreateRow();
        _oneTimeButton = CreateActionButton(startOneTimeText, oneTimeWidth, icon: PanelIcon.BatteryFull);
        _oneTimeButton.Click += async (_, _) => await ToggleOneTimeFullChargeAsync();
        oneTimeRow.Controls.Add(_oneTimeButton);
        section.Controls.Add(oneTimeRow);

        _status = CreateStatusLabel();
        section.Controls.Add(_status);

        BuildPowerAlertsCard();
        var initialState = DeviceState.Read();
        _chargeCard.Visible = initialState.Controls.ShowCharge;
        if (initialState.HunterModeActive || PowerUnlockController.ShouldShowEntry(initialState.Capabilities))
            BuildPerformanceCard();
        if (WindowsPowerModeController.IsOverlaySupported)
            BuildWindowsPowerModeCard();
        if (LidOpenPowerOnController.IsSupported())
            BuildLidOpenPowerOnCard();
        BuildBatteryConditionCard();
    }

    /// <summary>
    /// Battery condition sits at the very bottom after all active charge, alert, performance,
    /// and power-on controls. The export button shares the reading row on the right so the
    /// card stays compact.
    /// </summary>
    private void BuildBatteryConditionCard()
    {
        var condition = CreateSection(
            L.T("Состояние батареи", "Battery condition", "电池健康"),
            null,
            PanelIcon.Battery);
        _batteryConditionSection = condition;

        var body = new Panel
        {
            AutoSize = false,
            BackColor = AppTheme.Card,
            Margin = Padding.Empty
        };

        _healthValue = new Label
        {
            Text = "—",
            Font = AppTheme.ValueFont,
            ForeColor = AppTheme.Foreground,
            BackColor = AppTheme.Card,
            AutoSize = false,
            Height = AppTheme.ValueFont.Height,
            Margin = Padding.Empty
        };
        body.Controls.Add(_healthValue);

        _healthNote = CreateDescription(string.Empty);
        _healthNote.Margin = Padding.Empty;
        body.Controls.Add(_healthNote);

        // The report is an export of this card: same numbers, plus the ones the card has
        // no room for (cycles, voltage, model). It sits on the right side of the reading row
        // rather than taking a separate line underneath.
        var reportText = L.T("Выгрузить отчёт", "Export report", "导出报告");
        var enableText = L.T("Включить службу диагностики и повторить", "Enable Diagnostic Policy Service and retry", "启用诊断策略服务并重试");

        _reportButton = CreateActionButton(reportText, ActionButtonWidth(reportText), icon: PanelIcon.Download);
        _reportButton.Margin = Padding.Empty;
        _reportButton.Click += async (_, _) => await ExportReportAsync();
        body.Controls.Add(_reportButton);

        void AlignBody()
        {
            var gap = Owner.Scale(Metrics.Space12);
            var space2 = Owner.Scale(Metrics.Space2);
            var leftWidth = Math.Max(
                Owner.Scale(Metrics.MinDescriptionWidth),
                body.ClientSize.Width - _reportButton.Width - gap);
            var noteMeasured = string.IsNullOrEmpty(_healthNote.Text)
                ? Size.Empty
                : TextRenderer.MeasureText(
                    _healthNote.Text, _healthNote.Font, new Size(leftWidth, int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.Left);
            var noteHeight = noteMeasured.Height > 0 ? noteMeasured.Height + space2 : 0;

            _healthValue.SetBounds(0, 0, leftWidth, AppTheme.ValueFont.Height);
            _healthNote.SetBounds(0, _healthValue.Bottom + space2, leftWidth, noteHeight);

            var leftBottom = noteHeight > 0 ? _healthNote.Bottom : _healthValue.Bottom;
            var targetHeight = Math.Max(leftBottom, _reportButton.Height);
            _reportButton.Location = new Point(
                Math.Max(0, body.ClientSize.Width - _reportButton.Width),
                Math.Max(0, (targetHeight - _reportButton.Height) / 2));
            if (body.Height != targetHeight)
                body.Height = targetHeight;
        }

        body.Resize += (_, _) => AlignBody();
        body.HandleCreated += (_, _) => AlignBody();
        _healthNote.TextChanged += (_, _) => AlignBody();
        AlignBody();
        condition.Controls.Add(body);

        _reportStatus = CreateStatusLabel();
        condition.Controls.Add(_reportStatus);

        // The one thing that stops the export, and the one the card can repair itself: when
        // the Diagnostic Policy Service is disabled, powercfg cannot start it and the report
        // fails with 0x422. The button is hidden until that state is read, and the change it
        // makes is spelled out in its confirmation - the application does not touch system
        // services on its own.
        _enableDiagnosticsButton = CreateActionButton(enableText, ActionButtonWidth(enableText), icon: PanelIcon.Restore);
        _enableDiagnosticsButton.Margin = new Padding(
            0, Owner.Scale(Metrics.Space4), Owner.Scale(Metrics.ActionButtonGap), 0);
        _enableDiagnosticsButton.Visible = false;
        _enableDiagnosticsButton.Click += async (_, _) => await EnableDiagnosticsAndRetryAsync();
        condition.Controls.Add(_enableDiagnosticsButton);
    }

    /// <summary>
    /// Firmware lid-open power-on switch. Only shown once the privileged sensor read confirms
    /// BIOS supports 0x1E06, so unsupported models never display a dead card.
    /// </summary>
    private void BuildLidOpenPowerOnCard()
    {
        var section = CreateSection(
            L.T("Включение при открытии крышки", "Power on when lid opens", "开盖开机"),
            L.T("Автоматически включает ноутбук при открытии экрана.",
                "Powers on the laptop automatically when the lid is opened.",
                "打开屏幕盖子时自动开机。"),
            PanelIcon.Power);

        _lidOpenCard = section;
        _lidOpenSwitch = CreateSwitch(
            L.T("Включать при открытии крышки", "Enable power on when lid opens", "启用开盖开机"),
            PanelIcon.Power);
        _lidOpenSwitch.CheckedChanged += (_, _) =>
        {
            if (!_updating && _lidOpenSwitch is not null)
                _ = ApplyLidOpenPowerOnAsync(_lidOpenSwitch.Checked);
        };
        section.Controls.Add(_lidOpenSwitch);

        _lidOpenStatus = CreateStatusLabel();
        section.Controls.Add(_lidOpenStatus);

        // When BIOS support is discovered lazily on the first sensor refresh, keep
        // Battery condition anchored at the very bottom of the page.
        if (_batteryConditionSection is not null)
            PlaceBefore(section, _batteryConditionSection);
    }

    private void RefreshLidOpenPowerOn(DeviceState state)
    {
        var supported = LidOpenPowerOnController.IsSupported();
        if (_lidOpenCard is not null)
            _lidOpenCard.Visible = supported;
        if (!supported)
            return;

        if (_lidOpenSwitch is null)
            BuildLidOpenPowerOnCard();

        if (_lidOpenSwitch is null)
            return;

        _updating = true;
        _lidOpenSwitch.Enabled = !_lidOpenBusy;
        if (!_lidOpenBusy && state.LidOpenPowerOn is { } enabled)
            _lidOpenSwitch.Checked = enabled;
        _updating = false;
    }

    private async Task ApplyLidOpenPowerOnAsync(bool enabled)
    {
        if (_lidOpenBusy || _lidOpenSwitch is null || _lidOpenStatus is null || !LidOpenPowerOnController.IsSupported())
            return;

        var previous = HardwareSettings.LidOpenPowerOn;
        _lidOpenBusy = true;
        _lidOpenSwitch.Enabled = false;
        SetBusy(_lidOpenStatus, L.T("Применяется…", "Applying…", "正在应用…"));

        var (outcome, error) = await BatteryApplyService.ApplyLidOpenPowerOnAsync(enabled);
        _lidOpenBusy = false;

        if (IsDisposed)
            return;

        _lidOpenSwitch.Enabled = true;
        if (outcome == HardwareApplyOutcome.Applied)
        {
            SetApplied(_lidOpenStatus);
            RefreshLidOpenPowerOn(DeviceState.Read());
            return;
        }

        SetStatus(_lidOpenStatus, DescribeOutcome(outcome, error),
            outcome == HardwareApplyOutcome.Declined ? null : AppTheme.Danger);
        if (previous is { } rollback)
        {
            _updating = true;
            _lidOpenSwitch.Checked = rollback;
            _updating = false;
        }
    }

    /// <summary>
    /// High performance mode. It used to be a page with one switch; it is the other half
    /// of the power decision, and it shares the page's AC and charge constraints.
    /// </summary>
    private void BuildPerformanceCard()
    {
        var section = CreateSection(
            L.T("Высокая производительность", "High performance", "高性能模式"),
            L.T("Выше мощность процессора, громче вентиляторы, включает режим производительности Windows.",
                "More processor power, louder fans, and Windows Best performance.",
                "性能更强，风扇更响，并联动 Windows 最佳性能。"),
            out _performanceTitleStatus,
            PanelIcon.Bolt);

        _performanceCard = section;
        _performanceSwitch = CreateSwitch(
            L.T("Включить высокую производительность", "Enable high performance", "启用高性能模式"),
            PanelIcon.Power);
        _performanceSwitch.CheckedChanged += (_, _) =>
        {
            if (!_updating)
                _ = ApplyPerformanceAsync(_performanceSwitch.Checked);
        };
        section.Controls.Add(_performanceSwitch);

        _performanceHint = new Label
        {
            AutoSize = false,
            Height = LineHeight(AppTheme.LegendFont),
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Muted,
            BackColor = AppTheme.Card,
            Margin = new Padding(0, 0, 0, 0)
        };
        section.Controls.Add(_performanceHint);

        _performanceStatus = CreateStatusLabel();
        section.Controls.Add(_performanceStatus);

        if (_batteryConditionSection is not null)
            PlaceBefore(section, _batteryConditionSection);
    }

    private void BuildWindowsPowerModeCard()
    {
        var section = CreateSection(
            L.T("Режим питания Windows", "Windows power mode", "Windows 电源模式"),
            L.T("Если BIOS поддерживает высокую производительность, режим максимальной производительности включает её.",
                "Best performance also enables BIOS high performance when supported.",
                "选择最佳性能时，支持高性能模式的机型会同步开启该模式。"),
            out var titleStatus,
            PanelIcon.Power);
        _powerModeTitleStatus = titleStatus;

        _powerPlanNote = CreateInfoRow(AppTheme.Caution);
        _powerPlanNote.Visible = false;
        section.Controls.Add(_powerPlanNote);

        var switchBalancedText = L.T("Переключить на «Сбалансированную»", "Switch to Balanced plan", "切回平衡电源计划");
        var balancedRow = CreateRow();
        _switchBalancedButton = CreateActionButton(
            switchBalancedText, ActionButtonWidth(switchBalancedText), icon: PanelIcon.Restore);
        _switchBalancedButton.Visible = false;
        _switchBalancedButton.Click += async (_, _) =>
        {
            if (_performanceBusy)
                return;
            if (!WindowsPowerModeController.TrySwitchToBalancedScheme())
            {
                SetStatus(_powerModeStatus!, L.T(
                    "Не удалось переключить схему питания.",
                    "Could not switch the power plan.",
                    "无法切换电源计划。"), AppTheme.Danger);
                RefreshWindowsPowerMode();
                return;
            }

            if (HardwareSettings.WindowsPowerModeAutoSwitch)
            {
                await ApplyAutoSwitchFromPanelAsync("balanced");
            }
            else if (HardwareSettings.PerformanceModeActive)
            {
                if (WindowsPowerModeService.SyncForPerformanceMode(true, "balanced"))
                    SetApplied(_powerModeStatus!);
                else
                    SetStatus(_powerModeStatus!, PerformanceApplyService.PowerModeSyncError(), AppTheme.Danger);
                RefreshWindowsPowerMode();
            }
            else
            {
                SetApplied(_powerModeStatus!);
                RefreshWindowsPowerMode();
            }
        };
        balancedRow.Controls.Add(_switchBalancedButton);
        section.Controls.Add(balancedRow);

        var currentChoices = BuildPowerModeChoices(_powerModeButtons, mode =>
            _ = ApplyWindowsPowerModeAsync(mode, "panel"), includeBestPerformance: true);
        section.Controls.Add(CreateChoiceGroup(currentChoices));

        section.Controls.Add(CreateRule());

        _powerModeAutoSwitch = CreateSwitch(
            L.T("Переключать при смене питания", "Switch automatically on AC / battery", "插拔电源时自动切换"),
            PanelIcon.Plug);
        _powerModeAutoSwitch.CheckedChanged += async (_, _) =>
        {
            if (_updating)
                return;
            if (_performanceBusy)
            {
                RefreshWindowsPowerMode();
                return;
            }

            HardwareSettings.WindowsPowerModeAutoSwitch = _powerModeAutoSwitch.Checked;
            if (_powerModeAutoSwitch.Checked)
            {
                await ApplyAutoSwitchFromPanelAsync("panel");
            }
            else
            {
                SetApplied(_powerModeStatus!);
                RefreshWindowsPowerMode();
            }
        };
        section.Controls.Add(_powerModeAutoSwitch);

        var autoPanel = new VerticalStack { BackColor = AppTheme.Card };
        var batteryChoices = BuildPowerModeChoices(
            _batteryPowerModeButtons,
            mode => _ = ApplyAutoRuleChoiceAsync(mode, isAc: false),
            includeBestPerformance: false);
        autoPanel.Controls.Add(CreateLabeledChoiceGroup(
            L.T("От батареи", "On battery", "电池供电"), batteryChoices));

        var acChoices = BuildPowerModeChoices(
            _acPowerModeButtons,
            mode => _ = ApplyAutoRuleChoiceAsync(mode, isAc: true),
            includeBestPerformance: true);
        autoPanel.Controls.Add(CreateLabeledChoiceGroup(
            L.T("От сети", "On AC power", "接通电源"), acChoices));

        _powerModeAutoPanel = autoPanel;
        section.Controls.Add(autoPanel);

        _powerModeStatus = CreateStatusLabel();
        section.Controls.Add(_powerModeStatus);
    }

    private void BuildPowerAlertsCard()
    {
        var section = CreateSection(
            L.T("Уведомления о питании", "Battery & power alerts", "电量与供电提醒"),
            null,
            PanelIcon.Notifications);

        _lowBatteryAlertSwitch = CreateSwitch(
            L.T("Предупреждать о низком заряде", "Low battery alert", "低电量提醒"),
            PanelIcon.Battery);
        _lowBatteryAlertSwitch.CheckedChanged += (_, _) =>
        {
            if (_updating)
                return;

            HardwareSettings.LowBatteryAlertEnabled = _lowBatteryAlertSwitch.Checked;
            SetApplied(_alertsStatus);
            RefreshPowerAlerts();
        };
        section.Controls.Add(_lowBatteryAlertSwitch);

        var thresholdChoices = new List<RadioButton>();
        foreach (var threshold in new[] { 15, 20, 25 })
        {
            var value = threshold;
            var button = CreateChoice($"{value}%");
            button.CheckedChanged += (_, _) =>
            {
                if (_updating || !button.Checked)
                    return;

                HardwareSettings.LowBatteryAlertPercent = value;
                SetApplied(_alertsStatus);
            };
            _lowBatteryThresholds.Add((value, button));
            thresholdChoices.Add(button);
        }
        section.Controls.Add(CreateLabeledChoiceGroup(
            L.T("Порог заряда", "Threshold", "提醒阈值"), thresholdChoices));

        section.Controls.Add(CreateRule());

        _lowChargerAlertSwitch = CreateSwitch(
            L.T("Предупреждать о слабой зарядке", "Alert when charger power is insufficient", "充电器功率不足时提醒"),
            PanelIcon.Plug);
        _lowChargerAlertSwitch.CheckedChanged += (_, _) =>
        {
            if (_updating)
                return;

            HardwareSettings.LowPowerChargerAlertEnabled = _lowChargerAlertSwitch.Checked;
            SetApplied(_alertsStatus);
        };
        section.Controls.Add(_lowChargerAlertSwitch);

        section.Controls.Add(CreateDescription(L.T(
            "Проверяет мощность один раз при подключении или запуске от сети и предупреждает, если её не хватает.",
            "Checks once when plugging in or booting on AC, and alerts if power is low or the battery still drains.",
            "插入充电器或接电开机时检测一次，功率偏低或仍持续掉电时提醒。")));

        _alertsStatus = CreateStatusLabel();
        section.Controls.Add(_alertsStatus);
    }

    private void RefreshPowerAlerts()
    {
        _updating = true;
        var lowEnabled = HardwareSettings.LowBatteryAlertEnabled;
        _lowBatteryAlertSwitch.Checked = lowEnabled;
        var threshold = HardwareSettings.LowBatteryAlertPercent;
        foreach (var (percent, button) in _lowBatteryThresholds)
        {
            button.Enabled = lowEnabled;
            button.Checked = percent == threshold;
        }
        _lowChargerAlertSwitch.Checked = HardwareSettings.LowPowerChargerAlertEnabled;
        _updating = false;
    }

    private List<RadioButton> BuildPowerModeChoices(
        List<(WindowsPowerMode Mode, RadioButton Button)> target,
        Action<WindowsPowerMode> onSelected,
        bool includeBestPerformance)
    {
        var choices = new List<RadioButton>();
        var items = includeBestPerformance
            ? new[]
              {
                  (WindowsPowerMode.BestPowerEfficiency, Tone.Accent),
                  (WindowsPowerMode.Balanced, Tone.Info),
                  (WindowsPowerMode.BestPerformance, Tone.Accent)
              }
            : new[]
              {
                  (WindowsPowerMode.BestPowerEfficiency, Tone.Accent),
                  (WindowsPowerMode.Balanced, Tone.Info)
              };
        foreach (var (mode, tone) in items)
        {
            var value = mode;
            var button = CreateChoice(WindowsPowerModeController.ModeName(value), tone);
            button.CheckedChanged += (_, _) =>
            {
                if (!_updating && button.Checked)
                    onSelected(value);
            };
            target.Add((value, button));
            choices.Add(button);
        }
        return choices;
    }

    private void RefreshWindowsPowerMode()
    {
        if (_powerModeTitleStatus is null)
            return;

        var activeScheme = WindowsPowerModeController.GetActiveScheme();
        var isBalanced = activeScheme == WindowsPowerModeController.BalancedSchemeGuid;
        var currentMode = WindowsPowerModeController.GetCurrentMode();
        var hunterActive = HardwareSettings.HunterModeActive;

        if (!isBalanced)
        {
            var planName = activeScheme is { } id
                ? WindowsPowerModeController.GetActiveSchemeName(id) ?? L.T("Другая схема", "Custom plan", "自定义计划")
                : L.T("Другая схема", "Custom plan", "自定义计划");
            _powerModeTitleStatus.Text = planName;
            _powerPlanNote!.SetText(string.Format(
                L.T("Сейчас активна схема «{0}». Режим питания работает только в «Сбалансированной».",
                    "Active plan is {0}. Power mode only takes effect on the Balanced plan.",
                    "当前计划为「{0}」，切回「平衡」后电源模式才会生效。"),
                planName));
            _powerPlanNote.Visible = true;
            _switchBalancedButton!.Visible = true;
        }
        else
        {
            _powerModeTitleStatus.Text = currentMode is { } mode
                ? WindowsPowerModeController.ModeName(mode)
                : string.Empty;
            _powerPlanNote!.Visible = false;
            _switchBalancedButton!.Visible = false;
        }

        _updating = true;
        foreach (var (mode, button) in _powerModeButtons)
        {
            button.Enabled = isBalanced && !_performanceBusy
                && !(mode == WindowsPowerMode.BestPerformance && hunterActive);
            if (!_performanceBusy)
                button.Checked = isBalanced && currentMode == mode;
        }

        if (_switchBalancedButton is not null)
            _switchBalancedButton.Enabled = !_performanceBusy;

        var auto = HardwareSettings.WindowsPowerModeAutoSwitch;
        _powerModeAutoSwitch!.Enabled = !_performanceBusy;
        _powerModeAutoSwitch.Checked = auto;
        _powerModeAutoPanel!.Visible = auto;
        var onBattery = HardwareSettings.WindowsPowerModeOnBattery;
        foreach (var (mode, button) in _batteryPowerModeButtons)
        {
            button.Enabled = !_performanceBusy;
            button.Checked = mode == onBattery;
        }
        var onAc = HardwareSettings.WindowsPowerModeOnAc;
        foreach (var (mode, button) in _acPowerModeButtons)
        {
            button.Enabled = !_performanceBusy;
            button.Checked = mode == onAc;
        }
        _updating = false;
    }

    /// <summary>
    /// Tone of the selected mode: grey for "off" and accent for every active preset.
    /// Office and Travel used to differ from Home, which made one row look like two kinds
    /// of choice. Only the border is tinted.
    /// </summary>
    private static Tone TintFor(BatteryProtectionMode mode) => mode switch
    {
        BatteryProtectionMode.Disabled => Tone.Muted,
        BatteryProtectionMode.Home => Tone.Accent,
        BatteryProtectionMode.Office => Tone.Accent,
        _ => Tone.Accent
    };

    internal override void RefreshState()
    {
        if (IsDisposed)
            return;

        var state = DeviceState.Read();
        // Performance first: the charge block below returns early when the controller does
        // not answer, and the performance switch must still show its own state.
        RefreshPerformance(state);
        RefreshWindowsPowerMode();
        RefreshPowerAlerts();
        RefreshLidOpenPowerOn(state);

        var power = SystemInformation.PowerStatus;
        var percentValue = DeviceState.BatteryPercent(power);
        var percent = percentValue is { } value ? $"{value}%" : "—";
        _titleStatus.Text = $"{percent} · {PowerWord(power)}";
        _rangeBar.SetMarker(percentValue);
        _ = RefreshBatteryAndDiagnosticsAsync();

        if (_busy)
            return;

        _chargeCard.Visible = state.Controls.ShowCharge;
        _updating = true;
        foreach (var (mode, button) in _buttons)
            button.Checked = state.BatteryMode == mode;
        _updating = false;

        var oneTimeRestore = HardwareSettings.OneTimeFullChargeRestoreMode;
        if (oneTimeRestore is { } restoreMode
            && state.BatteryMode is null or BatteryProtectionMode.Disabled)
        {
            _oneTimeButton.Text = L.T("Отменить и вернуть лимит", "Cancel and restore limit", "取消临时充满");
            _oneTimeButton.Visible = true;
            _rangeBar.Visible = true;
            _rangeBar.SetRange(0, 100);
            _conclusion.BarColor = AppTheme.Caution;
            _conclusion.SetText(string.Format(
                L.T("Временный заряд до 100% · вернёт «{0}» после отключения питания или перезагрузки",
                    "Charging to 100% once · restores {0} when unplugged or restarted",
                    "临时充满至 100% · 拔掉电源或下次开机后恢复为{0}"),
                ModeName(restoreMode)));
            return;
        }

        _oneTimeButton.Text = L.T("Зарядить до 100% один раз", "Charge to 100% once", "临时充满一次");
        _oneTimeButton.Visible = state.BatteryMode is not null and not BatteryProtectionMode.Disabled;

        if (state.BatteryMode is null)
        {
            _rangeBar.Visible = false;
            _conclusion.BarColor = AppTheme.Muted;
            _conclusion.SetText(L.T(
                "Текущий режим не прочитан.",
                "The current mode could not be read.",
                "未读取到当前模式。"));
            return;
        }

        var range = state.ChargeStart.HasValue && state.ChargeEnd.HasValue
            ? (Start: state.ChargeStart.Value, End: state.ChargeEnd.Value, Nominal: false)
            : DeviceState.NominalRange(state.BatteryMode) is { } nominal
                ? (Start: nominal.Start, End: nominal.End, Nominal: true)
                : (Start: 0, End: 100, Nominal: true);

        _rangeBar.Visible = true;
        _rangeBar.SetRange(range.Start, range.End);
        // The bar takes the colour of the selected mode, the same tint the option's
        // border has: the line is the answer to "what is the charge doing", not a caption.
        _conclusion.BarColor = AppTheme.ToneColor(TintFor(state.BatteryMode.Value));

        var text = string.Format(
            L.T("{0} · заряд до {1}%",
                "{0} · charge stops at {1}%",
                "{0} · 充至 {1}% 停止"),
            ModeName(state.BatteryMode), range.End);
        if (range.Nominal)
            text += L.T(" · номинал", " · nominal", " · 标称");
        _conclusion.SetText(text);
    }

    /// <summary>
    /// The switch, its hint and its title value in one place: HUNTER mode is owned by
    /// PC Manager, so the switch is shown but cannot be operated.
    /// </summary>
    private void RefreshPerformance(DeviceState state)
    {
        var shouldShow = state.HunterModeActive || PowerUnlockController.ShouldShowEntry(state.Capabilities);
        if (_performanceCard is not null)
            _performanceCard.Visible = shouldShow;
        if (!shouldShow)
            return;

        if (_performanceSwitch is null)
            BuildPerformanceCard();

        if (_performanceSwitch is null || _performanceTitleStatus is null || _performanceHint is null)
            return;

        _updating = true;
        if (state.HunterModeActive)
        {
            _performanceSwitch.Checked = false;
            _performanceSwitch.Enabled = false;
            _performanceTitleStatus.Text = "HUNTER";
            _performanceHint.Text = L.T(
                "Включён HUNTER, режимом управляет HONOR PC Manager.",
                "HUNTER is active, controlled by HONOR PC Manager.",
                "已进入 HUNTER 模式，由电脑管家控制。");
        }
        else
        {
            var canWrite = PowerUnlockController.CanWrite(state.Capabilities);
            _performanceSwitch.Enabled = !_performanceBusy && PowerUnlockController.ShouldShowEntry(state.Capabilities);
            if (!_performanceBusy)
                _performanceSwitch.Checked = state.PerformanceModeActive;
            _performanceTitleStatus.Text = state.PerformanceModeActive
                ? L.T("Высокая", "High", "高性能")
                : L.T("Обычный", "Standard", "标准");
            _performanceHint.Text = canWrite
                ? L.T(
                    "Также переключается клавишами Fn+P.",
                    "Also toggled with Fn+P.",
                    "也可按 Fn+P 切换。")
                : L.T(
                    "Не удалось прочитать режим. Нажмите переключатель, чтобы повторить.",
                    "Could not read the mode. Use the switch to retry.",
                    "未能读取性能模式，点击开关重试。");
        }
        _updating = false;
    }

    private async Task ApplyPerformanceAsync(bool enabled)
    {
        if (_performanceBusy || _performanceSwitch is null || _performanceStatus is null)
            return;

        var capabilities = DeviceState.Read().Capabilities;
        if (!PowerUnlockController.ShouldShowEntry(capabilities))
        {
            _updating = true;
            _performanceSwitch.Checked = HardwareSettings.PerformanceModeActive;
            _updating = false;
            SetStatus(_performanceStatus, PowerUnlockController.WriteUnavailableError(capabilities), AppTheme.Danger);
            return;
        }

        if (enabled && !PerformanceModePolicy.CanEnable(out var reason))
        {
            // The tray menu shows a dialog here because a menu cannot hold a line of text;
            // the card has room, so the reason stays inline and the layout does not move.
            _updating = true;
            _performanceSwitch.Checked = false;
            _updating = false;
            SetStatus(_performanceStatus, reason, AppTheme.Danger);
            return;
        }

        await ApplyPerformanceBindingAsync(
            enabled,
            targetWindowsMode: null,
            _performanceStatus,
            _powerModeStatus,
            "panel");
    }

    private async Task ApplyWindowsPowerModeAsync(WindowsPowerMode target, string trigger, bool manual = true)
    {
        if (_performanceBusy || _powerModeStatus is null)
            return;

        if (target == WindowsPowerMode.BestPerformance)
        {
            if (HardwareSettings.HunterModeActive)
            {
                SetStatus(_powerModeStatus, L.T(
                    "Включён HUNTER, режимом управляет HONOR PC Manager.",
                    "HUNTER is active, controlled by HONOR PC Manager.",
                    "已进入 HUNTER 模式，由电脑管家控制。"), AppTheme.Danger);
                RefreshWindowsPowerMode();
                return;
            }

            if (PowerUnlockController.ShouldShowEntry()
                && !HardwareSettings.PerformanceModeActive)
            {
                if (!PerformanceModePolicy.CanEnable(out var reason))
                {
                    // BP-02: arm the AC retry flag when auto-switch is blocked below 20% on AC.
                    if (!manual && SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Online)
                        Owner.MarkPendingAcPerformanceOnCharge();
                    SetStatus(_powerModeStatus, reason, AppTheme.Danger);
                    RefreshWindowsPowerMode();
                    return;
                }

                await ApplyPerformanceBindingAsync(
                    enablePerformance: true,
                    targetWindowsMode: WindowsPowerMode.BestPerformance,
                    _powerModeStatus,
                    _performanceStatus,
                    trigger,
                    manual);
                return;
            }
        }
        else if (target != WindowsPowerMode.BestPerformance
            && HardwareSettings.PerformanceModeActive
            && PowerUnlockController.ShouldShowEntry())
        {
            await ApplyPerformanceBindingAsync(
                enablePerformance: false,
                targetWindowsMode: target,
                _powerModeStatus,
                _performanceStatus,
                trigger,
                manual);
            return;
        }

        var applied = WindowsPowerModeService.TrySetOverlayIfBalanced(target, trigger);
        Owner.NotifyPerformanceModeChanged();
        if (applied)
        {
            SetApplied(_powerModeStatus);
            if (_performanceStatus is not null)
                SetStatus(_performanceStatus, string.Empty);
        }
        else
        {
            SetStatus(_powerModeStatus, L.T(
                "Не удалось применить режим питания.",
                "Could not apply the power mode.",
                "无法应用电源模式。"), AppTheme.Danger);
        }
        RefreshWindowsPowerMode();
    }

    private Task ApplyAutoRuleChoiceAsync(WindowsPowerMode mode, bool isAc)
    {
        if (_performanceBusy)
        {
            RefreshWindowsPowerMode();
            return Task.CompletedTask;
        }

        if (isAc)
            HardwareSettings.WindowsPowerModeOnAc = mode;
        else
            HardwareSettings.WindowsPowerModeOnBattery = mode;

        var expectedLine = isAc ? PowerLineStatus.Online : PowerLineStatus.Offline;
        if (HardwareSettings.WindowsPowerModeAutoSwitch
            && SystemInformation.PowerStatus.PowerLineStatus == expectedLine)
        {
            return ApplyAutoSwitchFromPanelAsync("panel");
        }

        SetApplied(_powerModeStatus!);
        RefreshWindowsPowerMode();
        return Task.CompletedTask;
    }

    private async Task ApplyAutoSwitchFromPanelAsync(string trigger)
    {
        if (_performanceBusy || _powerModeStatus is null)
            return;

        if (!HardwareSettings.WindowsPowerModeAutoSwitch
            || !WindowsPowerModeController.IsBalancedSchemeActive()
            || WindowsPowerModeService.ResolveTargetForPowerLine(
                true,
                SystemInformation.PowerStatus.PowerLineStatus,
                HardwareSettings.WindowsPowerModeOnBattery,
                HardwareSettings.WindowsPowerModeOnAc) is not { } target)
        {
            SetApplied(_powerModeStatus);
            RefreshWindowsPowerMode();
            return;
        }

        // BP-01: auto-switching must never mutate the user's manual PreferredPerformanceMode.
        await ApplyWindowsPowerModeAsync(target, trigger, manual: false);
    }

    private async Task ApplyPerformanceBindingAsync(
        bool enablePerformance,
        WindowsPowerMode? targetWindowsMode,
        Label statusLabel,
        Label? secondaryStatusLabel,
        string trigger,
        bool manual = true)
    {
        if (_performanceBusy)
            return;

        _performanceBusy = true;
        RefreshPerformance(DeviceState.Read());
        RefreshWindowsPowerMode();
        SetBusy(statusLabel, L.T("Применяется…", "Applying…", "正在应用…"));
        try
        {
            var result = await PerformanceApplyService.ApplyPerformanceAsync(
                enablePerformance, targetWindowsMode, trigger, manual, Owner.NotifyPerformanceModeChanged, Owner.RequestSensorRefresh,
                Owner.PreparePerformanceAsync, () => !IsDisposed);
            // Reset before UI refresh so switches re-enable just like the original inline apply.
            _performanceBusy = false;
            if (IsDisposed)
                return;

            ShowPerformanceResult(statusLabel, secondaryStatusLabel, result);
            RefreshState();
        }
        finally
        {
            _performanceBusy = false;
        }
    }

    private void ShowPerformanceResult(Label label, Label? secondaryLabel, PerformanceApplyResult result)
    {
        switch (result.Kind)
        {
            case PerformanceApplyKind.Applied:
                SetApplied(label);
                if (secondaryLabel is not null) SetStatus(secondaryLabel, string.Empty);
                break;
            case PerformanceApplyKind.WindowsOnly:
                SetStatus(label, PerformanceApplyService.WindowsOnlyMessage());
                if (secondaryLabel is not null) SetStatus(secondaryLabel, string.Empty);
                break;
            case PerformanceApplyKind.PowerModeSyncFailed:
                SetStatus(label, L.T("Не удалось применить режим питания.", "Could not apply the power mode.", "无法应用电源模式。"), AppTheme.Danger);
                if (secondaryLabel is not null) SetStatus(secondaryLabel, string.Empty);
                break;
            case PerformanceApplyKind.ConditionsChanged:
                SetStatus(label, L.T("Условия изменились, режим не применён.", "Conditions changed; mode was not applied.", "条件已变化，未应用高性能模式。"), AppTheme.Danger);
                break;
            default: // PerformanceApplyKind.Rejected
                SetStatus(label, DescribeOutcome(result.Outcome, result.Error),
                    result.Outcome == HardwareApplyOutcome.Declined ? null : AppTheme.Danger);
                break;
        }
    }

    /// <summary>
    /// Wear is derived from two capacity readings, so it is only meaningful when both are
    /// there. A machine that does not expose them says so in words instead of leaving a
    /// dash with no explanation.
    /// </summary>
    private async Task RefreshBatteryAndDiagnosticsAsync()
    {
        if (_probing)
            return;

        _probing = true;
        var generation = ++_probeGeneration;
        BatteryCapacity? capacity;
        bool diagnosticDisabled;
        try
        {
            (capacity, diagnosticDisabled) = await Task.Run(() =>
                (BatteryCapacityReader.Read(), BatteryReport.DiagnosticServiceDisabled));
        }
        catch (Exception exception)
        {
            AppLog.Error("Background battery capacity probe failed", exception);
            return;
        }
        finally
        {
            _probing = false;
        }

        if (IsDisposed)
            return;

        if (generation != _probeGeneration || _reportBusy)
        {
            // BP-08: remember that a probe result was superseded so report completion restarts it.
            _probePending = true;
            return;
        }

        ApplyCapacity(capacity);
        _enableDiagnosticsButton.Visible = diagnosticDisabled;
    }

    private void ApplyCapacity(BatteryCapacity? capacity)
    {
        if (capacity is { HealthPercent: { } health } data)
        {
            _healthValue.Text = $"{health}%";
            var summary = string.Format(
                L.T("Полный заряд {0} Вт·ч · проектная ёмкость {1} Вт·ч",
                    "Full charge {0} Wh · design capacity {1} Wh",
                    "满充 {0} Wh · 设计容量 {1} Wh"),
                WattHours(data.FullChargeMilliwattHours),
                WattHours(data.DesignMilliwattHours));
            if (data.CycleCount is > 0 and var cycles)
            {
                summary += string.Format(
                    L.T(" · циклов {0}",
                        " · {0} cycles",
                        " · 循环 {0} 次"),
                    cycles);
            }
            _healthNote.Text = summary;
            _batteryConditionSection?.Arrange();
            return;
        }

        _healthValue.Text = "—";
        _healthNote.Text = L.T(
            "Ёмкость батареи не прочитана, прошивка её не сообщает.",
            "The battery capacity could not be read, the firmware does not report it.",
            "未读取到电池容量，固件未提供这项数据。");
        _batteryConditionSection?.Arrange();
    }

    private static string WattHours(long milliwattHours)
        => (milliwattHours / 1000d).ToString("0.0", CultureInfo.CurrentCulture);

    /// <summary>
    /// Runs powercfg through the privileged task and reveals the file it wrote. The
    /// pre-check runs here, before anything is elevated: a disabled Diagnostic Policy
    /// Service is the usual reason the export fails, and powercfg's 0x422 does not say so.
    /// </summary>
    private async Task ExportReportAsync()
    {
        if (_reportBusy)
            return;

        if (BatteryReport.UnavailableReason() is { } reason)
        {
            UpdateDiagnosticsButton();
            SetStatus(_reportStatus, reason, AppTheme.Danger);
            return;
        }

        await RunReportAsync();
    }

    /// <summary>
    /// The repair the card offers when the Diagnostic Policy Service is disabled: the
    /// person asked for a report, and the service is the only thing between them and the
    /// file. The confirmation says exactly what will change - the application does not
    /// modify system services on its own - and the export continues in the same click.
    /// </summary>
    private async Task EnableDiagnosticsAndRetryAsync()
    {
        if (_reportBusy)
            return;

        if (!BatteryReport.DiagnosticServiceDisabled)
        {
            // Fixed by hand while the card was open: there is nothing to repair.
            await ExportReportAsync();
            return;
        }

        var confirmed = MessageBox.Show(
            Owner,
            L.T(
                "Для отчёта о батарее нужна служба диагностической политики, сейчас она отключена.\n\nВключить её? Вернуть настройку можно в службах Windows.",
                "The battery report needs the Diagnostic Policy Service, which is disabled.\n\nTurn it on? You can change it back in Windows Services.",
                "生成电池报告需要「诊断策略服务」，它目前已被禁用。\n\n要启用它吗？之后可在 Windows 服务中改回。"),
            "Honor MagicBook Helper",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning);
        if (confirmed != DialogResult.Yes)
            return;

        _reportBusy = true;
        _probeGeneration++;
        _reportButton.Enabled = false;
        _enableDiagnosticsButton.Enabled = false;
        try
        {
            SetBusy(_reportStatus, L.T("Включаю…", "Enabling…", "正在启用诊断策略服务…"));
            var (outcome, error) = await HardwareCommand.ApplyInlineAsync(
                () => PrivilegedHardware.TryRunEnableDiagnosticsTaskAsync(),
                BatteryReport.EnableDiagnosticServiceArgument,
                "1");

            if (IsDisposed)
                return;

            if (outcome != HardwareApplyOutcome.Applied)
            {
                var text = outcome == HardwareApplyOutcome.Failed
                    ? L.T("Не удалось включить службу: ", "Could not enable the service: ",
                        "无法启用诊断策略服务：")
                        + (error ?? L.T("см. журнал", "see the log", "详见日志"))
                    : DescribeOutcome(outcome, error);
                SetStatus(_reportStatus, text,
                    outcome == HardwareApplyOutcome.Declined ? null : AppTheme.Danger);
                return;
            }

            if (BatteryReport.UnavailableReason() is { } reason)
            {
                SetStatus(_reportStatus, reason, AppTheme.Danger);
                return;
            }
        }
        finally
        {
            _reportBusy = false;
            if (!IsDisposed)
            {
                _reportButton.Enabled = true;
                _enableDiagnosticsButton.Enabled = true;
                UpdateDiagnosticsButton();
                if (_probePending)
                {
                    _probePending = false;
                    _ = RefreshBatteryAndDiagnosticsAsync();
                }
            }
        }

        if (IsDisposed)
            return;

        await RunReportAsync();
    }

    /// <summary>Writes the report; the pre-checks have already passed.</summary>
    private async Task RunReportAsync()
    {
        _reportBusy = true;
        _probeGeneration++;
        _reportButton.Enabled = false;
        _enableDiagnosticsButton.Enabled = false;
        SetBusy(_reportStatus, L.T("Формируется…", "Generating…", "正在生成…"));
        try
        {
            var path = BatteryReport.OutputPath;
            var (outcome, error) = await HardwareCommand.ApplyInlineAsync(
                () => PrivilegedHardware.TryRunBatteryReportTaskAsync(path),
                BatteryReport.Argument,
                path);

            if (IsDisposed)
                return;

            if (outcome == HardwareApplyOutcome.Applied)
            {
                RevealInExplorer(path);
                SetStatus(
                    _reportStatus,
                    L.T("Отчёт сохранён: ", "Report saved: ", "报告已保存：") + path,
                    AppTheme.Accent);
                return;
            }

            var text = outcome == HardwareApplyOutcome.Failed
                ? L.T("Отчёт не создан: ", "The report was not created: ", "报告未生成：")
                    + (error ?? L.T("см. журнал", "see the log", "详见日志"))
                : DescribeOutcome(outcome, error);
            SetStatus(_reportStatus, text, outcome == HardwareApplyOutcome.Declined ? null : AppTheme.Danger);
        }
        finally
        {
            _reportBusy = false;
            if (!IsDisposed)
            {
                _reportButton.Enabled = true;
                _enableDiagnosticsButton.Enabled = true;
                UpdateDiagnosticsButton();
                if (_probePending)
                {
                    _probePending = false;
                    _ = RefreshBatteryAndDiagnosticsAsync();
                }
            }
        }
    }

    /// <summary>
    /// The repair button exists only while there is something to repair: a stopped but
    /// enabled service starts on demand, so only the disabled state needs an action.
    /// </summary>
    private void UpdateDiagnosticsButton()
    {
        if (!IsDisposed)
            _enableDiagnosticsButton.Visible = BatteryReport.DiagnosticServiceDisabled;
    }

    /// <summary>
    /// The file is selected rather than its folder opened: the folder also holds the log,
    /// and the export is what the click was about.
    /// </summary>
    private static void RevealInExplorer(string path)
    {
        try
        {
            using var _ = Process.Start(new ProcessStartInfo("explorer.exe")
            {
                Arguments = $"/select,\"{path}\"",
                UseShellExecute = true
            });
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not open the battery report in Explorer", exception);
        }
    }

    private async Task ApplyAsync(BatteryProtectionMode mode)
    {
        if (_busy)
            return;

        var previous = DeviceState.Read().BatteryMode;
        _busy = true;
        SetBusy(_status, L.T("Применяется…", "Applying…", "正在应用…"));
        SetButtonsEnabled(false);
        _oneTimeButton.Enabled = false;
        var (outcome, error) = await BatteryApplyService.ApplyBatteryModeAsync(mode);
        _busy = false;

        if (IsDisposed)
            return;

        SetButtonsEnabled(true);
        _oneTimeButton.Enabled = true;

        if (outcome == HardwareApplyOutcome.Applied)
        {
            SetApplied(_status);
            Owner.RefreshOverview();
            RefreshState();
            return;
        }

        SetStatus(_status, DescribeOutcome(outcome, error), outcome == HardwareApplyOutcome.Declined ? null : AppTheme.Danger);
        RestoreSelection(previous);
    }

    private async Task ToggleOneTimeFullChargeAsync()
    {
        if (_busy)
            return;

        if (HardwareSettings.OneTimeFullChargeRestoreMode is { } restore)
        {
            await ApplyAsync(restore);
            return;
        }

        var current = DeviceState.Read().BatteryMode;
        if (current is not { } restoreMode || restoreMode == BatteryProtectionMode.Disabled)
            return;

        _busy = true;
        SetBusy(_status, L.T("Применяется…", "Applying…", "正在应用…"));
        SetButtonsEnabled(false);
        _oneTimeButton.Enabled = false;
        var (outcome, error) = await BatteryApplyService.ApplyOneTimeFullChargeAsync(restoreMode);
        _busy = false;

        if (IsDisposed)
            return;

        SetButtonsEnabled(true);
        _oneTimeButton.Enabled = true;

        if (outcome == HardwareApplyOutcome.Applied)
        {
            SetApplied(_status);
            Owner.RefreshOverview();
            RefreshState();
            return;
        }

        SetStatus(_status, DescribeOutcome(outcome, error), outcome == HardwareApplyOutcome.Declined ? null : AppTheme.Danger);
        RefreshState();
    }

    private void RestoreSelection(BatteryProtectionMode? previous)
    {
        _updating = true;
        foreach (var (mode, button) in _buttons)
            button.Checked = previous == mode;
        _updating = false;
    }

    private void SetButtonsEnabled(bool enabled)
    {
        foreach (var (_, button) in _buttons)
            button.Enabled = enabled;
    }
}
