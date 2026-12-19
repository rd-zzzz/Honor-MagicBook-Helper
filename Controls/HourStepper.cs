using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace HonorMagicBookHelper;

/// <summary>
/// A whole-hour stepper: two flat buttons around a read-only value.
///
/// The system NumericUpDown it replaces drew light-grey spin arrows on the dark surface and
/// never lined up with the label beside it - both are visible on every schedule row, and the
/// arrows are the only system-drawn element left in the panel.
///
/// The value stays an integer in [Minimum, Maximum] and <see cref="ValueChanged"/> fires only
/// when it changes, exactly as before, so the page logic is unchanged. The two buttons are
/// real Buttons: Tab, space and the screen reader keep working.
/// </summary>
internal sealed class HourStepper : Panel
{
    private readonly FlatActionButton _down;
    private readonly FlatActionButton _up;
    private readonly FlatLabel _value;
    private int _current;
    private string? _caption;

    internal HourStepper()
    {
        SetStyle(
            ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw,
            true);
        AccessibleRole = AccessibleRole.SpinButton;
        BackColor = AppTheme.Surface;
        ForeColor = AppTheme.Foreground;
        // The frame is drawn by this panel, so the children have to stay one pixel inside it.
        Padding = new Padding(1);

        var buttonWidth = Metrics.Scale(this, Metrics.HourStepperButtonWidth);
        _down = new FlatActionButton
        {
            Text = "−",
            Dock = DockStyle.Left,
            Width = buttonWidth,
            Variant = ActionButtonVariant.Icon,
            Margin = Padding.Empty
        };
        _up = new FlatActionButton
        {
            Text = "+",
            Dock = DockStyle.Right,
            Width = buttonWidth,
            Variant = ActionButtonVariant.Icon,
            Margin = Padding.Empty
        };
        // FlatLabel, not Label: the value has to stay readable while the stepper is disabled
        // by the row it stands in (a schedule that is switched off).
        _value = new FlatLabel
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = AppTheme.BaseFont,
            ForeColor = AppTheme.Foreground,
            BackColor = AppTheme.Surface,
            Margin = Padding.Empty
        };

        _down.Click += (_, _) => Value -= 1;
        _up.Click += (_, _) => Value += 1;

        Controls.Add(_value);
        Controls.Add(_down);
        Controls.Add(_up);
        ShowValue();
    }

    /// <summary>Raised when <see cref="Value"/> actually changes.</summary>
    internal event EventHandler? ValueChanged;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal string? Caption
    {
        get => _caption;
        set
        {
            _caption = value;
            UpdateAccessibilityNames();
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal int ButtonWidth
    {
        get => _down.Width;
        set
        {
            var width = Math.Max(1, value);
            _down.Width = width;
            _up.Width = width;
        }
    }

    protected override void OnDpiChangedAfterParent(EventArgs eventArgs)
    {
        base.OnDpiChangedAfterParent(eventArgs);
        ButtonWidth = Metrics.Scale(this, Metrics.HourStepperButtonWidth);
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal int Minimum { get; set; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal int Maximum { get; set; } = 23;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal int Value
    {
        get => _current;
        set
        {
            var clamped = Math.Clamp(value, Minimum, Maximum);
            if (clamped == _current)
                return;

            _current = clamped;
            ShowValue();
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }
    }


    private void ShowValue()
    {
        _value.Text = $"{_current:00}:00";
        UpdateAccessibilityNames();
        if (IsHandleCreated)
            AccessibilityNotifyClients(AccessibleEvents.ValueChange, -1);
    }

    private void UpdateAccessibilityNames()
    {
        var prefix = string.IsNullOrWhiteSpace(_caption) ? null : _caption;
        AccessibleName = prefix;
        _down.AccessibleName = prefix is null ? "−" : $"{prefix} −";
        _up.AccessibleName = prefix is null ? "+" : $"{prefix} +";
        _value.AccessibleName = prefix is null ? _value.Text : $"{prefix} {_value.Text}";
    }

    protected override AccessibleObject CreateAccessibilityInstance()
        => new HourStepperAccessibleObject(this);

    private sealed class HourStepperAccessibleObject(HourStepper owner) : ControlAccessibleObject(owner)
    {
        public override AccessibleRole Role => AccessibleRole.SpinButton;
        public override string Value => owner._value.Text;
    }

    protected override void OnEnabledChanged(EventArgs eventArgs)
    {
        // The value text switches to the muted colour by itself (FlatLabel); only the surface
        // under it and the step buttons has to follow the card.
        var surface = Enabled ? AppTheme.Surface : AppTheme.Card;
        _value.BackColor = surface;
        _down.BackColor = surface;
        _up.BackColor = surface;
        Invalidate();
        base.OnEnabledChanged(eventArgs);
    }

    protected override void OnPaint(PaintEventArgs paint)
    {
        var graphics = paint.Graphics;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.Clear(Enabled ? AppTheme.Surface : AppTheme.Card);

        var bounds = new Rectangle(0, 0, Width - 1, Height - 1);
        using var path = FlatPaint.RoundedRect(bounds, Metrics.Scale(this, Metrics.Radius));
        using var pen = new Pen(AppTheme.Separator);
        graphics.DrawPath(pen, path);

        base.OnPaint(paint);
    }
}
