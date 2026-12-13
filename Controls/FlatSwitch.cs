using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace HonorMagicBookHelper;

/// <summary>
/// An on/off switch. The settings it replaces were check boxes, and a square with a tick
/// reads as "one more option to tick" rather than "this feature is on" - with five of them
/// on four pages the window looked like a form instead of a control panel.
///
/// The row is laid out as icon, name, switch: the name is read from the left like every
/// other row of a card, and the state is read from the right, so a column of switches
/// lines up instead of starting wherever each label happens to end.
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

    /// <summary>
    /// Icon in front of the name. It takes the accent colour while the switch is on, so
    /// the row can be read at a glance without looking for the track.
    /// </summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal PanelIcon? Icon { get; set; }


    private int TrackWidth => Metrics.Scale(this, Metrics.SwitchTrackWidth);
    private int TrackHeight => Metrics.Scale(this, Metrics.SwitchTrackHeight);
    private int KnobSize => Metrics.Scale(this, Metrics.SwitchKnobSize);
    private int IconSize => Metrics.Scale(this, Metrics.IconInline);
    private int Gap => Metrics.Scale(this, Metrics.Space8);
    private int ContentLeft => Icon is null ? 0 : IconSize + Gap;

    public override Size GetPreferredSize(Size proposedSize) => new(
        ContentLeft + TextRenderer.MeasureText(Text, Font).Width + Gap + TrackWidth,
        Math.Max(Font.Height + Metrics.Scale(this, Metrics.Space6), TrackHeight + Metrics.Scale(this, Metrics.Space4)));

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
        var track = new Rectangle(Math.Max(0, Width - TrackWidth), top, TrackWidth, TrackHeight);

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

        if (Icon is { } icon)
        {
            var iconColor = !Enabled ? AppTheme.Muted : Checked ? AppTheme.Accent : AppTheme.Muted;
            PanelIcons.Draw(
                graphics,
                icon,
                new Rectangle(0, (Height - IconSize) / 2, IconSize, IconSize),
                iconColor);
        }

        var textLeft = ContentLeft;
        TextRenderer.DrawText(
            graphics,
            Text,
            Font,
            new Rectangle(textLeft, 0, Math.Max(0, track.Left - Gap - textLeft), Height),
            Enabled ? ForeColor : AppTheme.Muted,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis
                | TextFormatFlags.NoPrefix);

        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(graphics, track, ForeColor, BackColor);
    }
}
