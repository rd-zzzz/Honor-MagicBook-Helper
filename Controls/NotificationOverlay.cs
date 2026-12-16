using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace HonorMagicBookHelper;

/// <summary>
/// A pop-up card at the centre of the screen - a replacement for the <see cref="NotifyIcon"/> balloon.
///
/// In Windows 11 the shell balloon (Shell_NotifyIcon with NIF_INFO) turns into a
/// system notification, but a second message does not replace the first: the shell
/// keeps a queue and shows the next one only once the previous one's
/// time is up. The microphone and camera keys get pressed one after another, and the second
/// card arrived several seconds late. Our own window solves this differently:
/// there is one card, a new message overwrites its text, restores
/// the opacity and extends the display.
///
/// The position and translucency repeat HONOR's on-screen indicator: the reaction to
/// a function key is visible centred horizontally and nearer the bottom of the
/// screen, in the same place the old OSD showed it. The text is one short line,
/// as with that one too, so the width is computed from the label.
///
/// The window does not take focus (WS_EX_NOACTIVATE) and does not appear in the taskbar
/// or the Alt+Tab list, so typing in the active application is not disturbed.
/// </summary>
internal sealed class NotificationOverlay : Form
{
    // The label is larger than the system font: the card is read in peripheral vision and from a distance,
    // not examined up close.
    private const float TitleFontScale = 1.35f;
    // The vertical position repeats HONOR's former indicator: horizontally
    // centred, but noticeably below the middle - nearer the bottom of the screen,
    // where it is caught in peripheral vision and does not cover the window content.
    private const double VerticalBias = 0.86;
    private const int HoldMilliseconds = 3_000;
    private const int FadeIntervalMilliseconds = 15;
    private const int FadeInDurationMilliseconds = 90;
    // Fade from ShownOpacity to zero over this long, driven by elapsed time rather than a fixed
    // opacity step per tick.
    private const int FadeOutDurationMilliseconds = 150;
    // Translucency as in HONOR's former indicator: the card is readable, but
    // the content of the window underneath shows through it.
    private const double ShownOpacity = 0.90;

    private enum FadePhase
    {
        None,
        FadingIn,
        FadingOut
    }

    // WS_EX_NOACTIVATE and WS_EX_TOOLWINDOW: the window does not activate and does not
    // clutter the task switcher.
    private const int WsExNoActivate = 0x08000000;
    private const int WsExToolWindow = 0x00000080;

    private static NotificationOverlay? _current;

    private readonly Font _titleFont;
    private readonly Label _titleLabel;
    private readonly PanelIconView _iconView;
    private readonly System.Windows.Forms.Timer _holdTimer;
    private readonly System.Windows.Forms.Timer _fadeTimer;
    private long _fadeStartTimestamp;
    private FadePhase _fadePhase;
    private double _fadeFromOpacity;
    private Size _lastRegionSize;
    private readonly float _scale;
    private readonly Screen _screen;
    // Whether the current message carries an icon. Kept separately from _iconView.Visible:
    // the Visible getter reports the *effective* visibility, and while the card is hidden -
    // which is exactly when Present lays it out - a child of a hidden form reads false even
    // after its own Visible was set. The icon then got no gutter, was never positioned, and
    // stayed at 0,0: clipped by the rounded corner on a single line, hidden behind the text
    // on two.
    private bool _hasIcon;

    /// <summary>
    /// Shows the card, replacing the previous one. false - the card could not be
    /// created, and the caller falls back to the shell balloon. The icon is optional:
    /// a message that is a sentence rather than a state of a device passes none.
    /// </summary>
    internal static bool TryPresent(string title, PanelIcon? icon = null)
    {
        NotificationOverlay? overlay = null;
        try
        {
            overlay = _current;
            // The card is laid out in physical pixels for one monitor. A card built for a
            // screen of another scale would be twice the size it should be, so it is
            // replaced instead of being stretched.
            if (overlay is { IsDisposed: false } && !overlay.Fits(Screen.FromPoint(Cursor.Position)))
            {
                overlay.Dispose();
                overlay = null;
                _current = null;
            }

            if (overlay is null || overlay.IsDisposed)
                _current = overlay = new NotificationOverlay();

            overlay.Present(title, icon);
            return true;
        }
        catch (Exception exception)
        {
            AppLog.Error("Notification overlay failed", exception);
            // Show() may have managed to create the window before the exception - otherwise it would
            // be left hanging on screen without a reference.
            if (ReferenceEquals(_current, overlay))
                _current = null;
            try
            {
                overlay?.Hide();
                overlay?.Dispose();
            }
            catch (ObjectDisposedException)
            {
            }
            return false;
        }
    }

