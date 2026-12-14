using Microsoft.Win32;

namespace HonorMagicBookHelper;

/// <summary>
/// Which palette the application draws with: the one the system asks for, or one the
/// person pinned in the settings page. The mode is stored, so a pinned theme survives
/// a restart; "system" stays the default because the application used to follow the
/// system and nobody has asked otherwise.
/// </summary>
internal enum AppThemeMode
{
    System,
    Dark,
    Light
}

/// <summary>
/// Shared fonts and colors of both application windows. The driver window and the control
/// panel stand side by side on screen, so their value sets are the same:
/// a discrepancy of even one shade would be noticeable. The fonts are static: the windows
/// open many times, and a new Font for every caption would accumulate GDI objects.
///
/// The palette is not a constant: the system can be switched while the application runs,
/// and the settings page can pin either theme regardless of it. Both cases replace the
/// set as a whole, so colors are read through properties rather than through fields
/// computed once at class load.
/// </summary>
internal static class AppTheme
{
    internal static readonly Font BaseFont = new("Segoe UI", 9.5F);
    // Frozen: the two fonts below stay for the uses they already have (the version on the
    // About card, the captions of the colour groups, the header cells of the driver
    // window). New text uses BaseFont, LegendFont or SectionFont.
    internal static readonly Font BoldFont = new("Segoe UI", 9.5F, FontStyle.Bold);
    internal static readonly Font LegendFont = new("Segoe UI", 9F);
    internal static readonly Font LegendBoldFont = new("Segoe UI", 9F, FontStyle.Bold);
    /// <summary>
    /// The title of a card. One step above the body: before this the scale went from the
    /// 16-point page title straight to a card title the size of the text inside the card,
    /// so a page read as a list of paragraphs with no sections.
    /// </summary>
    internal static readonly Font SectionFont = new("Segoe UI", 10F, FontStyle.Bold);
    internal static readonly Font TitleFont = new("Segoe UI", 16F, FontStyle.Bold);
    internal static readonly Font ValueFont = new("Segoe UI", 12F, FontStyle.Bold);

    /// <summary>
    /// Font of the icons in the sidebar and in the section titles. Null when the
    /// family is not installed: the controls then draw no icon at all, because a
    /// fallback font renders the code points as empty boxes.
    /// </summary>
    internal static readonly Font? IconFont = FontFamily.Families
        .Any(family => family.Name == "Segoe MDL2 Assets")
        ? new Font("Segoe MDL2 Assets", 10F)
        : null;

    /// <summary>
    /// A single value set: the dark and light themes differ only in it. One entry per role:
    /// the card border and the selected border used to have entries of their own, the first
    /// equal to <see cref="Separator"/> and the second a muted <see cref="Accent"/>, so the
    /// same meaning was drawn with two greens and a role could drift away from its twin.
    /// </summary>
    internal readonly record struct Palette(
        bool Dark,
        Color Background,
        Color Sidebar,
        Color Foreground,
        Color Muted,
        Color Card,
        Color Surface,
        Color Separator,
        Color Accent,
        Color Danger,
        Color Info,
        Color Caution);

    private static AppThemeMode _mode = HardwareSettings.ThemeMode;
    // What the system said the last time it was checked. Comparing the system's own value
    // with itself is what makes a pinned theme work: comparing it with IsDark would ask
    // the window to rebuild on every activation, because a pinned choice disagrees with
    // the system by design.
    private static bool _systemWasDark = SystemPrefersDark();
    private static Palette _palette = Create(Resolve(_mode));

    /// <summary>The mode in force. The settings page shows it and writes it back.</summary>
    internal static AppThemeMode Mode => _mode;

    internal static bool IsDark => _palette.Dark;
    internal static Color Background => _palette.Background;

    /// <summary>
    /// The navigation rail. One shade away from the page so that the two areas read as
    /// different kinds of surface; the hairline between them alone was too weak at 150 %.
    /// </summary>
    internal static Color Sidebar => _palette.Sidebar;

    internal static Color Foreground => _palette.Foreground;
    internal static Color Muted => _palette.Muted;

    /// <summary>Flat section cards: slightly lighter than the background, with a thin border.</summary>
    internal static Color Card => _palette.Card;

    /// <summary>Background of buttons and selected sidebar items.</summary>
    internal static Color Surface => _palette.Surface;

    /// <summary>Separators and every unselected border, the card's own included.</summary>
    internal static Color Separator => _palette.Separator;

    /// <summary>"Applied / normal", the selected option and the primary action.</summary>
    internal static Color Accent => _palette.Accent;

