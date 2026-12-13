using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace HonorMagicBookHelper;

/// <summary>
/// The small graphic at the bottom of an overview tile. A number alone says what the
/// value is; the meter says where it sits on the scale the setting belongs to, which is
/// the part that needs a second look when it is written as text.
///
/// Two shapes, because the settings are not all the same kind of scale:
/// <see cref="MeterKind.Segments"/> for a choice between a few levels (backlight,
/// performance mode, the refresh-rate pair) and <see cref="MeterKind.Range"/> for a
/// position on a 0–100 axis (the charge range and the current charge).
///
/// Read-only: the tile sets the values, there are no clicks here.
/// </summary>
internal sealed class TileMeter : Control
{
    internal enum MeterKind
    {
        Segments,
        Range
    }

    private readonly MeterKind _kind;
    private int _segments = 2;
    private int? _selected;
    private int _bandStart;
    private int _bandEnd = 100;
    private int? _marker;

    internal TileMeter(MeterKind kind)
    {
        _kind = kind;
        SetStyle(
            ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw,
            true);
        BackColor = AppTheme.Card;
    }

    /// <summary>Semantic colour of the live part; <see cref="Tone.Accent"/> by default.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Tone Tone { get; set; } = Tone.Accent;


    private int Thickness => Math.Max(2, Metrics.Scale(this, Metrics.Space4));

    /// <summary>How many levels the scale has, and which one is live.</summary>
    internal void SetSegments(int count, int? selected)
    {
        count = Math.Clamp(count, 1, 6);
        selected = selected is { } index && index >= 0 && index < count ? index : null;
        if (count == _segments && selected == _selected)
            return;

        _segments = count;
        _selected = selected;
        Invalidate();
    }

    /// <summary>The allowed band on a 0–100 axis and the current position on it.</summary>
    internal void SetRange(int start, int end, int? marker)
    {
        start = Math.Clamp(start, 0, 100);
        end = Math.Clamp(end, 0, 100);
        if (end < start)
            (start, end) = (end, start);
        marker = marker is { } value ? Math.Clamp(value, 0, 100) : null;
        if (start == _bandStart && end == _bandEnd && marker == _marker)
            return;

        _bandStart = start;
        _bandEnd = end;
        _marker = marker;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs paint)
    {
        var graphics = paint.Graphics;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.Clear(BackColor);

        var tint = AppTheme.ToneColor(Tone);
        var top = Math.Max(0, (Height - Thickness) / 2);
        var left = 0;
        var right = Math.Max(1, Width - 1);
        var radius = Thickness / 2;

        if (_kind == MeterKind.Range)
        {
            using (var track = new SolidBrush(AppTheme.Separator))
            using (var path = FlatPaint.RoundedRect(new Rectangle(left, top, right - left, Thickness), radius))
                graphics.FillPath(track, path);

            var startX = Position(_bandStart, left, right);
            var endX = Position(_bandEnd, left, right);
            using (var band = new SolidBrush(tint))
            using (var path = FlatPaint.RoundedRect(
                       new Rectangle(startX, top, Math.Max(1, endX - startX), Thickness), radius))
                graphics.FillPath(band, path);

            if (_marker is { } marker)
            {
                // A stroke through the whole track rather than a knob on it: at four
                // pixels of height a knob would cover the band it is supposed to sit in.
                var markerX = Position(marker, left, right);
                var stroke = Math.Max(2, Metrics.Scale(this, Metrics.Space2));
                using var brush = new SolidBrush(AppTheme.Foreground);
                graphics.FillRectangle(brush, markerX - stroke / 2, 0, stroke, Height);
            }

            return;
        }

        var gap = Math.Max(1, Metrics.Scale(this, Metrics.TileMeterSegmentGap));
        var width = (right - left - gap * (_segments - 1)) / (double)_segments;
        for (var index = 0; index < _segments; index++)
        {
            var x = left + (int)Math.Round(index * (width + gap));
            var segmentWidth = Math.Max(1, (int)Math.Round(width));
            var live = _selected == index;
            using var brush = new SolidBrush(live ? tint : AppTheme.Separator);
            using var path = FlatPaint.RoundedRect(new Rectangle(x, top, segmentWidth, Thickness), radius);
            graphics.FillPath(brush, path);
        }
    }

    private static int Position(int percent, int left, int right)
        => left + (int)Math.Round((right - left) * (percent / 100.0));
}