    /// <summary>Closes the card when the application exits.</summary>
    internal static void Shutdown()
    {
        var overlay = _current;
        _current = null;
        if (overlay is null)
            return;

        try
        {
            overlay.Dispose();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private NotificationOverlay()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        // A card whose text grew must repaint the whole surface, not only the strip that was
        // newly exposed: the hairline border is drawn at the current edge, and the previous one
        // stayed behind inside the wider card. A message one character longer than the last left
        // a second right edge - the card looked like it had a piece tacked on.
        SetStyle(ControlStyles.ResizeRedraw, true);
        BackColor = Color.FromArgb(32, 32, 32);
        ForeColor = Color.White;
        // The card is laid out in physical pixels, so the design points need the DPI of the
        // monitor it appears on - the same factor the control panel computes for itself. A
        // card is cheap to build, and one built for another monitor is thrown away in
        // TryPresent rather than stretched.
        _screen = Screen.FromPoint(Cursor.Position);
        using (var graphics = CreateGraphics())
            _scale = WindowDpi.ScaleOf(_screen) ?? Math.Max(1F, graphics.DpiX / 96F);
        Size = new Size(Scale(Metrics.NotificationMaxWidth), Scale(Metrics.NotificationInitialHeight));

        var baseFont = SystemFonts.MessageBoxFont ?? SystemFonts.DefaultFont;
        _titleFont = new Font(baseFont.FontFamily, baseFont.Size * TitleFontScale, FontStyle.Bold);
        var iconSize = Math.Max(Scale(Metrics.IconTile), _titleFont.Height);

        _iconView = new PanelIconView(PanelIcon.Overview)
        {
            Size = new Size(iconSize, iconSize),
            ForeColor = Color.White,
            BackColor = BackColor,
            Visible = false
        };
        Controls.Add(_iconView);

        _titleLabel = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(Scale(Metrics.NotificationMaxWidth) - 2 * Scale(Metrics.NotificationPadding), 0),
            Font = _titleFont,
            ForeColor = Color.White,
            BackColor = Color.Transparent,
            UseCompatibleTextRendering = false,
            TextAlign = ContentAlignment.MiddleLeft
        };
        Controls.Add(_titleLabel);

        _holdTimer = new System.Windows.Forms.Timer { Interval = HoldMilliseconds };
        _holdTimer.Tick += OnHoldTimerTick;
        _fadeTimer = new System.Windows.Forms.Timer { Interval = FadeIntervalMilliseconds };
        _fadeTimer.Tick += OnFadeTimerTick;

        // The card must not capture the mouse: clicking it closes it
        // early, but it does not get in the way of working underneath.
        Click += OnCardClick;
        _titleLabel.Click += OnCardClick;
        _iconView.Click += OnCardClick;
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= WsExNoActivate | WsExToolWindow;
            return parameters;
        }
    }

    protected override void OnPaint(PaintEventArgs paint)
    {
        base.OnPaint(paint);
        // The card is translucent and floats above arbitrary content, so its edge needs a
        // hairline: without one the rounded outline simply dissolves into whatever is behind it.
        paint.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(Color.FromArgb(64, 255, 255, 255));
        using var path = CreateCardPath(1);
        paint.Graphics.DrawPath(pen, path);
    }

    private int Scale(int value) => (int)Math.Round(value * _scale);

    // The card belongs to the monitor under the pointer: that is where PositionCard puts it.
    private bool Fits(Screen screen)
        => WindowDpi.ScaleOf(screen) is not { } scale || Math.Abs(scale - _scale) < 0.01F;

    private void Present(string title, PanelIcon? icon)
    {
        _holdTimer.Stop();
        _fadeTimer.Stop();

        var wasVisible = Visible;
        _titleLabel.Text = title;
        _hasIcon = icon.HasValue;
        _iconView.Visible = _hasIcon;
        if (icon is { } value)
            _iconView.Icon = value;
        LayoutCard();

        PositionCard();
        var shouldFadeIn = SystemInformation.UIEffectsEnabled && (!wasVisible || Opacity < ShownOpacity - 0.01);
        if (shouldFadeIn)
        {
            if (!wasVisible)
            {
                Opacity = 0;
                Show();
            }
            _fadeFromOpacity = Opacity;
            _fadePhase = FadePhase.FadingIn;
            _fadeStartTimestamp = Stopwatch.GetTimestamp();
            _fadeTimer.Start();
        }
        else
        {
            _fadePhase = FadePhase.None;
            Opacity = ShownOpacity;
            if (!wasVisible)
                Show();
        }

        _holdTimer.Start();
    }

    // The Label computes the card size itself: PreferredSize accounts both for wrapping at
    // the MaximumSize boundary and for the real font metrics. Manual MeasureText
    // disagreed with rendering on mixed strings (Cyrillic with Latin,
    // CJK characters with "Hz") and cut off the tail.
    private void LayoutCard()
    {
        var padding = Scale(Metrics.NotificationPadding);
        var iconWidth = _hasIcon ? _iconView.Width + Scale(Metrics.NotificationIconGap) : 0;
        _titleLabel.MaximumSize = new Size(Scale(Metrics.NotificationMaxWidth) - 2 * padding - iconWidth, 0);

        var content = _titleLabel.PreferredSize;
        _titleLabel.Location = new Point(padding + iconWidth, padding);
        if (_hasIcon)
            _iconView.Location = new Point(padding, padding + Math.Max(0, (content.Height - _iconView.Height) / 2));

        ClientSize = new Size(
            Math.Min(Scale(Metrics.NotificationMaxWidth), content.Width + iconWidth + 2 * padding),
            content.Height + 2 * padding);
        ApplyRoundedRegion();
    }

    private void ApplyRoundedRegion()
    {
        if (ClientSize == _lastRegionSize && Region is not null)
            return;

        _lastRegionSize = ClientSize;
        using var path = CreateCardPath(0);
        var previous = Region;
        Region = new Region(path);
        previous?.Dispose();
    }

    /// <summary>
    /// The outline of the card, shared by the window region and the hairline: two radii that
    /// drift apart show up as a border that is cut off at the corners.
    /// </summary>
    private GraphicsPath CreateCardPath(int inset)
    {
        var radius = Math.Max(1, Math.Min(ClientSize.Height / 2, Scale(Metrics.NotificationRadius)) - inset);
        var left = inset;
        var top = inset;
        var right = ClientSize.Width - inset - 1;
        var bottom = ClientSize.Height - inset - 1;
        var diameter = radius * 2;

        var path = new GraphicsPath();
        path.AddArc(left, top, diameter, diameter, 180, 90);
        path.AddArc(right - diameter, top, diameter, diameter, 270, 90);
        path.AddArc(right - diameter, bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(left, bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    // The card appears at the centre of the monitor the cursor is on, but below
    // the middle: the hint refers to an action the user is performing
    // right here.
    private void PositionCard()
    {
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        var top = area.Top + (int)Math.Round(area.Height * VerticalBias) - Height / 2;
        // Max, not a bare subtraction: a card taller than the work area (a long message on a
        // small screen, or a session whose monitor reports an empty area) made the lower bound
        // smaller than the upper one, and Math.Clamp throws on that rather than picking an end.
        Location = new Point(
            area.Left + (area.Width - Width) / 2,
            Math.Clamp(top, area.Top, Math.Max(area.Top, area.Bottom - Height)));
    }

    private void OnHoldTimerTick(object? sender, EventArgs eventArgs)
    {
        _holdTimer.Stop();
        _fadeFromOpacity = Opacity;
        _fadePhase = FadePhase.FadingOut;
        _fadeStartTimestamp = Stopwatch.GetTimestamp();
        _fadeTimer.Start();
    }

    private void OnFadeTimerTick(object? sender, EventArgs eventArgs)
    {
        if (_fadePhase == FadePhase.FadingIn)
        {
            var progress = Math.Clamp(
                ElapsedMilliseconds(_fadeStartTimestamp) / (float)FadeInDurationMilliseconds, 0f, 1f);
            var eased = 1f - MathF.Pow(1f - progress, 3f);
            Opacity = Math.Clamp(_fadeFromOpacity + (ShownOpacity - _fadeFromOpacity) * eased, 0.0, ShownOpacity);
            if (progress < 1f)
                return;

            _fadeTimer.Stop();
            _fadePhase = FadePhase.None;
            Opacity = ShownOpacity;
            return;
        }

        if (_fadePhase == FadePhase.FadingOut)
        {
            var progress = Math.Clamp(
                ElapsedMilliseconds(_fadeStartTimestamp) / (float)FadeOutDurationMilliseconds, 0f, 1f);
            Opacity = Math.Clamp(_fadeFromOpacity * (1.0 - progress), 0.0, ShownOpacity);
            if (progress < 1f)
                return;

            _fadeTimer.Stop();
            _fadePhase = FadePhase.None;
            Hide();
            Opacity = ShownOpacity;
            return;
        }

        _fadeTimer.Stop();
    }

    private static long ElapsedMilliseconds(long startTimestamp)
        => (Stopwatch.GetTimestamp() - startTimestamp) * 1000 / Stopwatch.Frequency;

    private void OnCardClick(object? sender, EventArgs eventArgs) => Dismiss();

    private void Dismiss()
    {
        _holdTimer.Stop();
        _fadeTimer.Stop();
        _fadePhase = FadePhase.None;
        Hide();
        Opacity = ShownOpacity;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _holdTimer.Tick -= OnHoldTimerTick;
            _fadeTimer.Tick -= OnFadeTimerTick;
            _holdTimer.Dispose();
            _fadeTimer.Dispose();
            _iconView.Dispose();
            _titleLabel.Dispose();
            _titleFont.Dispose();
            Region?.Dispose();
            Region = null;
        }

        base.Dispose(disposing);
    }
}
