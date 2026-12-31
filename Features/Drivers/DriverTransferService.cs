using System.ComponentModel;
using System.Diagnostics;
using System.IO.Compression;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HonorMagicBookHelper;

internal enum DriverTransferOperation
{
    None,
    Backup,
    Restore
}

internal enum DriverTransferPhase
{
    Idle,
    Preparing,
    Exporting,
    Packing,
    Saving,
    Extracting,
    Installing
}

internal sealed record DriverTransferProgress(
    DriverTransferPhase Phase,
    int ProcessedCount,
    int TotalCount,
    string? CurrentPackage,
    DateTime? WrittenAtUtc = null);

internal sealed record DriverTransferSnapshot(
    string? RunId,
    bool IsActive,
    DriverTransferOperation Operation,
    DriverTransferPhase Phase,
    int ProcessedCount,
    int TotalCount,
    string? CurrentPackage,
    int? Percent,
    string? TargetPath,
    DriverTransferResult? LastResult,
    bool LastCancelled,
    DateTime? FinishedAtUtc,
    bool StillRunningInBackground = false,
    long RestoreVersion = 0,
    bool RestartPending = false)
{
    internal static readonly DriverTransferSnapshot Empty = new(
        RunId: null,
        IsActive: false,
        Operation: DriverTransferOperation.None,
        Phase: DriverTransferPhase.Idle,
        ProcessedCount: 0,
        TotalCount: 0,
        CurrentPackage: null,
        Percent: null,
        TargetPath: null,
        LastResult: null,
        LastCancelled: false,
        FinishedAtUtc: null,
        StillRunningInBackground: false);
}

internal sealed record DriverTransferResult(
    bool Succeeded,
    int PackageCount,
    bool RebootRequired,
    string? Error,
    DateTime? WrittenAtUtc = null,
    bool IsInterim = false);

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
/// process shows no windows of its own: it puts progress and the final result into
/// admin-protected files that the parent reads.
/// </summary>
internal static class DriverTransferService
{
    internal const string ExportArgument = "--export-drivers";
    internal const string ImportArgument = "--import-drivers";

    private sealed record TransferLockInfo(int ProcessId, DateTime StartedAtUtc);

    /// <summary>
    /// Pure in-process lifecycle tracker shared between production execution and unit tests.
    /// Rejects overlapping starts and ignores stale progress updates from superseded runs.
    /// </summary>
    internal sealed class TransferStateTracker
    {
        private readonly Lock _lock = new();
        private DriverTransferSnapshot _snapshot = DriverTransferSnapshot.Empty;

        internal DriverTransferSnapshot Snapshot
        {
            get { lock (_lock) return _snapshot; }
        }

        internal bool TryBegin(string runId, DriverTransferOperation operation, string targetPath, out DriverTransferSnapshot snapshot)
        {
            lock (_lock)
            {
                if (_snapshot.IsActive || _snapshot.StillRunningInBackground)
                {
                    snapshot = _snapshot;
                    return false;
                }

                snapshot = new DriverTransferSnapshot(
                    RunId: runId,
                    IsActive: true,
                    Operation: operation,
                    Phase: DriverTransferPhase.Preparing,
                    ProcessedCount: 0,
                    TotalCount: 0,
                    CurrentPackage: null,
                    Percent: null,
                    TargetPath: targetPath,
                    LastResult: null,
                    LastCancelled: false,
                    FinishedAtUtc: null,
                    StillRunningInBackground: false,
                    RestoreVersion: _snapshot.RestoreVersion,
                    RestartPending: _snapshot.RestartPending);
                _snapshot = snapshot;
                return true;
            }
        }

        internal bool TryUpdateProgress(string runId, DriverTransferProgress progress, out DriverTransferSnapshot snapshot)
        {
            lock (_lock)
            {
                if ((!_snapshot.IsActive && !_snapshot.StillRunningInBackground)
                    || !string.Equals(_snapshot.RunId, runId, StringComparison.Ordinal))
                {
                    snapshot = _snapshot;
                    return false;
                }

                var samePhase = _snapshot.Phase == progress.Phase;
                var processed = progress.ProcessedCount;
                var total = progress.TotalCount > 0 || !samePhase ? progress.TotalCount : _snapshot.TotalCount;
                if (samePhase
                    && _snapshot.Operation == DriverTransferOperation.Backup
                    && progress.Phase is DriverTransferPhase.Exporting or DriverTransferPhase.Packing or DriverTransferPhase.Saving
                    && processed < _snapshot.ProcessedCount)
                {
                    // Avoid visual regression when polling catches slightly older output ordering.
                    processed = _snapshot.ProcessedCount;
                }

                var percent = _snapshot.Operation == DriverTransferOperation.Backup
                    ? ComputeBackupPercent(progress.Phase, processed, total)
                    : null;

                var package = string.IsNullOrWhiteSpace(progress.CurrentPackage)
                    ? (samePhase ? _snapshot.CurrentPackage : null)
                    : progress.CurrentPackage;
                if (progress.Phase is DriverTransferPhase.Preparing or DriverTransferPhase.Packing
                    or DriverTransferPhase.Saving or DriverTransferPhase.Extracting or DriverTransferPhase.Installing)
                {
                    package = null;
                }

                snapshot = _snapshot with
                {
                    Phase = progress.Phase,
                    ProcessedCount = processed,
                    TotalCount = total,
                    CurrentPackage = package,
                    Percent = percent
                };
                if (snapshot == _snapshot)
                    return false;

                _snapshot = snapshot;
                return true;
            }
        }

        internal bool TryMarkTimedOut(string runId, DriverTransferResult timeoutResult, out DriverTransferSnapshot snapshot)
        {
            lock (_lock)
            {
                if (!_snapshot.IsActive || !string.Equals(_snapshot.RunId, runId, StringComparison.Ordinal))
                {
                    snapshot = _snapshot;
                    return false;
                }

                snapshot = _snapshot with
                {
                    IsActive = false,
                    StillRunningInBackground = true,
                    Percent = null,
                    LastResult = timeoutResult,
                    LastCancelled = false,
                    FinishedAtUtc = null
                };
                _snapshot = snapshot;
                return true;
            }
        }

