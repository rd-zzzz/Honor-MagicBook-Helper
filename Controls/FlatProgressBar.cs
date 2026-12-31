using System.ComponentModel;
using System.Diagnostics;

namespace HonorMagicBookHelper;

/// <summary>
/// The progress line at the bottom of the driver window. The system ProgressBar is the one
/// control that keeps the light theme inside a dark window, and its marquee animation is
/// drawn by the system as well. The members mirror the ProgressBar ones the driver window
/// already uses, so nothing but the pixels changes there.
/// </summary>
internal sealed class FlatProgressBar : Control
{
    private const int TimerIntervalMilliseconds = 30;
    // One marquee cycle in 1.5 s. The phase advances by elapsed time instead of a fixed 0.02
    // per tick, so a late timer message does not slow the bar down.
    private const int CycleDurationMilliseconds = 1500;

    private readonly System.Windows.Forms.Timer _timer = new() { Interval = TimerIntervalMilliseconds };
    private float _phase;
    private long _lastTickTimestamp;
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
            if (!Motion.AnimationsEnabled)
            {
                _timer.Stop();
                Invalidate();
                return;
            }
            var now = Stopwatch.GetTimestamp();
            if (_lastTickTimestamp != 0)
            {
                var elapsed = (now - _lastTickTimestamp) * 1000 / Stopwatch.Frequency;
                _phase = (_phase + elapsed / (float)CycleDurationMilliseconds) % 1F;
            }
            _lastTickTimestamp = now;
            Invalidate();
        };
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal ProgressBarStyle Style
    {
        get => _style;
        set
        {
            if (_style == value)
                return;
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
            _maximum = Math.Max(_maximum, _minimum);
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

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnEffectsChanged;
        UpdateAnimation();
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnEffectsChanged;
        base.OnHandleDestroyed(e);
    }

    private void OnEffectsChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        if (IsDisposed || !IsHandleCreated)
            return;
        try
        {
            BeginInvoke(() =>
            {
                if (IsDisposed || !IsHandleCreated)
                    return;
                UpdateAnimation();
                Invalidate();
            });
        }
        catch (InvalidOperationException) when (IsDisposed || !IsHandleCreated) { }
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
            var left = Motion.AnimationsEnabled ? (int)(_phase * travel) - segment : (Width - segment) / 2;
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
        if (_style == ProgressBarStyle.Marquee && Visible && Motion.AnimationsEnabled)
        {
            // Reset the delta base so the first tick after the bar is shown does not count the
            // time it spent hidden.
            if (_timer.Enabled)
                return;
            _lastTickTimestamp = Stopwatch.GetTimestamp();
            _timer.Start();
        }
        else
            _timer.Stop();
    }
}
