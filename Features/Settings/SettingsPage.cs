using System.Diagnostics;

namespace HonorMagicBookHelper;

/// <summary>
/// Settings of the application itself rather than of the hardware: language, theme,
/// window behaviour, autostart, the corner cards, the drivers entry and the version with a
/// manual update check. Nothing here goes through the privileged task - these are registry
/// values of this application, not EC or BIOS writes - so every switch applies immediately
/// without a UAC prompt.
///
/// Windows' own dark and light mode lives here as well: it used to sit on the eye comfort
/// page, where the page title and subtitle were about warming the screen, not about the
/// look of the taskbar and the Start menu.
///
/// The language and the theme are the two settings that cannot be applied to a window
/// that already exists: a control reads its caption and its colors once, while it is
/// built. Both therefore end in <see cref="ControlPanelForm.RebuildForAppearanceChange"/>,
/// which is the same path a system theme change takes.
/// </summary>
internal sealed class SettingsPage : ControlPanelPage
{
    // No icons: three labelled options in a 176-point caption column leave about a hundred
    // points per button, and "Match system" with an icon beside it wrapped inside the row.
    private static readonly (AppThemeMode Mode, string Ru, string En, string Zh)[] Themes =
    [
        (AppThemeMode.Dark, "Тёмная", "Dark", "深色"),
        (AppThemeMode.Light, "Светлая", "Light", "浅色"),
        (AppThemeMode.System, "Как в системе", "Match system", "跟随系统")
    ];

    // The three options are written in their own language and are not translated:
    // someone looking for their language reads the name of it, not the word "Chinese".
    private static readonly (AppLanguage Language, string Name)[] Languages =
    [
        (AppLanguage.English, "English"),
        (AppLanguage.Russian, "Русский"),
        (AppLanguage.Chinese, "中文")
    ];

    private static readonly (ControlPanelPlacement Placement, string Ru, string En, string Zh)[] Placements =
    [
        (ControlPanelPlacement.Docked, "По центру", "Centered", "居中滑出"),
        (ControlPanelPlacement.Floating, "Свободное", "Floating", "浮动窗口")
    ];

    private readonly List<(AppThemeMode Mode, RadioButton Button)> _themeButtons = [];
    private readonly List<(AppLanguage Language, RadioButton Button)> _languageButtons = [];
    private readonly List<(ControlPanelPlacement Placement, RadioButton Button)> _placementButtons = [];
    private readonly List<(bool Dark, RadioButton Button)> _windowsThemeButtons = [];
    // Not readonly: the cards are built by the methods below, and a readonly field
    // cannot be assigned from a method the constructor calls.
    private CheckBox _topMost = null!;
    private CheckBox _startup = null!;
    private CheckBox _notifications = null!;
    private Button _resetPosition = null!;
    private Label _updateResult = null!;
    private FlatProgressBar _updateProgress = null!;
    private Button _checkButton = null!;
    private Button _installButton = null!;
    private Label _appearanceStatus = null!;
    private Label _windowStatus = null!;
    private Label _startupStatus = null!;
    private ApplicationUpdate? _pendingUpdate;
    private bool _updating;
    private bool _checking;
    private bool _applying;

    internal SettingsPage(ControlPanelForm owner) : base(owner)
    {
        BuildHeader(
            L.T("Настройки", "Settings", "设置"),
            L.T("Внешний вид, окно, автозапуск, драйверы и обновление программы.",
                "The look, the window, startup, drivers and the application update.",
                "本程序的外观、窗口、启动方式、驱动入口与更新。"));

        // Ordered by what a person comes here for: the look first, then the shape of the
        // window, then the switches that apply at sign-in, then the maintenance entries.
        BuildAppearanceCard();
        BuildWindowCard();
        BuildStartupCard();
        BuildDriversCard();
        BuildAboutCard();

        RefreshState();
    }

