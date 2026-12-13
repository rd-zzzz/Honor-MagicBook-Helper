using System.Drawing.Drawing2D;

namespace HonorMagicBookHelper;

/// <summary>
/// Drawing primitives shared by the flat controls. They live in one place because
/// three controls (choice button, navigation item, status line) have to agree on
/// what a border and a corner look like: a second copy of the rounded rectangle
/// would drift from the first as soon as one of them is adjusted.
///
/// The border is not a flat stroke. Its top edge is lighter than its sides, which
/// is what makes a selected control read as "lit" instead of "outlined"; the
/// lighter part covers only the top quarter, so the sides stay quiet.
/// </summary>
internal static class FlatPaint
{
    internal static GraphicsPath RoundedRect(Rectangle bounds, int radius)
        => RoundedRect((RectangleF)bounds, radius);

    internal static GraphicsPath RoundedRect(RectangleF bounds, float radius)
    {
        var path = new GraphicsPath();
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
    /// A flat stroke that lies inside the control. A pen is centred on the path it draws, so
    /// the path is inset by half the width: nothing falls outside the clip region, and the
    /// stroke lands on whole pixels - a one-pixel border is one crisp pixel rather than two
    /// half-covered ones.
    /// </summary>
    internal static void DrawBorder(Graphics graphics, Size size, int radius, Color color, int width = 1)
    {
        var inset = width / 2F;
        using var path = RoundedRect(
            new RectangleF(inset, inset, Math.Max(1F, size.Width - width), Math.Max(1F, size.Height - width)),
            Math.Max(0F, radius - inset));
        using var pen = new Pen(color, width);
        graphics.DrawPath(pen, path);
    }

    /// <summary>
    /// Stroke whose colour fades from a lightened top edge to the side colour.
    /// <paramref name="topLighten"/> is a fraction of the distance to white.
    /// </summary>
    internal static void DrawGradientBorder(
        Graphics graphics, Rectangle bounds, int radius, Color sideColor, float topLighten = 0.15f)
    {
        var top = Color.FromArgb(
            sideColor.A,
            (int)(sideColor.R + (255 - sideColor.R) * topLighten),
            (int)(sideColor.G + (255 - sideColor.G) * topLighten),
            (int)(sideColor.B + (255 - sideColor.B) * topLighten));

        using var path = RoundedRect(bounds, radius);
        using var brush = new LinearGradientBrush(
            new PointF(0, bounds.Y - 1), new PointF(0, bounds.Bottom + 1), top, sideColor);
        brush.InterpolationColors = new ColorBlend(3)
        {
            Colors = [top, top, sideColor],
            Positions = [0f, 0.25f, 1f]
        };
        using var pen = new Pen(brush);
        graphics.DrawPath(pen, path);
    }

    /// <summary>Linear blend between two colours; used by the short fades.</summary>
    internal static Color Interpolate(Color from, Color to, float amount) => Color.FromArgb(
        (int)(from.A + (to.A - from.A) * amount),
        (int)(from.R + (to.R - from.R) * amount),
        (int)(from.G + (to.G - from.G) * amount),
        (int)(from.B + (to.B - from.B) * amount));
}
