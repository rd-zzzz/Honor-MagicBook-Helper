namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static void VerifyRefreshRates()
    {
        var normalized = RefreshRateController.NormalizeRates([59u, 60u, 119u, 120u, 143u, 144u, 164u, 165u, 239u, 240u, 0u]);
        Assert(normalized.SequenceEqual([60u, 120u, 144u, 165u, 240u]), "NormalizeRates drops NTSC twins and 0");
        AssertEqual(RefreshRateController.Nearest([60u, 90u, 144u], 120u), 144u, "Nearest prefers closest (144 is 24 away vs 30)");
        AssertEqual(RefreshRateController.Nearest([60u, 90u], 120u), 90u, "Nearest on 60/90 panel returns 90");
    }

    private static void VerifyColorDirectory()
    {
        AssertEqual(DisplayColorProfile.ResolveDirectory(@"E:\ICC", @"D:\Windows\System32").Path, @"E:\ICC", "API wins");
        foreach (var invalid in new[] { null, "", "relative", @"C:color" })
            AssertEqual(DisplayColorProfile.ResolveDirectory(invalid, @"D:\OS\System32").Path,
                @"D:\OS\System32\spool\drivers\color", "Non-default Windows volume");
        AssertEqual(DisplayColorProfile.ResolveDirectory(null, "").Source, "legacy", "Last resort");
        Assert(Path.IsPathFullyQualified(DisplayColorProfile.NativeProfilePath), "Resolved ICC path");
    }

    private static void VerifyColorProfile()
    {
        var id = new double[,] { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };
        var invId = DisplayColorProfile.Invert(id);
        Assert(invId is not null && Math.Abs(invId[0, 0] - 1.0) < 1e-9, "Identity inverse");

        var singular = new double[,] { { 1, 2, 3 }, { 2, 4, 6 }, { 0, 1, 1 } };
        Assert(DisplayColorProfile.Invert(singular) is null, "Singular matrix returns null");

        var truncated = new byte[40];
        Assert(DisplayColorProfile.ReadChad(truncated, 10) is null, "Truncated chad buffer returns null");
    }

    private static void SetEdidChecksum(byte[] edid)
        => edid[127] = unchecked((byte)-edid.Take(127).Sum(b => (int)b));

    private static void VerifyEdidFallbackAndPriority()
    {
        // Priority: FactoryTable > FactoryIcc > EdidApproximate > None.
        AssertEqual(DisplayColorProfile.ResolveSourcePriority(true, true, true), PanelColorSource.FactoryTable,
            "factory table wins over ICC and EDID");
        AssertEqual(DisplayColorProfile.ResolveSourcePriority(false, true, true), PanelColorSource.FactoryIcc,
            "factory ICC wins over EDID");
        AssertEqual(DisplayColorProfile.ResolveSourcePriority(false, false, true), PanelColorSource.EdidApproximate,
            "EDID fills in when factory table and ICC are absent");
        AssertEqual(DisplayColorProfile.ResolveSourcePriority(false, false, false), PanelColorSource.None,
            "missing valid data stays None");

        // Internal MonitorDevicePath registry key extraction.
        AssertEqual(
            DisplayColorProfile.ExtractDisplayRegistryKey(@"\\?\DISPLAY#BOE0A12#4&1234abcd&0&UID8388688#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}"),
            ("BOE0A12", "4&1234abcd&0&UID8388688"),
            "extracts internal display model and instance subkeys");
        Assert(DisplayColorProfile.ExtractDisplayRegistryKey(@"\\?\ROOT#BASICDISPLAY#0000#{1234}") is null,
            "rejects non-DISPLAY paths");

        // Valid sRGB EDID builds finite RGB-to-XYZ matrix; zeroed/collinear/bad-header return null.
        var edid = new byte[128];
        new byte[] { 0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x00 }.CopyTo(edid, 0);
        static int Q(double v) => (int)Math.Round(v * 1024.0);
        int rx = Q(0.640), ry = Q(0.330), gx = Q(0.300), gy = Q(0.600),
            bx = Q(0.150), by = Q(0.060), wx = Q(0.3127), wy = Q(0.3290);
        edid[25] = (byte)(((rx & 3) << 6) | ((ry & 3) << 4) | ((gx & 3) << 2) | (gy & 3));
        edid[26] = (byte)(((bx & 3) << 6) | ((by & 3) << 4) | ((wx & 3) << 2) | (wy & 3));
        edid[27] = (byte)(rx >> 2); edid[28] = (byte)(ry >> 2);
        edid[29] = (byte)(gx >> 2); edid[30] = (byte)(gy >> 2);
        edid[31] = (byte)(bx >> 2); edid[32] = (byte)(by >> 2);
        edid[33] = (byte)(wx >> 2); edid[34] = (byte)(wy >> 2);
        SetEdidChecksum(edid);
        var matrix = DisplayColorProfile.ParseEdidPrimaries(edid);
        Assert(matrix is not null, "valid sRGB EDID yields RGB-to-XYZ matrix");
        Assert(Math.Abs((matrix![1, 0] + matrix[1, 1] + matrix[1, 2]) - 1.0) < 0.01,
            "matrix luminance row sums to ~1 for white");

        var zeroed = (byte[])edid.Clone();
        Array.Clear(zeroed, 25, 10);
        SetEdidChecksum(zeroed);
        var corrupted = (byte[])edid.Clone();
        corrupted[12] ^= 1;
        Assert(DisplayColorProfile.ParseEdidPrimaries(corrupted) is null &&
            HardwareSelfTestService.ParseEdidSummary(corrupted)?.HasValidChromaticity == false,
            "checksum failure blocks both diagnostics and fallback");
        var invalid = (byte[])edid.Clone();
        invalid[27] = 200;
        SetEdidChecksum(invalid);
        Assert(DisplayColorProfile.ParseEdidPrimaries(invalid) is null, "x+y above physical range rejected");
        Assert(DisplayColorProfile.ParseEdidPrimaries(zeroed) is null, "zeroed EDID chromaticity rejected");
        Assert(DisplayColorProfile.ParseEdidPrimaries(new byte[128]) is null, "bad EDID header rejected");
    }

    private static void VerifyLutBackup()
    {
        var custom = new byte[1 + PixelTransformation.ValueCount * sizeof(double)];
        custom[0] = 1;
        Assert(ColorPipelineBackup.IsComplete([0]), "Native marker");
        Assert(ColorPipelineBackup.IsComplete(custom), "Full custom backup");
        Assert(!ColorPipelineBackup.IsComplete(custom.AsSpan(0, custom.Length - 1)), "Truncated original");
        Assert(!ColorPipelineBackup.IsComplete([1]), "Empty custom backup");
        Assert(!ColorPipelineBackup.IsComplete([]), "Interrupted capture");
        var nan = custom.ToArray();
        BitConverter.GetBytes(double.NaN).CopyTo(nan, 1);
        Assert(!ColorPipelineBackup.IsComplete(nan), "Non-finite LUT backup rejected");
        var outOfRange = custom.ToArray();
        BitConverter.GetBytes(1.5).CopyTo(outOfRange, 1);
        Assert(!ColorPipelineBackup.IsComplete(outOfRange), "Out-of-range LUT backup rejected");
    }

    private static void VerifyGammaAndRefresh()
    {
        Assert(PixelTransformation.MatchesLut([0, .5, 1], [0, .5, 1]), "Custom LUT restored");
        Assert(!PixelTransformation.MatchesLut([0, .5, 1], [0, 1]), "Incomplete LUT readback");
        Assert(!PixelTransformation.MatchesLut([0, .5, 1], [0, double.NaN, 1]), "Invalid LUT readback");
        // GammaRamp outcome classification distinguishes write failure from HDR mismatch.
        AssertEqual(GammaRamp.ClassifyApplyResult(0, 0, 0), GammaRampOutcome.NoDisplay, "0 screens is NoDisplay");
        AssertEqual(GammaRamp.ClassifyApplyResult(2, 1, 1), GammaRampOutcome.WriteFailed, "1 DC/Set failure is WriteFailed");
        AssertEqual(GammaRamp.ClassifyApplyResult(2, 0, 1), GammaRampOutcome.Unsupported, "readback mismatch is Unsupported");
        AssertEqual(GammaRamp.ClassifyApplyResult(2, 0, 2), GammaRampOutcome.Applied, "all verified is Applied");
        Assert(!string.Equals(
            EyeCareService.DescribeGammaFailure(GammaRampOutcome.WriteFailed),
            EyeCareService.DescribeGammaFailure(GammaRampOutcome.Unsupported),
            StringComparison.Ordinal), "write failure does not reuse HDR/ACM message");

        // NormalizeRates keeps 24 Hz and 25 Hz distinct while folding NTSC twins.
        var keptVideoRates = RefreshRateController.NormalizeRates([24u, 25u, 30u, 59u, 60u, 119u, 120u, 239u, 240u]);
        Assert(keptVideoRates.SequenceEqual([24u, 25u, 30u, 60u, 120u, 240u]), "24/25 kept while NTSC twins folded");
    }
}