    private void BuildAppearanceCard()
    {
        var section = CreateSection(
            L.T("Внешний вид", "Appearance", "外观"),
            null,
            PanelIcon.Theme);

        var themeChoices = new List<RadioButton>();
        foreach (var (mode, ru, en, zh) in Themes)
        {
            var button = CreateChoice(L.T(ru, en, zh));
            button.CheckedChanged += (_, _) =>
            {
                if (!_updating && button.Checked)
                    ApplyTheme(mode);
            };
            _themeButtons.Add((mode, button));
            themeChoices.Add(button);
        }
        section.Controls.Add(CreateLabeledChoiceGroup(
            L.T("Тема", "Theme", "主题"), themeChoices));

        section.Controls.Add(CreateRule());

        var languageChoices = new List<RadioButton>();
        foreach (var (language, name) in Languages)
        {
            // No icons in this row: a globe beside all three names says nothing, and the
            // names are already distinct in their own scripts.
            var button = CreateChoice(name);
            button.CheckedChanged += (_, _) =>
            {
                if (!_updating && button.Checked)
                    ApplyLanguage(language);
            };
            _languageButtons.Add((language, button));
            languageChoices.Add(button);
        }
        section.Controls.Add(CreateLabeledChoiceGroup(
            L.T("Язык", "Language", "语言"), languageChoices));

        section.Controls.Add(CreateRule());

        var windowsChoices = new List<RadioButton>();
        foreach (var (dark, ru, en, zh, icon) in new[]
                 {
                     (true, "Тёмная", "Dark", "深色", PanelIcon.Moon),
                     (false, "Светлая", "Light", "浅色", PanelIcon.Sun)
                 })
        {
            var button = CreateChoice(L.T(ru, en, zh), icon: icon);
            button.CheckedChanged += (_, _) =>
            {
                if (!_updating && button.Checked)
                    ApplyWindowsTheme(dark);
            };
            _windowsThemeButtons.Add((dark, button));
            windowsChoices.Add(button);
        }
        section.Controls.Add(CreateLabeledChoiceGroup(
            L.T("Тема Windows", "Windows theme", "Windows 主题"), windowsChoices));
        section.Controls.Add(CreateDescription(L.T(
            "Меняет оформление самой Windows: панель задач, меню «Пуск» и приложения. На оформление этой панели не влияет.",
            "Changes Windows itself: the taskbar, the Start menu and the applications. It does not change the look of this panel.",
            "改变 Windows 本身的外观：任务栏、开始菜单和其它应用。不影响这个面板的外观。")));

        _appearanceStatus = CreateStatusLabel();
        section.Controls.Add(_appearanceStatus);
    }

    private void BuildWindowCard()
    {
        var section = CreateSection(
            L.T("Окно", "Window", "窗口"),
            L.T("Как панель открывается и остаётся ли поверх других окон.",
                "How the panel opens, and whether it stays above other windows.",
                "面板如何打开，以及是否保持在其他窗口之上。"),
            PanelIcon.Window);

        // The placement comes first in the card: it decides what the window is - a piece of
        // the screen edge or a window the person positions - and the switches below only
        // apply within that choice.
        var placementChoices = new List<RadioButton>();
        foreach (var (placement, ru, en, zh) in Placements)
        {
            var button = CreateChoice(L.T(ru, en, zh));
            button.CheckedChanged += (_, _) =>
            {
                if (!_updating && button.Checked)
                    ApplyPlacement(placement);
            };
            _placementButtons.Add((placement, button));
            placementChoices.Add(button);
        }
        section.Controls.Add(CreateLabeledChoiceGroup(
            L.T("Панель", "Panel", "面板"), placementChoices));

        section.Controls.Add(CreateDescription(L.T(
            "По центру: панель выезжает снизу и не перемещается. Свободное окно можно перетащить, оно помнит место и размер.",
            "Centered: the panel slides up from the bottom edge and cannot be moved. A floating window can be dragged and remembers its position and size.",
            "居中滑出：面板贴着屏幕下方滑出，不能拖动。浮动窗口可以自由拖动，并记住位置和大小。")));

        section.Controls.Add(CreateRule());

        _topMost = CreateSwitch(L.T("Окно поверх остальных", "Window above others", "窗口置顶"),
            PanelIcon.PinTop);
        _topMost.CheckedChanged += (_, _) =>
        {
            if (!_updating)
                Owner.SetTopMost(_topMost.Checked);
        };
        section.Controls.Add(_topMost);

        section.Controls.Add(CreateSwitchRule());

        var resetText = L.T("Сбросить положение", "Reset the position", "重置窗口位置");
        _resetPosition = CreateActionButton(resetText, ActionButtonWidth(resetText),
            icon: PanelIcon.Restore);
        _resetPosition.Margin = new Padding(0, Owner.Scale(Metrics.Space4), 0, Owner.Scale(Metrics.Space2));
        _resetPosition.Click += (_, _) => ResetPanelPosition();
        section.Controls.Add(_resetPosition);
        section.Controls.Add(CreateDescription(L.T(
            "Действует на свободное окно и применяется при следующем открытии панели.",
            "Applies to a floating window and takes effect the next time the panel opens.",
            "仅对浮动窗口生效，并在下次打开面板时应用。")));

        _windowStatus = CreateStatusLabel();
        section.Controls.Add(_windowStatus);
    }

