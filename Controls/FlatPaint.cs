using System.Drawing.Drawing2D;

namespace HonorMagicBookHelper;

/// <summary>
/// Drawing primitives shared by the flat controls. They live in one place because
/// three controls (choice button, navigation item, status line) have to agree on
/// what a border and a corner look like: a second copy of the rounded rectangle
/// would drift from the first as soon as one of them is adjusted.
///
/// A border is one flat stroke. It used to fade from a lighter top edge to the side
/// colour, which made every button look lit from above; the interface is flat, so the
/// only gradient left is the tint above a selected option, which the choice button
/// draws itself.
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

    /// <summary>Linear blend between two colours; used by the short fades.</summary>
    internal static Color Interpolate(Color from, Color to, float amount) => Color.FromArgb(
        (int)(from.A + (to.A - from.A) * amount),
        (int)(from.R + (to.R - from.R) * amount),
        (int)(from.G + (to.G - from.G) * amount),
        (int)(from.B + (to.B - from.B) * amount));
}
