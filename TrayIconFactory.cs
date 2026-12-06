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
            graphics.SmoothingMode = SmoothingMode.None;
            graphics.PixelOffsetMode = PixelOffsetMode.None;
            graphics.Clear(Color.Transparent);
            var foreground = dark ? Color.White : Color.FromArgb(30, 30, 30);
            var scale = size / 16f;
            var stroke = Math.Max(1f, MathF.Round(scale));
            var outer = RectangleF.FromLTRB(2 * scale, 2 * scale, 14 * scale, 14 * scale);
            var left = new RectangleF(5.5f * scale - stroke / 2, 4 * scale, stroke, 8 * scale);
            var right = new RectangleF(10.5f * scale - stroke / 2, 4 * scale, stroke, 8 * scale);
            var crossbar = new RectangleF(
                5.5f * scale - stroke / 2,
                8 * scale - stroke / 2,
                5 * scale + stroke,
                stroke);

            if (performanceMode)
            {
                using var fill = new SolidBrush(foreground);
                graphics.FillRectangle(fill, outer);
                graphics.CompositingMode = CompositingMode.SourceCopy;
                using var transparent = new SolidBrush(Color.Transparent);
                graphics.FillRectangle(transparent, left);
                graphics.FillRectangle(transparent, right);
                graphics.FillRectangle(transparent, crossbar);
            }
            else
            {
                using var fill = new SolidBrush(foreground);
                graphics.FillRectangle(fill, outer.Left, outer.Top, outer.Width, stroke);
                graphics.FillRectangle(fill, outer.Left, outer.Bottom - stroke, outer.Width, stroke);
                graphics.FillRectangle(fill, outer.Left, outer.Top, stroke, outer.Height);
                graphics.FillRectangle(fill, outer.Right - stroke, outer.Top, stroke, outer.Height);
                graphics.FillRectangle(fill, left);
                graphics.FillRectangle(fill, right);
                graphics.FillRectangle(fill, crossbar);
            }

            if (updateAvailable)
                DrawUpdateDot(graphics, size, scale, stroke);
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
