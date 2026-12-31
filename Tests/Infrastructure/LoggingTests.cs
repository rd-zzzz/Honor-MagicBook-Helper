namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static void VerifyLogIsolation()
    {
        var expected = Path.Combine(AppContext.BaseDirectory, "logs", "HonorMagicBookHelper.log");
        AssertEqual(AppLog.FilePath, expected, "verification writes logs inside its temporary build");
        const string marker = "Verification log isolation marker";
        AppLog.Info(marker);
        Assert(File.ReadAllText(expected).Contains(marker, StringComparison.Ordinal),
            "production logger wrote the marker to the isolated log");
    }

    private static void VerifyRotationRollback()
    {
        // failed rotation rolls back .rotating to active log and preserves existing history.
        var logDir = Path.Combine(Path.GetTempPath(), "HonorLogRotate_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logDir);
        try
        {
            var logFile = Path.Combine(logDir, "app.log");
            var log1 = logFile + ".1";
            var log2 = logFile + ".2";
            File.WriteAllText(logFile, new string('A', 64));
            File.WriteAllText(log1, "hist1");
            File.WriteAllText(log2, "hist2");
            using (var lockStream = new FileStream(log2, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                AppLog.TryRotateLog(logFile, 32);
            }
            Assert(File.Exists(logFile) && File.ReadAllText(logFile).Length == 64,
                "active log restored after mid-rotation failure");
            Assert(!File.Exists(logFile + ".rotating"), "no leftover .rotating after rollback");
            AssertEqual(File.ReadAllText(log1), "hist1", ".1 preserved");

            // Once unlocked, rotation succeeds cleanly.
            AppLog.TryRotateLog(logFile, 32);
            AssertEqual(File.ReadAllText(log1).Length, 64, "rotated active log becomes .1");
            AssertEqual(File.ReadAllText(log2), "hist1", "old .1 becomes .2");
        }
        finally
        {
            try { Directory.Delete(logDir, recursive: true); } catch { }
        }
    }
}
