using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace HonorMagicBookHelper;

/// <summary>
/// A conclusion line with a coloured bar at its left edge.
///
/// The battery page used to end with three lines of the same muted grey: the
/// conclusion, the status line and a note. Nothing said which of them was the answer
/// to "what is the charge doing right now". The bar is that answer - it takes the
/// colour of the selected mode, so the line reads as a state rather than as one more
/// caption.
///
/// The height follows the actual wrapping, so a long conclusion wraps instead of
/// being cut off with an ellipsis.
/// </summary>
internal sealed class InfoRow : Control
{
    private string _text = string.Empty;

    internal InfoRow()
    {
        SetStyle(
            ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw,
            true);
        BackColor = AppTheme.Card;
        ForeColor = AppTheme.Muted;
        Font = AppTheme.LegendFont;
    }

    /// <summary>Colour of the bar at the left edge.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Color BarColor { get; set; } = AppTheme.Accent;


    private int BarWidth => Math.Max(2, Metrics.Scale(this, Metrics.InfoRowBarWidth));

    private int TextLeft => BarWidth + Metrics.Scale(this, Metrics.Space8);

    internal void SetText(string text)
    {
        if (text == _text)
            return;

        _text = text;
        Height = MeasureHeight();
        Invalidate();
    }

    private int MeasureHeight()
    {
        if (string.IsNullOrEmpty(_text) || Width <= 0)
            return Font.Height + Metrics.Scale(this, Metrics.Space4);

        var available = Math.Max(1, Width - TextLeft);
        var size = TextRenderer.MeasureText(
            _text, Font, new Size(available, int.MaxValue),
            TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.Left);
        return size.Height + Metrics.Scale(this, Metrics.Space4);
    }

    protected override void OnSizeChanged(EventArgs eventArgs)
    {
        base.OnSizeChanged(eventArgs);
        var height = MeasureHeight();
        if (height != Height)
            Height = height;
    }

    protected override void OnPaint(PaintEventArgs paint)
    {
        var graphics = paint.Graphics;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.Clear(BackColor);

        var bar = new Rectangle(0, Metrics.Scale(this, Metrics.Space2), BarWidth, Math.Max(1, Height - Metrics.Scale(this, Metrics.Space4)));
        using (var path = FlatPaint.RoundedRect(bar, BarWidth / 2))
        using (var brush = new SolidBrush(BarColor))
            graphics.FillPath(brush, path);

        TextRenderer.DrawText(
            graphics,
            _text,
            Font,
            new Rectangle(TextLeft, 0, Math.Max(0, Width - TextLeft), Height),
            ForeColor,
            TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
    }
}
