namespace HonorMagicBookHelper;

/// <summary>
/// Drivers and updates: only an entry point into the existing window. No list is
/// duplicated here - the driver window has its own logic for matching models,
/// verifying signatures and downloading, and a second copy of it would diverge from the first.
/// </summary>
internal sealed class DriversPage : ControlPanelPage
{
    private readonly Label _versionLabel;
    private readonly Label _updateLabel;
    private readonly Button _updateButton;

    internal DriversPage(ControlPanelForm owner) : base(owner)
    {
        BuildHeader(
            L.T("Драйверы и обновления", "Drivers & updates", "驱动与更新"),
            L.T("BIOS, драйверы с сервера HONOR и обновление программы.",
                "BIOS, drivers from the HONOR server and the application update.",
                "BIOS、荣耀服务器上的驱动，以及本程序的更新。"));

        var section = CreateSection(
            L.T("BIOS и драйверы", "BIOS and drivers", "BIOS 与驱动"),
            L.T("Список собирается в фоне при запуске: окно открывается уже заполненным.",
                "The list is collected in the background at startup: the window opens already filled.",
                "程序启动时会在后台收集设备清单，打开窗口时列表通常已经填好。"),
            PanelIcon.Chip);

        // Both actions sit under each other in this card, so they share one width; the
        // longer caption - "open drivers and BIOS" - decides what that width is.
        var openText = L.T("Открыть драйверы и BIOS", "Open drivers and BIOS", "打开驱动与 BIOS 更新");
        var updateText = L.T("Обновить сейчас", "Update now", "立即更新");
        var actionWidth = ActionButtonWidth(openText, updateText);

        var buttons = CreateRow();
        var open = CreateActionButton(openText, actionWidth, icon: PanelIcon.Open);
        open.Click += (_, _) => Owner.OpenDriverManager();
        buttons.Controls.Add(open);
        section.Controls.Add(buttons);

        _versionLabel = new Label
        {
            Text = string.Empty,
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Muted,
            AutoSize = false,
            Height = LineHeight(AppTheme.LegendFont),
            Margin = new Padding(0, Owner.Scale(Metrics.Space2), 0, 0)
        };
        section.Controls.Add(_versionLabel);

        _updateLabel = new Label
        {
            Text = string.Empty,
            Font = AppTheme.BoldFont,
            ForeColor = AppTheme.Accent,
            AutoSize = false,
            Height = LineHeight(AppTheme.BoldFont),
            Margin = new Padding(0, Owner.Scale(Metrics.Space8), 0, 0)
        };
        section.Controls.Add(_updateLabel);

        _updateButton = CreateActionButton(updateText, actionWidth, icon: PanelIcon.Download);
        _updateButton.Visible = false;
        _updateButton.Click += (_, _) =>
        {
            if (ApplicationUpdateWatcher.Available is { } update)
                Owner.InstallApplicationUpdate(update);
        };
        section.Controls.Add(_updateButton);

        ApplicationUpdateWatcher.Changed += OnApplicationUpdateChanged;
        RefreshState();
    }

    internal override void RefreshState()
    {
        if (IsDisposed)
            return;

        var version = Application.ProductVersion.Split('+')[0];
        _versionLabel.Text = $"{L.T("Версия приложения:", "App version:", "当前版本：")} {version}";

        if (ApplicationUpdateWatcher.Available is { } update)
        {
            _updateLabel.Text = string.Format(
                L.T("Доступно обновление Honor MagicBook Helper {0}",
                    "Honor MagicBook Helper {0} is available",
                    "Honor MagicBook Helper {0} 可更新"),
                update.Version.ToString(3));
            _updateButton.Visible = true;
        }
        else
        {
            _updateLabel.Text = L.T(
                "Обновлений приложения нет.",
                "No application updates.",
                "暂无程序更新。");
            _updateLabel.ForeColor = AppTheme.Muted;
            _updateButton.Visible = false;
        }

        if (ApplicationUpdateWatcher.Available is not null)
            _updateLabel.ForeColor = AppTheme.Accent;
    }

    private void OnApplicationUpdateChanged()
    {
        if (IsDisposed || !IsHandleCreated)
            return;

        try
        {
            // The event comes from a background check: any access to controls
            // must return to the UI thread.
            BeginInvoke(RefreshState);
        }
        catch (InvalidOperationException)
        {
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            ApplicationUpdateWatcher.Changed -= OnApplicationUpdateChanged;
        base.Dispose(disposing);
    }
}
