namespace HonorMagicBookHelper;

/// <summary>
/// Performance mode: a single switch. In HUNTER mode the block is
/// read-only - that mode is enabled by HONOR PC Manager, and the application
/// must not pretend that it can turn it off.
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
            L.T("Предел мощности процессора.",
                "The processor power limit.",
                "处理器功耗上限。"));

        var section = CreateSection(
            L.T("Высокая производительность", "High performance", "高性能模式"),
            L.T("Доступно только от сети и при заряде не ниже 20 %. Режим поднимает лимит мощности процессора и шумит сильнее.",
                "Available only on AC power with at least 20% charge. The mode raises the processor power limit and is louder.",
                "仅在接通电源且电量不低于 20% 时可用；提升处理器功耗上限，风扇也更响。"),
            out _titleStatus,
            PanelIcon.Bolt);

        _switch = CreateSwitch(L.T("Включить", "Enable", "开启"), PanelIcon.Bolt);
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
            // In the menu this is a dialog because the tray tooltip cannot fit the text.
            // The window has room - so show the reason as a line without interrupting work.
            _updating = true;
            _switch.Checked = false;
            _updating = false;
            SetStatus(_status, reason, AppTheme.Warning);
            return;
        }

        _busy = true;
        SetBusy(_status, L.T("Применяется…", "Applying…", "正在应用…"));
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
            SetApplied(_status);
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
