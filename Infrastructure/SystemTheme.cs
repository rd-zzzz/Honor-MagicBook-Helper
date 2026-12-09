using Microsoft.Win32;
using System.Runtime.InteropServices;

namespace HonorMagicBookHelper;

/// <summary>
/// The Windows light/dark preference - the one under Settings → Personalization → Colors -
/// as opposed to this application's own theme.
///
/// Two values are written, not one. Windows keeps a separate choice for applications and for
/// the shell, and changing only the first is what that same page calls "Custom": the taskbar
/// and the Start menu would stay in the old mode while every window around them switched.
///
/// Both values live in the current user's hive, so no administrator rights are involved, and
/// no reboot is needed - the broadcast at the end is what makes Explorer, the taskbar and the
/// running applications read the new values.
/// </summary>
internal static partial class SystemTheme
{
    private const string PersonalizePath = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string AppsValue = "AppsUseLightTheme";
    private const string ShellValue = "SystemUsesLightTheme";

    private const int WmSettingChange = 0x001A;
    private const uint SmtoAbortIfHung = 0x0002;
    private const uint BroadcastTimeoutMilliseconds = 2000;
    // The section name the shell listens to. Without the broadcast the registry values are
    // only read at the next sign-in, and the settings window itself would look unchanged.
    private const string ImmersiveColorSet = "ImmersiveColorSet";

    private static readonly IntPtr Broadcast = new(0xFFFF);

    /// <summary>Whether Windows currently draws applications dark.</summary>
    internal static bool IsDark => AppTheme.SystemPrefersDark();

    internal static void SetDark(bool dark)
    {
        using (var key = Registry.CurrentUser.CreateSubKey(PersonalizePath, writable: true))
        {
            var light = dark ? 0 : 1;
            key.SetValue(AppsValue, light, RegistryValueKind.DWord);
            key.SetValue(ShellValue, light, RegistryValueKind.DWord);
        }

        SendMessageTimeout(Broadcast, WmSettingChange, IntPtr.Zero, ImmersiveColorSet,
            SmtoAbortIfHung, BroadcastTimeoutMilliseconds, IntPtr.Zero);
    }

    [LibraryImport("user32.dll", EntryPoint = "SendMessageTimeoutW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr SendMessageTimeout(
        IntPtr window, int message, IntPtr wParam, string lParam, uint flags, uint timeout, IntPtr result);
}
