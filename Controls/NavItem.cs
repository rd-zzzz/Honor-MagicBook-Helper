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
    private readonly PanelIcon _icon;
    private readonly bool _iconOnly;
    private bool _hovered;
    private bool _pressed;

    internal NavItem(string text, PanelIcon icon, bool iconOnly = false)
    {
        _icon = icon;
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
            using var path = FlatPaint.RoundedRect(block, Metrics.Scale(this, Metrics.NavItemRadius));
            using var brush = new SolidBrush(background);
            graphics.FillPath(brush, path);
        }

        if (Checked)
        {
            var width = Math.Max(2, Metrics.Scale(this, Metrics.NavAccentBarWidth));
            var insetX = Metrics.Scale(this, Metrics.NavAccentBarInsetX);
            var insetY = Metrics.Scale(this, Metrics.NavAccentBarInsetY);
            var bar = new Rectangle(insetX, insetY, width, Math.Max(width, Height - insetY * 2));
            using var brush = new SolidBrush(AppTheme.Accent);
            using var path = FlatPaint.RoundedRect(bar, width / 2);
            graphics.FillPath(brush, path);
        }

        var left = Metrics.Scale(this, Metrics.Space16);
        var foreground = Enabled ? ForeColor : AppTheme.Muted;
        // The selected entry is the only one whose icon is drawn in the text colour; the
        // rest stay muted so the rail does not compete with the page.
        var iconColor = Checked ? foreground : AppTheme.Muted;
        var iconSize = Metrics.Scale(this, _iconOnly ? Metrics.IconRail : Metrics.IconNavLabelled);
        if (_iconOnly)
        {
            // The rail is too narrow for names, so the icon is centred and the name comes
            // from the tooltip. It is drawn larger than the inline icons of the pages:
            // the rail is the only place where an icon has to be recognised without the
            // caption next to it, and at 20 points in a 52-point rail it read as a
            // decoration rather than as the navigation itself.
            PanelIcons.Draw(
                graphics,
                _icon,
                new Rectangle((Width - iconSize) / 2, (Height - iconSize) / 2, iconSize, iconSize),
                iconColor);
        }
        else
        {
            PanelIcons.Draw(
                graphics,
                _icon,
                new Rectangle(left, (Height - iconSize) / 2, iconSize, iconSize),
                iconColor);
            left += iconSize + Metrics.Scale(this, Metrics.IconGap);

            TextRenderer.DrawText(
                graphics,
                Text,
                Font,
                new Rectangle(left, 0, Math.Max(0, Width - left - Metrics.Scale(this, Metrics.Space8)), Height),
                foreground,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        if (Focused && ShowFocusCues)
        {
            var focus = new Rectangle(Metrics.Scale(this, Metrics.Space4), Metrics.Scale(this, Metrics.Space3), Math.Max(0, Width - Metrics.Scale(this, Metrics.Space8)), Math.Max(0, Height - Metrics.Scale(this, Metrics.Space6)));
            ControlPaint.DrawFocusRectangle(graphics, focus, foreground, background);
        }
    }
}