        internal bool TryComplete(string runId, DriverTransferResult result, DateTime finishedAtUtc, out DriverTransferSnapshot snapshot)
        {
            lock (_lock)
            {
                if ((!_snapshot.IsActive && !_snapshot.StillRunningInBackground)
                    || !string.Equals(_snapshot.RunId, runId, StringComparison.Ordinal))
                {
                    snapshot = _snapshot;
                    return false;
                }

                // Publish the inventory generation with the result, even if a later run
                // replaces the visible status before a busy window can consume it.
                var restored = result.Succeeded && _snapshot.Operation == DriverTransferOperation.Restore;
                snapshot = _snapshot with
                {
                    RestoreVersion = _snapshot.RestoreVersion + (restored ? 1 : 0),
                    RestartPending = _snapshot.RestartPending || (restored && result.RebootRequired),
                    IsActive = false,
                    StillRunningInBackground = false,
                    Phase = DriverTransferPhase.Idle,
                    CurrentPackage = null,
                    Percent = result.Succeeded && _snapshot.Operation == DriverTransferOperation.Backup ? 100 : null,
                    LastResult = result,
                    LastCancelled = false,
                    FinishedAtUtc = finishedAtUtc
                };
                _snapshot = snapshot;
                return true;
            }
        }

        internal bool TryCancel(string runId, DateTime finishedAtUtc, out DriverTransferSnapshot snapshot)
        {
            lock (_lock)
            {
                if (!_snapshot.IsActive || !string.Equals(_snapshot.RunId, runId, StringComparison.Ordinal))
                {
                    snapshot = _snapshot;
                    return false;
                }

                snapshot = _snapshot with
                {
                    IsActive = false,
                    Phase = DriverTransferPhase.Idle,
                    CurrentPackage = null,
                    Percent = null,
                    LastResult = null,
                    LastCancelled = true,
                    FinishedAtUtc = finishedAtUtc
                };
                _snapshot = snapshot;
                return true;
            }
        }
    }

