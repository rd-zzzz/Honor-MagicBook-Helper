using Microsoft.Win32;

namespace HonorMagicBookHelper;

/// <summary>
/// Control panel: sidebar navigation on the left, page on the right. The tray
/// menu stays the quick single-entry route; the window is for when seeing
/// the state and changing several settings in a row matters.
///
/// Pages are created on first open: enumerating HID devices and display
/// modes takes hundreds of milliseconds, and there is no reason to pay for that
/// on every window open. Closing the window destroys it entirely - reopening
/// costs a single registry read, which is cheaper than keeping timers alive.
/// </summary>
internal sealed class ControlPanelForm : Form
{
    private sealed record NavEntry(string Title, Func<ControlPanelPage> Factory);

    private readonly BacklightScheduleService _schedule;
    private readonly Func<DriverManagerForm> _showDriverManager;
    private readonly Action<ApplicationUpdate> _installApplicationUpdate;
    private readonly Action _applyRefreshRate;
    private readonly Action _performanceModeChanged;
    private readonly Action<int> _reopen;

    private readonly Panel _host = new();
    private readonly FlowLayoutPanel _sidebar = new();
    private readonly List<NavEntry> _entries = [];
    // One entry per page, but only the hardware pages have an entry in the rail: the
    // settings page is opened from the status bar, so its slot stays null.
    private readonly List<NavItem?> _navButtons = [];
    private readonly List<ControlPanelPage?> _pages = [];
    private readonly Button _footerUpdate = new();
    private readonly FlatActionButton _topMostToggle = new();
    private readonly FlatActionButton _settingsButton = new();
    // The rail shows icons only, so the name of a page has to come from somewhere:
    // a tooltip is the smallest place that still says it in all three languages.
    private readonly ToolTip _navTooltip = new() { InitialDelay = 350, AutoPopDelay = 8000 };
    private int _selected = -1;
    private int _settingsIndex = -1;
    private bool _reopenPending;
    private readonly float _scale;

