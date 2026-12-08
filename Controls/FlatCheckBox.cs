using System.ComponentModel;

namespace HonorMagicBookHelper;

/// <summary>
/// Flat checkbox without the system blue accent. It remains a real CheckBox:
/// space, Tab and the screen reader work as usual; only the drawing changes -
/// a square with a border, an accent fill and a check mark.
/// </summary>
internal sealed class FlatCheckBox : CheckBox
{
    internal FlatCheckBox()
    {
        SetStyle(
            ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw,
            true);
        AutoSize = false;
        Height = AppTheme.BaseFont.Height + 8;
        BackColor = AppTheme.Card;
        ForeColor = AppTheme.Foreground;
        Font = AppTheme.BaseFont;
        Cursor = Cursors.Hand;
    }

    /// <summary>
    /// Icon in front of the box, so that a checkbox row names the thing it toggles the same
    /// way a switch row does. It takes the accent colour while the box is ticked, which is
    /// the only state a checkbox has to show.
    /// </summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal PanelIcon? Icon { get; set; }


    private int Scale(int value) => Math.Max(1, Metrics.Scale(this, value));

    private int BoxSize => Metrics.Scale(this, 13);
    private int IconSize => Metrics.Scale(this, Metrics.IconInline);
    private int Gap => Metrics.Scale(this, Metrics.Space8);
    private int ContentLeft => Icon is null ? 0 : IconSize + Gap;

    public override Size GetPreferredSize(Size proposedSize)
        => new(
            ContentLeft + TextRenderer.MeasureText(Text, Font).Width + BoxSize + Gap,
            Math.Max(Font.Height + 4, BoxSize + 4));

    protected override void OnPaint(PaintEventArgs paint)
    {
        paint.Graphics.Clear(BackColor);

        if (Icon is { } icon)
        {
            var iconColor = !Enabled ? AppTheme.Muted : Checked ? AppTheme.Accent : AppTheme.Muted;
            PanelIcons.Draw(
                paint.Graphics,
                icon,
                new Rectangle(0, (Height - IconSize) / 2, IconSize, IconSize),
                iconColor);
        }

        var box = BoxSize;
        var top = (Height - box) / 2;
        var boxRect = new Rectangle(ContentLeft, top, box, box);

        var border = Enabled ? AppTheme.Separator : AppTheme.Separator;
        using (var borderPen = new Pen(border))
            paint.Graphics.DrawRectangle(borderPen, boxRect);

        if (Checked)
        {
            using var fill = new SolidBrush(Enabled ? AppTheme.Accent : AppTheme.Muted);
            paint.Graphics.FillRectangle(fill, boxRect.X + 1, boxRect.Y + 1, boxRect.Width - 1, boxRect.Height - 1);
            using var tick = new Pen(Enabled ? Color.White : AppTheme.Background, Math.Max(1.5F, box / 8F));
            var left = boxRect.X + box * 0.22F;
            var middle = boxRect.X + box * 0.44F;
            var right = boxRect.X + box * 0.78F;
            var upper = boxRect.Y + box * 0.52F;
            var lower = boxRect.Y + box * 0.74F;
            paint.Graphics.DrawLines(tick,
            [
                new PointF(left, upper),
                new PointF(middle, lower),
                new PointF(right, boxRect.Y + box * 0.28F)
            ]);
        }

        var textLeft = ContentLeft + box + Gap;
        var textRect = new Rectangle(textLeft, 0, Math.Max(0, Width - textLeft), Height);
        TextRenderer.DrawText(
            paint.Graphics,
            Text,
            Font,
            textRect,
            Enabled ? ForeColor : AppTheme.Muted,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);

        if (Focused)
        {
            var focusRect = new Rectangle(textLeft - 1, 1, Math.Max(0, Width - textLeft - 1), Height - 3);
            ControlPaint.DrawFocusRectangle(paint.Graphics, focusRect, ForeColor, BackColor);
        }
    }
}
