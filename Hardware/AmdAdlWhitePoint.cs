using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace HonorMagicBookHelper;

internal enum AmdAdlOutcome
{
    Applied,
    Unavailable,
    NoDisplay,
    HdrActive,
    Failed
}

internal readonly record struct AmdAdlResult(AmdAdlOutcome Outcome, int Displays);

/// <summary>
/// Controls display white point on AMD GPUs via <c>atiadlxx.dll</c> / <c>atiadlxy.dll</c>
/// (<c>ADL_Display_Gamut_Caps</c>, <c>ADL_Display_Gamut_Get</c>, <c>ADL_Display_Gamut_Set</c>),
/// matching HONOR PC Manager's <c>BasicDisplayAdapter.dll</c> (<c>0x18005F5F0</c> /
/// <c>0x18005DF60</c> / <c>0x18005DB50</c>).
///
/// AMD drivers adjust eye-care warmth via the CIE 1931 custom white point in
/// <c>ADLGamutData</c> (44 bytes), not via Intel's 17^3 3D LUT. This backend is kept strictly
/// separate from <see cref="PixelTransformation"/> and runs in user mode. Pending live
/// verification on AMD Ryzen MagicBook hardware.
/// </summary>
internal static class AmdAdlWhitePoint
{
    private const int AdlOk = 0;
    private const int AdapterInfoSize = 0x624;
    private const int AdapterIndexOffset = 0x04;
    private const int AdapterNameOffset = 0x118;
    private const int AdapterPnpStringOffset = 0x520;
    private const int DisplayInfoSize = 0x228;
    internal const int DisplayLogicalIndexOffset = 0x00;
    // ADLDisplayID layout: +0x00 logicalIndex, +0x04 physicalIndex, +0x08 logicalAdapterIndex, +0x0C physicalAdapterIndex.
    // Verified against BasicDisplayAdapter.dll!sub_18005DF60 (0x18005E0B6: cmp esi, dword ptr [rdi + r9 + 8]).
    internal const int DisplayLogicalAdapterIndexOffset = 0x08;
    internal const int DisplayInfoValueOffset = 0x224;
    private const int DisplayNameOffset = 0x14;
    private const int DisplayManufacturerOffset = 0x114;
    private const int DisplayConnectorOffset = 0x21C;
    private const int FixedStringLength = 256;
    private const int DisplayInfoMappedFlag = 0x02;

    // Official AMD ADL SDK ADLGamutReference bitmask: bit 0 cleared (0) = destination gamut,
    // ADL_GAMUT_REFERENCE_SOURCE (1 << 0 = 1) = source gamut.
    internal const int GamutRefDestination = 0;
    internal const int GamutRefSource = 1;
    internal const int GamutSpaceCustomBit = 0x08;
    internal const int WhitePointCustomBit = 0x10;
    internal const int GamutFeatureWhitePoint = 1;
    internal const int GamutSpaceCustom = 8;
    internal const int WhitePointReadbackTolerance = 2;

    private const long TransientProbeRetryMilliseconds = 30_000;
    private const int SavedGamutLength = 44;
    private const int MaxBackupEntries = 16;
    private const int MaxIdentityBytes = 512;
    private static readonly byte[] BackupMagic = "ADLWP001"u8.ToArray();
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    private static readonly Lock Gate = new();
    private static readonly AdlMemoryAlloc AllocCallback = size => Marshal.AllocHGlobal(size);
    private static readonly Dictionary<(int AdapterIndex, int DisplayIndex), SavedDisplay> SavedOriginals = new();

    private static bool _persistedLoaded;
    private static bool _probedPermanently;
    private static long _lastTransientProbeTick;
    private static bool _available;

