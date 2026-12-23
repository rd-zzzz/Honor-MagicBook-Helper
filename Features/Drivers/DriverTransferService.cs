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
    private static readonly string ResultDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "HonorMagicBookHelper");

    private const int RebootRequiredExitCode = 3010;
    private static readonly Lock ActiveTransferLock = new();
    private static Process? _activeTransferProcess;

    private static string ResultPathFor(string runId) => Path.Combine(ResultDirectory, $"driver-transfer-{runId}.json");

    private static bool IsValidRunId(string? runId)
        => runId is { Length: 32 } && runId.All(Uri.IsHexDigit);

    private static bool HasActiveTransfer()
    {
        lock (ActiveTransferLock)
        {
            if (_activeTransferProcess is null)
                return false;

            try
            {
                if (!_activeTransferProcess.HasExited)
                    return true;
            }
            catch (Exception)
            {
                // Treat an unreadable handle as no longer tracked.
            }

            _activeTransferProcess.Dispose();
            _activeTransferProcess = null;
            return false;
        }
    }

    private static void ClearActiveTransfer(Process process)
    {
        lock (ActiveTransferLock)
        {
            if (ReferenceEquals(_activeTransferProcess, process))
            {
                _activeTransferProcess = null;
                process.Dispose();
            }
        }
    }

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

        if (HasActiveTransfer())
            return new DriverTransferResult(false, 0, false, L.T(
                "Предыдущий перенос драйверов ещё выполняется. Дождитесь его завершения.",
                "A previous driver transfer is still running. Wait for it to finish.",
                "上一次驱动程序传输仍在运行，请等待其完成。"));

        var runId = Guid.NewGuid().ToString("N");
        var resultPath = ResultPathFor(runId);
        TryDelete(resultPath);
        var startedAtUtc = DateTime.UtcNow;
        var startInfo = new ProcessStartInfo(executable)
        {
            UseShellExecute = true,
            Verb = "runas"
        };
        startInfo.ArgumentList.Add(argument);
        startInfo.ArgumentList.Add(path);
        startInfo.ArgumentList.Add(runId);

        AppLog.Info($"Starting elevated driver transfer: {argument} {path}");
        Process? process = null;
        try
        {
            process = Process.Start(startInfo)
                ?? throw new InvalidOperationException(L.T(
                    "Не удалось запустить перенос драйверов.",
                    "Could not start the driver transfer.",
                    "无法启动驱动程序传输。"));
            lock (ActiveTransferLock)
                _activeTransferProcess = process;
            using var transferTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            transferTimeout.CancelAfter(TimeSpan.FromMinutes(11));
            try
            {
                await process.WaitForExitAsync(transferTimeout.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return new DriverTransferResult(false, 0, false, L.T(
                    "Перенос драйверов превысил время ожидания и может ещё выполняться в фоне.",
                    "The driver transfer timed out and may still be running in the background.",
                    "驱动程序传输超时，可能仍在后台运行。"));
            }
            catch (OperationCanceledException)
            {
                // Do not kill pnputil mid-install; keep tracking it so a second transfer cannot overlap.
                throw;
            }
            var result = ReadResult(resultPath, startedAtUtc) ?? new DriverTransferResult(false, 0, false, L.T(
                $"Перенос драйверов завершился с кодом {process.ExitCode}.",
                $"The driver transfer exited with code {process.ExitCode}.",
                $"驱动程序传输失败，退出代码 {process.ExitCode}。"));
            ClearActiveTransfer(process);
            process = null;
            return result;
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode == 1223)
        {
            if (process is not null)
                ClearActiveTransfer(process);
            // The user cancelled the UAC prompt — silently exit.
            throw new OperationCanceledException(cancellationToken);
        }
        catch
        {
            if (process is not null)
            {
                try
                {
                    if (process.HasExited)
                        ClearActiveTransfer(process);
                }
                catch (Exception)
                {
                    ClearActiveTransfer(process);
                }
            }
            throw;
        }
    }

    private static DriverTransferResult? ReadResult(string resultPath, DateTime startedAtUtc)
    {
        try
        {
            if (!File.Exists(resultPath))
                return null;
            using var stream = File.OpenRead(resultPath);
            var result = JsonSerializer.Deserialize<DriverTransferResult>(stream);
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
            TryDelete(resultPath);
        }
    }

    /// <summary>Child process: dumps the driver store into an archive.</summary>
    internal static int Export(string? archivePath, string? runId = null)
    {
        if (string.IsNullOrWhiteSpace(archivePath))
            return 2;

        var resultPath = IsValidRunId(runId) ? ResultPathFor(runId!) : Path.Combine(ResultDirectory, "driver-transfer.json");
        var staging = CreateStagingDirectory("DriverExport");
        var tempArchivePath = archivePath + ".tmp";
        try
        {
            var (exitCode, output) = RunPnpUtil("/export-driver", "*", staging);
            var packages = Directory.GetFiles(staging, "*.inf", SearchOption.AllDirectories).Length;
            if (exitCode != 0)
                return Fail(resultPath, L.T(
                    "Не удалось полностью выгрузить драйверы Windows.",
                    "Windows could not export all third-party drivers.",
                    "无法完整导出 Windows 第三方驱动。") + Detail(exitCode, output));

            if (packages == 0)
                return Fail(resultPath, L.T(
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
            return Succeed(resultPath, packages, rebootRequired: false);
        }
        catch (Exception exception)
        {
            AppLog.Error("Driver export failed", exception);
            return Fail(resultPath, exception.Message);
        }
        finally
        {
            TryDelete(tempArchivePath);
            TryDeleteDirectory(staging);
        }
    }

    /// <summary>Child process: restores drivers from an archive, a folder or a single inf.</summary>
    internal static int Import(string? sourcePath, string? runId = null)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
            return 2;

        var resultPath = IsValidRunId(runId) ? ResultPathFor(runId!) : Path.Combine(ResultDirectory, "driver-transfer.json");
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
                    return Fail(resultPath, L.T(
                        "Файл или папка с драйверами не найдены.",
                        "The driver file or folder was not found.",
                        "未找到驱动文件或文件夹。"));
                }

                packages = Directory.GetFiles(directory, "*.inf", SearchOption.AllDirectories).Length;
                if (packages == 0)
                    return Fail(resultPath, L.T(
                        "В выбранном источнике нет файлов драйверов (*.inf).",
                        "The selected source contains no driver files (*.inf).",
                        "所选来源中没有驱动文件 (*.inf)。"));
                arguments = ["/add-driver", Path.Combine(Path.GetFullPath(directory), "*.inf"), "/subdirs", "/install"];
            }

            var (exitCode, output) = RunPnpUtil(arguments);
            var rebootRequired = exitCode == RebootRequiredExitCode;
            if (exitCode != 0 && !rebootRequired)
                return Fail(resultPath, L.T(
                    "Windows отклонила установку драйверов.",
                    "Windows rejected the driver installation.",
                    "Windows 拒绝了驱动程序安装。") + Detail(exitCode, output));

            AppLog.Info($"Imported {packages} driver package(s) from {sourcePath}");
            return Succeed(resultPath, packages, rebootRequired);
        }
        catch (Exception exception)
        {
            AppLog.Error("Driver import failed", exception);
            return Fail(resultPath, exception.Message);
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

    private static int Succeed(string resultPath, int packages, bool rebootRequired)
        => WriteResult(resultPath, new DriverTransferResult(true, packages, rebootRequired, null)) ? 0 : 1;

    private static int Fail(string resultPath, string error)
    {
        AppLog.Error($"Driver transfer failed: {error}");
        WriteResult(resultPath, new DriverTransferResult(false, 0, false, error));
        return 1;
    }

    private static bool WriteResult(string resultPath, DriverTransferResult result)
    {
        try
        {
            Directory.CreateDirectory(ResultDirectory);
            using var stream = File.Create(resultPath);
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
            if (Directory.Exists(ResultDirectory))
            {
                foreach (var file in Directory.EnumerateFiles(ResultDirectory, "driver-transfer*.json"))
                    File.Delete(file);
                if (!Directory.EnumerateFileSystemEntries(ResultDirectory).Any())
                    Directory.Delete(ResultDirectory, recursive: false);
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
        catch (UnauthorizedAccessException) when (path.StartsWith(ResultDirectory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            // The elevated child writes result files under ProgramData; an unelevated parent
            // may lack delete rights and each run uses its own GUID file name.
        }
        catch (Exception exception) { AppLog.Error($"Could not delete {path}", exception); }
    }

    private static void TryDeleteDirectory(string path)
    {
        try { Directory.Delete(path, recursive: true); }
        catch (Exception exception) { AppLog.Error($"Could not delete {path}", exception); }
    }
}
