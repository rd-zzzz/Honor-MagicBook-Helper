namespace HonorMagicBookHelper;

/// <summary>An edge or corner gesture on the touchpad; the value is the subcommand of the vendor report.</summary>
internal enum TouchpadEdgeGesture : byte
{
    /// <summary>Brightness adjustment, left edge. PC Manager registry: EdgeGestureAdjusBrightness.</summary>
    Brightness = TouchpadVendorLink.EdgeBrightnessCommand,

    /// <summary>Volume adjustment, right edge. PC Manager registry: EdgeGestureAdjusVolume.</summary>
    Volume = TouchpadVendorLink.EdgeVolumeCommand,

    /// <summary>
    /// Open the helper's panel, two-finger swipe from the right edge.
    /// PC Manager registry: EdgeGestureOpenHiCenter.
    /// </summary>
    ControlCenter = TouchpadVendorLink.EdgeControlCenterCommand,

    /// <summary>
    /// Press the top-left corner to minimize and the top-right corner to close the window.
    /// One firmware flag enables both corners. PC Manager registry: EdgeGestureCloesOrMinWnd.
    ///
    /// The firmware only reports the press; the window operation is performed by
    /// <see cref="WindowCornerActions"/>, the way PC Manager does it in its own plugin.
    /// </summary>
    WindowCorners = TouchpadVendorLink.WindowCornerCommand
}

/// <summary>
/// Touchpad gestures: one-finger swipes along the edges, the two-finger Control Center
/// swipe and presses in the top corners. The setting lives in the firmware and,
/// like haptics, is reset when the device reconnects and after sleep,
/// so it has to be reapplied.
///
/// Verified on a live device (Goodix HID\TOPS010, COL07) for brightness and volume:
///
/// - Brightness gesture enabled (0E 07 01) - the firmware sends input reports
///   0E 03 &lt;direction&gt;, which <see cref="TouchpadBrightnessService"/> handles.
///   The firmware itself does not change brightness, it only reports the gesture.
/// - Brightness gesture disabled (0E 07 00) - there are no reports at all, the handler stays silent.
///   No action duplication occurs: the flag merely opens and closes the
///   event source, and only our code decides whether to change the brightness.
/// - The volume gesture (0E 08) works entirely inside the firmware: when swiping along
///   the right edge the volume changes, but on none of the collections available from user
///   mode (col02 Consumer Control, col04, col05, col06, col07) does any
///   input report appear. Handling it in HonorMagicBookHelper
///   is unnecessary and, apparently, impossible - it is enough to enable and disable the flag.
///
/// Control Center (0E 09) and the corner press (0E 0A) are two output subcommands, and their
/// incoming reports differ. A two-finger swipe from the right edge arrives as 0E 0A 03, but
/// only while 0E 09 is enabled; PC Manager interprets that report as "open the native Control
/// Center", this helper handles the report itself instead. A corner press arrives as 0E 08 00
/// (top left) or 0E 09 00 (top right) while 0E 0A is enabled, so the incoming numbering
/// overlaps the output one. The PC Manager host should not be running, otherwise it will act
/// on the same event as well.
/// </summary>
internal static class TouchpadGesturesController
{
    private static readonly TouchpadEdgeGesture[] All =
    [
        TouchpadEdgeGesture.Brightness,
        TouchpadEdgeGesture.Volume,
        TouchpadEdgeGesture.ControlCenter,
        TouchpadEdgeGesture.WindowCorners
    ];

    /// <summary>
    /// Enables or disables a gesture in the touchpad firmware. Throws an exception
    /// if the device is not found or the report could not be written.
    /// </summary>
    internal static void SetEnabled(TouchpadEdgeGesture gesture, bool enabled)
    {
        // Logged because the write succeeding and the firmware acting on it are different
        // things: without this line "the flag was never written" and "the flag was written
        // but the gesture still reports nothing" look the same in the log.
        AppLog.Info($"Touchpad edge gesture {gesture} = {(enabled ? "on" : "off")} (0x{(byte)gesture:X2})");
        TouchpadVendorLink.Send((byte)gesture, enabled ? (byte)1 : (byte)0);
    }

    internal static bool IsEnabled(TouchpadEdgeGesture gesture)
        => HardwareSettings.GetTouchpadEdgeGesture(gesture) ?? true;

    internal static void Apply(TouchpadEdgeGesture gesture, bool enabled)
    {
        SetEnabled(gesture, enabled);
        HardwareSettings.SetTouchpadEdgeGesture(gesture, enabled);
    }

    /// <summary>
    /// Reapplies the saved gesture states. Values that the user has
    /// not touched are left alone, except for the Control Center gesture:
    /// the helper needs its event source to be on even before the first toggle.
    /// </summary>
    internal static void Reapply()
    {
        foreach (var gesture in All)
        {
            var enabled = HardwareSettings.GetTouchpadEdgeGesture(gesture);
            if (enabled is null)
            {
                if (gesture != TouchpadEdgeGesture.ControlCenter)
                    continue;

                // The UI presents the gesture as on by default. Enabling the
                // firmware flag is what makes the 0E 0A 03 report arrive.
                enabled = true;
            }

            try
            {
                SetEnabled(gesture, enabled.Value);
            }
            catch (Exception exception)
            {
                AppLog.Error($"Failed to reapply touchpad edge gesture {gesture}", exception);
            }
        }
    }
}
