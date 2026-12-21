using System.Drawing.Drawing2D;

namespace HonorMagicBookHelper;

/// <summary>
/// Drawing primitives shared by the flat controls. They live in one place because
/// three controls (choice button, navigation item, status line) have to agree on
/// what a border and a corner look like: a second copy of the rounded rectangle
/// would drift from the first as soon as one of them is adjusted.
///
/// A border is one flat stroke. It used to fade from a lighter top edge to the side
/// colour, which made every button look lit from above; the interface is flat, and since
/// the choice button dropped its tinted top edge no flat control draws a gradient at all.
/// </summary>
internal static class FlatPaint
{
    internal static GraphicsPath RoundedRect(Rectangle bounds, int radius)
        => RoundedRect((RectangleF)bounds, radius);

    internal static GraphicsPath RoundedRect(RectangleF bounds, float radius)
    {
        var path = new GraphicsPath();
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return path;

        radius = Math.Min(radius, Math.Min(bounds.Width, bounds.Height) / 2F);
        if (radius <= 0)
        {
            path.AddRectangle(bounds);
            return path;
        }

        var diameter = radius * 2;
        path.StartFigure();
        path.AddArc(bounds.X, bounds.Y, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Y, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    /// <summary>
    /// Integer physical stroke width scaled to the control's monitor DPI, never fractional
    /// and never below one pixel so horizontal and vertical borders stay crisp instead of
    /// splitting across adjacent pixels.
    /// </summary>
    internal static int StrokeWidth(Control control, int points = 1)
        => Math.Max(1, Metrics.Scale(control, points));

    /// <summary>
    /// Nearest opaque ancestor background colour, used to clear the four corners outside a
    /// rounded control without falling into GDI+'s transparent-to-black trap.
    /// </summary>
    internal static Color BackdropColor(Control control)
    {
        for (var parent = control.Parent; parent is not null; parent = parent.Parent)
        {
            if (parent.BackColor.A == 255)
                return parent.BackColor;
        }

        return AppTheme.Card;
    }

    /// <summary>
    /// A flat stroke that lies inside the control. Under <see cref="PixelOffsetMode.HighQuality"/>
    /// pixel centres sit at .5, so insetting by half the integer width places the outer edge
    /// at 0 and the inner edge on whole pixels with no sub-pixel blur or right/bottom clipping.
    /// </summary>
    internal static void DrawBorder(Graphics graphics, Size size, int radius, Color color, int width = 1)
    {
        var previousOffset = graphics.PixelOffsetMode;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        try
        {
            var inset = width / 2F;
            using var path = RoundedRect(
                new RectangleF(inset, inset, Math.Max(1F, size.Width - width), Math.Max(1F, size.Height - width)),
                Math.Max(0F, radius - inset));
            using var pen = new Pen(color, width);
            graphics.DrawPath(pen, path);
        }
        finally
        {
            graphics.PixelOffsetMode = previousOffset;
        }
    }

    /// <summary>
    /// Fills and strokes a rounded control using the same inset path under
    /// <see cref="PixelOffsetMode.HighQuality"/> so the fill stops cleanly under the border's
    /// centreline without leaking square corners or leaving an anti-aliased seam.
    /// </summary>
    internal static void FillAndDrawBorder(
        Graphics graphics,
        Size size,
        int radius,
        Color fillColor,
        Color borderColor,
        int borderWidth = 1)
    {
        var previousOffset = graphics.PixelOffsetMode;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        try
        {
            var inset = borderWidth / 2F;
            using var path = RoundedRect(
                new RectangleF(
                    inset,
                    inset,
                    Math.Max(1F, size.Width - borderWidth),
                    Math.Max(1F, size.Height - borderWidth)),
                Math.Max(0F, radius - inset));
            using var brush = new SolidBrush(fillColor);
            graphics.FillPath(brush, path);
            using var pen = new Pen(borderColor, borderWidth);
            graphics.DrawPath(pen, path);
        }
        finally
        {
            graphics.PixelOffsetMode = previousOffset;
        }
    }

    /// <summary>Linear blend between two colours; used by the short fades.</summary>
    internal static Color Interpolate(Color from, Color to, float amount) => Color.FromArgb(
        (int)(from.A + (to.A - from.A) * amount),
        (int)(from.R + (to.R - from.R) * amount),
        (int)(from.G + (to.G - from.G) * amount),
        (int)(from.B + (to.B - from.B) * amount));
}
