namespace HonorPCHelper;

/// <summary>
/// Полоса 0–100 % с выделенным рабочим диапазоном заряда. Нужна, чтобы
/// «40–70 %» читалось как положение на шкале, а не как два числа в тексте:
/// у режимов Home/Office/Travel разница видна только когда диапазоны стоят
/// рядом на одной оси.
///
/// Только чтение: значения ставит страница, кликов здесь нет.
/// </summary>
internal sealed class RangeBar : Control
{
    private int _start;
    private int _end = 100;

    internal RangeBar()
    {
        SetStyle(
            ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw,
            true);
        BackColor = AppTheme.Card;
        ForeColor = AppTheme.Muted;
        Font = AppTheme.LegendFont;
        Height = Font.Height * 2 + (int)Math.Round(DeviceDpi / 96F * 10);
    }

    private float ScaleFactor => DeviceDpi / 96F;

    internal void SetRange(int start, int end)
    {
        start = Math.Clamp(start, 0, 100);
        end = Math.Clamp(end, 0, 100);
        if (end < start)
            (start, end) = (end, start);
        if (start == _start && end == _end)
            return;

        _start = start;
        _end = end;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs paint)
    {
        var graphics = paint.Graphics;
        graphics.Clear(BackColor);

        var trackHeight = Math.Max(2, (int)Math.Round(4 * ScaleFactor));
        var bottom = Height - (int)Math.Round(5 * ScaleFactor);
        var top = bottom - trackHeight;
        var left = 0;
        var right = Math.Max(1, Width - 1);

        var startX = BandPosition(_start, left, right);
        var endX = BandPosition(_end, left, right);

        using (var track = new SolidBrush(AppTheme.Surface))
            graphics.FillRectangle(track, left, top, right - left, trackHeight);
        using (var band = new SolidBrush(AppTheme.Accent))
            graphics.FillRectangle(band, startX, top, Math.Max(1, endX - startX), trackHeight);

        // Засечки на границах диапазона: полоска в 4 точки сама по себе
        // не говорит, где именно начинается «70–90 %».
        var tick = (int)Math.Round(3 * ScaleFactor);
        using (var pen = new Pen(AppTheme.SelectedBorder))
        {
            graphics.DrawLine(pen, startX, top - tick, startX, top + trackHeight + tick);
            graphics.DrawLine(pen, endX, top - tick, endX, top + trackHeight + tick);
        }

        var labelHeight = Font.Height;
        DrawPercent(graphics, _start, startX, 0, labelHeight);
        DrawPercent(graphics, _end, endX, 0, labelHeight);
    }

    private static int BandPosition(int percent, int left, int right)
        => left + (int)Math.Round((right - left) * (percent / 100.0));

    private void DrawPercent(Graphics graphics, int percent, int centerX, int top, int height)
    {
        var text = percent + "%";
        var size = TextRenderer.MeasureText(text, Font);
        var left = Math.Clamp(centerX - size.Width / 2, 0, Math.Max(0, Width - size.Width));
        TextRenderer.DrawText(
            graphics,
            text,
            Font,
            new Rectangle(left, top, size.Width, height),
            ForeColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
                | TextFormatFlags.NoPrefix);
    }
}
