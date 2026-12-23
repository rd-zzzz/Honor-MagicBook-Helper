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

    internal static bool? Read(HonorWmiSession session, bool logFailure = true)
    {
        try
        {
            var output = session.Call(GetCommand, logFailure);
            return output.Length > 1 ? FromRaw(output[1]) : null;
        }
        catch (HonorWmiCommandException)
        {
            return null;
        }
    }

    internal void SetEnabled(bool enabled)
    {
        using var session = new HonorWmiSession();
        session.Call(BuildSetCommand(enabled));
        // Confirm by reading GPLO back: SPLO returning 0 does not guarantee BIOS kept the value.
        if (Read(session) != enabled)
            throw new InvalidOperationException(L.T(
                "BIOS не сохранил настройку включения при открытии крышки.",
                "BIOS did not keep the power-on-lid-open setting.",
                "BIOS 未保存开盖开机设置。"));

        HardwareSettings.LidOpenPowerOnSupported = true;
        HardwareSettings.LidOpenPowerOn = enabled;
        HardwareSensorController.NoteWrittenLidOpenPowerOn(enabled);
    }
}