    private void BuildStartupCard()
    {
        var section = CreateSection(
            L.T("Запуск и уведомления", "Startup and notifications", "启动与通知"),
            L.T("Действует сразу, без запроса прав администратора.",
                "Applies at once, without an administrator prompt.",
                "立即生效，不需要管理员权限。"),
            PanelIcon.Power);

        _startup = CreateSwitch(L.T("Запускать вместе с Windows", "Start with Windows", "开机自启动"),
            PanelIcon.Power);
        _startup.CheckedChanged += (_, _) =>
        {
            if (!_updating)
                ApplyStartup(_startup.Checked);
        };
        section.Controls.Add(_startup);

        section.Controls.Add(CreateSwitchRule());

        _notifications = CreateSwitch(L.T("Карточки уведомлений", "Notification cards", "通知卡片"),
            PanelIcon.Notifications);
        _notifications.CheckedChanged += (_, _) =>
        {
            if (!_updating)
                HardwareSettings.NotificationsEnabled = _notifications.Checked;
        };
        section.Controls.Add(_notifications);

        _startupStatus = CreateStatusLabel();
        section.Controls.Add(_startupStatus);
    }

    private void BuildDriversCard()
    {
        var section = CreateSection(
            L.T("Драйверы и BIOS", "Drivers and BIOS", "驱动与 BIOS"),
            L.T("Список собирается в фоне при запуске: окно открывается уже заполненным.",
                "The list is collected in the background at startup: the window opens already filled.",
                "程序启动时会在后台收集设备清单，打开窗口时列表通常已经填好。"),
            PanelIcon.Chip);

        var openText = L.T("Открыть драйверы и BIOS", "Open drivers and BIOS", "打开驱动与 BIOS 更新");
        var open = CreateActionButton(openText, ActionButtonWidth(openText), icon: PanelIcon.Open);
        open.Click += (_, _) => Owner.OpenDriverManager();
        section.Controls.Add(open);
    }

