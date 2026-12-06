using Microsoft.Win32;

namespace HonorPCHelper;

/// <summary>
/// Общие шрифты и цвета обоих окон приложения. Окно драйверов и панель
/// управления стоят рядом на экране, поэтому наборы значений у них одни и те же:
/// расхождение хотя бы в один тон было бы заметно. Шрифты статические: окна
/// открываются многократно, и новый Font на каждую надпись копил бы GDI-объекты.
///
/// Палитра не константа: систему можно переключить, пока приложение работает.
/// <see cref="Refresh"/> перечитывает реестр и подменяет набор целиком, поэтому
/// цвета читаются через свойства, а не через поля, вычисленные один раз при
/// загрузке класса.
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

    /// <summary>Один набор значений: тёмная и светлая темы отличаются только им.</summary>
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

    /// <summary>Плоские карточки разделов: чуть светлее фона, с тонкой рамкой.</summary>
    internal static Color Card => _palette.Card;
    internal static Color CardBorder => _palette.CardBorder;

    /// <summary>Фон кнопок и выбранных пунктов боковой панели.</summary>
    internal static Color Surface => _palette.Surface;
    internal static Color SurfaceHover => _palette.SurfaceHover;
    internal static Color SurfacePressed => _palette.SurfacePressed;

    /// <summary>Разделители и невыбранные рамки.</summary>
    internal static Color Separator => _palette.Separator;

    /// <summary>Рамка выбранного пункта: приглушённый акцент, не яркая заливка.</summary>
    internal static Color SelectedBorder => _palette.SelectedBorder;

    /// <summary>«Применено / норма».</summary>
    internal static Color Accent => _palette.Accent;

    /// <summary>Только для предупреждений об ослаблении защиты.</summary>
    internal static Color Warning => _palette.Warning;

    /// <summary>Что выбрано в системе - независимо от того, какими цветами рисуем.</summary>
    internal static bool SystemPrefersDark() => Convert.ToInt32(Registry.GetValue(
        @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
        "AppsUseLightTheme", 1)) == 0;

    /// <summary>
    /// Перечитывает тему. Уже созданные контролы не перекрашиваются: они хранят
    /// цвет в момент создания, поэтому окно после смены темы строится заново.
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
