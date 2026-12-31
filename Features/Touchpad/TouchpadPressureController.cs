namespace HonorMagicBookHelper;

/// <summary>Press sensitivity of the force touchpad. PC Manager exposes two levels, not three.</summary>
internal enum TouchpadPressureSensitivity : byte
{
    Low = 0,
    High = 1
}

/// <summary>
/// Honor touchpad press sensitivity (Goodix force pad).
/// Subcommand 0x01 of the vendor report, see <see cref="TouchpadVendorLink"/>:
/// 0 - low, 1 - high. PC Manager's settings window reads the same two values from
/// HKCU\SOFTWARE\PCManager\TouchPadSetting\sensitivity.
///
/// The subcommand is inferred from the PC Manager property IDs: sensitivity is
/// 0x2400002 while the already captured vibration command is 0x2400003 -> 0x02,
/// and the other edge gestures follow the same -1 offset. It still needs a live-device
/// confirmation; the controller is isolated here so that a different byte would only
/// change one constant.
/// </summary>
internal static class TouchpadPressureController
{
    internal static bool IsSupported() => TouchpadVendorLink.SupportsForcePadFeel;

    /// <summary>
    /// Applies the level to the touchpad firmware. Throws if the device
    /// is not found or the report could not be written.
    /// </summary>
    internal static void SetLevel(TouchpadPressureSensitivity level)
        => TouchpadVendorLink.Send(TouchpadVendorLink.PressureSensitivityCommand, (byte)level);

    /// <summary>
    /// Reapplies the saved level: the firmware resets it
    /// when the device reconnects and after waking from sleep.
    /// </summary>
    internal static bool Reapply()
    {
        if (!TouchpadVendorLink.SupportsForcePadFeel)
            return true;

        var level = HardwareSettings.TouchpadPressure;
        if (level is null)
            return true;

        try
        {
            SetLevel(level.Value);
            return true;
        }
        catch (Exception exception)
        {
            AppLog.Error("Failed to reapply touchpad press sensitivity", exception);
            return false;
        }
    }
}
