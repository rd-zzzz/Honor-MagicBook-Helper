using System.Globalization;

namespace HonorMagicBookHelper;

internal enum AppLanguage
{
    English,
    Russian,
    Chinese
}

/// <summary>
/// The three translations of the interface. The language used to be resolved once at
/// startup and never changed; it is now switchable from the settings page, so it is a
/// field rather than a <c>static readonly</c>.
///
/// Switching does not repaint anything: every string is read through <see cref="T"/>
/// while a control is being built, and the control keeps the string it was given. The
/// caller therefore rebuilds the window after <see cref="Set"/> - the same path a system
/// theme change takes. The tray menu is rebuilt on every open and picks the new
/// language up by itself.
/// </summary>
internal static class L
{
    // Reads do not need a lock: the field is written only from the UI thread while the
    // settings page handles a click, and an enum assignment is atomic. A service that
    // reads a string during the switch gets either the old or the new one, both complete.
    private static AppLanguage _language = Resolve();

    internal static AppLanguage Language => _language;

    /// <summary>
    /// What the operating system asks for. Chinese and Russian are the two translations
    /// the application ships; every other culture - including the neutral one - gets
    /// English, which is also the fallback the interface has always used.
    /// </summary>
    internal static AppLanguage SystemLanguage => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.ToLowerInvariant() switch
    {
        "ru" => AppLanguage.Russian,
        "zh" => AppLanguage.Chinese,
        _ => AppLanguage.English
    };

    /// <summary>The stored choice, or the system language when nothing has been chosen yet.</summary>
    private static AppLanguage Resolve()
        => HardwareSettings.InterfaceLanguage is { } stored && Enum.IsDefined(stored)
            ? stored
            : SystemLanguage;

    /// <summary>
    /// Stores and applies the choice. There is no "follow the system" value: the first
    /// launch already follows the system, and a person who switches away has expressed
    /// a preference that the system language should not override.
    /// </summary>
    internal static void Set(AppLanguage language)
    {
        if (_language == language)
            return;

        _language = language;
        HardwareSettings.InterfaceLanguage = language;
    }

    internal static string T(string russian, string english, string? chinese = null) => _language switch
    {
        AppLanguage.Russian => russian,
        AppLanguage.Chinese => string.IsNullOrEmpty(chinese) ? english : chinese,
        _ => english
    };
}