    internal ControlPanelForm(
        BacklightScheduleService schedule,
        Func<DriverManagerForm> showDriverManager,
        Action<ApplicationUpdate> installApplicationUpdate,
        Action applyRefreshRate,
        Action performanceModeChanged,
        Action<int> reopen)
    {
        _schedule = schedule;
        _showDriverManager = showDriverManager;
        _installApplicationUpdate = installApplicationUpdate;
        _applyRefreshRate = applyRefreshRate;
        _performanceModeChanged = performanceModeChanged;
        _reopen = reopen;

        Text = "Honor MagicBook Helper";
        // We compute the scale ourselves: at 216 dots per inch (225 %) WinForms
        // stretches containers, but not the positions of hand-placed labels,
        // which made the overview overlap itself. One explicit factor for all
        // sizes gives the same result at any screen scale.
        AutoScaleMode = AutoScaleMode.None;
        using (var graphics = CreateGraphics())
            _scale = Math.Max(1F, graphics.DpiX / 96F);
        // On a small screen with a high scale, the design size of 760×470 may not
        // fit in physical pixels: the window must not open past the edge.
        var workingArea = Screen.FromPoint(Cursor.Position).WorkingArea;
        var width = Math.Min(Scale(Metrics.PanelWidth), workingArea.Width - Scale(Metrics.WorkAreaMargin));
        var height = Math.Min(Scale(Metrics.PanelHeight), workingArea.Height - Scale(Metrics.WorkAreaMargin));
        MinimumSize = new Size(Math.Min(Scale(Metrics.PanelMinWidth), width), Math.Min(Scale(Metrics.PanelMinHeight), height));
        ShowIcon = false;
        // The panel is summoned with one key and closed with the same key, like a
        // popup: a minimized or maximized state would have no way back. The system
        // menu entries are disabled by these flags as well, not just the buttons.
        MaximizeBox = false;
        MinimizeBox = false;
        // A window that opens over the work in progress must not hide behind it at
        // once. The choice is remembered: it is switched from the tray menu or the
        // status bar, and the next open should keep it.
        TopMost = HardwareSettings.ControlPanelTopMost;
        Font = AppTheme.BaseFont;
        BackColor = AppTheme.Background;
        ForeColor = AppTheme.Foreground;
        // Escape closes the window from anywhere: it is opened and closed with one
        // key (F10) or one click, so closing it should not need the pointer either.
        KeyPreview = true;
        KeyDown += (_, eventArgs) =>
        {
            if (eventArgs.KeyCode != Keys.Escape)
                return;

            eventArgs.Handled = true;
            Close();
        };

        if (RestoreSavedBounds() is { } restored)
        {
            StartPosition = FormStartPosition.Manual;
            Location = restored.Location;
            // A size remembered by an older build must not bring the big window back:
            // the panel is a popup now, so the new design size is the ceiling.
            Size = new Size(Math.Min(restored.Width, width), Math.Min(restored.Height, height));
        }
        else
        {
            // The panel belongs next to the tray icon, not in the middle of the screen:
            // the first open puts it in the bottom-right corner of the working area,
            // where the icon that summoned it is.
            StartPosition = FormStartPosition.Manual;
            Location = new Point(
                workingArea.Right - width - Scale(Metrics.PanelMargin),
                workingArea.Bottom - height - Scale(Metrics.PanelMargin));
            Size = new Size(width, height);
        }

        AddNavigation();
        BuildLayout();
        WindowChrome.Apply(this);

        Shown += (_, _) => RefreshCurrentAndOverview();
        Activated += OnActivated;
        FormClosing += (_, _) => SaveBounds();
        FormClosed += (_, _) =>
        {
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            ApplicationUpdateWatcher.Changed -= OnApplicationUpdateChanged;
            _navTooltip.Dispose();
        };
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        ApplicationUpdateWatcher.Changed += OnApplicationUpdateChanged;

        // The first page is selected right away: the overview does not touch the
        // hardware while building, so the window opens without delay.
        if (_navButtons.Count > 0)
            _navButtons[0]!.Checked = true;
    }

    /// <summary>
    /// The bounds saved by the previous session, or null when there are none or
    /// they no longer make sense - a monitor that has since been unplugged would
    /// open the window off screen, which looks like the application failed to start.
    /// </summary>
    private static Rectangle? RestoreSavedBounds()
    {
        var stored = HardwareSettings.ControlPanelBounds;
        if (string.IsNullOrWhiteSpace(stored))
            return null;

        var parts = stored.Split(',');
        if (parts.Length != 4
            || !int.TryParse(parts[0], out var left)
            || !int.TryParse(parts[1], out var top)
            || !int.TryParse(parts[2], out var width)
            || !int.TryParse(parts[3], out var height)
            || width <= 0
            || height <= 0)
        {
            return null;
        }

        var bounds = new Rectangle(left, top, width, height);
        var screen = Screen.AllScreens.FirstOrDefault(candidate => candidate.WorkingArea.IntersectsWith(bounds));
        if (screen is null)
            return null;

        // A monitor may have been unplugged or its resolution lowered since the size was
        // stored: the rectangle can lie partly outside the working area and open cut off.
        // It is pulled back inside rather than thrown away, which keeps the position.
        var area = screen.WorkingArea;
        bounds.Width = Math.Min(bounds.Width, area.Width);
        bounds.Height = Math.Min(bounds.Height, area.Height);
        bounds.X = Math.Min(Math.Max(bounds.X, area.Left), area.Right - bounds.Width);
        bounds.Y = Math.Min(Math.Max(bounds.Y, area.Top), area.Bottom - bounds.Height);
        return bounds;
    }

    private void SaveBounds()
    {
        // A maximized or minimized window would restore into the wrong state, and
        // the normal bounds are still the ones worth remembering.
        if (WindowState != FormWindowState.Normal)
            return;

        HardwareSettings.ControlPanelBounds = FormattableString.Invariant(
            $"{Left},{Top},{Width},{Height}");
    }

