using System.Diagnostics;

namespace HonorMagicBookHelper;

/// <summary>
/// Settings of the application itself rather than of the hardware: language, theme,
/// window behaviour, autostart, the corner cards and the version with a manual update
/// check. Nothing here goes through the privileged task - these are registry values of
/// this application, not EC or BIOS writes - so every switch applies immediately without
/// a UAC prompt.
///
/// The language and the theme are the two settings that cannot be applied to a window
/// that already exists: a control reads its caption and its colors once, while it is
/// built. Both therefore end in <see cref="ControlPanelForm.RebuildForAppearanceChange"/>,
/// which is the same path a system theme change takes.
/// </summary>
internal sealed class SettingsPage : ControlPanelPage
{
    private static readonly (AppThemeMode Mode, string Ru, string En, string Zh, PanelIcon Icon)[] Themes =
    [
        (AppThemeMode.Dark, "Тёмная", "Dark", "深色", PanelIcon.Moon),
        (AppThemeMode.Light, "Светлая", "Light", "浅色", PanelIcon.Sun),
        (AppThemeMode.System, "Как в системе", "Match system", "跟随系统", PanelIcon.Theme)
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
    // Not readonly: the cards are built by the three methods below, and a readonly field
    // cannot be assigned from a method the constructor calls.
    private CheckBox _topMost = null!;
    private CheckBox _windowsDark = null!;
    private CheckBox _startup = null!;
    private CheckBox _notifications = null!;
    private Label _updateResult = null!;
    private FlatProgressBar _updateProgress = null!;
    private Button _checkButton = null!;
    private Button _installButton = null!;
    private Label _status = null!;
    private ApplicationUpdate? _pendingUpdate;
    private bool _updating;
    private bool _checking;
    private bool _applying;

    internal SettingsPage(ControlPanelForm owner) : base(owner)
    {
        BuildHeader(
            L.T("Настройки", "Settings", "设置"),
            L.T("Внешний вид, запуск и обновление самой программы.",
                "The look, the startup and the update of the application itself.",
                "本程序的外观、启动方式与更新。"));

        BuildAppearanceSection();
        // The about card stands above the startup switches: the version and the update
        // check are looked at from time to time, while the three switches below are set
        // once. At the design height the page scrolls, and this is what has to stay visible.
        BuildAboutSection();
        BuildBehaviourSection();

        RefreshState();
    }

    private void BuildAppearanceSection()
    {
        var section = CreateSection(
            L.T("Внешний вид", "Appearance", "外观"),
            null,
            PanelIcon.Theme);

        var themeChoices = new List<RadioButton>();
        foreach (var (mode, ru, en, zh, icon) in Themes)
        {
            var button = CreateChoice(L.T(ru, en, zh), icon: icon);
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

        // Not this application's theme: the switch below repaints Windows itself. It sits
        // under the same caption on purpose - the two are one word apart in both places, and
        // a row that says "Windows" is the only cheap way to keep them apart.
        _windowsDark = CreateSwitch(
            L.T("Тёмная тема Windows", "Windows dark mode", "Windows 深色模式"), PanelIcon.Moon);
        _windowsDark.CheckedChanged += (_, _) =>
        {
            if (!_updating)
                ApplyWindowsTheme(_windowsDark.Checked);
        };
        section.Controls.Add(_windowsDark);
        section.Controls.Add(CreateSwitchRule());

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
    }

    private void BuildBehaviourSection()
    {
        var section = CreateSection(
            L.T("Окно и запуск", "Window and startup", "窗口与启动"),
            L.T("Действует сразу, без запроса прав администратора.",
                "Applies at once, without an administrator prompt.",
                "立即生效，不需要管理员权限。"),
            PanelIcon.PinTop);

        // The placement comes first in the card: it decides what the window is - a piece of
        // the screen edge or a window the person positions - and the three switches below
        // only apply within that choice.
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
            if (_updating)
                return;
            HardwareSettings.NotificationsEnabled = _notifications.Checked;
        };
        section.Controls.Add(_notifications);

        _status = CreateStatusLabel();
        section.Controls.Add(_status);
    }

    private void BuildAboutSection()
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

        // One width for all four buttons of this card: two rows of different widths read as
        // a pair that was sized by accident, and the longest caption is what should decide
        // how wide they are.
        var checkText = L.T("Проверить обновление", "Check for updates", "检查更新");
        var installText = L.T("Обновить сейчас", "Update now", "立即更新");
        var logText = L.T("Открыть журнал", "Open the log", "打开日志");
        var resetText = L.T("Сбросить положение", "Reset the position", "重置窗口位置");
        var actionWidth = ActionButtonWidth(checkText, installText, logText, resetText);

        var row = CreateRow();
        _checkButton = CreateActionButton(checkText, actionWidth, icon: PanelIcon.RefreshRate);
        _checkButton.Click += OnCheckForUpdates;
        row.Controls.Add(_checkButton);

        // The install button stays in the row, disabled until a check finds something.
        // It used to appear out of nowhere, which moved the two tool buttons below it and
        // left a gap the height of an empty row; a disabled button says the same thing -
        // there is nothing to install yet - without the layout moving.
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

        // The download happens here, under the line that announced the update: installing
        // used to switch to the driver window, which is about BIOS and drivers and has
        // nothing to do with the application's own version. The bar is hidden until there
        // is something to show, and a hidden child takes no space in the card.
        _updateProgress = new FlatProgressBar
        {
            Height = Owner.Scale(Metrics.Space6),
            Style = ProgressBarStyle.Continuous,
            Margin = new Padding(0, 0, 0, Owner.Scale(Metrics.Space6)),
            Visible = false
        };
        section.Controls.Add(_updateProgress);

        // The two buttons have nothing to do with the update check, but they are the
        // remaining one-off actions of the application and belong next to the version:
        // this is where a person looks when something is wrong.
        var tools = CreateRow();
        var openLog = CreateActionButton(logText, actionWidth, icon: PanelIcon.Log);
        openLog.Click += (_, _) => OpenLog();
        tools.Controls.Add(openLog);

        var resetBounds = CreateActionButton(resetText, actionWidth);
        resetBounds.Click += (_, _) => ResetPanelPosition();
        tools.Controls.Add(resetBounds);
        section.Controls.Add(tools);

        section.Controls.Add(CreateDescription(L.T(
            "Положение свободного окна применяется при следующем открытии панели. Журнал лежит в %LOCALAPPDATA%\\HonorMagicBookHelper.",
            "The position of a floating window applies the next time the panel opens. The log lives in %LOCALAPPDATA%\\HonorMagicBookHelper.",
            "浮动窗口的位置在下次打开面板时生效。日志位于 %LOCALAPPDATA%\\HonorMagicBookHelper。")));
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
        _windowsDark.Checked = SystemTheme.IsDark;
        _startup.Checked = StartupManager.IsEnabled;
        _notifications.Checked = HardwareSettings.NotificationsEnabled;
        _updating = false;
    }

