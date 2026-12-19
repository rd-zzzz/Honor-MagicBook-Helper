namespace HonorMagicBookHelper;

/// <summary>
/// The indicator on the microphone key (F7).
///
/// The firmware does not light it by itself: the key only sends an OemWMIEvent,
/// and software sets the LED with a separate command. In Linux huawei-wmi
/// controls it with the same code (MICMUTE_LED_SET, ACPI method \SMLS), where the LED
/// is registered as an ordinary led_classdev with the audio-micmute trigger -
/// that is, its state is managed by the system as well, not by the hardware.
/// That is why after Honor PC Manager is removed the LED stays in the position
/// in which it was left.
/// </summary>
internal static class MicMuteLedController
{
    private const byte GroupPower = 0x04;
    private const byte CommandMicMuteLed = 0x0B;

    /// <summary>Returns false if the BIOS is unavailable - the LED then simply does not change.</summary>
    internal static bool TrySet(bool on, bool allowElevation = true)
        => HonorAcpiDirect.TryCall(GroupPower, CommandMicMuteLed, on ? (byte)1 : (byte)0, allowElevation);
}
