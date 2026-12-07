using System.ComponentModel;

namespace HonorMagicBookHelper;

/// <summary>
/// A label whose text fades in when it changes. Used for values that refresh on
/// their own - a sensor poll, a power event - where the old number is replaced
/// without the person doing anything: a hard swap is easy to miss, and a short
/// fade makes the change noticeable without adding a permanent highlight.
///
/// The colour is interpolated between the background and the target, not between
/// two alpha values, so the control does not need layered drawing.
/// </summary>
internal sealed class FadingLabel : Label
{
    private const int StepMilliseconds = 18;
    private const int Steps = 8;

    private readonly System.Windows.Forms.Timer _timer = new() { Interval = StepMilliseconds };
    private Color _target = AppTheme.Foreground;
    private int _step;
    private bool _animating;

    internal FadingLabel()
    {
        _timer.Tick += OnTick;
    }

    /// <summary>Off while a page fills a label in a loop, where every step would restart the fade.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool Animate { get; set; } = true;

    protected override void OnForeColorChanged(EventArgs eventArgs)
    {
        base.OnForeColorChanged(eventArgs);
        // Only a colour set from outside is a new target; the steps of the fade itself are not.
        if (!_animating)
            _target = ForeColor;
    }

    protected override void OnTextChanged(EventArgs eventArgs)
    {
        base.OnTextChanged(eventArgs);
        if (!Animate || string.IsNullOrEmpty(Text) || !Visible)
            return;

        _step = 0;
        _animating = true;
        ForeColor = BackColor;
        _timer.Stop();
        _timer.Start();
    }

    private void OnTick(object? sender, EventArgs eventArgs)
    {
        _step++;
        var progress = Math.Min(1f, _step / (float)Steps);
        _animating = true;
        ForeColor = FlatPaint.Interpolate(BackColor, _target, progress);
        if (progress < 1f)
            return;

        _timer.Stop();
        _animating = false;
        ForeColor = _target;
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
