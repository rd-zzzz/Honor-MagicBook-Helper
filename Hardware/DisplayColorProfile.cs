using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace HonorMagicBookHelper;

internal enum PanelColorSource
{
    None,
    FactoryTable,
    FactoryIcc,
    EdidApproximate
}

/// <summary>
/// The colour profile Windows associates with the internal display, and the panel primaries
/// stored in the profile file.
///
/// The primaries come from the ICC that the OEM installs (<c>HonorNative.icc</c>): they are the
/// measurement of this panel, not a datasheet number, which is what makes an sRGB or P3
/// mapping possible at all. Without that file the colour-space choice is not offered, because
/// guessing the native gamut would produce a plausible-looking but wrong picture.
/// </summary>
internal static class DisplayColorProfile
{
    private static readonly (string Path, string Source) DirectoryInfo =
        ResolveDirectory(ReadColorDirectory(), Environment.SystemDirectory);
    private static string ColorDirectory => DirectoryInfo.Path;
    internal static string DirectorySource => DirectoryInfo.Source;

    internal static (string Path, string Source) ResolveDirectory(string? reported, string system)
    {
        if (!string.IsNullOrWhiteSpace(reported) && Path.IsPathFullyQualified(reported))
            return (reported, "GetColorDirectoryW");
        if (Path.IsPathFullyQualified(system))
            return (Path.Combine(system, "spool", "drivers", "color"), "SystemDirectory");
        return (@"C:\Windows\System32\spool\drivers\color", "legacy");
    }

    private static string? ReadColorDirectory()
    {
        try
        {
            uint bytes = 0;
            GetColorDirectoryW(null, null, ref bytes);
            if (bytes is < 2 or > 65536 || bytes % 2 != 0)
                return null;
            var buffer = new StringBuilder((int)bytes / 2);
            if (GetColorDirectoryW(null, buffer, ref bytes))
                return buffer.ToString();
            AppLog.Info($"GetColorDirectoryW failed: {Marshal.GetLastWin32Error()}");
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException)
        {
            AppLog.Error("Windows color directory lookup unavailable", error);
        }
        return null;
    }

