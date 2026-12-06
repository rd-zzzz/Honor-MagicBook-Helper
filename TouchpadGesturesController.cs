namespace HonorMagicBookHelper;

/// <summary>An edge gesture on the touchpad; the value is the subcommand of the vendor report.</summary>
internal enum TouchpadEdgeGesture : byte
{
    /// <summary>Brightness adjustment, left edge. PC Manager registry: EdgeGestureAdjusBrightness.</summary>
    Brightness = TouchpadVendorLink.EdgeBrightnessCommand,

    /// <summary>Volume adjustment, right edge. PC Manager registry: EdgeGestureAdjusVolume.</summary>
    Volume = TouchpadVendorLink.EdgeVolumeCommand
}

/// <summary>
/// Touchpad edge gestures: a one-finger vertical swipe along the left edge
/// changes brightness, along the right edge - volume. The setting lives in the firmware and,
/// like haptics, is reset when the device reconnects and after sleep,
/// so it has to be reapplied.
///
/// Verified on a live device (Goodix HID\TOPS010, COL07):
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
/// </summary>
internal static class TouchpadGesturesController
{
    private static readonly TouchpadEdgeGesture[] All =
        [TouchpadEdgeGesture.Brightness, TouchpadEdgeGesture.Volume];

    /// <summary>
    /// Enables or disables a gesture in the touchpad firmware. Throws an exception
    /// if the device is not found or the report could not be written.
    /// </summary>
    internal static void SetEnabled(TouchpadEdgeGesture gesture, bool enabled)
        => TouchpadVendorLink.Send((byte)gesture, enabled ? (byte)1 : (byte)0);

    internal static bool IsEnabled(TouchpadEdgeGesture gesture)
        => HardwareSettings.GetTouchpadEdgeGesture(gesture) ?? true;

    internal static void Apply(TouchpadEdgeGesture gesture, bool enabled)
    {
        SetEnabled(gesture, enabled);
        HardwareSettings.SetTouchpadEdgeGesture(gesture, enabled);
    }

    /// <summary>
    /// Reapplies the saved gesture states. Values that the user has
    /// not touched are left alone: in the firmware they are enabled by default anyway.
    /// </summary>
    internal static void Reapply()
    {
        foreach (var gesture in All)
        {
            var enabled = HardwareSettings.GetTouchpadEdgeGesture(gesture);
            if (enabled is null)
                continue;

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
