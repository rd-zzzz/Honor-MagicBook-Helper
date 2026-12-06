using Microsoft.Win32;

namespace HonorMagicBookHelper;

/// <summary>
/// Shared fonts and colors of both application windows. The driver window and the control
/// panel stand side by side on screen, so their value sets are the same:
/// a discrepancy of even one shade would be noticeable. The fonts are static: the windows
/// open many times, and a new Font for every caption would accumulate GDI objects.
///
/// The palette is not a constant: the system can be switched while the application runs.
/// <see cref="Refresh"/> re-reads the registry and replaces the set as a whole, so
/// colors are read through properties rather than through fields computed once at
/// class load.
/// </summary>
internal static class AppTheme
{
    internal static readonly Font BaseFont = new("Segoe UI", 9F);
    internal static readonly Font BoldFont = new("Segoe UI", 9F, FontStyle.Bold);
    internal static readonly Font LinkFont = new("Segoe UI", 9F, FontStyle.Underline);
    internal static readonly Font LegendFont = new("Segoe UI", 8.25F);
    internal static readonly Font LegendBoldFont = new("Segoe UI", 8.25F, FontStyle.Bold);
    internal static readonly Font TitleFont = new("Segoe UI", 13F, FontStyle.Bold);
    internal static readonly Font ValueFont = new("Segoe UI", 10.5F, FontStyle.Bold);

    /// <summary>A single value set: the dark and light themes differ only in it.</summary>
    internal readonly record struct Palette(
        bool Dark,
        Color Background,
        Color Foreground,
        Color Muted,
        Color Card,
        Color CardBorder,
        Color Surface,
        Color SurfaceHover,
        Color SurfacePressed,
        Color Separator,
        Color SelectedBorder,
        Color Accent,
        Color Warning);

    private static Palette _palette = Create(SystemPrefersDark());

    internal static bool IsDark => _palette.Dark;
    internal static Color Background => _palette.Background;
    internal static Color Foreground => _palette.Foreground;
    internal static Color Muted => _palette.Muted;

    /// <summary>Flat section cards: slightly lighter than the background, with a thin border.</summary>
    internal static Color Card => _palette.Card;
    internal static Color CardBorder => _palette.CardBorder;

    /// <summary>Background of buttons and selected sidebar items.</summary>
    internal static Color Surface => _palette.Surface;
    internal static Color SurfaceHover => _palette.SurfaceHover;
    internal static Color SurfacePressed => _palette.SurfacePressed;

    /// <summary>Separators and unselected borders.</summary>
    internal static Color Separator => _palette.Separator;

    /// <summary>Border of the selected item: a muted accent, not a bright fill.</summary>
    internal static Color SelectedBorder => _palette.SelectedBorder;

    /// <summary>"Applied / normal".</summary>
    internal static Color Accent => _palette.Accent;

    /// <summary>Only for warnings about weakened protection.</summary>
    internal static Color Warning => _palette.Warning;

    /// <summary>What is selected in the system - regardless of the colors we draw with.</summary>
    internal static bool SystemPrefersDark() => Convert.ToInt32(Registry.GetValue(
        @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
        "AppsUseLightTheme", 1)) == 0;

    /// <summary>
    /// Re-reads the theme. Already created controls are not repainted: they keep
    /// the color from the moment of creation, so the window is rebuilt after a theme change.
    /// </summary>
    internal static void Refresh() => _palette = Create(SystemPrefersDark());

    private static Palette Create(bool dark) => dark
        ? new Palette(
            true,
            Color.FromArgb(32, 32, 32),
            Color.FromArgb(232, 232, 232),
            Color.FromArgb(143, 143, 143),
            Color.FromArgb(38, 38, 38),
            Color.FromArgb(52, 52, 52),
            Color.FromArgb(48, 48, 48),
            Color.FromArgb(58, 58, 58),
            Color.FromArgb(68, 68, 68),
            Color.FromArgb(52, 52, 52),
            Color.FromArgb(74, 122, 110),
            Color.FromArgb(86, 190, 160),
            Color.FromArgb(232, 92, 92))
        : new Palette(
            false,
            Color.FromArgb(243, 243, 243),
            Color.FromArgb(28, 28, 28),
            Color.FromArgb(110, 110, 110),
            Color.White,
            Color.FromArgb(224, 224, 224),
            Color.FromArgb(232, 232, 232),
            Color.FromArgb(222, 222, 222),
            Color.FromArgb(208, 208, 208),
            Color.FromArgb(224, 224, 224),
            Color.FromArgb(176, 214, 203),
            Color.FromArgb(0, 140, 110),
            Color.FromArgb(180, 40, 40));
}
