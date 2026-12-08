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

    /// <summary>
    /// Icon in front of the text. It follows the group: muted while the option is merely
    /// available, the group's own colour while it is the selected one, so that a row of
    /// options shows which one is live without reading the border.
    /// </summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal PanelIcon? Icon { get; set; }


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
        var radius = Metrics.Scale(this, Metrics.CardRadius);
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

            if (Enabled && Checked)
            {
                // A second hairline just inside the border. A single one-pixel border in
                // a muted accent is very close to the unselected border at 150 % and
                // above: at 225 % the selected option could be told apart from its
                // neighbours only by the faint gradient. The inner line doubles the
                // weight of the frame without filling the button, so the group still
                // reads as a set of outlines rather than as coloured blocks.
                var inset = Math.Max(1, Metrics.Scale(this, Metrics.Space2));
                var inner = new Rectangle(
                    bounds.X + inset,
                    bounds.Y + inset,
                    Math.Max(1, bounds.Width - inset * 2),
                    Math.Max(1, bounds.Height - inset * 2));
                using var innerPath = FlatPaint.RoundedRect(inner, Math.Max(0, radius - inset));
                using var innerPen = new Pen(Color.FromArgb(120, accent), Math.Max(1F, Metrics.Scale(this, Metrics.Space1)));
                graphics.DrawPath(innerPen, innerPath);
            }
        }

        var textBounds = new Rectangle(bounds.X + 2, bounds.Y + 2, bounds.Width - 3, bounds.Height - 3);
        var textColor = Enabled ? ForeColor : AppTheme.Muted;

        // The icon and the text are centred as one block, so an option with an icon stays
        // as balanced as one without. Past the width of the button the icon pins to the
        // left edge and the text wraps in what is left.
        var iconSize = Icon is null ? 0 : Metrics.Scale(this, Metrics.IconInline);
        var iconGap = iconSize == 0 ? 0 : Metrics.Scale(this, Metrics.IconGap);
        var available = Math.Max(0, textBounds.Width - iconSize - iconGap);
        var titleSize = TextRenderer.MeasureText(
            Text, Font, new Size(available, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        var subSize = string.IsNullOrEmpty(SubText)
            ? Size.Empty
            : TextRenderer.MeasureText(
                SubText, AppTheme.LegendFont, new Size(available, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        var contentWidth = iconSize + iconGap + Math.Max(titleSize.Width, subSize.Width);
        var fits = contentWidth <= textBounds.Width;
        var left = fits ? textBounds.X + (textBounds.Width - contentWidth) / 2 : textBounds.X;
        var textLeft = left + iconSize + iconGap;
        // Without an icon the text keeps the plain centring it had before this round.
        var centered = fits && iconSize == 0;
        var alignment = centered ? TextFormatFlags.HorizontalCenter : TextFormatFlags.Left;
        var textArea = centered
            ? textBounds
            : new Rectangle(textLeft, textBounds.Y, Math.Max(0, textBounds.Right - textLeft), textBounds.Height);

        if (Icon is { } icon)
        {
            var iconColor = !Enabled ? AppTheme.Muted : Checked ? accent : AppTheme.Muted;
            PanelIcons.Draw(
                graphics,
                icon,
                new Rectangle(left, textBounds.Y + (textBounds.Height - iconSize) / 2, iconSize, iconSize),
                iconColor);
        }

        if (string.IsNullOrEmpty(SubText))
        {
            TextRenderer.DrawText(
                graphics,
                Text,
                Font,
                textArea,
                textColor,
                alignment | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        }
        else
        {
            // Two stacked lines, each measured on its own so that the block stays centred
            // whatever the wrapping does.
            var gap = Metrics.Scale(this, Metrics.Space2);
            var top = textArea.Y + Math.Max(0, (textArea.Height - titleSize.Height - gap - subSize.Height) / 2);

            TextRenderer.DrawText(
                graphics,
                Text,
                Font,
                new Rectangle(textArea.X, top, textArea.Width, titleSize.Height),
                textColor,
                alignment | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(
                graphics,
                SubText,
                AppTheme.LegendFont,
                new Rectangle(textArea.X, top + titleSize.Height + gap, textArea.Width, subSize.Height),
                AppTheme.Muted,
                alignment | TextFormatFlags.NoPrefix);
        }

        if (Focused && ShowFocusCues)
        {
            var inset = Metrics.Scale(this, Metrics.Space3);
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