    private void BuildAboutCard()
    {
        var section = CreateSection(
            L.T("О программе", "About", "关于"),
            null,
            PanelIcon.Info);

        section.Controls.Add(new Label
        {
            Text = $"Honor MagicBook Helper {Application.ProductVersion.Split('+')[0]}",
            Font = AppTheme.BoldFont,
            ForeColor = AppTheme.Foreground,
            BackColor = AppTheme.Card,
            AutoSize = false,
            Height = LineHeight(AppTheme.BoldFont),
            Margin = new Padding(0, Owner.Scale(Metrics.Space2), 0, Owner.Scale(Metrics.Space4))
        });

        // One width for the three buttons of this card: rows of different widths read as a
        // pair that was sized by accident, and the longest caption is what should decide
        // how wide they are.
        var checkText = L.T("Проверить обновление", "Check for updates", "检查更新");
        var installText = L.T("Обновить сейчас", "Update now", "立即更新");
        var logText = L.T("Открыть журнал", "Open the log", "打开日志");
        var actionWidth = ActionButtonWidth(checkText, installText, logText);

        var row = CreateRow();
        _checkButton = CreateActionButton(checkText, actionWidth, icon: PanelIcon.UpdateCheck);
        _checkButton.Click += OnCheckForUpdates;
        row.Controls.Add(_checkButton);

        // The install button stays in the row, disabled until a check finds something.
        // It used to appear out of nowhere, which moved the tool button below it and left
        // a gap the height of an empty row; a disabled button says the same thing - there
        // is nothing to install yet - without the layout moving.
        _installButton = CreateActionButton(installText, actionWidth, icon: PanelIcon.Download);
        _installButton.Enabled = false;
        _installButton.Click += (_, _) =>
        {
            if (_pendingUpdate is { } update)
                StartUpdate(update);
        };
        row.Controls.Add(_installButton);
        section.Controls.Add(row);

        _updateResult = new Label
        {
            Text = string.Empty,
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Muted,
            BackColor = AppTheme.Card,
            AutoSize = false,
            Height = LineHeight(AppTheme.LegendFont),
            Margin = new Padding(0, 0, 0, Owner.Scale(Metrics.Space4))
        };
        section.Controls.Add(_updateResult);

        // The download happens here, under the line that announced the update. The bar is
        // hidden until there is something to show.
        _updateProgress = new FlatProgressBar
        {
            Height = Owner.Scale(Metrics.Space6),
            Style = ProgressBarStyle.Continuous,
            Margin = new Padding(0, 0, 0, Owner.Scale(Metrics.Space6)),
            Visible = false
        };
        section.Controls.Add(_updateProgress);

        // The log is the remaining one-off action of the application and belongs next to
        // the version: this is where a person looks when something is wrong.
        var tools = CreateRow();
        var openLog = CreateActionButton(logText, actionWidth, icon: PanelIcon.Log);
        openLog.Click += (_, _) => OpenLog();
        tools.Controls.Add(openLog);
        section.Controls.Add(tools);

        section.Controls.Add(CreateDescription(L.T(
            "Журнал лежит в %LOCALAPPDATA%\\HonorMagicBookHelper.",
            "The log lives in %LOCALAPPDATA%\\HonorMagicBookHelper.",
            "日志位于 %LOCALAPPDATA%\\HonorMagicBookHelper。")));
    }

    internal override void RefreshState()
    {
        if (IsDisposed)
            return;

        _updating = true;
        foreach (var (mode, button) in _themeButtons)
            button.Checked = AppTheme.Mode == mode;
        foreach (var (language, button) in _languageButtons)
            button.Checked = L.Language == language;
        foreach (var (placement, button) in _placementButtons)
            button.Checked = HardwareSettings.ControlPanelPlacement == placement;
        _topMost.Checked = Owner.TopMostEnabled;
        _startup.Checked = StartupManager.IsEnabled;
        _notifications.Checked = HardwareSettings.NotificationsEnabled;
        _resetPosition.Enabled = HardwareSettings.ControlPanelPlacement == ControlPanelPlacement.Floating;

        var dark = SystemTheme.IsDark;
        foreach (var (value, button) in _windowsThemeButtons)
            button.Checked = value == dark;
        _updating = false;
    }

    private void ApplyTheme(AppThemeMode mode)
    {
        if (AppTheme.Mode == mode)
            return;

        AppTheme.SetMode(mode);
        // Every control holds the color it was created with, and the whole palette changes
        // at once here: repainting them one by one would leave the old shade somewhere.
        Owner.RebuildForAppearanceChange();
    }

    private void ApplyLanguage(AppLanguage language)
    {
        if (L.Language == language)
            return;

        L.Set(language);
        // Captions are read from L.T while a control is built; there is no second copy to
        // update, so the window is rebuilt and lands on this page again.
        Owner.RebuildForAppearanceChange();
    }

    /// <summary>
    /// Windows' own light and dark mode - a different setting from this panel's theme.
    /// The two buttons mirror the Windows page it drives: Settings → Personalization → Colors.
    /// </summary>
    private void ApplyWindowsTheme(bool dark)
    {
        try
        {
            if (SystemTheme.IsDark == dark)
                return;

            SystemTheme.SetDark(dark);
            SetApplied(_appearanceStatus);

            // When this panel follows the system, its own palette has to follow too -
            // otherwise the choice would repaint everything except the window it was made in.
            if (AppTheme.Mode == AppThemeMode.System && AppTheme.RefreshFromSystem())
                Owner.RebuildForAppearanceChange();
        }
        catch (Exception exception)
        {
            AppLog.Error("Windows theme switch failed", exception);
            SetStatus(_appearanceStatus, exception.Message, AppTheme.Warning);
            RefreshWindowsTheme();
        }
    }

