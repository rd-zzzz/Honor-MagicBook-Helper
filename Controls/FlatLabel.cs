namespace HonorMagicBookHelper;

/// <summary>
/// A label the panel paints itself, so that a disabled one keeps the muted colour every
/// other control uses for the disabled state.
///
/// The system draws a disabled Label as a blend of the system text colour - black - and
/// whatever is behind it. On the light card that is a readable grey; on the dark card it
/// comes out as black on dark, which is how the schedule captions, the hour values and the
/// colour temperature caption looked while their group was switched off. Labels that are
/// never disabled do not need this control: text only, no image and no border.
/// </summary>
internal sealed class FlatLabel : Label
{
    internal FlatLabel()
    {
        SetStyle(
            ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw,
            true);
        UseMnemonic = false;
    }

    protected override void OnEnabledChanged(EventArgs eventArgs)
    {
        base.OnEnabledChanged(eventArgs);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs paint)
    {
        paint.Graphics.Clear(BackColor);
        var bounds = new Rectangle(
            Padding.Left,
            Padding.Top,
            Math.Max(0, Width - Padding.Horizontal),
            Math.Max(0, Height - Padding.Vertical));
        TextRenderer.DrawText(
            paint.Graphics,
            Text,
            Font,
            bounds,
            Enabled ? ForeColor : AppTheme.Muted,
            TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | AlignmentFlags());
    }

    private TextFormatFlags AlignmentFlags() => TextAlign switch
    {
        ContentAlignment.TopCenter => TextFormatFlags.HorizontalCenter,
        ContentAlignment.TopRight => TextFormatFlags.Right,
        ContentAlignment.MiddleLeft => TextFormatFlags.VerticalCenter,
        ContentAlignment.MiddleCenter => TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter,
        ContentAlignment.MiddleRight => TextFormatFlags.VerticalCenter | TextFormatFlags.Right,
        ContentAlignment.BottomLeft => TextFormatFlags.Bottom,
        ContentAlignment.BottomCenter => TextFormatFlags.Bottom | TextFormatFlags.HorizontalCenter,
        ContentAlignment.BottomRight => TextFormatFlags.Bottom | TextFormatFlags.Right,
        _ => TextFormatFlags.Default
    };
}
