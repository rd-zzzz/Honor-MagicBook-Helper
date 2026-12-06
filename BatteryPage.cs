namespace HonorPCHelper;

/// <summary>
/// Батарея: четыре режима ограничения заряда. Подписи показывают настоящий
/// диапазон, который пишется в EC, а не только верхнюю границу: иначе легко
/// решить, что зарядка начнётся с любого процента ниже предела.
/// </summary>
internal sealed class BatteryPage : ControlPanelPage
{
    private static readonly (BatteryProtectionMode Mode, string Ru, string En, string Zh, string RuSub, string EnSub, string ZhSub)[] Modes =
    [
        (BatteryProtectionMode.Disabled,
            "Отключено", "Off", "关闭",
            "до 100 %", "up to 100%", "充满至 100%"),
        (BatteryProtectionMode.Home,
            "Дом", "Home", "居家",
            "40–70 %", "40–70%", "40–70%"),
        (BatteryProtectionMode.Office,
            "Офис", "Office", "办公",
            "70–90 %", "70–90%", "70–90%"),
        (BatteryProtectionMode.Travel,
            "Путешествия", "Travel", "出行",
            "95–100 %", "95–100%", "95–100%")
    ];

    private readonly List<(BatteryProtectionMode Mode, RadioButton Button)> _buttons = [];
    private readonly Label _conclusion;
    private readonly Label _status;
    private bool _updating;
    private bool _busy;

    internal BatteryPage(ControlPanelForm owner) : base(owner)
    {
        BuildHeader(
            L.T("Батарея", "Battery", "电池"),
            L.T("Ограничение диапазона заряда продлевает срок службы батареи.",
                "Limiting the charge range extends battery lifespan.",
                "限制充电上限，延长电池循环寿命。"));

        var section = CreateSection(L.T("Диапазон заряда", "Charge range", "充电范围"));

        var row = CreateRow();
        foreach (var (mode, ru, en, zh, ruSub, enSub, zhSub) in Modes)
        {
            var button = CreateChoice($"{L.T(ru, en, zh)}\n{L.T(ruSub, enSub, zhSub)}", 148, 54);
            button.CheckedChanged += (_, _) =>
            {
                if (!_updating && button.Checked)
                    _ = ApplyAsync(mode);
            };
            _buttons.Add((mode, button));
            row.Controls.Add(button);
        }
        section.Controls.Add(row);

        _conclusion = new Label
        {
            AutoSize = false,
            Height = LineHeight(AppTheme.LegendFont),
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Muted,
            BackColor = AppTheme.Background,
            Margin = new Padding(0, Owner.Scale(2), 0, Owner.Scale(2))
        };
        section.Controls.Add(_conclusion);

        _status = CreateStatusLabel();
        section.Controls.Add(_status);

        var note = CreateDescription(L.T(
            "Пороги хранит контроллер питания: они действуют и после перезагрузки, и без запущенного приложения.",
            "The thresholds live in the power controller: they survive a restart and work without the app running.",
            "阈值保存在电源控制器中：重启后仍然有效，程序未运行时同样生效。"));
        note.Margin = new Padding(0, Owner.Scale(6), 0, 0);
        section.Controls.Add(note);

        RefreshState();
    }

    internal override void RefreshState()
    {
        if (IsDisposed)
            return;

        var state = DeviceState.Read();
        _updating = true;
        foreach (var (mode, button) in _buttons)
            button.Checked = state.BatteryMode == mode;
        _updating = false;

        if (state.BatteryMode is null)
        {
            _conclusion.Text = L.T(
                "Текущий режим не прочитан.",
                "The current mode could not be read.",
                "未读取到当前模式。");
            return;
        }

        var power = SystemInformation.PowerStatus;
        var percent = power.BatteryLifePercent >= 0
            ? $"{Math.Round(power.BatteryLifePercent * 100)}%"
            : "—";

        var range = state.ChargeStart.HasValue && state.ChargeEnd.HasValue
            ? (Start: state.ChargeStart.Value, End: state.ChargeEnd.Value, Nominal: false)
            : DeviceState.NominalRange(state.BatteryMode) is { } nominal
                ? (Start: nominal.Start, End: nominal.End, Nominal: true)
                : (Start: 0, End: 100, Nominal: true);

        var text = string.Format(
            L.T("Сейчас: {0} · заряд до {1}% · батарея {2}",
                "Current: {0} · charge stops at {1}% · battery {2}",
                "当前：{0} · 充至 {1}% 停止 · 电池 {2}"),
            ModeName(state.BatteryMode), range.End, percent);
        if (range.Nominal)
            text += L.T(" (номинал)", " (nominal)", "（标称）");
        _conclusion.Text = text;
    }

    private async Task ApplyAsync(BatteryProtectionMode mode)
    {
        if (_busy)
            return;

        var previous = HardwareSettings.BatteryProtection;
        _busy = true;
        SetStatus(_status, L.T("Применяется…", "Applying…", "正在应用…"));
        SetButtonsEnabled(false);
        var (outcome, error) = await HardwareCommand.ApplyInlineAsync(
            () => PrivilegedHardware.TryRunBatteryTaskAsync(mode),
            "--set-battery-mode",
            mode.ToString());
        _busy = false;
        SetButtonsEnabled(true);

        if (outcome == HardwareApplyOutcome.Applied && !IsDisposed)
        {
            HardwareSettings.BatteryProtection = mode;
            // Выбор человека нужен после пробуждения: опрос датчиков перепишет
            // BatteryProtection тем, что осталось в EC.
            HardwareSettings.PreferredBatteryProtection = mode;
            SetStatus(_status, L.T("Применено", "Applied", "已应用"), AppTheme.Accent);
            Owner.RefreshOverview();
            RefreshState();
            return;
        }

        if (IsDisposed)
            return;

        SetStatus(_status, DescribeOutcome(outcome, error), outcome == HardwareApplyOutcome.Declined ? null : AppTheme.Warning);
        RestoreSelection(previous);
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
