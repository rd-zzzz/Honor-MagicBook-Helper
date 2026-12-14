namespace HonorMagicBookHelper;

internal static class AppLog
{
    private const long MaxFileSize = 1024 * 1024;
    private static readonly object SyncRoot = new();
    private static bool _directoryCreated;

    internal static string FilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HonorMagicBookHelper",
        "HonorMagicBookHelper.log");

    internal static void Info(string message) => Write("INFO", message, null);

    internal static void Error(string message, Exception? exception = null)
        => Write("ERROR", message, exception);

    private static void Write(string level, string message, Exception? exception)
    {
        try
        {
            lock (SyncRoot)
            {
                if (!_directoryCreated)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                    _directoryCreated = true;
                }

                var file = new FileInfo(FilePath);
                // An overflowing log moves to .1: when analysing a problem,
                // the previous entries are usually the most interesting ones.
                // A failed rotation must not lose the current entry.
                if (file.Exists && file.Length > MaxFileSize)
                {
                    try
                    {
                        // Move the active log first: if another process holds it open, we fail
                        // before shifting or deleting .1/.2/.3 so historical logs stay intact.
                        var staged = FilePath + ".rotating";
                        file.MoveTo(staged, overwrite: true);

                        // Three past logs: one is too few to see where
                        // a recurring problem started.
                        var oldest = new FileInfo(FilePath + ".3");
                        if (oldest.Exists)
                            oldest.Delete();
                        for (var index = 2; index >= 1; index--)
                        {
                            var source = new FileInfo($"{FilePath}.{index}");
                            if (source.Exists)
                                source.MoveTo($"{FilePath}.{index + 1}", overwrite: true);
                        }
                        File.Move(staged, FilePath + ".1", overwrite: true);
                    }
                    catch (IOException)
                    {
                    }
                    catch (UnauthorizedAccessException)
                    {
                    }
                }

                var details = exception is null ? string.Empty : $" | {exception}";
                var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}{details}{Environment.NewLine}";
                // The same log is also written by the privileged task and by the instance
                // started for UAC: FileShare.Read would make the second write fail.
                using var stream = new FileStream(FilePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                using var writer = new StreamWriter(stream);
                writer.Write(line);
            }
        }
        catch
        {
        }
    }
}
