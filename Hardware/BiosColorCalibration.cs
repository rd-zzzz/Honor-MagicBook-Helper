using System.IO.Compression;
using System.Management;
using System.Security.Cryptography;

namespace HonorMagicBookHelper;

/// <summary>
/// Recovers the factory <c>HonorNative.icc</c> profile from HONOR BIOS flash via
/// <c>OemWMIMethod::OemWMIfunEx</c> command <c>0xBBAA2306</c>.
///
/// Verified layout on <c>ZQC-P</c>:
/// - 4128-byte input/output buffers; <c>in[0..3] = 06 23 AA BB</c>, <c>in[4] = blockIndex</c>.
/// - Block 0: <c>out[0] == 0</c>, magic <c>0xCC 0xDD</c>, <c>out[3] = dataBlocks</c> (1..126),
///   <c>out[4..5]</c> = big-endian <c>lastBlockBytes</c> (0..4096; 0 means full 4096-byte block).
/// - Data blocks are <c>1 .. dataBlocks</c> (payload in <c>out[1..1+count]</c>), forming a
///   standard ZIP containing <c>xml\icc.zip</c>, which holds <c>HonorNative.icc</c>.
///
/// Writing into <c>spool\drivers\color</c> and calling BIOS WMI require elevation, so recovery
/// runs only on explicit user action via the privileged task (<c>--apply-bios-color-profile</c>).
/// </summary>
internal static class BiosColorCalibration
{
    internal const ulong FlashReadCommand = 0xBBAA2306;
    internal const string WmiMethodName = "OemWMIfunEx";
    internal const int BufferSize = 4128;
    internal const int BlockPayloadSize = 4096;
    internal const int MaxDataBlocks = 126;
    internal const string InnerZipName = "icc.zip";
    internal const string NativeIccName = "HonorNative.icc";
    internal const string RestoreArgument = "--apply-bios-color-profile";
    internal const string RestoreInteractiveArgument = "--set-bios-color-profile";

    private const byte Magic0 = 0xCC;
    private const byte Magic1 = 0xDD;
    private const int MaxInnerZipBytes = 2 * 1024 * 1024;
    private const int MaxIccBytes = 512 * 1024;

    internal static byte[] BuildReadBlockRequest(int blockIndex)
    {
        if (blockIndex is < 0 or > MaxDataBlocks + 1)
            throw new ArgumentOutOfRangeException(nameof(blockIndex), blockIndex, "BIOS calibration block index is out of range.");

        var buffer = new byte[BufferSize];
        buffer[0] = 0x06;
        buffer[1] = 0x23;
        buffer[2] = 0xAA;
        buffer[3] = 0xBB;
        buffer[4] = (byte)blockIndex;
        return buffer;
    }

    internal static bool TryParseBlock0Header(ReadOnlySpan<byte> block0, out int dataBlocks, out int lastBlockBytes)
    {
        dataBlocks = 0;
        lastBlockBytes = 0;

        if (block0.Length < 6)
            return false;
        if (block0[0] != 0x00 || block0[1] != Magic0 || block0[2] != Magic1)
            return false;

        var blocks = block0[3];
        if (blocks is < 1 or > MaxDataBlocks)
            return false;

        var lastBytes = (block0[4] << 8) | block0[5];
        if (lastBytes > BlockPayloadSize)
            return false;

        dataBlocks = blocks;
        lastBlockBytes = lastBytes;
        return true;
    }

    internal static int PayloadLengthForBlock(int blockIndex, int dataBlocks, int lastBlockBytes) =>
        blockIndex == dataBlocks && lastBlockBytes is > 0 and <= BlockPayloadSize
            ? lastBlockBytes
            : BlockPayloadSize;

