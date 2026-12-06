namespace HonorPCHelper;

/// <summary>
/// Режим производительности: один переключатель. В HUNTER режиме блок
/// только для чтения - этот режим включает HONOR PC Manager, и приложение
/// не должно делать вид, что может его снять.
/// </summary>
internal sealed class PerformancePage : ControlPanelPage
{
    private readonly CheckBox _switch;
    private readonly Label _hint;
    private readonly Label _titleStatus;
    private readonly Label _status;
    private bool _updating;
    private bool _busy;

    internal PerformancePage(ControlPanelForm owner) : base(owner)
    {
        BuildHeader(
            L.T("Режим производительности", "Performance mode", "性能模式"),
            L.T("Производительный режим повышает мощность процессора и сильнее шумит.",
                "Performance mode raises the processor power limit and is louder.",
                "高性能模式提升处理器功耗上限，风扇噪音也更大。"));

        var section = CreateSection(
            L.T("Высокая производительность", "High performance", "高性能模式"),
            L.T("Доступно только от сети и при заряде не ниже 20 %.",
                "Available only on AC power with at least 20% charge.",
                "仅在接通电源且电量不低于 20% 时可用。"),
            out _titleStatus);

        _switch = CreateCheckBox(L.T("Включить", "Enable", "开启"));
        _switch.CheckedChanged += (_, _) =>
        {
            if (!_updating)
                _ = ApplyAsync(_switch.Checked);
        };
        section.Controls.Add(_switch);

        _hint = new Label
        {
            AutoSize = false,
            Height = LineHeight(AppTheme.LegendFont),
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Muted,
            BackColor = AppTheme.Background,
            Margin = new Padding(0, 0, 0, 0)
        };
        section.Controls.Add(_hint);

        _status = CreateStatusLabel();
        section.Controls.Add(_status);

        RefreshState();
    }

    internal override void RefreshState()
    {
        if (IsDisposed)
            return;

        var state = DeviceState.Read();
        _titleStatus.Text = SensorSummary(state) ?? SensorsStale;
        _updating = true;
        if (state.HunterModeActive)
        {
            _switch.Checked = false;
            _switch.Enabled = false;
            _hint.Text = L.T(
                "Включён HUNTER: режимом управляет HONOR PC Manager.",
                "HUNTER is active: the mode is controlled by HONOR PC Manager.",
                "已进入 HUNTER 模式，由荣耀电脑管家控制。");
        }
        else
        {
            _switch.Enabled = true;
            _switch.Checked = state.PerformanceModeActive;
            _hint.Text = L.T(
                "Также переключается клавишами Fn+P.",
                "Also toggled with Fn+P.",
                "也可按 Fn+P 切换。");
        }
        _updating = false;
    }

    private async Task ApplyAsync(bool enabled)
    {
        if (_busy)
            return;

        if (enabled && !PerformanceModePolicy.CanEnable(out var reason))
        {
            // В меню это диалог, потому что подсказка трея не вмещает текст.
            // В окне есть место - показываем причину строкой, не прерывая работу.
            _updating = true;
            _switch.Checked = false;
            _updating = false;
            SetStatus(_status, reason, AppTheme.Warning);
            return;
        }

        _busy = true;
        SetStatus(_status, L.T("Применяется…", "Applying…", "正在应用…"));
        _switch.Enabled = false;
        var (outcome, error) = await HardwareCommand.ApplyInlineAsync(
            () => PrivilegedHardware.TryRunPowerUnlockTaskAsync(enabled),
            "--set-power-unlock",
            enabled.ToString());
        _busy = false;

        if (IsDisposed)
            return;

        if (outcome == HardwareApplyOutcome.Applied)
        {
            HardwareSettings.PerformanceModeActive = enabled;
            SetStatus(_status, L.T("Применено", "Applied", "已应用"), AppTheme.Accent);
            Owner.NotifyPerformanceModeChanged();
            RefreshState();
            return;
        }

        SetStatus(_status, DescribeOutcome(outcome, error), outcome == HardwareApplyOutcome.Declined ? null : AppTheme.Warning);
        _updating = true;
        _switch.Checked = HardwareSettings.PerformanceModeActive;
        _updating = false;
        _switch.Enabled = true;
    }
}
