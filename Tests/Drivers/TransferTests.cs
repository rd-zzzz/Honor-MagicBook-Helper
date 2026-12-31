namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static void VerifyDriverTransferProgressAndState()
    {
        // Language-independent published/original INF line parsing (EN / ZH / RU / edge cases).
        Assert(DriverTransferService.TryParseOemInfLine(
            "Exporting driver package:   oem12.inf (igdlh64.inf)", out var enOem, out var enOrig),
            "EN export line parsed");
        AssertEqual(enOem, "oem12.inf", "EN oem name");
        AssertEqual(enOrig, "igdlh64.inf", "EN original name");

        Assert(DriverTransferService.TryParseOemInfLine(
            "正在导出驱动程序包:   OEM7.INF (rtkvhd64.inf)", out var zhOem, out var zhOrig),
            "ZH export line parsed");
        AssertEqual(zhOem, "oem7.inf", "ZH oem name normalized to lowercase");
        AssertEqual(zhOrig, "rtkvhd64.inf", "ZH original name");

        Assert(DriverTransferService.TryParseOemInfLine(
            "Экспорт пакета драйвера:   oem103.inf (heci.inf)", out var ruOem, out var ruOrig),
            "RU export line parsed");
        AssertEqual(ruOem, "oem103.inf", "RU oem name");
        AssertEqual(ruOrig, "heci.inf", "RU original name");

        Assert(DriverTransferService.TryParseOemInfLine(
            "Published Name:     oem5.inf", out var bareOem, out var bareOrig),
            "line without original INF parsed");
        AssertEqual(bareOem, "oem5.inf", "bare oem name");
        AssertEqual(bareOrig, (string?)null, "bare line has null original name");

        Assert(!DriverTransferService.TryParseOemInfLine("Original Name: igdlh64.inf", out _, out _),
            "original-only line rejected");
        Assert(!DriverTransferService.TryParseOemInfLine("myoem12.inf (foo.inf)", out _, out _),
            "prefixed non-oem token rejected");
        Assert(!DriverTransferService.TryParseOemInfLine("oem12.inf.bak", out _, out _),
            "backup suffix token rejected");
        Assert(!DriverTransferService.TryParseOemInfLine("oemabc.inf", out _, out _),
            "non-numeric oem token rejected");
        Assert(!DriverTransferService.TryParseOemInfLine("   ", out _, out _),
            "blank line rejected");

        // Deduplicated count across /enum-drivers output.
        var enumOutput = string.Join('\n',
        [
            "Microsoft PnP Utility",
            "Published Name:     oem1.inf",
            "Original Name:      chipset.inf",
            "发布名称:           oem2.inf",
            "原始名称:           igdlh64.inf",
            "Опубликованное имя: OEM1.INF",
            "Исходное имя:       chipset.inf",
            "Exporting driver package: oem10.inf (audio.inf)"
        ]);
        AssertEqual(DriverTransferService.CountUniqueOemInfs(enumOutput), 3, "unique oem count");
        AssertEqual(DriverTransferService.CountUniqueOemInfs(""), 0, "empty enum output yields 0");

        // Percent mapping reserves 90..100 for archive packing.
        AssertEqual(DriverTransferService.ComputeBackupPercent(DriverTransferPhase.Preparing, 0, 10), (int?)null,
            "preparing percent is indeterminate");
        AssertEqual(DriverTransferService.ComputeBackupPercent(DriverTransferPhase.Exporting, 0, 10), (int?)null,
            "exporting 0 processed is indeterminate");
        AssertEqual(DriverTransferService.ComputeBackupPercent(DriverTransferPhase.Exporting, 5, 0), (int?)null,
            "exporting unknown total is indeterminate");
        AssertEqual(DriverTransferService.ComputeBackupPercent(DriverTransferPhase.Exporting, 1, 1000), (int?)1,
            "exporting positive progress clamps floor to 1");
        AssertEqual(DriverTransferService.ComputeBackupPercent(DriverTransferPhase.Exporting, 5, 10), (int?)45,
            "exporting half maps to 45");
        AssertEqual(DriverTransferService.ComputeBackupPercent(DriverTransferPhase.Exporting, 15, 10), (int?)90,
            "exporting overflow caps at 90");
        AssertEqual(DriverTransferService.ComputeBackupPercent(DriverTransferPhase.Packing, 0, 10), (int?)90,
            "packing 0/N starts at 90 without regressing");
        AssertEqual(DriverTransferService.ComputeBackupPercent(DriverTransferPhase.Packing, 0, 0), (int?)95,
            "packing with unknown total falls back to 95");
        AssertEqual(DriverTransferService.ComputeBackupPercent(DriverTransferPhase.Packing, 5, 10), (int?)95,
            "packing half maps to 95");
        AssertEqual(DriverTransferService.ComputeBackupPercent(DriverTransferPhase.Packing, 10, 10), (int?)99,
            "packing completion maps to 99");
        AssertEqual(DriverTransferService.ComputeBackupPercent(DriverTransferPhase.Saving, 1, 100), (int?)90,
            "saving start maps to 90");
        AssertEqual(DriverTransferService.ComputeBackupPercent(DriverTransferPhase.Saving, 100, 100), (int?)99,
            "saving completion maps to 99");
        AssertEqual(DriverTransferService.ComputeBackupPercent(DriverTransferPhase.Installing, 1, 2), (int?)null,
            "installing stays indeterminate");

        Assert(DriverTransferService.IsZipArchiveTarget(@"C:\drivers.zip"), "zip extension detected");
        Assert(DriverTransferService.IsZipArchiveTarget(@"C:\DRIVERS.ZIP"), "ZIP extension case-insensitive");
        Assert(!DriverTransferService.IsZipArchiveTarget(@"C:\drivers-backup"), "folder path is not zip");
        Assert(DriverTransferService.ValidateExportFolderTarget(@"C:\") is not null, "drive root rejected");
        Assert(DriverTransferService.ValidateExportFolderTarget(@"C:\backup-new-nonexistent") is null,
            "new non-root folder accepted");
        var existingPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            @"D:\Backup\ZQC-P-drivers-2026-12-30",
            @"D:\Backup\ZQC-P-drivers-2026-12-30-2"
        };
        AssertEqual(
            DriverTransferDialogs.ResolveUniqueBackupFolder(
                @"D:\Backup", "ZQC-P-drivers-2026-12-30", existingPaths.Contains),
            @"D:\Backup\ZQC-P-drivers-2026-12-30-3",
            "unique backup folder skips existing suffixes");

        // Progress payload validation.
        var started = new DateTime(2026, 12, 30, 10, 0, 0, DateTimeKind.Utc);
        Assert(DriverTransferService.ShouldAcceptProgress(
            new DriverTransferProgress(DriverTransferPhase.Exporting, 2, 10, "a.inf", started), started),
            "progress written at start accepted");
        Assert(!DriverTransferService.ShouldAcceptProgress(
            new DriverTransferProgress(DriverTransferPhase.Exporting, 2, 10, "a.inf", started.AddMilliseconds(-1)), started),
            "stale progress rejected");
        Assert(!DriverTransferService.ShouldAcceptProgress(
            new DriverTransferProgress(DriverTransferPhase.Exporting, -1, 10, "a.inf", started), started),
            "negative processed rejected");
        Assert(!DriverTransferService.ShouldAcceptProgress(
            new DriverTransferProgress(DriverTransferPhase.Exporting, 1, -2, "a.inf", started), started),
            "negative total rejected");
        Assert(!DriverTransferService.ShouldAcceptProgress(
            new DriverTransferProgress((DriverTransferPhase)999, 1, 2, "a.inf", started), started),
            "unknown phase rejected");
        Assert(!DriverTransferService.ShouldAcceptProgress(null, started), "null progress rejected");

        // Multi-step lifecycle state machine: idle -> preparing -> exporting -> packing -> complete,
        // overlap rejection, stale-run rejection, failure, and cancel.
        var tracker = new DriverTransferService.TransferStateTracker();
        Assert(!tracker.Snapshot.IsActive && tracker.Snapshot.Phase == DriverTransferPhase.Idle, "initial idle");

        Assert(tracker.TryBegin("run1", DriverTransferOperation.Backup, @"C:\backup.zip", out var snap),
            "begin run1 succeeds");
        Assert(snap.IsActive && snap.Phase == DriverTransferPhase.Preparing && snap.Percent is null,
            "begin enters preparing");
        Assert(!tracker.TryBegin("run2", DriverTransferOperation.Restore, @"C:\other.zip", out _),
            "overlapping start rejected");
        Assert(!tracker.TryUpdateProgress("run2",
            new DriverTransferProgress(DriverTransferPhase.Exporting, 3, 10, "wrong.inf", started), out _),
            "stale run progress ignored");

        Assert(tracker.TryUpdateProgress("run1",
            new DriverTransferProgress(DriverTransferPhase.Exporting, 4, 10, "igdlh64.inf", started), out snap),
            "exporting progress accepted");
        AssertEqual(snap.Percent, (int?)36, "4/10 exporting percent");
        AssertEqual(snap.CurrentPackage, "igdlh64.inf", "current package captured");

        // Out-of-order lower processed count does not regress bar or count.
        tracker.TryUpdateProgress("run1",
            new DriverTransferProgress(DriverTransferPhase.Exporting, 2, 10, "older.inf", started), out _);
        AssertEqual(tracker.Snapshot.ProcessedCount, 4, "processed count monotonic");
        AssertEqual(tracker.Snapshot.Percent, (int?)36, "percent monotonic");

        Assert(tracker.TryUpdateProgress("run1",
            new DriverTransferProgress(DriverTransferPhase.Packing, 100, 200, "ignored.inf", started), out snap),
            "packing update accepted");
        AssertEqual(snap.ProcessedCount, 100, "phase transition resets processed count for file loop");
        AssertEqual(snap.TotalCount, 200, "phase transition updates total count for file loop");
        AssertEqual(snap.Percent, (int?)95, "packing half percent");
        AssertEqual(snap.CurrentPackage, (string?)null, "packing clears package name");

        Assert(!tracker.TryComplete("run2", new DriverTransferResult(true, 10, false, null), started, out _),
            "wrong runId completion rejected");
        Assert(tracker.TryComplete("run1", new DriverTransferResult(true, 10, false, null), started, out snap),
            "run1 completes");
        Assert(!snap.IsActive && snap.Percent == 100 && snap.LastResult?.PackageCount == 10,
            "completed backup snapshot");
        Assert(!tracker.TryUpdateProgress("run1",
            new DriverTransferProgress(DriverTransferPhase.Exporting, 5, 10, "late.inf", started), out _),
            "late progress after complete ignored");

        // Failure then cancel transitions.
        Assert(tracker.TryBegin("run3", DriverTransferOperation.Restore, @"C:\drv", out _),
            "begin restore after completion succeeds");
        Assert(tracker.TryUpdateProgress("run3",
            new DriverTransferProgress(DriverTransferPhase.Installing, 0, 5, null, started), out snap),
            "restore installing update accepted");
        AssertEqual(snap.Percent, (int?)null, "restore stays indeterminate");
        Assert(tracker.TryComplete("run3", new DriverTransferResult(false, 0, false, "boom"), started, out snap),
            "restore failure completes");
        Assert(!snap.IsActive && snap.LastResult is { Succeeded: false, Error: "boom" } && !snap.LastCancelled,
            "failed snapshot recorded");

        Assert(tracker.TryBegin("run4", DriverTransferOperation.Backup, @"C:\cancel.zip", out _),
            "begin run4 succeeds");
        Assert(tracker.TryCancel("run4", started, out snap), "run4 cancels");
        Assert(!snap.IsActive && snap.LastCancelled && snap.LastResult is null && snap.Percent is null,
            "cancelled snapshot recorded");

        // Soft timeout keeps tracking the live child until final exit.
        var timeoutResult = new DriverTransferResult(false, 0, false, "still running");
        Assert(tracker.TryBegin("run5", DriverTransferOperation.Backup, @"C:\slow.zip", out _),
            "begin run5 succeeds");
        Assert(tracker.TryMarkTimedOut("run5", timeoutResult, out snap), "run5 enters background tracking");
        Assert(!snap.IsActive && snap.StillRunningInBackground && snap.Percent is null,
            "timed-out snapshot marks background tracking");
        Assert(!tracker.TryBegin("run6", DriverTransferOperation.Restore, @"C:\other", out _),
            "new transfer rejected while background run active");
        Assert(tracker.TryUpdateProgress("run5",
            new DriverTransferProgress(DriverTransferPhase.Saving, 5, 10, null, started), out snap),
            "background run still accepts live progress");
        AssertEqual(snap.ProcessedCount, 5, "background progress count updated");
        Assert(tracker.TryComplete("run5", new DriverTransferResult(true, 12, false, null), started, out snap),
            "background run finalizes on real exit");
        Assert(!snap.IsActive && !snap.StillRunningInBackground && snap.Percent == 100 && snap.LastResult?.Succeeded == true,
            "finalized background snapshot reflects success");
        Assert(tracker.TryBegin("run6", DriverTransferOperation.Restore, @"C:\other", out _),
            "new transfer allowed after background run finalizes");

        // Cache reuse is invalidated when restore generation advances.
        Assert(DriverManagerForm.ShouldReuseUpdateCheckCache(
            force: false, taskCompletedSuccessfully: true, cachedRestoreVersion: 2, currentRestoreVersion: 2),
            "cache reused when restore version matches");
        Assert(!DriverManagerForm.ShouldReuseUpdateCheckCache(
            force: false, taskCompletedSuccessfully: true, cachedRestoreVersion: 2, currentRestoreVersion: 3),
            "cache invalidated after restore succeeds");
        Assert(!DriverManagerForm.ShouldReuseUpdateCheckCache(
            force: true, taskCompletedSuccessfully: true, cachedRestoreVersion: 2, currentRestoreVersion: 2),
            "forced scan bypasses cache");

        // A busy window may not observe any intermediate transfer notifications.
        var beforeRestore = tracker.Snapshot.RestoreVersion;
        var restored = new DriverTransferResult(true, 12, true, null);
        Assert(tracker.TryComplete("run6", restored, started, out var restoredSnap), "first restore succeeds");
        var firstRead = restoredSnap.RestoreVersion;
        AssertEqual(firstRead, beforeRestore + 1, "one generation per successful restore");
        Assert(tracker.TryBegin("backup", DriverTransferOperation.Backup, "backup.zip", out snap),
            "backup follows restore");
        Assert(!DriverManagerForm.CanApplyInventory(firstRead, snap), "busy inventory is deferred");
        Assert(DriverManagerForm.CanShowInitialInventory(firstRead, snap) &&
            !DriverManagerForm.CanShowInitialInventory(beforeRestore, snap),
            "backup allows current read-only rows but not stale initial rows");
        Assert(tracker.TryComplete("backup", new DriverTransferResult(true, 4, false, null), started, out snap),
            "backup replaces the visible result");
        Assert(snap.RestoreVersion == firstRead && snap.RestartPending &&
            !DriverManagerForm.CanApplyInventory(beforeRestore, snap), "backup preserves pending refresh and restart");
        Assert(tracker.TryBegin("cancel", DriverTransferOperation.Restore, "drv", out _) &&
            tracker.TryCancel("cancel", started, out snap), "cancel a later restore");
        Assert(tracker.TryBegin("failed", DriverTransferOperation.Restore, "drv", out _) &&
            tracker.TryComplete("failed", new DriverTransferResult(false, 0, false, "failed"), started, out snap),
            "failed restore follows cancellation");
        Assert(snap.RestoreVersion == firstRead && snap.RestartPending, "cancel and failure retain last success");
        Assert(tracker.TryBegin("again", DriverTransferOperation.Restore, "drv", out _) &&
            tracker.TryMarkTimedOut("again", timeoutResult, out snap), "second restore continues in background");
        Assert(!DriverManagerForm.CanApplyInventory(firstRead, snap) &&
            !DriverManagerForm.CanShowInitialInventory(firstRead, snap), "background restore blocks inventory");
        Assert(tracker.TryComplete("again", restored with { RebootRequired = false }, started, out snap),
            "second restore completes");
        Assert(snap.RestoreVersion == firstRead + 1 && snap.RestartPending,
            "later restore preserves earlier restart request");
        Assert(DriverManagerForm.CanApplyInventory(snap.RestoreVersion, snap) &&
            !DriverManagerForm.CanApplyInventory(firstRead, snap) &&
            !DriverManagerForm.CanApplyInventory(beforeRestore, snap),
            "late first refresh and initial list cannot replace second restore inventory");
        Assert(!DriverManagerForm.ShouldShowScanStatus(true, false) &&
            !DriverManagerForm.ShouldShowScanStatus(false, true) &&
            DriverManagerForm.ShouldShowScanStatus(false, false),
            "automatic scan preserves transfer result and progress until user refresh");

        // Restore completion copy avoids claiming every source INF was newly installed (without touching HKCU language).
        var zhStatus = DriverTransferService.FormatStatus(restoredSnap, static (_, _, zh) => zh);
        Assert(zhStatus.Contains("恢复处理", StringComparison.Ordinal) && !zhStatus.Contains("已安装", StringComparison.Ordinal),
            $"ZH restore copy reflects processed count: {zhStatus}");

        var enStatus = DriverTransferService.FormatStatus(restoredSnap, static (_, en, _) => en);
        Assert(enStatus.Contains("Processed 12", StringComparison.Ordinal) && !enStatus.Contains("Installed 12", StringComparison.Ordinal),
            $"EN restore copy reflects processed count: {enStatus}");

        var ruStatus = DriverTransferService.FormatStatus(restoredSnap, static (ru, _, _) => ru);
        Assert(ruStatus.Contains("Обработано пакетов драйверов: 12", StringComparison.Ordinal)
            && !ruStatus.Contains("Установлено", StringComparison.Ordinal),
            $"RU restore copy reflects processed count: {ruStatus}");
    }

    private static void VerifyDriverZipLimitsAndRoundTrip()
    {
        // Export limits match DriverArchive restore limits exactly.
        Assert(DriverTransferService.ValidateZipExportLimits(
            DriverArchive.DefaultMaxEntries, DriverArchive.DefaultMaxTotalBytes, DriverArchive.DefaultMaxEntryBytes) is null,
            "exact restore limits allowed");
        Assert(DriverTransferService.ValidateZipExportLimits(
            DriverArchive.DefaultMaxEntries + 1, 1024, 1024) is not null,
            "excess entry count rejected");
        Assert(DriverTransferService.ValidateZipExportLimits(
            1, DriverArchive.DefaultMaxEntryBytes + 1, DriverArchive.DefaultMaxEntryBytes + 1) is not null,
            "oversized single file rejected");
        Assert(DriverTransferService.ValidateZipExportLimits(
            10, DriverArchive.DefaultMaxTotalBytes + 1, 1024) is not null,
            "oversized total archive rejected");

        // GUI zip picker rejects non-.zip custom extensions instead of silently creating a folder backup.
        Assert(DriverTransferDialogs.IsAllowedZipArchiveSelection(@"C:\backup\drivers.zip"), "lowercase .zip allowed");
        Assert(DriverTransferDialogs.IsAllowedZipArchiveSelection(@"C:\backup\drivers.ZIP"), "uppercase .ZIP allowed");
        Assert(!DriverTransferDialogs.IsAllowedZipArchiveSelection(@"C:\backup\drivers.bak"), ".bak rejected");
        Assert(!DriverTransferDialogs.IsAllowedZipArchiveSelection(@"C:\backup\drivers"), "extensionless rejected");
        Assert(!DriverTransferDialogs.IsAllowedZipArchiveSelection("   "), "blank path rejected");

        // Real Fastest zip -> DriverArchive.Extract round-trip.
        var root = Path.Combine(Path.GetTempPath(), $"HmbZipRoundTrip_{Guid.NewGuid():N}");
        var src = Path.Combine(root, "src");
        var sub = Path.Combine(src, "pkg.inf_amd64_1");
        var dst = Path.Combine(root, "dst");
        var zipPath = Path.Combine(root, "backup.zip");
        try
        {
            Directory.CreateDirectory(sub);
            var infPath = Path.Combine(sub, "test.inf");
            var binPath = Path.Combine(sub, "firmware.bin");
            var infText = "[Version]\r\nSignature=\"$WINDOWS NT$\"\r\n";
            var binBytes = new byte[4096];
            new Random(42).NextBytes(binBytes);
            File.WriteAllText(infPath, infText);
            File.WriteAllBytes(binPath, binBytes);

            var files = Directory.GetFiles(src, "*", SearchOption.AllDirectories);
            DriverTransferService.CreateFastZipFromDirectory(src, files, zipPath);
            DriverArchive.Extract(zipPath, dst);

            var restoredInf = Path.Combine(dst, "pkg.inf_amd64_1", "test.inf");
            var restoredBin = Path.Combine(dst, "pkg.inf_amd64_1", "firmware.bin");
            AssertEqual(File.ReadAllText(restoredInf), infText, "INF content round-trips");
            Assert(File.ReadAllBytes(restoredBin).SequenceEqual(binBytes), "binary content round-trips");
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }
}
