namespace HonorMagicBookHelper;

// Brightness step through Honor ACPI-WMI: `06 35 <direction>`.
// The EC/firmware changes the value, so Windows draws its own stock OSD - unlike
// WmiMonitorBrightnessMethods.WmiSetBrightness, which does not raise the OSD.
// The step is set by the firmware (10%), so the fallback step does not affect this path.
internal static class HonorAcpiBrightness
{
    private const byte GroupDisplay = 0x06;
    private const byte CommandBrightness = 0x35;
    private const byte DirectionUp = 0x00;
    private const byte DirectionDown = 0x01;

    // Returns false if the ACPI path is unavailable - the caller falls back to WMI.
    internal static bool TryStep(bool up)
        => HonorAcpiDirect.TryCall(GroupDisplay, CommandBrightness, up ? DirectionUp : DirectionDown);
}