    private static string BackupPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HonorMagicBookHelper",
        "amd-adl-whitepoint.bin");

    internal enum OpenFailure
    {
        None,
        LibraryAbsent,
        ExportsMissing,
        InitializationFailed
    }

    internal enum ProbeStatus
    {
        Available,
        NoCapableDisplay,
        PermanentUnavailable,
        TransientFailure
    }

    internal enum BackupMatchKind
    {
        Matched,
        Stale,
        Unknown
    }

    internal readonly record struct SavedDisplay(
        int AdapterIndex,
        int DisplayIndex,
        string Identity,
        AdlGamutData Original);

    internal readonly record struct DisplayRef(int AdapterIndex, int DisplayIndex, string Identity);

    internal readonly record struct BackupMatch(SavedDisplay Saved, DisplayRef Current, BackupMatchKind Kind);

    internal sealed class EnumeratedDisplay(int adapterIndex, int displayIndex, string identity, bool capable)
    {
        internal int AdapterIndex { get; } = adapterIndex;
        internal int DisplayIndex { get; } = displayIndex;
        internal string Identity { get; } = identity;
        internal bool Capable { get; } = capable;
    }

    internal sealed class Enumeration
    {
        internal List<EnumeratedDisplay> Displays { get; } = [];
        internal List<EnumeratedDisplay> CapableDisplays { get; } = [];
        internal int MappedCount { get; set; }
        internal bool Complete { get; set; }
        internal bool CapabilityKnown { get; set; } = true;
        internal string Detail { get; set; } = string.Empty;
    }

    internal sealed class CapsAccumulator
    {
        internal string? FirstObserved { get; private set; }
        internal string? FirstCapable { get; private set; }
        internal string? Summary => FirstCapable ?? FirstObserved;

        internal void Record(AdlGamutInfo caps)
        {
            var text = $"space=0x{caps.SupportedGamutSpace:X}, wp=0x{caps.SupportedWhitePoint:X}";
            FirstObserved ??= text;
            if (SupportsCustomWhitePoint(caps.SupportedGamutSpace, caps.SupportedWhitePoint))
                FirstCapable ??= text;
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr AdlMemoryAlloc(int size);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int AdlMainControlCreate(AdlMemoryAlloc callback, int enumConnectedAdapters);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int AdlMainControlDestroy();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int AdlAdapterNumberOfAdaptersGet(out int numAdapters);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int AdlAdapterAdapterInfoGet(byte[] info, int inputSize);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int AdlDisplayDisplayInfoGet(int adapterIndex, out int numDisplays, out IntPtr displayInfoList, int forceDetect);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int AdlDisplayGamutCaps(int adapterIndex, int displayIndex, int gamutRef, out AdlGamutInfo cap);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int AdlDisplayGamutGet(int adapterIndex, int displayIndex, int gamutRef, out AdlGamutData data);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int AdlDisplayGamutSet(int adapterIndex, int displayIndex, int gamutRef, ref AdlGamutData data);

    [StructLayout(LayoutKind.Sequential)]
    internal struct AdlGamutInfo
    {
        public int SupportedGamutSpace;
        public int SupportedWhitePoint;
    }

    // 44 bytes (0x2C): matches AMD ADL SDK ADLGamutData.
    [StructLayout(LayoutKind.Sequential)]
    internal struct AdlGamutData
    {
        public int Feature;
        public int PredefinedGamut;
        public int PredefinedWhitePoint;
        public int WhitePointX;
        public int WhitePointY;
        public int RedX;
        public int RedY;
        public int GreenX;
        public int GreenY;
        public int BlueX;
        public int BlueY;
    }

    /// <summary>
    /// Converts RGB gains into CIE 1931 white-point chromaticity scaled by 10,000, matching
    /// <c>BasicDisplayAdapter.dll!sub_18005DB50</c> (D65 weights: 0.95047, 1.0, 1.08883).
    /// </summary>
    internal static (int X, int Y) ComputeWhitePoint10000(double red, double green, double blue)
    {
        var x = red * 0.95047;
        var y = green;
        var z = blue * 1.08883;
        var sum = x + y + z;
        if (!double.IsFinite(sum) || sum <= 0.0)
            return (3127, 3290);

        return ((int)(x / sum * 10000.0), (int)(y / sum * 10000.0));
    }

    internal static bool SupportsCustomWhitePoint(int supportedGamutSpace, int supportedWhitePoint)
        => (supportedGamutSpace & GamutSpaceCustomBit) != 0
            && (supportedWhitePoint & WhitePointCustomBit) != 0;

    internal static AdlGamutData BuildWhitePointGamutData(int whitePointX, int whitePointY) => new()
    {
        Feature = GamutFeatureWhitePoint,
        PredefinedGamut = GamutSpaceCustom,
        PredefinedWhitePoint = 0,
        WhitePointX = whitePointX,
        WhitePointY = whitePointY
    };

    internal static bool MatchesWhitePoint(
        in AdlGamutData expected,
        in AdlGamutData actual,
        int tolerance = WhitePointReadbackTolerance)
        => actual.Feature == expected.Feature
            && actual.PredefinedGamut == expected.PredefinedGamut
            && Math.Abs((long)actual.WhitePointX - expected.WhitePointX) <= tolerance
            && Math.Abs((long)actual.WhitePointY - expected.WhitePointY) <= tolerance;

    internal static bool IsPermanentOpenFailure(OpenFailure failure)
        => failure is OpenFailure.LibraryAbsent or OpenFailure.ExportsMissing;

    internal static string ReadFixedAnsiString(ReadOnlySpan<byte> buffer, int offset, int length)
    {
        if (offset < 0 || length <= 0 || offset >= buffer.Length)
            return string.Empty;

        var slice = buffer.Slice(offset, Math.Min(length, buffer.Length - offset));
        var terminator = slice.IndexOf((byte)0);
        if (terminator >= 0)
            slice = slice[..terminator];

        var builder = new StringBuilder(slice.Length);
        foreach (var value in slice)
        {
            if (value is >= 0x20 and <= 0x7E)
                builder.Append((char)value);
        }

        return builder.ToString().Trim();
    }

    internal static string BuildDisplayIdentity(string adapterKey, string displayName, string manufacturer, int connector)
    {
        var name = displayName.Trim();
        var maker = manufacturer.Trim();
        if (name.Length == 0 && maker.Length == 0)
            return string.Empty;

        return $"{adapterKey.Trim()}|{name}|{maker}|c{connector.ToString(CultureInfo.InvariantCulture)}";
    }

    internal static bool IsAvailable()
    {
        lock (Gate)
        {
            if (_probedPermanently)
                return _available;

            if (_lastTransientProbeTick != 0
                && Environment.TickCount64 - _lastTransientProbeTick < TransientProbeRetryMilliseconds)
                return false;

            ProbeLocked();
            return _available;
        }
    }

    internal static (bool Available, string Summary) ProbeDiagnostics()
    {
        lock (Gate)
        {
            // Self-test diagnostics must not change the cached availability or retry schedule:
            // a transient failure here would demote a confirmed session on the next sync.
            var (status, summary) = ProbeFresh();
            return (status == ProbeStatus.Available, summary);
        }
    }

    internal static AmdAdlResult Apply(EyeCareTemperature temperature)
    {
        if (AdvancedColor.IsEnabled())
            return new AmdAdlResult(AmdAdlOutcome.HdrActive, 0);

        var (r, g, b) = EyeCareController.Gains(temperature);
        var (wpX, wpY) = ComputeWhitePoint10000(r, g, b);
        var target = BuildWhitePointGamutData(wpX, wpY);

        lock (Gate)
        {
            if (!EnsureBackupLoadedLocked())
                return new AmdAdlResult(AmdAdlOutcome.Failed, 0);
            if (!TryOpenSession(out var session, out _, out var openError))
            {
                AppLog.Error($"AMD ADL white-point apply unavailable: {openError}");
                return new AmdAdlResult(AmdAdlOutcome.Failed, 0);
            }

            try
            {
                var enumeration = EnumerateDisplays(session);
                if (enumeration.CapableDisplays.Count == 0)
                {
                    var outcome = enumeration.Complete && enumeration.MappedCount > 0 && enumeration.CapabilityKnown
                        ? AmdAdlOutcome.Unavailable
                        : AmdAdlOutcome.NoDisplay;
                    return new AmdAdlResult(outcome, 0);
                }

                // Put back only leftover backups that do not belong to a display we are about
                // to update, so changing temperature reuses the original backup without flashing
                // the panel or risking a tinted GamutGet replacing the true original.
                var currentDisplayKeys = enumeration.Displays
                    .Select(display => (display.AdapterIndex, display.DisplayIndex))
                    .ToHashSet();
                var leftoverRestoreFailed = false;
                if (SavedOriginals.Count > 0)
                {
                    var keepKeys = SelectSavedKeysToKeepForApply(SavedOriginals, enumeration.CapableDisplays, currentDisplayKeys);
                    if (!RestorePendingWithSessionLocked(session, enumeration, keepKeys))
                    {
                        leftoverRestoreFailed = true;
                        AppLog.Error("One or more pending AMD ADL white-point backups could not be restored before apply");
                    }
                }

                var applied = 0;
                foreach (var display in enumeration.CapableDisplays)
                {
                    if (!EnsureOriginalBackupLocked(session, display, currentDisplayKeys))
                        continue;

                    var data = target;
                    var setStatus = session.GamutSet(display.AdapterIndex, display.DisplayIndex, GamutRefSource, ref data);
                    if (setStatus != AdlOk)
                    {
                        AppLog.Error(
                            $"AMD ADL GamutSet failed for adapter={display.AdapterIndex}, display={display.DisplayIndex} (status {setStatus})");
                        continue;
                    }

                    if (!VerifyAppliedReadback(session, display, target, out var readbackStatus, out var readback))
                    {
                        AppLog.Error(
                            $"AMD ADL GamutSet readback mismatch for adapter={display.AdapterIndex}, display={display.DisplayIndex} "
                            + $"(status {readbackStatus}, feature={readback.Feature}, gamut={readback.PredefinedGamut}, "
                            + $"wp=({readback.WhitePointX},{readback.WhitePointY}))");
                        // A driver may accept the call but leave the display already changed;
                        // put the saved original back so the display is never left tinted untracked.
                        if (TryRestoreDisplayLocked(session, display))
                            _ = PersistBackupLocked();
                        continue;
                    }

                    applied++;
                }

                if (!leftoverRestoreFailed && applied == enumeration.CapableDisplays.Count)
                    return new AmdAdlResult(AmdAdlOutcome.Applied, applied);
                AppLog.Error($"AMD white point verified on {applied} of {enumeration.CapableDisplays.Count} displays"
                    + (leftoverRestoreFailed ? "; a previous white-point backup is still pending" : string.Empty));
                return new AmdAdlResult(AmdAdlOutcome.Failed, applied);
            }
            catch (Exception exception)
            {
                AppLog.Error("AMD ADL white-point apply failed", exception);
                return new AmdAdlResult(AmdAdlOutcome.Failed, 0);
            }
            finally
            {
                session.Dispose();
            }
        }
    }

    internal static bool Restore()
    {
        lock (Gate)
        {
            if (!EnsureBackupLoadedLocked())
                return false;
            if (SavedOriginals.Count == 0)
                return true;

            if (!TryOpenSession(out var session, out _, out var openError))
            {
                AppLog.Error($"AMD ADL white-point restore unavailable: {openError}");
                return false;
            }

            try
            {
                var enumeration = EnumerateDisplays(session);
                return RestorePendingWithSessionLocked(session, enumeration);
            }
            catch (Exception exception)
            {
                AppLog.Error("AMD ADL white-point restore failed", exception);
                return false;
            }
            finally
            {
                session.Dispose();
            }
        }
    }

    internal static bool HasPendingOriginals
    {
        get
        {
            lock (Gate)
            {
                return !EnsureBackupLoadedLocked() || SavedOriginals.Count > 0;
            }
        }
    }

    internal static List<BackupMatch> MatchBackupDisplays(
        IReadOnlyList<SavedDisplay> saved,
        IReadOnlyList<DisplayRef> current,
        bool enumerationComplete)
    {
        var matches = new BackupMatch[saved.Count];
        var used = new bool[current.Count];
        var resolved = new bool[saved.Count];

        // Same indices are the strongest hint when identity is missing or unchanged.
        for (var s = 0; s < saved.Count; s++)
        {
            var entry = saved[s];
            for (var c = 0; c < current.Count; c++)
            {
                if (used[c]
                    || current[c].AdapterIndex != entry.AdapterIndex
                    || current[c].DisplayIndex != entry.DisplayIndex)
                    continue;
                if (!IdentityCompatible(entry.Identity, current[c].Identity))
                    continue;
                matches[s] = new BackupMatch(entry, current[c], BackupMatchKind.Matched);
                used[c] = true;
                resolved[s] = true;
                break;
            }
        }

        // Displays can be renumbered across reboot or topology changes; match by identity.
        for (var s = 0; s < saved.Count; s++)
        {
            if (resolved[s])
                continue;
            var entry = saved[s];
            if (entry.Identity.Length == 0)
                continue;
            for (var c = 0; c < current.Count; c++)
            {
                if (used[c]
                    || current[c].Identity.Length == 0
                    || !string.Equals(entry.Identity, current[c].Identity, StringComparison.Ordinal))
                    continue;
                matches[s] = new BackupMatch(entry, current[c], BackupMatchKind.Matched);
                used[c] = true;
                resolved[s] = true;
                break;
            }
        }

        var identitiesReliable = current.Count > 0
            && current.All(display => display.Identity.Length > 0);
        for (var s = 0; s < saved.Count; s++)
        {
            if (resolved[s])
                continue;
            var entry = saved[s];
            // Missing saved identities are only pruned when every current display identity is
            // reliable; otherwise the same panel may have reappeared without a readable name.
            var stale = enumerationComplete
                && current.Count > 0
                && identitiesReliable;
            matches[s] = new BackupMatch(
                entry,
                new DisplayRef(0, 0, string.Empty),
                stale ? BackupMatchKind.Stale : BackupMatchKind.Unknown);
        }

        return matches.ToList();
    }

    internal static byte[] SerializeBackup(IReadOnlyList<SavedDisplay> entries)
    {
        if (entries.Count > MaxBackupEntries)
            throw new InvalidOperationException($"Too many AMD ADL white-point backup entries ({entries.Count}).");

        var encodedIdentities = new byte[entries.Count][];
        var size = BackupMagic.Length + sizeof(int);
        for (var i = 0; i < entries.Count; i++)
        {
            var identityBytes = Encoding.UTF8.GetBytes(entries[i].Identity ?? string.Empty);
            if (identityBytes.Length > MaxIdentityBytes)
                throw new InvalidOperationException("AMD ADL display identity is too long.");
            encodedIdentities[i] = identityBytes;
            size += (sizeof(int) * 3) + identityBytes.Length + SavedGamutLength;
        }

        var buffer = new byte[size];
        var span = buffer.AsSpan();
        BackupMagic.CopyTo(span);
        var offset = BackupMagic.Length;
        BinaryPrimitives.WriteInt32LittleEndian(span[offset..], entries.Count);
        offset += sizeof(int);

        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            BinaryPrimitives.WriteInt32LittleEndian(span[offset..], entry.AdapterIndex);
            offset += sizeof(int);
            BinaryPrimitives.WriteInt32LittleEndian(span[offset..], entry.DisplayIndex);
            offset += sizeof(int);
            var identityBytes = encodedIdentities[i];
            BinaryPrimitives.WriteInt32LittleEndian(span[offset..], identityBytes.Length);
            offset += sizeof(int);
            identityBytes.CopyTo(span[offset..]);
            offset += identityBytes.Length;
            WriteGamut(span.Slice(offset, SavedGamutLength), entry.Original);
            offset += SavedGamutLength;
        }

        return buffer;
    }

    internal static bool TryDeserializeBackup(ReadOnlySpan<byte> bytes, out List<SavedDisplay> entries)
    {
        entries = [];
        var headerSize = BackupMagic.Length + sizeof(int);
        if (bytes.Length < headerSize)
            return false;
        if (!bytes[..BackupMagic.Length].SequenceEqual(BackupMagic))
            return false;

        var count = BinaryPrimitives.ReadInt32LittleEndian(bytes[BackupMagic.Length..]);
        if (count is < 0 or > MaxBackupEntries)
            return false;

        var offset = headerSize;
        var keys = new HashSet<(int AdapterIndex, int DisplayIndex)>();
        for (var i = 0; i < count; i++)
        {
            if (bytes.Length - offset < sizeof(int) * 3)
                return false;
            var adapterIndex = BinaryPrimitives.ReadInt32LittleEndian(bytes[offset..]);
            offset += sizeof(int);
            var displayIndex = BinaryPrimitives.ReadInt32LittleEndian(bytes[offset..]);
            offset += sizeof(int);
            var identityLength = BinaryPrimitives.ReadInt32LittleEndian(bytes[offset..]);
            offset += sizeof(int);
            if (identityLength is < 0 or > MaxIdentityBytes)
                return false;
            if (bytes.Length - offset < identityLength + SavedGamutLength)
                return false;

            string identity;
            try
            {
                identity = StrictUtf8.GetString(bytes.Slice(offset, identityLength));
            }
            catch (ArgumentException)
            {
                return false;
            }

            offset += identityLength;
            var original = ReadGamut(bytes.Slice(offset, SavedGamutLength));
            offset += SavedGamutLength;
            if (!keys.Add((adapterIndex, displayIndex)))
                return false;
            entries.Add(new SavedDisplay(adapterIndex, displayIndex, identity, original));
        }

        return offset == bytes.Length;
    }

    internal static void WriteBackupAtomically(string path, IReadOnlyList<SavedDisplay> entries)
    {
        var bytes = SerializeBackup(entries);
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var tempPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(flushToDisk: true);
            }

            File.Move(tempPath, path, overwrite: true);
        }
        finally
        {
            try
            {
                if (File.Exists(tempPath))
                    File.Delete(tempPath);
            }
            catch (IOException)
            {
            }
        }
    }

    private static (ProbeStatus Status, string Summary) ProbeFresh()
    {
        if (!TryOpenSession(out var session, out var failure, out var openError))
        {
            var status = IsPermanentOpenFailure(failure)
                ? ProbeStatus.PermanentUnavailable
                : ProbeStatus.TransientFailure;
            return (status, openError);
        }

        try
        {
            var enumeration = EnumerateDisplays(session);
            var available = enumeration.CapableDisplays.Count > 0;
            var summary = available
                ? $"supported displays={enumeration.CapableDisplays.Count} ({enumeration.Detail})"
                : $"no capable display ({enumeration.Detail})";
            return (available ? ProbeStatus.Available : ProbeStatus.NoCapableDisplay, summary);
        }
        catch (Exception exception)
        {
            return (ProbeStatus.TransientFailure, $"probe error ({exception.Message})");
        }
        finally
        {
            session.Dispose();
        }
    }

    private static void ProbeLocked()
    {
        var (status, _) = ProbeFresh();
        _available = status == ProbeStatus.Available;
        if (status is ProbeStatus.Available or ProbeStatus.PermanentUnavailable)
        {
            _probedPermanently = true;
            _lastTransientProbeTick = 0;
        }
        else
        {
            _probedPermanently = false;
            _lastTransientProbeTick = Environment.TickCount64;
        }
    }

    private static Enumeration EnumerateDisplays(AdlSession session)
    {
        var result = new Enumeration();
        if (session.NumberOfAdaptersGet(out var adapterCount) != AdlOk || adapterCount <= 0)
        {
            result.Detail = $"adapters={adapterCount}";
            return result;
        }

        var adapterBuffer = new byte[adapterCount * AdapterInfoSize];
        for (var i = 0; i < adapterCount; i++)
            BinaryPrimitives.WriteInt32LittleEndian(adapterBuffer.AsSpan(i * AdapterInfoSize, 4), AdapterInfoSize);

        if (session.AdapterInfoGet(adapterBuffer, adapterBuffer.Length) != AdlOk)
        {
            result.Detail = "adapter info failed";
            return result;
        }

        var mappedCount = 0;
        var complete = true;
        var seen = new HashSet<(int, int)>();
        var caps = new CapsAccumulator();
        for (var i = 0; i < adapterCount; i++)
        {
            var adapterOffset = i * AdapterInfoSize;
            var adapterIndex = BinaryPrimitives.ReadInt32LittleEndian(
                adapterBuffer.AsSpan(adapterOffset + AdapterIndexOffset, 4));
            var adapterName = ReadFixedAnsiString(adapterBuffer, adapterOffset + AdapterNameOffset, FixedStringLength);
            var adapterPnp = ReadFixedAnsiString(adapterBuffer, adapterOffset + AdapterPnpStringOffset, FixedStringLength);
            var adapterKey = adapterPnp.Length > 0 ? adapterPnp : adapterName;

            if (session.DisplayInfoGet(adapterIndex, out var displayCount, out var displayInfoPtr, 0) != AdlOk)
            {
                complete = false;
                continue;
            }

            try
            {
                if (displayInfoPtr == IntPtr.Zero || displayCount <= 0)
                {
                    if (displayCount > 0)
                        complete = false;
                    continue;
                }

                var byteLen = checked(displayCount * DisplayInfoSize);
                var displayBuffer = new byte[byteLen];
                Marshal.Copy(displayInfoPtr, displayBuffer, 0, byteLen);

                for (var d = 0; d < displayCount; d++)
                {
                    var offset = d * DisplayInfoSize;
                    var infoValue = BinaryPrimitives.ReadInt32LittleEndian(
                        displayBuffer.AsSpan(offset + DisplayInfoValueOffset, 4));
                    var logicalAdapter = BinaryPrimitives.ReadInt32LittleEndian(
                        displayBuffer.AsSpan(offset + DisplayLogicalAdapterIndexOffset, 4));
                    var logicalDisplay = BinaryPrimitives.ReadInt32LittleEndian(
                        displayBuffer.AsSpan(offset + DisplayLogicalIndexOffset, 4));

                    if ((infoValue & DisplayInfoMappedFlag) == 0 || logicalAdapter != adapterIndex)
                        continue;

                    mappedCount++;
                    if (!seen.Add((adapterIndex, logicalDisplay)))
                        continue;

                    var displayName = ReadFixedAnsiString(displayBuffer, offset + DisplayNameOffset, FixedStringLength);
                    var manufacturer = ReadFixedAnsiString(displayBuffer, offset + DisplayManufacturerOffset, FixedStringLength);
                    var connector = BinaryPrimitives.ReadInt32LittleEndian(
                        displayBuffer.AsSpan(offset + DisplayConnectorOffset, 4));
                    var identity = BuildDisplayIdentity(adapterKey, displayName, manufacturer, connector);

                    var capable = false;
                    if (session.GamutCaps(adapterIndex, logicalDisplay, GamutRefDestination, out var displayCaps) == AdlOk)
                    {
                        caps.Record(displayCaps);
                        capable = SupportsCustomWhitePoint(displayCaps.SupportedGamutSpace, displayCaps.SupportedWhitePoint);
                    }
                    else
                    {
                        result.CapabilityKnown = false;
                    }

                    var enumerated = new EnumeratedDisplay(adapterIndex, logicalDisplay, identity, capable);
                    result.Displays.Add(enumerated);
                    if (capable)
                        result.CapableDisplays.Add(enumerated);
                }
            }
            finally
            {
                if (displayInfoPtr != IntPtr.Zero)
                    Marshal.FreeHGlobal(displayInfoPtr);
            }
        }

        result.MappedCount = mappedCount;
        result.Complete = complete && mappedCount > 0 && result.Displays.Count > 0;
        var detail = $"adapters={adapterCount}, mapped={mappedCount}";
        result.Detail = caps.Summary is { Length: > 0 } capsText
            ? $"{detail}, {capsText}"
            : detail;
        return result;
    }

    private static bool EnsureOriginalBackupLocked(
        AdlSession session,
        EnumeratedDisplay display,
        IReadOnlySet<(int AdapterIndex, int DisplayIndex)> currentDisplayKeys)
    {
        var key = (display.AdapterIndex, display.DisplayIndex);
        if (SavedOriginals.TryGetValue(key, out var sameIndex))
        {
            if (IsSameIndexBackupCompatible(sameIndex, display))
                return true;

            // An unpruned entry from another panel at this index must not be adopted as this
            // display's original, or a later restore/mismatch rollback would write wrong data.
            AppLog.Error(
                $"AMD ADL white-point write skipped for adapter={display.AdapterIndex}, display={display.DisplayIndex}: "
                + "saved backup at this index belongs to a different display identity");
            return false;
        }

        if (SelectRemapKeyForDisplay(SavedOriginals, display, currentDisplayKeys) is { } oldKey)
        {
            var old = SavedOriginals[oldKey];
            SavedOriginals.Remove(oldKey);
            SavedOriginals[key] = old with
            {
                AdapterIndex = display.AdapterIndex,
                DisplayIndex = display.DisplayIndex,
                Identity = old.Identity.Length > 0 ? old.Identity : display.Identity
            };
            // The persisted file already holds the same original under the stable identity;
            // if the rewrite fails, the next start still matches it by identity.
            _ = PersistBackupLocked();
            return true;
        }

        var getStatus = session.GamutGet(display.AdapterIndex, display.DisplayIndex, GamutRefSource, out var current);
        if (getStatus != AdlOk)
        {
            AppLog.Error(
                $"AMD ADL GamutGet failed for adapter={display.AdapterIndex}, display={display.DisplayIndex} "
                + $"(status {getStatus}); skipping white-point write without backup");
            return false;
        }

        SavedOriginals[key] = new SavedDisplay(display.AdapterIndex, display.DisplayIndex, display.Identity, current);
        if (!PersistBackupLocked())
        {
            SavedOriginals.Remove(key);
            AppLog.Error(
                $"AMD ADL white-point write skipped for adapter={display.AdapterIndex}, display={display.DisplayIndex}: "
                + "original backup could not be persisted");
            return false;
        }

        return true;
    }

    private static bool VerifyAppliedReadback(
        AdlSession session,
        EnumeratedDisplay display,
        in AdlGamutData target,
        out int status,
        out AdlGamutData readback)
        => VerifyAppliedReadback(session, display.AdapterIndex, display.DisplayIndex, target, out status, out readback);

    private static bool VerifyAppliedReadback(
        AdlSession session,
        int adapterIndex,
        int displayIndex,
        in AdlGamutData target,
        out int status,
        out AdlGamutData readback)
    {
        status = session.GamutGet(adapterIndex, displayIndex, GamutRefSource, out readback);
        return status == AdlOk && MatchesWhitePoint(target, readback);
    }

    private static bool RestorePendingWithSessionLocked(
        AdlSession session,
        Enumeration enumeration,
        IReadOnlySet<(int AdapterIndex, int DisplayIndex)>? keepSavedKeys = null)
    {
        if (SavedOriginals.Count == 0)
            return true;

        var saved = keepSavedKeys is { Count: > 0 }
            ? SavedOriginals.Where(pair => !keepSavedKeys.Contains(pair.Key)).Select(pair => pair.Value).ToList()
            : SavedOriginals.Values.ToList();
        if (saved.Count == 0)
            return true;
        var current = enumeration.Displays
            .Select(display => new DisplayRef(display.AdapterIndex, display.DisplayIndex, display.Identity))
            .ToList();
        var matches = MatchBackupDisplays(saved, current, enumeration.Complete);
        var restoredKeys = new List<(int AdapterIndex, int DisplayIndex)>();
        var allOk = true;

        foreach (var match in matches)
        {
            var savedKey = (match.Saved.AdapterIndex, match.Saved.DisplayIndex);
            switch (match.Kind)
            {
                case BackupMatchKind.Matched:
                    var data = match.Saved.Original;
                    var status = session.GamutSet(
                        match.Current.AdapterIndex, match.Current.DisplayIndex, GamutRefSource, ref data);
                    if (status == AdlOk
                        && VerifyAppliedReadback(
                            session, match.Current.AdapterIndex, match.Current.DisplayIndex, match.Saved.Original, out _, out _))
                    {
                        restoredKeys.Add(savedKey);
                    }
                    else
                    {
                        allOk = false;
                        AppLog.Error(
                            $"AMD ADL GamutSet restore failed or mismatched readback for adapter={match.Current.AdapterIndex}, "
                            + $"display={match.Current.DisplayIndex} (status {status})");
                    }
                    break;

                case BackupMatchKind.Stale:
                    restoredKeys.Add(savedKey);
                    AppLog.Info(
                        $"Dropped stale AMD ADL white-point backup for adapter={match.Saved.AdapterIndex}, "
                        + $"display={match.Saved.DisplayIndex}");
                    break;

                default:
                    allOk = false;
                    AppLog.Error(
                        $"Could not match saved AMD ADL white-point backup for adapter={match.Saved.AdapterIndex}, "
                        + $"display={match.Saved.DisplayIndex} to a current display; keeping for retry");
                    break;
            }
        }

        foreach (var key in restoredKeys)
            SavedOriginals.Remove(key);

        if (restoredKeys.Count > 0)
            _ = PersistBackupLocked();

        return allOk;
    }

    private static bool TryRestoreDisplayLocked(AdlSession session, EnumeratedDisplay display)
    {
        if (FindSavedKeyForDisplayLocked(display) is not { } savedKey)
        {
            AppLog.Error(
                $"Cannot restore AMD ADL white point for adapter={display.AdapterIndex}, "
                + $"display={display.DisplayIndex}: no original backup");
            return false;
        }

        var data = SavedOriginals[savedKey].Original;
        var status = session.GamutSet(display.AdapterIndex, display.DisplayIndex, GamutRefSource, ref data);
        if (status != AdlOk
            || !VerifyAppliedReadback(session, display, SavedOriginals[savedKey].Original, out _, out _))
        {
            AppLog.Error(
                $"AMD ADL GamutSet restore failed or mismatched readback for adapter={display.AdapterIndex}, "
                + $"display={display.DisplayIndex} (status {status})");
            return false;
        }

        SavedOriginals.Remove(savedKey);
        return true;
    }

    internal static bool IsSameIndexBackupCompatible(SavedDisplay saved, EnumeratedDisplay display)
        => IdentityCompatible(saved.Identity, display.Identity);

    internal static (int AdapterIndex, int DisplayIndex)? FindSavedKeyForDisplay(
        IReadOnlyDictionary<(int AdapterIndex, int DisplayIndex), SavedDisplay> saved,
        EnumeratedDisplay display)
    {
        if (saved.TryGetValue((display.AdapterIndex, display.DisplayIndex), out var sameIndex))
        {
            return IdentityCompatible(sameIndex.Identity, display.Identity)
                ? (display.AdapterIndex, display.DisplayIndex)
                : null;
        }

        if (display.Identity.Length > 0)
        {
            foreach (var (key, entry) in saved)
            {
                if (entry.Identity.Length > 0
                    && string.Equals(entry.Identity, display.Identity, StringComparison.Ordinal))
                    return key;
            }
        }

        return null;
    }

    /// <summary>
    /// Selects saved backup keys belonging to displays that <see cref="Apply"/> is about to
    /// update, so those entries are reused instead of restored and re-captured before writing.
    /// </summary>
    internal static HashSet<(int AdapterIndex, int DisplayIndex)> SelectSavedKeysToKeepForApply(
        IReadOnlyDictionary<(int AdapterIndex, int DisplayIndex), SavedDisplay> saved,
        IReadOnlyList<EnumeratedDisplay> targets,
        IReadOnlySet<(int AdapterIndex, int DisplayIndex)> currentDisplayKeys)
    {
        var keep = new HashSet<(int AdapterIndex, int DisplayIndex)>();
        // HB-F03: track claimed remap keys so two identical-identity displays never share one backup.
        var claimed = new HashSet<(int AdapterIndex, int DisplayIndex)>(currentDisplayKeys);
        foreach (var target in targets)
        {
            var key = (target.AdapterIndex, target.DisplayIndex);
            if (saved.TryGetValue(key, out var sameIndex))
            {
                if (IsSameIndexBackupCompatible(sameIndex, target))
                {
                    keep.Add(key);
                    claimed.Add(key);
                }
                continue;
            }

            if (SelectRemapKeyForDisplay(saved, target, claimed) is { } remapKey)
            {
                keep.Add(remapKey);
                claimed.Add(remapKey);
            }
        }

        return keep;
    }

    internal static (int AdapterIndex, int DisplayIndex)? SelectRemapKeyForDisplay(
        IReadOnlyDictionary<(int AdapterIndex, int DisplayIndex), SavedDisplay> saved,
        EnumeratedDisplay display,
        IReadOnlySet<(int AdapterIndex, int DisplayIndex)> currentDisplayKeys)
    {
        if (display.Identity.Length == 0)
            return null;

        var ownKey = (display.AdapterIndex, display.DisplayIndex);
        foreach (var (key, entry) in saved)
        {
            if (key == ownKey
                || entry.Identity.Length == 0
                || currentDisplayKeys.Contains(key)
                || !string.Equals(entry.Identity, display.Identity, StringComparison.Ordinal))
                continue;
            // A key occupied by another current display belongs to that display, even when
            // both monitors report the same model identity; stealing it would drop its backup.
            return key;
        }

        return null;
    }

    private static (int AdapterIndex, int DisplayIndex)? FindSavedKeyForDisplayLocked(EnumeratedDisplay display)
        => FindSavedKeyForDisplay(SavedOriginals, display);

    private static bool IdentityCompatible(string savedIdentity, string currentIdentity)
        => savedIdentity.Length == 0
            || currentIdentity.Length == 0
            || string.Equals(savedIdentity, currentIdentity, StringComparison.Ordinal);

    internal static bool TryLoadOriginals(Func<byte[]> read, out List<SavedDisplay> entries)
    {
        entries = [];
        try
        {
            return TryDeserializeBackup(read(), out entries);
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            AppLog.Error("Could not read the AMD ADL white-point backup", error);
            return false;
        }
    }

    private static bool EnsureBackupLoadedLocked()
    {
        if (_persistedLoaded)
            return true;
        if (!TryLoadOriginals(() => File.ReadAllBytes(BackupPath), out var entries))
        {
            AppLog.Error("Cannot safely load the original AMD white point. Keeping the backup for retry");
            return false;
        }
        foreach (var entry in entries)
            SavedOriginals.TryAdd((entry.AdapterIndex, entry.DisplayIndex), entry);
        _persistedLoaded = true;
        return true;
    }

    private static bool PersistBackupLocked()
    {
        if (SavedOriginals.Count == 0)
        {
            try
            {
                if (File.Exists(BackupPath))
                    File.Delete(BackupPath);
                return true;
            }
            catch (Exception exception)
            {
                AppLog.Error("Could not clear the AMD ADL white-point backup", exception);
                return false;
            }
        }

        try
        {
            WriteBackupAtomically(BackupPath, SavedOriginals.Values.ToList());
            return true;
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not persist the AMD ADL white-point backup", exception);
            return false;
        }
    }

    private static void WriteGamut(Span<byte> destination, in AdlGamutData data)
    {
        int[] values =
        [
            data.Feature, data.PredefinedGamut, data.PredefinedWhitePoint,
            data.WhitePointX, data.WhitePointY,
            data.RedX, data.RedY, data.GreenX, data.GreenY, data.BlueX, data.BlueY
        ];
        for (var i = 0; i < values.Length; i++)
            BinaryPrimitives.WriteInt32LittleEndian(destination[(i * sizeof(int))..], values[i]);
    }

    private static AdlGamutData ReadGamut(ReadOnlySpan<byte> source)
    {
        static int Read(ReadOnlySpan<byte> bytes, int index)
            => BinaryPrimitives.ReadInt32LittleEndian(bytes[(index * sizeof(int))..]);

        return new AdlGamutData
        {
            Feature = Read(source, 0),
            PredefinedGamut = Read(source, 1),
            PredefinedWhitePoint = Read(source, 2),
            WhitePointX = Read(source, 3),
            WhitePointY = Read(source, 4),
            RedX = Read(source, 5),
            RedY = Read(source, 6),
            GreenX = Read(source, 7),
            GreenY = Read(source, 8),
            BlueX = Read(source, 9),
            BlueY = Read(source, 10)
        };
    }

    private static bool TryOpenSession(out AdlSession session, out OpenFailure failure, out string error)
    {
        session = null!;
        var sysDir = Environment.SystemDirectory;
        var library = IntPtr.Zero;
        foreach (var dllName in new[] { "atiadlxx.dll", "atiadlxy.dll" })
        {
            var fullPath = Path.Combine(sysDir, dllName);
            if (NativeLibrary.TryLoad(fullPath, out library))
                break;
        }

        if (library == IntPtr.Zero)
        {
            failure = OpenFailure.LibraryAbsent;
            error = "atiadlxx/atiadlxy absent";
            return false;
        }

        try
        {
            var create = Resolve<AdlMainControlCreate>(library, "ADL_Main_Control_Create");
            var destroy = Resolve<AdlMainControlDestroy>(library, "ADL_Main_Control_Destroy");
            var numAdapters = Resolve<AdlAdapterNumberOfAdaptersGet>(library, "ADL_Adapter_NumberOfAdapters_Get");
            var adapterInfo = Resolve<AdlAdapterAdapterInfoGet>(library, "ADL_Adapter_AdapterInfo_Get");
            var displayInfo = Resolve<AdlDisplayDisplayInfoGet>(library, "ADL_Display_DisplayInfo_Get");
            var gamutCaps = Resolve<AdlDisplayGamutCaps>(library, "ADL_Display_Gamut_Caps");
            var gamutGet = Resolve<AdlDisplayGamutGet>(library, "ADL_Display_Gamut_Get");
            var gamutSet = Resolve<AdlDisplayGamutSet>(library, "ADL_Display_Gamut_Set");

            if (create is null || destroy is null || numAdapters is null || adapterInfo is null
                || displayInfo is null || gamutCaps is null || gamutGet is null || gamutSet is null)
            {
                NativeLibrary.Free(library);
                failure = OpenFailure.ExportsMissing;
                error = "required ADL exports missing";
                return false;
            }

            if (create(AllocCallback, 1) != AdlOk)
            {
                NativeLibrary.Free(library);
                failure = OpenFailure.InitializationFailed;
                error = "ADL_Main_Control_Create failed";
                return false;
            }

            session = new AdlSession(library, destroy, numAdapters, adapterInfo, displayInfo, gamutCaps, gamutGet, gamutSet);
            failure = OpenFailure.None;
            error = string.Empty;
            return true;
        }
        catch (Exception exception)
        {
            NativeLibrary.Free(library);
            failure = OpenFailure.InitializationFailed;
            error = $"ADL init error ({exception.Message})";
            return false;
        }
    }

    private static T? Resolve<T>(IntPtr library, string exportName) where T : Delegate
        => NativeLibrary.TryGetExport(library, exportName, out var address)
            ? Marshal.GetDelegateForFunctionPointer<T>(address)
            : null;

    private sealed class AdlSession(
        IntPtr library,
        AdlMainControlDestroy destroy,
        AdlAdapterNumberOfAdaptersGet numberOfAdaptersGet,
        AdlAdapterAdapterInfoGet adapterInfoGet,
        AdlDisplayDisplayInfoGet displayInfoGet,
        AdlDisplayGamutCaps gamutCaps,
        AdlDisplayGamutGet gamutGet,
        AdlDisplayGamutSet gamutSet) : IDisposable
    {
        public AdlAdapterNumberOfAdaptersGet NumberOfAdaptersGet { get; } = numberOfAdaptersGet;
        public AdlAdapterAdapterInfoGet AdapterInfoGet { get; } = adapterInfoGet;
        public AdlDisplayDisplayInfoGet DisplayInfoGet { get; } = displayInfoGet;
        public AdlDisplayGamutCaps GamutCaps { get; } = gamutCaps;
        public AdlDisplayGamutGet GamutGet { get; } = gamutGet;
        public AdlDisplayGamutSet GamutSet { get; } = gamutSet;

        public void Dispose()
        {
            try
            {
                _ = destroy();
            }
            catch
            {
            }
            finally
            {
                NativeLibrary.Free(library);
            }
        }
    }
}