    /// <summary>
    /// Switches Windows itself, not this window. When the application follows the system, its
    /// own palette has to follow too - otherwise the switch would repaint everything except
    /// the window it is in, and the row above would look out of date.
    /// </summary>
    private void ApplyWindowsTheme(bool dark)
    {
        try
        {
            if (SystemTheme.IsDark == dark)
                return;

            SystemTheme.SetDark(dark);
            if (AppTheme.Mode == AppThemeMode.System && AppTheme.RefreshFromSystem())
                Owner.RebuildForAppearanceChange();
        }
        catch (Exception exception)
        {
            AppLog.Error("Windows theme switch failed", exception);
            _updating = true;
            _windowsDark.Checked = SystemTheme.IsDark;
            _updating = false;
        }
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
            SetStatus(_status, L.T("Сохранено.", "Saved.", "已保存。"), AppTheme.Accent);
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not change the autostart setting", exception);
            // The switch must not keep a state that the registry does not have.
            _updating = true;
            _startup.Checked = StartupManager.IsEnabled;
            _updating = false;
            SetStatus(_status, L.T("Не удалось изменить автозапуск: ", "Could not change startup: ", "无法修改开机自启动：")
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
    /// tray menu and by the drivers page through <see cref="ControlPanelForm.InstallApplicationUpdate"/>.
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
        SetStatus(_status, L.T(
            "Положение сброшено: свободное окно откроется в правом нижнем углу.",
            "The position is reset: a floating window opens in the bottom-right corner.",
            "已重置：浮动窗口将在右下角打开。"));
        // The status line is shared with the startup switch; it lives in the other card, so
        // the sentence is repeated here instead of being invisible above.
        _updateResult.ForeColor = AppTheme.Muted;
        _updateResult.Text = L.T(
            "Положение окна сброшено.", "The window position is reset.", "窗口位置已重置。");
    }
}
