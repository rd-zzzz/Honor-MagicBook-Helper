using System.Drawing.Drawing2D;

namespace HonorMagicBookHelper;

/// <summary>
/// An on/off switch. The settings it replaces were check boxes, and a square with a tick
/// reads as "one more option to tick" rather than "this feature is on" - with five of them
/// on four pages the window looked like a form instead of a control panel.
///
/// It stays a real CheckBox: Checked, CheckedChanged, Tab, space and the screen reader
/// behave exactly as before, so no page logic changes - only the drawing is replaced.
/// </summary>
internal sealed class FlatSwitch : CheckBox
{
    private bool _hovered;

    internal FlatSwitch()
    {
        SetStyle(
            ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw,
            true);
        AutoSize = false;
        BackColor = AppTheme.Card;
        ForeColor = AppTheme.Foreground;
        Font = AppTheme.BaseFont;
        Cursor = Cursors.Hand;
    }

    private int Scale(int value) => (int)Math.Round(value * DeviceDpi / 96F);

    private int TrackWidth => Scale(34);
    private int TrackHeight => Scale(18);
    private int KnobSize => Scale(12);

    public override Size GetPreferredSize(Size proposedSize) => new(
        TextRenderer.MeasureText(Text, Font).Width + TrackWidth + Scale(12),
        Math.Max(Font.Height + Scale(6), TrackHeight + Scale(4)));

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
        graphics.Clear(BackColor);

        var top = Math.Max(0, (Height - TrackHeight) / 2);
        var track = new Rectangle(0, top, TrackWidth, TrackHeight);

        // A disabled switch keeps the neutral track: an accent track on something that
        // cannot be clicked reads as "on and available".
        Color trackColor;
        if (!Enabled)
            trackColor = AppTheme.Separator;
        else if (Checked)
            trackColor = AppTheme.Accent;
        else
            trackColor = _hovered ? AppTheme.Hover(AppTheme.Separator) : AppTheme.Separator;

        using (var path = FlatPaint.RoundedRect(track, TrackHeight / 2))
        using (var fill = new SolidBrush(trackColor))
            graphics.FillPath(fill, path);

        var inset = Math.Max(1, (TrackHeight - KnobSize) / 2);
        var knobLeft = Checked ? track.Right - inset - KnobSize : track.Left + inset;
        using (var knob = new SolidBrush(Enabled ? Color.White : AppTheme.Muted))
            graphics.FillEllipse(knob, knobLeft, top + inset, KnobSize, KnobSize);

        var textLeft = TrackWidth + Scale(10);
        TextRenderer.DrawText(
            graphics,
            Text,
            Font,
            new Rectangle(textLeft, 0, Math.Max(0, Width - textLeft), Height),
            Enabled ? ForeColor : AppTheme.Muted,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis
                | TextFormatFlags.NoPrefix);

        if (Focused && ShowFocusCues)
        {
            var focus = new Rectangle(0, top, TrackWidth, TrackHeight);
            ControlPaint.DrawFocusRectangle(graphics, focus, ForeColor, BackColor);
        }
    }
}
