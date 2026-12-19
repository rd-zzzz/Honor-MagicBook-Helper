using System.Drawing.Drawing2D;

namespace HonorMagicBookHelper;

/// <summary>
/// A 0–100 % bar with the working charge range highlighted. Needed so that
/// «40–70 %» reads as a position on the scale, not as two numbers in the text:
/// in the Home/Office/Travel modes the difference is visible only when the ranges sit
/// next to each other on the same axis.
///
/// Read-only: the page sets the values, there are no clicks here.
/// </summary>
internal sealed class RangeBar : Control
{
    private int _start;
    private int _end = 100;
    private int? _marker;

    internal RangeBar()
    {
        SetStyle(
            ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw,
            true);
        BackColor = AppTheme.Card;
        ForeColor = AppTheme.Muted;
        Font = AppTheme.LegendFont;
        Height = Font.Height * 2 + Metrics.Scale(this, Metrics.RangeBarTopPadding);
    }

    protected override void OnDpiChangedAfterParent(EventArgs eventArgs)
    {
        base.OnDpiChangedAfterParent(eventArgs);
        Height = Font.Height * 2 + Metrics.Scale(this, Metrics.RangeBarTopPadding);
        Invalidate();
    }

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

    /// <summary>
    /// Current charge in percent, drawn as a marker on the axis; null hides it.
    /// Without the marker "87 %" exists only as text: the axis shows the allowed range,
    /// and "where am I in it" needs a second look at the conclusion line.
    /// </summary>
    internal void SetMarker(int? percent)
    {
        var value = percent is { } current ? Math.Clamp(current, 0, 100) : (int?)null;
        if (value == _marker)
            return;

        _marker = value;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs paint)
    {
        var graphics = paint.Graphics;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.Clear(BackColor);

        var trackHeight = Math.Max(2, Metrics.Scale(this, Metrics.RangeBarTrackHeight));
        var bottom = Height - Metrics.Scale(this, Metrics.RangeBarBottomInset);
        var top = bottom - trackHeight;
        var left = 0;
        var right = Math.Max(1, Width - 1);
        var radius = Metrics.Scale(this, Metrics.RangeBarTrackRadius);

        var startX = BandPosition(_start, left, right);
        var endX = BandPosition(_end, left, right);

        using (var track = new SolidBrush(AppTheme.Surface))
        using (var trackPath = FlatPaint.RoundedRect(new Rectangle(left, top, right - left, trackHeight), radius))
            graphics.FillPath(track, trackPath);
        using (var band = new SolidBrush(AppTheme.Accent))
        using (var bandPath = FlatPaint.RoundedRect(
                   new Rectangle(startX, top, Math.Max(1, endX - startX), trackHeight), radius))
            graphics.FillPath(band, bandPath);

        // Ticks at the range boundaries: a strip by itself
        // does not say exactly where «70–90 %» begins.
        var tick = Metrics.Scale(this, Metrics.RangeBarTickLength);
        using (var pen = new Pen(AppTheme.Accent))
        {
            graphics.DrawLine(pen, startX, top - tick, startX, top + trackHeight + tick);
            graphics.DrawLine(pen, endX, top - tick, endX, top + trackHeight + tick);
        }

        // The two ends of the axis. Without them the bar is a strip floating in the card:
        // «70 %» and «90 %» say where the band is, not how much of the axis is left, and a
        // band at 95–100 % looks the same as one at 40–45 %. The ticks are shorter and
        // quieter than the band ones - they are the scale, not the value.
        using (var endPen = new Pen(FlatPaint.Interpolate(AppTheme.Muted, BackColor, 0.35F)))
        {
            var endTick = Math.Max(1, tick - 1);
            graphics.DrawLine(endPen, left, top - endTick, left, top + trackHeight + endTick);
            graphics.DrawLine(endPen, right, top - endTick, right, top + trackHeight + endTick);
        }

        if (_marker is { } marker)
        {
            // A pointer above the track plus a stroke through it: readable whether the
            // marker sits inside the band, on its edge or outside it.
            var markerX = BandPosition(marker, left, right);
            var half = Math.Max(2, Metrics.Scale(this, Metrics.RangeBarMarkerHalfWidth));
            var height = Math.Max(3, Metrics.Scale(this, Metrics.RangeBarMarkerHeight));
            var apex = top - Metrics.Scale(this, Metrics.RangeBarMarkerGap);
            var stroke = Math.Max(2, Metrics.Scale(this, Metrics.RangeBarMarkerStroke));
            using var brush = new SolidBrush(AppTheme.Foreground);
            graphics.FillPolygon(brush, new[]
            {
                new Point(markerX - half, apex - height),
                new Point(markerX + half, apex - height),
                new Point(markerX, apex)
            });
            graphics.FillRectangle(brush, markerX - stroke / 2, top, stroke, trackHeight);
        }

        var labelHeight = Font.Height;
        var startLabel = PercentRect(_start, startX, labelHeight);
        var endLabel = PercentRect(_end, endX, labelHeight);
        if (startLabel.IntersectsWith(endLabel))
        {
            // 0–100 % or a degenerate range: keep the two labels side by side around the
            // middle instead of drawing them on top of each other.
            var gap = Metrics.Scale(this, Metrics.RangeBarLabelGap);
            var middle = (startX + endX) / 2;
            startLabel.X = Math.Clamp(middle - startLabel.Width - gap, 0, Math.Max(0, Width - startLabel.Width));
            endLabel.X = Math.Clamp(middle + gap, 0, Math.Max(0, Width - endLabel.Width));
        }

        DrawPercent(graphics, _start, startLabel);
        DrawPercent(graphics, _end, endLabel);

        // The ends of the axis share the label row and are drawn dimmer. A range that
        // reaches an end (95–100 %) would overlap its label, so that end is dropped:
        // the tick still marks it, and the range label already says «100 %».
        var endColor = FlatPaint.Interpolate(ForeColor, BackColor, 0.5F);
        var zero = EdgeRect("0%", right: false, labelHeight);
        if (!zero.IntersectsWith(startLabel) && !zero.IntersectsWith(endLabel))
            DrawLabel(graphics, "0%", zero, endColor);
        var full = EdgeRect("100%", right: true, labelHeight);
        if (!full.IntersectsWith(startLabel) && !full.IntersectsWith(endLabel))
            DrawLabel(graphics, "100%", full, endColor);
    }

    private Rectangle EdgeRect(string text, bool right, int height)
    {
        var size = TextRenderer.MeasureText(text, Font);
        var left = right ? Math.Max(0, Width - size.Width) : 0;
        return new Rectangle(left, 0, size.Width, height);
    }

    private void DrawLabel(Graphics graphics, string text, Rectangle bounds, Color color) => TextRenderer.DrawText(
        graphics,
        text,
        Font,
        bounds,
        color,
        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

    private static int BandPosition(int percent, int left, int right)
        => left + (int)Math.Round((right - left) * (percent / 100.0));

    private Rectangle PercentRect(int percent, int centerX, int height)
    {
        var size = TextRenderer.MeasureText(percent + "%", Font);
        var left = Math.Clamp(centerX - size.Width / 2, 0, Math.Max(0, Width - size.Width));
        return new Rectangle(left, 0, size.Width, height);
    }

    private void DrawPercent(Graphics graphics, int percent, Rectangle bounds) => TextRenderer.DrawText(
        graphics,
        percent + "%",
        Font,
        bounds,
        ForeColor,
        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
}
