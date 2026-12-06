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
    private const int MaxCardWidth = 460;
    private const int CardPadding = 22;
    // The label is larger than the system font: the card is read in peripheral vision and from a distance,
    // not examined up close.
    private const float TitleFontScale = 1.35f;
    // The vertical position repeats HONOR's former indicator: horizontally
    // centred, but noticeably below the middle - nearer the bottom of the screen,
    // where it is caught in peripheral vision and does not cover the window content.
    private const double VerticalBias = 0.86;
    private const int HoldMilliseconds = 3_000;
    private const int FadeIntervalMilliseconds = 15;
    private const double FadeStep = 0.10;
    // Translucency as in HONOR's former indicator: the card is readable, but
    // the content of the window underneath shows through it.
    private const double ShownOpacity = 0.90;

    // WS_EX_NOACTIVATE and WS_EX_TOOLWINDOW: the window does not activate and does not
    // clutter the task switcher.
    private const int WsExNoActivate = 0x08000000;
    private const int WsExToolWindow = 0x00000080;

    private static NotificationOverlay? _current;

    private readonly Font _titleFont;
    private readonly Label _titleLabel;
    private readonly System.Windows.Forms.Timer _holdTimer;
    private readonly System.Windows.Forms.Timer _fadeTimer;

    /// <summary>
    /// Shows the card, replacing the previous one. false - the card could not be
    /// created, and the caller falls back to the shell balloon.
    /// </summary>
    internal static bool TryPresent(string title)
    {
        NotificationOverlay? overlay = null;
        try
        {
            overlay = _current;
            if (overlay is null || overlay.IsDisposed)
                _current = overlay = new NotificationOverlay();

            overlay.Present(title);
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
        BackColor = Color.FromArgb(32, 32, 32);
        ForeColor = Color.White;
        Size = new Size(MaxCardWidth, 56);

        var baseFont = SystemFonts.MessageBoxFont ?? SystemFonts.DefaultFont;
        _titleFont = new Font(baseFont.FontFamily, baseFont.Size * TitleFontScale, FontStyle.Bold);

        _titleLabel = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(MaxCardWidth - 2 * CardPadding, 0),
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

    private void Present(string title)
    {
        _holdTimer.Stop();
        _fadeTimer.Stop();
        Opacity = ShownOpacity;

        _titleLabel.Text = title;
        LayoutCard();

        if (!Visible)
            Show();

        PositionCard();
        _holdTimer.Start();
    }

    // The Label computes the card size itself: PreferredSize accounts both for wrapping at
    // the MaximumSize boundary and for the real font metrics. Manual MeasureText
    // disagreed with rendering on mixed strings (Cyrillic with Latin,
    // CJK characters with "Hz") and cut off the tail.
    private void LayoutCard()
    {
        _titleLabel.Location = new Point(CardPadding, CardPadding);
        var content = _titleLabel.PreferredSize;

        ClientSize = new Size(
            Math.Min(MaxCardWidth, content.Width + 2 * CardPadding),
            content.Height + 2 * CardPadding);
        ApplyRoundedRegion();
    }

    private void ApplyRoundedRegion()
    {
        var radius = Math.Min(ClientSize.Height / 2, 12);
        using var path = new GraphicsPath();
        var width = ClientSize.Width;
        var height = ClientSize.Height;
        var diameter = radius * 2;

        path.AddArc(0, 0, diameter, diameter, 180, 90);
        path.AddArc(width - diameter - 1, 0, diameter, diameter, 270, 90);
        path.AddArc(width - diameter - 1, height - diameter - 1, diameter, diameter, 0, 90);
        path.AddArc(0, height - diameter - 1, diameter, diameter, 90, 90);
        path.CloseFigure();

        var previous = Region;
        Region = new Region(path);
        previous?.Dispose();
    }

    // The card appears at the centre of the monitor the cursor is on, but below
    // the middle: the hint refers to an action the user is performing
    // right here.
    private void PositionCard()
    {
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        var top = area.Top + (int)Math.Round(area.Height * VerticalBias) - Height / 2;
        Location = new Point(
            area.Left + (area.Width - Width) / 2,
            Math.Clamp(top, area.Top, area.Bottom - Height));
    }

    private void OnHoldTimerTick(object? sender, EventArgs eventArgs)
    {
        _holdTimer.Stop();
        _fadeTimer.Start();
    }

    private void OnFadeTimerTick(object? sender, EventArgs eventArgs)
    {
        var next = Opacity - FadeStep;
        if (next > 0)
        {
            Opacity = next;
            return;
        }

        _fadeTimer.Stop();
        Hide();
        Opacity = ShownOpacity;
    }

    private void OnCardClick(object? sender, EventArgs eventArgs) => Dismiss();

    private void Dismiss()
    {
        _holdTimer.Stop();
        _fadeTimer.Stop();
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
            _titleLabel.Dispose();
            _titleFont.Dispose();
        }

        base.Dispose(disposing);
    }
}
