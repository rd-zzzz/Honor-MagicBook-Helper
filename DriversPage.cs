namespace HonorPCHelper;

/// <summary>
/// Драйверы и обновления: только вход в существующее окно. Никакой список
/// здесь не дублируется - у окна драйверов своя логика сопоставления моделей,
/// проверки подписей и загрузки, и второй её экземпляр разошёлся бы с первым.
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
            L.T("BIOS, драйверы с сервера HONOR и обновление самого приложения.",
                "BIOS, drivers from HONOR and updates of the app itself.",
                "BIOS、荣耀官方驱动，以及本程序自身的更新。"));

        var section = CreateSection(
            L.T("BIOS и драйверы", "BIOS and drivers", "BIOS 与驱动"),
            L.T("Список собирается в фоне при запуске: окно открывается уже заполненным.",
                "The list is collected in the background at startup: the window opens already filled.",
                "程序启动时会在后台收集设备清单，打开窗口时列表通常已经填好。"));

        var buttons = CreateRow();
        var open = CreateActionButton(
            L.T("Открыть драйверы и BIOS", "Open drivers and BIOS", "打开驱动与 BIOS 更新"), 220, 34);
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
            Margin = new Padding(0, Owner.Scale(2), 0, 0)
        };
        section.Controls.Add(_versionLabel);

        _updateLabel = new Label
        {
            Text = string.Empty,
            Font = AppTheme.BoldFont,
            ForeColor = AppTheme.Accent,
            AutoSize = false,
            Height = LineHeight(AppTheme.BoldFont),
            Margin = new Padding(0, Owner.Scale(8), 0, 0)
        };
        section.Controls.Add(_updateLabel);

        _updateButton = CreateActionButton(
            L.T("Обновить сейчас", "Update now", "立即更新"), 150, 34);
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
                L.T("Доступно обновление Honor PC Helper {0}",
                    "Honor PC Helper {0} is available",
                    "Honor PC Helper {0} 可更新"),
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
            // Событие приходит из фоновой проверки: любое обращение к контролам
            // обязано вернуться в поток интерфейса.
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
