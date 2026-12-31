namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static void VerifyAccentAndMotion()
    {
        // Windows 11 native-style NotificationOverlay accent & progress helpers.
        var samplePalette = new byte[32];
        samplePalette[4] = 64; samplePalette[5] = 189; samplePalette[6] = 255; // Dark Light2
        samplePalette[16] = 0; samplePalette[17] = 85; samplePalette[18] = 161; // Light Dark1
        AssertEqual(NotificationOverlay.ResolveAccentColor(samplePalette, null, dark: true),
            Color.FromArgb(64, 189, 255),
            "Dark shell accent uses AccentPalette Light2 (index 1)");
        AssertEqual(NotificationOverlay.ResolveAccentColor(samplePalette, null, dark: false),
            Color.FromArgb(0, 85, 161),
            "Light shell accent uses AccentPalette Dark1 (index 4)");
        AssertEqual(NotificationOverlay.ResolveAccentColor(null, unchecked((int)0xFFD06B10), dark: true),
            Color.FromArgb(0x10, 0x6B, 0xD0),
            "DWM ABGR fallback decodes RGB bytes correctly");
        AssertEqual(NotificationOverlay.StepProgress(0, 2), 0.0, "Backlight step 0 maps to 0.0");
        AssertEqual(NotificationOverlay.StepProgress(1, 2), 0.5, "Backlight step 1 maps to 0.5");
        AssertEqual(NotificationOverlay.StepProgress(2, 2), 1.0, "Backlight step 2 maps to 1.0");
        AssertEqual(NotificationOverlay.RateProgress(60, [60u, 120u]), 0.5, "60 Hz of 120 Hz maps to 0.5");
        AssertEqual(NotificationOverlay.RateProgress(120, [60u, 120u]), 1.0, "120 Hz of 120 Hz maps to 1.0");
        Assert(NotificationOverlay.ContainsCjk("麦克风已关闭"), "Chinese string detected as CJK");
        Assert(!NotificationOverlay.ContainsCjk("Микрофон выключен"), "Russian Cyrillic stays on Latin/Segoe UI font");
        Assert(!NotificationOverlay.ContainsCjk("120 Hz"), "ASCII rate stays on Latin font");
        AssertEqual(NotificationOverlay.ComputeFontPixels(isCjk: true, dpiScale: 1.0F, textScale: 1.0F), 14.0F, "CJK at 100% DPI enforces 14px readability floor");
        AssertEqual(NotificationOverlay.ComputeFontPixels(isCjk: false, dpiScale: 1.0F, textScale: 1.0F), 14.0F, "Latin/Cyrillic at 100% DPI stays 14.0px");
        Assert(NotificationOverlay.ComputeFontPixels(isCjk: true, dpiScale: 1.25F, textScale: 1.25F) > 20.0F, "Accessibility TextScaleFactor scales CJK font size");
        // The Text size setting stops at 225%; anything above it is not a setting a person can pick.
        AssertEqual(NotificationOverlay.ComputeFontPixels(isCjk: false, dpiScale: 1.0F, textScale: 2.25F), 31.5F, "Latin text honours the 225% Text size setting");
        AssertEqual(NotificationOverlay.ComputeFontPixels(isCjk: false, dpiScale: 1.0F, textScale: 9.0F), 31.5F, "Text scale is capped at 225%");
        AssertEqual(NotificationOverlay.ComputeFontPixels(isCjk: false, dpiScale: 1.0F, textScale: 0.5F), 14.0F, "Text scale never goes below 100%");

        // The Windows 11 card moves like the shell's flyout: fast start on the way in, fast end on the way
        // out, and TimeAt is what lets a slide continue from wherever the card already is.
        AssertEqual(Motion.Rise.Ease(0.0), 0.0, "Rise starts at rest");
        AssertEqual(Motion.Rise.Ease(1.0), 1.0, "Rise ends in place");
        Assert(Motion.Rise.Ease(0.5) > 0.8, "Rise covers most of the way in the first half of its time");
        Assert(Motion.Drop.Ease(0.5) < 0.2, "Drop covers little of the way in the first half of its time");
        AssertEqual(Motion.Rise.TimeAt(0.0), 0.0, "TimeAt starts at zero");
        AssertEqual(Motion.Rise.TimeAt(1.0), 1.0, "TimeAt ends at one");
        Assert(Math.Abs(Motion.Rise.TimeAt(Motion.Rise.Ease(0.37)) - 0.37) < 0.001, "Rise inverts itself");
        Assert(Math.Abs(Motion.Drop.TimeAt(Motion.Drop.Ease(0.62)) - 0.62) < 0.001, "Drop inverts itself");
        AssertEqual(Motion.RiseMilliseconds, 345, "Rise takes as long as the shell flyout did");
        AssertEqual(Motion.DropMilliseconds, 150, "Drop takes as long as the shell flyout did");

        Assert(NotificationOverlay.ShouldUseLayeredPopupForFullScreen(NativeMethods.QunsRunningD3dFullScreen, false), "Exclusive fullscreen switches to layered popup");
        Assert(NotificationOverlay.ShouldUseLayeredPopupForFullScreen(NativeMethods.QunsPresentationMode, false), "Presentation mode switches to layered popup");
        Assert(!NotificationOverlay.ShouldUseLayeredPopupForFullScreen(NativeMethods.QunsBusy, false), "Borderless/video at saved resolution keeps native Acrylic popup");
        Assert(NotificationOverlay.ShouldUseLayeredPopupForFullScreen(NativeMethods.QunsBusy, true), "QUNS_BUSY with temporary resolution switch uses layered popup");
        Assert(!NotificationOverlay.ShouldUseLayeredPopupForFullScreen(5, true), "Normal desktop state ignores resolution diff");
        Assert(!NotificationOverlay.ShouldUseLayeredPopupForFullScreen(null, true), "Query failure keeps native Acrylic popup");
    }
}