    /// <summary>The backlight schedule is needed by the keyboard page.</summary>
    internal BacklightScheduleService BacklightSchedule => _schedule;

    /// <summary>Converts design points (96 dpi) into physical screen pixels.</summary>
    internal int Scale(int value) => (int)Math.Round(value * _scale);

    internal void OpenDriverManager() => _showDriverManager();

    internal void InstallApplicationUpdate(ApplicationUpdate update) => _installApplicationUpdate(update);

    internal void ApplyRefreshRateSetting() => _applyRefreshRate();

    internal void NotifyPerformanceModeChanged()
    {
        _performanceModeChanged();
        RefreshOverview();
    }

    internal void RefreshOverview()
    {
        if (_pages.Count > 0)
            _pages[0]?.RefreshState();
    }

    /// <summary>Switches to a page on a click in the overview; the navigation uses it too.</summary>
    internal void SelectPage(int index)
    {
        if (index < 0 || index >= _entries.Count)
            return;

        // The settings page has no rail entry: it is opened directly by the gear, and
        // there is no checked state to toggle first.
        if (_navButtons[index] is not { } button)
        {
            ShowPage(index);
            return;
        }

        if (!button.Checked)
            button.Checked = true;
        else
            ShowPage(index);
    }

    /// <summary>
    /// Called from the UI thread after a successful sensor poll:
    /// the window does not run its own poll, it uses the one already made for the tray.
    /// </summary>
    internal void NotifySensorsRefreshed()
    {
        if (IsDisposed)
            return;

        RefreshOverview();
        if (_selected > 0)
            _pages[_selected]?.RefreshState();
    }

    private void AddNavigation()
    {
        AddGroupSeparator();
        AddNav("Обзор", "Overview", "概览", PanelIcon.Overview, () => new OverviewPage(this));
        AddNav("Батарея", "Battery", "电池", PanelIcon.Battery, () => new BatteryPage(this));
        AddNav("Клавиатура", "Keyboard", "键盘", PanelIcon.Keyboard, () => new KeyboardPage(this));
        AddNav("Тачпад и экран", "Touchpad & screen", "触控板 / 触控屏",
            PanelIcon.Touchpad, () => new TouchpadPage(this));
        AddNav("Дисплей", "Display", "显示", PanelIcon.Display, () => new DisplayPage(this));
        AddNav("Производительность", "Performance", "性能模式",
            PanelIcon.Bolt, () => new PerformancePage(this));
        AddGroupSeparator();
        AddNav("Службы HONOR", "HONOR services", "荣耀服务", PanelIcon.Gear,
            () => new HonorServicesPage(this));
        AddNav("Драйверы и обновления", "Drivers & updates", "驱动与更新",
            PanelIcon.Chip, () => new DriversPage(this));
        AddNav("Настройки", "Settings", "设置",
            PanelIcon.Settings, () => new SettingsPage(this), inRail: false);
        _settingsIndex = _entries.Count - 1;
    }

    /// <summary>
    /// A hairline between groups of pages. The rail is icon-only, so the caption that
    /// used to name the group no longer fits; the line still separates the everyday
    /// settings from the system ones without clipping a word.
    /// </summary>
    private void AddGroupSeparator()
    {
        _sidebar.Controls.Add(new Panel
        {
            Height = 1,
            Width = Scale(Metrics.NavSeparatorWidth),
            BackColor = AppTheme.Separator,
            Margin = new Padding(Scale(Metrics.Space10), Scale(Metrics.NavSeparatorGap), 0, Scale(Metrics.NavSeparatorGap))
        });
    }

