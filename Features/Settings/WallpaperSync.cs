namespace HonorMagicBookHelper;

/// <summary>What came of the last attempt to put the picture of the current mode on screen.</summary>
internal enum WallpaperSwitch
{
    /// <summary>The picture changed.</summary>
    Switched,

    /// <summary>The desktop already showed that picture.</summary>
    AlreadyThere,

    /// <summary>No picture has been chosen for this mode yet.</summary>
    NotChosen,

    /// <summary>The chosen file is gone.</summary>
    Missing,

    /// <summary>Windows refused the change.</summary>
    Failed,

    /// <summary>Wallpaper sync was turned off before the switch ran.</summary>
    Disabled
}

/// <summary>
/// Switches the desktop picture together with the Windows light/dark mode: one picture is
/// chosen for each mode, and the one that matches is put on screen when the mode flips.
///
/// The flip is observed, not requested. The panel's own two buttons and the Windows Settings
/// page write the same registry value and broadcast the same change, and the tray already
/// listens for it - that is how the tray icon follows the mode - so one path serves both and
/// nothing has to be called from the two buttons. The value seen last is kept because the
/// event arrives in bursts on any change of system settings: without comparing, one flip
/// would set the same picture several times.
/// </summary>
internal static class WallpaperSync
{
    private static readonly Lock Gate = new();

    // One run at a time: two quick flips must end on the picture of the last one, and the
    // mode is read after the wait, so an older run cannot put its picture back.
    private static readonly SemaphoreSlim Applying = new(1, 1);

    private static bool? _lastDark;

    /// <summary>
    /// Remembers the mode at launch and reconciles the wallpaper in the background only if
    /// the desktop still shows the opposite configured wallpaper (for example when the
    /// Windows theme flipped while the helper was not running), leaving manual wallpapers,
    /// slideshows and Windows Spotlight untouched.
    /// </summary>
    internal static void Start()
    {
        lock (Gate)
            _lastDark = SystemTheme.IsDark;

        if (HardwareSettings.WallpaperSyncEnabled)
            _ = Task.Run(ReconcileAtStartup);
    }

    internal static bool ShouldReconcileAtStartup(
        bool syncEnabled,
        bool isDark,
        bool isSlideshow,
        string? currentWallpaper,
        string? lightPath,
        string? darkPath)
    {
        if (!syncEnabled || isSlideshow || string.IsNullOrWhiteSpace(currentWallpaper))
            return false;

        var target = isDark ? darkPath : lightPath;
        var opposite = isDark ? lightPath : darkPath;
        if (string.IsNullOrWhiteSpace(target) || string.IsNullOrWhiteSpace(opposite))
            return false;

        return string.Equals(currentWallpaper, opposite, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(currentWallpaper, target, StringComparison.OrdinalIgnoreCase);
    }

    private static void ReconcileAtStartup()
    {
        try
        {
            if (!ShouldReconcileAtStartup(
                    HardwareSettings.WallpaperSyncEnabled,
                    SystemTheme.IsDark,
                    DesktopWallpaper.IsSlideshow,
                    DesktopWallpaper.Current(),
                    HardwareSettings.WallpaperLightPath,
                    HardwareSettings.WallpaperDarkPath))
            {
                return;
            }

            SwitchToCurrentMode(requireEnabled: true);
        }
        catch (Exception exception)
        {
            AppLog.Error("Startup wallpaper reconciliation failed", exception);
        }
    }

    /// <summary>Called from the system preference event, which fires for any such change.</summary>
    internal static void Observe()
    {
        var dark = SystemTheme.IsDark;
        lock (Gate)
        {
            if (_lastDark == dark)
                return;
            _lastDark = dark;
        }

        if (!HardwareSettings.WallpaperSyncEnabled)
            return;

        _ = Task.Run(() =>
        {
            SwitchToCurrentMode(requireEnabled: true);
            AutomaticSwitchFinished?.Invoke();
        });
    }

    internal static event Action? AutomaticSwitchFinished;

    internal static bool ShouldApplyWallpaper(bool requireEnabled, bool syncEnabled)
        => !requireEnabled || syncEnabled;

    /// <summary>
    /// Puts the picture chosen for the mode in effect now on screen. Blocks for about a
    /// fifth of a second, so it is called from a background thread.
    /// </summary>
    internal static WallpaperSwitch SwitchToCurrentMode() => SwitchToCurrentMode(requireEnabled: false);

    internal static WallpaperSwitch SwitchToCurrentMode(bool requireEnabled)
    {
        Applying.Wait();
        try
        {
            if (!ShouldApplyWallpaper(requireEnabled, HardwareSettings.WallpaperSyncEnabled))
                return WallpaperSwitch.Disabled;

            var dark = SystemTheme.IsDark;
            var path = dark ? HardwareSettings.WallpaperDarkPath : HardwareSettings.WallpaperLightPath;
            if (string.IsNullOrEmpty(path))
                return WallpaperSwitch.NotChosen;

            if (!File.Exists(path))
            {
                AppLog.Info($"The picture chosen for the {(dark ? "dark" : "light")} mode is gone: {path}");
                return WallpaperSwitch.Missing;
            }

            // Asking first keeps the shell from redrawing a picture it is already drawing:
            // the setting costs about 200 ms and a visible re-decode of the file.
            if (string.Equals(DesktopWallpaper.Current(), path, StringComparison.OrdinalIgnoreCase))
                return WallpaperSwitch.AlreadyThere;

            return DesktopWallpaper.TryApply(path) ? WallpaperSwitch.Switched : WallpaperSwitch.Failed;
        }
        catch (Exception exception)
        {
            // The tray reaches this on a background task, where a thrown exception would be
            // reported as an unobserved one and name nothing about what failed.
            AppLog.Error("Could not switch the wallpaper", exception);
            return WallpaperSwitch.Failed;
        }
        finally
        {
            Applying.Release();
        }
    }
}
