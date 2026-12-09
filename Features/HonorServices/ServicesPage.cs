namespace HonorMagicBookHelper;

/// <summary>
/// HONOR services: two independent groups of one-off actions and a permanent result
/// line. Buttons, not checkboxes: this is not an "enabled" state but an action,
/// and the services may not exist at all (PC Manager removed).
///
/// Disabling really terminates processes rather than only changing a setting,
/// so the warning about that behaviour sits in the text permanently, not in a
/// tooltip that has to be found with the pointer.
/// </summary>
internal sealed class HonorServicesPage : ControlPanelPage
{
    private readonly Label _coreStatus;
    private readonly Label _securityStatus;
    private readonly TableLayoutPanel _resultBox;
    private readonly Label _resultLine;
    private readonly Label _resultDetail;
    private readonly Button _disableCore;
    private readonly Button _enableCore;
    private readonly Button _disableSecurity;
    private readonly Button _enableSecurity;
    private bool _busy;

    internal HonorServicesPage(ControlPanelForm owner) : base(owner)
    {
        BuildHeader(
            L.T("Службы HONOR", "HONOR services", "荣耀服务"),
            L.T("Фоновые службы компьютера HONOR и защита QiAnXin.",
                "HONOR PC Manager background services and QiAnXin protection.",
                "荣耀电脑管家的后台服务与奇安信防护。"));

        var coreSection = CreateSection(
            L.T("Фоновые службы", "Background services", "后台服务"),
            L.T("Останавливает и отключает 4 службы, затем завершает оставшиеся процессы в каталогах установки (трей, центр уведомлений, движки решений). Это настоящее завершение процессов, а не только изменение настроек.",
                "Stops and disables 4 services, then ends the remaining processes under the installation directories (tray, notification centre, decision engines). This really terminates processes, not just a setting.",
                "停止并禁用 4 个服务，并结束荣耀安装目录下仍在运行的后台进程（托盘、通知中心、决策引擎等）。这是真实的进程终止，不只是改设置。"),
            PanelIcon.Gear);

        // The pairs in the two cards share one width: the longer caption of each pair used
        // to get its own size, so "disable" and "re-enable" stood next to each other at two
        // different widths in both cards.
        var disableCoreText = L.T("Отключить службы HONOR", "Disable HONOR services", "禁用荣耀服务");
        var enableCoreText = L.T("Включить обратно", "Re-enable", "重新启用");
        var disableSecurityText = L.T("Отключить защиту", "Disable protection", "禁用防护组件");
        var actionWidth = ActionButtonWidth(disableCoreText, enableCoreText, disableSecurityText);

        var coreButtons = CreateRow();
        // The border carries the warning: these buttons really terminate processes, so a
        // click asks first. The confirmation names what is stopped and what keeps running.
        _disableCore = CreateActionButton(
            disableCoreText, actionWidth, tint: AppTheme.Warning, icon: PanelIcon.Power);
        _disableCore.Click += async (_, _) =>
        {
            if (Confirm(true, false))
                await RunAsync(enable: false, security: false);
        };
        _enableCore = CreateActionButton(enableCoreText, actionWidth, icon: PanelIcon.Restore);
        _enableCore.Click += async (_, _) => await RunAsync(enable: true, security: false);
        coreButtons.Controls.Add(_disableCore);
        coreButtons.Controls.Add(_enableCore);
        coreSection.Controls.Add(coreButtons);

        _coreStatus = CreateStatusLabel();
        coreSection.Controls.Add(_coreStatus);

        coreSection.Controls.Add(new Label
        {
            Text = L.T(
                "Защита QiAnXin, улучшение экрана и компоненты драйверов не затрагиваются.",
                "QiAnXin protection, screen enhancement and driver components are not touched.",
                "奇安信防护、屏幕增强与驱动组件未受影响。"),
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Muted,
            AutoSize = false,
            Height = LineHeight(AppTheme.LegendFont),
            Margin = new Padding(0, Owner.Scale(Metrics.Space4), 0, 0)
        });

        var securitySection = CreateSection(
            L.T("Компонент защиты (отдельно)", "Security component (separate)", "安全防护组件（独立）"),
            L.T("QiAnXin (QAXDefender.SDK). Отдельная группа, потому что это не интерфейс PC Manager, а реальная защита.",
                "QiAnXin (QAXDefender.SDK). A separate group because it is real protection, not a PC Manager interface part.",
                "奇安信实时防护 SDK。与上方服务分开，因为它不是界面组件。"),
            PanelIcon.Shield);

        var securityButtons = CreateRow();
        _disableSecurity = CreateActionButton(
            disableSecurityText, actionWidth, tint: AppTheme.Warning, icon: PanelIcon.Power);
        _disableSecurity.Click += async (_, _) =>
        {
            if (Confirm(false, true))
                await RunAsync(enable: false, security: true);
        };
        _enableSecurity = CreateActionButton(enableCoreText, actionWidth, icon: PanelIcon.Restore);
        _enableSecurity.Click += async (_, _) => await RunAsync(enable: true, security: true);
        securityButtons.Controls.Add(_disableSecurity);
        securityButtons.Controls.Add(_enableSecurity);
        securitySection.Controls.Add(securityButtons);

        _securityStatus = CreateStatusLabel();
        securitySection.Controls.Add(_securityStatus);

        // The last result is history that belongs to both cards: the old box sat inside the
        // services card while it also reported the security component's outcome. It has its
        // own card now, below both, so it cannot be read as part of either.
        var resultCard = CreateSection(
            L.T("Последняя операция", "Last operation", "最近一次操作"),
            L.T("Результат последнего запуска, включая компонент защиты.",
                "The outcome of the last run, the security component included.",
                "最近一次执行的结果，包含安全防护组件。"),
            PanelIcon.Info);

        (_resultBox, _resultLine, _resultDetail) = CreateResultBox(owner);
        resultCard.Controls.Add(_resultBox);

        ShowResult();
    }