    private void RefreshWindowsTheme()
    {
        var dark = SystemTheme.IsDark;
        foreach (var (value, button) in _windowsThemeButtons)
            button.Checked = value == dark;
    }

    /// <summary>
    /// The border style, the size and the position of the panel are decided while it is
    /// built, so the choice is applied by rebuilding it - the same path a theme change takes.
    /// The replacement does not slide in: the panel was already open, and an entrance would
    /// read as a second opening.
    /// </summary>
    private void ApplyPlacement(ControlPanelPlacement placement)
    {
        if (HardwareSettings.ControlPanelPlacement == placement)
            return;

        HardwareSettings.ControlPanelPlacement = placement;
        Owner.RebuildForAppearanceChange();
    }

    private void ApplyStartup(bool enabled)
    {
        try
        {
            StartupManager.SetEnabled(enabled);
            SetStatus(_startupStatus, L.T("Сохранено.", "Saved.", "已保存。"), AppTheme.Accent);
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not change the autostart setting", exception);
            // The switch must not keep a state that the registry does not have.
            _updating = true;
            _startup.Checked = StartupManager.IsEnabled;
            _updating = false;
            SetStatus(_startupStatus, L.T("Не удалось изменить автозапуск: ", "Could not change startup: ", "无法修改开机自启动：")
                + exception.Message, AppTheme.Warning);
        }
    }

    /// <summary>
    /// Asks GitHub for the latest release. The answer is shown in place: the release page
    /// is not opened and no other window is brought forward, because the question
    /// "is there a newer version" should not cost a window switch. Installing continues
    /// on this card as well - see <see cref="StartUpdate"/>.
    /// </summary>
    private async void OnCheckForUpdates(object? sender, EventArgs eventArgs)
    {
        if (_checking)
            return;

        _checking = true;
        _checkButton.Enabled = false;
        _installButton.Enabled = false;
        _pendingUpdate = null;
        _updateResult.ForeColor = AppTheme.Muted;
        _updateResult.Text = L.T("Проверка…", "Checking…", "正在检查…");

        try
        {
            var check = await new ApplicationUpdateService().CheckAsync();
            if (IsDisposed)
                return;

            if (check is null)
            {
                // Null is not "no update": GitHub answered with a proxy error, a rate
                // limit or not at all, and the two states must not be shown as one.
                _updateResult.ForeColor = AppTheme.Warning;
                _updateResult.Text = L.T(
                    "GitHub не ответил. Проверьте подключение и повторите.",
                    "GitHub did not answer. Check the connection and try again.",
                    "GitHub 没有响应，请检查网络后重试。");
                return;
            }

            // The tray icon carries the same state: a manual check that finds an update has
            // to light its dot as well, and one that finds nothing has to clear it.
            ApplicationUpdateWatcher.Publish(check.Update);

            if (check.Update is { } update)
            {
                _pendingUpdate = update;
                _updateResult.ForeColor = AppTheme.Accent;
                _updateResult.Text = string.Format(
                    L.T("Доступно обновление {0}, установлена {1}.",
                        "{0} is available, {1} is installed.",
                        "发现新版本 {0}，当前为 {1}。"),
                    update.Version.ToString(3),
                    Application.ProductVersion.Split('+')[0]);
                _installButton.Enabled = true;
                return;
            }

            _pendingUpdate = null;
            _updateResult.Text = check.LatestVersion is { } latest
                ? string.Format(
                    L.T("Установлена последняя версия ({0}).", "The latest version ({0}) is installed.",
                        "已是最新版本（{0}）。"),
                    latest.ToString(3))
                : L.T("Обновлений нет.", "There is no newer version.", "没有更新的版本。");
        }
        catch (Exception exception)
        {
            AppLog.Error("Manual application update check failed", exception);
            if (IsDisposed)
                return;
            _updateResult.ForeColor = AppTheme.Warning;
            _updateResult.Text = L.T(
                "Не удалось проверить обновление: ", "Could not check for updates: ", "检查更新失败：")
                + exception.Message;
        }
        finally
        {
            _checking = false;
            if (!IsDisposed)
                _checkButton.Enabled = true;
        }
    }

