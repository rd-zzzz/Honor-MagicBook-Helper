using System.Runtime.InteropServices;

namespace HonorMagicBookHelper;

internal enum GammaRampOutcome
{
    Applied,
    Unsupported,
    WriteFailed,
    NoDisplay
}

internal readonly record struct GammaRampResult(GammaRampOutcome Outcome, int Displays);

/// <summary>
/// The display gamma ramp: one 256-entry curve per channel, applied by the graphics
/// driver after the desktop is composed.
///
/// This is the only colour control Windows exposes to every GPU, which is why the eye-care
/// mode uses it instead of the Intel pixel-transformation pipeline that PC Manager drives
/// through IGCL: that one needs an Intel display and a reverse-engineered structure layout.
///
/// It is not a hardware write in the sense of <see cref="HardwareCommand"/> - no BIOS, EC or
/// WMI command is involved and no elevation is needed; the curve lives in the driver until the
/// mode changes, the driver resets it, or somebody else writes a different one.
/// </summary>
internal static class GammaRamp
{
    private const int Entries = 256;

    // Two neighbouring steps of this panel's 10-bit ramp, expressed in the 16-bit space. A
    // driver that quantizes the curve to its own precision still passes, while one that
    // ignores the call and keeps its own ramp fails the readback by far more than this.
    private const int Tolerance = 2 * 65535 / 1023;

    // Captured before the first write, so that a disable returns the driver to what was
    // there before rather than to a flat curve. Capturing happens while the effect is being
    // turned on; after a crash that is our own tint, but the driver drops it on the next mode
    // change anyway and the alternative - a stored copy - would be stale in a different way.
    private static readonly Dictionary<string, ushort[]> Captured = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Lock Gate = new();

    /// <summary>
    /// The identity curve scaled per channel. Both branches are plain arithmetic so that the
    /// page can be tested without a display; the exponent stays at 1 because the panel applies
    /// its own transfer curve and stacking a second gamma visibly changes contrast.
    /// </summary>
    internal static ushort[] BuildCurve(double red, double green, double blue)
    {
        var curve = new ushort[Entries * 3];
        for (var i = 0; i < Entries; i++)
        {
            var level = i / (double)(Entries - 1);
            curve[i] = Encode(level * red);
            curve[Entries + i] = Encode(level * green);
            curve[Entries * 2 + i] = Encode(level * blue);
        }

        return curve;
    }

    private static ushort Encode(double value) =>
        (ushort)Math.Round(Math.Clamp(value, 0, 1) * 65535);

    internal static GammaRampOutcome ClassifyApplyResult(int totalDevices, int writeFailures, int verified)
    {
        if (totalDevices <= 0)
            return GammaRampOutcome.NoDisplay;
        if (writeFailures > 0)
            return GammaRampOutcome.WriteFailed;
        return verified == totalDevices
            ? GammaRampOutcome.Applied
            : GammaRampOutcome.Unsupported;
    }

    /// <summary>
    /// Writes the curve to every active display and reads each one back. Requires capturing
    /// the original curve first, and rolls back every written display if any display fails
    /// to write or verify so no display is left half-tinted while reporting failure.
    /// </summary>
    internal static GammaRampResult Apply(ushort[] curve)
    {
        lock (Gate)
        {
            var devices = ActiveDevices();
            if (devices.Length == 0)
                return new GammaRampResult(GammaRampOutcome.NoDisplay, 0);

            var writeFailures = 0;
            var verified = 0;
            foreach (var device in devices)
            {
                var dc = CreateDCW(device, null, null, IntPtr.Zero);
                if (dc == IntPtr.Zero)
                {
                    writeFailures++;
                    AppLog.Error($"GammaRamp CreateDCW failed for {device} (error {Marshal.GetLastWin32Error()})");
                    continue;
                }

                try
                {
                    // HWD-11: capture original curve before writing so a later Apply never
                    // captures our own tint as the original ramp.
                    if (!Captured.ContainsKey(device))
                    {
                        var original = new ushort[Entries * 3];
                        if (!GetDeviceGammaRamp(dc, original))
                        {
                            writeFailures++;
                            AppLog.Error($"GammaRamp GetDeviceGammaRamp failed before write for {device} (error {Marshal.GetLastWin32Error()})");
                            continue;
                        }
                        Captured[device] = original;
                    }

                    if (!SetDeviceGammaRamp(dc, curve))
                    {
                        writeFailures++;
                        AppLog.Error($"GammaRamp SetDeviceGammaRamp failed for {device} (error {Marshal.GetLastWin32Error()})");
                        continue;
                    }

                    var readback = new ushort[Entries * 3];
                    if (GetDeviceGammaRamp(dc, readback) && Matches(readback, curve))
                        verified++;
                }
                finally
                {
                    DeleteDC(dc);
                }
            }

            var outcome = ClassifyApplyResult(devices.Length, writeFailures, verified);
            if (outcome != GammaRampOutcome.Applied && !Restore())
                AppLog.Error("Gamma rollback incomplete; retaining pending displays");

            return new GammaRampResult(outcome, outcome == GammaRampOutcome.Applied ? verified : 0);
        }
    }