    /// <summary>
    /// Registers a page. <paramref name="inRail"/> is false for the settings page: the rail
    /// holds the hardware pages, and a ninth entry did not fit - it started a scroll bar
    /// that narrowed the rail and clipped every icon by five points. The settings entry is
    /// opened from the gear in the status bar instead.
    /// </summary>
    private void AddNav(
        string russian, string english, string chinese, PanelIcon icon,
        Func<ControlPanelPage> factory, bool inRail = true)
    {
        var index = _entries.Count;
        _entries.Add(new NavEntry(L.T(russian, english, chinese), factory));
        _pages.Add(null);

        if (!inRail)
        {
            _navButtons.Add(null);
            return;
        }

        var button = new NavItem(_entries[index].Title, icon, iconOnly: true)
        {
            Size = new Size(Scale(Metrics.NavItemWidth), Scale(Metrics.NavItemHeight)),
            Margin = new Padding(0, Scale(Metrics.NavItemGap), 0, Scale(Metrics.NavItemGap))
        };
        _navTooltip.SetToolTip(button, _entries[index].Title);
        button.CheckedChanged += (_, _) =>
        {
            if (button.Checked)
                ShowPage(index);
        };

        _navButtons.Add(button);
        _sidebar.Controls.Add(button);
    }

    private void BuildLayout()
    {
        _host.Dock = DockStyle.Fill;
        _host.BackColor = AppTheme.Background;

        _sidebar.Dock = DockStyle.Fill;
        _sidebar.FlowDirection = FlowDirection.TopDown;
        _sidebar.WrapContents = false;
        _sidebar.AutoScroll = false;
        _sidebar.Padding = new Padding(Scale(Metrics.NavRailPadding), Scale(Metrics.NavRailPadding), Scale(Metrics.NavRailPadding), Scale(Metrics.Space8));
        _sidebar.BackColor = AppTheme.Sidebar;

        var sidebarPanel = new Panel
        {
            Dock = DockStyle.Left,
            Width = Scale(Metrics.RailWidth),
            BackColor = AppTheme.Sidebar
        };
        sidebarPanel.Controls.Add(_sidebar);

        var separator = new Panel
        {
            Dock = DockStyle.Left,
            Width = 1,
            BackColor = AppTheme.Separator
        };

        // The order of addition sets the docking: Fill is added first and takes
        // the remainder after the side panels, the footer last so that it spans
        // the whole width below both of them.
        Controls.Add(_host);
        Controls.Add(separator);
        Controls.Add(sidebarPanel);
        Controls.Add(BuildFooter());
    }

    /// <summary>
    /// A status bar with the version and, when there is one, the available update.
    /// The same update is offered on the drivers page; here it is visible without
    /// going there, which is where a person looks when the tray icon shows a dot.
    /// </summary>
    private Panel BuildFooter()
    {
        var footer = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = Scale(Metrics.FooterHeight),
            BackColor = AppTheme.Background
        };

        // The version label used to keep a fixed 240 points from the 900-point design,
        // which now competes with the new switch for the width of a narrowed window.
        var versionText = $"Honor MagicBook Helper {Application.ProductVersion.Split('+')[0]}";
        var version = new Label
        {
            Dock = DockStyle.Left,
            Width = TextRenderer.MeasureText(versionText, AppTheme.LegendFont).Width + Scale(Metrics.Space8),
            TextAlign = ContentAlignment.MiddleLeft,
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Muted,
            Text = versionText,
            Margin = Padding.Empty
        };

        _footerUpdate.FlatStyle = FlatStyle.Flat;
        _footerUpdate.FlatAppearance.BorderSize = 0;
        _footerUpdate.FlatAppearance.MouseOverBackColor = AppTheme.Hover(AppTheme.Background);
        _footerUpdate.FlatAppearance.MouseDownBackColor = AppTheme.Pressed(AppTheme.Background);
        _footerUpdate.Dock = DockStyle.Right;
        _footerUpdate.Width = Scale(Metrics.FooterUpdateWidth);
        _footerUpdate.Font = AppTheme.LegendFont;
        _footerUpdate.ForeColor = AppTheme.Accent;
        _footerUpdate.BackColor = AppTheme.Background;
        _footerUpdate.UseVisualStyleBackColor = false;
        _footerUpdate.Cursor = Cursors.Hand;
        _footerUpdate.Visible = false;
        _footerUpdate.Click += (_, _) =>
        {
            if (ApplicationUpdateWatcher.Available is { } update)
                _installApplicationUpdate(update);
        };

