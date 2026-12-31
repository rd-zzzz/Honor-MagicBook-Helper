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
    Icon,
    /// <summary>
    /// No frame and no surface: text that opens or downloads something. It takes the
    /// alignment and the padding of the cell it sits in, and <see cref="FlatActionButton.Underline"/>
    /// says when it is underlined.
    /// </summary>
    Link
}

/// <summary>When a <see cref="ActionButtonVariant.Link"/> button underlines its text.</summary>
internal enum LinkUnderline
{
    /// <summary>Under the pointer only. A link inside a sentence or a status bar.</summary>
    Hover,
    /// <summary>
    /// Always. Where the underline is the only thing that says the text can be clicked - the
    /// version column of the driver window, a list of version numbers with no other cue.
    /// </summary>
    Always,
    /// <summary>Never: text that is coloured like a link but is not one.</summary>
    Never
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
/// tinted, the fill stays neutral. <see cref="ActionButtonVariant.Link"/> replaces the two
/// system controls that used to draw links - a LinkLabel and a flat Button - so that a link
/// is the same control in both windows.
/// </summary>
internal sealed class FlatActionButton : Button
{
    private bool _hovered;
    private bool _pressed;
    private Font? _underlinedFont;
    private Font? _underlinedSource;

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

    private ActionButtonVariant _variant = ActionButtonVariant.Secondary;

    /// <summary>
    /// The look of the button; <see cref="ActionButtonVariant.Secondary"/> by default. The
    /// setter repaints, like <see cref="Active"/> and <see cref="LinkColor"/>: the variant
    /// is read while painting, and a caller that swaps it has no other reason to invalidate
    /// - a row lit for a second after it was scrolled into view kept the old border and
    /// colour until the pointer happened to pass over it.
    /// </summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal ActionButtonVariant Variant
    {
        get => _variant;
        set
        {
            if (_variant == value)
                return;
            _variant = value;
            Invalidate();
        }
    }

    private Color? _linkColor;
    private LinkUnderline _underline = LinkUnderline.Hover;

    /// <summary>
    /// Text colour of a <see cref="ActionButtonVariant.Link"/> button; the accent when null.
    /// The one caller that sets it is the version column of the driver window, which passes
    /// the colour of the row's state: there the link is coloured by what it says.
    /// </summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Color? LinkColor
    {
        get => _linkColor;
        set
        {
            if (_linkColor == value)
                return;
            _linkColor = value;
            Invalidate();
        }
    }

    /// <summary>When a link underlines its text; under the pointer by default.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal LinkUnderline Underline
    {
        get => _underline;
        set
        {
            if (_underline == value)
                return;
            _underline = value;
            Invalidate();
        }
    }

    /// <summary>
    /// A vector icon of the control panel: centred in an icon-only button, or placed in
    /// front of the label with the pair centred as one block.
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
    private bool _subtleFill;
    private int _iconPaddingPoints = Metrics.Space4;

    /// <summary>
    /// Draws a subtle rounded backdrop pill on borderless <see cref="ActionButtonVariant.Icon"/>
    /// buttons while keeping the icon neutral (used inside hovered overview tiles).
    /// </summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool SubtleFill
    {
        get => _subtleFill;
        set
        {
            if (_subtleFill == value)
                return;
            _subtleFill = value;
            Invalidate();
        }
    }