    /// <summary>
    /// Returns the safe file basename of a ZIP entry (supporting both '/' and '\'), or null if
    /// the entry path attempts traversal or uses a rooted/drive path.
    /// </summary>
    internal static string? EntryBaseName(string fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName))
            return null;
        if (fullName.StartsWith('/') || fullName.StartsWith('\\') || fullName.Contains(':'))
            return null;

        var segments = fullName.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
            return null;

        foreach (var segment in segments)
        {
            if (segment is "." or "..")
                return null;
        }

        return segments[^1];
    }

    internal static bool HasAcspSignature(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= 132
        && bytes[36] == (byte)'a'
        && bytes[37] == (byte)'c'
        && bytes[38] == (byte)'s'
        && bytes[39] == (byte)'p';

    internal static bool TryExtractNativeIcc(byte[] outerZipBytes, out byte[] iccBytes, out string? error)
    {
        iccBytes = [];
        error = null;

        if (outerZipBytes.Length == 0 || outerZipBytes.Length > MaxDataBlocks * BlockPayloadSize)
        {
            error = "Outer BIOS calibration archive size is out of bounds.";
            return false;
        }

        try
        {
            using var outerStream = new MemoryStream(outerZipBytes, writable: false);
            using var outerZip = new ZipArchive(outerStream, ZipArchiveMode.Read);

            ZipArchiveEntry? innerZipEntry = null;
            foreach (var entry in outerZip.Entries)
            {
                if (string.Equals(EntryBaseName(entry.FullName), InnerZipName, StringComparison.OrdinalIgnoreCase))
                {
                    innerZipEntry = entry;
                    break;
                }
            }

            if (innerZipEntry is null)
            {
                error = $"Outer BIOS calibration archive does not contain {InnerZipName}.";
                return false;
            }

            if (!TryReadBounded(innerZipEntry, MaxInnerZipBytes, out var innerZipBytes))
            {
                error = $"{InnerZipName} exceeds maximum allowed size ({MaxInnerZipBytes} bytes).";
                return false;
            }

            using var innerStream = new MemoryStream(innerZipBytes, writable: false);
            using var innerZip = new ZipArchive(innerStream, ZipArchiveMode.Read);

            ZipArchiveEntry? nativeEntry = null;
            foreach (var entry in innerZip.Entries)
            {
                if (string.Equals(EntryBaseName(entry.FullName), NativeIccName, StringComparison.OrdinalIgnoreCase))
                {
                    nativeEntry = entry;
                    break;
                }
            }

            if (nativeEntry is null)
            {
                error = $"{InnerZipName} does not contain {NativeIccName}.";
                return false;
            }

            if (!TryReadBounded(nativeEntry, MaxIccBytes, out var candidate))
            {
                error = $"{NativeIccName} exceeds maximum allowed size ({MaxIccBytes} bytes).";
                return false;
            }

            if (!HasAcspSignature(candidate))
            {
                error = $"{NativeIccName} is missing a valid ICC 'acsp' signature.";
                return false;
            }

            if (DisplayColorProfile.ReadPrimaries(candidate) is null)
            {
                error = $"{NativeIccName} does not contain readable panel primaries.";
                return false;
            }

            iccBytes = candidate;
            return true;
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException)
        {
            error = $"Invalid BIOS calibration archive: {exception.Message}";
            return false;
        }
    }

    private static bool TryReadBounded(ZipArchiveEntry entry, int maxBytes, out byte[] data)
    {
        data = [];
        using var stream = entry.Open();
        using var output = new MemoryStream();
        var buffer = new byte[8192];
        var total = 0;
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            total += read;
            if (total > maxBytes)
                return false;
            output.Write(buffer, 0, read);
        }

        data = output.ToArray();
        return true;
    }

    internal static void ReadAndRestoreNativeProfile()
    {
        byte[] outerBytes;
        using (var session = new HonorWmiSession())
        {
            byte[] block0;
            try
            {
                block0 = session.CallBuffer(
                    BuildReadBlockRequest(0), FlashReadCommand, logFailure: false, methodName: WmiMethodName);
            }
            catch (Exception exception) when (exception is HonorWmiCommandException or InvalidOperationException)
            {
                if (HonorAcpiDirect.IsAccessDenied(exception)
                    || (exception.InnerException is { } inner && HonorAcpiDirect.IsAccessDenied(inner)))
                    throw new PrivilegedCommandException(exception.Message);

                AppLog.Info($"BIOS calibration flash probe unavailable: {exception.Message}");
                throw new PrivilegedCommandException(NoCalibrationDataMessage());
            }

            if (!TryParseBlock0Header(block0, out var dataBlocks, out var lastBlockBytes))
            {
                var head = Convert.ToHexString(block0.AsSpan(0, Math.Min(block0.Length, 8)));
                AppLog.Info($"BIOS calibration block 0 header invalid: {head}");
                throw new PrivilegedCommandException(NoCalibrationDataMessage());
            }

            var lastPayloadLength = PayloadLengthForBlock(dataBlocks, dataBlocks, lastBlockBytes);
            var expectedSize = (dataBlocks - 1) * BlockPayloadSize + lastPayloadLength;
            using var archiveStream = new MemoryStream(expectedSize);

            for (var index = 1; index <= dataBlocks; index++)
            {
                byte[] block;
                try
                {
                    block = session.CallBuffer(
                        BuildReadBlockRequest(index), FlashReadCommand, logFailure: true, methodName: WmiMethodName);
                }
                catch (Exception exception) when (exception is HonorWmiCommandException or InvalidOperationException or ManagementException)
                {
                    AppLog.Error($"BIOS calibration flash block {index}/{dataBlocks} read failed", exception);
                    throw new PrivilegedCommandException(ReadFailedMessage());
                }

                var count = PayloadLengthForBlock(index, dataBlocks, lastBlockBytes);
                if (block.Length < 1 + count || block[0] != 0x00)
                {
                    AppLog.Error($"BIOS calibration flash block {index}/{dataBlocks} returned length {block.Length}, status 0x{(block.Length > 0 ? block[0] : 0xFF):X2}");
                    throw new PrivilegedCommandException(ReadFailedMessage());
                }

                archiveStream.Write(block, 1, count);
            }

            outerBytes = archiveStream.ToArray();
        }

        if (!TryExtractNativeIcc(outerBytes, out var iccBytes, out var extractError))
        {
            AppLog.Error($"BIOS calibration extraction failed: {extractError}");
            throw new PrivilegedCommandException(NoCalibrationDataMessage());
        }

        var targetPath = DisplayColorProfile.NativeProfilePath;
        var shaPrefix = WriteAtomicallyWithVerify(targetPath, iccBytes);
        DisplayColorProfile.InvalidateCache();
        AppLog.Info($"Restored {NativeIccName} from BIOS ({iccBytes.Length} bytes, sha256={shaPrefix}...)");
    }

    private static string WriteAtomicallyWithVerify(string targetPath, byte[] content)
    {
        var directory = Path.GetDirectoryName(targetPath)
            ?? throw new PrivilegedCommandException(WriteFailedMessage());
        Directory.CreateDirectory(directory);

        var expectedHash = SHA256.HashData(content);
        var tempPath = Path.Combine(directory, $"{NativeIccName}.{Guid.NewGuid():N}.tmp");
        var backupPath = Path.Combine(directory, $"{NativeIccName}.{Guid.NewGuid():N}.bak");
        var replacedExisting = false;
        try
        {
            using (var file = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.Write(content, 0, content.Length);
                file.Flush(flushToDisk: true);
            }

            var tempHash = SHA256.HashData(File.ReadAllBytes(tempPath));
            if (!CryptographicOperations.FixedTimeEquals(expectedHash, tempHash))
                throw new IOException("Temporary ICC profile checksum mismatch.");

            if (File.Exists(targetPath))
            {
                File.Replace(tempPath, targetPath, backupPath, ignoreMetadataErrors: true);
                replacedExisting = true;
            }
            else
            {
                File.Move(tempPath, targetPath, overwrite: false);
            }

            var installedHash = SHA256.HashData(File.ReadAllBytes(targetPath));
            if (!CryptographicOperations.FixedTimeEquals(expectedHash, installedHash))
            {
                if (replacedExisting && File.Exists(backupPath))
                    File.Move(backupPath, targetPath, overwrite: true);
                throw new IOException("Installed ICC profile checksum mismatch.");
            }

            return Convert.ToHexString(expectedHash.AsSpan(0, 8));
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not write {targetPath}", exception);
            throw new PrivilegedCommandException(WriteFailedMessage());
        }
        finally
        {
            try
            {
                if (File.Exists(tempPath))
                    File.Delete(tempPath);
            }
            catch (Exception exception)
            {
                AppLog.Info($"Could not remove temporary file {tempPath}: {exception.Message}");
            }

            try
            {
                if (File.Exists(backupPath))
                    File.Delete(backupPath);
            }
            catch (Exception exception)
            {
                AppLog.Info($"Could not remove backup file {backupPath}: {exception.Message}");
            }
        }
    }

    private static string NoCalibrationDataMessage() => L.T(
        "В BIOS не найдены заводские данные калибровки цвета.",
        "No factory colour calibration data was found in BIOS.",
        "BIOS 中未找到出厂校色数据。");

    private static string ReadFailedMessage() => L.T(
        "Не удалось прочитать данные калибровки из BIOS.",
        "Could not read calibration data from BIOS.",
        "读取 BIOS 校色数据失败。");

    private static string WriteFailedMessage() => L.T(
        "Не удалось записать профиль цвета.",
        "Could not write the colour profile.",
        "无法写入出厂校色文件。");
}
