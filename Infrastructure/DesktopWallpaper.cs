using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace HonorMagicBookHelper;

/// <summary>
/// The desktop picture - the one Windows setting this application writes besides the
/// light/dark mode. It lands in the current user's hive, so no administrator rights and no
/// privileged task are involved.
///
/// The write is <c>SystemParametersInfo(SPI_SETDESKWALLPAPER)</c> rather than the
/// <c>IDesktopWallpaper</c> interface: the interface buys a different picture per monitor,
/// and one picture across the desktop is all a light/dark pair needs. A call measured
/// 191-235 ms on the test machine, so callers keep it off the UI thread.
///
/// It also ends a slideshow or Windows Spotlight on that desktop - the shell records the
/// picture as a single one - which is the reason the panel mentions it before the switch is
/// used, not after.
/// </summary>
internal static partial class DesktopWallpaper
{
    private const uint SpiGetDeskWallpaper = 0x0073;
    private const uint SpiSetDeskWallpaper = 0x0014;
    private const uint SpifUpdateIniFile = 0x01;
    private const uint SpifSendChange = 0x02;

    // MAX_PATH doubled: the buffer is measured in characters.
    private const int PathCharacters = 1024;

    private const string WallpapersPath =
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\Wallpapers";
    private const string HistoryPrefix = "BackgroundHistoryPath";
    private const int HistorySlots = 5;
    private const int BackgroundPicture = 0;
    private const int BackgroundSlideshow = 2;

    /// <summary>
    /// The picture on the desktop now, or null when the shell reports none. Read through the
    /// same API that sets it rather than from the registry: the two agree, but this one is
    /// also the value the shell is drawing.
    /// </summary>
    internal static string? Current()
    {
        var buffer = Marshal.AllocHGlobal(PathCharacters * sizeof(char));
        try
        {
            if (!ReadDeskWallpaper(SpiGetDeskWallpaper, (uint)PathCharacters, buffer, 0))
                return null;
            var path = Marshal.PtrToStringUni(buffer);
            return string.IsNullOrWhiteSpace(path) ? null : path;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>
    /// The pictures this user has had on the desktop, newest first - the five Windows itself
    /// shows as "recent images" on its background page, read from the same list. Entries whose
    /// file is gone are left out: a tile offering a picture that cannot be set is a tile that
    /// fails after the click.
    /// </summary>
    internal static IReadOnlyList<string> Recent()
    {
        var result = new List<string>();
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(WallpapersPath);
            if (key is null)
                return result;

            for (var slot = 0; slot < HistorySlots; slot++)
            {
                if (key.GetValue($"{HistoryPrefix}{slot}") is not string path || path.Length == 0)
                    continue;
                if (!File.Exists(path))
                    continue;
                if (!result.Contains(path, StringComparer.OrdinalIgnoreCase))
                    result.Add(path);
            }
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not read the recent desktop pictures", exception);
        }

        return result;
    }

    /// <summary>Whether the desktop is showing a slideshow, which setting a picture ends.</summary>
    internal static bool IsSlideshow
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(WallpapersPath);
                var type = key?.GetValue("BackgroundType");
                return type is int value && value == BackgroundSlideshow;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    /// <summary>Whether the desktop shows one picture, as opposed to a colour or a slideshow.</summary>
    internal static bool IsSinglePicture
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(WallpapersPath);
                return key?.GetValue("BackgroundType") is not int value || value == BackgroundPicture;
            }
            catch (Exception)
            {
                return true;
            }
        }
    }

    /// <summary>Sets the desktop picture. Blocks for about a fifth of a second.</summary>
    internal static bool TryApply(string path)
    {
        try
        {
            return SetDeskWallpaper(
                SpiSetDeskWallpaper, 0, path, SpifUpdateIniFile | SpifSendChange);
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not set the desktop wallpaper", exception);
            return false;
        }
    }

    // The signature of the getter differs from the setter in its third argument only; the
    // setter is called with a string and the getter with a buffer, so both entry points are
    // declared rather than marshalling one through an IntPtr.
    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetDeskWallpaper(uint action, uint param, string text, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ReadDeskWallpaper(uint action, uint param, IntPtr text, uint flags);
}