    /// <summary>Puts each display back to the curve that was there before the first apply.</summary>
    internal static bool HasPendingOriginals
    {
        get { lock (Gate) return Captured.Count != 0; }
    }

    internal static bool Restore()
    {
        lock (Gate)
        {
            var devices = ActiveDevices();
            var active = new HashSet<string>(devices, StringComparer.OrdinalIgnoreCase);
            if (devices.Length > 0)
            {
                foreach (var device in Captured.Keys.Where(device => !active.Contains(device)).ToArray())
                {
                    // The display is gone. Keeping its pending curve forever would make every
                    // later restore fail; Windows re-applies a fresh ramp when it reconnects.
                    AppLog.Info($"GammaRamp dropped pending original for inactive display {device}");
                    Captured.Remove(device);
                }
            }

            var allRestored = true;
            foreach (var device in devices)
            {
                if (!Captured.ContainsKey(device))
                    continue;
                if (!TryRestoreDeviceLocked(device))
                    allRestored = false;
            }
            return allRestored && Captured.Count == 0;
        }
    }

    private static bool TryRestoreDeviceLocked(string device)
    {
        if (!Captured.TryGetValue(device, out var original))
            return true;

        var dc = CreateDCW(device, null, null, IntPtr.Zero);
        if (dc == IntPtr.Zero)
        {
            AppLog.Error($"GammaRamp Restore CreateDCW failed for {device} (error {Marshal.GetLastWin32Error()})");
            return false;
        }

        try
        {
            if (SetDeviceGammaRamp(dc, original))
            {
                Captured.Remove(device);
                return true;
            }

            AppLog.Error($"GammaRamp Restore SetDeviceGammaRamp failed for {device} (error {Marshal.GetLastWin32Error()})");
            return false;
        }
        finally
        {
            DeleteDC(dc);
        }
    }

    internal static (int Total, int Readable) ProbeReadSupport()
    {
        var devices = ActiveDevices();
        if (devices.Length == 0)
            return (0, 0);

        var readable = 0;
        var curve = new ushort[Entries * 3];
        foreach (var device in devices)
        {
            var dc = CreateDCW(device, null, null, IntPtr.Zero);
            if (dc == IntPtr.Zero)
                continue;

            try
            {
                if (GetDeviceGammaRamp(dc, curve))
                    readable++;
            }
            finally
            {
                DeleteDC(dc);
            }
        }

        return (devices.Length, readable);
    }

    private static bool Matches(ushort[] readback, ushort[] expected)
    {
        for (var i = 0; i < expected.Length; i++)
        {
            if (Math.Abs(readback[i] - expected[i]) > Tolerance)
                return false;
        }

        return true;
    }

    // A desktop device name (\\.\DISPLAY1) indexes the display adapter directly, and CreateDC
    // needs exactly that. Going through the monitor list would add a mapping step without
    // changing the answer.
    private static string[] ActiveDevices() =>
        Screen.AllScreens.Select(screen => screen.DeviceName).ToArray();

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern IntPtr CreateDCW(string? driver, string? device, string? port, IntPtr devMode);

    [DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetDeviceGammaRamp(IntPtr hdc, [Out] ushort[] ramp);

    [DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetDeviceGammaRamp(IntPtr hdc, [In] ushort[] ramp);
}