    /// <summary>
    /// A failure, an action that has to be confirmed first, and the driver window's
    /// "an update is available": the one colour that means "stop and look".
    /// </summary>
    internal static Color Danger => _palette.Danger;

    /// <summary>The palette entry behind a <see cref="Tone"/>.</summary>
    internal static Color ToneColor(Tone tone) => tone switch
    {
        Tone.Muted => Muted,
        Tone.Info => Info,
        Tone.Caution => Caution,
        Tone.Danger => Danger,
        _ => Accent
    };

    /// <summary>
    /// Two more semantic colours for the border of a selected choice, next to
    /// <see cref="Accent"/> and <see cref="Muted"/>. A row of four options drawn
    /// with one accent looks like a single long form; the border is the only place
    /// they are used, so a group can be told apart without filling the buttons.
    /// </summary>
    internal static Color Info => _palette.Info;

    internal static Color Caution => _palette.Caution;

    /// <summary>
    /// Hover and pressed shades derived from the surface itself instead of a second
    /// hand-tuned colour per theme: a fixed pair of palette entries has to be
    /// adjusted twice for every new surface, and the two themes drifted apart.
    /// The direction follows the luminance of the surface - lighter on dark
    /// surfaces, darker on light ones - which is how the system shades its own
    /// controls.
    /// </summary>
    internal static Color Hover(Color surface) => Shift(surface, 0.04F);

    internal static Color Pressed(Color surface) => Shift(surface, 0.08F);

    private static Color Shift(Color from, float amount)
    {
        var luminance = (from.R * 30 + from.G * 59 + from.B * 11) / 100;
        var target = luminance > 128 ? Color.Black : Color.White;
        return Color.FromArgb(
            from.A,
            (int)(from.R + (target.R - from.R) * amount),
            (int)(from.G + (target.G - from.G) * amount),
            (int)(from.B + (target.B - from.B) * amount));
    }

    /// <summary>What is selected in the system - regardless of the colors we draw with.</summary>
    internal static bool SystemPrefersDark()
    {
        try
        {
            var value = Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1);
            // Registry.GetValue returns null (not defaultValue) when the subkey is missing.
            return value is not null && Convert.ToInt32(value) == 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool Resolve(AppThemeMode mode) => mode switch
    {
        AppThemeMode.Dark => true,
        AppThemeMode.Light => false,
        _ => SystemPrefersDark()
    };

    /// <summary>
    /// Pins a palette and stores the choice. Already created controls are not repainted:
    /// they keep the color from the moment of creation, so the caller rebuilds the window.
    /// </summary>
    internal static void SetMode(AppThemeMode mode)
    {
        if (_mode == mode)
            return;

        _mode = mode;
        HardwareSettings.ThemeMode = mode;
        // The system value is re-read even when pinning: switching back to "system" later
        // must not decide that nothing has changed since the application started.
        _systemWasDark = SystemPrefersDark();
        _palette = Create(Resolve(mode));
    }

    /// <summary>
    /// Re-reads the system preference. Returns true only when the palette actually changed,
    /// which is the signal for the caller to rebuild the window; a pinned theme answers
    /// false and keeps its palette even while the system switches around it.
    /// </summary>
    internal static bool RefreshFromSystem()
    {
        var dark = SystemPrefersDark();
        if (dark == _systemWasDark)
            return false;

        _systemWasDark = dark;
        if (_mode != AppThemeMode.System)
            return false;

        _palette = Create(dark);
        return true;
    }

    private static Palette Create(bool dark) => dark
        ? new Palette(
            true,
            Color.FromArgb(32, 32, 32),
            Color.FromArgb(28, 28, 28),
            Color.FromArgb(232, 232, 232),
            Color.FromArgb(143, 143, 143),
            Color.FromArgb(38, 38, 38),
            Color.FromArgb(48, 48, 48),
            Color.FromArgb(52, 52, 52),
            Color.FromArgb(86, 190, 160),
            Color.FromArgb(232, 92, 92),
            Color.FromArgb(86, 156, 214),
            Color.FromArgb(222, 160, 60))
        : new Palette(
            false,
            Color.FromArgb(243, 243, 243),
            Color.FromArgb(236, 236, 236),
            Color.FromArgb(28, 28, 28),
            Color.FromArgb(110, 110, 110),
            Color.White,
            Color.FromArgb(232, 232, 232),
            Color.FromArgb(224, 224, 224),
            Color.FromArgb(0, 140, 110),
            Color.FromArgb(180, 40, 40),
            Color.FromArgb(0, 110, 190),
            Color.FromArgb(176, 110, 0));
}
