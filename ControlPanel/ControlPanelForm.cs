using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace HonorMagicBookHelper;

/// <summary>
/// Where the panel lives between openings. Docked and DockedLeft follow the Start menu:
/// anchored above the bottom edge of the working area (centred or aligned to the left edge),
/// sliding up when summoned and back down when dismissed. Floating keeps the old behaviour -
/// a window the person drags where they want and whose position is remembered.
/// </summary>
internal enum ControlPanelPlacement
{
    Docked,
    Floating,
    DockedLeft
}

/// <summary>
/// The pages of the control panel. The overview tiles navigate by this name rather than by
/// a position: page indices moved as soon as one page was merged into another, and a tile
/// that was written against a number silently opened the wrong page (the performance tile
/// opened eye comfort).
/// </summary>
internal enum PanelPageKind
{
    Overview,
    Power,
    Keyboard,
    Touchpad,
    Display,
    EyeCare,
    Audio,
    HonorServices,
    Settings
}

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
    private sealed record NavEntry(PanelPageKind Kind, string Title, Func<ControlPanelPage> Factory);

    private enum SlidePhase
    {
        Idle,
        Showing,
        Hiding
    }

    private const int WmNcCalcSize = 0x0083;
    private const uint WmNcLButtonDown = 0x00A1;
    private const int WmSysCommand = 0x0112;
    private const int WmMoving = 0x0216;
    private const int ScSize = 0xF000;
    private const int ScMove = 0xF010;
    private const int HtCaption = 2;
    private const int HtTop = 12;

    private readonly BacklightScheduleService _schedule;
    private readonly EyeCareService _eyeCare;
    private readonly ExternalBrightnessService _externalBrightness;
    private readonly KeepAwakeService _keepAwake;
    private readonly WinKeyLockService _winKeyLock;
    private readonly MicMuteService _micMute;
    private readonly CameraMuteService _cameraMute;
    private readonly Func<DriverManagerForm> _showDriverManager;
    private readonly Func<bool, Task<RefreshRateApplyOutcome>> _applyRefreshRate;
    private readonly Func<Task<(RefreshRateApplyOutcome Outcome, uint Rate, IReadOnlyList<uint> Rates)>> _cycleRefreshRate;
    private readonly Action _performanceModeChanged;
    private readonly Func<Task> _requestSensorRefresh;
    private readonly Action<string, PanelIcon?> _notify;
    private readonly Action<PanelPageKind, int, Screen?> _reopen;
    // Ends the tray: the uninstall card is the only place on the panel that does it, and it
    // keeps the way out of the process in the context that owns it.
    private readonly Action _exitApplication;

    private sealed class NavRailPanel : FlowLayoutPanel
    {
        internal Action<Graphics, Control>? SharedPillPainter;

        // The strip crosses child HWNDs and gaps. Composite just the rail so a frame
        // cannot expose a newly painted head alongside a stale tail in another child.
        protected override CreateParams CreateParams
        {
            get
            {
                const int WS_EX_COMPOSITED = 0x02000000;
                var parameters = base.CreateParams;
                parameters.ExStyle |= WS_EX_COMPOSITED;
                return parameters;
            }
        }

        internal NavRailPanel()
        {
            SetStyle(
                ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
                    | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw,
                true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            SharedPillPainter?.Invoke(e.Graphics, this);
        }
    }

    private readonly Panel _host = new();
    private readonly NavRailPanel _sidebar = new();
    private readonly List<NavEntry> _entries = [];
    // Every page has an entry in the rail: the settings page used to hang off a gear in the
    // status bar, which made a second place to look for one page.
    private readonly List<NavItem> _navButtons = [];
    private readonly List<ControlPanelPage?> _pages = [];
    private readonly Dictionary<PanelPageKind, int> _pageIndices = [];
    private readonly Panel _windowActions = new();
    private readonly Label _pageTitleLabel = new();
    private readonly Panel _actionCluster = new();
    private readonly FlatActionButton _updateLink = new();
    private Panel? _updateGap;
    private readonly FlatActionButton _topMostToggle = new();
    // The rail shows icons only, so the name of a page has to come from somewhere:
    // a tooltip is the smallest place that still says it in all three languages.
    private readonly ToolTip _navTooltip = new() { InitialDelay = 350, AutoPopDelay = 8000 };
    private int _selected = -1;
    private bool _reopenPending;
    private bool _hasAudioNav;
    private int _audioNavInsertIndex;
    private int _audioRefreshPending;
    private int _touchpadCapabilitiesRefreshPending;
    private bool _fittingRail;
    private readonly float _scale;
    private PanelDensity _density;

    internal PanelDensity Density => _density;

    // Docked panels move as one piece of the screen edge; see SlideIn / SlideOutAndClose.
    private readonly ControlPanelPlacement _placement;
    private readonly bool _docked;
    // The stored always-on-top choice, kept apart from Form.TopMost: a docked panel is an
    // ordinary window while it crosses the taskbar edge. See SuspendTopMost.
    private bool _topMost;
    private bool _topMostSuspended;
    private readonly PanelSlideAnimator _slideAnimator;
    private readonly PanelSlideAnimator _navAnimator;
    private bool _navAnimActive;
    private NavItem? _navToItem;
    private Motion.NavPillSpan _navFrom;
    private Motion.NavPillSpan _navCurrent;
    private Motion.NavClock _navClock;
    private Rectangle _dockBounds;
    private SlidePhase _slide;
    // Elapsed time of the first frame of this run, -1 until it arrives; the clock starts
    // there rather than at the call, because the first paint of a new window blocks the
    // queue and would otherwise be charged to the movement.
    private long _slideOrigin = -1;
    // Milliseconds the clock has been moved back for late frames.
    private long _slideDrift;
    private long _slideLast;
    private int _slideFrom;
    private int _slideTo;
    // True when SlideIn ran before the handle existed so the animator waits until after
    // Show and the first Update paint while IsSliding already defers hardware refreshes.
    private bool _slideStartPending;
    // Work that arrived while the panel was still moving: reading the hardware during the
    // slide costs frames, and nobody can read a value on a window that is halfway up.
    private bool _refreshWhenSettled;
    // Set only right before the close that must happen without the slide: the animation
    // itself closes the window at the end, and the rebuild path replaces it at once.
    private bool _closeAllowed;
    private bool _sensorsFinishedPending;
    private bool _sensorsFinishedSucceeded;
    // Bounds captured when the user resets the floating window position, so closing the
    // panel without moving or resizing it afterwards does not write the old bounds back.
    private Rectangle? _boundsAtReset;

    internal ControlPanelForm(
        BacklightScheduleService schedule,
        EyeCareService eyeCare,
        ExternalBrightnessService externalBrightness,
        KeepAwakeService keepAwake,
        WinKeyLockService winKeyLock,
        MicMuteService micMute,
        CameraMuteService cameraMute,
        Func<DriverManagerForm> showDriverManager,
        Func<bool, Task<RefreshRateApplyOutcome>> applyRefreshRate,
        Func<Task<(RefreshRateApplyOutcome Outcome, uint Rate, IReadOnlyList<uint> Rates)>> cycleRefreshRate,
        Action performanceModeChanged,
        Func<Task> requestSensorRefresh,
        Action<string, PanelIcon?> notify,
        Action<PanelPageKind, int, Screen?> reopen,
        Action exitApplication,
        Screen? preferredScreen = null)
    {
        _schedule = schedule;
        _eyeCare = eyeCare;
        _externalBrightness = externalBrightness;
        _keepAwake = keepAwake;
        _winKeyLock = winKeyLock;
        _micMute = micMute;
        _cameraMute = cameraMute;
        _showDriverManager = showDriverManager;
        _applyRefreshRate = applyRefreshRate;
        _cycleRefreshRate = cycleRefreshRate;
        _performanceModeChanged = performanceModeChanged;
        _requestSensorRefresh = requestSensorRefresh;
        _notify = notify;
        _reopen = reopen;
        _exitApplication = exitApplication;

        Text = "Honor MagicBook Helper";
        // We compute the scale ourselves: at 216 dots per inch (225 %) WinForms
        // stretches containers, but not the positions of hand-placed labels,
        // which made the overview overlap itself. One explicit factor for all
        // sizes gives the same result at any screen scale.
        AutoScaleMode = AutoScaleMode.None;
        _placement = HardwareSettings.ControlPanelPlacement;
        _docked = _placement is ControlPanelPlacement.Docked or ControlPanelPlacement.DockedLeft;
        // The factor comes from the monitor the panel is about to appear on, and from the
        // monitor itself rather than from a window: creating the handle below lets Windows
        // choose where the window sits, and under per-monitor DPI the scale of that monitor
        // would then follow the panel onto every other screen. A floating panel that
        // remembers its place may belong to a screen other than the one under the pointer.
        var saved = _docked ? null : RestoreSavedBounds();
        var screen = saved is { } remembered
            ? Screen.FromPoint(new Point(remembered.Left + remembered.Width / 2, remembered.Top + remembered.Height / 2))
            : (preferredScreen ?? Screen.FromPoint(Cursor.Position));
        _scale = WindowDpi.ScaleOf(screen) ?? WindowDpi.ScaleOf(this);
        // On a small screen with a high scale, the design size of 760×470 may not
        // fit in physical pixels: the window must not open past the edge. A docked panel
        // may use the whole working area - it does not need a gap to be dragged by.
        var dockSideGap = _placement == ControlPanelPlacement.DockedLeft ? Scale(Metrics.DockSideMargin) : 0;
        var dockGap = _docked ? Scale(Metrics.DockBottomMargin) : 0;
        var edge = _docked ? dockSideGap * 2 : Scale(Metrics.WorkAreaMargin);
        var workingArea = screen.WorkingArea;
        // The centered panel is the Start-menu shape: a narrow column against the bottom edge,
        // read top to bottom. A floating window is a work surface and keeps the wide layout.
        var designWidth = _docked ? Metrics.PanelWidth : Metrics.FloatingPanelWidth;
        var designHeight = _docked ? Metrics.PanelHeight : Metrics.FloatingPanelHeight;
        var width = Math.Min(Scale(designWidth), workingArea.Width - edge);
        var height = Math.Min(Scale(designHeight), workingArea.Height - edge - dockGap);
        MinimumSize = new Size(Math.Min(Scale(Metrics.PanelMinWidth), width), Math.Min(Scale(Metrics.PanelMinHeight), height));
        // A docked panel is a fixed piece of the screen edge. The resize frame would offer
        // a size the panel ignores, and the title bar would offer a drag that ends where it
        // started; FixedSingle keeps the caption and its close button and drops both.
        FormBorderStyle = _docked ? FormBorderStyle.FixedSingle : FormBorderStyle.Sizable;
        ShowIcon = false;
        // The panel is summoned with one key and closed with the same key, like a
        // popup: a minimized or maximized state would have no way back. The system
        // menu entries are disabled by these flags as well, not just the buttons.
        MaximizeBox = false;
        MinimizeBox = false;
        // A window that opens over the work in progress must not hide behind it at
        // once. The choice is remembered: it is switched from the settings page or the
        // pin in the top strip, and the next open should keep it.
        _topMost = HardwareSettings.ControlPanelTopMost;
        // A docked panel is created below the working area, already inside the taskbar strip:
        // it starts as an ordinary window so that even its first frame cannot paint over the
        // taskbar. The remembered choice returns once the panel has settled above the edge.
        TopMost = _docked ? false : _topMost;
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
            if (_selected >= 0 && _pages[_selected]?.HandleEscape() == true)
                return;
            Close();
        };

        if (_docked)
        {
            // The panel is shown below the working area and slides up: on the first frame it
            // is already out of sight, so nothing jumps into place before the movement starts.
            StartPosition = FormStartPosition.Manual;
            Size = new Size(width, height);
            _dockBounds = DockBounds(workingArea, Size, dockGap, dockSideGap, _placement);
            Location = new Point(_dockBounds.Left, workingArea.Bottom);
        }
        else if (saved is { } restored)
        {
            StartPosition = FormStartPosition.Manual;
            // Apply MinimumSize together with working-area clamping so a DPI increase that
            // raises MinimumSize above the saved size never pushes the close button off screen.
            Bounds = ClampBoundsToWorkingArea(restored, MinimumSize, workingArea);
        }
        else
        {
            // The panel belongs next to the tray icon, not in the middle of the screen:
            // the first open puts it in the bottom-right corner of the working area,
            // where the icon that summoned it is.
            StartPosition = FormStartPosition.Manual;
            Bounds = DefaultFloatingBounds(workingArea, _scale);
        }

        _density = Metrics.ResolvePanelDensity((int)Math.Round(ClientSize.Height / _scale));
        AddNavigation();
        BuildLayout();
        WindowChrome.Apply(this);
        WindowChrome.ApplyRoundedCorners(this);
        UpdateDensity();

        Shown += OnShown;
        Activated += OnActivated;
        _slideAnimator = new PanelSlideAnimator(this, OnSlideFrame);
        _navAnimator = new PanelSlideAnimator(this, OnNavSlideFrame);
        _sidebar.SharedPillPainter = PaintSharedNavPill;
        ResizeEnd += (_, _) => _boundsAtReset = null;
        FormClosing += OnFormClosing;
        FormClosed += (_, _) =>
        {
            _externalBrightness.TopologyChanged -= OnDisplayTopologyChanged;
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            ApplicationUpdateWatcher.Changed -= RequestUpdateLinkRefresh;
            ApplicationUpdateService.ActiveStateChanged -= RequestUpdateLinkRefresh;
            MicrophoneSceneController.BackendResolved -= RequestAudioSupportRefresh;
            CallNoiseReductionController.BackendResolved -= RequestAudioSupportRefresh;
            DtsAudioRpc.BackendResolved -= RequestAudioSupportRefresh;
            TouchpadVendorLink.CapabilitiesChanged -= RequestTouchpadCapabilitiesRefresh;
            PrivilegedHardware.SensorsReconciled -= OnSensorsReconciled;
            _slideAnimator.Dispose();
            _navAnimator.Dispose();
            _navTooltip.Dispose();
        };
        _externalBrightness.TopologyChanged += OnDisplayTopologyChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        ApplicationUpdateWatcher.Changed += RequestUpdateLinkRefresh;
        // The link is one of the two places an update can be started from; a download that
        // begins elsewhere has to grey it out here as well.
        ApplicationUpdateService.ActiveStateChanged += RequestUpdateLinkRefresh;
        MicrophoneSceneController.BackendResolved += RequestAudioSupportRefresh;
        CallNoiseReductionController.BackendResolved += RequestAudioSupportRefresh;
        DtsAudioRpc.BackendResolved += RequestAudioSupportRefresh;
        TouchpadVendorLink.CapabilitiesChanged += RequestTouchpadCapabilitiesRefresh;
        PrivilegedHardware.SensorsReconciled += OnSensorsReconciled;
        // Close the window between AddNavigation() and subscribing above.
        var hasAudioNow = SpeakerEffectController.HasRegistryBackend
            || DtsAudioRpc.IsConfirmedAvailable
            || MicrophoneSceneController.CachedBackend != MicrophoneBackendKind.None
            || CallNoiseReductionController.CachedBackend != CallNoiseReductionBackendKind.None;
        if (hasAudioNow != _hasAudioNav)
            RequestAudioSupportRefresh();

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
        var center = new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
        var screen = Screen.AllScreens.FirstOrDefault(candidate => candidate.Bounds.Contains(center))
            ?? Screen.AllScreens.Where(candidate => candidate.WorkingArea.IntersectsWith(bounds))
                .MaxBy(candidate => IntersectionArea(candidate.WorkingArea, bounds));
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

    internal static long IntersectionArea(Rectangle screen, Rectangle bounds)
    {
        var overlap = Rectangle.Intersect(screen, bounds);
        return (long)overlap.Width * overlap.Height;
    }

    internal static Rectangle ClampBoundsToWorkingArea(Rectangle desired, Size minimumSize, Rectangle workingArea)
    {
        var width = Math.Min(Math.Max(desired.Width, minimumSize.Width), workingArea.Width);
        var height = Math.Min(Math.Max(desired.Height, minimumSize.Height), workingArea.Height);
        var x = Math.Clamp(desired.X, workingArea.Left, Math.Max(workingArea.Left, workingArea.Right - width));
        var y = Math.Clamp(desired.Y, workingArea.Top, Math.Max(workingArea.Top, workingArea.Bottom - height));
        return new Rectangle(x, y, width, height);
    }

    internal static Rectangle DefaultFloatingBounds(Rectangle workingArea, float scale)
    {
        static int Scaled(float factor, int value) => (int)Math.Round(value * factor);
        var edge = Scaled(scale, Metrics.WorkAreaMargin);
        var margin = Scaled(scale, Metrics.PanelMargin);
        var width = Math.Min(Scaled(scale, Metrics.FloatingPanelWidth), workingArea.Width - edge);
        var height = Math.Min(Scaled(scale, Metrics.FloatingPanelHeight), workingArea.Height - edge);
        return new Rectangle(
            workingArea.Right - width - margin,
            workingArea.Bottom - height - margin,
            width,
            height);
    }

    internal void ResetSavedBounds()
    {
        if (!_docked)
        {
            var workingArea = Screen.FromControl(this).WorkingArea;
            if (WindowState != FormWindowState.Normal)
                WindowState = FormWindowState.Normal;
            Bounds = DefaultFloatingBounds(workingArea, _scale);
        }

        _boundsAtReset = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        HardwareSettings.ControlPanelBounds = null;
    }

    internal static bool ShouldSaveBounds(
        bool docked,
        FormWindowState windowState,
        Rectangle currentBounds,
        Rectangle? boundsAtReset)
    {
        // A docked panel has no position of its own to remember: the next open puts it back
        // against the screen edge. The stored rectangle is left alone, so a switch back to a
        // floating window returns it to where it used to be.
        if (docked)
            return false;

        // A maximized or minimized window would restore into the wrong state, and
        // the normal bounds are still the ones worth remembering.
        if (windowState != FormWindowState.Normal)
            return false;

        // If the position was reset and the window was not moved or resized afterwards,
        // writing the current rectangle back would immediately undo the reset.
        return boundsAtReset is not { } reset || currentBounds != reset;
    }

    private void SaveBounds()
    {
        if (!ShouldSaveBounds(_docked, WindowState, Bounds, _boundsAtReset))
            return;

        HardwareSettings.ControlPanelBounds = FormattableString.Invariant(
            $"{Left},{Top},{Width},{Height}");
    }

    /// <summary>
    /// Where a docked panel sits: horizontally centred or aligned to the left edge above
    /// the bottom of the working area with a Start-menu-like gap above the taskbar.
    /// </summary>
    internal static Rectangle DockBounds(
        Rectangle workingArea,
        Size size,
        int bottomMargin,
        int sideMargin = 0,
        ControlPanelPlacement placement = ControlPanelPlacement.Docked) => new(
        placement == ControlPanelPlacement.DockedLeft
            ? workingArea.Left + sideMargin
            : workingArea.Left + (workingArea.Width - size.Width) / 2,
        workingArea.Bottom - size.Height - bottomMargin,
        size.Width,
        size.Height);

    /// <summary>True when the panel is docked above the bottom edge rather than floating.</summary>
    internal bool IsDocked => _docked;

    /// <summary>True while the panel is on its way in or out.</summary>
    internal bool IsSliding => _slide != SlidePhase.Idle;

    /// <summary>
    /// Raised when the entrance is over and the panel is where it belongs. A page that samples
    /// something every second waits for this instead of sampling while the window moves.
    /// </summary>
    internal event EventHandler? SlideCompleted;

    /// <summary>
    /// The always-on-top choice, including the moment a slide keeps the window itself out
    /// of the topmost band. Callers that ask what the panel will do once it settles - the
    /// settings page, the driver window - read this rather than <see cref="Form.TopMost"/>.
    /// </summary>
    internal bool TopMostEnabled => _topMost;

    /// <summary>
    /// True while the panel is leaving. A request to open it has to catch it on the way down:
    /// the window is still there, but left alone it would finish the slide and disappear.
    /// </summary>
    internal bool IsHiding => _slide == SlidePhase.Hiding;

    /// <summary>
    /// Starts the entrance of a docked panel. It may be called before <see cref="Form.Show"/>:
    /// the window is already parked below the working area, and the clock only starts counting
    /// once the window has been painted for the first time.
    /// <paramref name="animate"/> is false for the second half of a rebuild: the window was
    /// already on screen a moment ago, and sliding it in again would look like a second opening.
    /// </summary>
    internal void SlideIn(bool animate = true)
    {
        if (!_docked)
            return;

        if (!animate || !Motion.AnimationsEnabled)
        {
            Top = _dockBounds.Top;
            if (IsSliding)
            {
                _slide = SlidePhase.Showing;
                FinishSlide();
                return;
            }
            // In place and clear of the taskbar: the remembered choice applies again.
            ResumeTopMost();
            return;
        }

        StartSlide(_dockBounds.Top, SlidePhase.Showing);
    }

    /// <summary>
    /// Turns the panel around in the middle of a slide. A second press of F10 while it is
    /// leaving has to bring it back, not leave it going out with nothing left to animate.
    /// </summary>
    internal void ReverseSlide()
    {
        switch (_slide)
        {
            case SlidePhase.Showing:
                SlideOutAndClose();
                break;
            case SlidePhase.Hiding:
                SlideIn();
                break;
        }
    }

    /// <summary>
    /// Closing without the slide, for the one caller that replaces this window instead of
    /// dismissing it: a language or theme change keeps the panel open, and it must not leave
    /// and come back for that.
    /// </summary>
    internal void CloseWithoutAnimation()
    {
        _closeAllowed = true;
        Close();
    }

    /// <summary>
    /// Ends the tray. The uninstall card calls it once the scheduled task and the autostart
    /// value are gone: the settings key and the local data are deleted after the message loop
    /// has ended, because the panel itself writes into that key while it closes.
    /// </summary>
    internal void ExitApplication() => _exitApplication();

    private void SlideOutAndClose()
    {
        if (!_docked || _slide == SlidePhase.Hiding)
            return;

        if (!Visible || !IsHandleCreated || !Motion.AnimationsEnabled)
        {
            _closeAllowed = true;
            Close();
            return;
        }

        StartSlide(Screen.FromControl(this).WorkingArea.Bottom, SlidePhase.Hiding);
    }

    /// <summary>
    /// Any close the person asked for goes through here: the window has to leave the way it
    /// arrived, down past the screen edge, and only then be destroyed. Escape and the tray
    /// toggle call <see cref="Close"/> like before - this is the one funnel.
    /// </summary>
    private void OnFormClosing(object? sender, FormClosingEventArgs eventArgs)
    {
        SaveBounds();
        if (!_docked
            || _closeAllowed
            || eventArgs.CloseReason != CloseReason.UserClosing
            || !Visible
            || !IsHandleCreated
            || !Motion.AnimationsEnabled)
            return;

        eventArgs.Cancel = true;
        SlideOutAndClose();
    }

    private void StartSlide(int targetTop, SlidePhase phase)
    {
        // Both directions cross the taskbar strip: an arrival rises out of it and a dismissal
        // sinks back into it. While that happens the panel stays an ordinary window, exactly
        // like the Start menu - the shell's taskbar is topmost, so a topmost panel would be
        // painted over it on every frame that overlaps the strip.
        SuspendTopMost();
        _slideFrom = Top;
        _slideTo = targetTop;
        _slide = phase;
        _slideOrigin = -1;
        _slideDrift = 0;
        _slideLast = 0;
        if (IsHandleCreated)
        {
            _slideStartPending = false;
            _slideAnimator.Start();
        }
        else
        {
            _slideStartPending = true;
        }
    }

    /// <summary>
    /// Starts the slide clock after a new window has been shown and painted its first frame.
    /// Keeping <see cref="IsSliding"/> true from <see cref="SlideIn"/> until here prevents
    /// <see cref="OnShown"/> and <see cref="OnActivated"/> from reading hardware before the
    /// entrance completes.
    /// </summary>
    internal void StartPendingSlide()
    {
        if (IsDisposed || !IsHandleCreated || !_slideStartPending || _slide == SlidePhase.Idle)
            return;

        _slideStartPending = false;
        _slideFrom = Top;
        _slideOrigin = -1;
        _slideDrift = 0;
        _slideLast = 0;
        if (_docked && _topMostSuspended && Visible)
            ApplyNonTopMostZOrder();
        _slideAnimator.Start();
    }

    /// <summary>
    /// One frame of the slide, with the time it was taken at. The position comes from the
    /// clock and the curve, never from how many frames have gone by: that is what lets a
    /// 120 Hz screen and a 60 Hz one take the same time to cover the distance.
    /// </summary>
    private void OnSlideFrame(long elapsed)
    {
        if (IsDisposed || _slide == SlidePhase.Idle)
        {
            _slideAnimator.Stop();
            return;
        }

        if (_slideOrigin < 0)
        {
            // The first frame arrives after the window has been shown and painted: that is
            // the moment the movement can be looked at, so it is where the clock starts.
            _slideOrigin = elapsed;
            _slideLast = elapsed;
            return;
        }

        var since = elapsed - _slideOrigin;

        // A late frame would carry the window a large part of the distance in one step.
        // Capping the step instead made every movement uniform - the whole point of a curve
        // is lost once each frame may only move so far - so the clock is moved back by the
        // excess: the slide runs a little longer, and the curve is what it was written to be.
        var gap = elapsed - _slideLast;
        if (gap > Motion.LateFrameMilliseconds)
            _slideDrift += gap - Motion.LateFrameMilliseconds;
        _slideLast = elapsed;

        var hiding = _slide == SlidePhase.Hiding;
        // A slide that was turned around halfway covers less ground: running the full curve
        // for it would make the last few hundred pixels crawl.
        var travel = Math.Abs(_slideTo - _slideFrom);
        var reach = Math.Max(1, Height);
        var scale = Math.Clamp(travel / (double)reach, 0.35d, 1d);
        var duration = Math.Max(60d, (hiding ? Motion.SlideOutMilliseconds : Motion.SlideInMilliseconds) * scale);
        var progress = Math.Clamp((since - _slideDrift) / duration, 0d, 1d);
        var eased = (hiding ? Motion.SlideOut : Motion.SlideIn).Ease(progress);
        var destination = _slideFrom + (int)Math.Round((_slideTo - _slideFrom) * eased);

        // The ceiling is wall-clock: however often the clock was moved back, the panel is put
        // in place at the deadline instead of creeping for a second.
        if (since >= Motion.LimitMilliseconds)
            destination = _slideTo;

        if (destination != Top)
            MoveTo(destination);

        if (destination != _slideTo)
            return;

        FinishSlide();
    }

    /// <summary>
    /// Moves the window for one frame. <c>SetWindowPos</c> rather than <see cref="Form.Top"/>:
    /// the managed setter recomputes the client area and raises the location events on every
    /// frame, which is work that this path does not need. The x is passed as it is - the flags
    /// below drop the size and the z-order, not the horizontal position.
    /// </summary>
    private void MoveTo(int top)
        => NativeMethods.SetWindowPos(
            Handle, IntPtr.Zero, Left, top, 0, 0,
            NativeMethods.SwpNoSize | NativeMethods.SwpNoZOrder | NativeMethods.SwpNoActivate);

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    private void FinishSlide()
    {
        _slideAnimator.Stop();
        var finished = _slide;
        _slide = SlidePhase.Idle;
        if (finished == SlidePhase.Hiding)
        {
            _closeAllowed = true;
            Close();
            return;
        }

        // The panel is in place and clear of the taskbar: the remembered choice applies again.
        ResumeTopMost();
        if (_sensorsFinishedPending)
        {
            var succeeded = _sensorsFinishedSucceeded;
            _sensorsFinishedPending = false;
            _sensorsFinishedSucceeded = false;
            if (succeeded)
                _refreshWhenSettled = false;
            NotifySensorsFinished(succeeded);
        }
        if (_refreshWhenSettled)
        {
            _refreshWhenSettled = false;
            RefreshCurrentAndOverview();
        }

        DrainPendingAudioSupportRefresh();
        DrainPendingTouchpadCapabilitiesRefresh();

        SlideCompleted?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Keeps the panel out of the topmost band for the duration of a slide.
    ///
    /// The taskbar is a topmost window too, so a topmost panel is drawn over it for every
    /// frame that overlaps the strip - which is most of both the entrance and the exit. The
    /// Start menu does not have that problem because it is not topmost at all: the taskbar
    /// stays above it and the menu looks as if it is being pulled out from behind it.
    ///
    /// Dropping the flag also puts the panel above every ordinary window
    /// (HWND_NOTOPMOST), so it still covers the work in progress while it moves, even when
    /// Windows refused the foreground to the tray application and Activate did nothing.
    /// </summary>
    private void SuspendTopMost()
    {
        if (!_docked)
            return;

        _topMostSuspended = true;
        if (TopMost)
            TopMost = false;
        else if (IsHandleCreated && Visible)
            ApplyNonTopMostZOrder();
    }

    /// <summary>
    /// Places a visible non-topmost docked panel at the top of the ordinary window band so
    /// it still sits above active work windows (and below the taskbar) even when Windows
    /// denies foreground activation on initial show.
    /// </summary>
    private void ApplyNonTopMostZOrder()
    {
        if (!NativeMethods.SetWindowPos(
                Handle,
                NativeMethods.HwndNoTopmost,
                0, 0, 0, 0,
                NativeMethods.SwpNoMove | NativeMethods.SwpNoSize | NativeMethods.SwpNoActivate))
        {
            AppLog.Error($"Could not raise docked control panel in Z-order (error {Marshal.GetLastWin32Error()})");
        }
    }

    /// <summary>
    /// Applies the remembered choice once the panel is back inside the working area, where it
    /// can no longer overlap the taskbar. Also the path a rebuilt docked window takes: it is
    /// created non-topmost as well, and <see cref="SlideIn"/> calls this with the window
    /// already in place.
    /// </summary>
    private void ResumeTopMost()
    {
        _topMostSuspended = false;
        if (TopMost != _topMost)
            TopMost = _topMost;
    }

    protected override void OnHandleCreated(EventArgs eventArgs)
    {
        base.OnHandleCreated(eventArgs);
        RequestUpdateLinkRefresh();
        if (Volatile.Read(ref _audioRefreshPending) != 0)
            QueueAudioSupportDrain();
        if (Volatile.Read(ref _touchpadCapabilitiesRefreshPending) != 0)
            QueueTouchpadCapabilitiesDrain();
    }

    protected override void OnLoad(EventArgs eventArgs)
    {
        base.OnLoad(eventArgs);
        if (!IsHandleCreated)
            return;

        // Flush DWM's cached non-client frame metrics after WM_NCCALCSIZE and rounded-corner
        // attributes are applied, preventing first-show surfaces from staying uncomposed until
        // a later Z-order change.
        if (!NativeMethods.SetWindowPos(
                Handle,
                IntPtr.Zero,
                0, 0, 0, 0,
                NativeMethods.SwpNoMove
                | NativeMethods.SwpNoSize
                | NativeMethods.SwpNoZOrder
                | NativeMethods.SwpNoActivate
                | NativeMethods.SwpFrameChanged))
        {
            AppLog.Error($"Could not refresh control panel frame metrics (error {Marshal.GetLastWin32Error()})");
        }
    }

    private void OnShown(object? sender, EventArgs eventArgs)
    {
        // A panel that is still rising has nothing to show yet, and reading the hardware now
        // competes with the frames; FinishSlide runs the same refresh once it is in place.
        if (IsSliding)
        {
            _refreshWhenSettled = true;
            if (_docked && _topMostSuspended)
                ApplyNonTopMostZOrder();
            return;
        }

        RefreshCurrentAndOverview();
        DrainPendingAudioSupportRefresh();
        DrainPendingTouchpadCapabilitiesRefresh();
    }

    /// <summary>
    /// The window has been dragged to a monitor with another scale. Every control here was
    /// built with the factor of the monitor it opened on - there is no second layout - so the
    /// window is rebuilt there instead of being left at the size of the previous screen.
    /// </summary>
    protected override void OnDpiChanged(DpiChangedEventArgs eventArgs)
    {
        base.OnDpiChanged(eventArgs);
        // Before the first show the window is only being placed on the monitor it was built
        // for: its layout already matches that monitor, and replacing it would undo the work.
        if (!IsHandleCreated || !Visible)
            return;

        RebuildForAppearanceChange();
    }

    /// <summary>
    /// A docked panel belongs to the screen edge, and everything that would move it starts
    /// inside the system move loop: the title bar drag, Alt+Space and the size borders. Those
    /// commands are refused before the loop starts. Aero Snap moves a window without one, so
    /// the rectangle the system proposes is replaced with the docked one as well - the drag
    /// then runs its course and the window stays where it is.
    /// </summary>
    protected override void WndProc(ref Message message)
    {
        // The function-key menu is the tray's own control, and the system asks the window that
        // owns a menu for its item sizes and for the painting. The tray answers through its
        // hidden message window; the panel has to answer too, or the popup opens as a strip a
        // few pixels wide with nothing that can be chosen.
        if (NativePopupMenu.TryHandleOwnerDrawMessage(ref message))
            return;

        // Remove the system caption bar so the panel opens as a seamless rounded surface like
        // the Start menu. Docked mode claims the entire window rectangle (no invisible frame
        // gap above the taskbar); floating mode restores only the top edge so Windows keeps
        // the native invisible left, right and bottom resize borders.
        if (message.Msg == WmNcCalcSize && message.WParam != IntPtr.Zero)
        {
            if (_docked)
            {
                message.Result = IntPtr.Zero;
                return;
            }

            var proposed = Marshal.PtrToStructure<WindowRect>(message.LParam);
            var originalTop = proposed.Top;
            base.WndProc(ref message);
            var calculated = Marshal.PtrToStructure<WindowRect>(message.LParam);
            calculated.Top = originalTop;
            Marshal.StructureToPtr(calculated, message.LParam, false);
            return;
        }

        if (_docked)
        {
            switch (message.Msg)
            {
                case WmSysCommand when ((long)message.WParam & 0xFFF0) is ScMove or ScSize:
                    return;
                case WmMoving:
                    Marshal.StructureToPtr(
                        new WindowRect
                        {
                            Left = _dockBounds.Left,
                            Top = _dockBounds.Top,
                            Right = _dockBounds.Right,
                            Bottom = _dockBounds.Bottom
                        },
                        message.LParam,
                        false);
                    message.Result = new IntPtr(1);
                    return;
            }
        }

        base.WndProc(ref message);
    }

    /// <summary>The rectangle of the WM_MOVING message. Rectangle's own layout is not one.</summary>
    private struct WindowRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    /// <summary>The backlight schedule is needed by the keyboard page.</summary>
    internal BacklightScheduleService BacklightSchedule => _schedule;

    /// <summary>The eye-care service is needed by the display &amp; eye comfort page.</summary>
    internal EyeCareService EyeCare => _eyeCare;

    /// <summary>The external monitor DDC/CI brightness service used by the display page.</summary>
    internal ExternalBrightnessService ExternalBrightness => _externalBrightness;

    /// <summary>The keep-awake service is needed by the settings page.</summary>
    internal KeepAwakeService KeepAwake => _keepAwake;

    /// <summary>The Windows key lock service is needed by the keyboard page.</summary>
    internal WinKeyLockService WinKeyLock => _winKeyLock;

    /// <summary>The microphone mute service shared with the F7 key and overview tile.</summary>
    internal MicMuteService MicMute => _micMute;

    /// <summary>The camera mute service shared with the F8 key and overview tile.</summary>
    internal CameraMuteService CameraMute => _cameraMute;

    /// <summary>Converts design points (96 dpi) into physical screen pixels.</summary>
    internal int Scale(int value) => (int)Math.Round(value * _scale);

    /// <summary>Device pixels per design point, for the places that measure in pixels.</summary>
    internal float ScaleFactor => _scale;

    internal void Notify(string title, PanelIcon? icon = null) => _notify(title, icon);

    internal void OpenDriverManager() => _showDriverManager();

    /// <summary>
    /// Starts an application update on the settings page, which owns its download bar.
    /// Every entry point - the settings button, the link in the top strip and the tray
    /// menu - ends here: the driver window is about BIOS and drivers, and opening it for
    /// the application's own version was a window switch for something unrelated.
    /// </summary>
    internal void InstallApplicationUpdate(ApplicationUpdate update)
    {
        var index = PageIndex(PanelPageKind.Settings);
        if (IsDisposed || index < 0)
            return;

        SelectPage(index);
        if (_pages[index] is SettingsPage settings)
            settings.StartUpdate(update);
    }

    /// <summary>
    /// Switches to the settings page and brings the row that binds the privileged task into
    /// view. The overview's state card sends people here when its readings are missing
    /// because no task exists to read them: a click has to land on the action, not on the
    /// page the action happens to be on.
    /// </summary>
    internal void OpenBackgroundAccess()
    {
        var index = PageIndex(PanelPageKind.Settings);
        if (IsDisposed || index < 0)
            return;

        SelectPage(index);
        if (_pages[index] is SettingsPage settings)
            settings.RevealTaskBinding();
    }

    /// <summary>
    /// The privileged task was just bound from the settings page. The overview's dashes were
    /// missing rights, so it asks the tray for a read at once and stops offering a binding
    /// that now exists - otherwise the strip would keep its dashes until the next page switch.
    /// </summary>
    private Action? _pendingAcPerformanceCallback;
    private Action? _replayStartupRestoreCallback;

    private Func<PerformanceProbeIntent, Task<PerformanceReadiness>>? _preparePerformance;

    internal async Task<PerformanceReadiness> PreparePerformanceAsync(PerformanceProbeIntent intent)
    {
        if (_preparePerformance is null || IsDisposed || IsSliding)
            return PerformanceReadiness.Superseded;
        var result = await _preparePerformance(intent);
        return IsDisposed || IsSliding ? PerformanceReadiness.Superseded : result;
    }

    internal void SetPowerCallbacks(Func<PerformanceProbeIntent, Task<PerformanceReadiness>> preparePerformance,
        Action pendingAcPerformance, Action replayStartupRestore)
    {
        _preparePerformance = preparePerformance;
        _pendingAcPerformanceCallback = pendingAcPerformance;
        _replayStartupRestoreCallback = replayStartupRestore;
    }

    internal void MarkPendingAcPerformanceOnCharge() => _pendingAcPerformanceCallback?.Invoke();

    internal void AnnounceBackgroundAccessBound()
    {
        _replayStartupRestoreCallback?.Invoke();
        if (_pages.Count > 0 && _pages[0] is OverviewPage overview)
            overview.OnBackgroundTaskBound();
        else
            _requestSensorRefresh();
    }

    internal Task<RefreshRateApplyOutcome> ApplyRefreshRateSetting(bool allowMultiDisplay = false)
        => _applyRefreshRate(allowMultiDisplay);

    internal Task<(RefreshRateApplyOutcome Outcome, uint Rate, IReadOnlyList<uint> Rates)> CycleRefreshRateAsync()
        => _cycleRefreshRate();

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

    internal void NotifySystemThemeChanged()
    {
        if (_pages.Count > 0 && _pages[0] is OverviewPage overview && !overview.IsDisposed)
            overview.OnSystemThemeChanged();
    }

    /// <summary>Switches to a page on a click in the overview; the navigation uses it too.</summary>
    internal void SelectPage(int index)
    {
        if (index < 0 || index >= _entries.Count)
            return;

        var button = _navButtons[index];
        if (!button.Checked)
            button.Checked = true;
        else
            ShowPage(index);
    }

    /// <summary>Switches to a page by name, for callers that must not depend on rail order.</summary>
    internal void SelectPage(PanelPageKind kind)
    {
        var index = PageIndex(kind);
        if (index >= 0)
            SelectPage(index);
    }

    /// <summary>The rail position of a page, or -1 when the page is not built on this machine.</summary>
    internal int PageIndex(PanelPageKind kind)
        => _pageIndices.TryGetValue(kind, out var index) ? index : -1;

    /// <summary>
    /// Asks the tray for a privileged sensor read. The window keeps no poll of its own:
    /// the tray already owns the single read in flight and the command slot behind it, and
    /// the answer arrives through <see cref="NotifySensorsFinished"/>.
    /// </summary>
    internal void RequestSensorRefresh() => _ = RequestSensorRefreshAsync();
    internal Task RequestSensorRefreshAsync() => _requestSensorRefresh();

    /// <summary>
    /// Called from the UI thread when the tray's sensor read has finished, whether it
    /// produced a snapshot or not: the overview page asked for it and has to stop saying
    /// that a read is under way.
    /// </summary>
    internal void NotifySensorsFinished(bool succeeded)
    {
        if (IsDisposed)
            return;

        if (IsSliding)
        {
            _sensorsFinishedPending = true;
            _sensorsFinishedSucceeded |= succeeded;
            _refreshWhenSettled = true;
            return;
        }

        if (_pages.Count > 0 && _pages[0] is OverviewPage overview)
            overview.OnSensorsFinished(succeeded);
        if (_selected > 0)
            _pages[_selected]?.RefreshState();
    }

    private void OnSensorsReconciled()
    {
        if (IsDisposed || !IsHandleCreated)
            return;

        try
        {
            BeginInvoke(() => NotifySensorsFinished(succeeded: true));
        }
        catch (InvalidOperationException)
        {
        }
    }

    private void AddNavigation()
    {
        AddNav(PanelPageKind.Overview, "Обзор", "Overview", "概览",
            PanelIcon.Overview, () => new OverviewPage(this));
        AddNav(PanelPageKind.Power, "Батарея и производительность", "Battery & performance", "电池与性能",
            PanelIcon.Battery, () => new BatteryPage(this));
        AddNav(PanelPageKind.Keyboard, "Клавиатура", "Keyboard", "键盘",
            PanelIcon.Keyboard, () => new KeyboardPage(this));
        AddNav(PanelPageKind.Touchpad, "Сенсорный ввод", "Touch", "触控",
            PanelIcon.Touch, () => new TouchpadPage(this));
        AddNav(PanelPageKind.Display, "Дисплей и цвет", "Display & colour", "显示与色彩",
            PanelIcon.Display, () => new DisplayPage(this));
        AddNav(PanelPageKind.EyeCare, "Экран и зрение", "Eye comfort", "屏幕与护眼",
            PanelIcon.Eye, () => new EyeCarePage(this));
        // The speaker presets are Nahimic profiles: without that settings key there is
        // nothing to switch, so the page is not built rather than shown empty. It sits
        // after the hardware pages and before the system group, so hiding it only moves
        // the two entries at the end of the rail.
        _audioNavInsertIndex = _entries.Count;
        _hasAudioNav = AudioController.IsSupported;
        if (_hasAudioNav)
        {
            AddNav(PanelPageKind.Audio, "Звук", "Audio", "音频",
                PanelIcon.Speaker, () => new AudioPage(this));
        }
        AddGroupSeparator();
        AddNav(PanelPageKind.HonorServices, "Службы HONOR", "HONOR services", "荣耀服务",
            PanelIcon.Honor, () => new HonorServicesPage(this));
        AddNav(PanelPageKind.Settings, "Настройки", "Settings", "设置",
            PanelIcon.Gear, () => new SettingsPage(this));
    }

    /// <summary>
    /// A hairline between groups of pages. The rail is icon-only, so the caption that
    /// used to name the group no longer fits; the line still separates the everyday
    /// settings from the system ones without clipping a word.
    /// </summary>
    private void AddGroupSeparator()
    {
        var sep = new Panel
        {
            Height = 1,
            Width = Scale(Metrics.NavSeparatorWidth),
            BackColor = AppTheme.Separator,
            Margin = new Padding(Scale(Metrics.NavRailPadding), Scale(Metrics.NavSeparatorGap), 0, Scale(Metrics.NavSeparatorGap))
        };
        sep.Paint += (_, paint) =>
        {
            paint.Graphics.Clear(AppTheme.Separator);
            PaintSharedNavPill(paint.Graphics, sep);
        };
        _sidebar.Controls.Add(sep);
    }

    /// <summary>
    /// Registers a page and its rail entry. Every page has one: the settings page used to
    /// hang off a gear in the status bar, where it competed with the update link for the
    /// narrow end of the footer.
    ///
    /// The rail holds at most nine entries (the eight fixed pages plus audio), which fits
    /// both the 620x690 panel and the shorter 470-point floating window. The pages that
    /// have no rail entry are the ones that were merged away: performance is the second
    /// card of the power page, colour modes are the second card of the display page.
    /// </summary>
    private void AddNav(
        PanelPageKind kind, string russian, string english, string chinese, PanelIcon icon,
        Func<ControlPanelPage> factory)
    {
        var index = _entries.Count;
        _entries.Add(new NavEntry(kind, L.T(russian, english, chinese), factory));
        _pages.Add(null);
        _pageIndices[kind] = index;

        var button = new NavItem(_entries[index].Title, icon, iconOnly: true)
        {
            Size = new Size(Scale(Metrics.NavItemWidth), Scale(Metrics.NavItemHeight)),
            Margin = new Padding(0, Scale(Metrics.NavItemGap), 0, Scale(Metrics.NavItemGap)),
            SharedPillPainter = PaintSharedNavPill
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
        _sidebar.Padding = new Padding(Scale(Metrics.NavRailPadding), Scale(Metrics.NavRailPaddingTop), Scale(Metrics.NavRailPadding), Scale(Metrics.Space8));
        _sidebar.BackColor = AppTheme.Sidebar;
        // Nine entries at the design height fit the 620x690 panel; the floating window is
        // shorter (470), so the rail gives back some of each entry instead of scrolling and
        // clipping the icons the way a scroll bar used to. The window's minimum height is
        // set from the same arithmetic so the rail can never be cut off.
        _sidebar.SizeChanged += (_, _) => FitRail();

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

        var rightColumn = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = AppTheme.Background,
            Margin = Padding.Empty
        };
        rightColumn.Controls.Add(_host);
        rightColumn.Controls.Add(BuildWindowActions());

        // The order of addition sets the docking: Fill is added first and takes
        // the remainder after the side panels. Keeping window actions in a thin
        // top strip of the right column only lets the sidebar run full height while
        // keeping the scrollbar and scrolled text clear of the pin/close buttons.
        Controls.Add(rightColumn);
        Controls.Add(separator);
        Controls.Add(sidebarPanel);
        if (!_docked)
        {
            AttachFloatingDrag(_sidebar);
            AttachFloatingDrag(sidebarPanel);
            AttachFloatingDrag(separator);
        }
    }

    protected override void OnClientSizeChanged(EventArgs eventArgs)
    {
        base.OnClientSizeChanged(eventArgs);
        UpdateDensity();
    }

    private void UpdateDensity()
    {
        if (_scale <= 0f || IsDisposed)
            return;

        var next = Metrics.ResolvePanelDensity((int)Math.Round(ClientSize.Height / _scale), _density);
        if (next == _density)
            return;

        _density = next;
        LayoutTopBar();
        foreach (var page in _pages)
        {
            if (page is not null && !page.IsDisposed)
                page.ApplyDensity(next);
        }
    }

    /// <summary>
    /// Compact top-right cluster carrying everything that acts on the window itself - the
    /// available update, the always-on-top pin and the close button - anchored directly
    /// over the empty right side of the page header so the sidebar and page content start
    /// at the top edge without a blank strip.
    /// </summary>
    private Panel BuildWindowActions()
    {
        _windowActions.Dock = DockStyle.Top;
        _windowActions.BackColor = AppTheme.Background;
        _windowActions.Padding = Padding.Empty;
        _windowActions.Margin = Padding.Empty;

        _pageTitleLabel.Font = AppTheme.TitleFont;
        _pageTitleLabel.ForeColor = AppTheme.Foreground;
        _pageTitleLabel.BackColor = AppTheme.Background;
        _pageTitleLabel.AutoSize = false;
        _pageTitleLabel.AutoEllipsis = true;
        _pageTitleLabel.UseMnemonic = false;
        _pageTitleLabel.TextAlign = ContentAlignment.TopLeft;
        _pageTitleLabel.Height = TitleLineHeight();
        _pageTitleLabel.Location = new Point(Scale(Metrics.PagePaddingX), Scale(Metrics.NavRailPaddingTop));
        _pageTitleLabel.Margin = Padding.Empty;

        _actionCluster.Height = Scale(Metrics.TopBarActionHeight);
        _actionCluster.BackColor = AppTheme.Background;
        _actionCluster.Padding = Padding.Empty;
        _actionCluster.Margin = Padding.Empty;

        // The cluster belongs to the window rather than to a page, so the pin that decides
        // whether the window stays above others lives here: it stays findable whatever page
        // is open, and the popup it describes is one surface.
        //
        // It is an icon button rather than a labelled check box. The old row drew the pin
        // twice - once as the icon in front of the caption and once as the box with the tick
        // - and the caption took the width that the update link needs when the window is
        // narrowed. The state is carried by the accent colour of the icon, and the name
        // comes from the tooltip.
        var topMostText = L.T("Поверх окон", "Always on top", "窗口置顶");
        _topMostToggle.Icon = PanelIcon.PinTop;
        _topMostToggle.Variant = ActionButtonVariant.Icon;
        _topMostToggle.BackColor = AppTheme.Background;
        _topMostToggle.Dock = DockStyle.Right;
        _topMostToggle.Width = Scale(Metrics.TopBarPinWidth);
        _topMostToggle.Margin = Padding.Empty;
        _topMostToggle.Active = _topMost;
        _topMostToggle.AccessibleName = topMostText;
        _navTooltip.SetToolTip(_topMostToggle, topMostText);
        _topMostToggle.Click += (_, _) => SetTopMost(!_topMost);

        var closeText = L.T("Закрыть", "Close", "关闭");
        var closeButton = new FlatActionButton
        {
            Icon = PanelIcon.Close,
            Variant = ActionButtonVariant.Icon,
            AccessibleName = closeText,
            BackColor = AppTheme.Background,
            Dock = DockStyle.Right,
            Width = Scale(Metrics.CloseButtonWidth),
            Margin = Padding.Empty
        };
        _navTooltip.SetToolTip(closeButton, closeText);
        closeButton.Click += (_, _) => Close();

        // The update prompt is a link, not a button: it points at something, so it underlines
        // itself under the pointer. Its width is measured from the text when the text is set,
        // because the three languages write it at different lengths and a fixed column would
        // either clip the longest or push the pin away from the text in the shortest.
        _updateLink.Variant = ActionButtonVariant.Link;
        _updateLink.Dock = DockStyle.Right;
        _updateLink.Font = AppTheme.LegendFont;
        _updateLink.BackColor = AppTheme.Background;
        _updateLink.Margin = Padding.Empty;
        _updateLink.Visible = false;
        _updateLink.Click += (_, _) =>
        {
            if (ApplicationUpdateWatcher.Available is { } update)
                InstallApplicationUpdate(update);
        };

        // The spacers are controls rather than Margins: a Margin is ignored on a docked
        // control.
        _updateGap = TopBarSpacer();
        var pinGap = TopBarSpacer();

        // Docking is resolved from the last added control backwards, so the close button is
        // added last and sits against the right edge, the pin to its left and the update
        // link left of that.
        _actionCluster.Controls.Add(_updateLink);
        _actionCluster.Controls.Add(_updateGap);
        _actionCluster.Controls.Add(_topMostToggle);
        _actionCluster.Controls.Add(pinGap);
        _actionCluster.Controls.Add(closeButton);

        _windowActions.Controls.Add(_pageTitleLabel);
        _windowActions.Controls.Add(_actionCluster);
        _windowActions.Resize += (_, _) => LayoutTopBar();

        if (!_docked)
        {
            AttachFloatingDrag(_windowActions);
            AttachFloatingDrag(_pageTitleLabel);
            AttachFloatingDrag(_actionCluster, allowTopResize: false);
            AttachFloatingDrag(_updateGap, allowTopResize: false);
            AttachFloatingDrag(pinGap, allowTopResize: false);
        }

        RefreshUpdateLink();
        LayoutTopBar();
        return _windowActions;
    }

    private void LayoutTopBar()
    {
        if (_windowActions.IsDisposed || _pageTitleLabel.IsDisposed || _actionCluster.IsDisposed)
            return;

        var firstNav = _navButtons.Count > 0 ? _navButtons[0] : null;
        var navCenterY = firstNav is not null && firstNav.Height > 0
            ? firstNav.Top + firstNav.Height / 2
            : Scale(Metrics.NavRailPaddingTop + Metrics.NavItemGap + Metrics.NavItemHeight / 2);
        // Align the title glyph midpoint with the first sidebar icon (logo), not its outer button edge.
        var titleTop = Math.Max(Scale(Metrics.Space4), navCenterY - Scale(Metrics.TitleInkCenterOffset));
        var bottomGap = Scale(_density == PanelDensity.Compact
            ? Metrics.TopBarTitleBottomCompact
            : Metrics.TopBarTitleBottom);
        // Font.Height uses the DPI where the static font was created; the title is drawn on
        // this window's HDC, so measure its line height at the target monitor scale instead.
        var titleHeight = TitleLineHeight();
        var desiredHeight = Math.Max(
            Scale(Metrics.TopBarHeight),
            titleTop + titleHeight + bottomGap);
        if (_windowActions.Height != desiredHeight)
            _windowActions.Height = desiredHeight;

        var showUpdateLink = _updateGap is { Visible: true };
        var clusterWidth = Scale(Metrics.TopBarPinWidth)
            + Scale(Metrics.TopBarItemGap)
            + Scale(Metrics.CloseButtonWidth);
        if (showUpdateLink)
            clusterWidth += _updateLink.Width + Scale(Metrics.TopBarItemGap);

        var rightPad = Scale(Metrics.TopBarPadding);
        var clusterLeft = Math.Max(0, _windowActions.ClientSize.Width - rightPad - clusterWidth);
        _actionCluster.SetBounds(
            clusterLeft,
            Scale(Metrics.TopBarPadding),
            clusterWidth,
            Scale(Metrics.TopBarActionHeight));
        _actionCluster.PerformLayout();

        var titleLeft = Scale(Metrics.PagePaddingX);
        var titleWidth = Math.Max(
            Scale(Metrics.MinLabelWidth),
            clusterLeft - Scale(Metrics.Space8) - titleLeft);
        _pageTitleLabel.SetBounds(titleLeft, titleTop, titleWidth, titleHeight);
    }

    private int TitleLineHeight()
        => ResolveTitleLineHeight(AppTheme.TitleFont, _scale);

    internal static int ResolveTitleLineHeight(Font font, float scale)
        => (int)Math.Ceiling(font.GetHeight(96F * Math.Max(1F, scale)));

    /// <summary>A blank run of the window-action cluster that keeps two items apart.</summary>
    private Panel TopBarSpacer()
        => new()
        {
            Dock = DockStyle.Right,
            Width = Scale(Metrics.TopBarItemGap),
            BackColor = AppTheme.Background
        };

    internal void AttachFloatingDrag(Control surface, bool allowTopResize = true)
    {
        var resizeGrip = Scale(Metrics.FloatingResizeGrip);
        surface.MouseMove += (_, eventArgs) =>
        {
            var target = allowTopResize && eventArgs.Y < resizeGrip ? Cursors.SizeNS : Cursors.Default;
            if (surface.Cursor != target)
                surface.Cursor = target;
        };
        surface.MouseLeave += (_, _) =>
        {
            if (surface.Cursor != Cursors.Default)
                surface.Cursor = Cursors.Default;
        };
        surface.MouseDown += (_, eventArgs) =>
        {
            if (eventArgs.Button != MouseButtons.Left)
                return;

            ReleaseCapture();
            var hitTest = allowTopResize && eventArgs.Y < resizeGrip ? HtTop : HtCaption;
            NativeMethods.SendMessage(Handle, WmNcLButtonDown, new IntPtr(hitTest), IntPtr.Zero);
        };
    }

    /// <summary>
    /// Keeps every rail entry at the design height while there is room for it, and shares
    /// what there is when there is not: the floating window is 470 points tall, which is
    /// shorter than nine entries at 40 points plus their gaps and the group separator. Shrinking
    /// the entries keeps the icons whole; letting the rail scroll would narrow it and clip
    /// them, which is what the rail looked like before the centered panel grew taller.
    /// </summary>
    private void FitRail()
    {
        if (_fittingRail || _sidebar.IsDisposed)
            return;

        var items = _navButtons.Cast<Control>().ToList();
        if (items.Count == 0)
            return;

        var separators = _sidebar.Controls.Cast<Control>()
            .Where(control => items.All(item => !ReferenceEquals(item, control)))
            .Sum(control => control.Height + control.Margin.Vertical);
        var available = _sidebar.ClientSize.Height - _sidebar.Padding.Vertical - separators;
        if (available <= 0)
            return;

        var gap = Scale(Metrics.NavItemGap) * 2;
        var height = Math.Clamp(
            available / items.Count - gap,
            Scale(Metrics.NavItemMinHeight),
            Scale(Metrics.NavItemHeight));
        if (items.All(item => item.Height == height))
            return;

        _fittingRail = true;
        try
        {
            foreach (var item in items)
                item.Height = height;
        }
        finally
        {
            _fittingRail = false;
        }
        LayoutTopBar();
    }

    /// <summary>
    /// Switches the panel above other windows and remembers the choice. Called by
    /// the pin in the top strip and by the settings switch, so the two cannot disagree.
    /// </summary>
    internal void SetTopMost(bool value)
    {
        if (IsDisposed)
            return;

        _topMost = value;
        HardwareSettings.ControlPanelTopMost = value;
        // The window itself follows the choice only when it can: a docked panel that is
        // sliding is deliberately an ordinary window, and the new value is applied when it
        // settles (ResumeTopMost).
        if (!_topMostSuspended)
            TopMost = value;
        _topMostToggle.Active = value;
        // The switch on the settings page shows the same value: it can be changed from
        // here, from the tray menu and from that page, and all three have to agree.
        if (_selected >= 0)
            _pages[_selected]?.RefreshState();
        if (value && !_topMostSuspended)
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
    /// <summary>
    /// Restores the vertical scroll offset of the currently selected page after the form
    /// has been rebuilt for an appearance or monitor DPI change.
    /// </summary>
    internal void RestorePageScroll(int scrollOffset)
    {
        if (IsDisposed || scrollOffset <= 0 || _selected < 0 || _pages[_selected] is not { } page)
            return;

        page.PerformLayout();
        page.AutoScrollPosition = new Point(0, scrollOffset);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (TryResolvePageShortcut(keyData, _selected, _entries.Count, out var targetIndex))
        {
            SelectPage(targetIndex);
            return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    /// <summary>
    /// Maps global control-panel navigation shortcuts (<c>Ctrl+Tab</c>, <c>Ctrl+Shift+Tab</c>,
    /// and <c>Ctrl</c>/<c>Alt + 1..9</c>) onto a 0-based rail index.
    /// </summary>
    internal static bool TryResolvePageShortcut(
        Keys keyData, int selectedIndex, int pageCount, out int targetIndex)
    {
        targetIndex = -1;
        if (pageCount <= 0)
            return false;

        if (keyData == (Keys.Control | Keys.Tab))
        {
            targetIndex = selectedIndex < 0 ? 0 : (selectedIndex + 1) % pageCount;
            return true;
        }

        if (keyData == (Keys.Control | Keys.Shift | Keys.Tab))
        {
            targetIndex = selectedIndex < 0 ? pageCount - 1 : (selectedIndex - 1 + pageCount) % pageCount;
            return true;
        }

        var modifiers = keyData & Keys.Modifiers;
        if (modifiers is not (Keys.Control or Keys.Alt))
            return false;

        var keyCode = keyData & Keys.KeyCode;
        var digitIndex = keyCode switch
        {
            >= Keys.D1 and <= Keys.D9 => keyCode - Keys.D1,
            >= Keys.NumPad1 and <= Keys.NumPad9 => keyCode - Keys.NumPad1,
            _ => -1
        };
        if (digitIndex < 0 || digitIndex >= pageCount)
            return false;

        targetIndex = digitIndex;
        return true;
    }

    internal void RebuildForAppearanceChange() => BeginRebuild();

    internal static bool CanRunPendingReopen(bool disposed, bool hiding, bool closeAllowed, bool visible)
        => !disposed && !hiding && !closeAllowed && visible;

    private void BeginRebuild(PanelPageKind? targetKind = null)
    {
        if (IsDisposed || _reopenPending)
            return;

        _reopenPending = true;
        var kind = targetKind ?? (_selected >= 0 && _selected < _entries.Count
            ? _entries[_selected].Kind
            : PanelPageKind.Overview);
        var targetScreen = IsHandleCreated ? Screen.FromHandle(Handle) : Screen.FromControl(this);
        var scrollOffset = _selected >= 0 && _pages[_selected] is { } page
            ? -page.AutoScrollPosition.Y
            : 0;
        try
        {
            BeginInvoke(() =>
            {
                _reopenPending = false;
                if (!CanRunPendingReopen(IsDisposed, IsHiding, _closeAllowed, Visible))
                    return;
                _reopen(kind, scrollOffset, targetScreen);
            });
        }
        catch (InvalidOperationException)
        {
            _reopenPending = false;
        }
    }

    private void RequestAudioSupportRefresh()
    {
        if (IsDisposed)
            return;

        // Mark pending before checking IsHandleCreated so a background resolution racing with
        // handle creation is always picked up by OnHandleCreated, OnShown, or FinishSlide.
        Volatile.Write(ref _audioRefreshPending, 1);
        if (!IsHandleCreated)
            return;

        QueueAudioSupportDrain();
    }

    private void QueueAudioSupportDrain()
    {
        if (IsDisposed || !IsHandleCreated)
            return;

        try
        {
            BeginInvoke(DrainPendingAudioSupportRefresh);
        }
        catch (InvalidOperationException)
        {
        }
    }

    private void DrainPendingAudioSupportRefresh()
    {
        if (IsDisposed || _reopenPending || IsSliding)
            return;

        if (Interlocked.Exchange(ref _audioRefreshPending, 0) == 0)
            return;

        ApplyAudioSupportRefresh();
    }

    private void RequestTouchpadCapabilitiesRefresh()
    {
        if (IsDisposed)
            return;

        // Mark pending before checking IsHandleCreated so a reply racing with handle
        // creation is picked up by OnHandleCreated, OnShown or FinishSlide.
        Volatile.Write(ref _touchpadCapabilitiesRefreshPending, 1);
        if (!IsHandleCreated)
            return;

        QueueTouchpadCapabilitiesDrain();
    }

    private void QueueTouchpadCapabilitiesDrain()
    {
        if (IsDisposed || !IsHandleCreated)
            return;

        try
        {
            BeginInvoke(DrainPendingTouchpadCapabilitiesRefresh);
        }
        catch (InvalidOperationException)
        {
        }
    }

    private void DrainPendingTouchpadCapabilitiesRefresh()
    {
        if (IsDisposed || _reopenPending || IsSliding)
            return;

        if (Interlocked.Exchange(ref _touchpadCapabilitiesRefreshPending, 0) == 0)
            return;

        // Only the touchpad page shows the gated switches; a page that is not on screen
        // reads the bitmap again in its own RefreshState when selected.
        if (_selected > 0 && _selected < _pages.Count && _pages[_selected] is TouchpadPage page)
            page.RefreshState();
    }

    private void ApplyAudioSupportRefresh()
    {
        if (IsDisposed || _reopenPending)
            return;

        var hasMic = MicrophoneSceneController.CachedBackend != MicrophoneBackendKind.None;
        var hasCallNoise = CallNoiseReductionController.CachedBackend != CallNoiseReductionBackendKind.None;
        var hasSpeaker = SpeakerEffectController.HasRegistryBackend || DtsAudioRpc.IsConfirmedAvailable;
        var hasAudio = hasMic || hasCallNoise || hasSpeaker;

        // CU-06: rebuild when availability changes in either direction so losing the last
        // backend withdraws the Audio navigation item instead of leaving a dead page behind.
        if (hasAudio != _hasAudioNav)
        {
            var currentKind = _selected >= 0 && _selected < _entries.Count
                ? _entries[_selected].Kind
                : PanelPageKind.Overview;
            BeginRebuild(!hasAudio && currentKind == PanelPageKind.Audio
                ? PanelPageKind.Overview
                : currentKind);
            return;
        }

        var audioPage = _pages.OfType<AudioPage>().FirstOrDefault();
        if (audioPage is null
            || (audioPage.HasMicrophoneCard == hasMic
                && audioPage.HasCallNoiseCard == hasCallNoise
                && audioPage.HasSpeakerCard == hasSpeaker))
            return;

        var index = _pages.IndexOf(audioPage);
        if (index < 0)
            return;

        var wasSelected = _selected == index;
        _host.Controls.Remove(audioPage);
        audioPage.Dispose();
        _pages[index] = null;
        if (wasSelected)
        {
            _selected = -1;
            ShowPage(index);
        }
    }

    /// <summary>
    /// Shows or hides the update link in the top strip and sizes it to its own text: it
    /// shares the strip with the pin and the close button, so a fixed column would clip the
    /// longest of the three languages. Only an available update makes it visible; without
    /// one, the strip stays blank from the pin leftwards and the window drags from there.
    /// </summary>
    private void RefreshUpdateLink()
    {
        if (IsDisposed)
            return;

        if (ApplicationUpdateWatcher.Available is not { } update)
        {
            _updateLink.Visible = false;
            UpdateWindowActionsLayout(showUpdateLink: false);
            return;
        }

        _updateLink.Text = string.Format(
            L.T("Обновить до {0}", "Update to {0}", "更新到 {0}"),
            update.Version.ToString(3));
        using (var graphics = _updateLink.CreateGraphics())
        {
            _updateLink.Width =
                TextRenderer.MeasureText(
                    graphics,
                    _updateLink.Text,
                    _updateLink.Font,
                    new Size(int.MaxValue, 0),
                    TextFormatFlags.NoPrefix).Width
                + Scale(Metrics.Space8);
        }
        _updateLink.Visible = true;
        // A running download makes the same link pointless - the settings card owns the
        // progress now - and pressing it twice must not start the transfer twice.
        _updateLink.Enabled = !ApplicationUpdateService.IsApplying;
        UpdateWindowActionsLayout(showUpdateLink: true);
    }

    private void UpdateWindowActionsLayout(bool showUpdateLink)
    {
        if (_updateGap is not null)
            _updateGap.Visible = showUpdateLink;

        LayoutTopBar();
    }

    private void RequestUpdateLinkRefresh()
    {
        if (IsDisposed || !IsHandleCreated)
            return;

        try
        {
            // Both the check and the download report from a background thread.
            BeginInvoke(RefreshUpdateLink);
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
                RestoreSelection();
                return;
            }

            // SetWindowTheme sends WM_THEMECHANGED. Apply it while the new page is hidden
            // so its native scroll bars do not repaint with a new theme after it is shown.
            page.Visible = false;
            WindowChrome.ApplyScrollBars(page);
            _host.Controls.Add(page);
            if (_host.IsHandleCreated)
                _ = page.Handle;
            _pages[index] = page;
        }

        if (_selected == index)
        {
            page.RefreshState();
            return;
        }

        var previousSelected = _selected;
        _selected = index;
        _pageTitleLabel.Text = _entries[index].Title;
        foreach (Control control in _host.Controls)
            control.Visible = false;
        page.Visible = true;
        // Start the rail transition after the target page is ready so first-time construction
        // never consumes the animation's opening frames, and failed builds never animate.
        StartNavIndicatorTransition(previousSelected, index);
        page.RefreshState();

        // The overview always shows current values: it is visible only while
        // selected, but after an action on another page it must be fresh.
        if (index != 0)
            RefreshOverview();
    }

    private Motion.NavPillSpan GetNavPillBounds(NavItem item)
    {
        var insetY = Scale(Metrics.NavAccentBarInsetY);
        var width = Math.Max(2, Scale(Metrics.NavAccentBarWidth));
        var top = item.Top + insetY;
        var bottom = item.Top + Math.Max(insetY + width, item.Height - insetY);
        return new Motion.NavPillSpan(top, bottom);
    }

    private void StartNavIndicatorTransition(int fromIndex, int toIndex)
    {
        _navToItem = _navButtons[toIndex];
        if (IsDisposed || !IsHandleCreated || !Visible || fromIndex < 0 || fromIndex == toIndex
            || fromIndex >= _navButtons.Count || !Motion.AnimationsEnabled)
        {
            FinishNavIndicatorTransition();
            return;
        }

        _navFrom = _navAnimActive ? _navCurrent : GetNavPillBounds(_navButtons[fromIndex]);
        _navCurrent = _navFrom;
        _navClock = default;
        _navAnimActive = true;
        // A third click can leave more than two items partially highlighted.
        foreach (var item in _navButtons)
            item.BeginSelectionFade();
        _navAnimator.Start();
    }

    private void OnNavSlideFrame(long elapsed)
    {
        if (!_navAnimActive || IsDisposed || !Visible || _navToItem is null || _navToItem.IsDisposed)
        {
            FinishNavIndicatorTransition();
            return;
        }

        var time = _navClock.Advance(elapsed);
        if (time >= Motion.NavIndicatorMilliseconds)
        {
            FinishNavIndicatorTransition();
            return;
        }

        var target = GetNavPillBounds(_navToItem);
        var previous = _navCurrent;
        _navCurrent = Motion.ComputeNavPillSpan(
            _navFrom.Top, _navFrom.Bottom, target.Top, target.Bottom,
            (double)time / Motion.NavIndicatorMilliseconds);
        var fade = Math.Min(1d, (double)time / Motion.NavSelectionFadeMilliseconds);
        foreach (var item in _navButtons)
            item.SetSelectionProgress(ReferenceEquals(item, _navToItem), fade);

        // Invalidate one continuous strip including all intersecting child windows.
        var top = (int)Math.Floor(Math.Min(previous.Top, _navCurrent.Top)) - 2;
        var bottom = (int)Math.Ceiling(Math.Max(previous.Bottom, _navCurrent.Bottom)) + 2;
        var x = _navToItem.Left + Scale(Metrics.NavAccentBarInsetX);
        var width = Math.Max(2, Scale(Metrics.NavAccentBarWidth));
        _sidebar.Invalidate(new Rectangle(x - 2, top, width + 4, bottom - top), invalidateChildren: true);
    }

    private void FinishNavIndicatorTransition()
    {
        _navAnimator.Stop();
        _navAnimActive = false;
        if (IsDisposed || _sidebar.IsDisposed)
            return;

        foreach (var item in _navButtons)
            item.SetSelectionProgress(ReferenceEquals(item, _navToItem), 1d);
        // Also clear any part of the old span left in a gap or on the separator.
        _sidebar.Invalidate(invalidateChildren: true);
    }

    private void PaintSharedNavPill(Graphics graphics, Control target)
    {
        if (_navToItem is null || (!_navAnimActive && !ReferenceEquals(target, _navToItem)))
            return;

        var span = _navAnimActive ? _navCurrent : GetNavPillBounds(_navToItem);
        var offsetY = ReferenceEquals(target, _sidebar) ? 0F : -target.Top;
        var offsetX = ReferenceEquals(target, _sidebar) ? 0F : -target.Left;
        var localTop = span.Top + offsetY;
        if (span.Bottom + offsetY <= 0F || localTop >= target.Height)
            return;

        var x = _navToItem.Left + Scale(Metrics.NavAccentBarInsetX);
        var width = Math.Max(2, Scale(Metrics.NavAccentBarWidth));
        var rect = new RectangleF(x + offsetX, localTop, width, span.Bottom - span.Top);
        var previousMode = graphics.SmoothingMode;
        graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var brush = new SolidBrush(AppTheme.Accent);
        using var path = FlatPaint.RoundedRect(rect, width / 2F);
        graphics.FillPath(brush, path);
        graphics.SmoothingMode = previousMode;
    }

    /// <summary>
    /// Puts the navigation back in step with the page that is actually on screen after a
    /// page failed to build: the failed item would stay lit while the previous page was
    /// still shown, and clicking it again would do nothing because it is already checked.
    /// </summary>
    private void RestoreSelection()
    {
        if (_selected >= 0 && _selected < _navButtons.Count)
        {
            _navButtons[_selected].Checked = true;
            return;
        }

        // Before the first page was built there is no previous selection to restore; clear the
        // failed button so clicking it again raises CheckedChanged instead of looking selected.
        foreach (var button in _navButtons)
            button.Checked = false;
    }

    internal void RefreshCurrentAndOverview()
    {
        if (IsDisposed || _selected < 0)
            return;

        if (IsSliding)
        {
            _refreshWhenSettled = true;
            return;
        }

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
        // An activation arrives while the panel is still rising - Show raises it before the
        // slide has gone anywhere. Everything below reads the hardware, and on a window that
        // was built a moment ago it has just been read; FinishSlide repeats it once the panel
        // is in place, so nothing is lost by waiting.
        if (IsSliding)
        {
            _refreshWhenSettled = true;
            return;
        }

        RefreshCurrentAndOverview();
        if (AppTheme.RefreshFromSystem())
            BeginRebuild();
    }

    private void OnDisplayTopologyChanged()
    {
        if (IsDisposed || !IsHandleCreated)
            return;
        try
        {
            BeginInvoke(() =>
            {
                if (IsDisposed || IsSliding || !Visible)
                    return;
                if (_selected >= 0 && _pages[_selected] is DisplayPage display)
                    display.RefreshState();
                RefreshOverview();
            });
        }
        catch (InvalidOperationException) when (IsDisposed || !IsHandleCreated) { }
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs eventArgs)
    {
        if (IsDisposed || !IsHandleCreated)
            return;

        try
        {
            BeginInvoke(async () =>
            {
                // CU-04: refresh BatteryPage immediately on AC/battery transitions.
                if (!IsDisposed && _selected >= 0 && _pages[_selected] is BatteryPage)
                    _pages[_selected]!.RefreshState();
                // Wait briefly for the display driver to settle before re-reading the rate.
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