    /// <summary>Inner padding (design points) around an icon-only borderless button glyph.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal int IconPaddingPoints
    {
        get => _iconPaddingPoints;
        set
        {
            if (_iconPaddingPoints == value)
                return;
            _iconPaddingPoints = Math.Max(0, value);
            Invalidate();
        }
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

        var bounds = new Rectangle(0, 0, Width - 1, Height - 1);
        var radius = Metrics.Scale(this, Metrics.Radius);
        // An icon button and a link have no surface of their own: they sit on whatever they
        // were placed on and only light up under the pointer, which is what makes them
        // usable in a status bar or a table cell. Every other variant is a framed button on
        // the surface colour, and a disabled one sinks into the card: during a long
        // operation the buttons must not look like they are still waiting for a click.
        var framed = Variant is not (ActionButtonVariant.Icon or ActionButtonVariant.Link);
        var surface = framed ? AppTheme.Surface : BackColor;
        var background = !Enabled
            ? framed ? AppTheme.Card : surface
            : _pressed ? AppTheme.Pressed(surface)
            : _hovered ? AppTheme.Hover(surface)
            : surface;

        // The variant decides the one colour the button adds to the neutral frame.
        var variantColor = Variant switch
        {
            ActionButtonVariant.Primary => AppTheme.Accent,
            ActionButtonVariant.Danger => AppTheme.Danger,
            _ => AppTheme.Separator
        };

        // Clear outer corners to the parent surface for framed buttons so rounded corners
        // never leak square Surface ears onto a darker Card backdrop.
        if (framed)
        {
            graphics.Clear(FlatPaint.BackdropColor(this));
            FlatPaint.FillAndDrawBorder(
                graphics,
                new Size(Width, Height),
                radius,
                background,
                Enabled ? variantColor : AppTheme.Separator,
                FlatPaint.StrokeWidth(this));
        }
        else if (Variant == ActionButtonVariant.Icon && (_hovered || _pressed || _subtleFill) && Width >= 4 && Height >= 4)
        {
            // Clear to BackColor so corners match the immediate surface (e.g. a rounded tile
            // whose own BackColor matches the outer card), then paint a subtle rounded chip.
            graphics.Clear(BackColor);
            var chipAlpha = !Enabled ? 0 : _pressed ? (AppTheme.IsDark ? 44 : 34) : _hovered ? (AppTheme.IsDark ? 36 : 26) : (AppTheme.IsDark ? 24 : 18);
            if (chipAlpha > 0)
            {
                using var chipPath = FlatPaint.RoundedRect(new RectangleF(0, 0, Width, Height), radius);
                using var chipBrush = new SolidBrush(Color.FromArgb(chipAlpha, AppTheme.Foreground));
                graphics.FillPath(chipBrush, chipPath);
            }
        }
        else
        {
            graphics.Clear(background);
        }

        var contentColor = !Enabled
            ? AppTheme.Muted
            : Variant switch
            {
                ActionButtonVariant.Primary => AppTheme.Accent,
                ActionButtonVariant.Danger => AppTheme.Danger,
                ActionButtonVariant.Link => LinkColor ?? AppTheme.Accent,
                _ => ForeColor
            };
        // The icon of an action is quiet unless the action needs attention: then it takes
        // the colour of the border, so the two cannot be read apart. A button that reports a
        // state takes the accent instead, which is the only place the top strip uses it.
        var iconColor = !Enabled
            ? AppTheme.Muted
            : Active ? AppTheme.Accent
            : Variant is ActionButtonVariant.Primary or ActionButtonVariant.Danger ? variantColor
            : Variant == ActionButtonVariant.Icon && (_hovered || _pressed || _subtleFill) ? ForeColor
            : AppTheme.Muted;
        if (Variant == ActionButtonVariant.Link)
        {
            // A link is text, not a button: it keeps the alignment and the padding of the
            // cell it sits in, and a disabled one is not underlined.
            var underlined = Enabled
                && (Underline == LinkUnderline.Always || (Underline == LinkUnderline.Hover && _hovered));
            var alignment = TextAlign switch
            {
                ContentAlignment.MiddleLeft or ContentAlignment.TopLeft or ContentAlignment.BottomLeft => TextFormatFlags.Left,
                ContentAlignment.MiddleRight or ContentAlignment.TopRight or ContentAlignment.BottomRight => TextFormatFlags.Right,
                _ => TextFormatFlags.HorizontalCenter
            };
            TextRenderer.DrawText(
                graphics,
                Text,
                underlined ? Underlined(Font) : Font,
                new Rectangle(
                    Padding.Left,
                    Padding.Top,
                    Math.Max(0, Width - Padding.Horizontal),
                    Math.Max(0, Height - Padding.Vertical)),
                contentColor,
                alignment
                    | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
        else if (string.IsNullOrEmpty(Text))
        {
            // Icon-only button: borderless buttons fill their frame with Space4 padding;
            // bordered buttons keep the standard inline icon size instead of scaling to the
            // full button height.
            if (Icon is { } squareIcon)
            {
                var size = Variant == ActionButtonVariant.Icon
                    ? Math.Max(1, Math.Min(bounds.Width, bounds.Height) - Metrics.Scale(this, _iconPaddingPoints))
                    : Metrics.Scale(this, Metrics.IconInline);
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

    /// <summary>
    /// The button's font with an underline, made once per font the button is given: a new
    /// Font on every paint would pile up GDI objects while the pointer moves over a link.
    /// </summary>
    private Font Underlined(Font source)
    {
        if (!ReferenceEquals(_underlinedSource, source))
        {
            _underlinedFont?.Dispose();
            _underlinedSource = source;
            _underlinedFont = new Font(source, source.Style | FontStyle.Underline);
        }

        return _underlinedFont!;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _underlinedFont?.Dispose();

        base.Dispose(disposing);
    }
}
