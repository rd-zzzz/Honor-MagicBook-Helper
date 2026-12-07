using System.Drawing.Drawing2D;

namespace HonorMagicBookHelper;

/// <summary>
/// One entry of the sidebar. It stays a real RadioButton so that the arrow keys,
/// Tab and the screen reader keep working, and only the drawing is replaced:
/// an icon, a title and - for the selected entry - a rounded accent bar on the left.
///
/// The bar is rounded rather than a plain rectangle because it is the only saturated
/// element of the sidebar; a hard 3px block next to 1px hairlines looks like a
/// rendering artefact at 125 % and above.
/// </summary>
internal sealed class NavItem : RadioButton
{
    private readonly char _glyph;
    private readonly bool _iconOnly;
    private bool _hovered;
    private bool _pressed;

    internal NavItem(string text, char glyph, bool iconOnly = false)
    {
        _glyph = glyph;
        _iconOnly = iconOnly;
        SetStyle(
            ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw,
            true);
        Appearance = Appearance.Button;
        FlatStyle = FlatStyle.Flat;
        UseVisualStyleBackColor = false;
        AutoSize = false;
        Text = text;
        Font = AppTheme.BaseFont;
        BackColor = AppTheme.Sidebar;
        ForeColor = AppTheme.Foreground;
        Cursor = Cursors.Hand;
    }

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

        // The selection is a rounded block on the rail's own colour: a full-width rectangle
        // with a bar stuck to its edge read as two separate shapes at 125 % and above.
        var background = Checked
            ? _pressed ? AppTheme.Pressed(AppTheme.Surface) : AppTheme.Surface
            : _pressed ? AppTheme.Pressed(AppTheme.Sidebar)
            : _hovered ? AppTheme.Hover(AppTheme.Sidebar)
            : AppTheme.Sidebar;
        graphics.Clear(AppTheme.Sidebar);
        if (background != AppTheme.Sidebar)
        {
            var block = new Rectangle(0, 0, Width - 1, Height - 1);
            using var path = FlatPaint.RoundedRect(block, Scale(4));
            using var brush = new SolidBrush(background);
            graphics.FillPath(brush, path);
        }

        if (Checked)
        {
            var width = Math.Max(2, Scale(3));
            var insetX = Scale(6);
            var insetY = Scale(8);
            var bar = new Rectangle(insetX, insetY, width, Math.Max(width, Height - insetY * 2));
            using var brush = new SolidBrush(AppTheme.Accent);
            using var path = FlatPaint.RoundedRect(bar, width / 2);
            graphics.FillPath(brush, path);
        }

        var left = Scale(16);
        var foreground = Enabled ? ForeColor : AppTheme.Muted;
        if (_iconOnly)
        {
            // The rail is too narrow for names, so the glyph is centred and the name
            // comes from the tooltip. Without the icon font a centred first letter is
            // better than an empty rail: the fallback font draws code points as boxes.
            var text = AppTheme.IconFont is null && Text.Length > 0 ? Text[..1] : _glyph.ToString();
            TextRenderer.DrawText(
                graphics,
                text,
                AppTheme.IconFont ?? Font,
                new Rectangle(0, 0, Width, Height),
                Checked ? foreground : AppTheme.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
                    | TextFormatFlags.NoPrefix);
        }
        else
        {
            if (AppTheme.IconFont is { } iconFont)
            {
                var iconWidth = Scale(20);
                TextRenderer.DrawText(
                    graphics,
                    _glyph.ToString(),
                    iconFont,
                    new Rectangle(left, 0, iconWidth, Height),
                    Checked ? foreground : AppTheme.Muted,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                left += iconWidth + Scale(6);
            }

            TextRenderer.DrawText(
                graphics,
                Text,
                Font,
                new Rectangle(left, 0, Math.Max(0, Width - left - Scale(8)), Height),
                foreground,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        if (Focused && ShowFocusCues)
        {
            var focus = new Rectangle(Scale(4), Scale(3), Math.Max(0, Width - Scale(8)), Math.Max(0, Height - Scale(6)));
            ControlPaint.DrawFocusRectangle(graphics, focus, foreground, background);
        }
    }
}
