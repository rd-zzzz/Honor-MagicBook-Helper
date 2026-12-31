using System.Runtime.InteropServices;

namespace HonorMagicBookHelper;

/// <summary>
/// Whether Windows is composing the screen in an advanced colour mode (HDR, or the automatic
/// colour management introduced in Windows 11 22H2).
///
/// In both modes the composition engine owns the colour pipeline and the legacy gamma ramp is
/// ignored, so an eye-care curve written then has no visible effect. PC Manager shows the same
/// warning for its own controls ("Some functions are unavailable in HDR or ACM mode"), and the
/// cause is the same.
///
/// Any failure of the query answers "not enabled": the caller still writes the curve and
/// verifies it by reading it back, and that readback stays the authoritative answer.
/// </summary>
internal static class AdvancedColor
{
    private const uint QueryOnlyActivePaths = 0x00000002;
    private const int ErrorInsufficientBuffer = 122;
    private const uint GetAdvancedColorInfo = 9;
    private const uint AdvancedColorEnabledFlag = 0x0002;
    private const int MaxPaths = 64;
    private const int ModeInfoSize = 64;

    internal static bool IsEnabled()
        => TryIsEnabled(out var enabled, out _) && enabled;

    internal static bool TryIsEnabled(out bool enabled, out string? error)
    {
        enabled = false;
        error = null;
        try
        {
            if (!DisplayTopology.TryQueryActivePaths(out var activePaths, out var topologyError))
            {
                error = topologyError ?? "Display topology query failed";
                return false;
            }

            foreach (var internalPath in activePaths)
            {
                if (!internalPath.IsInternal)
                    continue;

                var info = new AdvancedColorInfo
                {
                    Header = new DeviceInfoHeader
                    {
                        Type = GetAdvancedColorInfo,
                        Size = (uint)Marshal.SizeOf<AdvancedColorInfo>(),
                        AdapterId = new Luid { Low = internalPath.AdapterId.Low, High = internalPath.AdapterId.High },
                        Id = internalPath.TargetId
                    }
                };
                var result = DisplayConfigGetDeviceInfo(ref info);
                if (result != 0)
                {
                    error = $"DisplayConfigGetDeviceInfo failed (code {result})";
                    return false;
                }

                enabled = (info.Value & AdvancedColorEnabledFlag) != 0;
                return true;
            }

            return TryQueryAnyEnabled(out enabled, out error);
        }
        catch (Exception exception)
        {
            AppLog.Error("Advanced colour query failed", exception);
            error = exception.Message;
            return false;
        }
    }

    private static bool TryQueryAnyEnabled(out bool enabled, out string? error)
    {
        enabled = false;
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

            var size = Marshal.SizeOf<PathInfo>();
            var paths = Marshal.AllocHGlobal(checked((int)pathCount * size));
            // QueryDisplayConfig requires a mode buffer whenever modeCount is non-zero; passing
            // IntPtr.Zero fails with ERROR_INSUFFICIENT_BUFFER even though only paths are read.
            var modes = modeCount > 0 ? Marshal.AllocHGlobal(checked((int)modeCount * ModeInfoSize)) : IntPtr.Zero;
            try
            {
                var result = QueryDisplayConfig(QueryOnlyActivePaths, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
                if (result == ErrorInsufficientBuffer)
                    continue;
                if (result != 0)
                {
                    error = $"QueryDisplayConfig failed (code {result})";
                    return false;
                }
                if (pathCount > MaxPaths)
                {
                    error = $"QueryDisplayConfig returned invalid path count {pathCount}";
                    return false;
                }

                var queried = 0;
                var succeeded = 0;
                var lastFailure = 0;
                for (var index = 0; index < pathCount; index++)
                {
                    var path = Marshal.PtrToStructure<PathInfo>(IntPtr.Add(paths, index * size));
                    if (path.TargetInfo.TargetAvailable == 0 || !DisplayTopology.IsInternalOutput(path.TargetInfo.OutputTechnology))
                        continue;

                    queried++;
                    var info = new AdvancedColorInfo
                    {
                        Header = new DeviceInfoHeader
                        {
                            Type = GetAdvancedColorInfo,
                            Size = (uint)Marshal.SizeOf<AdvancedColorInfo>(),
                            AdapterId = path.TargetInfo.AdapterId,
                            Id = path.TargetInfo.Id
                        }
                    };

                    var infoResult = DisplayConfigGetDeviceInfo(ref info);
                    if (infoResult == 0)
                    {
                        succeeded++;
                        if ((info.Value & AdvancedColorEnabledFlag) != 0)
                        {
                            enabled = true;
                            return true;
                        }
                    }
                    else
                    {
                        lastFailure = infoResult;
                    }
                }

                if (queried > 0 && succeeded == 0)
                {
                    error = $"DisplayConfigGetDeviceInfo failed (code {lastFailure})";
                    return false;
                }

                return true;
            }
            finally
            {
                Marshal.FreeHGlobal(paths);
                if (modes != IntPtr.Zero)
                    Marshal.FreeHGlobal(modes);
            }
        }

        error = "QueryDisplayConfig retry limit exceeded (ERROR_INSUFFICIENT_BUFFER)";
        return false;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Luid
    {
        internal uint Low;
        internal int High;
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

    [StructLayout(LayoutKind.Sequential)]
    private struct AdvancedColorInfo
    {
        internal DeviceInfoHeader Header;
        internal uint Value;
        internal uint ColorEncoding;
        internal uint BitsPerColorChannel;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int GetDisplayConfigBufferSizes(
        uint flags, out uint pathCount, out uint modeCount);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int QueryDisplayConfig(
        uint flags, ref uint pathCount, IntPtr paths, ref uint modeCount, IntPtr modes, IntPtr currentTopologyId);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int DisplayConfigGetDeviceInfo(ref AdvancedColorInfo info);
}
