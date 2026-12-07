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
/// </summary>
internal sealed class StatusLine : Label
{
    private const int HoldMilliseconds = 2500;
    private const int StepMilliseconds = 15;
    private const int FadeSteps = 12;

    private readonly System.Windows.Forms.Timer _timer = new() { Interval = StepMilliseconds };
    private Color _target = AppTheme.Muted;
    private long _holdUntil;
    private int _fadeStep;
    private int _phase;
    private bool _busy;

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
        _timer.Stop();
        Apply(text, color ?? AppTheme.Muted);
    }

    /// <summary>Shows the text, holds it, then fades out and hides the line.</summary>
    internal void ShowTransient(string? text, Color? color)
    {
        _busy = false;
        _timer.Stop();
        Apply(text, color ?? AppTheme.Muted);
        if (string.IsNullOrEmpty(Text))
            return;

        _holdUntil = Environment.TickCount64 + HoldMilliseconds;
        _fadeStep = 0;
        _timer.Start();
    }

    /// <summary>Shows the text with a spinner in front of it.</summary>
    internal void ShowBusy(string? text)
    {
        _busy = true;
        _timer.Stop();
        Apply(text, AppTheme.Muted);
        if (string.IsNullOrEmpty(Text))
            return;

        _phase = 0;
        _timer.Start();
    }

    private void Apply(string? text, Color color)
    {
        Text = text ?? string.Empty;
        _target = color;
        ForeColor = color;
        Visible = Text.Length > 0;
        Invalidate();
    }

    private void OnTick(object? sender, EventArgs eventArgs)
    {
        if (_busy)
        {
            _phase = (_phase + 1) % 12;
            Invalidate();
            return;
        }

        if (Environment.TickCount64 < _holdUntil)
            return;

        _fadeStep++;
        var progress = Math.Min(1f, _fadeStep / (float)FadeSteps);
        ForeColor = FlatPaint.Interpolate(_target, BackColor, progress);
        if (progress < 1f)
            return;

        _timer.Stop();
        Text = string.Empty;
        Visible = false;
    }

    protected override void OnPaint(PaintEventArgs paint)
    {
        paint.Graphics.Clear(BackColor);

        var left = 0;
        if (_busy)
        {
            var size = Math.Max(8, (int)Math.Round(DeviceDpi / 96F * 10));
            var top = (Height - size) / 2;
            paint.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var pen = new Pen(AppTheme.Accent, Math.Max(1.5F, size / 7F));
            paint.Graphics.DrawArc(pen, 0, top, size, size, _phase * 30, 270);
            left = size + (int)Math.Round(DeviceDpi / 96F * 6);
        }

        TextRenderer.DrawText(
            paint.Graphics,
            Text,
            Font,
            new Rectangle(left, 0, Math.Max(0, Width - left), Height),
            ForeColor,
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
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
