using Microsoft.Win32;

namespace HonorPCHelper;

/// <summary>
/// Общие шрифты и цвета обоих окон приложения. Окно драйверов и панель
/// управления стоят рядом на экране, поэтому наборы значений у них одни и те же:
/// расхождение хотя бы в один тон было бы заметно. Шрифты статические: окна
/// открываются многократно, и новый Font на каждую надпись копил бы GDI-объекты.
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

    /// <summary>Тема читается один раз за запуск, как и в окне драйверов.</summary>
    internal static readonly bool IsDark = ReadDarkTheme();

    internal static readonly Color Background = IsDark ? Color.FromArgb(32, 32, 32) : Color.FromArgb(243, 243, 243);
    internal static readonly Color Foreground = IsDark ? Color.FromArgb(232, 232, 232) : Color.FromArgb(28, 28, 28);
    internal static readonly Color Muted = IsDark ? Color.FromArgb(143, 143, 143) : Color.FromArgb(110, 110, 110);

    /// <summary>Плоские карточки разделов: чуть светлее фона, с тонкой рамкой.</summary>
    internal static readonly Color Card = IsDark ? Color.FromArgb(38, 38, 38) : Color.White;
    internal static readonly Color CardBorder = IsDark ? Color.FromArgb(52, 52, 52) : Color.FromArgb(224, 224, 224);

    /// <summary>Фон кнопок и выбранных пунктов боковой панели.</summary>
    internal static readonly Color Surface = IsDark ? Color.FromArgb(48, 48, 48) : Color.FromArgb(232, 232, 232);
    internal static readonly Color SurfaceHover = IsDark ? Color.FromArgb(58, 58, 58) : Color.FromArgb(222, 222, 222);
    internal static readonly Color SurfacePressed = IsDark ? Color.FromArgb(68, 68, 68) : Color.FromArgb(208, 208, 208);

    /// <summary>Разделители и невыбранные рамки.</summary>
    internal static readonly Color Separator = IsDark ? Color.FromArgb(52, 52, 52) : Color.FromArgb(224, 224, 224);

    /// <summary>Рамка выбранного пункта: приглушённый акцент, не яркая заливка.</summary>
    internal static readonly Color SelectedBorder = IsDark ? Color.FromArgb(74, 122, 110) : Color.FromArgb(176, 214, 203);

    /// <summary>«Применено / норма».</summary>
    internal static readonly Color Accent = IsDark ? Color.FromArgb(86, 190, 160) : Color.FromArgb(0, 140, 110);

    /// <summary>Только для предупреждений об ослаблении защиты.</summary>
    internal static readonly Color Warning = IsDark ? Color.FromArgb(232, 92, 92) : Color.FromArgb(180, 40, 40);

    private static bool ReadDarkTheme() => Convert.ToInt32(Registry.GetValue(
        @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
        "AppsUseLightTheme", 1)) == 0;
}
