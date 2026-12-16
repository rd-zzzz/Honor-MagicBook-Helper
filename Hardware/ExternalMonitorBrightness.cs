using System.ComponentModel;
using System.Runtime.InteropServices;

namespace HonorMagicBookHelper;

/// <summary>
/// Reads and writes external monitor hardware brightness over DDC/CI (dxva2.dll).
/// Handles are acquired and destroyed within each call so monitor hotplug or display sleep
/// cannot leave dangling physical-monitor handles.
/// </summary>
internal static class ExternalMonitorBrightness
{
    private const uint McCapsBrightness = 0x00000002;
    private const uint MonitorInfoPrimaryFlag = 1;

    internal sealed record MonitorSnapshot(
        string Key,
        string DisplayName,
        string DeviceName,
        int PhysicalIndex,
        bool SupportsBrightness,
        uint Min,
        uint Max,
        int Percent,
        string? Error);

    internal static IReadOnlyList<MonitorSnapshot> ProbeAll()
    {
        var activePaths = DisplayTopology.QueryActivePaths();
        var monitors = CollectMonitorHandles();
        if (monitors.Count == 0)
            return [];

        var results = new List<MonitorSnapshot>();
        foreach (var (handle, deviceName) in monitors)
        {
            var sourcePaths = activePaths
                .Where(path => string.Equals(path.SourceDeviceName, deviceName, StringComparison.OrdinalIgnoreCase))
                .ToList();

            // Skip outputs that only map to the built-in laptop panel: those use ACPI/WMI brightness.
            if (sourcePaths.Count > 0 && sourcePaths.All(path => path.IsInternal))
                continue;

            var externalPaths = sourcePaths.Where(path => !path.IsInternal).ToList();
            // When QueryDisplayConfig is unavailable or returned nothing, do not guess external displays.
            if (externalPaths.Count == 0)
                continue;

            if (!GetNumberOfPhysicalMonitorsFromHMONITOR(handle, out var count) || count == 0)
                continue;

            var physicals = new PhysicalMonitor[count];
            if (!GetPhysicalMonitorsFromHMONITOR(handle, count, physicals))
                continue;

            try
            {
                for (var index = 0; index < physicals.Length; index++)
                {
                    var physical = physicals[index];
                    // Under mirror/clone mode both internal and external share one HMONITOR; skip the
                    // entry matching the internal panel if its capabilities/description identify it, or
                    // probe capabilities cleanly and only expose monitors that aren't solely internal.
                    var pathHint = externalPaths.Count == physicals.Length
                        ? externalPaths[index]
                        : externalPaths[Math.Min(index, externalPaths.Count - 1)];

                    var name = ResolveMonitorName(pathHint.FriendlyName, physical.Description);
                    var key = $"{deviceName}#{index}:{name}";

                    if (!GetMonitorCapabilities(physical.Handle, out var caps, out _))
                    {
                        var errorCode = Marshal.GetLastWin32Error();
                        // In clone mode the first physical monitor may be the built-in panel (which
                        // rejects DDC/CI); skip internal probe failure when multiple physicals sit on a cloned HMONITOR.
                        if (sourcePaths.Any(path => path.IsInternal) && physicals.Length > externalPaths.Count && index == 0)
                            continue;

                        results.Add(new MonitorSnapshot(
                            key, name, deviceName, index, SupportsBrightness: false,
                            Min: 0, Max: 100, Percent: 0,
                            Error: new Win32Exception(errorCode).Message));
                        continue;
                    }

                    if ((caps & McCapsBrightness) == 0)
                    {
                        results.Add(new MonitorSnapshot(
                            key, name, deviceName, index, SupportsBrightness: false,
                            Min: 0, Max: 100, Percent: 0, Error: null));
                        continue;
                    }

                    if (!GetMonitorBrightness(physical.Handle, out var min, out var current, out var max))
                    {
                        var errorCode = Marshal.GetLastWin32Error();
                        results.Add(new MonitorSnapshot(
                            key, name, deviceName, index, SupportsBrightness: false,
                            Min: 0, Max: 100, Percent: 0,
                            Error: new Win32Exception(errorCode).Message));
                        continue;
                    }

                    var percent = ToPercent(current, min, max);
                    results.Add(new MonitorSnapshot(
                        key, name, deviceName, index, SupportsBrightness: true,
                        Min: min, Max: max, Percent: percent, Error: null));
                }
            }
            finally
            {
                DestroyPhysicalMonitors(count, physicals);
            }
        }

        return results;
    }

