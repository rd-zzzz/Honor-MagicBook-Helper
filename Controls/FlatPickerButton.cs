using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace HonorMagicBookHelper;

/// <summary>
/// A closed picker: one value out of a list, shown on the button and changed through a
/// menu. It is the sixth control of the panel, for a row whose value comes from a long
/// list (the action of a function key) rather than from a scale of two to five steps.
///
/// An option button and a switch show every value on the card; a picker shows the current
/// one and keeps the rest behind a chevron. The label is left-aligned and the chevron sits
/// at the right edge, so the value is read where the caption in front of it ends instead
/// of in the middle of a button as wide as the card.
///
/// It is drawn like the secondary action button - surface, hairline, hover and pressed
/// shades of the surface - because that is what it is from the outside: one thing to
/// click. The difference is the content, not the frame.
/// </summary>
internal sealed class FlatPickerButton : Button
{
    private bool _hovered;
    private bool _pressed;

    internal FlatPickerButton()
    {
        SetStyle(
            ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw,
            true);
        FlatStyle = FlatStyle.Flat;
        UseVisualStyleBackColor = false;
        BackColor = AppTheme.Surface;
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

    protected override void OnEnabledChanged(EventArgs eventArgs)
    {
        Invalidate();
        base.OnEnabledChanged(eventArgs);
    }

    protected override void OnPaint(PaintEventArgs paint)
    {
        var graphics = paint.Graphics;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;

        var background = !Enabled
            ? AppTheme.Card
            : _pressed ? AppTheme.Pressed(AppTheme.Surface)
            : _hovered ? AppTheme.Hover(AppTheme.Surface)
            : AppTheme.Surface;

        graphics.Clear(background);
        FlatPaint.DrawBorder(
            graphics,
            new Size(Width, Height),
            Metrics.Scale(this, Metrics.Radius),
            AppTheme.Separator);

        // The label starts one inset from the left edge and ends before the chevron: a
        // long action name is shortened rather than pushed under it.
        var inset = Metrics.Scale(this, Metrics.Space12);
        var iconSize = Metrics.Scale(this, Metrics.IconInline);
        var iconLeft = Math.Max(inset, Width - inset - iconSize);
        TextRenderer.DrawText(
            graphics,
            Text,
            Font,
            new Rectangle(
                inset,
                0,
                Math.Max(0, iconLeft - inset - Metrics.Scale(this, Metrics.Space8)),
                Height),
            Enabled ? ForeColor : AppTheme.Muted,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis
                | TextFormatFlags.NoPrefix);

        // The chevron is always quiet: it says where the list is, not what the value is.
        PanelIcons.Draw(
            graphics,
            PanelIcon.ChevronDown,
            new Rectangle(iconLeft, Math.Max(0, (Height - iconSize) / 2), iconSize, iconSize),
            AppTheme.Muted);

        if (Focused && ShowFocusCues)
        {
            var focusInset = Metrics.Scale(this, Metrics.FocusInset);
            var focus = new Rectangle(
                focusInset,
                focusInset,
                Math.Max(0, Width - focusInset * 2 - 1),
                Math.Max(0, Height - focusInset * 2 - 1));
            ControlPaint.DrawFocusRectangle(graphics, focus, ForeColor, background);
        }
    }
}
