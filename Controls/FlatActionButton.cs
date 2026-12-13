using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace HonorMagicBookHelper;

/// <summary>
/// The fixed set of looks an action button can take. A call site picks one of them and never
/// a colour or a border of its own, so the number of ways a button can look stays the number
/// of rows in this enum.
/// </summary>
internal enum ActionButtonVariant
{
    /// <summary>Surface, separator border, body text. What most buttons use.</summary>
    Secondary,
    /// <summary>Surface, accent border, text and icon. At most one per card.</summary>
    Primary,
    /// <summary>Surface, danger border, text and icon. The action has to be confirmed first.</summary>
    Danger,
    /// <summary>
    /// No border and no surface of its own: an icon instead of a label, sitting on whatever
    /// it was placed on. For a button inside a container that already has a frame, where a
    /// second hairline would read as a doubled one.
    /// </summary>
    Icon
}

/// <summary>
/// A one-off action, drawn in the same language as <see cref="FlatChoiceButton"/>: a hairline
/// border, a small radius and hover shades derived from the surface.
///
/// The system Button it replaces had no border at all, so inside a card it read as a plain
/// block whose edge only appeared on hover - next to the bordered choice buttons it looked
/// like it came from another application.
///
/// <see cref="Variant"/> is the only thing a call site chooses. An action that needs
/// attention (disabling protection, terminating services) takes
/// <see cref="ActionButtonVariant.Danger"/>: only the border, the text and the icon are
/// tinted, the fill stays neutral.
/// </summary>
internal sealed class FlatActionButton : Button
{
    private bool _hovered;
    private bool _pressed;

    internal FlatActionButton()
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

    /// <summary>The look of the button; <see cref="ActionButtonVariant.Secondary"/> by default.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal ActionButtonVariant Variant { get; set; } = ActionButtonVariant.Secondary;

    /// <summary>
    /// An icon drawn instead of the label, for a square button whose meaning is obvious (the
    /// refresh button of the driver window). Ignored while the button has a label, and
    /// nothing is drawn when the icon font is missing.
    /// </summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal char? Glyph { get; set; }

    /// <summary>
    /// A vector icon of the control panel: centred in a square button, or placed in front
    /// of the label with the pair centred as one block. <see cref="Glyph"/> is kept for the
    /// driver window, which still draws the icon font.
    /// </summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal PanelIcon? Icon { get; set; }

    /// <summary>
    /// A state the button reports instead of an action: the icon takes the accent while
    /// it is on, which a plain button could not show.
    ///
    /// The setter repaints: the state is changed from code that has no other reason to
    /// invalidate the button, and the icon kept the old color until the pointer happened
    /// to pass over it.
    /// </summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool Active
    {
        get => _active;
        set
        {
            if (_active == value)
                return;
            _active = value;
            Invalidate();
        }
    }

    private bool _active;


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

        var bounds = new Rectangle(0, 0, Width - 1, Height - 1);
        var radius = Metrics.Scale(this, Metrics.Radius);
        // An icon button has no surface of its own: it sits on whatever it was placed on
        // and only lights up under the pointer, which is what makes it usable in a status
        // bar. Every other variant is a framed button on the surface colour, and a disabled
        // one sinks into the card: during a long operation the buttons must not look like
        // they are still waiting for a click.
        var framed = Variant != ActionButtonVariant.Icon;
        var surface = framed ? AppTheme.Surface : BackColor;
        var background = !Enabled
            ? framed ? AppTheme.Card : surface
            : _pressed ? AppTheme.Pressed(surface)
            : _hovered ? AppTheme.Hover(surface)
            : surface;

        // The variant decides the one colour the button adds to the neutral frame; a
        // disabled button goes back to the plain hairline.
        var variantColor = Variant switch
        {
            ActionButtonVariant.Primary => AppTheme.Accent,
            ActionButtonVariant.Danger => AppTheme.Danger,
            _ => AppTheme.Separator
        };

        graphics.Clear(background);
        if (framed)
        {
            using var path = FlatPaint.RoundedRect(bounds, radius);
            if (Enabled)
                FlatPaint.DrawGradientBorder(graphics, bounds, radius, variantColor, 0.08F);
            else
                using (var pen = new Pen(AppTheme.Separator))
                    graphics.DrawPath(pen, path);
        }

        var contentColor = !Enabled
            ? AppTheme.Muted
            : Variant is ActionButtonVariant.Primary or ActionButtonVariant.Danger ? variantColor : ForeColor;
        // The icon of an action is quiet unless the action needs attention: then it takes
        // the colour of the border, so the two cannot be read apart. A button that reports a
        // state takes the accent instead, which is the only place the footer uses it.
        var iconColor = !Enabled
            ? AppTheme.Muted
            : Active ? AppTheme.Accent
            : Variant is ActionButtonVariant.Primary or ActionButtonVariant.Danger ? variantColor : AppTheme.Muted;
        if (string.IsNullOrEmpty(Text))
        {
            // Square icon button: the icon is centred in the box.
            if (Icon is { } squareIcon)
            {
                var size = Math.Max(1, Math.Min(bounds.Width, bounds.Height) - Metrics.Scale(this, Metrics.Space4));
                PanelIcons.Draw(
                    graphics,
                    squareIcon,
                    new Rectangle(
                        bounds.X + (bounds.Width - size) / 2,
                        bounds.Y + (bounds.Height - size) / 2,
                        size,
                        size),
                    iconColor);
            }
            else if (Glyph is { } glyph && AppTheme.IconFont is { } iconFont)
            {
                TextRenderer.DrawText(
                    graphics,
                    glyph.ToString(),
                    iconFont,
                    new Rectangle(bounds.X + 2, bounds.Y + 2, bounds.Width - 3, bounds.Height - 3),
                    contentColor,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
        }
        else if (Icon is { } icon)
        {
            // Icon and label are centred as one block, so the button keeps its balance.
            var iconSize = Metrics.Scale(this, Metrics.IconInline);
            var gap = Metrics.Scale(this, Metrics.ActionButtonGap);
            var textSize = TextRenderer.MeasureText(Text, Font, new Size(int.MaxValue, 0), TextFormatFlags.NoPrefix);
            var total = iconSize + gap + textSize.Width;
            var left = total > bounds.Width ? bounds.X + Metrics.Scale(this, Metrics.Space2) : bounds.X + (bounds.Width - total) / 2;
            PanelIcons.Draw(
                graphics,
                icon,
                new Rectangle(left, bounds.Y + (bounds.Height - iconSize) / 2, iconSize, iconSize),
                iconColor);
            TextRenderer.DrawText(
                graphics,
                Text,
                Font,
                new Rectangle(
                    left + iconSize + gap,
                    bounds.Y + 2,
                    Math.Max(0, bounds.Right - left - iconSize - gap - 2),
                    bounds.Height - 3),
                contentColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis
                    | TextFormatFlags.NoPrefix);
        }
        else
        {
            TextRenderer.DrawText(
                graphics,
                Text,
                Font,
                new Rectangle(bounds.X + 2, bounds.Y + 2, bounds.Width - 3, bounds.Height - 3),
                contentColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
                    | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        }

        if (Focused && ShowFocusCues)
        {
            var inset = Metrics.Scale(this, Metrics.FocusInset);
            var focus = new Rectangle(inset, inset, Math.Max(0, Width - inset * 2 - 1), Math.Max(0, Height - inset * 2 - 1));
            ControlPaint.DrawFocusRectangle(graphics, focus, ForeColor, background);
        }
    }
}
