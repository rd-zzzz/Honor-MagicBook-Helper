using Microsoft.Win32;
using System.Drawing.Drawing2D;

namespace HonorMagicBookHelper;

internal static class TrayIconFactory
{
    // There are only eight icons in total: two themes times two modes and two update
    // states. UserPreferenceChanged arrives in bursts on any change of
    // system settings, so the finished icons are reused rather than
    // redrawn together with the GDI handle.
    private static readonly Lock Gate = new();
    private static readonly Dictionary<(int Size, bool Dark, bool Performance, bool Update), Icon> Cache = [];

    /// <summary>The update dot - the same red as in the driver window.</summary>
    private static readonly Color UpdateAccent = Color.FromArgb(255, 45, 45);

    internal static bool IsDarkTheme
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var value = key?.GetValue("SystemUsesLightTheme") ?? key?.GetValue("AppsUseLightTheme");
            return value is int light && light == 0;
        }
    }

    /// <summary>
    /// Returns the tray icon. The icon belongs to the factory and lives until the
    /// process exits - the caller does not need to dispose it.
    /// </summary>
    internal static Icon Create(bool performanceMode, bool updateAvailable = false)
    {
        const int smCxSmallIcon = 49;
        var size = Math.Max(16, NativeMethods.GetSystemMetrics(smCxSmallIcon));
        var dark = IsDarkTheme;
        lock (Gate)
        {
            if (Cache.TryGetValue((size, dark, performanceMode, updateAvailable), out var cached))
                return cached;

            var icon = Render(size, dark, performanceMode, updateAvailable);
            Cache[(size, dark, performanceMode, updateAvailable)] = icon;
            return icon;
        }
    }

    private static Icon Render(int size, bool dark, bool performanceMode, bool updateAvailable)
    {
        using var bitmap = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            graphics.Clear(Color.Transparent);

            var foreground = dark ? Color.White : Color.FromArgb(30, 30, 30);
            var scale = size / 16F;
            var stroke = Math.Max(1.2F, MathF.Round(scale * 1.25F * 2F) / 2F);
            var outer = RectangleF.FromLTRB(2F * scale, 2F * scale, 14F * scale, 14F * scale);
            using var outerPath = FlatPaint.RoundedRect(outer, 2.8F * scale);

            var leftX = 5.75F * scale;
            var rightX = 10.25F * scale;
            var topY = (performanceMode ? 5.1F : 5.2F) * scale;
            var bottomY = (performanceMode ? 10.9F : 10.8F) * scale;
            var midY = 8F * scale;

            if (performanceMode)
            {
                using var fill = new SolidBrush(foreground);
                graphics.FillPath(fill, outerPath);
                graphics.CompositingMode = CompositingMode.SourceCopy;
                using var cutout = new Pen(Color.Transparent, Math.Max(1.25F, stroke * 1.05F))
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round,
                };
                DrawLetterH(graphics, cutout, leftX, rightX, topY, bottomY, midY);
                graphics.CompositingMode = CompositingMode.SourceOver;
            }
            else
            {
                using var pen = new Pen(foreground, stroke) { LineJoin = LineJoin.Round };
                graphics.DrawPath(pen, outerPath);
                using var letterPen = new Pen(foreground, stroke)
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round,
                };
                DrawLetterH(graphics, letterPen, leftX, rightX, topY, bottomY, midY);
            }

            if (updateAvailable)
                DrawUpdateDot(graphics, size, scale, Math.Max(1F, MathF.Round(scale)));
        }

        var handle = bitmap.GetHicon();
        try
        {
            using var icon = Icon.FromHandle(handle);
            return (Icon)icon.Clone();
        }
        finally
        {
            NativeMethods.DestroyIcon(handle);
        }
    }

    private static void DrawLetterH(
        Graphics graphics, Pen pen, float leftX, float rightX, float topY, float bottomY, float midY)
    {
        graphics.DrawLine(pen, leftX, topY, leftX, bottomY);
        graphics.DrawLine(pen, rightX, topY, rightX, bottomY);
        graphics.DrawLine(pen, leftX, midY, rightX, midY);
    }

    /// <summary>
    /// Draws the dot in the top-right corner. Under the dot the icon is erased
    /// cleanly: otherwise the application frame would show through the antialiased
    /// edge and the dot would lose its shape on the light theme.
    /// </summary>
    private static void DrawUpdateDot(Graphics graphics, int size, float scale, float stroke)
    {
        var diameter = Math.Max(5f, MathF.Round(5f * scale));
        var dot = new RectangleF(size - diameter, 0, diameter, diameter);
        var halo = RectangleF.Inflate(dot, stroke * 0.75f, stroke * 0.75f);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        graphics.CompositingMode = CompositingMode.SourceCopy;
        using (var transparent = new SolidBrush(Color.Transparent))
            graphics.FillEllipse(transparent, halo);
        graphics.CompositingMode = CompositingMode.SourceOver;
        using var accent = new SolidBrush(UpdateAccent);
        graphics.FillEllipse(accent, dot);
    }
}
