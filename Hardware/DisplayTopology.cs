using System.Runtime.InteropServices;

namespace HonorMagicBookHelper;

/// <summary>
/// Active display path enumeration through QueryDisplayConfig. Used both to pinpoint the
/// built-in panel even when external monitors are connected, and to discover external
/// monitors with their friendly device names for DDC/CI brightness control.
/// </summary>
internal static class DisplayTopology
{
    private const uint QueryOnlyActivePaths = 0x00000002;
    private const int ErrorInsufficientBuffer = 122;
    private const int MaxPaths = 64;
    private const int ModeInfoSize = 64;

    private const uint GetSourceName = 1;
    private const uint GetTargetName = 2;

    internal readonly record struct ActivePath(
        string SourceDeviceName,
        string FriendlyName,
        uint OutputTechnology,
        bool IsInternal,
        bool IsClone,
        Luid AdapterId,
        uint TargetId,
        string? MonitorDevicePath = null);

    internal static IReadOnlyList<ActivePath> QueryActivePaths()
    {
        if (TryQueryActivePaths(out var paths, out var error))
            return paths;

        if (error is not null)
            AppLog.Error($"Display topology query failed: {error}");
        return [];
    }

    internal static bool TryQueryActivePaths(out IReadOnlyList<ActivePath> paths, out string? error)
    {
        paths = [];
        error = null;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var sizeResult = GetDisplayConfigBufferSizes(QueryOnlyActivePaths, out var pathCount, out var modeCount);
            if (sizeResult != 0)
            {
                error = $"GetDisplayConfigBufferSizes failed (code {sizeResult})";
                return false;
            }

            if (pathCount == 0)
                return true;

            if (pathCount > MaxPaths)
            {
                error = $"GetDisplayConfigBufferSizes returned invalid path count {pathCount}";
                return false;
            }

            var pathSize = Marshal.SizeOf<PathInfo>();
            var pathsPtr = Marshal.AllocHGlobal((int)pathCount * pathSize);
            var modesPtr = Marshal.AllocHGlobal(Math.Max(1, (int)modeCount) * ModeInfoSize);
            try
            {
                // Always allocate modes when modeCount > 0; QueryDisplayConfig rejects a null buffer.
                var result = QueryDisplayConfig(
                    QueryOnlyActivePaths, ref pathCount, pathsPtr, ref modeCount, modesPtr, IntPtr.Zero);
                if (result == ErrorInsufficientBuffer)
                    continue;
                if (result != 0)
                {
                    error = $"QueryDisplayConfig failed (code {result})";
                    return false;
                }

                var raw = new List<PathInfo>((int)pathCount);
                var sourceCounts = new Dictionary<(uint Low, int High, uint Id), int>();
                for (var index = 0; index < pathCount; index++)
                {
                    var path = Marshal.PtrToStructure<PathInfo>(IntPtr.Add(pathsPtr, index * pathSize));
                    if (path.TargetInfo.TargetAvailable == 0)
                        continue;

                    raw.Add(path);
                    var key = (path.SourceInfo.AdapterId.Low, path.SourceInfo.AdapterId.High, path.SourceInfo.Id);
                    sourceCounts[key] = sourceCounts.GetValueOrDefault(key) + 1;
                }

                var list = new List<ActivePath>(raw.Count);
                foreach (var path in raw)
                {
                    var sourceName = ReadSourceDeviceName(path.SourceInfo.AdapterId, path.SourceInfo.Id);
                    if (string.IsNullOrEmpty(sourceName))
                        continue;

                    var (friendlyName, monitorDevicePath) = ReadTargetInfo(path.TargetInfo.AdapterId, path.TargetInfo.Id);
                    var key = (path.SourceInfo.AdapterId.Low, path.SourceInfo.AdapterId.High, path.SourceInfo.Id);
                    var isClone = sourceCounts.GetValueOrDefault(key) > 1;
                    list.Add(new ActivePath(
                        sourceName,
                        friendlyName,
                        path.TargetInfo.OutputTechnology,
                        IsInternalOutput(path.TargetInfo.OutputTechnology),
                        isClone,
                        path.TargetInfo.AdapterId,
                        path.TargetInfo.Id,
                        monitorDevicePath));
                }

                paths = list;
                return true;
            }
            finally
            {
                Marshal.FreeHGlobal(pathsPtr);
                Marshal.FreeHGlobal(modesPtr);
            }
        }

