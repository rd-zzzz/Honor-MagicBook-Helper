using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace HonorMagicBookHelper;

/// <summary>
/// The line under a section that reports what happened to an action.
///
/// Three states, because the three outcomes have different lifetimes:
/// a failure has to stay until the next attempt, "applied" is noise once it has
/// been read and disappears on its own, and a running command needs to show that
/// something is still happening - a static "Applying…" looks like a hang when the
/// privileged task takes its ten seconds to start.
///
/// The outcome is carried by a badge in front of the text as well as by its colour:
/// a red line and a green line look alike to anyone who cannot tell the hues apart.
/// </summary>
internal sealed class StatusLine : Label
{
    private const int HoldMilliseconds = 2500;
    private const int TimerIntervalMilliseconds = 15;
    // The fade used to be a fixed twelve steps; run it for a wall-clock duration so a late UI
    // timer message cannot stretch how long the line takes to disappear.
    private const int FadeDurationMilliseconds = 180;
    // The busy arc used to jump 30 degrees every 15 ms, twelve steps a turn (~5.5 turns a
    // second), which read as flicker rather than a spinner. The angle is now derived from
    // elapsed time, one turn a second, and stays continuous on a 120 Hz panel.
    private const int SpinnerPeriodMilliseconds = 1000;

    private readonly System.Windows.Forms.Timer _timer = new() { Interval = TimerIntervalMilliseconds };
    private Color _target = AppTheme.Muted;
    // Stopwatch timestamp of the current hold/fade or busy run; every frame is derived from it.
    private long _startTimestamp;
    private float _fadeProgress;
    private bool _transient;
    private bool _busy;
    private bool _pendingTransientStart;

    internal StatusLine()
    {
        SetStyle(
            ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw,
            true);
        _timer.Tick += OnTick;
    }

    /// <summary>Shows the text until it is replaced.</summary>
    internal void Show(string? text, Color? color)
    {
        _busy = false;
        _transient = false;
        _pendingTransientStart = false;
        _fadeProgress = 0f;
        _timer.Stop();
        Apply(text, color ?? AppTheme.Muted);
    }

    /// <summary>Shows the text, holds it, then fades out and hides the line.</summary>
    internal void ShowTransient(string? text, Color? color)
    {
        _busy = false;
        _transient = true;
        _pendingTransientStart = false;
        _fadeProgress = 0f;
        _timer.Stop();
        Apply(text, color ?? AppTheme.Muted);
        if (string.IsNullOrEmpty(Text))
            return;

        if (!Visible)
        {
            // Defer the hold clock until the parent page becomes visible again so returning
            // to the page shows the full transient notice instead of flashing an expired frame.
            _pendingTransientStart = true;
            return;
        }

        _startTimestamp = Stopwatch.GetTimestamp();
        _timer.Interval = Motion.AnimationsEnabled ? TimerIntervalMilliseconds : HoldMilliseconds;
        _timer.Start();
    }

    /// <summary>Shows the text with a spinner in front of it.</summary>
    internal void ShowBusy(string? text)
    {
        var alreadyBusy = _busy;
        _busy = true;
        _transient = false;
        _pendingTransientStart = false;
        _fadeProgress = 0f;
        _timer.Stop();
        Apply(text, AppTheme.Muted);
        if (string.IsNullOrEmpty(Text))
            return;

        // Preserve the spinner clock across progress text updates so the arc rotates continuously.
        if (!alreadyBusy)
            _startTimestamp = Stopwatch.GetTimestamp();
        _timer.Interval = TimerIntervalMilliseconds;
        if (Visible && Motion.AnimationsEnabled)
            _timer.Start();
    }


    private int LineHeight => Font.Height + Metrics.Scale(this, Metrics.Space4);

    private int BadgeSize => Math.Max(8, Metrics.Scale(this, Metrics.StatusBadgeSize));

    private int BadgeSlot => BadgeSize + Metrics.Scale(this, Metrics.StatusBadgeGap);

    /// <summary>Only the two outcomes that carry a meaning of their own get a badge.</summary>
    private bool HasBadge => _target == AppTheme.Danger || _target == AppTheme.Accent;

    private void Apply(string? text, Color color)
    {
        Text = text ?? string.Empty;
        _target = color;
        ForeColor = color;
        Visible = Text.Length > 0;
        Height = MeasureHeight();
        Invalidate();
    }