    // The result lives in a directory shared by all user accounts: the UAC prompt can
    // be confirmed by another administrator whose %LocalAppData% is not
    // accessible to the application. Elevated writes protect it with an admin/SYSTEM DACL.
    private static readonly string ResultDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "HonorMagicBookHelper");

    private static readonly string StagingRoot = Path.Combine(ResultDirectory, "Staging");
    private static readonly string LockFilePath = Path.Combine(ResultDirectory, "driver-transfer.lock");
    private static readonly SecurityIdentifier SystemSid = new(WellKnownSidType.LocalSystemSid, null);
    private static readonly SecurityIdentifier AdministratorsSid = new(WellKnownSidType.BuiltinAdministratorsSid, null);
    private static readonly SecurityIdentifier UsersSid = new(WellKnownSidType.BuiltinUsersSid, null);

    private static readonly Regex OemInfRegex = new(
        @"(?<![A-Za-z0-9_])(oem\d+\.inf)(?![A-Za-z0-9_.])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex AnyInfRegex = new(
        @"(?<![A-Za-z0-9_.-])([^\\/:*?""<>|\s()\[\],;]+\.inf)(?![A-Za-z0-9_.])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private const int RebootRequiredExitCode = 3010;
    private const int ProgressWriteIntervalMilliseconds = 150;
    private const int ProgressPollIntervalMilliseconds = 250;
    private const int EnumDriversTimeoutMinutes = 1;
    private const int PnpUtilTimeoutMinutes = 10;
    private const int FileLoopTimeoutMinutes = 15;
    // Covers 1m enum + 10m pnputil + 15m archive/folder write + cleanup slack before switching to background tracking.
    private const int ParentSoftTimeoutMinutes = 28;

    private static readonly Lock ActiveTransferLock = new();
    private static readonly TransferStateTracker StateTracker = new();
    private static Process? _activeTransferProcess;

    internal static event Action? ActiveStateChanged;

    internal static DriverTransferSnapshot CurrentSnapshot => StateTracker.Snapshot;
    internal static long RestoreCompletionVersion => CurrentSnapshot.RestoreVersion;

    private static string ResultPathFor(string runId) => Path.Combine(ResultDirectory, $"driver-transfer-{runId}.json");
    private static string ProgressPathFor(string runId) => Path.Combine(ResultDirectory, $"driver-transfer-progress-{runId}.json");

    private static bool IsValidRunId(string? runId)
        => runId is { Length: 32 } && runId.All(Uri.IsHexDigit);

    internal static bool IsTrustedOwnerSid(SecurityIdentifier? ownerSid)
        => ownerSid is not null
            && (ownerSid.Equals(AdministratorsSid) || ownerSid.Equals(SystemSid));

    internal static bool IsTransferLockActive(
        int processId,
        DateTime startedAtUtc,
        Func<int, DateTime?> getProcessStartUtc)
    {
        if (processId <= 0)
            return false;

        var liveStart = getProcessStartUtc(processId);
        if (liveStart is null)
            return false;

        // Guard against PID reuse: a recycled PID starts well after the lock was written.
        return Math.Abs((liveStart.Value - startedAtUtc).TotalSeconds) <= 1;
    }

    internal static bool ShouldAcceptResult(
        DriverTransferResult? result,
        int processExitCode,
        DateTime startedAtUtc)
    {
        if (result?.WrittenAtUtc is not { } writtenAt || writtenAt < startedAtUtc)
            return false;

        // Do not let a tampered/stale success payload override a failing child exit code.
        if (result.Succeeded && processExitCode != 0)
            return false;

        return true;
    }

    internal static bool ShouldAcceptProgress(DriverTransferProgress? progress, DateTime startedAtUtc)
    {
        if (progress?.WrittenAtUtc is not { } writtenAt || writtenAt < startedAtUtc)
            return false;
        if (progress.ProcessedCount < 0 || progress.TotalCount < 0)
            return false;
        return Enum.IsDefined(progress.Phase);
    }

    /// <summary>
    /// Extracts a published <c>oemN.inf</c> token and an optional original <c>*.inf</c>
    /// name following it on the same line, independent of the Windows display language.
    /// </summary>
    internal static bool TryParseOemInfLine(string? line, out string oemInf, out string? originalInf)
    {
        oemInf = string.Empty;
        originalInf = null;
        if (string.IsNullOrWhiteSpace(line))
            return false;

        var oemMatch = OemInfRegex.Match(line);
        if (!oemMatch.Success)
            return false;

        oemInf = oemMatch.Groups[1].Value.ToLowerInvariant();
        var tail = line[(oemMatch.Index + oemMatch.Length)..];
        var originalMatch = AnyInfRegex.Match(tail);
        if (originalMatch.Success)
        {
            var candidate = originalMatch.Groups[1].Value;
            if (!candidate.Equals(oemInf, StringComparison.OrdinalIgnoreCase))
                originalInf = candidate;
        }

        return true;
    }

    internal static int CountUniqueOemInfs(string? enumDriversOutput)
    {
        if (string.IsNullOrWhiteSpace(enumDriversOutput))
            return 0;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in enumDriversOutput.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (TryParseOemInfLine(line, out var oemInf, out _))
                seen.Add(oemInf);
        }

        return seen.Count;
    }

    internal static bool IsZipArchiveTarget(string path)
        => Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase);

    internal static string? ValidateZipExportLimits(int fileCount, long totalBytes, long maxEntryBytes)
    {
        if (fileCount > DriverArchive.DefaultMaxEntries)
            return L.T(
                $"В драйверах слишком много файлов ({fileCount}, предел архива {DriverArchive.DefaultMaxEntries}). Выберите резервное копирование в папку.",
                $"Too many driver files for a zip backup ({fileCount}, archive limit is {DriverArchive.DefaultMaxEntries}). Back up to a folder instead.",
                $"驱动文件数量超过压缩包上限（{fileCount} / {DriverArchive.DefaultMaxEntries}），请改用备份到文件夹。");

        if (maxEntryBytes > DriverArchive.DefaultMaxEntryBytes)
            return L.T(
                "Один из файлов драйверов превышает предел архива (2 ГБ). Выберите резервное копирование в папку.",
                "A driver file exceeds the zip archive limit (2 GiB). Back up to a folder instead.",
                "单个驱动文件超过压缩包上限（2 GiB），请改用备份到文件夹。");

        if (totalBytes > DriverArchive.DefaultMaxTotalBytes)
            return L.T(
                "Общий размер драйверов превышает предел архива (8 ГБ). Выберите резервное копирование в папку.",
                "Total driver size exceeds the zip archive limit (8 GiB). Back up to a folder instead.",
                "驱动总大小超过压缩包上限（8 GiB），请改用备份到文件夹。");

        return null;
    }

    internal static string? ValidateExportFolderTarget(string fullTarget)
    {
        var root = Path.GetPathRoot(fullTarget);
        if (string.IsNullOrEmpty(root)
            || string.Equals(
                fullTarget.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase))
        {
            return L.T(
                "Нельзя сохранить драйверы в корневой каталог диска.",
                "Cannot back up drivers directly to a drive root.",
                "不能直接将驱动备份到磁盘根目录。");
        }

        if (Directory.Exists(fullTarget) || File.Exists(fullTarget))
        {
            return L.T(
                "Выбранная папка уже существует.",
                "The destination folder already exists.",
                "目标文件夹已存在。");
        }

        return null;
    }

    internal static int? ComputeBackupPercent(DriverTransferPhase phase, int processed, int total)
        => phase switch
        {
            DriverTransferPhase.Preparing => null,
            DriverTransferPhase.Exporting when total > 0 && processed > 0
                => Math.Clamp((int)Math.Round(Math.Min(processed, total) * 90d / total, MidpointRounding.AwayFromZero), 1, 90),
            DriverTransferPhase.Packing or DriverTransferPhase.Saving when total > 0
                => Math.Clamp(90 + (int)Math.Round(Math.Clamp(processed, 0, total) * 9d / total, MidpointRounding.AwayFromZero), 90, 99),
            DriverTransferPhase.Packing or DriverTransferPhase.Saving => 95,
            _ => null
        };

    internal static string FormatStatus(DriverTransferSnapshot snapshot)
        => FormatStatus(snapshot, static (ru, en, zh) => L.T(ru, en, zh));

    internal static string FormatStatus(
        DriverTransferSnapshot snapshot,
        Func<string, string, string, string> t)
    {
        if (snapshot.StillRunningInBackground)
        {
            var background = t(
                "Операция продолжается в фоне, результат обновится после завершения.",
                "Still running in the background; the result will update when it finishes.",
                "仍在后台继续处理，完成后会自动更新结果。");
            if (snapshot.Phase is DriverTransferPhase.Exporting or DriverTransferPhase.Packing or DriverTransferPhase.Saving
                && snapshot.TotalCount > 0)
            {
                return $"{background} · {snapshot.ProcessedCount} / {snapshot.TotalCount}";
            }
            return background;
        }

        if (snapshot.IsActive)
        {
            return snapshot.Phase switch
            {
                DriverTransferPhase.Preparing => t(
                    "Подготовка списка драйверов…",
                    "Preparing driver list…",
                    "正在准备驱动列表…"),
                DriverTransferPhase.Exporting => FormatExportingStatus(
                    snapshot.ProcessedCount, snapshot.TotalCount, snapshot.CurrentPackage, t),
                DriverTransferPhase.Packing => snapshot.TotalCount > 0
                    ? t(
                        $"Создание архива {snapshot.ProcessedCount} / {snapshot.TotalCount}",
                        $"Creating archive {snapshot.ProcessedCount} / {snapshot.TotalCount}",
                        $"正在打包 {snapshot.ProcessedCount} / {snapshot.TotalCount}")
                    : t(
                        "Создание архива…",
                        "Creating archive…",
                        "正在打包压缩包…"),
                DriverTransferPhase.Saving => snapshot.TotalCount > 0
                    ? t(
                        $"Сохранение в папку {snapshot.ProcessedCount} / {snapshot.TotalCount}",
                        $"Saving to folder {snapshot.ProcessedCount} / {snapshot.TotalCount}",
                        $"正在写入文件夹 {snapshot.ProcessedCount} / {snapshot.TotalCount}")
                    : t(
                        "Сохранение в папку…",
                        "Saving to folder…",
                        "正在写入文件夹…"),
                DriverTransferPhase.Extracting => t(
                    "Распаковка архива драйверов…",
                    "Extracting driver archive…",
                    "正在解压驱动压缩包…"),
                DriverTransferPhase.Installing => t(
                    "Установка драйверов…",
                    "Installing drivers…",
                    "正在安装驱动…"),
                _ => snapshot.Operation == DriverTransferOperation.Restore
                    ? t("Восстановление драйверов…", "Restoring drivers…", "正在恢复驱动…")
                    : t("Резервное копирование…", "Backing up drivers…", "正在备份驱动…")
            };
        }

        if (snapshot.LastCancelled)
            return t("Отменено.", "Cancelled.", "已取消。");

        if (snapshot.LastResult is not { } result)
            return string.Empty;

        if (!result.Succeeded)
            return result.Error ?? t(
                "Не удалось перенести драйверы.",
                "The drivers could not be transferred.",
                "无法传输驱动程序。");

        if (snapshot.Operation == DriverTransferOperation.Backup)
            return t(
                $"Сохранено пакетов драйверов: {result.PackageCount}.",
                $"Backed up {result.PackageCount} driver package(s).",
                $"已备份 {result.PackageCount} 个驱动包。");

        var restored = t(
            $"Обработано пакетов драйверов: {result.PackageCount}.",
            $"Processed {result.PackageCount} driver package(s) for restore.",
            $"已完成 {result.PackageCount} 个驱动包的恢复处理。");
        return result.RebootRequired
            ? restored + " " + t(
                "Для завершения нужна перезагрузка.",
                "Restart required to finish.",
                "需要重启才能完成安装。")
            : restored;
    }

    private static string FormatExportingStatus(
        int processed,
        int total,
        string? package,
        Func<string, string, string, string> t)
    {
        var baseText = total > 0
            ? t(
                $"Копирование {processed} / {total}",
                $"Backing up {processed} / {total}",
                $"正在备份 {processed} / {total}")
            : processed > 0
                ? t(
                    $"Копирование {processed}",
                    $"Backing up {processed}",
                    $"正在备份 {processed}")
                : t(
                    "Копирование драйверов…",
                    "Backing up drivers…",
                    "正在备份驱动…");
        return string.IsNullOrWhiteSpace(package) ? baseText : $"{baseText} · {package}";
    }

    internal static bool HasActiveTransfer()
    {
        var snapshot = StateTracker.Snapshot;
        if (snapshot.IsActive || snapshot.StillRunningInBackground)
            return true;

        lock (ActiveTransferLock)
        {
            if (_activeTransferProcess is not null)
            {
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
            }
        }

        return IsCrossProcessTransferActive();
    }

    private static bool IsCrossProcessTransferActive()
    {
        try
        {
            if (!File.Exists(LockFilePath))
                return false;

            if ((File.GetAttributes(LockFilePath) & FileAttributes.ReparsePoint) != 0)
                return false;

            using var stream = new FileStream(LockFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var info = JsonSerializer.Deserialize<TransferLockInfo>(stream);
            if (info is null)
                return false;

            return IsTransferLockActive(info.ProcessId, info.StartedAtUtc, TryGetProcessStartUtc);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static DateTime? TryGetProcessStartUtc(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return process.HasExited ? null : process.StartTime.ToUniversalTime();
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static FileStream? TryAcquireChildLock()
    {
        EnsureProtectedDirectory(ResultDirectory, allowUsersRead: true);
        FileStream? stream = null;
        try
        {
            if (File.Exists(LockFilePath)
                && (File.GetAttributes(LockFilePath) & FileAttributes.ReparsePoint) != 0)
            {
                AppLog.Error($"Refusing to open reparse-point driver transfer lock file: {LockFilePath}");
                return null;
            }

            stream = new FileStream(LockFilePath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
            ApplyProtectedFileAcl(LockFilePath, allowUsersRead: true);
            using var process = Process.GetCurrentProcess();
            var info = new TransferLockInfo(process.Id, process.StartTime.ToUniversalTime());
            stream.SetLength(0);
            JsonSerializer.Serialize(stream, info);
            stream.Flush(flushToDisk: true);
            return stream;
        }
        catch (IOException)
        {
            stream?.Dispose();
            return null;
        }
        catch
        {
            stream?.Dispose();
            throw;
        }
    }

    private static void ReleaseChildLock(FileStream? lockStream)
    {
        if (lockStream is null)
            return;

        try
        {
            lockStream.Dispose();
            TryDelete(LockFilePath);
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not release the driver transfer lock", exception);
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

    /// <summary>
    /// Starts a service-owned elevated driver backup whose lifecycle is independent of any
    /// form. Closing the panel or driver window does not cancel the transfer.
    /// </summary>
    internal static Task<DriverTransferResult> StartBackupAsync(string archivePath)
        => StartManagedTransferAsync(DriverTransferOperation.Backup, ExportArgument, archivePath);

    /// <summary>
    /// Starts a service-owned elevated driver restore from a zip archive, INF file, or folder.
    /// Closing the panel or driver window does not cancel the transfer.
    /// </summary>
    internal static Task<DriverTransferResult> StartRestoreAsync(string sourcePath)
        => StartManagedTransferAsync(DriverTransferOperation.Restore, ImportArgument, sourcePath);

    private static async Task<DriverTransferResult> StartManagedTransferAsync(
        DriverTransferOperation operation,
        string argument,
        string path)
    {
        var runId = Guid.NewGuid().ToString("N");
        var busyMessage = L.T(
            "Предыдущий перенос драйверов ещё выполняется. Дождитесь его завершения.",
            "A previous driver transfer is still running. Wait for it to finish.",
            "上一次驱动程序传输仍在运行，请等待其完成。");

        using var lease = MaintenanceGate.TryEnter();
        if (lease is null)
            return new DriverTransferResult(false, 0, false, MaintenanceGate.BusyMessage);

        // Check cross-process lock and active handle before claiming the in-process slot.
        if (HasActiveTransfer() || !StateTracker.TryBegin(runId, operation, path, out _))
            return new DriverTransferResult(false, 0, false, busyMessage);

        NotifyStateChanged();
        return await Task.Run(() => RunManagedTransferAsync(runId, argument, path)).ConfigureAwait(false);
    }

    private static async Task<DriverTransferResult> RunManagedTransferAsync(
        string runId,
        string argument,
        string path)
    {
        var resultPath = ResultPathFor(runId);
        var progressPath = ProgressPathFor(runId);
        TryDelete(resultPath);
        TryDelete(progressPath);
        var startedAtUtc = DateTime.UtcNow;
        Process? process = null;
        CancellationTokenSource? pollCts = null;
        Task? pollTask = null;

        try
        {
            var executable = Environment.ProcessPath
                ?? throw new InvalidOperationException(L.T(
                    "Не удалось определить путь к HonorMagicBookHelper.exe.",
                    "Could not determine the path to HonorMagicBookHelper.exe.",
                    "无法确定 HonorMagicBookHelper.exe 的路径。"));

            var startInfo = new ProcessStartInfo(executable)
            {
                UseShellExecute = true,
                Verb = "runas"
            };
            startInfo.ArgumentList.Add(argument);
            startInfo.ArgumentList.Add(path);
            startInfo.ArgumentList.Add(runId);

            AppLog.Info($"Starting elevated driver transfer: {argument} {path}");
            process = Process.Start(startInfo)
                ?? throw new InvalidOperationException(L.T(
                    "Не удалось запустить перенос драйверов.",
                    "Could not start the driver transfer.",
                    "无法启动驱动程序传输。"));

            lock (ActiveTransferLock)
                _activeTransferProcess = process;

            pollCts = new CancellationTokenSource();
            pollTask = PollProgressAsync(progressPath, runId, startedAtUtc, pollCts.Token);

            using var transferTimeout = new CancellationTokenSource(TimeSpan.FromMinutes(ParentSoftTimeoutMinutes));
            try
            {
                await process.WaitForExitAsync(transferTimeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                var timeoutResult = new DriverTransferResult(false, 0, false, L.T(
                    "Операция продолжается в фоне, результат обновится после завершения.",
                    "Still running in the background; the result will update when it finishes.",
                    "仍在后台继续处理，完成后会自动更新结果。"), IsInterim: true);
                // Keep polling and monitoring the live child until it exits so the UI receives its real outcome.
                if (StateTracker.TryMarkTimedOut(runId, timeoutResult, out _))
                    NotifyStateChanged();
                var trackedProcess = process;
                var trackedPollCts = pollCts;
                var trackedPollTask = pollTask;
                process = null;
                pollCts = null;
                pollTask = null;
                _ = WaitForProcessExitAndFinalizeAsync(
                    trackedProcess, trackedPollCts, trackedPollTask, runId, resultPath, progressPath, startedAtUtc);
                return timeoutResult;
            }

            var completedProcess = process;
            var completedPollCts = pollCts;
            var completedPollTask = pollTask;
            process = null;
            pollCts = null;
            pollTask = null;
            return await FinalizeProcessExitAsync(
                completedProcess, completedPollCts, completedPollTask, runId, resultPath, progressPath, startedAtUtc)
                .ConfigureAwait(false);
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode == 1223)
        {
            if (process is not null)
                ClearActiveTransfer(process);
            if (StateTracker.TryCancel(runId, DateTime.UtcNow, out _))
                NotifyStateChanged();
            throw new OperationCanceledException();
        }
        catch (Exception exception)
        {
            if (pollCts is not null && pollTask is not null)
                await StopPollingAsync(pollCts, pollTask).ConfigureAwait(false);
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

            AppLog.Error("Driver transfer failed", exception);
            var failure = new DriverTransferResult(false, 0, false, exception.Message);
            if (StateTracker.TryComplete(runId, failure, DateTime.UtcNow, out _))
                NotifyStateChanged();
            return failure;
        }
        finally
        {
            // Only clean up when ownership was not handed off to WaitForProcessExitAndFinalizeAsync.
            if (pollCts is not null)
            {
                pollCts.Dispose();
                TryDelete(progressPath);
            }
        }
    }

    private static async Task WaitForProcessExitAndFinalizeAsync(
        Process process,
        CancellationTokenSource pollCts,
        Task pollTask,
        string runId,
        string resultPath,
        string progressPath,
        DateTime startedAtUtc)
    {
        try
        {
            await process.WaitForExitAsync().ConfigureAwait(false);
            await FinalizeProcessExitAsync(process, pollCts, pollTask, runId, resultPath, progressPath, startedAtUtc)
                .ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            AppLog.Error("Background driver transfer monitoring failed", exception);
            await StopPollingAsync(pollCts, pollTask).ConfigureAwait(false);
            ClearActiveTransfer(process);
            var failure = new DriverTransferResult(false, 0, false, exception.Message);
            if (StateTracker.TryComplete(runId, failure, DateTime.UtcNow, out _))
                NotifyStateChanged();
            pollCts.Dispose();
            TryDelete(progressPath);
        }
    }

    private static async Task<DriverTransferResult> FinalizeProcessExitAsync(
        Process process,
        CancellationTokenSource pollCts,
        Task pollTask,
        string runId,
        string resultPath,
        string progressPath,
        DateTime startedAtUtc)
    {
        try
        {
            await StopPollingAsync(pollCts, pollTask).ConfigureAwait(false);
            var exitCode = process.ExitCode;
            var result = ReadResult(resultPath, startedAtUtc, exitCode) ?? new DriverTransferResult(false, 0, false, L.T(
                $"Перенос драйверов завершился с кодом {exitCode}.",
                $"The driver transfer exited with code {exitCode}.",
                $"驱动程序传输失败，退出代码 {exitCode}。"));
            ClearActiveTransfer(process);
            if (StateTracker.TryComplete(runId, result, DateTime.UtcNow, out _))
                NotifyStateChanged();
            return result;
        }
        finally
        {
            pollCts.Dispose();
            TryDelete(progressPath);
        }
    }

    private static async Task PollProgressAsync(
        string progressPath,
        string runId,
        DateTime startedAtUtc,
        CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                await Task.Delay(ProgressPollIntervalMilliseconds, cancellationToken).ConfigureAwait(false);
                var progress = ReadProgress(progressPath, startedAtUtc);
                if (progress is not null && StateTracker.TryUpdateProgress(runId, progress, out _))
                    NotifyStateChanged();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private static async Task StopPollingAsync(CancellationTokenSource pollCts, Task pollTask)
    {
        try
        {
            pollCts.Cancel();
            await pollTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            AppLog.Error("Driver transfer progress polling failed", exception);
        }
    }

    private static void NotifyStateChanged()
    {
        try
        {
            ActiveStateChanged?.Invoke();
        }
        catch (Exception exception)
        {
            AppLog.Error("Driver transfer state listener failed", exception);
        }
    }

    private static DriverTransferProgress? ReadProgress(string progressPath, DateTime startedAtUtc)
    {
        try
        {
            if (!File.Exists(progressPath))
                return null;
            if ((File.GetAttributes(progressPath) & FileAttributes.ReparsePoint) != 0)
            {
                AppLog.Error("Refusing driver transfer progress file because it is a reparse point");
                return null;
            }
            if (!HasTrustedFileSecurity(progressPath))
            {
                AppLog.Error("Refusing driver transfer progress file with untrusted owner or writable ACL");
                return null;
            }

            using var stream = new FileStream(progressPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var progress = JsonSerializer.Deserialize<DriverTransferProgress>(stream);
            return ShouldAcceptProgress(progress, startedAtUtc) ? progress : null;
        }
        catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException)
        {
            // Transient race with atomic replacement or file cleanup at exit.
            return null;
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not read driver transfer progress", exception);
            return null;
        }
    }

    private static DriverTransferResult? ReadResult(string resultPath, DateTime startedAtUtc, int processExitCode)
    {
        try
        {
            if (!File.Exists(resultPath))
                return null;
            if ((File.GetAttributes(resultPath) & FileAttributes.ReparsePoint) != 0)
            {
                AppLog.Error("Refusing driver transfer result file because it is a reparse point");
                return null;
            }
            if (!HasTrustedFileSecurity(resultPath))
            {
                AppLog.Error("Refusing driver transfer result file with untrusted owner or writable ACL");
                return null;
            }
            using var stream = File.OpenRead(resultPath);
            var result = JsonSerializer.Deserialize<DriverTransferResult>(stream);
            if (!ShouldAcceptResult(result, processExitCode, startedAtUtc))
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

    private static bool HasTrustedFileSecurity(string path)
    {
        try
        {
            var security = new FileInfo(path).GetAccessControl();
            var owner = security.GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
            if (!IsTrustedOwnerSid(owner))
                return false;

            foreach (FileSystemAccessRule rule in security.GetAccessRules(true, true, typeof(SecurityIdentifier)))
            {
                if (rule.AccessControlType != AccessControlType.Allow)
                    continue;
                if (rule.IdentityReference is not SecurityIdentifier sid
                    || IsTrustedOwnerSid(sid))
                    continue;
                if ((rule.FileSystemRights & (FileSystemRights.Write
                        | FileSystemRights.WriteData
                        | FileSystemRights.AppendData
                        | FileSystemRights.Delete
                        | FileSystemRights.ChangePermissions
                        | FileSystemRights.TakeOwnership)) != 0)
                    return false;
            }

            return true;
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not inspect driver transfer file ACL", exception);
            return false;
        }
    }

    /// <summary>Child process: dumps the driver store into a zip archive or a folder.</summary>
    internal static int Export(string? targetPath, string? runId = null)
    {
        if (string.IsNullOrWhiteSpace(targetPath))
            return 2;

        var validRunId = IsValidRunId(runId);
        var resultPath = validRunId ? ResultPathFor(runId!) : Path.Combine(ResultDirectory, "driver-transfer.json");
        var progressPath = validRunId ? ProgressPathFor(runId!) : null;
        FileStream? lockStream = null;
        string? staging = null;
        string? tempArchivePath = null;
        string? tempFolderPath = null;
        try
        {
            lockStream = TryAcquireChildLock();
            if (lockStream is null)
                return Fail(resultPath, L.T(
                    "Предыдущий перенос драйверов ещё выполняется. Дождитесь его завершения.",
                    "A previous driver transfer is still running. Wait for it to finish.",
                    "上一次驱动程序传输仍在运行，请等待其完成。"));

            var fullTarget = Path.TrimEndingDirectorySeparator(Path.GetFullPath(targetPath));
            var isZip = IsZipArchiveTarget(fullTarget);
            if (!isZip)
            {
                var validationError = ValidateExportFolderTarget(fullTarget);
                if (validationError is not null)
                    return Fail(resultPath, validationError);
                EnsureNoReparsePointsOnExistingAncestors(fullTarget);
            }

            TryWriteProgress(progressPath, new DriverTransferProgress(
                DriverTransferPhase.Preparing, 0, 0, null));

            var totalCount = ReadExportTotalCount();
            TryWriteProgress(progressPath, new DriverTransferProgress(
                DriverTransferPhase.Exporting, 0, totalCount, null));

            staging = CreateStagingDirectory("DriverExport");
            var (exitCode, output) = RunPnpUtilExportStreaming(staging, progressPath, totalCount);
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

            var files = Directory.GetFiles(staging, "*", SearchOption.AllDirectories);
            if (isZip)
            {
                var limitError = CheckZipExportFiles(files);
                if (limitError is not null)
                    return Fail(resultPath, limitError);

                var directory = Path.GetDirectoryName(fullTarget);
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);
                EnsureNoReparsePointsOnExistingAncestors(fullTarget);
                // CSB-06: use an unpredictable sibling temp name instead of deleting a predictable
                // "<archivePath>.tmp" path that another process could have pre-created.
                var targetDir = string.IsNullOrEmpty(directory) ? "." : directory;
                tempArchivePath = Path.Combine(targetDir, $".{Path.GetFileName(fullTarget)}.{Guid.NewGuid():N}.tmp");
                CreateFastZipFromDirectory(staging, files, tempArchivePath, progressPath);
                File.Move(tempArchivePath, fullTarget, overwrite: true);
                tempArchivePath = null;
            }
            else
            {
                var parentDir = Path.GetDirectoryName(fullTarget)
                    ?? throw new InvalidOperationException("Invalid backup folder path.");
                Directory.CreateDirectory(parentDir);
                EnsureNoReparsePointsOnExistingAncestors(fullTarget);
                var trimmedName = Path.GetFileName(fullTarget.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                tempFolderPath = Path.Combine(parentDir, $".{trimmedName}.{Guid.NewGuid():N}.tmp");
                CopyDirectoryWithInheritedAcl(staging, files, tempFolderPath, progressPath);
                // Move within the same parent so users keep normal inherited ACLs instead of
                // the Administrators-only DACL from %ProgramData%\HonorMagicBookHelper\Staging.
                Directory.Move(tempFolderPath, fullTarget);
                tempFolderPath = null;
            }

            AppLog.Info($"Exported {packages} driver package(s) to {fullTarget}");
            return Succeed(resultPath, packages, rebootRequired: false);
        }
        catch (Exception exception)
        {
            AppLog.Error("Driver export failed", exception);
            return Fail(resultPath, exception.Message);
        }
        finally
        {
            if (tempArchivePath is not null)
                TryDelete(tempArchivePath);
            if (tempFolderPath is not null)
                TryDeleteDirectory(tempFolderPath);
            if (staging is not null)
                TryDeleteDirectory(staging);
            if (progressPath is not null)
                TryDelete(progressPath);
            ReleaseChildLock(lockStream);
        }
    }

    private static string? CheckZipExportFiles(string[] files)
    {
        long totalBytes = 0;
        long maxEntryBytes = 0;
        foreach (var file in files)
        {
            var length = new FileInfo(file).Length;
            if (length > maxEntryBytes)
                maxEntryBytes = length;
            if (length > DriverArchive.DefaultMaxEntryBytes)
                return ValidateZipExportLimits(files.Length, totalBytes, maxEntryBytes);
            totalBytes = long.MaxValue - totalBytes < length ? long.MaxValue : totalBytes + length;
            if (totalBytes > DriverArchive.DefaultMaxTotalBytes)
                return ValidateZipExportLimits(files.Length, totalBytes, maxEntryBytes);
        }

        return ValidateZipExportLimits(files.Length, totalBytes, maxEntryBytes);
    }

    internal static void CreateFastZipFromDirectory(
        string sourceDirectory,
        string[] files,
        string tempArchivePath,
        string? progressPath = null)
    {
        TryWriteProgress(progressPath, new DriverTransferProgress(
            DriverTransferPhase.Packing, 0, files.Length, null));
        var startedTicks = Stopwatch.GetTimestamp();
        var maxTicks = (long)(Stopwatch.Frequency * TimeSpan.FromMinutes(FileLoopTimeoutMinutes).TotalSeconds);
        var lastWriteTicks = 0L;
        var minWriteTicks = (long)(Stopwatch.Frequency * (ProgressWriteIntervalMilliseconds / 1000d));
        using var zipStream = new FileStream(tempArchivePath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var archive = new ZipArchive(zipStream, ZipArchiveMode.Create);
        for (var index = 0; index < files.Length; index++)
        {
            CheckFileLoopTimeout(startedTicks, maxTicks);
            var file = files[index];
            var entryName = Path.GetRelativePath(sourceDirectory, file).Replace('\\', '/');
            archive.CreateEntryFromFile(file, entryName, CompressionLevel.Fastest);
            ReportFileLoopProgress(progressPath, DriverTransferPhase.Packing, index + 1, files.Length,
                ref lastWriteTicks, minWriteTicks);
        }
    }

    private static void CopyDirectoryWithInheritedAcl(
        string sourceDirectory,
        string[] files,
        string destinationDirectory,
        string? progressPath)
    {
        TryWriteProgress(progressPath, new DriverTransferProgress(
            DriverTransferPhase.Saving, 0, files.Length, null));
        Directory.CreateDirectory(destinationDirectory);
        var startedTicks = Stopwatch.GetTimestamp();
        var maxTicks = (long)(Stopwatch.Frequency * TimeSpan.FromMinutes(FileLoopTimeoutMinutes).TotalSeconds);
        var lastWriteTicks = 0L;
        var minWriteTicks = (long)(Stopwatch.Frequency * (ProgressWriteIntervalMilliseconds / 1000d));
        for (var index = 0; index < files.Length; index++)
        {
            CheckFileLoopTimeout(startedTicks, maxTicks);
            var sourceFile = files[index];
            var relative = Path.GetRelativePath(sourceDirectory, sourceFile);
            var targetFile = Path.Combine(destinationDirectory, relative);
            var targetParent = Path.GetDirectoryName(targetFile)!;
            Directory.CreateDirectory(targetParent);
            DriverArchive.EnsureNoReparsePoints(destinationDirectory, targetFile);
            using var source = new FileStream(sourceFile, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var destination = new FileStream(targetFile, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            source.CopyTo(destination, 81920);
            ReportFileLoopProgress(progressPath, DriverTransferPhase.Saving, index + 1, files.Length,
                ref lastWriteTicks, minWriteTicks);
        }
    }

    private static void CheckFileLoopTimeout(long startedTicks, long maxTicks)
    {
        if (Stopwatch.GetTimestamp() - startedTicks > maxTicks)
            throw new TimeoutException(L.T(
                "Запись резервной копии заняла слишком много времени.",
                "Writing the driver backup took too long.",
                "写入驱动备份耗时过长，已停止。"));
    }

    private static void ReportFileLoopProgress(
        string? progressPath,
        DriverTransferPhase phase,
        int processed,
        int total,
        ref long lastWriteTicks,
        long minWriteTicks)
    {
        if (progressPath is null)
            return;

        var nowTicks = Stopwatch.GetTimestamp();
        if (lastWriteTicks != 0 && nowTicks - lastWriteTicks < minWriteTicks && processed < total)
            return;

        lastWriteTicks = nowTicks;
        TryWriteProgress(progressPath, new DriverTransferProgress(phase, processed, total, null));
    }

    private static void EnsureNoReparsePointsOnExistingAncestors(string fullTarget)
    {
        var current = fullTarget.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var root = Path.GetPathRoot(current)?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        while (!string.IsNullOrEmpty(current)
               && !string.Equals(current, root, StringComparison.OrdinalIgnoreCase))
        {
            if ((File.Exists(current) || Directory.Exists(current))
                && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException($"Refusing to write through a reparse point: {current}");
            current = Path.GetDirectoryName(current);
        }
    }

    private static int ReadExportTotalCount()
    {
        try
        {
            var (exitCode, output) = RunPnpUtil(EnumDriversTimeoutMinutes, "/enum-drivers");
            return exitCode == 0 ? CountUniqueOemInfs(output) : 0;
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not count third-party drivers before export", exception);
            return 0;
        }
    }

    /// <summary>Child process: restores drivers from an archive, a folder or a single inf.</summary>
    internal static int Import(string? sourcePath, string? runId = null)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
            return 2;

        var validRunId = IsValidRunId(runId);
        var resultPath = validRunId ? ResultPathFor(runId!) : Path.Combine(ResultDirectory, "driver-transfer.json");
        var progressPath = validRunId ? ProgressPathFor(runId!) : null;
        FileStream? lockStream = null;
        string? staging = null;
        try
        {
            lockStream = TryAcquireChildLock();
            if (lockStream is null)
                return Fail(resultPath, L.T(
                    "Предыдущий перенос драйверов ещё выполняется. Дождитесь его завершения.",
                    "A previous driver transfer is still running. Wait for it to finish.",
                    "上一次驱动程序传输仍在运行，请等待其完成。"));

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
                    TryWriteProgress(progressPath, new DriverTransferProgress(
                        DriverTransferPhase.Extracting, 0, 0, null));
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

            TryWriteProgress(progressPath, new DriverTransferProgress(
                DriverTransferPhase.Installing, 0, packages, null));

            var (exitCode, output) = RunPnpUtil(PnpUtilTimeoutMinutes, arguments);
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
            if (progressPath is not null)
                TryDelete(progressPath);
            ReleaseChildLock(lockStream);
        }
    }

    private static (int ExitCode, string Output) RunPnpUtil(int timeoutMinutes, params string[] arguments)
    {
        var startInfo = CreatePnpUtilStartInfo(arguments);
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
        if (!process.WaitForExit((int)TimeSpan.FromMinutes(timeoutMinutes).TotalMilliseconds))
        {
            KillProcessTree(process);
            AppLog.Error("pnputil did not finish in time");
            return (-1, "pnputil timed out");
        }
        AppLog.Info($"pnputil finished with code {process.ExitCode}");
        return (process.ExitCode, standardOutput.GetAwaiter().GetResult() + standardError.GetAwaiter().GetResult());
    }

    private static (int ExitCode, string Output) RunPnpUtilExportStreaming(
        string staging,
        string? progressPath,
        int totalCount)
    {
        string[] arguments = ["/export-driver", "*", staging];
        var startInfo = CreatePnpUtilStartInfo(arguments);
        AppLog.Info($"Running pnputil {string.Join(' ', arguments)}");
        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException(L.T(
                "Не удалось запустить pnputil.",
                "Could not start pnputil.",
                "无法启动 pnputil。"));

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var tail = new Queue<string>(3);
        var lastWriteTicks = 0L;
        var minWriteTicks = (long)(Stopwatch.Frequency * (ProgressWriteIntervalMilliseconds / 1000d));

        var errorTask = process.StandardError.ReadToEndAsync();
        var outputTask = Task.Run(async () =>
        {
            while (await process.StandardOutput.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                var trimmed = line.Trim();
                if (trimmed.Length > 0)
                {
                    if (tail.Count == 3)
                        tail.Dequeue();
                    tail.Enqueue(trimmed);
                }

                if (!TryParseOemInfLine(line, out var oemInf, out var originalInf) || !seen.Add(oemInf))
                    continue;

                if (progressPath is null)
                    continue;

                var nowTicks = Stopwatch.GetTimestamp();
                var processed = seen.Count;
                if (lastWriteTicks != 0
                    && nowTicks - lastWriteTicks < minWriteTicks
                    && (totalCount <= 0 || processed < totalCount))
                    continue;

                lastWriteTicks = nowTicks;
                TryWriteProgress(progressPath, new DriverTransferProgress(
                    DriverTransferPhase.Exporting, processed, totalCount, originalInf ?? oemInf));
            }
        });

        var timedOut = !process.WaitForExit((int)TimeSpan.FromMinutes(PnpUtilTimeoutMinutes).TotalMilliseconds);
        if (timedOut)
        {
            KillProcessTree(process);
            AppLog.Error("pnputil did not finish in time");
        }

        // Observe both stream readers after exit/kill so pipe errors never go unobserved.
        var errorText = string.Empty;
        var tailText = string.Empty;
        try
        {
            if (outputTask.Wait(TimeSpan.FromSeconds(5)))
                tailText = string.Join('\n', tail);
        }
        catch (Exception exception) { AppLog.Error("Reading pnputil output stream failed", exception); }
        try
        {
            if (errorTask.Wait(TimeSpan.FromSeconds(5)))
                errorText = errorTask.Result;
        }
        catch (Exception exception) { AppLog.Error("Reading pnputil error stream failed", exception); }

        if (timedOut)
            return (-1, "pnputil timed out");

        AppLog.Info($"pnputil finished with code {process.ExitCode}");
        return (process.ExitCode, string.IsNullOrEmpty(errorText) ? tailText : tailText + "\n" + errorText);
    }

    private static ProcessStartInfo CreatePnpUtilStartInfo(string[] arguments)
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
        return startInfo;
    }

    private static void KillProcessTree(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not stop the hung pnputil process", exception);
        }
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

    private static void TryWriteProgress(string? progressPath, DriverTransferProgress progress)
    {
        if (string.IsNullOrEmpty(progressPath))
            return;

        string? tempPath = null;
        try
        {
            EnsureProtectedDirectory(ResultDirectory, allowUsersRead: true);
            if (File.Exists(progressPath)
                && (File.GetAttributes(progressPath) & FileAttributes.ReparsePoint) != 0)
            {
                AppLog.Error("Refusing to write driver transfer progress through a reparse point");
                return;
            }

            tempPath = Path.Combine(ResultDirectory, $".{Path.GetFileName(progressPath)}.{Guid.NewGuid():N}.tmp");
            using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, progress with { WrittenAtUtc = DateTime.UtcNow });
                stream.Flush(flushToDisk: true);
            }
            ApplyProtectedFileAcl(tempPath, allowUsersRead: true);
            File.Move(tempPath, progressPath, overwrite: true);
            tempPath = null;
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not write driver transfer progress", exception);
        }
        finally
        {
            if (tempPath is not null)
                TryDelete(tempPath);
        }
    }

    private static bool WriteResult(string resultPath, DriverTransferResult result)
    {
        try
        {
            EnsureProtectedDirectory(ResultDirectory, allowUsersRead: true);
            if (File.Exists(resultPath)
                && (File.GetAttributes(resultPath) & FileAttributes.ReparsePoint) != 0)
            {
                AppLog.Error("Refusing to write driver transfer result through a reparse point");
                return false;
            }
            using var stream = File.Create(resultPath);
            JsonSerializer.Serialize(stream, result with { WrittenAtUtc = DateTime.UtcNow });
            stream.Flush(flushToDisk: true);
            ApplyProtectedFileAcl(resultPath, allowUsersRead: true);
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
        EnsureProtectedDirectory(ResultDirectory, allowUsersRead: true);
        EnsureProtectedDirectory(StagingRoot, allowUsersRead: false);
        var path = Path.Combine(StagingRoot, $"{name}-{Guid.NewGuid():N}");
        EnsureProtectedDirectory(path, allowUsersRead: false);
        DriverArchive.EnsureNoReparsePoints(ResultDirectory, path);
        return path;
    }

    private static void EnsureProtectedDirectory(string path, bool allowUsersRead)
    {
        var security = new DirectorySecurity();
        security.SetOwner(AdministratorsSid);
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(new FileSystemAccessRule(
            SystemSid,
            FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None,
            AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(
            AdministratorsSid,
            FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None,
            AccessControlType.Allow));
        if (allowUsersRead)
        {
            security.AddAccessRule(new FileSystemAccessRule(
                UsersSid,
                FileSystemRights.ReadAndExecute,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));
        }

        if (Directory.Exists(path))
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException($"Refusing to use reparse point directory: {path}");

            var info = new DirectoryInfo(path);
            var owner = info.GetAccessControl().GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
            if (!IsTrustedOwnerSid(owner))
                throw new InvalidOperationException($"Refusing to reuse directory with untrusted owner ({owner?.Value}): {path}");

            info.SetAccessControl(security);
            return;
        }

        var created = new DirectoryInfo(path);
        created.Create(security);
    }

    private static void ApplyProtectedFileAcl(string path, bool allowUsersRead)
    {
        var security = new FileSecurity();
        security.SetOwner(AdministratorsSid);
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(new FileSystemAccessRule(
            SystemSid, FileSystemRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(
            AdministratorsSid, FileSystemRights.FullControl, AccessControlType.Allow));
        if (allowUsersRead)
        {
            security.AddAccessRule(new FileSystemAccessRule(
                UsersSid, FileSystemRights.Read, AccessControlType.Allow));
        }

        new FileInfo(path).SetAccessControl(security);
    }

    /// <summary>
    /// Removes the shared ProgramData transfer result, progress, and lock files plus the
    /// elevated temp staging directory during uninstall cleanup.
    /// </summary>
    internal static bool CleanupProgramData()
    {
        if (HasActiveTransfer())
        {
            AppLog.Info("Skipping ProgramData cleanup because a driver transfer is still active");
            return false;
        }

        var ok = true;
        try
        {
            if (Directory.Exists(ResultDirectory))
            {
                if (Directory.Exists(StagingRoot))
                    Directory.Delete(StagingRoot, recursive: true);
                foreach (var file in Directory.EnumerateFiles(ResultDirectory, "driver-transfer*.json"))
                    File.Delete(file);
                foreach (var file in Directory.EnumerateFiles(ResultDirectory, ".driver-transfer-progress-*.tmp"))
                    File.Delete(file);
                if (File.Exists(LockFilePath))
                    File.Delete(LockFilePath);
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
            // The elevated child writes result and progress files under ProgramData; an unelevated
            // parent may lack delete rights and each run uses its own GUID file name.
        }
        catch (Exception exception) { AppLog.Error($"Could not delete {path}", exception); }
    }

    private static void TryDeleteDirectory(string path)
    {
        try { Directory.Delete(path, recursive: true); }
        catch (Exception exception) { AppLog.Error($"Could not delete {path}", exception); }
    }
}