        error = "QueryDisplayConfig retry limit exceeded (ERROR_INSUFFICIENT_BUFFER)";
        return false;
    }

    internal static ActivePath? FindInternalPath()
    {
        foreach (var path in QueryActivePaths())
        {
            if (path.IsInternal)
                return path;
        }

        return null;
    }

    internal static bool IsInternalOutput(uint technology) => technology is
        0x80000000 // DISPLAYCONFIG_OUTPUT_TECHNOLOGY_INTERNAL
        or 11      // DISPLAYCONFIG_OUTPUT_TECHNOLOGY_DISPLAYPORT_EMBEDDED
        or 13      // DISPLAYCONFIG_OUTPUT_TECHNOLOGY_UDI_EMBEDDED
        or 6;      // DISPLAYCONFIG_OUTPUT_TECHNOLOGY_LVDS

    private static string ReadSourceDeviceName(Luid adapterId, uint sourceId)
    {
        var info = new SourceDeviceName
        {
            Header = new DeviceInfoHeader
            {
                Type = GetSourceName,
                Size = (uint)Marshal.SizeOf<SourceDeviceName>(),
                AdapterId = adapterId,
                Id = sourceId
            }
        };
        return DisplayConfigGetDeviceInfo(ref info) == 0 ? info.ViewGdiDeviceName ?? string.Empty : string.Empty;
    }

    private static (string FriendlyName, string? DevicePath) ReadTargetInfo(Luid adapterId, uint targetId)
    {
        var info = new TargetDeviceName
        {
            Header = new DeviceInfoHeader
            {
                Type = GetTargetName,
                Size = (uint)Marshal.SizeOf<TargetDeviceName>(),
                AdapterId = adapterId,
                Id = targetId
            }
        };
        if (DisplayConfigGetDeviceInfo(ref info) != 0)
            return (string.Empty, null);

        var friendly = (info.MonitorFriendlyDeviceName ?? string.Empty).Trim();
        var path = string.IsNullOrWhiteSpace(info.MonitorDevicePath) ? null : info.MonitorDevicePath.Trim();
        return (friendly, path);
    }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct Luid
    {
        internal readonly uint Low;
        internal readonly int High;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInfoHeader
    {
        internal uint Type;
        internal uint Size;
        internal Luid AdapterId;
        internal uint Id;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct PathSourceInfo
    {
        internal readonly Luid AdapterId;
        internal readonly uint Id;
        internal readonly uint ModeInfoIdx;
        internal readonly uint StatusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct Rational
    {
        internal readonly uint Numerator;
        internal readonly uint Denominator;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PathTargetInfo
    {
        internal Luid AdapterId;
        internal uint Id;
        internal uint ModeInfoIdx;
        internal uint OutputTechnology;
        internal uint Rotation;
        internal uint Scaling;
        internal Rational RefreshRate;
        internal uint ScanLineOrdering;
        internal int TargetAvailable;
        internal uint StatusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PathInfo
    {
        internal PathSourceInfo SourceInfo;
        internal PathTargetInfo TargetInfo;
        internal uint Flags;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SourceDeviceName
    {
        internal DeviceInfoHeader Header;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        internal string ViewGdiDeviceName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct TargetDeviceName
    {
        internal DeviceInfoHeader Header;
        internal uint Flags;
        internal uint OutputTechnology;
        internal ushort EdidManufactureId;
        internal ushort EdidProductCodeId;
        internal uint ConnectorInstance;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        internal string MonitorFriendlyDeviceName;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        internal string MonitorDevicePath;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int GetDisplayConfigBufferSizes(
        uint flags, out uint pathCount, out uint modeCount);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int QueryDisplayConfig(
        uint flags, ref uint pathCount, IntPtr paths, ref uint modeCount, IntPtr modes, IntPtr currentTopologyId);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int DisplayConfigGetDeviceInfo(ref SourceDeviceName info);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int DisplayConfigGetDeviceInfo(ref TargetDeviceName info);
}