    /// <summary>
    /// One line, or two when the text does not fit. A failure carries a log path and used
    /// to be cut off with an ellipsis, which hid the part that says where to look.
    /// </summary>
    private int MeasureHeight()
    {
        if (string.IsNullOrEmpty(Text) || Width <= 0)
            return LineHeight;

        var available = Math.Max(1, Width - (_busy || HasBadge ? BadgeSlot : 0));
        var size = TextRenderer.MeasureText(
            Text, Font, new Size(available, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        var lines = Math.Clamp((int)Math.Ceiling(size.Height / (float)Font.Height), 1, 2);
        return lines * LineHeight;
    }

    protected override void OnSizeChanged(EventArgs eventArgs)
    {
        base.OnSizeChanged(eventArgs);
        var height = MeasureHeight();
        if (height != Height)
            Height = height;
    }

    protected override void OnVisibleChanged(EventArgs eventArgs)
    {
        base.OnVisibleChanged(eventArgs);
        SyncTimerWithVisibility();
    }

    protected override void OnParentVisibleChanged(EventArgs eventArgs)
    {
        base.OnParentVisibleChanged(eventArgs);
        SyncTimerWithVisibility();
    }

    private void SyncTimerWithVisibility()
    {
        if (Visible && !string.IsNullOrEmpty(Text) && (_transient || (_busy && Motion.AnimationsEnabled)))
        {
            if (_transient && _pendingTransientStart)
            {
                _pendingTransientStart = false;
                _startTimestamp = Stopwatch.GetTimestamp();
            }
            _timer.Interval = _busy || Motion.AnimationsEnabled ? TimerIntervalMilliseconds : HoldMilliseconds;
            _timer.Start();
        }
        else
        {
            _timer.Stop();
        }
    }

    private void OnTick(object? sender, EventArgs eventArgs)
    {
        if (!Visible)
        {
            _timer.Stop();
            return;
        }

        if (_busy)
        {
            if (!Motion.AnimationsEnabled)
            {
                _timer.Stop();
                Invalidate();
                return;
            }
            // The angle is read from the run clock in OnPaint; a tick only requests the next frame.
            Invalidate();
            return;
        }

        var elapsed = ElapsedMilliseconds(_startTimestamp);

        // Full strength for the hold; only the time after that fades. Both run from one clock.
        if (elapsed < HoldMilliseconds)
        {
            if (!Motion.AnimationsEnabled)
                _timer.Interval = (int)Math.Max(15, HoldMilliseconds - elapsed);
            return;
        }

        if (!Motion.AnimationsEnabled)
        {
            _transient = false;
            _timer.Stop();
            Text = string.Empty;
            Visible = false;
            return;
        }

        if (_timer.Interval != TimerIntervalMilliseconds)
            _timer.Interval = TimerIntervalMilliseconds;

        var progress = Math.Clamp(
            (elapsed - HoldMilliseconds) / (float)FadeDurationMilliseconds, 0f, 1f);
        _fadeProgress = progress;
        ForeColor = FlatPaint.Interpolate(_target, BackColor, progress);
        if (progress < 1f)
            return;

        _transient = false;
        _timer.Stop();
        Text = string.Empty;
        Visible = false;
    }

    private static long ElapsedMilliseconds(long startTimestamp)
        => (Stopwatch.GetTimestamp() - startTimestamp) * 1000 / Stopwatch.Frequency;

    protected override void OnPaint(PaintEventArgs paint)
    {
        var graphics = paint.Graphics;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.Clear(BackColor);

        var size = BadgeSize;
        var top = Math.Max(0, (LineHeight - size) / 2);
        var left = 0;

        if (_busy)
        {
            var startAngle = Motion.AnimationsEnabled
                ? (float)(ElapsedMilliseconds(_startTimestamp) % SpinnerPeriodMilliseconds)
                    / SpinnerPeriodMilliseconds * 360f
                : 0f;
            using var pen = new Pen(AppTheme.Accent, Math.Max(1.5F, size / 7F));
            graphics.DrawArc(pen, 0, top, size, size, startAngle, 270);
            left = BadgeSlot;
        }
        else if (HasBadge)
        {
            // Choose the inner mark polarity with higher contrast against the badge fill
            // (dark mode Accent is bright cyan where white falls below 3:1).
            var baseMark = BadgeMarkColor(ForeColor, AppTheme.Background, Color.White);
            var markColor = _fadeProgress > 0f
                ? FlatPaint.Interpolate(baseMark, BackColor, _fadeProgress)
                : baseMark;
            DrawBadge(graphics, size, top, ForeColor, markColor, warning: _target == AppTheme.Danger);
            left = BadgeSlot;
        }

        TextRenderer.DrawText(
            graphics,
            Text,
            Font,
            new Rectangle(left, 0, Math.Max(0, Width - left), Height),
            ForeColor,
            TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak
                | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    internal static double RelativeLuminance(Color color)
    {
        static double Channel(byte value)
        {
            var s = value / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);
    }

    internal static double ContrastRatio(Color a, Color b)
    {
        var la = RelativeLuminance(a);
        var lb = RelativeLuminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    internal static Color BadgeMarkColor(Color badgeColor, Color darkMark, Color lightMark)
        => ContrastRatio(badgeColor, darkMark) >= ContrastRatio(badgeColor, lightMark)
            ? darkMark
            : lightMark;

    /// <summary>A filled dot with a mark inside: an exclamation for a failure, a tick for "applied".</summary>
    private static void DrawBadge(Graphics graphics, int size, int top, Color color, Color markColor, bool warning)
    {
        using var fill = new SolidBrush(color);
        graphics.FillEllipse(fill, 0, top, size, size);

        using var mark = new Pen(markColor, Math.Max(1.5F, size / 7F));
        if (warning)
        {
            var center = size / 2F;
            graphics.DrawLine(mark, center, top + size * 0.28F, center, top + size * 0.56F);
            graphics.DrawLine(mark, center, top + size * 0.72F, center, top + size * 0.74F);
        }
        else
        {
            graphics.DrawLines(mark, new[]
            {
                new PointF(size * 0.28F, top + size * 0.52F),
                new PointF(size * 0.44F, top + size * 0.68F),
                new PointF(size * 0.72F, top + size * 0.36F)
            });
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Stop();
            _timer.Dispose();
        }
        base.Dispose(disposing);
    }
}
