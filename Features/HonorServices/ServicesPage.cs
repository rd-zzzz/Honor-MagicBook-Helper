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
    private readonly Label _coreTitleStatus;
    private readonly Label _securityTitleStatus;
    private readonly TableLayoutPanel _resultBox;
    private readonly Label _resultLine;
    private readonly Label _resultDetail;
    private readonly Button _disableCore;
    private readonly Button _enableCore;
    private readonly Button _disableSecurity;
    private readonly Button _enableSecurity;
    private readonly CheckBox _hotkeysEnabled;
    private readonly Label _hotkeysNote;
    private bool _updating;
    private bool _busy;
    private int _stateGeneration;

    internal HonorServicesPage(ControlPanelForm owner) : base(owner)
    {
        BuildHeader(
            L.T("Службы HONOR", "HONOR services", "荣耀服务"));

        var coreSection = CreateSection(
            L.T("Фоновые службы", "Background services", "后台服务"),
            L.T("Останавливает фоновые службы HONOR PC Manager и закрывает оставшиеся процессы.",
                "Stops the HONOR PC Manager background services and closes their leftover processes.",
                "禁用电脑管家的后台服务，并关闭残留进程。"),
            out _coreTitleStatus,
            PanelIcon.Honor);

        // The pairs in the two cards share one width: the longer caption of each pair used
        // to get its own size, so "disable" and "re-enable" stood next to each other at two
        // different widths in both cards.
        var disableCoreText = L.T("Отключить службы HONOR", "Disable HONOR services", "禁用荣耀服务");
        var enableCoreText = L.T("Включить обратно", "Re-enable", "重新启用");
        var disableSecurityText = L.T("Отключить защиту", "Disable protection", "禁用防护");
        var actionWidth = ActionButtonWidth(disableCoreText, enableCoreText, disableSecurityText);

        var coreButtons = CreateRow();
        // The danger variant marks actions that really terminate processes, so a click asks
        // first. The confirmation names what is stopped and what keeps running.
        _disableCore = CreateActionButton(
            disableCoreText, actionWidth, variant: ActionButtonVariant.Danger, icon: PanelIcon.Power);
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

        coreSection.Controls.Add(CreateDescription(L.T(
            "Защита QiAnXin, улучшение экрана и драйверы не затрагиваются.",
            "QiAnXin protection, screen enhancement and drivers are left alone.",
            "不影响奇安信防护、屏幕增强和驱动。")));

        var hotkeysSection = CreateSection(
            L.T("Горячие клавиши и подсказки", "Hotkeys and pop-ups", "快捷键与提示"),
            L.T("Отключите, чтобы работать рядом с HONOR PC Manager без повторного срабатывания клавиш.",
                "Turn off to coexist with HONOR PC Manager without triggering shortcuts twice.",
                "关闭后可与荣耀电脑管家共存，不会重复触发快捷键。"),
            PanelIcon.Keyboard);

        _hotkeysEnabled = CreateSwitch(
            L.T("Обрабатывать горячие клавиши", "Handle hardware shortcuts", "响应硬件快捷键"),
            PanelIcon.Keyboard);
        _hotkeysEnabled.CheckedChanged += (_, _) =>
        {
            if (_updating)
                return;
            HardwareSettings.FunctionHotkeysEnabled = _hotkeysEnabled.Checked;
            UpdateHotkeysNote(_hotkeysEnabled.Checked);
        };
        hotkeysSection.Controls.Add(_hotkeysEnabled);

        _hotkeysNote = CreateDescription(L.T(
            "Клавиши и карточки переданы PC Manager. Состояние режима и подсветки обновляется тихо.",
            "Shortcuts and pop-ups are left to PC Manager. Mode and backlight states still sync silently.",
            "已让给电脑管家。性能模式与背光状态仍会静默同步。"));
        hotkeysSection.Controls.Add(_hotkeysNote);
        UpdateHotkeysNote(HardwareSettings.FunctionHotkeysEnabled);

        var securitySection = CreateSection(
            L.T("Защита QiAnXin", "QiAnXin protection", "奇安信防护"),
            L.T("Защита в реальном времени из комплекта HONOR PC Manager.",
                "The real-time protection bundled with HONOR PC Manager.",
                "电脑管家附带的实时防护。"),
            out _securityTitleStatus,
            PanelIcon.Shield);

        var securityButtons = CreateRow();
        _disableSecurity = CreateActionButton(
            disableSecurityText, actionWidth, variant: ActionButtonVariant.Danger, icon: PanelIcon.Power);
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
            null,
            PanelIcon.Info);

        (_resultBox, _resultLine, _resultDetail) = CreateResultBox(owner);
        resultCard.Controls.Add(_resultBox);
    }

    /// <summary>
    /// A destructive click asks first. Re-enabling does not: it restores what the system had,
    /// and a question there would only train people to answer it without reading.
    /// </summary>
    private bool Confirm(bool services, bool security)
    {
        var text = security
            ? L.T(
                "Отключить защиту QiAnXin?\n\nФайлы и сетевые соединения перестанут проверяться. Включить её снова можно на этой странице.",
                "Disable QiAnXin protection?\n\nFiles and network connections will no longer be checked. You can turn it back on from this page.",
                "要禁用奇安信防护吗？\n\n禁用后不再检查文件和网络连接，可在此页重新启用。")
            : L.T(
                "Отключить фоновые службы HONOR PC Manager и закрыть их процессы?\n\nВключить их снова можно на этой странице.",
                "Disable the HONOR PC Manager background services and close their processes?\n\nYou can turn them back on from this page.",
                "要禁用电脑管家的后台服务并关闭其进程吗？\n\n之后可在此页重新启用。");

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
            Height = AppTheme.BaseFont.Height + AppTheme.LegendFont.Height + owner.Scale(Metrics.ResultBoxExtraHeight),
            BackColor = AppTheme.Surface,
            Margin = new Padding(0, owner.Scale(Metrics.ResultBoxMarginTop), 0, owner.Scale(Metrics.ResultBoxMarginBottom)),
            Padding = new Padding(
                owner.Scale(Metrics.ResultBoxPaddingX), owner.Scale(Metrics.ResultBoxPaddingY),
                owner.Scale(Metrics.ResultBoxPaddingX), owner.Scale(Metrics.ResultBoxPaddingY))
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

        _updating = true;
        var hotkeysEnabled = HardwareSettings.FunctionHotkeysEnabled;
        _hotkeysEnabled.Checked = hotkeysEnabled;
        UpdateHotkeysNote(hotkeysEnabled);
        _updating = false;

        if (_busy)
            return;

        var parsed = ShowResult();
        _ = RefreshServiceStatesAsync(parsed);
    }

    private void UpdateHotkeysNote(bool enabled)
        => _hotkeysNote.Visible = !enabled;

    private async Task RefreshServiceStatesAsync(HonorServicesController.HonorServiceActionResult? result)
    {
        var generation = ++_stateGeneration;
        IReadOnlyList<HonorServicesController.HonorServiceState> core;
        IReadOnlyList<HonorServicesController.HonorServiceState> security;
        string verification;
        try
        {
            (core, security, verification) = await Task.Run(() =>
            {
                var coreStates = HonorServicesController.QueryCoreServices();
                var securityStates = HonorServicesController.QuerySecurityServices();
                var detail = result is { } parsed && string.IsNullOrWhiteSpace(parsed.Error)
                    ? FormatVerification(
                        parsed.Target == "core",
                        parsed.Target == "core" ? coreStates : securityStates)
                    : string.Empty;
                return (coreStates, securityStates, detail);
            });
        }
        catch (Exception exception)
        {
            AppLog.Error("Background HONOR service query failed", exception);
            return;
        }

        if (IsDisposed || generation != _stateGeneration)
            return;

        ApplyServiceStates(core, security);
        if (result is { } okResult && string.IsNullOrWhiteSpace(okResult.Error))
        {
            _resultDetail.ForeColor = AppTheme.Muted;
            _resultDetail.Text = verification;
        }
    }

    /// <summary>
    /// The live state of both groups next to the title of their card. Nothing else on the
    /// page shows it: the buttons are actions, and the result card only says what the last
    /// action did, so a service that was stopped or started again from outside would go
    /// unnoticed. The read needs no administrator rights and runs when the page is shown
    /// or an action has finished, never on a timer.
    /// </summary>
    private void ApplyServiceStates(
        IReadOnlyList<HonorServicesController.HonorServiceState> core,
        IReadOnlyList<HonorServicesController.HonorServiceState> security)
    {
        _coreTitleStatus.Text = FormatServicesSummary(core, isCore: true);
        _securityTitleStatus.Text = FormatServicesSummary(security, isCore: false);
    }

    internal static string FormatServicesSummary(
        IReadOnlyList<HonorServicesController.HonorServiceState> states, bool isCore)
    {
        var installed = states.Count(state => state.Installed);
        if (installed == 0)
        {
            return isCore
                ? L.T("не установлены", "not installed", "未安装")
                : L.T("не установлена", "not installed", "未安装");
        }

        var running = states.Count(state => state.Installed && state.Running);
        if (isCore || running > 0 && installed > 1)
        {
            return string.Format(
                L.T("работает {0} из {1}", "running {0} of {1}", "运行中 {0} / {1}"),
                running,
                installed);
        }

        if (running > 0)
            return L.T("работает", "running", "运行中");

        var disabled = states.Count(state => state.Installed && state.AutostartDisabled);
        return disabled == installed
            ? L.T("отключена", "disabled", "已禁用")
            : L.T("остановлена", "stopped", "已停止");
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

        var parsed = ShowResult();
        if (outcome == HardwareApplyOutcome.Applied)
        {
            var expectedTarget = security ? "security" : "core";
            if (parsed is { Services: 0, ProcessesStopped: 0, ProcessesRemaining: 0, Error: null } actionResult
                && string.Equals(actionResult.Target, expectedTarget, StringComparison.Ordinal))
            {
                SetStatus(status, security
                    ? L.T("Защита QiAnXin не установлена.",
                        "QiAnXin protection is not installed.",
                        "未安装奇安信防护，无需操作。")
                    : L.T("Службы HONOR не установлены.",
                        "HONOR services are not installed.",
                        "未安装荣耀服务，无需操作。"), null);
            }
            else
            {
                SetApplied(status);
            }
        }
        else
        {
            SetStatus(status, DescribeOutcome(outcome, error),
                outcome == HardwareApplyOutcome.Declined ? null : AppTheme.Danger);
        }

        await RefreshServiceStatesAsync(parsed);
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
    private HonorServicesController.HonorServiceActionResult? ShowResult()
    {
        if (!HonorServicesController.HonorServiceActionResult.TryParse(
                HardwareSettings.HonorServiceActionResult, out var result))
        {
            _resultLine.Text = L.T(
                "Действий ещё не было.",
                "No action has been run yet.",
                "尚未执行过操作。");
            _resultDetail.Text = string.Empty;
            return null;
        }

        var (line, isError) = FormatOperationLine(result);
        _resultLine.Text = line;
        _resultLine.ForeColor = isError ? AppTheme.Danger : AppTheme.Foreground;

        if (!string.IsNullOrWhiteSpace(result.Error))
        {
            _resultDetail.Text = result.Error;
            _resultDetail.ForeColor = AppTheme.Danger;
            return result;
        }

        _resultDetail.ForeColor = AppTheme.Muted;
        _resultDetail.Text = string.Empty;
        return result;
    }

    internal static (string Line, bool IsError) FormatOperationLine(HonorServicesController.HonorServiceActionResult result)
    {
        var localTime = result.Timestamp.Kind == DateTimeKind.Utc
            ? result.Timestamp.ToLocalTime()
            : result.Timestamp;
        var time = localTime.Date == DateTime.Now.Date
            ? localTime.ToString("HH:mm:ss")
            : localTime.ToString("yyyy-MM-dd HH:mm");
        var target = result.Target == "security"
            ? L.T("Защита QiAnXin", "QiAnXin protection", "奇安信防护组件")
            : L.T("Службы HONOR", "HONOR services", "荣耀后台服务");

        var hasError = !string.IsNullOrWhiteSpace(result.Error) || result.ProcessesRemaining > 0;
        if (!hasError && result.Services == 0 && result.ProcessesStopped == 0)
        {
            var notInstalled = result.Target == "security"
                ? L.T("не установлена, делать нечего", "not installed, nothing to do", "未安装，无需操作")
                : L.T("не установлены, делать нечего", "not installed, nothing to do", "未安装，无需操作");
            return ($"{time}  {target} · {notInstalled}", false);
        }

        string line;
        if (result.Target == "security")
        {
            line = result.Enabled
                ? result.Services == 0
                    ? $"{time}  {target} · " + L.T("включить не удалось", "could not be re-enabled", "重新启用失败")
                    : hasError
                        ? $"{time}  {target} · " + L.T($"включено частично · {result.Services}", $"partially re-enabled · {result.Services}", $"部分已重新启用 · {result.Services} 项")
                        : $"{time}  {target} · " + L.T($"включено · {result.Services}", $"re-enabled · {result.Services}", $"已重新启用 {result.Services} 项")
                : result.Services == 0
                    ? $"{time}  {target} · " + L.T("отключить не удалось", "could not be disabled", "禁用失败")
                    : hasError
                        ? $"{time}  {target} · " + L.T($"отключено частично · {result.Services}", $"partially disabled · {result.Services}", $"部分已禁用 · {result.Services} 项")
                        : $"{time}  {target} · " + L.T($"отключено · {result.Services}", $"disabled · {result.Services}", $"已禁用 {result.Services} 项");
        }
        else if (result.Enabled)
        {
            line = result.Services == 0
                ? string.Format(
                    L.T("{0}  службы HONOR восстановить не удалось",
                        "{0}  HONOR services could not be restored",
                        "{0}  荣耀服务恢复失败"),
                    time)
                : hasError
                    ? string.Format(
                        L.T("{0}  службы HONOR восстановлены частично · {1}",
                            "{0}  HONOR services partially restored · {1}",
                            "{0}  部分已恢复 {1} 个荣耀服务"),
                        time, result.Services)
                    : string.Format(
                        L.T("{0}  службы HONOR восстановлены · {1}",
                            "{0}  HONOR services restored · {1}",
                            "{0}  已恢复 {1} 个荣耀服务"),
                        time, result.Services);
        }
        else if (hasError && result.Services == 0 && result.ProcessesStopped == 0)
        {
            line = string.Format(
                L.T("{0}  службы HONOR отключить не удалось",
                    "{0}  HONOR services could not be disabled",
                    "{0}  荣耀服务禁用失败"),
                time);
        }
        else
        {
            line = string.Format(
                L.T("{0}  остановлено служб {1} · завершено процессов {2}",
                    "{0}  services stopped {1} · processes ended {2}",
                    "{0}  已停用 {1} 个服务，结束 {2} 个进程"),
                time, result.Services, result.ProcessesStopped);
        }

        if (result.ProcessesRemaining > 0)
        {
            line += " · " + string.Format(
                L.T("осталось процессов: {0}", "still running: {0}", "仍有 {0} 个进程未结束"),
                result.ProcessesRemaining);
        }

        return (line, hasError);
    }

    /// <summary>
    /// A re-check without administrator rights: the Status and Start of the services
    /// are read from an ordinary process too, so "actually stopped
    /// and disabled" is confirmed by fact, not only by the task's report.
    /// </summary>
    private static string FormatVerification(
        bool core, IReadOnlyList<HonorServicesController.HonorServiceState> states)
    {
        var installed = states.Count(state => state.Installed);
        if (installed == 0)
        {
            return core
                ? L.T("PC Manager не установлен, служб нет.", "PC Manager is not installed, no services.", "电脑管家未安装，无服务可操作。")
                : L.T("Защита QiAnXin не установлена, служб нет.", "QiAnXin protection is not installed, no services.", "奇安信防护未安装，无服务可操作。");
        }

        var running = states.Count(state => state.Installed && state.Running);
        var autostart = states.Count(state => state.Installed && !state.AutostartDisabled);
        return string.Format(
            L.T("Проверка · установлено {0} · работает {1} · автозапуск активен {2}.",
                "Recheck · {0} installed · {1} running · {2} still starting automatically.",
                "复核 · 已安装 {0} 个 · 运行中 {1} 个 · 自启动仍启用 {2} 个。"),
            installed, running, autostart);
    }
}