    /// <summary>
    /// Downloads and installs the update on this card. The service replaces the running exe
    /// and starts the new build, and that build removes the previous file at startup, so the
    /// whole update is one click and no window switch. Called by the button here, by the
    /// tray menu and by the footer link through
    /// <see cref="ControlPanelForm.InstallApplicationUpdate"/>.
    /// </summary>
    internal void StartUpdate(ApplicationUpdate update)
    {
        if (_applying)
            return;

        // The window is rebuilt when the language or the theme changes, and a download
        // started on the previous copy would otherwise be started a second time here.
        if (ApplicationUpdateService.IsApplying)
        {
            _updateResult.ForeColor = AppTheme.Muted;
            _updateResult.Text = L.T(
                "Обновление уже загружается.", "The update is already being downloaded.",
                "更新正在下载中。");
            return;
        }

        _applying = true;
        _pendingUpdate = update;
        _checkButton.Enabled = false;
        _installButton.Enabled = false;
        _updateResult.ForeColor = AppTheme.Accent;
        _updateResult.Text = L.T("Подключение…", "Connecting…", "正在连接…");
        _updateProgress.Value = 0;
        _updateProgress.Style = ProgressBarStyle.Continuous;
        _updateProgress.Visible = true;

        _ = RunUpdateAsync(update);
    }

    private async Task RunUpdateAsync(ApplicationUpdate update)
    {
        try
        {
            await new ApplicationUpdateService().DownloadAndRestartAsync(
                update, new Progress<ApplicationUpdateProgress>(ShowUpdateProgress));
            // Success ends the process: the new build is already started and the previous
            // exe has been renamed for removal by it.
        }
        catch (Exception exception)
        {
            AppLog.Error("Application update failed", exception);
            if (IsDisposed)
                return;
            _updateProgress.Visible = false;
            _updateResult.ForeColor = AppTheme.Warning;
            _updateResult.Text = DescribeUpdateFailure(exception);
        }
        finally
        {
            _applying = false;
            // The window can be closed while the download runs: the update itself carries on,
            // there is simply nothing left to write the outcome into.
            if (!IsDisposed)
            {
                _checkButton.Enabled = true;
                _installButton.Enabled = _pendingUpdate is not null;
            }
        }
    }

    private void ShowUpdateProgress(ApplicationUpdateProgress progress)
    {
        if (IsDisposed || !_updateProgress.Visible)
            return;

        // Connecting has no share to show yet: the bar stays empty until the first bytes
        // arrive rather than jumping to full on a phase that has no percentage.
        if (progress.Phase != ApplicationUpdatePhase.Connecting)
            _updateProgress.Value = Math.Clamp(progress.Percent, 0, 100);

        _updateResult.Text = progress.Caption();
    }

    /// <summary>
    /// One sentence for a failed download. A timeout is named as such: the HTTP client
    /// reports its own timeout as a cancellation, which says nothing about what happened.
    /// </summary>
    private static string DescribeUpdateFailure(Exception exception)
    {
        var reason = exception is TaskCanceledException
            ? L.T("истекло время ожидания.", "the download timed out.", "等待时间过长，已超时。")
            : exception.Message;
        return L.T("Не удалось обновить программу: ", "Could not update the application: ", "更新失败：")
            + reason;
    }

    private static void OpenLog()
    {
        try
        {
            var path = AppLog.FilePath;
            var target = File.Exists(path) ? $"/select,\"{path}\"" : $"\"{Path.GetDirectoryName(path)}\"";
            using var _ = Process.Start(new ProcessStartInfo("explorer.exe")
            {
                Arguments = target,
                UseShellExecute = true
            });
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not open the log file", exception);
        }
    }

    private void ResetPanelPosition()
    {
        HardwareSettings.ControlPanelBounds = null;
        SetStatus(_windowStatus, L.T(
            "Положение сброшено: свободное окно откроется в правом нижнем углу.",
            "The position is reset: a floating window opens in the bottom-right corner.",
            "已重置：浮动窗口将在右下角打开。"));
    }
}