namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static void VerifyControlReport()
    {
        var now = DateTime.UtcNow;
        var identity = new HardwareIdentityInfo("HONOR", "Model", "1", "private-token", "");
        var caps = HardwareCapabilitiesReader.Evaluate(identity, null, true, now, null, null, false, now);
        string Report(HardwareCapabilities sample) => string.Join(" ", HardwareSelfTestService.DescribeCoreControls(sample, default, now));
        Assert(Report(caps).Contains("no full probe") && !Report(caps).Contains("PRIVATE-TOKEN"), "No stale sensor attribution or fingerprint");
        Assert(Report(caps with { SampledAtUtc = now.AddDays(-2) }).Contains("expired"), "Expiry in diagnostics");
        Assert(Report(caps with { SampledAtUtc = now.AddDays(1) }).Contains("future timestamp"), "Clock rollback");
        Assert(Report(caps with { SampledAtUtc = now }).Contains("within 24h") && Report(caps).Contains("KeyboardBacklightTimeout control"),
            "Timeout and display cache reported separately");
    }

    private static void VerifySanitizedIds()
    {
        var cameraTokens = HardwareSelfTestService.ExtractHardwareIdTokens(
            @"USB\VID_04f2&PID_b75c&MI_00\6&12345678&0&0000_SERIALXYZ");
        AssertEqual(cameraTokens.Count, 1, "Camera extracts only VID/PID");
        AssertEqual(cameraTokens[0], "VID_04F2&PID_B75C", "Camera VID/PID uppercased without serial");

        var audioTokens = HardwareSelfTestService.ExtractHardwareIdTokens(
            @"HDAUDIO\FUNC_01&VEN_10ec&DEV_0256&SUBSYS_1ee7209d&REV_1000\4&11223344");
        AssertEqual(audioTokens.Count, 2, "Audio extracts VEN/DEV and SUBSYS");
        Assert(audioTokens.Contains("VEN_10EC&DEV_0256") && audioTokens.Contains("SUBSYS_1EE7209D"),
            "Audio tokens exclude instance suffix");

        AssertEqual(HardwareSelfTestService.ExtractHardwareIdTokens(null).Count, 0, "Null PnP ID returns empty");
        AssertEqual(HardwareSelfTestService.FormatWatts(3.0), "3.0 W", "Whole watts formatted with one decimal");
        AssertEqual(HardwareSelfTestService.FormatWatts(27.0), "27.0 W", "Two-digit watts formatted with one decimal");
        AssertEqual(HardwareSelfTestService.FormatWatts(12.34), "12.3 W", "Fractional watts rounded to one decimal");
        AssertEqual(HardwareSelfTestService.FormatBytePreview([]), "len=0", "Empty byte preview");
        AssertEqual(HardwareSelfTestService.FormatBytePreview([0x01, 0x28, 0x5A, 0x00, 0x02, 0x03, 0xFF]),
            "len=7, bytes=[01 28 5A 00 02 03]", "Byte preview truncates to 6 bytes");

        var iccNames = HardwareSelfTestService.FilterHonorIccNames([
            @"C:\Windows\System32\spool\drivers\color\HonorNative.icc",
            @"C:\Windows\System32\spool\drivers\color\MagicBook_sRGB.icm",
            @"C:\Windows\System32\spool\drivers\color\MyMonitor_SN123456.icc",
            @"C:\Windows\System32\spool\drivers\color\honor_notes.txt",
            @"C:\Windows\System32\spool\drivers\color\honornative.icc"
        ]);
        AssertEqual(iccNames.Count, 2, "Only deduplicated OEM ICC/ICM filenames kept");
        Assert(iccNames.Contains("HonorNative.icc") && iccNames.Contains("MagicBook_sRGB.icm"),
            "Personal calibration and non-ICC files excluded");

        AssertEqual(HardwareSelfTestService.FormatFallbackSku(null), "absent", "Null SKU is absent");
        AssertEqual(HardwareSelfTestService.FormatFallbackSku("Default string"), "absent", "Placeholder SKU is absent");
        AssertEqual(HardwareSelfTestService.FormatFallbackSku("C233"), "C233", "Region code SKU kept");
        AssertEqual(HardwareSelfTestService.FormatFallbackSku("C233_CN"), "C233_CN", "Extended region code kept");
        AssertEqual(HardwareSelfTestService.FormatFallbackSku("ABCDEF1234567890"), "present (redacted)", "Long SKU redacted");
        AssertEqual(HardwareSelfTestService.FormatFallbackSku("SN123456"), "present (redacted)", "Long numeric SKU redacted");
    }

    private static void VerifyEnhancedSelfTest()
    {
        // 1. Summary vs detail line counting across all 6 statuses.
        var sampleReport = string.Join(Environment.NewLine,
            "# Header",
            "Summary: Supported=2, Unsupported=1, NotPresent=1, Unavailable=1, Unverified=1, Attention=1",
            "- [OK] A: ok",
            "- [OK] B: ok",
            "- [--] C: no",
            "- [NP] D: absent",
            "- [UA] E: denied",
            "- [UV] F: pending",
            "- [!] G: warn",
            "- note: ignored");
        AssertEqual(HardwareSelfTestService.CountLineStatuses(sampleReport),
            new SelfTestCounts(Supported: 2, Unsupported: 1, NotPresent: 1, Unavailable: 1, Unverified: 1, Attention: 1),
            "6-status counter matches detail tags exactly");

        // 2. Synthetic 128-byte EDID with sRGB chromaticity + binary serial + 0xFF ASCII serial + 0xFC name.
        var edid = new byte[128];
        new byte[] { 0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x00 }.CopyTo(edid, 0);
        // Manufacturer "BOE" (B=2, O=15, E=5) -> (2<<10)|(15<<5)|5 = 0x09E5
        edid[8] = 0x09; edid[9] = 0xE5;
        // Product code 0x0A12 LE
        edid[10] = 0x12; edid[11] = 0x0A;
        // Binary serial number (must never appear in summary)
        edid[12] = 0xDE; edid[13] = 0xAD; edid[14] = 0xBE; edid[15] = 0xEF;
        // sRGB primaries (approximate 10-bit): R(0.640,0.330) G(0.300,0.600) B(0.150,0.060) W(0.313,0.329)
        static int Q(double v) => (int)Math.Round(v * 1024.0);
        int rx = Q(0.640), ry = Q(0.330), gx = Q(0.300), gy = Q(0.600),
            bx = Q(0.150), by = Q(0.060), wx = Q(0.313), wy = Q(0.329);
        edid[25] = (byte)(((rx & 3) << 6) | ((ry & 3) << 4) | ((gx & 3) << 2) | (gy & 3));
        edid[26] = (byte)(((bx & 3) << 6) | ((by & 3) << 4) | ((wx & 3) << 2) | (wy & 3));
        edid[27] = (byte)(rx >> 2); edid[28] = (byte)(ry >> 2);
        edid[29] = (byte)(gx >> 2); edid[30] = (byte)(gy >> 2);
        edid[31] = (byte)(bx >> 2); edid[32] = (byte)(by >> 2);
        edid[33] = (byte)(wx >> 2); edid[34] = (byte)(wy >> 2);
        // Descriptor 0xFF: ASCII serial (must be skipped)
        edid[54 + 3] = 0xFF;
        System.Text.Encoding.ASCII.GetBytes("SN99887766\n").CopyTo(edid, 54 + 5);
        // Descriptor 0xFC: monitor name (kept)
        edid[72 + 3] = 0xFC;
        System.Text.Encoding.ASCII.GetBytes("NE140QDM-NX1\n").CopyTo(edid, 72 + 5);

        SetEdidChecksum(edid);
        var parsedEdid = HardwareSelfTestService.ParseEdidSummary(edid);
        Assert(parsedEdid is not null, "valid EDID parses");
        AssertEqual(parsedEdid!.Value.ManufacturerId, "BOE", "EDID manufacturer decoded");
        AssertEqual(parsedEdid.Value.ProductCode, (ushort)0x0A12, "EDID product code decoded");
        AssertEqual(parsedEdid.Value.DisplayName, "NE140QDM-NX1", "EDID display name extracted");
        Assert(parsedEdid.Value.HasValidChromaticity, "sRGB EDID chromaticity passes validation");
        Assert(!parsedEdid.Value.ChromaticitySummary.Contains("SN99887766", StringComparison.Ordinal)
            && !(parsedEdid.Value.DisplayName?.Contains("SN99887766", StringComparison.Ordinal) ?? false),
            "EDID serial descriptor never leaks");

        // Invalid/degenerate chromaticity and malformed header.
        var degenerate = (byte[])edid.Clone();
        Array.Clear(degenerate, 25, 10);
        SetEdidChecksum(degenerate);
        Assert(HardwareSelfTestService.ParseEdidSummary(degenerate)?.HasValidChromaticity == false,
            "zeroed EDID chromaticity rejected");
        Assert(HardwareSelfTestService.ParseEdidSummary(new byte[64]) is null, "short EDID rejected");

        // 3. ALS token redaction & audio component detection.
        var alsTokens = HardwareSelfTestService.ExtractAlsHardwareTokens(
            @"ACPI\ACPI0008\2&DABA3FF&0_SERIAL", "Ambient Light Sensor");
        AssertEqual(alsTokens.Count, 1, "ALS keeps only ACPI0008 token");
        AssertEqual(alsTokens[0], "ACPI0008", "ALS strips instance suffix");
        AssertEqual(HardwareSelfTestService.ExtractAlsHardwareTokens(
            @"HID\VID_8086&PID_1234\6&11223344", "HID Keyboard").Count, 0,
            "non-ALS sensor excluded");

        var audioComponents = HardwareSelfTestService.DetectAudioComponentNames(
            ["Histen APO", "Awinic SmartAmp", "widths test", "DTS Audio Effects", "Elevoc Mic"]);
        Assert(audioComponents.Contains("Histen") && audioComponents.Contains("Awinic")
            && audioComponents.Contains("DTS") && audioComponents.Contains("Elevoc")
            && audioComponents.Count == 4,
            "audio component detection catches real names without substring false positive on DTS");

        // 4. CPU summary preserves existing tier format while catalog hint exposes platform; redaction strips personal strings.
        var cpuSummary = HardwareSelfTestService.FormatCpuSummary("Intel(R) Core(TM) Ultra 5 125H");
        Assert(cpuSummary.Contains("(tier=U5)", StringComparison.Ordinal), "CPU summary keeps tier=U5 format");
        var qcomSummary = HardwareSelfTestService.FormatCpuSummary("Snapdragon X Elite X1E-80-100");
        Assert(qcomSummary.Contains("(tier=XE)", StringComparison.Ordinal), "Snapdragon summary exposes tier=XE");
        var intelHint = DriverUpdateService.DescribeMachineCatalogHint("MRA-XXX", "MRA-XXX", "C233", "Intel(R) Core(TM) Ultra 5 125H");
        var qcomHint = DriverUpdateService.DescribeMachineCatalogHint("MRA-XXX", "MRA-XXX", "C233", "Snapdragon X Elite X1E-80-100");
        Assert(intelHint.Contains("platform=Intel", StringComparison.Ordinal)
            && qcomHint.Contains("platform=Snapdragon", StringComparison.Ordinal),
            "driver catalog hint exposes platform");
        var redacted = HardwareSelfTestService.SanitizeText(
            @"C:\Users\Alice\report.txt on ALICE-LAPTOP by Alice",
            @"C:\Users\Alice", "Alice", "ALICE-LAPTOP");
        Assert(!redacted.Contains("Alice", StringComparison.OrdinalIgnoreCase)
            && !redacted.Contains("ALICE-LAPTOP", StringComparison.OrdinalIgnoreCase),
            "sanitizer removes profile path, username, and hostname");
    }

    private static void VerifyShortUsernames()
    {
        // Short username sanitization must not corrupt technical words.
        var sanitizedShort = HardwareSelfTestService.SanitizeText(
            @"Profile: C:\Users\Al\AppData\Local; Intel Display Audio / SerialIO / PC Manager / DOMAIN\Al",
            @"C:\Users\Al",
            "Al",
            "PC");
        Assert(sanitizedShort.Contains("%USERPROFILE%\\AppData\\Local", StringComparison.Ordinal), "UserProfile redacted");
        Assert(sanitizedShort.Contains("Intel Display Audio / SerialIO / PC Manager", StringComparison.Ordinal), "Short names do not corrupt prose/technical words");
        Assert(sanitizedShort.Contains(@"DOMAIN\<USER>", StringComparison.Ordinal), "Short name redacted in account path context");

        var sanitizedLong = HardwareSelfTestService.SanitizeText(
            @"User Rodney on HONOR-TEST-PC; RodneyDesktop",
            @"C:\Users\Rodney",
            "Rodney",
            "HONOR-TEST-PC");
        Assert(sanitizedLong.Contains("User <USER> on <HOST>; RodneyDesktop", StringComparison.Ordinal), "Long names redact on token boundaries only");
    }

    private static void VerifyReportSafety()
    {
        // associated ICC name on success branch passes OEM whitelist.
        AssertEqual(HardwareSelfTestService.FormatAssociatedIccForReport(null), "none", "null ICC -> none");
        AssertEqual(HardwareSelfTestService.FormatAssociatedIccForReport("HonorNative.icc"), "HonorNative.icc",
            "OEM ICC allowed");
        AssertEqual(HardwareSelfTestService.FormatAssociatedIccForReport(@"C:\Windows\System32\spool\drivers\color\John_Doe_SN123456.icc"),
            "custom (name redacted)", "personal ICC redacted");

        // hung probe times out cleanly without throwing.
        using var hangGate = new ManualResetEventSlim(false);
        try
        {
            var _ = HardwareSelfTestService.SafeCallWithTimeout(() =>
            {
                hangGate.Wait(TimeSpan.FromSeconds(2));
                return 42;
            }, TimeSpan.FromMilliseconds(100), out var timedOut, out var probeErr);
            Assert(timedOut && probeErr == "probe timed out", "hung probe reports timeout");
        }
        finally
        {
            hangGate.Set();
        }

        // atomic report write leaves no temp file (generation 0 skips when active generation != 0).
        var stDir = Path.Combine(Path.GetTempPath(), "HonorSelfTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stDir);
        try
        {
            var stPath = Path.Combine(stDir, "report.txt");
            HardwareSelfTestService.WriteReportAtomically(stPath, "stale", generation: -1);
            Assert(!File.Exists(stPath), "stale generation does not overwrite report");
            HardwareSelfTestService.WriteReportAtomically(stPath, "current", generation: 0);
            AssertEqual(File.ReadAllText(stPath), "current", "current generation writes report");
            AssertEqual(Directory.GetFiles(stDir, "*.tmp").Length, 0, "temp file cleaned up");
        }
        finally
        {
            try { Directory.Delete(stDir, recursive: true); } catch { }
        }
    }

    private static void VerifyReportCleanup()
    {
        // HardwareSelfTestService.WriteReportAtomically cleans up .tmp when target is a directory (move failure).
        var reportTempDir = Path.Combine(Path.GetTempPath(), "HonorReportTmp_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(reportTempDir);
        try
        {
            var targetIsDir = Path.Combine(reportTempDir, "hardware-self-test.txt");
            Directory.CreateDirectory(targetIsDir);
            try
            {
                HardwareSelfTestService.WriteReportAtomically(targetIsDir, "hello", generation: 0);
                throw new InvalidOperationException("report move must fail when the target is a directory");
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            AssertEqual(Directory.GetFiles(reportTempDir, "*.tmp").Length, 0,
                "WriteReportAtomically cleans up .tmp on failure");
        }
        finally
        {
            if (Directory.Exists(reportTempDir))
                Directory.Delete(reportTempDir, recursive: true);
        }
    }
}
