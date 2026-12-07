using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace HonorMagicBookHelper;

/// <summary>
/// A choice between two to four options: it stays a real RadioButton (Tab, space,
/// screen reader, the "disabled" state), but paints itself.
///
/// There is one important difference from the system button: the selected state is
/// a border plus a very faint gradient at the top, not a solid accent fill. That
/// way "high performance" reads as a glowing strip rather than a blue rectangle
/// from another era.
///
/// <see cref="TintColor"/> gives a group its own border colour - the battery modes
/// and the backlight levels are different kinds of setting, and one accent for all
/// of them makes the window look like a single long form. The fill never changes:
/// a tinted fill would turn the row into a set of coloured blocks.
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

    /// <summary>Border colour while selected; the shared accent when null.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Color? TintColor { get; set; }

    /// <summary>
    /// Second line under the title, drawn in the caption font and muted. The battery modes
    /// used to pass "Off\nCharges to 100 %" as one string, which gave both lines the same
    /// size and colour and left the range looking like part of the name.
    /// </summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal string? SubText { get; set; }

    private int Scale(int value) => (int)Math.Round(value * DeviceDpi / 96F);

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
        graphics.SmoothingMode = SmoothingMode.AntiAlias;

        var bounds = new Rectangle(0, 0, Width - 1, Height - 1);
        var radius = Scale(3);
        var background = BackgroundColor();
        var accent = TintColor ?? AppTheme.Accent;

        graphics.Clear(background);
        using (var path = FlatPaint.RoundedRect(bounds, radius))
        {
            if (_hovered || _pressed || Checked)
            {
                using var gradient = new LinearGradientBrush(
                    bounds,
                    Color.FromArgb(Checked && Enabled ? 26 : 12, accent),
                    Color.FromArgb(0, accent),
                    LinearGradientMode.Vertical);
                graphics.FillPath(gradient, path);
            }

            var border = Enabled && Checked ? TintColor ?? AppTheme.SelectedBorder : AppTheme.Separator;
            // A disabled control keeps a flat hairline: a lit top edge on something
            // that cannot be clicked reads as enabled.
            if (Enabled)
                FlatPaint.DrawGradientBorder(graphics, bounds, radius, border, Checked ? 0.15F : 0.08F);
            else
                using (var pen = new Pen(border))
                    graphics.DrawPath(pen, path);
        }

        var textBounds = new Rectangle(bounds.X + 2, bounds.Y + 2, bounds.Width - 3, bounds.Height - 3);
        var textColor = Enabled ? ForeColor : AppTheme.Muted;
        if (string.IsNullOrEmpty(SubText))
        {
            TextRenderer.DrawText(
                graphics,
                Text,
                Font,
                textBounds,
                textColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
                    | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        }
        else
        {
            // Two stacked lines, each measured on its own so that the block stays centred
            // whatever the wrapping does.
            var gap = Scale(2);
            var titleSize = TextRenderer.MeasureText(
                Text, Font, new Size(textBounds.Width, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            var subSize = TextRenderer.MeasureText(
                SubText, AppTheme.LegendFont, new Size(textBounds.Width, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            var top = textBounds.Y + Math.Max(0, (textBounds.Height - titleSize.Height - gap - subSize.Height) / 2);

            TextRenderer.DrawText(
                graphics,
                Text,
                Font,
                new Rectangle(textBounds.X, top, textBounds.Width, titleSize.Height),
                textColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(
                graphics,
                SubText,
                AppTheme.LegendFont,
                new Rectangle(textBounds.X, top + titleSize.Height + gap, textBounds.Width, subSize.Height),
                AppTheme.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
        }

        if (Focused && ShowFocusCues)
        {
            var inset = Scale(3);
            var focus = new Rectangle(inset, inset, Math.Max(0, Width - inset * 2 - 1), Math.Max(0, Height - inset * 2 - 1));
            ControlPaint.DrawFocusRectangle(graphics, focus, ForeColor, background);
        }
    }

    private Color BackgroundColor()
    {
        if (!Enabled)
            return AppTheme.Card;
        if (Checked)
            return _pressed ? AppTheme.Pressed(AppTheme.Surface) : AppTheme.Surface;
        if (_pressed)
            return AppTheme.Pressed(AppTheme.Card);
        return _hovered ? AppTheme.Hover(AppTheme.Card) : AppTheme.Card;
    }
}
