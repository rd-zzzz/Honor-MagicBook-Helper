namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static void VerifySyncGates()
    {
        // WallpaperSync respects requireEnabled gate inside lock.
        Assert(!WallpaperSync.ShouldApplyWallpaper(requireEnabled: true, syncEnabled: false),
            "disabled sync skips required apply");
        Assert(WallpaperSync.ShouldApplyWallpaper(requireEnabled: true, syncEnabled: true),
            "enabled sync permits apply");
        Assert(WallpaperSync.ShouldApplyWallpaper(requireEnabled: false, syncEnabled: false),
            "explicit unchecked call still permitted");
    }
}
