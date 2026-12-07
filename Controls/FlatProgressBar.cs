using System.ComponentModel;

namespace HonorMagicBookHelper;

/// <summary>
/// The progress line at the bottom of the driver window. The system ProgressBar is the one
/// control that keeps the light theme inside a dark window, and its marquee animation is
/// drawn by the system as well. The members mirror the ProgressBar ones the driver window
/// already uses, so nothing but the pixels changes there.
/// </summary>
internal sealed class FlatProgressBar : Control
{
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 30 };
    private float _phase;
    private int _value;
    private int _minimum;
    private int _maximum = 100;
    private ProgressBarStyle _style = ProgressBarStyle.Marquee;

    internal FlatProgressBar()
    {
        SetStyle(
            ControlStyles.UserPaint
            | ControlStyles.AllPaintingInWmPaint
            | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw,
            true);
        _timer.Tick += (_, _) =>
        {
            // One cycle per second and a half: fast enough to read as "working", slow enough
            // not to distract from the list that is being filled.
            _phase = (_phase + 0.02F) % 1F;
            Invalidate();
        };
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal ProgressBarStyle Style
    {
        get => _style;
        set
        {
            _style = value;
            UpdateAnimation();
            Invalidate();
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal int Minimum
    {
        get => _minimum;
        set
        {
            _minimum = value;
            _value = Math.Clamp(_value, _minimum, _maximum);
            Invalidate();
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal int Maximum
    {
        get => _maximum;
        set
        {
            _maximum = Math.Max(value, _minimum);
            _value = Math.Clamp(_value, _minimum, _maximum);
            Invalidate();
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal int Value
    {
        get => _value;
        set
        {
            _value = Math.Clamp(value, _minimum, _maximum);
            Invalidate();
        }
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        UpdateAnimation();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var graphics = e.Graphics;
        using (var track = new SolidBrush(AppTheme.Separator))
            graphics.FillRectangle(track, ClientRectangle);

        using var fill = new SolidBrush(AppTheme.Accent);
        if (_style == ProgressBarStyle.Marquee)
        {
            var segment = Math.Max(8, Width / 4);
            var travel = Width + segment;
            var left = (int)(_phase * travel) - segment;
            var from = Math.Max(0, left);
            var to = Math.Min(Width, left + segment);
            if (to > from)
                graphics.FillRectangle(fill, from, 0, to - from, Height);
            return;
        }

        var range = Math.Max(1, _maximum - _minimum);
        var width = (int)Math.Round(Width * (_value - _minimum) / (float)range);
        if (width > 0)
            graphics.FillRectangle(fill, 0, 0, width, Height);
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

    private void UpdateAnimation()
    {
        if (_style == ProgressBarStyle.Marquee && Visible)
            _timer.Start();
        else
            _timer.Stop();
    }
}
