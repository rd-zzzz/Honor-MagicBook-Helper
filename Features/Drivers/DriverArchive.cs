using System.IO.Compression;

namespace HonorMagicBookHelper;

/// <summary>
/// Unpacks a driver archive into a directory this application created.
///
/// Two things can go wrong with an archive somebody else made: a path that climbs out of
/// the destination (checked before creating files), and a package that expands past
/// MaxTotalBytes (enforced while streaming bytes out; callers clean up partial output on
/// failure). The bounds are generous - the largest HONOR driver package is a few hundred
/// megabytes - and exist so that a bad archive becomes an error instead of a full disk.
///
/// One implementation for both callers. The transfer path and the update path used to carry
/// their own copies, and only one of them had the bounds.
/// </summary>
internal static class DriverArchive
{
    private const int MaxEntries = 20_000;
    private const long MaxTotalBytes = 8L * 1024 * 1024 * 1024;
    private const long MaxEntryBytes = 2L * 1024 * 1024 * 1024;

    internal static void Extract(string archivePath, string destinationDirectory)
    {
        var destinationRoot = Path.GetFullPath(destinationDirectory) + Path.DirectorySeparatorChar;
        using var archive = ZipFile.OpenRead(archivePath);
        if (archive.Entries.Count > MaxEntries)
            throw new InvalidDataException(L.T(
                "Архив драйверов содержит слишком много файлов.",
                "The driver archive contains too many files.",
                "驱动压缩包里的文件太多。"));

        long totalBytes = 0;
        var buffer = new byte[81920];
        foreach (var entry in archive.Entries)
        {
            // A negative length is an entry that announces no size: it cannot be bounded, so
            // it is refused rather than unpacked blind.
            if (entry.Length < 0 || entry.Length > MaxEntryBytes)
                throw new InvalidDataException(L.T(
                    "Архив драйверов содержит слишком большой файл.",
                    "The driver archive contains an oversized file.",
                    "驱动压缩包里有超大文件。"));

            // GetFullPath resolves ".." and drops a rooted name, so the comparison below sees
            // where the entry would really land. The trailing separator keeps a sibling
            // directory whose name merely starts the same way from passing.
            var destinationPath = Path.GetFullPath(Path.Combine(destinationDirectory, entry.FullName));
            if (!destinationPath.StartsWith(destinationRoot, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(L.T(
                    "Архив драйверов содержит небезопасный путь.",
                    "The driver archive contains an unsafe path.",
                    "驱动压缩包包含不安全的路径。"));

            // A directory entry carries a trailing separator and no name of its own.
            if (string.IsNullOrEmpty(entry.Name))
            {
                Directory.CreateDirectory(destinationPath);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);
            // Enforce size limits on actual decompressed bytes, not only the header metadata.
            long entryBytes = 0;
            using var source = entry.Open();
            using var destination = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None);
            int read;
            while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
            {
                entryBytes += read;
                totalBytes += read;
                if (entryBytes > MaxEntryBytes)
                    throw new InvalidDataException(L.T(
                        "Архив драйверов содержит слишком большой файл.",
                        "The driver archive contains an oversized file.",
                        "驱动压缩包里有超大文件。"));
                if (totalBytes > MaxTotalBytes)
                    throw new InvalidDataException(L.T(
                        "Архив драйверов слишком велик для распаковки.",
                        "The driver archive is too large to extract.",
                        "驱动压缩包解压后体积过大。"));
                destination.Write(buffer, 0, read);
            }
        }
    }
}
