namespace HonorMagicBookHelper;

/// <summary>
/// Code points of the icons drawn with <see cref="AppTheme.IconFont"/>. Segoe MDL2
/// Assets ships with Windows 10 and 11, so no image resource has to be embedded
/// and the glyph follows the foreground colour and the DPI for free.
///
/// The font is only used when the family is actually installed: a missing family
/// makes GDI+ fall back to a default font, where these code points would render as
/// empty boxes - worse than no icon at all.
/// </summary>
internal static class Glyphs
{
    internal const char Home = '\uE80F';
    internal const char Battery = '\uEBAA';
    internal const char Keyboard = '\uE765';
    internal const char Laptop = '\uE7F7';
    internal const char Display = '\uE7F4';
    internal const char Bolt = '\uE945';
    internal const char Gears = '\uE9F5';
    internal const char Package = '\uE7B8';
    internal const char Brightness = '\uE706';
    internal const char Clock = '\uEB05';
    internal const char Calendar = '\uE8B3';
    internal const char Sliders = '\uE9E9';
    internal const char Shield = '\uEA18';
    internal const char ChevronRight = '\uE76C';
    internal const char Refresh = '\uE72C';
    internal const char Chip = '\uE950';
    internal const char Mic = '\uE720';
    internal const char Camera = '\uE722';
    internal const char Touch = '\uE7C9';
}