    /// <summary>
    /// A destructive click asks first. Re-enabling does not: it restores what the system had,
    /// and a question there would only train people to answer it without reading.
    /// </summary>
    private bool Confirm(bool services, bool security)
    {
        var text = security
            ? L.T(
                "Отключить компонент защиты QiAnXin (QAXDefender.SDK)?\\n\\nОн перестанет проверять файлы и сетевые соединения, пока его снова не включат.",
                "Disable the QiAnXin security component (QAXDefender.SDK)?\\n\\nIt will stop checking files and network connections until it is enabled again.",
                "要禁用奇安信实时防护组件（QAXDefender.SDK）吗？\\n\\n在重新启用之前，它将不再检查文件和网络连接。")
            : L.T(
                "Остановить и отключить 4 фоновые службы HONOR PC Manager и завершить их процессы?\\n\\nЕсли панель управления HONOR понадобится снова, её можно вернуть этим же окном.",
                "Stop and disable the 4 HONOR PC Manager background services and end their processes?\\n\\nThey can be brought back from this window.",
                "要停止并禁用 4 个荣耀电脑管家后台服务、并结束相关进程吗？\\n\\n之后可以在本页重新启用。");

        return MessageBox.Show(
            Owner,
            text,
            "Honor MagicBook Helper",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning) == DialogResult.Yes;
    }

    private (TableLayoutPanel Box, Label Line, Label Detail) CreateResultBox(ControlPanelForm owner)
    {
        var box = new TableLayoutPanel
        {
            ColumnCount = 1,
            RowCount = 2,
            Height = AppTheme.BaseFont.Height + AppTheme.LegendFont.Height + owner.Scale(24),
            BackColor = AppTheme.Surface,
            Margin = new Padding(0, owner.Scale(6), 0, owner.Scale(2)),
            Padding = new Padding(owner.Scale(12), owner.Scale(8), owner.Scale(12), owner.Scale(8))
        };
        box.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        box.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        box.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var line = new Label
        {
            Text = string.Empty,
            Font = AppTheme.BaseFont,
            ForeColor = AppTheme.Foreground,
            AutoSize = false,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.TopLeft,
            Margin = Padding.Empty
        };
        var detail = new Label
        {
            Text = string.Empty,
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Muted,
            AutoSize = true,
            Margin = Padding.Empty
        };
        box.Controls.Add(line);
        box.Controls.Add(detail);
        return (box, line, detail);
    }

    internal override void RefreshState()
    {
        if (IsDisposed)
            return;

        ShowResult();
    }

    private async Task RunAsync(bool enable, bool security)
    {
        if (_busy)
            return;

        _busy = true;
        var status = security ? _securityStatus : _coreStatus;
        SetCoreButtonsEnabled(false);
        SetSecurityButtonsEnabled(false);
        SetBusy(status, enable
            ? L.T("Включаю обратно…", "Re-enabling…", "正在重新启用…")
            : L.T("Останавливаю службы…", "Stopping services…", "正在停止服务…"));

        var (outcome, error) = await HardwareCommand.ApplyInlineAsync(
            () => security
                ? PrivilegedHardware.TryRunHonorSecuritySdkTaskAsync(enable)
                : PrivilegedHardware.TryRunHonorServicesTaskAsync(enable),
            security ? "--set-honor-security-sdk" : "--set-honor-services",
            enable.ToString());

        _busy = false;
        if (IsDisposed)
            return;

        SetCoreButtonsEnabled(true);
        SetSecurityButtonsEnabled(true);

        if (outcome == HardwareApplyOutcome.Applied)
            SetApplied(status);
        else
            SetStatus(status, DescribeOutcome(outcome, error),
                outcome == HardwareApplyOutcome.Declined ? null : AppTheme.Warning);

        ShowResult();
    }

