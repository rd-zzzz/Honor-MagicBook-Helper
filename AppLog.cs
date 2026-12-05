namespace HonorPCHelper;

internal static class AppLog
{
    private const long MaxFileSize = 1024 * 1024;
    private static readonly object SyncRoot = new();
    private static bool _directoryCreated;

    internal static string FilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HonorPCHelper",
        "HonorPCHelper.log");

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
                // Переполненный журнал уезжает в .1: при разборе проблемы
                // предыдущие записи обычно и есть самые интересные.
                // Сбой ротации не должен терять текущую запись.
                if (file.Exists && file.Length > MaxFileSize)
                {
                    try
                    {
                        // Три прошлых журнала: одного мало, чтобы увидеть, с чего
                        // началась повторяющаяся проблема.
                        var oldest = new FileInfo(FilePath + ".3");
                        if (oldest.Exists)
                            oldest.Delete();
                        for (var index = 2; index >= 1; index--)
                        {
                            var source = new FileInfo($"{FilePath}.{index}");
                            if (source.Exists)
                                source.MoveTo($"{FilePath}.{index + 1}", overwrite: true);
                        }
                        file.MoveTo(FilePath + ".1", overwrite: true);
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
                // Тот же журнал пишут ещё привилегированная задача и экземпляр,
                // поднятый для UAC: FileShare.Read уронил бы вторую запись.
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
