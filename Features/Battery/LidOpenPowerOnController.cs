namespace HonorMagicBookHelper;

/// <summary>
/// Controls HONOR BIOS "Power on when lid opens" via OemWMIMethod.OemWMIfun:
/// 06 1E (0x00001E06) reads the current flag; 06 1D (0x00001D06 / 0x00011D06) writes it.
/// Discovered from HONOR PC Manager's MonPowerPlugin.dll and cross-checked with
/// StabilityDetectPlugin.dll (u8Output[0] == 0 indicates success, u8Output[1] == 1 enabled, 0 disabled).
/// Availability is probed during privileged sensor reads so unsupported models never expose the switch.
/// </summary>
internal sealed class LidOpenPowerOnController
{
    internal const ulong GetCommand = 0x00001E06;
    private const ulong SetCommand = 0x00001D06;

    internal static bool IsSupported() => HardwareSettings.LidOpenPowerOnSupported == true;

    internal static bool? FromRaw(int? raw) => raw switch
    {
        1 => true,
        0 => false,
        _ => null
    };

    internal static byte ToRaw(bool enabled) => enabled ? (byte)1 : (byte)0;

    internal static ulong BuildSetCommand(bool enabled)
        => enabled ? (SetCommand | 0x10000UL) : SetCommand;

    internal void SetEnabled(bool enabled)
    {
        HonorWmi.Call(BuildSetCommand(enabled));
        HardwareSettings.LidOpenPowerOnSupported = true;
        HardwareSettings.LidOpenPowerOn = enabled;
        HardwareSensorController.NoteWrittenLidOpenPowerOn(enabled);
    }
}