    private void SetCoreButtonsEnabled(bool enabled)
    {
        _disableCore.Enabled = enabled;
        _enableCore.Enabled = enabled;
    }

    private void SetSecurityButtonsEnabled(bool enabled)
    {
        _disableSecurity.Enabled = enabled;
        _enableSecurity.Enabled = enabled;
    }

    /// <summary>
    /// The result comes from a separate registry value written by the
    /// privileged instance: the command result format was not extended,
    /// so older builds read it as before.
    /// </summary>
    private void ShowResult()
    {
        if (!HonorServicesController.HonorServiceActionResult.TryParse(
                HardwareSettings.HonorServiceActionResult, out var result))
        {
            _resultLine.Text = L.T(
                "Действий ещё не было.",
                "No action has been run yet.",
                "尚未执行过操作。");
            _resultDetail.Text = string.Empty;
            return;
        }

        var time = result.Timestamp.ToString("HH:mm:ss");
        var target = result.Target == "security"
            ? L.T("Защита QiAnXin", "QiAnXin protection", "奇安信防护组件")
            : L.T("Службы HONOR", "HONOR services", "荣耀后台服务");

        string line;
        if (result.Target == "security")
        {
            line = result.Enabled
                ? result.Services == 0
                    ? $"{time}  {target}: " + L.T("включить не удалось", "could not be re-enabled", "重新启用失败")
                    : $"{time}  {target}: " + L.T($"включено ({result.Services})", $"re-enabled ({result.Services})", $"已重新启用（{result.Services} 项）")
                : result.Services == 0
                    ? $"{time}  {target}: " + L.T("отключить не удалось", "could not be disabled", "禁用失败")
                    : $"{time}  {target}: " + L.T($"отключено ({result.Services})", $"disabled ({result.Services})", $"已禁用（{result.Services} 项）");
        }
        else if (result.Enabled)
        {
            line = result.Services == 0
                ? string.Format(
                    L.T("{0}  службы HONOR включить не удалось",
                        "{0}  HONOR services could not be re-enabled",
                        "{0}  荣耀服务重新启用失败"),
                    time)
                : string.Format(
                    L.T("{0}  службы HONOR включены обратно: {1}",
                        "{0}  HONOR services re-enabled: {1}",
                        "{0}  已重新启用 {1} 个荣耀服务"),
                    time, result.Services);
        }
        else
        {
            line = string.Format(
                L.T("{0}  остановлено служб: {1}, завершено процессов: {2}",
                    "{0}  services stopped: {1}, processes ended: {2}",
                    "{0}  已停用 {1} 个服务，结束 {2} 个进程"),
                time, result.Services, result.ProcessesStopped);
        }

        if (result.ProcessesRemaining > 0)
        {
            line += " · " + string.Format(
                L.T("осталось процессов: {0}", "still running: {0}", "仍有 {0} 个进程未结束"),
                result.ProcessesRemaining);
        }

        _resultLine.Text = line;
        _resultLine.ForeColor = result.Error is null && result.ProcessesRemaining == 0
            ? AppTheme.Foreground
            : AppTheme.Warning;

        if (!string.IsNullOrWhiteSpace(result.Error))
        {
            _resultDetail.Text = result.Error;
            _resultDetail.ForeColor = AppTheme.Warning;
            return;
        }

        _resultDetail.ForeColor = AppTheme.Muted;
        _resultDetail.Text = VerifyCoreServices(result.Target == "core");
    }

    /// <summary>
    /// A re-check without administrator rights: the Status and Start of the services
    /// are read from an ordinary process too, so "actually stopped
    /// and disabled" is confirmed by fact, not only by the task's report.
    /// </summary>
    private static string VerifyCoreServices(bool core)
    {
        if (!core)
            return string.Empty;

        var states = HonorServicesController.QueryCoreServices();
        var installed = states.Count(state => state.Installed);
        if (installed == 0)
            return L.T("PC Manager не установлен: служб нет.", "PC Manager is not installed: no services.", "电脑管家未安装，无服务可停用。");

        var running = states.Count(state => state.Installed && state.Running);
        var autostart = states.Count(state => state.Installed && !state.AutostartDisabled);
        return string.Format(
            L.T("Проверка: установлено {0}, работает {1}, автозапуск активен {2}.",
                "Check: {0} installed, {1} running, {2} still starting automatically.",
                "复核：已安装 {0} 个，运行中 {1} 个，自启动仍启用 {2} 个。"),
            installed, running, autostart);
    }
}
