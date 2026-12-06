using System.Runtime.InteropServices;

namespace HonorMagicBookHelper;

/// <summary>
/// Refresh rate of the built-in panel.
///
/// The ZQC-P panel runs at 3120x2080 and supports only 60 and 120 Hz,
/// so the mode is set with a single rate within the current resolution.
/// Changing the mode does not need administrator rights: ChangeDisplaySettingsEx
/// runs on behalf of an ordinary user.
///
/// The application touches the mode only when exactly one screen is connected.
/// A dock with an external monitor, extended desktop mode and virtual
/// displays (wireless monitor, IDD) yield several output devices, and the
/// application does not know which of them the person considers primary:
/// in that case the rate stays the one the system has chosen.
/// </summary>
internal static class RefreshRateController
{
    /// <summary>The current screen mode: output device, resolution and rate.</summary>
    internal readonly record struct DisplayMode(string DeviceName, uint Width, uint Height, uint Hertz);

    /// <summary>
    /// The current mode, if exactly one screen is connected to the system.
    /// null - there are several screens or the mode could not be read.
    /// </summary>
    internal static DisplayMode? Query()
    {
        if (SingleDisplayDevice() is not { } device)
            return null;

        var current = NewMode();
        if (!NativeMethods.EnumDisplaySettingsW(device, NativeMethods.EnumCurrentSettings, ref current))
            return null;
        if (current.DisplayFrequency == 0)
            return null;

        return new DisplayMode(device, current.PelsWidth, current.PelsHeight, current.DisplayFrequency);
    }

    /// <summary>The rates the panel supports at the current resolution.</summary>
    internal static IReadOnlyList<uint> AvailableRates(DisplayMode mode)
    {
        // SortedSet: enumerating the modes returns each rate several times,
        // once per color depth and scan mode.
        var rates = new SortedSet<uint>();
        for (var index = 0; ; index++)
        {
            var candidate = NewMode();
            if (!NativeMethods.EnumDisplaySettingsW(mode.DeviceName, index, ref candidate))
                break;
            if (candidate.PelsWidth != mode.Width || candidate.PelsHeight != mode.Height)
                continue;
            if (candidate.BitsPerPel != 32)
                continue;
            if (candidate.DisplayFrequency == 0)
                continue;
            rates.Add(candidate.DisplayFrequency);
        }

        return [.. rates];
    }

    /// <summary>
    /// The nearest supported rate: 120 Hz chosen in the menu on a panel
    /// that only does 60 turns into 60 rather than into a refusal to switch.
    /// </summary>
    internal static uint Nearest(IReadOnlyList<uint> available, uint desired)
    {
        var best = available[0];
        foreach (var rate in available)
        {
            if (Math.Abs((long)rate - desired) < Math.Abs((long)best - desired))
                best = rate;
        }

        return best;
    }

    /// <summary>
    /// Switches the rate within the current resolution and verifies the result by reading
    /// the mode: the Intel driver accepts the request and in rare cases keeps
    /// the previous rate, so a successful return code alone means nothing.
    /// </summary>
    internal static bool TrySet(DisplayMode mode, uint hertz)
    {
        var requested = NewMode();
        if (!NativeMethods.EnumDisplaySettingsW(mode.DeviceName, NativeMethods.EnumCurrentSettings, ref requested))
            return false;

        requested.DisplayFrequency = hertz;
        requested.Fields |= NativeMethods.DmDisplayFrequency;
        if (NativeMethods.ChangeDisplaySettingsExW(
                mode.DeviceName, ref requested, IntPtr.Zero, NativeMethods.CdsTest, IntPtr.Zero)
            != NativeMethods.DispChangeSuccessful)
            return false;

        var result = NativeMethods.ChangeDisplaySettingsExW(
            mode.DeviceName, ref requested, IntPtr.Zero, NativeMethods.CdsUpdateRegistry, IntPtr.Zero);
        if (result != NativeMethods.DispChangeSuccessful)
            return false;

        return Query() is { } applied && applied.Hertz == hertz;
    }

    private static NativeMethods.DevMode NewMode() => new()
    {
        Size = (ushort)Marshal.SizeOf<NativeMethods.DevMode>()
    };

    private static NativeMethods.DisplayDevice NewDevice() => new()
    {
        Size = Marshal.SizeOf<NativeMethods.DisplayDevice>()
    };

    /// <summary>
    /// The output device name of the single screen. Adapters without a connected
    /// monitor (virtual displays included) are skipped: they have no
    /// mode that could be switched.
    /// </summary>
    private static string? SingleDisplayDevice()
    {
        string? only = null;
        var displays = 0;

        for (uint index = 0; ; index++)
        {
            var adapter = NewDevice();
            if (!NativeMethods.EnumDisplayDevicesW(null, index, ref adapter, 0))
                break;
            if ((adapter.StateFlags & NativeMethods.DisplayDeviceAttachedToDesktop) == 0)
                continue;

            var monitors = AttachedMonitorCount(adapter.DeviceName);
            if (monitors == 0)
                continue;
            if (monitors > 1)
                return null;

            only = adapter.DeviceName;
            if (++displays > 1)
                return null;
        }

        return displays == 1 ? only : null;
    }

    private static int AttachedMonitorCount(string adapterName)
    {
        var count = 0;
        for (uint index = 0; ; index++)
        {
            var monitor = NewDevice();
            if (!NativeMethods.EnumDisplayDevicesW(adapterName, index, ref monitor, 0))
                break;
            if ((monitor.StateFlags & NativeMethods.DisplayDeviceAttachedToDesktop) != 0)
                count++;
        }

        return count;
    }
}
