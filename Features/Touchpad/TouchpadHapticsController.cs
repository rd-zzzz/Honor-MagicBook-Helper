namespace HonorMagicBookHelper;

internal enum TouchpadHapticsLevel
{
    Low = 0,
    Medium = 1,
    High = 2
}

/// <summary>
/// Honor touchpad haptic feedback intensity (Goodix force pad).
/// Subcommand 0x02 of the vendor report, see <see cref="TouchpadVendorLink"/>:
/// 0 - low, 1 - medium, 2 - high.
/// </summary>
internal static class TouchpadHapticsController
{
    internal static bool IsSupported() => TouchpadVendorLink.SupportsForcePadFeel;

    /// <summary>
    /// Applies the level to the touchpad firmware. Throws if the device
    /// is not found or the report could not be written.
    /// </summary>
    internal static void SetLevel(TouchpadHapticsLevel level)
        => TouchpadVendorLink.Send(TouchpadVendorLink.HapticsCommand, (byte)level);

    /// <summary>
    /// Reapplies the saved level: the firmware resets it
    /// when the device reconnects and after waking from sleep.
    /// </summary>
    internal static bool Reapply()
    {
        if (!TouchpadVendorLink.SupportsForcePadFeel)
            return true;

        var level = HardwareSettings.TouchpadHaptics;
        if (level is null)
            return true;

        try
        {
            SetLevel(level.Value);
            return true;
        }
        catch (Exception exception)
        {
            AppLog.Error("Failed to reapply touchpad haptics level", exception);
            return false;
        }
    }
}