        var separator = new Panel
        {
            Dock = DockStyle.Top,
            Height = 1,
            BackColor = AppTheme.Separator
        };

        // The sentence about sensor polling used to sit here. It explained the data
        // rather than showing it, and at 760 points it took the width that the
        // always-on-top switch needs; the README still says it.

        // The panel is a popup, and whether it stays above other windows is a
        // property of the popup: putting the toggle next to the version keeps it
        // findable without a separate settings page.
        //
        // It is an icon button rather than a labelled check box. The old row drew the
        // pin twice - once as the icon in front of the caption and once as the box with
        // the tick - and the caption took the width that the update link needs when the
        // window is narrowed. The state is carried by the accent colour of the icon, and
        // the name comes from the tooltip.
        var topMostText = L.T("Поверх окон", "Always on top", "窗口置顶");
        _topMostToggle.Icon = PanelIcon.PinTop;
        _topMostToggle.Borderless = true;
        _topMostToggle.BackColor = AppTheme.Background;
        _topMostToggle.Dock = DockStyle.Right;
        _topMostToggle.Width = Scale(Metrics.FooterPinWidth);
        _topMostToggle.Margin = Padding.Empty;
        _topMostToggle.Active = TopMost;
        _navTooltip.SetToolTip(_topMostToggle, topMostText);
        _topMostToggle.Click += (_, _) => SetTopMost(!TopMost);

        // The settings page lives behind this gear rather than in the rail: nine rail
        // entries did not fit the design height, and the scroll bar that appeared narrowed
        // the rail and clipped every icon. The gear is where such an entry is expected.
        var settingsText = L.T("Настройки программы", "Application settings", "程序设置");
        _settingsButton.Icon = PanelIcon.Settings;
        _settingsButton.Borderless = true;
        _settingsButton.BackColor = AppTheme.Background;
        _settingsButton.Dock = DockStyle.Right;
        _settingsButton.Width = Scale(Metrics.FooterPinWidth);
        _settingsButton.Margin = Padding.Empty;
        _navTooltip.SetToolTip(_settingsButton, settingsText);
        _settingsButton.Click += (_, _) => SelectPage(_settingsIndex);

