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
}
