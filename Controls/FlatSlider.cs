using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace HonorMagicBookHelper;

/// <summary>
/// A flat horizontal percentage slider drawn on the card surface, keeping the panel free
/// of native TrackBar system backgrounds. Mouse wheel is intentionally not handled so
/// scrolling long control-panel pages never alters external brightness by accident.
/// </summary>
internal sealed class FlatSlider : Control
{
    private int _minimum;
    private int _maximum = 100;
    private int _value;
    private bool _hovered;
    private bool _dragging;

    internal FlatSlider()
    {
        SetStyle(
            ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw
                | ControlStyles.Selectable,
            true);
        TabStop = true;
        AccessibleRole = AccessibleRole.Slider;
        BackColor = AppTheme.Card;
        ForeColor = AppTheme.Accent;
        Height = Metrics.Scale(this, Metrics.SliderHeight);
        Cursor = Cursors.Hand;
    }

    internal event EventHandler? ValueChanged;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal int Minimum
    {
        get => _minimum;
        set
        {
            _minimum = value;
            if (_maximum < _minimum)
                _maximum = _minimum;
            Value = _value;
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal int Maximum
    {
        get => _maximum;
        set
        {
            _maximum = Math.Max(_minimum, value);
            Value = _value;
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal int Value
    {
        get => _value;
        set => SetValue(value, raiseEvent: false);
    }

    protected override void OnEnabledChanged(EventArgs eventArgs)
    {
        if (!Enabled && _dragging)
        {
            _dragging = false;
            Capture = false;
        }
        Cursor = Enabled ? Cursors.Hand : Cursors.Default;
        Invalidate();
        base.OnEnabledChanged(eventArgs);
    }

    protected override void OnDpiChangedAfterParent(EventArgs eventArgs)
    {
        base.OnDpiChangedAfterParent(eventArgs);
        Height = Metrics.Scale(this, Metrics.SliderHeight);
        Invalidate();
    }

    protected override void OnGotFocus(EventArgs eventArgs)
    {
        Invalidate();
        base.OnGotFocus(eventArgs);
    }

    protected override void OnLostFocus(EventArgs eventArgs)
    {
        Invalidate();
        base.OnLostFocus(eventArgs);
    }

    protected override void OnChangeUICues(UICuesEventArgs eventArgs)
    {
        if (eventArgs.ChangeFocus)
            Invalidate();
        base.OnChangeUICues(eventArgs);
    }

    protected override void OnMouseEnter(EventArgs eventArgs)
    {
        _hovered = true;
        Invalidate();
        base.OnMouseEnter(eventArgs);
    }

    protected override void OnMouseLeave(EventArgs eventArgs)
    {
        _hovered = false;
        Invalidate();
        base.OnMouseLeave(eventArgs);
    }

    protected override void OnMouseDown(MouseEventArgs mouse)
    {
        if (!Enabled || mouse.Button != MouseButtons.Left)
        {
            base.OnMouseDown(mouse);
            return;
        }

        Focus();
        _dragging = true;
        Capture = true;
        UpdateFromPoint(mouse.X);
        base.OnMouseDown(mouse);
    }

    protected override void OnMouseMove(MouseEventArgs mouse)
    {
        if (_dragging && Enabled)
            UpdateFromPoint(mouse.X);
        base.OnMouseMove(mouse);
    }

    protected override void OnMouseUp(MouseEventArgs mouse)
    {
        if (_dragging && mouse.Button == MouseButtons.Left)
        {
            _dragging = false;
            Capture = false;
            Invalidate();
        }
        base.OnMouseUp(mouse);
    }

    protected override void OnMouseCaptureChanged(EventArgs eventArgs)
    {
        if (_dragging && !Capture)
        {
            _dragging = false;
            Invalidate();
        }
        base.OnMouseCaptureChanged(eventArgs);
    }

    protected override bool IsInputKey(Keys keyData) => keyData is
        Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Home or Keys.End or Keys.PageUp or Keys.PageDown
        || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs keys)
    {
        if (!Enabled)
        {
            base.OnKeyDown(keys);
            return;
        }

        var next = keys.KeyCode switch
        {
            Keys.Left or Keys.Down => _value - 5,
            Keys.Right or Keys.Up => _value + 5,
            Keys.PageDown => _value - 10,
            Keys.PageUp => _value + 10,
            Keys.Home => _minimum,
            Keys.End => _maximum,
            _ => (int?)null
        };
        if (next is { } target)
        {
            SetValue(target, raiseEvent: true);
            keys.Handled = true;
        }

        base.OnKeyDown(keys);
    }

    protected override void OnPaint(PaintEventArgs paint)
    {
        var graphics = paint.Graphics;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.Clear(BackColor);

        var trackHeight = Math.Max(2, Metrics.Scale(this, Metrics.SliderTrackHeight));
        var radius = Metrics.Scale(this, Metrics.SliderTrackRadius);
        var thumbSize = Math.Max(8, Metrics.Scale(this, Metrics.SliderThumbSize));
        var margin = Math.Max(thumbSize / 2 + 2, Metrics.Scale(this, Metrics.SliderThumbMargin));
        var left = margin;
        var right = Math.Max(left + 1, Width - margin);
        var trackTop = (Height - trackHeight) / 2;

        var ratio = _maximum > _minimum ? (_value - _minimum) / (double)(_maximum - _minimum) : 0;
        var thumbX = left + (int)Math.Round(ratio * (right - left));

        var trackColor = Enabled
            ? AppTheme.Surface
            : FlatPaint.Interpolate(AppTheme.Surface, AppTheme.Card, 0.5F);
        var fillColor = Enabled
            ? AppTheme.Accent
            : FlatPaint.Interpolate(AppTheme.Muted, AppTheme.Card, 0.45F);

        using (var trackBrush = new SolidBrush(trackColor))
        using (var trackPath = FlatPaint.RoundedRect(
            new Rectangle(left, trackTop, right - left, trackHeight), radius))
            graphics.FillPath(trackBrush, trackPath);

        if (thumbX > left)
        {
            using var activeBrush = new SolidBrush(fillColor);
            using var activePath = FlatPaint.RoundedRect(
                new Rectangle(left, trackTop, thumbX - left, trackHeight), radius);
            graphics.FillPath(activeBrush, activePath);
        }

        var thumbDiameter = _dragging || _hovered ? thumbSize + 2 : thumbSize;
        var thumbRect = new Rectangle(
            thumbX - thumbDiameter / 2,
            (Height - thumbDiameter) / 2,
            thumbDiameter,
            thumbDiameter);
        var knobColor = Enabled
            ? (_dragging ? AppTheme.Foreground : AppTheme.Accent)
            : AppTheme.Muted;
        using (var knobBrush = new SolidBrush(knobColor))
            graphics.FillEllipse(knobBrush, thumbRect);
        using (var ringPen = new Pen(AppTheme.Card, Math.Max(1, Metrics.Scale(this, Metrics.Space2))))
            graphics.DrawEllipse(ringPen, thumbRect);

        if (Focused && ShowFocusCues)
        {
            var inset = Metrics.Scale(this, Metrics.FocusInset);
            var focusRect = new Rectangle(inset, inset, Math.Max(1, Width - inset * 2 - 1), Math.Max(1, Height - inset * 2 - 1));
            using var focusPen = new Pen(AppTheme.Separator);
            using var focusPath = FlatPaint.RoundedRect(focusRect, Metrics.Scale(this, Metrics.Radius));
            graphics.DrawPath(focusPen, focusPath);
        }
    }

    private void UpdateFromPoint(int x)
    {
        var thumbSize = Math.Max(8, Metrics.Scale(this, Metrics.SliderThumbSize));
        var margin = Math.Max(thumbSize / 2 + 2, Metrics.Scale(this, Metrics.SliderThumbMargin));
        var left = margin;
        var right = Math.Max(left + 1, Width - margin);
        var clampedX = Math.Clamp(x, left, right);
        var ratio = (clampedX - left) / (double)(right - left);
        var target = _minimum + (int)Math.Round(ratio * (_maximum - _minimum));
        SetValue(target, raiseEvent: true);
    }

    private void SetValue(int value, bool raiseEvent)
    {
        var clamped = Math.Clamp(value, _minimum, _maximum);
        if (clamped == _value)
            return;

        _value = clamped;
        Invalidate();
        if (IsHandleCreated)
            AccessibilityNotifyClients(AccessibleEvents.ValueChange, -1);
        if (raiseEvent)
            ValueChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override AccessibleObject CreateAccessibilityInstance()
        => new FlatSliderAccessibleObject(this);

    private sealed class FlatSliderAccessibleObject(FlatSlider owner) : ControlAccessibleObject(owner)
    {
        public override AccessibleRole Role => AccessibleRole.Slider;
        public override string Value => FormattableString.Invariant($"{owner.Value}%");
    }
}