        footer.Controls.Add(version);
        // Docking order: the first added right-docked control sits at the very edge, so the
        // gear is rightmost, then the pin, then the update link.
        footer.Controls.Add(_settingsButton);
        footer.Controls.Add(_topMostToggle);
        footer.Controls.Add(_footerUpdate);
        footer.Controls.Add(separator);
        UpdateFooter();
        return footer;
    }

    /// <summary>
    /// Switches the panel above other windows and remembers the choice. Called by
    /// the status bar toggle and by the tray menu item, so the two cannot disagree.
    /// </summary>
    internal void SetTopMost(bool value)
    {
        if (IsDisposed)
            return;

        TopMost = value;
        HardwareSettings.ControlPanelTopMost = value;
        _topMostToggle.Active = value;
        // The switch on the settings page shows the same value: it can be changed from
        // here, from the tray menu and from that page, and all three have to agree.
        if (_selected >= 0)
            _pages[_selected]?.RefreshState();
        if (value)
            BringToFront();
    }

    /// <summary>
    /// Rebuilds the window after a change that every already-created control holds a copy
    /// of - the interface language and the palette are read once while a control is built.
    /// The path is the same one a system theme change takes, and it returns to the page the
    /// person was on.
    ///
    /// The rebuild is postponed to the next message: it is triggered from a click on a
    /// control of this window, and closing the window inside that event would dispose the
    /// control while it is still handling it.
    /// </summary>
    internal void RebuildForAppearanceChange()
    {
        if (IsDisposed || _reopenPending)
            return;

        _reopenPending = true;
        var index = Math.Max(0, _selected);
        try
        {
            BeginInvoke(() =>
            {
                if (IsDisposed)
                    return;
                _reopen(index);
            });
        }
        catch (InvalidOperationException)
        {
            _reopenPending = false;
        }
    }

    private void UpdateFooter()
    {
        if (IsDisposed)
            return;

        if (ApplicationUpdateWatcher.Available is { } update)
        {
            _footerUpdate.Text = string.Format(
                L.T("Обновить до {0}", "Update to {0}", "更新到 {0}"),
                update.Version.ToString(3));
            _footerUpdate.Visible = true;
        }
        else
        {
            _footerUpdate.Visible = false;
        }
    }

    private void OnApplicationUpdateChanged()
    {
        if (IsDisposed || !IsHandleCreated)
            return;

        try
        {
            // The check runs on a background thread.
            BeginInvoke(UpdateFooter);
        }
        catch (InvalidOperationException)
        {
        }
    }

    private void ShowPage(int index)
    {
        if (index < 0 || index >= _entries.Count)
            return;

        var page = _pages[index];
        if (page is null)
        {
            try
            {
                page = _entries[index].Factory();
            }
            catch (Exception exception)
            {
                // A page that failed to build must not take down the
                // already open window: we report it and keep the previous one.
                AppLog.Error($"Could not build control panel page {_entries[index].Title}", exception);
                MessageBox.Show(this, exception.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                if (_selected >= 0 && _navButtons[_selected] is { } previous)
                    previous.Checked = true;
                return;
            }

            _pages[index] = page;
            _host.Controls.Add(page);
        }

        if (_selected == index)
        {
            page.RefreshState();
            return;
        }

        _selected = index;
        // The rail shows which hardware page is open. The settings page is not in it, so
        // every entry is cleared while it is shown rather than leaving a wrong one lit.
        if (_navButtons[index] is null)
            foreach (var button in _navButtons)
                if (button is not null)
                    button.Checked = false;
        _settingsButton.Active = index == _settingsIndex;
        foreach (Control control in _host.Controls)
            control.Visible = false;
        page.Visible = true;
        // The page scrolls on its own, so its scroll bars are themed separately
        // from the form's frame.
        WindowChrome.ApplyScrollBars(page);
        page.RefreshState();

        // The overview always shows current values: it is visible only while
        // selected, but after an action on another page it must be fresh.
        if (index != 0)
            RefreshOverview();
    }

    private void RefreshCurrentAndOverview()
    {
        if (IsDisposed || _selected < 0)
            return;

        _pages[_selected]?.RefreshState();
        if (_selected != 0)
            RefreshOverview();
    }

    /// <summary>
    /// Every return to the window is a reason to re-read the state (Fn+P and the
    /// power plug change it behind the application's back) and to check whether the
    /// theme has changed. A change rebuilds the window: controls remember the
    /// colour from creation, and recolouring them one by one would leave the old shade somewhere.
    ///
    /// Only a theme that follows the system can change here: a pinned one keeps its palette
    /// while the system switches around it, so it answers false and nothing is rebuilt.
    /// </summary>
    private void OnActivated(object? sender, EventArgs eventArgs)
    {
        RefreshCurrentAndOverview();
        if (_reopenPending || !AppTheme.RefreshFromSystem())
            return;

        _reopenPending = true;
        try
        {
            BeginInvoke(() =>
            {
                if (IsDisposed)
                    return;
                var index = Math.Max(0, _selected);
                _reopen(index);
            });
        }
        catch (InvalidOperationException)
        {
            _reopenPending = false;
        }
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs eventArgs)
    {
        if (IsDisposed || !IsHandleCreated)
            return;

        try
        {
            BeginInvoke(async () =>
            {
                // The driver does not apply the mode straight away: the same two seconds as
                // in RefreshRateService, otherwise the previous refresh rate would be read.
                await Task.Delay(2000);
                if (!IsDisposed && _selected >= 0 && _pages[_selected] is DisplayPage)
                    _pages[_selected]!.RefreshState();
                RefreshOverview();
            });
        }
        catch (InvalidOperationException)
        {
        }
    }
}
