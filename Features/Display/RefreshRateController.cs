using System.Runtime.InteropServices;

namespace HonorMagicBookHelper;

/// <summary>
/// Refresh rate of the built-in panel.
///
/// The mode is changed via ChangeDisplaySettingsExW on the user's behalf without
/// administrator rights. All available 32-bit progressive rates at the active resolution
/// are discovered dynamically from EnumDisplaySettingsW.
/// </summary>
internal static class RefreshRateController
{
    /// <summary>The current screen mode: output device, resolution and rate.</summary>
    internal readonly record struct DisplayMode(string DeviceName, uint Width, uint Height, uint Hertz);

    /// <summary>
    /// True when only the single built-in screen is attached to the desktop (no extended
    /// monitor or cloned projection active). Automatic power-based switching stays scoped
    /// to single-screen use so connecting a projector or external display never triggers
    /// unexpected mode switches.
    /// </summary>
    internal static bool IsSingleDisplay()
        => DisplayTopology.FindInternalPath() is { IsClone: false } internalPath
            && SingleDisplayDevice() is { } only
            && string.Equals(only, internalPath.SourceDeviceName, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The current mode of the built-in panel, even when an external display is attached in
    /// extended mode. Returns null when the internal panel is inactive or cloned.
    /// </summary>
    internal static DisplayMode? Query()
    {
        var device = FindInternalDisplayDevice();
        return device is null ? null : QueryDevice(device);
    }

    internal static DisplayMode? QueryDevice(string device)
    {
        var current = NewMode();
        if (!NativeMethods.EnumDisplaySettingsW(device, NativeMethods.EnumCurrentSettings, ref current))
            return null;
        if (current.DisplayFrequency == 0)
            return null;

        return new DisplayMode(device, current.PelsWidth, current.PelsHeight, current.DisplayFrequency);
    }

    /// <summary>The progressive rates the panel supports at the current resolution.</summary>
    internal static IReadOnlyList<uint> AvailableRates(DisplayMode mode)
    {
        var raw = new SortedSet<uint>();
        for (var index = 0; ; index++)
        {
            var candidate = NewMode();
            if (!NativeMethods.EnumDisplaySettingsW(mode.DeviceName, index, ref candidate))
                break;
            if (candidate.PelsWidth != mode.Width || candidate.PelsHeight != mode.Height)
                continue;
            if (candidate.BitsPerPel != 32)
                continue;
            if ((candidate.DisplayFlags & NativeMethods.DmInterlaced) != 0)
                continue;
            if (candidate.DisplayFrequency == 0)
                continue;
            raw.Add(candidate.DisplayFrequency);
        }

        return NormalizeRates(raw);
    }

    /// <summary>
    /// Drops NTSC-truncated twins such as 59 when 60 exists, 119 when 120 exists, or
    /// 143/164/239 alongside 144/165/240, while keeping distinct panel rates intact.
    /// </summary>
    internal static IReadOnlyList<uint> NormalizeRates(IEnumerable<uint> rawRates)
    {
        var sorted = new SortedSet<uint>(rawRates.Where(rate => rate > 0));
        if (sorted.Count == 0)
            return [];

        var result = new List<uint>(sorted.Count);
        foreach (var rate in sorted)
        {
            if (sorted.Contains(rate + 1))
                continue;
            result.Add(rate);
        }

        return result;
    }

    /// <summary>
    /// The nearest supported rate: e.g. 120 Hz on a panel that only does 60/90 turns
    /// into 90 rather than a refusal to switch.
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
    /// the mode back: drivers can accept the call and silently keep the previous rate.
    /// </summary>
    internal static bool TrySet(DisplayMode mode, uint hertz)
    {
        var requested = NewMode();
        if (!NativeMethods.EnumDisplaySettingsW(mode.DeviceName, NativeMethods.EnumCurrentSettings, ref requested))
            return false;

        requested.DisplayFrequency = hertz;
        requested.DisplayFlags &= ~NativeMethods.DmInterlaced;
        requested.Fields |= NativeMethods.DmDisplayFrequency | NativeMethods.DmDisplayFlags;
        if (NativeMethods.ChangeDisplaySettingsExW(
                mode.DeviceName, ref requested, IntPtr.Zero, NativeMethods.CdsTest, IntPtr.Zero)
            != NativeMethods.DispChangeSuccessful)
            return false;

        var result = NativeMethods.ChangeDisplaySettingsExW(
            mode.DeviceName, ref requested, IntPtr.Zero, NativeMethods.CdsUpdateRegistry, IntPtr.Zero);
        if (result != NativeMethods.DispChangeSuccessful)
            return false;

        return QueryDevice(mode.DeviceName) is { } applied && applied.Hertz == hertz;
    }

    private static NativeMethods.DevMode NewMode() => new()
    {
        Size = (ushort)Marshal.SizeOf<NativeMethods.DevMode>()
    };

    private static NativeMethods.DisplayDevice NewDevice() => new()
    {
        Size = Marshal.SizeOf<NativeMethods.DisplayDevice>()
    };

    private static string? FindInternalDisplayDevice()
        => DisplayTopology.FindInternalPath() is { IsClone: false } internalPath
            ? internalPath.SourceDeviceName
            : null;

    /// <summary>
    /// The output device name when only one desktop screen is active. Adapters without a
    /// connected monitor are skipped so inactive virtual displays do not count.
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
