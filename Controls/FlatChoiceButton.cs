using System.Drawing.Drawing2D;

namespace HonorMagicBookHelper;

/// <summary>
/// A choice between two to four options: it stays a real RadioButton (Tab, space,
/// screen reader, the "disabled" state), but paints itself.
///
/// There is one important difference from the system button: the selected state is
/// a muted border plus a very faint gradient at the top, not a solid accent
/// fill. That way "high performance" reads as a glowing strip rather than a
/// blue rectangle from another era.
/// </summary>
internal sealed class FlatChoiceButton : RadioButton
{
    private bool _hovered;
    private bool _pressed;

    internal FlatChoiceButton()
    {
        SetStyle(
            ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw,
            true);
        Appearance = Appearance.Button;
        FlatStyle = FlatStyle.Flat;
        TextAlign = ContentAlignment.MiddleCenter;
        UseVisualStyleBackColor = false;
        BackColor = AppTheme.Card;
        ForeColor = AppTheme.Foreground;
        Font = AppTheme.BaseFont;
        Cursor = Cursors.Hand;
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
        _pressed = false;
        Invalidate();
        base.OnMouseLeave(eventArgs);
    }

    protected override void OnMouseDown(MouseEventArgs eventArgs)
    {
        if (eventArgs.Button == MouseButtons.Left)
        {
            _pressed = true;
            Invalidate();
        }
        base.OnMouseDown(eventArgs);
    }

    protected override void OnMouseUp(MouseEventArgs eventArgs)
    {
        _pressed = false;
        Invalidate();
        base.OnMouseUp(eventArgs);
    }

    protected override void OnCheckedChanged(EventArgs eventArgs)
    {
        Invalidate();
        base.OnCheckedChanged(eventArgs);
    }

    protected override void OnEnabledChanged(EventArgs eventArgs)
    {
        Invalidate();
        base.OnEnabledChanged(eventArgs);
    }

    protected override void OnPaint(PaintEventArgs paint)
    {
        var graphics = paint.Graphics;
        var bounds = new Rectangle(0, 0, Width - 1, Height - 1);
        var background = BackgroundColor();
        var border = BorderColor();

        graphics.Clear(background);
        if (_hovered || _pressed || Checked)
        {
            using var gradient = new LinearGradientBrush(
                bounds,
                Color.FromArgb(Checked && Enabled ? 26 : 12, AppTheme.Accent),
                Color.FromArgb(0, AppTheme.Accent),
                LinearGradientMode.Vertical);
            graphics.FillRectangle(gradient, bounds);
        }

        using (var pen = new Pen(border))
            graphics.DrawRectangle(pen, bounds);

        TextRenderer.DrawText(
            graphics,
            Text,
            Font,
            new Rectangle(bounds.X + 2, bounds.Y + 2, bounds.Width - 3, bounds.Height - 3),
            Enabled ? ForeColor : AppTheme.Muted,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
                | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);

        if (Focused && ShowFocusCues)
        {
            var focus = new Rectangle(3, 3, Math.Max(0, Width - 7), Math.Max(0, Height - 7));
            ControlPaint.DrawFocusRectangle(graphics, focus, ForeColor, background);
        }
    }

    private Color BackgroundColor()
    {
        if (!Enabled)
            return AppTheme.Card;
        if (Checked)
            return _pressed ? AppTheme.SurfacePressed : AppTheme.Surface;
        if (_pressed)
            return AppTheme.SurfacePressed;
        return _hovered ? AppTheme.SurfaceHover : AppTheme.Card;
    }

    private Color BorderColor()
        => Enabled && Checked ? AppTheme.SelectedBorder : AppTheme.Separator;
}
