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
    private readonly List<RadioButton> _navButtons = [];
    private readonly List<ControlPanelPage?> _pages = [];
    private int _selected = -1;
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
        StartPosition = FormStartPosition.CenterScreen;
        // We compute the scale ourselves: at 216 dots per inch (225 %) WinForms
        // stretches containers, but not the positions of hand-placed labels,
        // which made the overview overlap itself. One explicit factor for all
        // sizes gives the same result at any screen scale.
        AutoScaleMode = AutoScaleMode.None;
        using (var graphics = CreateGraphics())
            _scale = Math.Max(1F, graphics.DpiX / 96F);
        // On a small screen with a high scale, the design size of 900×560 may not
        // fit in physical pixels: the window must not open past the edge.
        var workingArea = Screen.FromPoint(Cursor.Position).WorkingArea;
        var width = Math.Min(Scale(900), workingArea.Width - Scale(24));
        var height = Math.Min(Scale(560), workingArea.Height - Scale(24));
        MinimumSize = new Size(Math.Min(Scale(760), width), Math.Min(Scale(480), height));
        Size = new Size(width, height);
        ShowIcon = false;
        Font = AppTheme.BaseFont;
        BackColor = AppTheme.Background;
        ForeColor = AppTheme.Foreground;

        AddNavigation();
        BuildLayout();

        Shown += (_, _) => RefreshCurrentAndOverview();
        Activated += OnActivated;
        FormClosed += (_, _) => SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;

        // The first page is selected right away: the overview does not touch the
        // hardware while building, so the window opens without delay.
        _navButtons[0].Checked = true;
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
        if (index < 0 || index >= _navButtons.Count)
            return;

        if (!_navButtons[index].Checked)
            _navButtons[index].Checked = true;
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
        AddNav("Обзор", "Overview", "概览", () => new OverviewPage(this));
        AddNav("Батарея", "Battery", "电池", () => new BatteryPage(this));
        AddNav("Клавиатура", "Keyboard", "键盘", () => new KeyboardPage(this));
        AddNav("Тачпад и экран", "Touchpad & screen", "触控板 / 触控屏",
            () => new TouchpadPage(this));
        AddNav("Дисплей", "Display", "显示", () => new DisplayPage(this));
        AddNav("Производительность", "Performance", "性能模式",
            () => new PerformancePage(this));
        AddNav("Службы HONOR", "HONOR services", "荣耀服务", () => new HonorServicesPage(this));
        AddNav("Драйверы и обновления", "Drivers & updates", "驱动与更新",
            () => new DriversPage(this));
    }

    private void AddNav(string russian, string english, string chinese, Func<ControlPanelPage> factory)
    {
        var index = _entries.Count;
        _entries.Add(new NavEntry(L.T(russian, english, chinese), factory));
        _pages.Add(null);

        var button = new RadioButton
        {
            Appearance = Appearance.Button,
            FlatStyle = FlatStyle.Flat,
            Text = _entries[index].Title,
            TextAlign = ContentAlignment.MiddleLeft,
            AutoSize = false,
            Size = new Size(Scale(182), Scale(36)),
            Padding = new Padding(Scale(12), 0, 0, 0),
            Margin = new Padding(0, Scale(1), 0, Scale(1)),
            Font = AppTheme.BaseFont,
            ForeColor = AppTheme.Foreground,
            BackColor = AppTheme.Background,
            UseVisualStyleBackColor = false,
            Cursor = Cursors.Hand
        };
        button.FlatAppearance.BorderSize = 0;
        button.FlatAppearance.CheckedBackColor = AppTheme.Surface;
        button.FlatAppearance.MouseOverBackColor = AppTheme.SurfaceHover;
        button.FlatAppearance.MouseDownBackColor = AppTheme.SurfacePressed;
        // The only hand-drawn element of the panel: the selection bar. Everything else
        // is native controls, so the keyboard and screen reader are not lost.
        button.Paint += (_, paint) =>
        {
            if (!button.Checked)
                return;
            using var brush = new SolidBrush(AppTheme.Accent);
            paint.Graphics.FillRectangle(brush, 0, 0, Scale(3), button.Height);
        };
        button.CheckedChanged += (_, _) =>
        {
            if (button.Checked)
                ShowPage(index);
        };

        _navButtons.Add(button);
        _sidebar.Controls.Add(button);

        // A separator before the group of "dangerous" actions: services and drivers
        // must not sit right next to everyday settings.
        if (index == 5)
        {
            _sidebar.Controls.Add(new Panel
            {
                Height = 1,
                Width = Scale(164),
                BackColor = AppTheme.Separator,
                Margin = new Padding(Scale(10), Scale(12), Scale(8), Scale(12))
            });
        }
    }

    private void BuildLayout()
    {
        _host.Dock = DockStyle.Fill;
        _host.BackColor = AppTheme.Background;

        _sidebar.Dock = DockStyle.Fill;
        _sidebar.FlowDirection = FlowDirection.TopDown;
        _sidebar.WrapContents = false;
        _sidebar.AutoScroll = false;
        _sidebar.Padding = new Padding(Scale(8), Scale(10), Scale(8), Scale(8));
        _sidebar.BackColor = AppTheme.Background;

        var sidebarPanel = new Panel
        {
            Dock = DockStyle.Left,
            Width = Scale(200),
            BackColor = AppTheme.Background
        };
        sidebarPanel.Controls.Add(_sidebar);

        var separator = new Panel
        {
            Dock = DockStyle.Left,
            Width = 1,
            BackColor = AppTheme.Separator
        };

        // The order of addition sets the docking: Fill is added first and takes
        // the remainder after the side panels.
        Controls.Add(_host);
        Controls.Add(separator);
        Controls.Add(sidebarPanel);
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
                if (_selected >= 0)
                    _navButtons[_selected].Checked = true;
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
        foreach (Control control in _host.Controls)
            control.Visible = false;
        page.Visible = true;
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
    /// theme has changed. A theme change rebuilds the window: controls remember the
    /// colour from creation, and recolouring them one by one would leave the old shade somewhere.
    /// </summary>
    private void OnActivated(object? sender, EventArgs eventArgs)
    {
        RefreshCurrentAndOverview();
        if (_reopenPending || AppTheme.SystemPrefersDark() == AppTheme.IsDark)
            return;

        _reopenPending = true;
        try
        {
            BeginInvoke(() =>
            {
                if (IsDisposed)
                    return;
                var index = Math.Max(0, _selected);
                AppTheme.Refresh();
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