    internal static (bool Success, int AppliedPercent, string? Error) TrySetBrightness(
        string deviceName, int physicalIndex, int percent)
    {
        var clamped = Math.Clamp(percent, 0, 100);
        foreach (var (handle, name) in CollectMonitorHandles())
        {
            if (!string.Equals(name, deviceName, StringComparison.OrdinalIgnoreCase))
                continue;

            if (!GetNumberOfPhysicalMonitorsFromHMONITOR(handle, out var count) || physicalIndex >= count)
                return (false, clamped, "Monitor is no longer connected.");

            var physicals = new PhysicalMonitor[count];
            if (!GetPhysicalMonitorsFromHMONITOR(handle, count, physicals))
                return (false, clamped, new Win32Exception(Marshal.GetLastWin32Error()).Message);

            try
            {
                var physical = physicals[physicalIndex];
                if (!GetMonitorBrightness(physical.Handle, out var curMin, out _, out var curMax) || curMax <= curMin)
                    return (false, clamped, "Monitor did not report brightness range.");

                var raw = FromPercent(clamped, curMin, curMax);
                if (!SetMonitorBrightness(physical.Handle, raw))
                {
                    var error = new Win32Exception(Marshal.GetLastWin32Error()).Message;
                    return (false, clamped, error);
                }

                // Read back with short retries because some monitors/docks apply DDC/CI asynchronously
                // in their MCU and report the previous value immediately after SetMonitorBrightness.
                const int readbackAttempts = 3;
                const int readbackRetryDelayMilliseconds = 80;
                var actualPercent = clamped;
                var verifiedReadback = false;
                for (var attempt = 0; attempt < readbackAttempts; attempt++)
                {
                    if (attempt > 0)
                        Thread.Sleep(readbackRetryDelayMilliseconds);

                    if (GetMonitorBrightness(physical.Handle, out var rbMin, out var rbCurrent, out var rbMax)
                        && rbMax > rbMin)
                    {
                        verifiedReadback = true;
                        actualPercent = ToPercent(rbCurrent, rbMin, rbMax);
                        if (Math.Abs(actualPercent - clamped) <= 3)
                            return (true, actualPercent, null);
                    }
                }

                return (false, actualPercent, verifiedReadback
                    ? "Monitor rejected DDC/CI brightness."
                    : "Monitor did not verify DDC/CI brightness.");
            }
            finally
            {
                DestroyPhysicalMonitors(count, physicals);
            }
        }

        return (false, clamped, "Monitor handle not found.");
    }

    internal static int ToPercent(uint current, uint min, uint max)
    {
        if (max <= min)
            return 0;
        var ratio = (current - min) / (double)(max - min);
        return Math.Clamp((int)Math.Round(ratio * 100.0), 0, 100);
    }

    internal static uint FromPercent(int percent, uint min, uint max)
    {
        if (max <= min)
            return min;
        var ratio = Math.Clamp(percent, 0, 100) / 100.0;
        return min + (uint)Math.Round(ratio * (max - min));
    }

    private static string ResolveMonitorName(string friendlyName, string? description)
    {
        if (!string.IsNullOrWhiteSpace(friendlyName))
            return friendlyName.Trim();
        var cleaned = description?.Trim();
        if (!string.IsNullOrEmpty(cleaned)
            && !cleaned.Equals("Generic PnP Monitor", StringComparison.OrdinalIgnoreCase)
            && !cleaned.Equals("通用即插即用监视器", StringComparison.Ordinal))
            return cleaned;
        return L.T("Внешний монитор", "External display", "外接显示器");
    }

    private static List<(IntPtr Handle, string DeviceName)> CollectMonitorHandles()
    {
        var list = new List<(IntPtr, string)>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (hMonitor, _, _, _) =>
        {
            var info = new MonitorInfoEx { Size = Marshal.SizeOf<MonitorInfoEx>() };
            if (GetMonitorInfoW(hMonitor, ref info) && !string.IsNullOrEmpty(info.Device))
                list.Add((hMonitor, info.Device));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, IntPtr rect, IntPtr data);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        internal int Left;
        internal int Top;
        internal int Right;
        internal int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfoEx
    {
        internal int Size;
        internal Rect Monitor;
        internal Rect Work;
        internal uint Flags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        internal string Device;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PhysicalMonitor
    {
        internal IntPtr Handle;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        internal string Description;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayMonitors(
        IntPtr hdc, IntPtr clipRect, MonitorEnumProc callback, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfoEx info);

    [DllImport("dxva2.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr monitor, out uint count);

    [DllImport("dxva2.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetPhysicalMonitorsFromHMONITOR(
        IntPtr monitor, uint arraySize, [Out] PhysicalMonitor[] monitors);

    [DllImport("dxva2.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyPhysicalMonitors(
        uint arraySize, [In] PhysicalMonitor[] monitors);

    [DllImport("dxva2.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorCapabilities(
        IntPtr physicalMonitor, out uint capabilities, out uint colorTemperatures);

    [DllImport("dxva2.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorBrightness(
        IntPtr physicalMonitor, out uint minimum, out uint current, out uint maximum);

    [DllImport("dxva2.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetMonitorBrightness(
        IntPtr physicalMonitor, uint newBrightness);
}
