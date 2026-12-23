using System.ComponentModel;
using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;

namespace HonorMagicBookHelper;

internal sealed record DriverTransferResult(
    bool Succeeded,
    int PackageCount,
    bool RebootRequired,
    string? Error,
    DateTime? WrittenAtUtc = null);

/// <summary>
/// Export and import of third-party Windows drivers through pnputil.
///
/// Export dumps the entire driver store into a temporary directory and
/// packs it into a single zip: this is a backup that survives
/// a system reinstall even if the HONOR catalogs stop
/// serving packages for the model by that time. Import unpacks such an archive and returns
/// the packages to the store, installing them on devices.
///
/// Both operations require administrator rights, so they run not in the
/// application itself but in a child process elevated through UAC. The child
/// process shows no windows of its own: it puts the result into a file that the parent reads.
/// </summary>
internal static class DriverTransferService
{
    internal const string ExportArgument = "--export-drivers";
    internal const string ImportArgument = "--import-drivers";

    // The result lives in a directory shared by all user accounts: the UAC prompt can
    // be confirmed by another administrator whose %LocalAppData% is not
    // accessible to the application.
    private static readonly string ResultPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "HonorMagicBookHelper", "driver-transfer.json");

    private const int RebootRequiredExitCode = 3010;

    internal static Task<DriverTransferResult> ExportAsync(
        string archivePath,
        CancellationToken cancellationToken = default)
        => RunElevatedAsync(ExportArgument, archivePath, cancellationToken);

    internal static Task<DriverTransferResult> ImportAsync(
        string sourcePath,
        CancellationToken cancellationToken = default)
        => RunElevatedAsync(ImportArgument, sourcePath, cancellationToken);

    private static async Task<DriverTransferResult> RunElevatedAsync(
        string argument,
        string path,
        CancellationToken cancellationToken)
    {
        var executable = Environment.ProcessPath
            ?? throw new InvalidOperationException(L.T(
                "Не удалось определить путь к HonorMagicBookHelper.exe.",
                "Could not determine the path to HonorMagicBookHelper.exe.",
                "无法确定 HonorMagicBookHelper.exe 的路径。"));

        TryDelete(ResultPath);
        var startedAtUtc = DateTime.UtcNow;
        var startInfo = new ProcessStartInfo(executable)
        {
            UseShellExecute = true,
            Verb = "runas"
        };
        startInfo.ArgumentList.Add(argument);
        startInfo.ArgumentList.Add(path);

        AppLog.Info($"Starting elevated driver transfer: {argument} {path}");
        try
        {
            using var process = Process.Start(startInfo)
                ?? throw new InvalidOperationException(L.T(
                    "Не удалось запустить перенос драйверов.",
                    "Could not start the driver transfer.",
                    "无法启动驱动程序传输。"));
            using var transferTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            transferTimeout.CancelAfter(TimeSpan.FromMinutes(11));
            try
            {
                await process.WaitForExitAsync(transferTimeout.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return new DriverTransferResult(false, 0, false, L.T(
                    "Перенос драйверов превысил время ожидания.",
                    "The driver transfer timed out.",
                    "驱动程序传输超时。"));
            }
            return ReadResult(startedAtUtc) ?? new DriverTransferResult(false, 0, false, L.T(
                $"Перенос драйверов завершился с кодом {process.ExitCode}.",
                $"The driver transfer exited with code {process.ExitCode}.",
                $"驱动程序传输失败，退出代码 {process.ExitCode}。"));
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode == 1223)
        {
            // The user cancelled the UAC prompt — silently exit.
            throw new OperationCanceledException(cancellationToken);
        }
    }

    private static DriverTransferResult? ReadResult(DateTime startedAtUtc)
    {
        try
        {
            if (!File.Exists(ResultPath))
                return null;
            using var stream = File.OpenRead(ResultPath);
            var result = JsonSerializer.Deserialize<DriverTransferResult>(stream);
            // The elevated child owns the ProgramData file, so an unelevated parent cannot
            // always delete it. Reject any file written before this run started so a stale
            // result from an earlier transfer can never mask a crash in the current one.
            if (result?.WrittenAtUtc is not { } writtenAt || writtenAt < startedAtUtc)
                return null;
            return result;
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not read the driver transfer result", exception);
            return null;
        }
        finally
        {
            TryDelete(ResultPath);
        }
    }

    /// <summary>Child process: dumps the driver store into an archive.</summary>
    internal static int Export(string? archivePath)
    {
        if (string.IsNullOrWhiteSpace(archivePath))
            return 2;

        var staging = CreateStagingDirectory("DriverExport");
        var tempArchivePath = archivePath + ".tmp";
        try
        {
            var (exitCode, output) = RunPnpUtil("/export-driver", "*", staging);
            var packages = Directory.GetFiles(staging, "*.inf", SearchOption.AllDirectories).Length;
            if (exitCode != 0)
                return Fail(L.T(
                    "Не удалось полностью выгрузить драйверы Windows.",
                    "Windows could not export all third-party drivers.",
                    "无法完整导出 Windows 第三方驱动。") + Detail(exitCode, output));

            if (packages == 0)
                return Fail(L.T(
                    "Windows не вернула ни одного стороннего драйвера для выгрузки.",
                    "Windows returned no third-party drivers to export.",
                    "Windows 未返回可导出的第三方驱动程序。") + Detail(exitCode, output));

            var directory = Path.GetDirectoryName(Path.GetFullPath(archivePath));
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            TryDelete(tempArchivePath);
            ZipFile.CreateFromDirectory(staging, tempArchivePath, CompressionLevel.Optimal, includeBaseDirectory: false);
            File.Move(tempArchivePath, archivePath, overwrite: true);
            AppLog.Info($"Exported {packages} driver package(s) to {archivePath}");
            return Succeed(packages, rebootRequired: false);
        }
        catch (Exception exception)
        {
            AppLog.Error("Driver export failed", exception);
            return Fail(exception.Message);
        }
        finally
        {
            TryDelete(tempArchivePath);
            TryDeleteDirectory(staging);
        }
    }

    /// <summary>Child process: restores drivers from an archive, a folder or a single inf.</summary>
    internal static int Import(string? sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
            return 2;

        string? staging = null;
        try
        {
            string[] arguments;
            int packages;
            if (File.Exists(sourcePath)
                && Path.GetExtension(sourcePath).Equals(".inf", StringComparison.OrdinalIgnoreCase))
            {
                arguments = ["/add-driver", Path.GetFullPath(sourcePath), "/install"];
                packages = 1;
            }
            else
            {
                var directory = sourcePath;
                if (File.Exists(sourcePath))
                {
                    staging = CreateStagingDirectory("DriverImport");
                    DriverArchive.Extract(sourcePath, staging);
                    directory = staging;
                }
                else if (!Directory.Exists(sourcePath))
                {
                    return Fail(L.T(
                        "Файл или папка с драйверами не найдены.",
                        "The driver file or folder was not found.",
                        "未找到驱动文件或文件夹。"));
                }

                packages = Directory.GetFiles(directory, "*.inf", SearchOption.AllDirectories).Length;
                if (packages == 0)
                    return Fail(L.T(
                        "В выбранном источнике нет файлов драйверов (*.inf).",
                        "The selected source contains no driver files (*.inf).",
                        "所选来源中没有驱动文件 (*.inf)。"));
                arguments = ["/add-driver", Path.Combine(Path.GetFullPath(directory), "*.inf"), "/subdirs", "/install"];
            }

            var (exitCode, output) = RunPnpUtil(arguments);
            var rebootRequired = exitCode == RebootRequiredExitCode;
            if (exitCode != 0 && !rebootRequired)
                return Fail(L.T(
                    "Windows отклонила установку драйверов.",
                    "Windows rejected the driver installation.",
                    "Windows 拒绝了驱动程序安装。") + Detail(exitCode, output));

            AppLog.Info($"Imported {packages} driver package(s) from {sourcePath}");
            return Succeed(packages, rebootRequired);
        }
        catch (Exception exception)
        {
            AppLog.Error("Driver import failed", exception);
            return Fail(exception.Message);
        }
        finally
        {
            if (staging is not null)
                TryDeleteDirectory(staging);
        }
    }

    private static (int ExitCode, string Output) RunPnpUtil(params string[] arguments)
    {
        var startInfo = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "pnputil.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);

        AppLog.Info($"Running pnputil {string.Join(' ', arguments)}");
        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException(L.T(
                "Не удалось запустить pnputil.",
                "Could not start pnputil.",
                "无法启动 pnputil。"));
        // Both streams are read before waiting for exit: a full driver store
        // produces output larger than the pipe buffer, and the process would block on writing.
        var standardOutput = process.StandardOutput.ReadToEndAsync();
        var standardError = process.StandardError.ReadToEndAsync();
        // pnputil can hang on a corrupted package; without a limit the child
        // process with administrator rights would keep hanging after the window closes.
        if (!process.WaitForExit((int)TimeSpan.FromMinutes(10).TotalMilliseconds))
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (Exception exception)
            {
                AppLog.Error("Could not stop the hung pnputil process", exception);
            }
            AppLog.Error("pnputil did not finish in time");
            return (-1, "pnputil timed out");
        }
        AppLog.Info($"pnputil finished with code {process.ExitCode}");
        return (process.ExitCode, standardOutput.Result + standardError.Result);
    }

    // The tail of the pnputil output explains the failure better than the exit code, but it does not
    // fit into the message in full.
    private static string Detail(int exitCode, string output)
    {
        var detail = string.Join(' ', output
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .TakeLast(3));
        return string.IsNullOrWhiteSpace(detail)
            ? $" (pnputil: {exitCode})"
            : $" (pnputil: {exitCode}) {detail}";
    }

    private static int Succeed(int packages, bool rebootRequired)
        => WriteResult(new DriverTransferResult(true, packages, rebootRequired, null)) ? 0 : 1;

    private static int Fail(string error)
    {
        AppLog.Error($"Driver transfer failed: {error}");
        WriteResult(new DriverTransferResult(false, 0, false, error));
        return 1;
    }

    private static bool WriteResult(DriverTransferResult result)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ResultPath)!);
            using var stream = File.Create(ResultPath);
            JsonSerializer.Serialize(stream, result with { WrittenAtUtc = DateTime.UtcNow });
            return true;
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not write the driver transfer result", exception);
            return false;
        }
    }

    private static string CreateStagingDirectory(string name)
    {
        var path = Path.Combine(Path.GetTempPath(), "HonorMagicBookHelper", $"{name}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>
    /// Removes the shared ProgramData transfer result file and elevated temp staging
    /// directory during uninstall cleanup.
    /// </summary>
    internal static bool CleanupProgramData()
    {
        var ok = true;
        try
        {
            if (File.Exists(ResultPath))
                File.Delete(ResultPath);
            var directory = Path.GetDirectoryName(ResultPath);
            if (!string.IsNullOrEmpty(directory)
                && Directory.Exists(directory)
                && !Directory.EnumerateFileSystemEntries(directory).Any())
            {
                Directory.Delete(directory, recursive: false);
            }
        }
        catch (Exception exception)
        {
            ok = false;
            AppLog.Error("Could not clean up driver transfer ProgramData state", exception);
        }

        if (!CleanupTempStaging())
            ok = false;
        return ok;
    }

    /// <summary>
    /// Removes any abandoned driver export/import staging directories under the current
    /// account's temp folder.
    /// </summary>
    internal static bool CleanupTempStaging()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "HonorMagicBookHelper");
        try
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
            return true;
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not clean up driver transfer temp staging directory", exception);
            return false;
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (UnauthorizedAccessException) when (string.Equals(path, ResultPath, StringComparison.OrdinalIgnoreCase))
        {
            // The elevated child writes ResultPath under ProgramData; an unelevated parent
            // may lack delete rights and the elevated child overwrites it on the next run.
        }
        catch (Exception exception) { AppLog.Error($"Could not delete {path}", exception); }
    }

    private static void TryDeleteDirectory(string path)
    {
        try { Directory.Delete(path, recursive: true); }
        catch (Exception exception) { AppLog.Error($"Could not delete {path}", exception); }
    }
}