    [DllImport("mscms.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool GetColorDirectoryW(string? machine, StringBuilder? buffer, ref uint size);

    private const string NativeProfile = "HonorNative.icc";

    // WCS_PROFILE_MANAGEMENT_SCOPE_CURRENT_USER = 1 (SYSTEM_WIDE = 0 requires elevation),
    // COLORPROFILE_TYPE_ICC = 0, CPST_STANDARD_DISPLAY_COLOR_MODE = 7 (not CPST_RGB_WORKING_SPACE = 5).
    private const uint CurrentUserScope = 1;
    private const uint IccType = 0;
    private const uint DisplaySubtype = 7;

    private const uint QueryOnlyActivePaths = 0x00000002;
    private const int ErrorInsufficientBuffer = 122;
    private const int MaxPaths = 64;
    private const int ModeInfoSize = 64;

    private static readonly Lock Gate = new();
    private static double[,]? _primaries;
    private static PanelColorSource _source = PanelColorSource.None;
    private static bool _primariesRead;
    private static long _retryPrimariesAt;

    internal static string NativeProfilePath => Path.Combine(ColorDirectory, NativeProfile);

    internal static string ColorDirectoryPath => ColorDirectory;

    /// <summary>True when either the factory ICC or validated internal-panel EDID primaries are available.</summary>
    internal static bool IsAvailable()
    {
        lock (Gate)
        {
            EnsurePrimariesLocked();
            return _primaries is not null;
        }
    }

    /// <summary>True only when the OEM <c>HonorNative.icc</c> measurement itself is readable.</summary>
    internal static bool HasNativeIccPrimaries()
    {
        lock (Gate)
        {
            EnsurePrimariesLocked();
            return _source == PanelColorSource.FactoryIcc;
        }
    }

    /// <summary>Source of the currently resolved panel primaries.</summary>
    internal static PanelColorSource CurrentSource()
    {
        lock (Gate)
        {
            EnsurePrimariesLocked();
            return _source;
        }
    }

    /// <summary>Linear RGB to XYZ of the panel, or null when neither ICC nor valid EDID primaries exist.</summary>
    internal static double[,]? Primaries()
    {
        lock (Gate)
        {
            EnsurePrimariesLocked();
            return _primaries;
        }
    }

    /// <summary>Clears the cached panel primaries so a newly restored profile or changed panel takes effect immediately.</summary>
    internal static void InvalidateCache()
    {
        lock (Gate)
        {
            _primaries = null;
            _source = PanelColorSource.None;
            _primariesRead = false;
            _retryPrimariesAt = 0;
        }
    }

    private static void EnsurePrimariesLocked()
    {
        if (_primariesRead || Environment.TickCount64 < _retryPrimariesAt)
            return;

        try
        {
            var iccPrimaries = ReadPrimaries(NativeProfilePath);
            if (iccPrimaries is not null)
            {
                _primaries = iccPrimaries;
                _source = PanelColorSource.FactoryIcc;
                _primariesRead = true;
                return;
            }

            // Fallback strictly to the active internal panel's validated EDID chromaticity
            // when HonorNative.icc is missing; never pick an external monitor.
            var edidPrimaries = TryReadInternalEdidPrimaries();
            if (edidPrimaries is not null)
            {
                _primaries = edidPrimaries;
                _source = PanelColorSource.EdidApproximate;
                _primariesRead = true;
                return;
            }

            _primaries = null;
            _source = PanelColorSource.None;
            // Missing EDID and a temporarily unavailable display path are indistinguishable.
            _retryPrimariesAt = Environment.TickCount64 + 5000;
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not read the panel primaries", exception);
        }
    }

    /// <summary>
    /// Extracts the registry subkey pair under <c>HKLM\SYSTEM\CurrentControlSet\Enum\DISPLAY</c>
    /// from a Win32 <c>DISPLAYCONFIG_TARGET_DEVICE_NAME.MonitorDevicePath</c>.
    /// </summary>
    internal static (string ModelId, string InstanceId)? ExtractDisplayRegistryKey(string? monitorDevicePath)
    {
        if (string.IsNullOrWhiteSpace(monitorDevicePath))
            return null;

        var trimmed = monitorDevicePath.Trim();
        const string prefix = @"\\?\DISPLAY#";
        if (!trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return null;

        var parts = trimmed[prefix.Length..].Split('#', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || string.IsNullOrWhiteSpace(parts[0]) || string.IsNullOrWhiteSpace(parts[1]))
            return null;

        return (parts[0], parts[1]);
    }

    /// <summary>
    /// Parses validated base-EDID chromaticities into a linear RGB-to-XYZ matrix normalized to the
    /// reported white point. Returns null on malformed headers, out-of-range coordinates,
    /// degenerate triangles, or non-invertible matrices.
    /// </summary>
    internal static double[,]? ParseEdidPrimaries(ReadOnlySpan<byte> edid)
    {
        if (edid.Length < 128)
            return null;
        if (edid[0] != 0x00 || edid[1] != 0xFF || edid[2] != 0xFF || edid[3] != 0xFF
            || edid[4] != 0xFF || edid[5] != 0xFF || edid[6] != 0xFF || edid[7] != 0x00)
            return null;

        var checksum = 0;
        foreach (var value in edid[..128])
            checksum += value;
        if ((checksum & 0xff) != 0)
            return null;

        var rgLow = edid[25];
        var bwLow = edid[26];
        var rx = ((edid[27] << 2) | ((rgLow >> 6) & 0x03)) / 1024.0;
        var ry = ((edid[28] << 2) | ((rgLow >> 4) & 0x03)) / 1024.0;
        var gx = ((edid[29] << 2) | ((rgLow >> 2) & 0x03)) / 1024.0;
        var gy = ((edid[30] << 2) | (rgLow & 0x03)) / 1024.0;
        var bx = ((edid[31] << 2) | ((bwLow >> 6) & 0x03)) / 1024.0;
        var by = ((edid[32] << 2) | ((bwLow >> 4) & 0x03)) / 1024.0;
        var wx = ((edid[33] << 2) | ((bwLow >> 2) & 0x03)) / 1024.0;
        var wy = ((edid[34] << 2) | (bwLow & 0x03)) / 1024.0;

        if (rx is <= 0 or >= 1 || ry is <= 0 or >= 1
            || gx is <= 0 or >= 1 || gy is <= 0 or >= 1
            || bx is <= 0 or >= 1 || by is <= 0 or >= 1
            || wx is < 0.2 or > 0.45 || wy is < 0.2 or > 0.45)
            return null;

        // Each independently rounded 10-bit coordinate can contribute half an LSB.
        const double maxSum = 1 + 1.0 / 1024;
        if (rx + ry > maxSum || gx + gy > maxSum || bx + by > maxSum)
            return null;

        var triangleArea = 0.5 * Math.Abs(rx * (gy - by) + gx * (by - ry) + bx * (ry - gy));
        if (triangleArea <= 0.02)
            return null;

        var matrix = BuildChromaticityMatrix((rx, ry), (gx, gy), (bx, by), (wx, wy), out var valid);
        return valid ? matrix : null;
    }

    internal static PanelColorSource ResolveSourcePriority(
        bool hasFactoryTable,
        bool hasFactoryIcc,
        bool hasValidEdid)
    {
        if (hasFactoryTable)
            return PanelColorSource.FactoryTable;
        if (hasFactoryIcc)
            return PanelColorSource.FactoryIcc;
        if (hasValidEdid)
            return PanelColorSource.EdidApproximate;
        return PanelColorSource.None;
    }

    /// <summary>The RGB-to-XYZ matrix of a set of primaries, normalised to the given white.</summary>
    internal static double[,] FromChromaticities(
        (double X, double Y) red, (double X, double Y) green, (double X, double Y) blue,
        (double X, double Y) white)
        => BuildChromaticityMatrix(red, green, blue, white, out _);

    private static double[,] BuildChromaticityMatrix(
        (double X, double Y) red, (double X, double Y) green, (double X, double Y) blue,
        (double X, double Y) white, out bool valid)
    {
        valid = false;
        var matrix = new[,]
        {
            { red.X / red.Y, green.X / green.Y, blue.X / blue.Y },
            { 1.0, 1.0, 1.0 },
            { (1 - red.X - red.Y) / red.Y, (1 - green.X - green.Y) / green.Y, (1 - blue.X - blue.Y) / blue.Y }
        };

        var inverted = Invert(matrix);
        if (inverted is null)
            return matrix;

        var whiteXyz = new[,]
        {
            { white.X / white.Y },
            { 1.0 },
            { (1 - white.X - white.Y) / white.Y }
        };

        var scale = Multiply(inverted, whiteXyz);
        if (scale[0, 0] <= 0 || scale[1, 0] <= 0 || scale[2, 0] <= 0
            || !double.IsFinite(scale[0, 0]) || !double.IsFinite(scale[1, 0]) || !double.IsFinite(scale[2, 0]))
            return matrix;

        for (var column = 0; column < 3; column++)
        for (var row = 0; row < 3; row++)
            matrix[row, column] *= scale[column, 0];

        valid = true;
        return matrix;
    }

    private static double[,]? TryReadInternalEdidPrimaries()
    {
        try
        {
            var internalPath = DisplayTopology.FindInternalPath();
            if (ExtractDisplayRegistryKey(internalPath?.MonitorDevicePath) is not { } keyParts)
                return null;

            var regPath = $@"SYSTEM\CurrentControlSet\Enum\DISPLAY\{keyParts.ModelId}\{keyParts.InstanceId}\Device Parameters";
            using var parameters = Registry.LocalMachine.OpenSubKey(regPath);
            return parameters?.GetValue("EDID") is byte[] edid
                ? ParseEdidPrimaries(edid)
                : null;
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not read internal panel EDID primaries", exception);
            return null;
        }
    }

    /// <summary>
    /// rXYZ / gXYZ / bXYZ out of a matrix/TRC profile. ICC is big-endian throughout: the tag
    /// count, the tag table and the s15Fixed16 numbers.
    /// </summary>
    internal static double[,]? ReadPrimaries(string path) =>
        File.Exists(path) ? ReadPrimaries(File.ReadAllBytes(path)) : null;

    /// <summary>Parses rXYZ / gXYZ / bXYZ (and optional chad) from an in-memory ICC profile.</summary>
    internal static double[,]? ReadPrimaries(byte[] bytes)
    {
        if (bytes.Length < 132)
            return null;

        var count = ReadUInt32(bytes, 128);
        if (count is 0 or > 64)
            return null;

        double[]? red = null, green = null, blue = null;
        double[,]? chad = null;
        for (var index = 0; index < count; index++)
        {
            var entry = 132 + index * 12;
            if (entry + 12 > bytes.Length)
                break;

            var signature = Encoding.ASCII.GetString(bytes, entry, 4);
            var offset = ReadUInt32(bytes, entry + 4);
            if (offset > int.MaxValue || (ulong)offset + 20 > (ulong)bytes.Length)
                continue;

            if (signature == "chad")
            {
                chad = ReadChad(bytes, (int)offset);
                continue;
            }

            if (Encoding.ASCII.GetString(bytes, (int)offset, 4) != "XYZ ")
                continue;

            var value = new[]
            {
                ReadFixed16(bytes, (int)offset + 8),
                ReadFixed16(bytes, (int)offset + 12),
                ReadFixed16(bytes, (int)offset + 16)
            };

            switch (signature)
            {
                case "rXYZ": red = value; break;
                case "gXYZ": green = value; break;
                case "bXYZ": blue = value; break;
            }
        }

        if (red is null || green is null || blue is null)
            return null;

        var adapted = new[,]
        {
            { red[0], green[0], blue[0] },
            { red[1], green[1], blue[1] },
            { red[2], green[2], blue[2] }
        };

        // ICC stores the colorants adapted to the D50 profile connection space and keeps the
        // adaptation in `chad`. Using them as they are makes white map to D50 and every
        // mapping tints the picture; the display matrix is one chad^-1 away.
        var inverted = chad is null ? null : Invert(chad);
        return inverted is null ? adapted : Multiply(inverted, adapted);
    }

    internal static double[,]? ReadChad(byte[] bytes, int offset)
    {
        if (offset < 0 || offset + 44 > bytes.Length)
            return null;
        if (Encoding.ASCII.GetString(bytes, offset, 4) != "sf32")
            return null;

        var matrix = new double[3, 3];
        for (var index = 0; index < 9; index++)
            matrix[index / 3, index % 3] = ReadFixed16(bytes, offset + 8 + index * 4);
        return matrix;
    }

    internal static double[,] Multiply(double[,] left, double[,] right)
    {
        var rows = left.GetLength(0);
        var columns = right.GetLength(1);
        var depth = left.GetLength(1);
        var result = new double[rows, columns];
        for (var row = 0; row < rows; row++)
        for (var column = 0; column < columns; column++)
        {
            var sum = 0.0;
            for (var inner = 0; inner < depth; inner++)
                sum += left[row, inner] * right[inner, column];
            result[row, column] = sum;
        }

        return result;
    }

    internal static double[,]? Invert(double[,] source)
    {
        var matrix = (double[,])source.Clone();
        var inverse = new double[3, 3];
        for (var index = 0; index < 3; index++)
            inverse[index, index] = 1;

        for (var column = 0; column < 3; column++)
        {
            var pivot = column;
            for (var row = column + 1; row < 3; row++)
            {
                if (Math.Abs(matrix[row, column]) > Math.Abs(matrix[pivot, column]))
                    pivot = row;
            }

            if (Math.Abs(matrix[pivot, column]) < 1e-12)
                return null;

            if (pivot != column)
            {
                for (var index = 0; index < 3; index++)
                {
                    (matrix[column, index], matrix[pivot, index]) = (matrix[pivot, index], matrix[column, index]);
                    (inverse[column, index], inverse[pivot, index]) = (inverse[pivot, index], inverse[column, index]);
                }
            }

            var divisor = matrix[column, column];
            for (var index = 0; index < 3; index++)
            {
                matrix[column, index] /= divisor;
                inverse[column, index] /= divisor;
            }

            for (var row = 0; row < 3; row++)
            {
                if (row == column)
                    continue;

                var factor = matrix[row, column];
                if (factor == 0)
                    continue;

                for (var index = 0; index < 3; index++)
                {
                    matrix[row, index] -= factor * matrix[column, index];
                    inverse[row, index] -= factor * inverse[column, index];
                }
            }
        }

        return inverse;
    }

    /// <summary>The profile currently associated with the internal display, or null.</summary>
    internal static string? GetAssociated()
    {
        if (!TryGetIdentity(out var adapter, out var source))
            return null;

        var result = ColorProfileGetDisplayDefault(CurrentUserScope, adapter, source, IccType, DisplaySubtype, out var name);
        if (result < 0 || name == IntPtr.Zero)
            return null;

        try
        {
            return Marshal.PtrToStringUni(name);
        }
        finally
        {
            LocalFree(name);
        }
    }

    internal static bool IsProfileInstalled(string profileName) =>
        File.Exists(Path.Combine(ColorDirectory, profileName));

    internal static bool TryAssociate(string profileName)
    {        if (!File.Exists(Path.Combine(ColorDirectory, profileName)))
            return false;
        if (!TryGetIdentity(out var adapter, out var source))
            return false;

        var result = ColorProfileSetDisplayDefaultAssociation(
            CurrentUserScope, profileName, IccType, DisplaySubtype, adapter, source);
        if (result < 0)
            return false;

        // Readback: the association is what colour-managed applications will act on, and a
        // silently ignored call would leave them reading a profile the screen no longer matches.
        return string.Equals(GetAssociated(), profileName, StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryGetIdentity(out Luid adapter, out uint source)
    {
        adapter = default;
        source = 0;

        for (var attempt = 0; attempt < 3; attempt++)
        {
            if (GetDisplayConfigBufferSizes(QueryOnlyActivePaths, out var pathCount, out var modeCount) != 0
                || pathCount is 0 or > MaxPaths)
                return false;

            var pathSize = Marshal.SizeOf<PathInfo>();
            var paths = Marshal.AllocHGlobal((int)pathCount * pathSize);
            var modes = Marshal.AllocHGlobal((int)modeCount * ModeInfoSize);
            try
            {
                // Both buffers are needed: passing a null mode buffer with a non-zero count
                // fails with ERROR_INSUFFICIENT_BUFFER even though only the paths are read.
                var result = QueryDisplayConfig(
                    QueryOnlyActivePaths, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
                if (result == ErrorInsufficientBuffer)
                    continue;
                if (result != 0)
                    return false;

                for (var index = 0; index < pathCount; index++)
                {
                    var path = Marshal.PtrToStructure<PathInfo>(IntPtr.Add(paths, index * pathSize));
                    if (path.TargetInfo.TargetAvailable == 0)
                        continue;

                    if (IsInternalOutput(path.TargetInfo.OutputTechnology))
                    {
                        adapter = path.SourceInfo.AdapterId;
                        source = path.SourceInfo.Id;
                        return true;
                    }
                }

                return false;
            }
            finally
            {
                Marshal.FreeHGlobal(paths);
                Marshal.FreeHGlobal(modes);
            }
        }

        return false;
    }

    private static bool IsInternalOutput(uint technology) => technology is
        0x80000000 // DISPLAYCONFIG_OUTPUT_TECHNOLOGY_INTERNAL
        or 11      // DISPLAYCONFIG_OUTPUT_TECHNOLOGY_DISPLAYPORT_EMBEDDED
        or 13      // DISPLAYCONFIG_OUTPUT_TECHNOLOGY_UDI_EMBEDDED
        or 6;      // DISPLAYCONFIG_OUTPUT_TECHNOLOGY_LVDS

    private static uint ReadUInt32(byte[] bytes, int offset) =>
        (uint)(bytes[offset] << 24 | bytes[offset + 1] << 16 | bytes[offset + 2] << 8 | bytes[offset + 3]);

    private static double ReadFixed16(byte[] bytes, int offset) => (int)ReadUInt32(bytes, offset) / 65536.0;

    [StructLayout(LayoutKind.Sequential)]
    private struct Luid
    {
        public uint Low;
        public int High;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SourceInfo
    {
        public Luid AdapterId;
        public uint Id;
        public uint ModeInfoIdx;
        public uint StatusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TargetInfo
    {
        public Luid AdapterId;
        public uint Id;
        public uint ModeInfoIdx;
        public uint OutputTechnology;
        public uint Rotation;
        public uint Scaling;
        public uint RefreshNumerator;
        public uint RefreshDenominator;
        public uint ScanLineOrdering;
        public int TargetAvailable;
        public uint StatusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PathInfo
    {
        public SourceInfo SourceInfo;
        public TargetInfo TargetInfo;
        public uint Flags;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int GetDisplayConfigBufferSizes(uint flags, out uint pathCount, out uint modeCount);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int QueryDisplayConfig(
        uint flags, ref uint pathCount, IntPtr paths, ref uint modeCount, IntPtr modes, IntPtr topologyId);

    [DllImport("mscms.dll", CharSet = CharSet.Unicode)]
    private static extern int ColorProfileGetDisplayDefault(
        uint scope, Luid adapter, uint source, uint type, uint subtype, out IntPtr name);

    [DllImport("mscms.dll", CharSet = CharSet.Unicode)]
    private static extern int ColorProfileSetDisplayDefaultAssociation(
        uint scope, string profile, uint type, uint subtype, Luid adapter, uint source);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr pointer);
}
