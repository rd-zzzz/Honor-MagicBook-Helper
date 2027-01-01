using System.Diagnostics;

namespace HonorMagicBookHelper;

/// <summary>
/// Settings of the application itself rather than of the hardware: language, theme,
/// window behaviour, autostart, the corner cards, the drivers entry and the version with a
/// manual update check. Registry-backed switches apply immediately without a UAC prompt;
/// task rebinding and cleanup invoke the elevated helper.
///
/// Windows' own dark and light mode lives here as well: it used to sit on the eye comfort
/// page, which is about warming the screen, not about the look of the taskbar and the
/// Start menu.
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
        (ControlPanelPlacement.DockedLeft, "Слева", "Left", "靠左滑出"),
        (ControlPanelPlacement.Floating, "Свободное", "Floating", "浮动窗口")
    ];

    private readonly List<(AppThemeMode Mode, RadioButton Button)> _themeButtons = [];
    private readonly List<(AppLanguage Language, RadioButton Button)> _languageButtons = [];
    private readonly List<(ControlPanelPlacement Placement, RadioButton Button)> _placementButtons = [];
    private readonly List<(bool Dark, RadioButton Button)> _windowsThemeButtons = [];
    // Not readonly: the cards are built by the methods below, and a readonly field
    // cannot be assigned from a method the constructor calls.
    private CheckBox _topMost = null!;
    private CheckBox _wallpaperSync = null!;
    private FlatPickerButton _lightWallpaper = null!;
    private FlatPickerButton _darkWallpaper = null!;
    private Control _wallpaperRows = null!;
    private Label _wallpaperSlideshowNote = null!;
    private Label _wallpaperStatus = null!;
    private int _wallpaperGeneration;
    private CheckBox _startup = null!;
    private CheckBox _notifications = null!;
    // The card that holds the binding row: the overview's hint scrolls to where it starts.
    private Card _startupSection = null!;
    private FlatActionButton _rebindTask = null!;
    private Label _taskStatus = null!;
    private bool _checkingTask;
    private bool _rebindingTask;
    // Whether the row is to be marked as soon as the background inspection says it can be
    // pressed: the overview can be clicked before that answer arrives.
    private bool _pendingTaskHighlight;
    private Button _resetPosition = null!;
    private Label _updateResult = null!;
    private FlatProgressBar _updateProgress = null!;
    private FlatActionButton _updateAction = null!;
    private string _checkText = string.Empty;
    private string _installText = string.Empty;
    private string _checkingText = string.Empty;
    private string _downloadingText = string.Empty;
    private Button _selfTestRun = null!;
    private Button _selfTestCopy = null!;
    private Button _selfTestOpen = null!;
    private Label _selfTestStatus = null!;
    private SelfTestReport? _selfTestReport;
    private bool _selfTesting;
    private int _selfTestAttempt;
    private Button _uninstall = null!;
    private FlatActionButton _driverBackup = null!;
    private FlatActionButton _driverRestore = null!;
    private Label _driverTransferStatus = null!;
    private FlatProgressBar _driverTransferProgress = null!;
    private string? _driverBusyMessage;
    private Label _appearanceStatus = null!;
    private Label _windowStatus = null!;
    private Label _startupStatus = null!;
    private Label _uninstallStatus = null!;
    private ApplicationUpdate? _pendingUpdate;
    private bool _updating;
    private bool _checking;
    private bool _applying;
    private bool _cleaningUp;

    internal SettingsPage(ControlPanelForm owner) : base(owner)
    {
        BuildHeader(
            L.T("Настройки", "Settings", "设置"));

        // Ordered by what a person comes here for: the look first, then the shape of the
        // window, then the switches that apply at sign-in, then the maintenance entries.
        BuildAppearanceCard();
        BuildWindowCard();
        BuildStartupCard();
        BuildDriversCard();
        BuildSelfTestCard();
        BuildAboutCard();
        BuildUninstallCard();

        WallpaperSync.AutomaticSwitchFinished += OnWallpaperSwitched;
        ApplicationUpdateWatcher.Changed += OnApplicationUpdateStateChanged;
        ApplicationUpdateService.ActiveStateChanged += OnApplicationUpdateStateChanged;
        DriverTransferService.ActiveStateChanged += OnDriverTransferStateChanged;
        RefreshState();
        SyncDriverTransferState();
        if (HardwareSelfTestService.ActiveRun is { IsCompleted: false })
            _ = RunSelfTestAsync();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            WallpaperSync.AutomaticSwitchFinished -= OnWallpaperSwitched;
            ApplicationUpdateWatcher.Changed -= OnApplicationUpdateStateChanged;
            ApplicationUpdateService.ActiveStateChanged -= OnApplicationUpdateStateChanged;
            DriverTransferService.ActiveStateChanged -= OnDriverTransferStateChanged;
        }
        base.Dispose(disposing);
    }

    private void OnWallpaperSwitched()
    {
        if (IsDisposed || !IsHandleCreated)
            return;
        try
        {
            BeginInvoke(() =>
            {
                if (!IsDisposed)
                    _wallpaperSlideshowNote.Visible = DesktopWallpaper.IsSlideshow;
            });
        }
        catch (InvalidOperationException) when (IsDisposed || !IsHandleCreated) { }
    }

    protected override void OnHandleCreated(EventArgs eventArgs)
    {
        base.OnHandleCreated(eventArgs);
        SyncDriverTransferState();
    }

    /// <summary>
    /// The mark belongs to the visit it was put on for. Leaving the page or the panel takes
    /// it off, so coming back does not find a red row that is no longer the reason for being
    /// here.
    /// </summary>
    protected override void OnVisibleChanged(EventArgs eventArgs)
    {
        base.OnVisibleChanged(eventArgs);
        if (!Visible)
            ClearTaskBindingHighlight();
    }

    private void OnApplicationUpdateStateChanged()
    {
        if (IsDisposed || !IsHandleCreated)
            return;

        try
        {
            BeginInvoke(() =>
            {
                if (!IsDisposed)
                    SyncApplicationUpdateState();
            });
        }
        catch (InvalidOperationException)
        {
        }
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
            "Меняет только тему Windows.",
            "Switches only the Windows theme.",
            "仅切换系统深浅色。")));

        section.Controls.Add(CreateSwitchRule());

        _wallpaperSync = CreateSwitch(L.T(
            "Обои вслед за темой",
            "Wallpaper follows the theme",
            "随主题切换壁纸"));
        _wallpaperSync.CheckedChanged += (_, _) =>
        {
            if (!_updating)
                _ = ApplyWallpaperSyncAsync(_wallpaperSync.Checked);
        };
        section.Controls.Add(_wallpaperSync);

        // The slideshow warning is a condition, not a rule of the feature: it only appears
        // where setting a picture would stop something the person is using.
        _wallpaperSlideshowNote = CreateDescription(L.T(
            "Сейчас идёт слайд-шоу: выбранная картинка его остановит.",
            "A slideshow is running: setting a picture stops it.",
            "当前在放映幻灯片，换成图片会停止放映。"));
        _wallpaperSlideshowNote.Visible = !DesktopWallpaper.IsSinglePicture;
        section.Controls.Add(_wallpaperSlideshowNote);

        _wallpaperRows = BuildWallpaperRows();
        section.Controls.Add(_wallpaperRows);

        _wallpaperStatus = CreateStatusLabel();
        section.Controls.Add(_wallpaperStatus);

        _appearanceStatus = CreateStatusLabel();
        section.Controls.Add(_appearanceStatus);
    }

    /// <summary>
    /// The two pictures, one row each: the caption names the mode, and the picker shows the
    /// chosen picture as a thumbnail in front of its file name. Drawn like the labelled groups
    /// above - same caption column, same row height - because it is the same kind of row, only
    /// the value is a file rather than one of a few options.
    ///
    /// The value opens a row of thumbnails instead of a menu of file names: the pictures
    /// Windows keeps as recent backgrounds are named img0.jpg and img20.jpg, so a list of
    /// names says nothing about which one is which. The thumbnails are the same five Windows
    /// shows on its own background page, from the same registry list.
    /// </summary>
    private Control BuildWallpaperRows()
    {
        var rowHeight = Owner.Scale(Metrics.RowHeight * 2) + Owner.Scale(Metrics.Space8);
        var table = new TableLayoutPanel
        {
            ColumnCount = 2,
            RowCount = 3,
            AutoSize = false,
            Height = rowHeight,
            BackColor = AppTheme.Card,
            Margin = new Padding(0, 0, 0, 0),
            Padding = Padding.Empty
        };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Owner.Scale(Metrics.LabeledCaptionWidth)));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        // Three rows of fixed heights, with a spacer between the two settings: as two equal
        // halves of the table, the gap had to come from a margin on one of them, and the
        // picker in that row came out shorter than the one below it.
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, Owner.Scale(Metrics.RowHeight)));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, Owner.Scale(Metrics.Space8)));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, Owner.Scale(Metrics.RowHeight)));
        table.Controls.Add(new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = AppTheme.Card,
            Margin = Padding.Empty
        }, 0, 1);
        table.SetColumnSpan(table.GetControlFromPosition(0, 1)!, 2);

        _lightWallpaper = AddWallpaperRow(table, 0, L.T("Светлая", "Light", "浅色"), dark: false);
        _darkWallpaper = AddWallpaperRow(table, 2, L.T("Тёмная", "Dark", "深色"), dark: true);
        return table;
    }

    private FlatPickerButton AddWallpaperRow(
        TableLayoutPanel table, int row, string caption, bool dark)
    {
        table.Controls.Add(new FlatLabel
        {
            Text = caption,
            Font = AppTheme.BaseFont,
            ForeColor = AppTheme.Foreground,
            BackColor = AppTheme.Card,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Margin = Padding.Empty
        }, 0, row);

        var picker = new FlatPickerButton
        {
            Text = L.T("не выбрана", "not chosen", "未选择"),
            Dock = DockStyle.Fill,
            Margin = Padding.Empty
        };
        picker.Click += (_, _) => OpenWallpaperPicker(dark);
        table.Controls.Add(picker, 1, row);
        return picker;
    }

    /// <summary>
    /// Opens the row of thumbnails under the picker that was clicked. Picking a picture there
    /// applies it; the last tile reports <see cref="WallpaperPickerPopup.Browse"/> instead and
    /// opens the file dialog, for pictures that are not among the recent five.
    /// </summary>
    private void OpenWallpaperPicker(bool dark)
    {
        var picker = dark ? _darkWallpaper : _lightWallpaper;
        WallpaperPickerPopup.Open(
            picker,
            DesktopWallpaper.Recent(),
            dark ? HardwareSettings.WallpaperDarkPath : HardwareSettings.WallpaperLightPath,
            chosen =>
            {
                if (chosen == WallpaperPickerPopup.Browse)
                    _ = ChooseWallpaperAsync(dark);
                else
                    _ = AssignWallpaperAsync(dark, chosen);
            });
    }

    private void BuildWindowCard()
    {
        var section = CreateSection(
            L.T("Окно", "Window", "窗口"),
            null,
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
            "По центру и слева панель выезжает снизу и не двигается. Свободное окно можно перетаскивать, оно помнит место и размер.",
            "Centered and left panels slide up from the bottom and stay put. A floating window can be dragged and remembers its place and size.",
            "居中或靠左时从屏幕底部滑出，位置固定。浮动窗口可拖动，并记住位置和大小。")));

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
        _resetPosition.Margin = new Padding(0, Owner.Scale(Metrics.Space4), 0, Owner.Scale(Metrics.Space8));
        _resetPosition.Click += (_, _) => ResetPanelPosition();
        section.Controls.Add(_resetPosition);
        section.Controls.Add(CreateDescription(L.T(
            "Только для свободного окна.",
            "Floating window only.",
            "仅对浮动窗口生效。")));

        _windowStatus = CreateStatusLabel();
        section.Controls.Add(_windowStatus);
    }

    private void BuildStartupCard()
    {
        var section = CreateSection(
            L.T("Запуск и уведомления", "Startup and notifications", "启动与通知"),
            null,
            PanelIcon.Power);
        _startupSection = section;

        _startup = CreateSwitch(L.T("Запускать вместе с Windows", "Start with Windows", "开机自启动"),
            PanelIcon.WinKey);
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

        section.Controls.Add(CreateRule());

        var rebindText = L.T("Привязать к этому файлу", "Bind current path", "绑定当前路径");
        _rebindTask = CreateActionButton(rebindText, ActionButtonWidth(rebindText), icon: PanelIcon.Shield);
        _rebindTask.Enabled = false;
        _rebindTask.Click += async (_, _) => await RebindTaskAsync();
        section.Controls.Add(CreateGroupCaptionWithAction(
            L.T("Задача без запросов UAC", "UAC-free hardware task", "免 UAC 后台任务"),
            _rebindTask));

        _taskStatus = CreateStatusLabel();
        section.Controls.Add(_taskStatus);
    }

    private void OnDriverTransferStateChanged()
    {
        if (IsDisposed || !IsHandleCreated)
            return;

        try
        {
            BeginInvoke(() =>
            {
                if (!IsDisposed)
                    SyncDriverTransferState();
            });
        }
        catch (InvalidOperationException)
        {
        }
    }

    private void SyncDriverTransferState()
    {
        if (IsDisposed)
            return;

        var snapshot = DriverTransferService.CurrentSnapshot;
        if (snapshot.StillRunningInBackground)
        {
            _driverBusyMessage = null;
            _driverBackup.Enabled = false;
            _driverRestore.Enabled = false;
            _driverTransferProgress.Style = ProgressBarStyle.Marquee;
            _driverTransferProgress.Visible = true;
            SetStatus(_driverTransferStatus, DriverTransferService.FormatStatus(snapshot), AppTheme.Muted);
            return;
        }

        if (snapshot.IsActive)
        {
            _driverBusyMessage = null;
            _driverBackup.Enabled = false;
            _driverRestore.Enabled = false;
            if (snapshot.Percent is { } percent)
            {
                _driverTransferProgress.Style = ProgressBarStyle.Continuous;
                _driverTransferProgress.Value = Math.Clamp(percent, 0, 100);
            }
            else
            {
                _driverTransferProgress.Style = ProgressBarStyle.Marquee;
            }
            _driverTransferProgress.Visible = true;
            SetBusy(_driverTransferStatus, DriverTransferService.FormatStatus(snapshot));
            return;
        }

        _driverBackup.Enabled = true;
        _driverRestore.Enabled = true;
        _driverTransferProgress.Visible = false;
        if (!string.IsNullOrEmpty(_driverBusyMessage))
            SetStatus(_driverTransferStatus, _driverBusyMessage, AppTheme.Danger);
        else if (snapshot.LastCancelled)
            SetStatus(_driverTransferStatus, DriverTransferService.FormatStatus(snapshot), AppTheme.Muted);
        else if (snapshot.LastResult is { } result)
            SetStatus(_driverTransferStatus, DriverTransferService.FormatStatus(snapshot),
                result.Succeeded ? AppTheme.Accent : AppTheme.Danger);
        else
            SetStatus(_driverTransferStatus, null);
    }

    private void ShowDriverBackupMenu()
    {
        DriverTransferDialogs.ShowBackupTargetMenu(_driverBackup, Owner, path =>
            _ = RunDriverTransferAsync(() => DriverTransferService.StartBackupAsync(path)));
    }

    private void ShowDriverRestoreMenu()
    {
        DriverTransferDialogs.ShowRestoreSourceMenu(_driverRestore, Owner, path =>
            _ = RunDriverTransferAsync(() => DriverTransferService.StartRestoreAsync(path)));
    }

    private async Task RunDriverTransferAsync(Func<Task<DriverTransferResult>> start)
    {
        _driverBusyMessage = null;
        try
        {
            var result = await start();
            if (IsDisposed)
                return;

            // Surface a cross-process lock refusal even when no in-process transfer snapshot exists.
            if (!result.Succeeded && !result.IsInterim
                && !DriverTransferService.CurrentSnapshot.IsActive
                && !DriverTransferService.CurrentSnapshot.StillRunningInBackground
                && !ReferenceEquals(DriverTransferService.CurrentSnapshot.LastResult, result))
            {
                _driverBusyMessage = result.Error;
            }
            SyncDriverTransferState();
        }
        catch (OperationCanceledException)
        {
            if (!IsDisposed)
                SyncDriverTransferState();
        }
        catch (Exception exception)
        {
            AppLog.Error("Driver transfer failed", exception);
            if (!IsDisposed)
            {
                _driverBusyMessage = exception.Message;
                SyncDriverTransferState();
            }
        }
    }

    private TableLayoutPanel CreateEqualActionRow(params Button[] buttons)
    {
        var gap = Owner.Scale(Metrics.ActionButtonGap);
        var grid = new TableLayoutPanel
        {
            ColumnCount = buttons.Length > 0 ? buttons.Length * 2 - 1 : 1,
            RowCount = 1,
            AutoSize = false,
            Height = Owner.Scale(Metrics.ActionButtonHeight),
            BackColor = AppTheme.Card,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        for (var index = 0; index < buttons.Length; index++)
        {
            if (index > 0)
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, gap));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F / buttons.Length));
            var button = buttons[index];
            button.Dock = DockStyle.Fill;
            button.Margin = Padding.Empty;
            grid.Controls.Add(button, index * 2, 0);
        }

        return grid;
    }

    private void BuildDriversCard()
    {
        var section = CreateSection(
            L.T("Драйверы и BIOS", "Drivers and BIOS", "驱动与 BIOS"),
            null,
            PanelIcon.Chip);

        var openText = L.T("Обновления", "Updates", "驱动更新");
        var backupText = L.T("Копия", "Back up", "备份驱动");
        var restoreText = L.T("Восстановить", "Restore", "恢复驱动");

        var open = CreateActionButton(openText, icon: PanelIcon.Open);
        open.Click += (_, _) => Owner.OpenDriverManager();

        _driverBackup = CreateActionButton(backupText, icon: PanelIcon.Download);
        _driverBackup.Click += (_, _) => ShowDriverBackupMenu();

        _driverRestore = CreateActionButton(restoreText, icon: PanelIcon.Restore);
        _driverRestore.Click += (_, _) => ShowDriverRestoreMenu();

        section.Controls.Add(CreateEqualActionRow(open, _driverBackup, _driverRestore));

        _driverTransferStatus = CreateStatusLabel();
        section.Controls.Add(_driverTransferStatus);

        _driverTransferProgress = new FlatProgressBar
        {
            Height = Owner.Scale(Metrics.Space6),
            Style = ProgressBarStyle.Marquee,
            Margin = new Padding(0, Owner.Scale(Metrics.Space4), 0, 0),
            Visible = false
        };
        section.Controls.Add(_driverTransferProgress);
    }

    private void BuildSelfTestCard()
    {
        var section = CreateSection(
            L.T("Проверка оборудования", "Hardware self-test", "硬件兼容性自检"),
            L.T("Локально проверяет поддерживаемые функции и сохраняет обезличенный отчёт.",
                "Checks supported hardware features locally and saves a sanitized report.",
                "检测本机支持的硬件功能并生成脱敏报告。"),
            PanelIcon.SelfTest);

        var runText = L.T("Запустить тест", "Run self-test", "开始自检");
        var copyText = L.T("Копировать", "Copy report", "复制报告");
        var openText = L.T("Открыть файл", "Open report", "打开报告");

        _selfTestRun = CreateActionButton(runText,
            variant: ActionButtonVariant.Primary, icon: PanelIcon.SelfTest);
        _selfTestRun.Click += async (_, _) => await RunSelfTestAsync();

        var hasExisting = File.Exists(HardwareSelfTestService.ReportPath);
        _selfTestCopy = CreateActionButton(copyText, icon: PanelIcon.Copy);
        _selfTestCopy.Enabled = hasExisting;
        _selfTestCopy.Click += (_, _) => CopySelfTestReport();

        _selfTestOpen = CreateActionButton(openText, icon: PanelIcon.Open);
        _selfTestOpen.Enabled = hasExisting;
        _selfTestOpen.Click += (_, _) => OpenSelfTestReport();

        section.Controls.Add(CreateEqualActionRow(_selfTestRun, _selfTestCopy, _selfTestOpen));

        _selfTestStatus = CreateStatusLabel();
        section.Controls.Add(_selfTestStatus);
    }

    private async Task RunSelfTestAsync()
    {
        if (_selfTesting)
            return;

        _selfTesting = true;
        var attempt = ++_selfTestAttempt;
        _selfTestRun.Enabled = false;
        _selfTestCopy.Enabled = false;
        _selfTestOpen.Enabled = false;
        SetBusy(_selfTestStatus, L.T("Проверяю интерфейсы…", "Running self-test…", "正在探测硬件接口…"));

        try
        {
            // A rebuilt settings page joins the existing run without another privileged request.
            var run = HardwareSelfTestService.ActiveRun is { IsCompleted: false } existing
                ? existing
                : HardwareSelfTestService.RunAsync(Owner.RequestSensorRefreshAsync());
            if (await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(30))) != run)
            {
                // The worker may still be inside a wedged native call. Stop blocking the
                // page on it, allow a fresh run, and still adopt its report if it finishes.
                HardwareSelfTestService.ForgetRun(run);
                if (!IsDisposed)
                {
                    SetStatus(_selfTestStatus, L.T(
                        "Проверка заняла слишком много времени. Попробуйте снова.",
                        "The self-test is taking too long. Please try again.",
                        "自检耗时过长，请重试。"), AppTheme.Danger);
                    _ = ObserveLateSelfTestAsync(run, attempt);
                }
                return;
            }
            var report = await run;
            if (IsDisposed || attempt != _selfTestAttempt)
                return;

            _selfTestReport = report;
            SetStatus(_selfTestStatus, FormatSelfTestSummary(report), AppTheme.Accent);
        }
        catch (TimeoutException)
        {
            AppLog.Error("Hardware self-test timed out");
            if (IsDisposed)
                return;

            SetStatus(_selfTestStatus, L.T(
                "Проверка заняла слишком много времени. Попробуйте снова.",
                "The self-test timed out. Please try again.",
                "自检超时，请稍后重试。"), AppTheme.Danger);
        }
        catch (Exception exception)
        {
            AppLog.Error("Hardware self-test failed", exception);
            if (IsDisposed)
                return;

            SetStatus(_selfTestStatus, L.T(
                "Не удалось выполнить проверку, подробности в журнале.",
                "Could not finish the self-test. See the log for details.",
                "自检未能完成，详情见日志。"), AppTheme.Danger);
        }
        finally
        {
            _selfTesting = false;
            if (!IsDisposed)
            {
                _selfTestRun.Enabled = true;
                var hasReport = _selfTestReport is not null || File.Exists(HardwareSelfTestService.ReportPath);
                _selfTestCopy.Enabled = hasReport;
                _selfTestOpen.Enabled = hasReport;
            }
        }
    }

    private async Task ObserveLateSelfTestAsync(Task<SelfTestReport> run, int attempt)
    {
        try
        {
            var report = await run;
            if (IsDisposed || attempt != _selfTestAttempt)
                return;
            _selfTestReport = report;
            SetStatus(_selfTestStatus, FormatSelfTestSummary(report), AppTheme.Accent);
            if (!_selfTesting)
            {
                _selfTestCopy.Enabled = true;
                _selfTestOpen.Enabled = true;
            }
        }
        catch (Exception exception)
        {
            AppLog.Error("Late self-test failed", exception);
            if (!IsDisposed && attempt == _selfTestAttempt && !_selfTesting)
                SetStatus(_selfTestStatus, L.T(
                    "Не удалось выполнить проверку, подробности в журнале.",
                    "Could not finish the self-test. See the log for details.",
                    "自检未能完成，详情见日志。"), AppTheme.Danger);
        }
    }

    private static string FormatSelfTestSummary(SelfTestReport report)
    {
        var parts = new List<string>
        {
            L.T("Готово", "Done", "已完成"),
            string.Format(L.T("поддерживается {0}", "supported {0}", "支持 {0}"), report.SupportedCount),
            string.Format(L.T("не поддерживается {0}", "unsupported {0}", "不支持 {0}"), report.UnsupportedCount)
        };
        if (report.NotPresentCount > 0)
            parts.Add(string.Format(L.T("отсутствует {0}", "not present {0}", "未检测到 {0}"), report.NotPresentCount));
        if (report.UnavailableCount > 0)
            parts.Add(string.Format(L.T("недоступно {0}", "unavailable {0}", "暂不可用 {0}"), report.UnavailableCount));
        if (report.UnverifiedCount > 0)
            parts.Add(string.Format(L.T("не подтверждено {0}", "unverified {0}", "待验证 {0}"), report.UnverifiedCount));
        parts.Add(string.Format(L.T("внимание {0}", "attention {0}", "需关注 {0}"), report.AttentionCount));
        return string.Join(" · ", parts);
    }

    private void CopySelfTestReport()
    {
        try
        {
            var text = _selfTestReport?.ReportText ?? (File.Exists(HardwareSelfTestService.ReportPath)
                ? File.ReadAllText(HardwareSelfTestService.ReportPath)
                : null);
            if (string.IsNullOrEmpty(text))
                return;

            Clipboard.SetText(text);
            SetStatus(_selfTestStatus, L.T(
                "Отчёт скопирован в буфер обмена.",
                "Report copied to the clipboard.",
                "报告已复制到剪贴板。"), AppTheme.Accent);
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not copy self-test report", exception);
            SetStatus(_selfTestStatus, L.T(
                "Не удалось скопировать отчёт.",
                "Could not copy the report.",
                "无法复制报告。"), AppTheme.Danger);
        }
    }

    private void OpenSelfTestReport()
    {
        try
        {
            var path = _selfTestReport?.FilePath ?? HardwareSelfTestService.ReportPath;
            if (!File.Exists(path))
                return;

            using var _ = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not open self-test report", exception);
            SetStatus(_selfTestStatus, L.T(
                "Не удалось открыть файл отчёта.",
                "Could not open the report file.",
                "无法打开报告文件。"), AppTheme.Danger);
        }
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
        // how wide they are. The first button changes its caption with the update state, so
        // every state's caption is measured too: a button that re-measured itself would push
        // its neighbours sideways the moment a check finished under the pointer.
        _checkText = L.T("Проверить обновление", "Check for updates", "检查更新");
        _installText = L.T("Обновить сейчас", "Update now", "立即更新");
        _checkingText = L.T("Проверка…", "Checking…", "正在检查…");
        _downloadingText = L.T("Загрузка…", "Downloading…", "正在下载…");
        var releasesText = L.T("Список версий", "All releases", "版本列表");
        var logText = L.T("Открыть журнал", "Open the log", "打开日志");

        // One button for both halves of the update: it checks while there is nothing to
        // install and installs as soon as there is. Two buttons meant the install action sat
        // greyed out doing nothing until a check found something, and the row had no room
        // left for the one action it was actually missing.
        _updateAction = CreateActionButton(_checkText, icon: PanelIcon.UpdateCheck);
        _updateAction.Click += (_, _) =>
        {
            if (_pendingUpdate is { } update)
            {
                StartUpdate(update);
                return;
            }

            OnCheckForUpdates(_updateAction, EventArgs.Empty);
        };

        // The release list, for when the check cannot answer: a browser shows what versions
        // exist even while GitHub rate-limits this address or the update client is blocked.
        var releases = CreateActionButton(releasesText, icon: PanelIcon.Open);
        releases.Click += (_, _) => OpenReleasesPage();

        // The log is the remaining one-off action of the application and belongs next to
        // the version: this is where a person looks when something is wrong.
        var openLog = CreateActionButton(logText, icon: PanelIcon.Log);
        openLog.Click += (_, _) => OpenLog();
        section.Controls.Add(CreateEqualActionRow(_updateAction, releases, openLog));

        _updateResult = new Label
        {
            Text = string.Empty,
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Muted,
            BackColor = AppTheme.Card,
            AutoSize = false,
            Height = LineHeight(AppTheme.LegendFont),
            Margin = new Padding(0, 0, 0, Owner.Scale(Metrics.Space4)),
            Visible = false
        };
        // The line is empty until the first check, and an empty label still takes its
        // height: the card would show a gap between the update buttons and the log
        // button. Every assignment below writes a sentence, so following the text keeps
        // the visibility from being forgotten at one of them.
        _updateResult.TextChanged += (_, _) => _updateResult.Visible = _updateResult.Text.Length > 0;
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
    }

    /// <summary>
    /// The last card: everything a person has to get rid of before deleting the exe. It is
    /// its own card rather than another button in About - removing the scheduled task and the
    /// settings is a different kind of action from checking for a version, and the only one
    /// in the panel that ends the application.
    /// </summary>
    private void BuildUninstallCard()
    {
        var text = L.T("Очистить и выйти", "Clean up and exit", "清理并退出");
        _uninstall = CreateActionButton(text, ActionButtonWidth(text),
            variant: ActionButtonVariant.Danger, icon: PanelIcon.Trash);
        _uninstall.Click += async (_, _) => await CleanUpAsync();

        var section = CreateSectionWithAction(
            L.T("Удаление", "Uninstall", "卸载"),
            L.T("Удаляет задачу, автозапуск и настройки, затем выходит.",
                "Removes the task, autostart and saved settings, then exits.",
                "清理权限与设置后退出。"),
            _uninstall,
            PanelIcon.Trash);

        _uninstallStatus = CreateStatusLabel();
        section.Controls.Add(_uninstallStatus);
    }

    /// <summary>
    /// A destructive click asks first, and the question says what is removed and what is not:
    /// the charge limit lives in the hardware, so neither this cleanup nor deleting the exe
    /// will bring the battery back to 100 %.
    /// </summary>
    private bool ConfirmCleanUp() => MessageBox.Show(
        Owner,
        L.T(
            "Очистить и выйти?\n\nБудут удалены задача планировщика, автозапуск, временные файлы и сохранённые параметры, а отключённый сенсорный экран будет снова включён, после чего приложение закроется. Файл exe нужно удалить вручную. Предел заряда и включение при открытии крышки хранятся в оборудовании и не изменятся, задайте их заранее.",
            "Clean up and exit?\n\nThe scheduled task, autostart entry, temporary files and saved settings are removed, a disabled touchscreen is re-enabled, then the application closes. Delete the exe file yourself afterwards. The charge limit and lid-open power-on live in the hardware and stay as they are, change them first if you need to.",
            "要清理并退出吗？\n\n会删除计划任务、开机自启动、临时文件和保存的设置，若触摸屏当前处于关闭状态也会重新启用，然后退出。之后需要手动删除 exe 文件。充电上限和开盖开机保存在硬件里，不会改变，请自行修改。"),
        "Honor MagicBook Helper",
        MessageBoxButtons.YesNo,
        MessageBoxIcon.Warning) == DialogResult.Yes;

    private async Task CleanUpAsync()
    {
        if (_cleaningUp || !ConfirmCleanUp())
            return;

        _cleaningUp = true;
        _uninstall.Enabled = false;
        SetBusy(_uninstallStatus, L.T("Очищаю…", "Removing…", "正在清理…"));
        try
        {
            switch (await UninstallService.RemoveRegistrationAsync())
            {
                case UninstallOutcome.Removed:
                    // The key and the local data go after the message loop has ended: the
                    // panel stores its bounds into the key while it closes, and the tray's
                    // services would put the rest back. Nothing here closes the window for
                    // the same reason - the process is leaving in a moment.
                    UninstallService.RequestStateRemoval();
                    Owner.ExitApplication();
                    break;
                case UninstallOutcome.Declined:
                    SetStatus(_uninstallStatus, L.T("Отменено.", "Cancelled.", "已取消。"));
                    break;
                case UninstallOutcome.Busy:
                    SetStatus(_uninstallStatus, L.T(
                        "Другая настройка ещё применяется. Подождите пару секунд и повторите.",
                        "Another setting is still being applied. Wait a moment and try again.",
                        "另一项设置正在应用，请稍候再试。"), AppTheme.Danger);
                    break;
                default:
                    SetStatus(_uninstallStatus, L.T(
                        "Не удалось очистить. Подробности в журнале.",
                        "Could not clean up. See the log for details.",
                        "清理失败，详情见日志。"), AppTheme.Danger);
                    break;
            }
        }
        finally
        {
            _cleaningUp = false;
            if (!IsDisposed)
                _uninstall.Enabled = true;
        }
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
        SyncApplicationUpdateState();

        var dark = SystemTheme.IsDark;
        foreach (var (value, button) in _windowsThemeButtons)
            button.Checked = value == dark;

        _wallpaperSync.Checked = HardwareSettings.WallpaperSyncEnabled;
        _wallpaperRows.Visible = HardwareSettings.WallpaperSyncEnabled;
        // Show the slideshow notice before the switch is enabled so the user knows turning
        // wallpaper sync on will stop an active Windows slideshow.
        _wallpaperSlideshowNote.Visible = DesktopWallpaper.IsSlideshow;
        UpdateWallpaperTexts();
        _updating = false;
        _ = RefreshTaskStatusAsync();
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
            SetStatus(_appearanceStatus, exception.Message, AppTheme.Danger);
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
    /// Turns the wallpaper switch on or off. Turning it on applies the picture of the mode in
    /// effect at once: the person has just asked for it, and waiting for the next flip would
    /// leave the desktop on the picture of the mode they are no longer in.
    /// </summary>
    private async Task ApplyWallpaperSyncAsync(bool enabled)
    {
        var generation = ++_wallpaperGeneration;
        HardwareSettings.WallpaperSyncEnabled = enabled;
        _wallpaperRows.Visible = enabled;
        _wallpaperSlideshowNote.Visible = DesktopWallpaper.IsSlideshow;
        if (!enabled)
        {
            SetStatus(_wallpaperStatus, null);
            return;
        }

        var result = await Task.Run(() => WallpaperSync.SwitchToCurrentMode(requireEnabled: true));
        // The page is rebuilt when the language or the theme changes, and the switch can be
        // flipped again while the write is in flight: discard stale results.
        if (IsDisposed || generation != _wallpaperGeneration || !HardwareSettings.WallpaperSyncEnabled || result == WallpaperSwitch.Disabled)
            return;
        _wallpaperSlideshowNote.Visible = DesktopWallpaper.IsSlideshow;
        ReportWallpaperSwitch(result);
    }

    private async Task ChooseWallpaperAsync(bool dark)
    {
        var current = dark ? HardwareSettings.WallpaperDarkPath : HardwareSettings.WallpaperLightPath;
        using var dialog = new OpenFileDialog
        {
            Title = L.T("Выберите обои", "Choose a picture", "选择壁纸图片"),
            // Only the formats the shell can draw as a desktop picture: a .webp in the list
            // would be accepted here and then leave the desktop unchanged.
            Filter = L.T(
                "Изображения|*.jpg;*.jpeg;*.png;*.bmp;*.gif",
                "Pictures|*.jpg;*.jpeg;*.png;*.bmp;*.gif",
                "图片|*.jpg;*.jpeg;*.png;*.bmp;*.gif"),
            CheckFileExists = true,
            Multiselect = false,
            RestoreDirectory = true
        };

        // Reopens where the picture of this mode already is, and falls back to the pictures
        // folder so that the first choice does not start from the last place used elsewhere.
        if (!string.IsNullOrEmpty(current) && File.Exists(current))
            dialog.FileName = current;
        else if (Environment.GetFolderPath(Environment.SpecialFolder.MyPictures) is { Length: > 0 } pictures)
            dialog.InitialDirectory = pictures;

        if (dialog.ShowDialog(Owner) != DialogResult.OK)
            return;

        await AssignWallpaperAsync(dark, dialog.FileName);
    }

    private async Task AssignWallpaperAsync(bool dark, string path)
    {
        if (dark)
            HardwareSettings.WallpaperDarkPath = path;
        else
            HardwareSettings.WallpaperLightPath = path;

        UpdateWallpaperTexts();

        if (!HardwareSettings.WallpaperSyncEnabled)
        {
            SetStatus(_wallpaperStatus, L.T(
                "Сохранено. Включите переключатель, чтобы обои менялись вместе с темой.",
                "Saved. Turn the switch on to have the wallpaper follow the theme.",
                "已保存。打开开关后才会随主题切换。"));
            return;
        }

        // A picture chosen for the mode that is not in effect is only stored: it cannot be
        // shown now without contradicting the mode the desktop is in.
        if (dark != SystemTheme.IsDark)
        {
            SetStatus(_wallpaperStatus, L.T(
                "Сохранено для другой темы.",
                "Saved for the other mode.",
                "已保存，切换到该深浅色时生效。"));
            return;
        }

        var generation = ++_wallpaperGeneration;
        var result = await Task.Run(() => WallpaperSync.SwitchToCurrentMode(requireEnabled: true));
        // Same reason as in ApplyWallpaperSyncAsync: discard results if the page was rebuilt,
        // another picture was picked, or the switch was turned off while in flight.
        if (IsDisposed || generation != _wallpaperGeneration || !HardwareSettings.WallpaperSyncEnabled || result == WallpaperSwitch.Disabled)
            return;
        _wallpaperSlideshowNote.Visible = DesktopWallpaper.IsSlideshow;
        ReportWallpaperSwitch(result);
    }

    private void ReportWallpaperSwitch(WallpaperSwitch result)
    {
        switch (result)
        {
            case WallpaperSwitch.Disabled:
                _wallpaperSlideshowNote.Visible = false;
                SetStatus(_wallpaperStatus, null);
                break;
            case WallpaperSwitch.Switched:
            case WallpaperSwitch.AlreadyThere:
                _wallpaperSlideshowNote.Visible = HardwareSettings.WallpaperSyncEnabled && DesktopWallpaper.IsSlideshow;
                SetApplied(_wallpaperStatus);
                break;
            case WallpaperSwitch.NotChosen:
                SetStatus(_wallpaperStatus, L.T(
                    "Выберите картинку для этого режима.",
                    "Choose a picture for this mode.",
                    "先为当前深浅色选一张图。"));
                break;
            case WallpaperSwitch.Missing:
                SetStatus(_wallpaperStatus, L.T(
                    "Файл обоев не найден.",
                    "The wallpaper file is missing.",
                    "找不到这张壁纸的文件。"), AppTheme.Danger);
                break;
            default:
                SetStatus(_wallpaperStatus, L.T(
                    "Не удалось сменить обои.",
                    "Could not change the wallpaper.",
                    "无法设置壁纸。"), AppTheme.Danger);
                break;
        }
    }

    private void UpdateWallpaperTexts()
    {
        var none = L.T("не выбрана", "not chosen", "未选择");
        UpdateWallpaperRow(_lightWallpaper, HardwareSettings.WallpaperLightPath, none);
        UpdateWallpaperRow(_darkWallpaper, HardwareSettings.WallpaperDarkPath, none);
    }

    /// <summary>
    /// One row of the pair: the file name and its thumbnail, or the muted word for a mode
    /// that has no picture yet. The thumbnail is decoded off the UI thread - a wallpaper takes
    /// about 130 ms - and the file name stands in for it until it arrives.
    /// </summary>
    private void UpdateWallpaperRow(FlatPickerButton picker, string? path, string none)
    {
        picker.Tag = path;
        picker.Preview = null;
        // A file that was deleted is not a choice any more: the name would only promise a
        // picture that the switch cannot set.
        var usable = path is { Length: > 0 } file && File.Exists(file);
        picker.Text = usable ? Path.GetFileName(path) : none;
        // A row that has nothing chosen stays quiet: it is a value that happens to be empty,
        // not a caption.
        picker.ForeColor = usable ? AppTheme.Foreground : AppTheme.Muted;

        if (usable)
            _ = LoadWallpaperPreviewAsync(picker, path!);
    }

    private async Task LoadWallpaperPreviewAsync(FlatPickerButton picker, string path)
    {
        var picture = await Task.Run(() => WallpaperThumbnails.Get(path));
        // The row may have been pointed at another file, or rebuilt for a new language, while
        // the picture was being decoded.
        if (IsDisposed || picker.IsDisposed || !string.Equals(picker.Tag as string, path, StringComparison.OrdinalIgnoreCase))
            return;
        picker.Preview = picture;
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
                + exception.Message, AppTheme.Danger);
        }
    }

    private async Task RefreshTaskStatusAsync()
    {
        if (_checkingTask || _rebindingTask || IsDisposed)
            return;

        _checkingTask = true;
        try
        {
            var inspection = await Task.Run(PrivilegedHardware.InspectTask);
            if (IsDisposed || _rebindingTask)
                return;

            ApplyTaskInspection(inspection);
        }
        finally
        {
            _checkingTask = false;
        }
    }

    private void ApplyTaskInspection(PrivilegedTaskInspection inspection)
    {
        switch (inspection.State)
        {
            case PrivilegedTaskState.Ready:
                _rebindTask.Enabled = false;
                SetStatus(_taskStatus, L.T(
                    "Фоновый доступ привязан к этому файлу.",
                    "Background access is bound to this file.",
                    "已绑定当前路径，修改硬件设置无需重复确认。"));
                break;
            case PrivilegedTaskState.NotRegistered:
                _rebindTask.Enabled = true;
                SetStatus(_taskStatus, L.T(
                    "Фоновый доступ ещё не настроен, при изменении настроек потребуется подтверждение администратора.",
                    "Background access is not set up yet, changing settings will ask for administrator confirmation.",
                    "尚未配置免确认权限，修改硬件设置时会请求管理员确认。"));
                break;
            case PrivilegedTaskState.PathMismatch:
                _rebindTask.Enabled = true;
                SetStatus(_taskStatus, L.T(
                    "Фоновый доступ привязан к другому файлу, при изменении настроек потребуется подтверждение администратора.",
                    "Background access points to another file, changing settings will ask for administrator confirmation.",
                    "免确认权限指向其他路径，修改硬件设置时会请求管理员确认。"), AppTheme.Danger);
                break;
            case PrivilegedTaskState.Disabled:
                _rebindTask.Enabled = true;
                SetStatus(_taskStatus, L.T(
                    "Фоновая задача отключена в планировщике, перепривяжите её для работы без подтверждений.",
                    "The background task is disabled in Task Scheduler. Rebind it to restore prompt-free access.",
                    "免确认计划任务已被禁用，请重新绑定当前路径。"), AppTheme.Danger);
                break;
            case PrivilegedTaskState.NotElevated:
                _rebindTask.Enabled = true;
                SetStatus(_taskStatus, L.T(
                    "Фоновая задача настроена без повышенных прав, перепривяжите её.",
                    "The background task lacks elevated privileges. Rebind it to fix access.",
                    "免确认计划任务缺少管理员权限，请重新绑定当前路径。"), AppTheme.Danger);
                break;
            case PrivilegedTaskState.PrincipalMismatch:
                _rebindTask.Enabled = true;
                SetStatus(_taskStatus, L.T(
                    "Фоновая задача привязана к другой учётной записи, перепривяжите её для текущего пользователя.",
                    "The background task belongs to another account. Rebind it for the current user.",
                    "免确认计划任务属于其他账户，请重新绑定给当前用户。"), AppTheme.Danger);
                break;
            default:
                _rebindTask.Enabled = true;
                SetStatus(_taskStatus, L.T(
                    "Не удалось проверить фоновый доступ, подробности в журнале.",
                    "Could not verify background access, see the log for details.",
                    "免确认权限状态异常，详情见日志。"), AppTheme.Danger);
                break;
        }

        FinishPendingTaskHighlight();
    }

    /// <summary>
    /// The mark the overview asked for could not be put on while this page was still
    /// inspecting the task, because the button was disabled then. The inspection's answer
    /// decides what happens next - an actionable row gets marked now, a bound one has
    /// nothing to point at.
    /// </summary>
    private void FinishPendingTaskHighlight()
    {
        if (!_pendingTaskHighlight)
            return;

        if (_rebindTask.Enabled)
        {
            // Keep the row keyboard-reachable while it is marked: Enter binds.
            _rebindTask.Focus();
            HighlightTaskBinding();
        }
        else
        {
            ClearTaskBindingHighlight();
        }
    }

    private async Task RebindTaskAsync()
    {
        if (_rebindingTask)
            return;

        _rebindingTask = true;
        // The row is about to say what is happening; a mark left over from the arrival would
        // compete with its own status line.
        ClearTaskBindingHighlight();
        _rebindTask.Enabled = false;
        SetBusy(_taskStatus, L.T("Привязываю…", "Binding…", "正在绑定…"));

        try
        {
            var outcome = await PrivilegedHardware.RebindTaskElevatedAsync();
            if (IsDisposed)
                return;

            switch (outcome)
            {
                case PrivilegedTaskRebindOutcome.Bound:
                    _rebindTask.Enabled = false;
                    SetStatus(_taskStatus, L.T(
                        "Привязка обновлена.",
                        "Binding updated.",
                        "已绑定当前路径。"), AppTheme.Accent);
                    // The overview card says "not authorized" because of this binding: it has
                    // to hear that the reason is gone and ask for a read now, or the strip
                    // would keep its dashes until the next page switch.
                    Owner.AnnounceBackgroundAccessBound();
                    break;
                case PrivilegedTaskRebindOutcome.Declined:
                    _rebindTask.Enabled = true;
                    SetStatus(_taskStatus, L.T("Отменено.", "Cancelled.", "已取消。"));
                    break;
                default:
                    _rebindTask.Enabled = true;
                    SetStatus(_taskStatus, L.T(
                        "Не удалось обновить задачу.",
                        "Could not update the task.",
                        "绑定失败，请查看日志。"), AppTheme.Danger);
                    break;
            }
        }
        finally
        {
            _rebindingTask = false;
        }
    }

    /// <summary>
    /// Brings the binding row into view. The overview's state card sends people here when
    /// its readings are missing because no background task exists; the button sits at the
    /// bottom of the startup card, below the fold of a short window.
    /// </summary>
    internal void RevealTaskBinding()
    {
        if (IsDisposed)
            return;

        // Postponed to the next message: showing this page takes the focus off the link that
        // was clicked, and a focus change scrolls the newly active control - the top of this
        // page - into view, which would undo the reveal. The delay is also what lets a page
        // built by this very click finish laying out before the row's position is measured.
        try
        {
            BeginInvoke(ScrollToTaskBinding);
        }
        catch (InvalidOperationException)
        {
            // No handle to post to yet; nothing can have scrolled it away either.
            ScrollToTaskBinding();
        }
    }

    private void ScrollToTaskBinding()
    {
        // The person may have moved on to another page while the message was queued.
        if (IsDisposed || !Visible)
            return;

        PerformLayout();
        if (_rebindTask.Enabled)
            _rebindTask.Focus();

        // The row shares its card with the autostart switches, so where the card starts is
        // what makes it findable: scrolling just far enough to show the button put it against
        // the lower edge of the view, which reads as the end of the page rather than as the
        // place to act on. The card's title goes to the top of the view instead - the row
        // then sits right under it, with the rest of the page continuing below.
        // A window shorter than the card cannot have both: there the button wins, because it
        // is the reason the page was opened.
        var current = -AutoScrollPosition.Y;
        var inset = Owner.Scale(Metrics.Space8);
        var cardTop = PointToClient(_startupSection.PointToScreen(Point.Empty)).Y;
        var buttonBottom = PointToClient(_rebindTask.PointToScreen(new Point(0, _rebindTask.Height))).Y;
        var offset = current + Math.Max(cardTop - inset, buttonBottom - (ClientSize.Height - inset));
        if (offset < 0)
            offset = 0;
        if (offset != current)
            AutoScrollPosition = new Point(0, offset);

        HighlightTaskBinding();
    }

    /// <summary>
    /// Marks the binding row as the action to take after the overview's hint brought the
    /// person here. A one-second accent flash was tried first and was too easy to miss: it
    /// was on screen while the eye was still following the page switch. The mark is the
    /// Danger variant - red border, icon and label - and it stays until the page is left or
    /// the row is used, so there is nothing to time out.
    /// </summary>
    private void HighlightTaskBinding()
    {
        if (IsDisposed || !Visible)
            return;

        // A binding in flight owns the row: its status line is the message to read.
        if (_rebindingTask)
            return;

        if (!_rebindTask.Enabled)
        {
            // The inspection that decides whether there is anything to bind has not answered
            // yet; a mark on a disabled row points at something that cannot be pressed.
            _pendingTaskHighlight = _checkingTask;
            return;
        }

        _pendingTaskHighlight = false;
        _rebindTask.Variant = ActionButtonVariant.Danger;
    }

    private void ClearTaskBindingHighlight()
    {
        _pendingTaskHighlight = false;
        if (!IsDisposed && _rebindTask.Variant != ActionButtonVariant.Secondary)
            _rebindTask.Variant = ActionButtonVariant.Secondary;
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

        var ticket = ApplicationUpdateWatcher.BeginCheck();
        var superseded = false;
        _checking = true;
        SyncUpdateButton();
        _updateResult.ForeColor = AppTheme.Muted;
        _updateResult.Text = L.T("Проверка…", "Checking…", "正在检查…");

        try
        {
            var service = new ApplicationUpdateService();
            var check = await service.CheckAsync();
            if (IsDisposed || _applying || ApplicationUpdateService.IsApplying)
                return;

            if (check is null)
            {
                // Null is not "no update": GitHub answered with a proxy error, a rate
                // limit or not at all, and the two states must not be shown as one.
                _updateResult.ForeColor = AppTheme.Danger;
                _updateResult.Text = L.T(
                    "GitHub не ответил. Проверьте подключение и повторите.",
                    "GitHub did not answer. Check the connection and try again.",
                    "GitHub 没有响应，请检查网络后重试。");
                return;
            }

            // The tray icon carries the same state: a manual check that finds an update has
            // to light its dot as well, and one that finds nothing has to clear it.
            if (!ApplicationUpdateWatcher.Publish(ticket, check.Update))
            {
                superseded = true;
                return;
            }

            if (check.Update is { } update)
            {
                _pendingUpdate = update;
                ShowUpdateAvailable(update);
                return;
            }

            _pendingUpdate = null;
            if (check.LatestVersion is { } latest && latest > service.CurrentVersion)
            {
                _updateResult.Text = string.Format(
                    L.T("Доступна версия {0}, но подходящий пакет не найден.",
                        "Version {0} is out, but no verified release package is available.",
                        "发现新版本 {0}，但暂无可用的已校验安装包。"),
                    latest.ToString(3));
            }
            else
            {
                _updateResult.Text = check.LatestVersion is { } current
                    ? string.Format(
                        L.T("Установлена последняя версия {0}.", "The latest version {0} is installed.",
                            "已是最新版本 {0}。"),
                        current.ToString(3))
                    : L.T("Обновлений нет.", "There is no newer version.", "没有更新的版本。");
            }
        }
        catch (ApplicationUpdateRateLimitException)
        {
            // The address works, the hourly quota does not: that is not a connection problem.
            AppLog.Info("Manual application update check hit the GitHub rate limit");
            if (IsDisposed || _applying || ApplicationUpdateService.IsApplying)
                return;
            _updateResult.ForeColor = AppTheme.Danger;
            _updateResult.Text = L.T(
                "Превышен лимит запросов к GitHub с этого IP. Повторите позже или смените сеть/прокси.",
                "GitHub rate limit reached for this IP. Try again later or switch network/proxy.",
                "同 IP 对 GitHub 请求次数已达上限，请稍后重试或切换网络节点。");
        }
        catch (Exception exception)
        {
            AppLog.Error("Manual application update check failed", exception);
            if (IsDisposed || _applying || ApplicationUpdateService.IsApplying)
                return;
            _updateResult.ForeColor = AppTheme.Danger;
            var reason = exception is TaskCanceledException or OperationCanceledException or TimeoutException
                ? L.T("истекло время ожидания.", "timed out.", "已超时。")
                : exception.Message;
            _updateResult.Text = L.T(
                "Не удалось проверить обновление · ", "Could not check for updates · ", "检查更新失败 · ")
                + reason;
        }
        finally
        {
            _checking = false;
            if (!IsDisposed)
            {
                AdoptCachedUpdate();
                if (superseded && !_applying && !ApplicationUpdateService.IsApplying)
                {
                    // A newer check already answered while this older one was in flight.
                    // Replace the "Checking…" text with the accepted state.
                    if (_pendingUpdate is { } cached)
                    {
                        ShowUpdateAvailable(cached);
                    }
                    else
                    {
                        _updateResult.ForeColor = AppTheme.Muted;
                        _updateResult.Text = L.T(
                            "Обновлений нет.", "There is no newer version.", "没有更新的版本。");
                    }
                }
                SyncUpdateButton();
            }
        }
    }

    /// <summary>
    /// Downloads and installs the update on this card. The service replaces the running exe
    /// and starts the new build, and that build removes the previous file at startup, so the
    /// whole update is one click and no window switch. Called by the button here, by the
    /// tray menu and by the link in the control panel's top strip through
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
        SyncUpdateButton();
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
        catch (OperationCanceledException exception) when (exception is not TaskCanceledException)
        {
            if (IsDisposed)
                return;
            _updateProgress.Visible = false;
            _updateResult.ForeColor = AppTheme.Muted;
            _updateResult.Text = L.T("Обновление отменено.", "Update cancelled.", "已取消更新。");
        }
        catch (Exception exception)
        {
            AppLog.Error("Application update failed", exception);
            if (IsDisposed)
                return;
            _updateProgress.Visible = false;
            _updateResult.ForeColor = AppTheme.Danger;
            _updateResult.Text = DescribeUpdateFailure(exception);
        }
        finally
        {
            _applying = false;
            // The window can be closed while the download runs: the update itself carries on,
            // there is simply nothing left to write the outcome into.
            if (!IsDisposed)
            {
                AdoptCachedUpdate(clearWhenNone: false);
                SyncUpdateButton();
            }
        }
    }

    private void SyncApplicationUpdateState()
    {
        if (IsDisposed || _applying)
            return;

        if (ApplicationUpdateService.IsApplying)
        {
            _pendingUpdate ??= ApplicationUpdateService.ActiveUpdate;
            _updateProgress.Style = ProgressBarStyle.Continuous;
            _updateProgress.Visible = true;
            _updateResult.ForeColor = AppTheme.Accent;
            if (ApplicationUpdateService.LatestProgress is { } latest)
            {
                if (latest.Phase != ApplicationUpdatePhase.Connecting)
                    _updateProgress.Value = Math.Clamp(latest.Percent, 0, 100);
                _updateResult.Text = latest.Caption();
            }
            SyncUpdateButton();
            return;
        }

        if (_updateProgress.Visible)
        {
            _updateProgress.Visible = false;
            if (ApplicationUpdateService.LastFailure is { } failure)
            {
                if (failure is OperationCanceledException and not TaskCanceledException)
                {
                    _updateResult.ForeColor = AppTheme.Muted;
                    _updateResult.Text = L.T("Обновление отменено.", "Update cancelled.", "已取消更新。");
                }
                else
                {
                    _updateResult.ForeColor = AppTheme.Danger;
                    _updateResult.Text = DescribeUpdateFailure(failure);
                }
            }
        }

        // A failed download keeps _pendingUpdate, which is what puts "install now" back on
        // the button for a retry; with nothing pending, the watcher's cached answer is what
        // the card should be offering.
        AdoptCachedUpdate(clearWhenNone: ApplicationUpdateService.LastFailure is null);
        SyncUpdateButton();
    }

    /// <summary>
    /// The single update button, in the state the update is in. Every caption used here was
    /// measured into the row width when the card was built, so the two buttons beside it do
    /// not move when the caption changes.
    /// </summary>
    private void SyncUpdateButton()
    {
        if (IsDisposed)
            return;

        if (_checking)
            SetUpdateAction(_checkingText, ActionButtonVariant.Secondary, PanelIcon.UpdateCheck, enabled: false);
        else if (_applying || ApplicationUpdateService.IsApplying)
            SetUpdateAction(_downloadingText, ActionButtonVariant.Primary, PanelIcon.Download, enabled: false);
        else if (_pendingUpdate is not null)
            SetUpdateAction(_installText, ActionButtonVariant.Primary, PanelIcon.Download, enabled: true);
        else
            SetUpdateAction(_checkText, ActionButtonVariant.Secondary, PanelIcon.UpdateCheck, enabled: true);
    }

    private void SetUpdateAction(string text, ActionButtonVariant variant, PanelIcon icon, bool enabled)
    {
        _updateAction.Text = text;
        _updateAction.Variant = variant;
        _updateAction.Icon = icon;
        _updateAction.Enabled = enabled;
    }

    /// <summary>
    /// The background watcher may already have an answer when the card opens. Taking it turns
    /// the button into the install action instead of asking GitHub the same question again,
    /// which is also one request less against the hourly limit.
    /// </summary>
    private void AdoptCachedUpdate(bool clearWhenNone = true)
    {
        if (_checking || _applying || ApplicationUpdateService.IsApplying)
            return;
        var cached = ApplicationUpdateWatcher.Available;
        if (_pendingUpdate == cached)
            return;
        if (cached is null && !clearWhenNone)
            return;
        _pendingUpdate = cached;
        if (cached is not null)
            ShowUpdateAvailable(cached);
        else
            _updateResult.Text = string.Empty;
    }

    private void ShowUpdateAvailable(ApplicationUpdate update)
    {
        _updateResult.ForeColor = AppTheme.Accent;
        _updateResult.Text = string.Format(
            L.T("Доступно обновление {0}, установлена {1}.",
                "{0} is available, {1} is installed.",
                "发现新版本 {0}，当前为 {1}。"),
            update.Version.ToString(3),
            Application.ProductVersion.Split('+')[0]);
    }

    /// <summary>
    /// Opens the release list in the default browser. It is the fallback the card was
    /// missing: a browser shows which versions exist even when the check cannot answer.
    /// </summary>
    private void OpenReleasesPage()
    {
        try
        {
            using var _ = Process.Start(new ProcessStartInfo(ApplicationUpdateService.ReleasesPage.AbsoluteUri)
            {
                UseShellExecute = true
            });
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not open the releases page", exception);
            _updateResult.ForeColor = AppTheme.Danger;
            _updateResult.Text = L.T(
                "Не удалось открыть список версий.",
                "Could not open the release list.",
                "无法打开版本列表。");
        }
    }

    private void ShowUpdateProgress(ApplicationUpdateProgress progress)
    {
        if (IsDisposed || !_applying)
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
            ? L.T("истекло время ожидания.", "timed out.", "已超时。")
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
        Owner.ResetSavedBounds();
        SetStatus(_windowStatus, Owner.IsDocked
            ? L.T(
                "Положение сброшено. Оно применится при переходе к плавающему окну.",
                "Floating position reset. It applies when switching to floating mode.",
                "已重置浮动窗口位置，切换到浮动窗口后生效。")
            : L.T(
                "Положение сброшено. Окно перемещено в правый нижний угол.",
                "Reset and moved to the bottom-right corner.",
                "已重置并移至右下角。"));
    }
}
