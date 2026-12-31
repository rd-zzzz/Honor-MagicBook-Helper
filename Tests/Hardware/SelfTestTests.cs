namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static void VerifySelfTestHelpers()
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

        // AMD ADL white-point helpers (BasicDisplayAdapter.dll sub_18005DF60 / sub_18005DB50).
        AssertEqual(AmdAdlWhitePoint.DisplayLogicalIndexOffset, 0x00,
            "ADLDisplayInfo logical display index offset = 0x00");
        AssertEqual(AmdAdlWhitePoint.DisplayLogicalAdapterIndexOffset, 0x08,
            "ADLDisplayInfo logical adapter index offset = 0x08");
        AssertEqual(AmdAdlWhitePoint.DisplayInfoValueOffset, 0x224,
            "ADLDisplayInfo info value offset = 0x224");
        AssertEqual(AmdAdlWhitePoint.GamutRefDestination, 0,
            "ADLGamutReference destination = 0");
        AssertEqual(AmdAdlWhitePoint.GamutRefSource, 1,
            "ADL_GAMUT_REFERENCE_SOURCE = 1");
        AssertEqual(System.Runtime.InteropServices.Marshal.SizeOf<AmdAdlWhitePoint.AdlGamutData>(), 0x2C,
            "ADLGamutData is 44 bytes (0x2C)");
        AssertEqual(AmdAdlWhitePoint.ComputeWhitePoint10000(1.0, 1.0, 1.0), (3127, 3290),
            "Unit gains match CIE 1931 D65 white point");
        var warmWp = AmdAdlWhitePoint.ComputeWhitePoint10000(1.0, 1.0, 0.81900);
        Assert(warmWp.X > 3127 && warmWp.Y > 3290, "Warm blue attenuation shifts white point warmer");
        AssertEqual(AmdAdlWhitePoint.ComputeWhitePoint10000(0.0, 0.0, 0.0), (3127, 3290),
            "Zero gains fall back safely to D65");
        Assert(AmdAdlWhitePoint.SupportsCustomWhitePoint(0x08, 0x10), "Custom gamut 0x08 + wp 0x10 supported");
        Assert(!AmdAdlWhitePoint.SupportsCustomWhitePoint(0x07, 0x10), "Missing gamut custom bit rejected");
        Assert(!AmdAdlWhitePoint.SupportsCustomWhitePoint(0x08, 0x0F), "Missing white-point custom bit rejected");
        var gamut = AmdAdlWhitePoint.BuildWhitePointGamutData(warmWp.X, warmWp.Y);
        AssertEqual(gamut.Feature, AmdAdlWhitePoint.GamutFeatureWhitePoint, "Gamut feature = WHITEPOINT (1)");
        AssertEqual(gamut.PredefinedGamut, AmdAdlWhitePoint.GamutSpaceCustom, "Gamut space = CUSTOM (8)");
        AssertEqual(gamut.WhitePointX, warmWp.X, "Gamut white-point X stored");
        AssertEqual(gamut.WhitePointY, warmWp.Y, "Gamut white-point Y stored");

        // E4/E8/E10 helpers: readback tolerance, structured open failures, enumeration summary.
        var expectedGamut = AmdAdlWhitePoint.BuildWhitePointGamutData(3127, 3290);
        var matchingGamut = expectedGamut;
        Assert(AmdAdlWhitePoint.MatchesWhitePoint(expectedGamut, matchingGamut),
            "Readback exact match accepted");
        var nearGamut = expectedGamut;
        nearGamut.WhitePointX += AmdAdlWhitePoint.WhitePointReadbackTolerance;
        nearGamut.WhitePointY -= AmdAdlWhitePoint.WhitePointReadbackTolerance;
        Assert(AmdAdlWhitePoint.MatchesWhitePoint(expectedGamut, nearGamut),
            "Readback within driver quantization tolerance accepted");
        var offGamut = expectedGamut;
        offGamut.WhitePointX += AmdAdlWhitePoint.WhitePointReadbackTolerance + 1;
        Assert(!AmdAdlWhitePoint.MatchesWhitePoint(expectedGamut, offGamut),
            "Readback outside tolerance rejected");
        var wrongFeature = matchingGamut;
        wrongFeature.Feature = 0;
        Assert(!AmdAdlWhitePoint.MatchesWhitePoint(expectedGamut, wrongFeature),
            "Readback Feature mismatch rejected");
        var wrongGamut = matchingGamut;
        wrongGamut.PredefinedGamut = 7;
        Assert(!AmdAdlWhitePoint.MatchesWhitePoint(expectedGamut, wrongGamut),
            "Readback PredefinedGamut mismatch rejected");

        Assert(AmdAdlWhitePoint.IsPermanentOpenFailure(AmdAdlWhitePoint.OpenFailure.LibraryAbsent),
            "Absent ADL library is a permanent probe failure");
        Assert(AmdAdlWhitePoint.IsPermanentOpenFailure(AmdAdlWhitePoint.OpenFailure.ExportsMissing),
            "Missing ADL exports are a permanent probe failure");
        Assert(!AmdAdlWhitePoint.IsPermanentOpenFailure(AmdAdlWhitePoint.OpenFailure.InitializationFailed),
            "ADL init failure stays transient");
        Assert(!AmdAdlWhitePoint.IsPermanentOpenFailure(AmdAdlWhitePoint.OpenFailure.None),
            "Successful open is not a failure");

        var capsAccumulator = new AmdAdlWhitePoint.CapsAccumulator();
        capsAccumulator.Record(new AmdAdlWhitePoint.AdlGamutInfo { SupportedGamutSpace = 0x07, SupportedWhitePoint = 0x10 });
        capsAccumulator.Record(new AmdAdlWhitePoint.AdlGamutInfo { SupportedGamutSpace = 0x08, SupportedWhitePoint = 0x10 });
        capsAccumulator.Record(new AmdAdlWhitePoint.AdlGamutInfo { SupportedGamutSpace = 0x09, SupportedWhitePoint = 0x11 });
        AssertEqual(capsAccumulator.Summary, "space=0x8, wp=0x10",
            "Probe summary reports first capable display caps, not last display caps");
        AssertEqual(capsAccumulator.FirstObserved, "space=0x7, wp=0x10",
            "First observed caps retained for diagnostics");
        var noCapableCaps = new AmdAdlWhitePoint.CapsAccumulator();
        noCapableCaps.Record(new AmdAdlWhitePoint.AdlGamutInfo { SupportedGamutSpace = 0x07, SupportedWhitePoint = 0x10 });
        noCapableCaps.Record(new AmdAdlWhitePoint.AdlGamutInfo { SupportedGamutSpace = 0x09, SupportedWhitePoint = 0x0F });
        AssertEqual(noCapableCaps.Summary, "space=0x7, wp=0x10",
            "Without capable display summary keeps first observed caps");
        var qualifyingCaps = new AmdAdlWhitePoint.CapsAccumulator();
        qualifyingCaps.Record(new AmdAdlWhitePoint.AdlGamutInfo { SupportedGamutSpace = 0x07, SupportedWhitePoint = 0x10 });
        qualifyingCaps.Record(new AmdAdlWhitePoint.AdlGamutInfo { SupportedGamutSpace = 0x0A, SupportedWhitePoint = 0x11 });
        qualifyingCaps.Record(new AmdAdlWhitePoint.AdlGamutInfo { SupportedGamutSpace = 0x0C, SupportedWhitePoint = 0x12 });
        AssertEqual(qualifyingCaps.Summary, "space=0xA, wp=0x11",
            "First capable display caps are kept when a later capable display differs");

        // Display identity helpers for crash-safe ADL backup matching.
        AssertEqual(AmdAdlWhitePoint.BuildDisplayIdentity(" PCI\\VEN_1002 ", " BOE CQ ", " BOE ", 3),
            "PCI\\VEN_1002|BOE CQ|BOE|c3", "Display identity trims and includes connector");
        AssertEqual(AmdAdlWhitePoint.BuildDisplayIdentity("adapter", " ", " ", 3), string.Empty,
            "Display identity stays empty without display names so index fallback applies");
        var identityBuffer = new byte[12];
        System.Text.Encoding.ASCII.GetBytes("BOE CQ").CopyTo(identityBuffer, 0);
        AssertEqual(AmdAdlWhitePoint.ReadFixedAnsiString(identityBuffer, 0, 12), "BOE CQ",
            "Fixed ADL string stops at NUL and trims");
        AssertEqual(AmdAdlWhitePoint.ReadFixedAnsiString(new byte[] { 1, 2, 3 }, 0, 3), string.Empty,
            "Non-printable fixed string falls back to empty");
        AssertEqual(AmdAdlWhitePoint.ReadFixedAnsiString(identityBuffer, 8, 12), string.Empty,
            "Out-of-range fixed string read is empty");

        // E1: self-test diagnostics must not mutate the cached probe state (including _available).
        var probePermanentField = typeof(AmdAdlWhitePoint).GetField(
            "_probedPermanently", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
        var probeTickField = typeof(AmdAdlWhitePoint).GetField(
            "_lastTransientProbeTick", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
        var probeAvailableField = typeof(AmdAdlWhitePoint).GetField(
            "_available", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
        Assert(probePermanentField is not null && probeTickField is not null && probeAvailableField is not null,
            "Probe cache fields discoverable");
        var beforePermanent = (bool)probePermanentField!.GetValue(null)!;
        var beforeTick = (long)probeTickField!.GetValue(null)!;
        var beforeAvailable = (bool)probeAvailableField!.GetValue(null)!;
        _ = AmdAdlWhitePoint.ProbeDiagnostics();
        AssertEqual((bool)probePermanentField.GetValue(null)!, beforePermanent,
            "ProbeDiagnostics leaves permanent probe cache unchanged");
        AssertEqual((long)probeTickField.GetValue(null)!, beforeTick,
            "ProbeDiagnostics leaves transient probe retry timestamp unchanged");
        AssertEqual((bool)probeAvailableField.GetValue(null)!, beforeAvailable,
            "CI-F06: ProbeDiagnostics leaves _available probe cache unchanged");

        // E3 guard for ADL state reuse.
        Assert(EyeCareService.CanReuseAmdAdlState(false, true, true, null, EyeCareTemperature.Warm, EyeCareTemperature.Warm),
            "Confirmed applied ADL state can be reused");
        Assert(!EyeCareService.CanReuseAmdAdlState(true, true, true, null, EyeCareTemperature.Warm, EyeCareTemperature.Warm),
            "Forced ADL apply is never skipped");
        Assert(!EyeCareService.CanReuseAmdAdlState(false, false, true, null, EyeCareTemperature.Warm, EyeCareTemperature.Warm),
            "Reuse requires ADL applied flag");
        Assert(!EyeCareService.CanReuseAmdAdlState(false, true, false, null, EyeCareTemperature.Warm, EyeCareTemperature.Warm),
            "Reuse requires confirmed applied state");
        Assert(!EyeCareService.CanReuseAmdAdlState(false, true, true, "failed", EyeCareTemperature.Warm, EyeCareTemperature.Warm),
            "Reuse is blocked while an error is pending");
        Assert(!EyeCareService.CanReuseAmdAdlState(false, true, true, null, EyeCareTemperature.Cool, EyeCareTemperature.Warm),
            "Reuse requires the same temperature");

        // E5/E6 backup serialization and matching helpers.
        var backupEntries = new List<AmdAdlWhitePoint.SavedDisplay>
        {
            new(1, 2, "PCI\\VEN_1002|BOE CQ|BOE|c3", new AmdAdlWhitePoint.AdlGamutData
            {
                Feature = 1, PredefinedGamut = 8, PredefinedWhitePoint = 0,
                WhitePointX = 3127, WhitePointY = 3290,
                RedX = 111, RedY = 222, GreenX = 333, GreenY = 444, BlueX = 555, BlueY = 666
            }),
            new(0, 1, string.Empty, new AmdAdlWhitePoint.AdlGamutData
            {
                Feature = 3, PredefinedGamut = 4, PredefinedWhitePoint = 5,
                WhitePointX = 6, WhitePointY = 7,
                RedX = 8, RedY = 9, GreenX = 10, GreenY = 11, BlueX = 12, BlueY = 13
            })
        };
        var serializedBackup = AmdAdlWhitePoint.SerializeBackup(backupEntries);
        Assert(AmdAdlWhitePoint.TryDeserializeBackup(serializedBackup, out var parsedBackup) && parsedBackup.Count == 2,
            "ADL white-point backup round-trips");
        AssertEqual(parsedBackup[0].AdapterIndex, 1, "Backup adapter index round-trips");
        AssertEqual(parsedBackup[0].DisplayIndex, 2, "Backup display index round-trips");
        AssertEqual(parsedBackup[0].Identity, "PCI\\VEN_1002|BOE CQ|BOE|c3", "Backup identity round-trips");
        AssertEqual(parsedBackup[0].Original.WhitePointX, 3127, "Backup white-point X round-trips");
        AssertEqual(parsedBackup[0].Original.BlueY, 666, "Backup RGBCMY fields round-trip");
        AssertEqual(parsedBackup[1].Identity, string.Empty, "Empty backup identity round-trips");
        AssertEqual(parsedBackup[1].Original.PredefinedWhitePoint, 5, "Backup all gamut words round-trip");

        var corruptMagic = (byte[])serializedBackup.Clone();
        corruptMagic[0] ^= 0xFF;
        Assert(!AmdAdlWhitePoint.TryDeserializeBackup(corruptMagic, out _), "Backup with bad magic rejected");
        Assert(!AmdAdlWhitePoint.TryDeserializeBackup(serializedBackup.AsSpan(0, serializedBackup.Length - 1), out _),
            "Truncated backup rejected");
        Assert(!AmdAdlWhitePoint.TryDeserializeBackup(serializedBackup.Concat(new byte[] { 0 }).ToArray(), out _),
            "Backup with trailing bytes rejected");
        var oversizedCount = (byte[])serializedBackup.Clone();
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(oversizedCount.AsSpan(8, 4), 1000);
        Assert(!AmdAdlWhitePoint.TryDeserializeBackup(oversizedCount, out _), "Backup with excessive entry count rejected");
        var negativeIdentity = (byte[])serializedBackup.Clone();
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(negativeIdentity.AsSpan(20, 4), -1);
        Assert(!AmdAdlWhitePoint.TryDeserializeBackup(negativeIdentity, out _), "Backup with negative identity length rejected");
        Assert(!AmdAdlWhitePoint.TryDeserializeBackup(new byte[] { 1, 2, 3 }, out _),
            "Short backup rejected");

        var atomicBackupDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "HonorAdlBackupTest_" + Guid.NewGuid().ToString("N"));
        try
        {
            System.IO.Directory.CreateDirectory(atomicBackupDir);
            var backupPath = System.IO.Path.Combine(atomicBackupDir, "amd-adl-whitepoint.bin");
            AmdAdlWhitePoint.WriteBackupAtomically(backupPath, backupEntries);
            Assert(System.IO.File.ReadAllBytes(backupPath).SequenceEqual(serializedBackup),
                "Atomic ADL backup writes serialized bytes");
            Assert(System.IO.Directory.GetFiles(atomicBackupDir, "*.tmp").Length == 0,
                "Atomic ADL backup leaves no temp file");
            AmdAdlWhitePoint.WriteBackupAtomically(backupPath, [backupEntries[0]]);
            Assert(AmdAdlWhitePoint.TryDeserializeBackup(System.IO.File.ReadAllBytes(backupPath), out var overwritten)
                && overwritten.Count == 1 && overwritten[0].AdapterIndex == 1,
                "Atomic ADL backup overwrites atomically with new contents");
            Assert(System.IO.Directory.GetFiles(atomicBackupDir, "*.tmp").Length == 0,
                "Atomic ADL overwrite leaves no temp file");
        }
        finally
        {
            try { System.IO.Directory.Delete(atomicBackupDir, recursive: true); } catch { }
        }

        // E6/E5 matching: reindexed identity matches, stale displays prune only on complete enumeration.
        static AmdAdlWhitePoint.SavedDisplay SavedAdl(string identity, int adapter, int display)
            => new(adapter, display, identity,
                new AmdAdlWhitePoint.AdlGamutData { Feature = 1, PredefinedGamut = 8, WhitePointX = 10, WhitePointY = 20 });
        static AmdAdlWhitePoint.DisplayRef CurrentAdl(string identity, int adapter, int display)
            => new(adapter, display, identity);

        var matchReindex = AmdAdlWhitePoint.MatchBackupDisplays(
            [SavedAdl("A", 0, 1)],
            [CurrentAdl("A", 0, 3)],
            enumerationComplete: true);
        AssertEqual(matchReindex[0].Kind, AmdAdlWhitePoint.BackupMatchKind.Matched,
            "Reindexed display matches saved backup by identity");
        AssertEqual(matchReindex[0].Current.DisplayIndex, 3, "Matched backup restores using current display index");

        var matchStale = AmdAdlWhitePoint.MatchBackupDisplays(
            [SavedAdl("A", 0, 1)],
            [CurrentAdl("B", 0, 1)],
            enumerationComplete: true);
        AssertEqual(matchStale[0].Kind, AmdAdlWhitePoint.BackupMatchKind.Stale,
            "Saved display now replaced by different identity is stale on complete enumeration");

        var matchIncomplete = AmdAdlWhitePoint.MatchBackupDisplays(
            [SavedAdl("A", 0, 1)],
            [CurrentAdl("B", 0, 1)],
            enumerationComplete: false);
        AssertEqual(matchIncomplete[0].Kind, AmdAdlWhitePoint.BackupMatchKind.Unknown,
            "Incomplete enumeration never prunes saved backup");

        var matchEmpty = AmdAdlWhitePoint.MatchBackupDisplays(
            [SavedAdl("A", 0, 1)],
            [],
            enumerationComplete: true);
        AssertEqual(matchEmpty[0].Kind, AmdAdlWhitePoint.BackupMatchKind.Unknown,
            "Empty display enumeration never prunes saved backup");

        var matchUnreliable = AmdAdlWhitePoint.MatchBackupDisplays(
            [SavedAdl("A", 0, 1)],
            [CurrentAdl(string.Empty, 0, 3)],
            enumerationComplete: true);
        AssertEqual(matchUnreliable[0].Kind, AmdAdlWhitePoint.BackupMatchKind.Unknown,
            "Missing current identities prevent pruning a saved backup");

        var matchEmptyIdentitySameIndex = AmdAdlWhitePoint.MatchBackupDisplays(
            [SavedAdl(string.Empty, 0, 1)],
            [CurrentAdl("A", 0, 1)],
            enumerationComplete: true);
        AssertEqual(matchEmptyIdentitySameIndex[0].Kind, AmdAdlWhitePoint.BackupMatchKind.Matched,
            "Index fallback matches saved backup without identity");

        var matchEmptyIdentityMoved = AmdAdlWhitePoint.MatchBackupDisplays(
            [SavedAdl(string.Empty, 0, 1)],
            [CurrentAdl("A", 0, 2)],
            enumerationComplete: true);
        AssertEqual(matchEmptyIdentityMoved[0].Kind, AmdAdlWhitePoint.BackupMatchKind.Stale,
            "Missing saved identity with changed index is stale on complete enumeration");

        var matchDuplicate = AmdAdlWhitePoint.MatchBackupDisplays(
            [SavedAdl("A", 0, 1), SavedAdl("A", 0, 2)],
            [CurrentAdl("A", 0, 2), CurrentAdl("A", 0, 1)],
            enumerationComplete: true);
        AssertEqual(matchDuplicate[0].Current.DisplayIndex, 1, "Duplicate identical monitors prefer exact saved index");
        AssertEqual(matchDuplicate[1].Current.DisplayIndex, 2, "Duplicate identical monitors keep distinct matches");

        var matchDuplicateOneGone = AmdAdlWhitePoint.MatchBackupDisplays(
            [SavedAdl("A", 0, 1), SavedAdl("A", 0, 2)],
            [CurrentAdl("A", 0, 1)],
            enumerationComplete: true);
        AssertEqual(matchDuplicateOneGone[0].Kind, AmdAdlWhitePoint.BackupMatchKind.Matched,
            "Remaining duplicate monitor matches");
        AssertEqual(matchDuplicateOneGone[1].Kind, AmdAdlWhitePoint.BackupMatchKind.Stale,
            "Disconnected duplicate monitor backup is stale");

        var matchEmptySavedIdentityToMissing = AmdAdlWhitePoint.MatchBackupDisplays(
            [SavedAdl(string.Empty, 0, 1)],
            [CurrentAdl("A", 0, 2), CurrentAdl(string.Empty, 0, 3)],
            enumerationComplete: true);
        AssertEqual(matchEmptySavedIdentityToMissing[0].Kind, AmdAdlWhitePoint.BackupMatchKind.Unknown,
            "Unreliable current identities prevent pruning an identityless saved backup");

        var matchEmptySavedIdentityMissingReliable = AmdAdlWhitePoint.MatchBackupDisplays(
            [SavedAdl(string.Empty, 0, 1)],
            [CurrentAdl("A", 0, 2)],
            enumerationComplete: true);
        AssertEqual(matchEmptySavedIdentityMissingReliable[0].Kind, AmdAdlWhitePoint.BackupMatchKind.Stale,
            "Reliable complete enumeration prunes an identityless missing saved backup");

        var matchConflictingSameIndexIncomplete = AmdAdlWhitePoint.MatchBackupDisplays(
            [SavedAdl("A", 0, 1)],
            [CurrentAdl("B", 0, 1), CurrentAdl(string.Empty, 0, 2)],
            enumerationComplete: false);
        AssertEqual(matchConflictingSameIndexIncomplete[0].Kind, AmdAdlWhitePoint.BackupMatchKind.Unknown,
            "Conflicting same-index backup stays Unknown on incomplete enumeration");

        var matchConflictingSameIndexUnreliable = AmdAdlWhitePoint.MatchBackupDisplays(
            [SavedAdl("A", 0, 1)],
            [CurrentAdl("B", 0, 1), CurrentAdl(string.Empty, 0, 2)],
            enumerationComplete: true);
        AssertEqual(matchConflictingSameIndexUnreliable[0].Kind, AmdAdlWhitePoint.BackupMatchKind.Unknown,
            "Conflicting same-index backup stays Unknown when another current identity is missing");

        var savedLookup = new Dictionary<(int AdapterIndex, int DisplayIndex), AmdAdlWhitePoint.SavedDisplay>
        {
            [(0, 1)] = SavedAdl("A", 0, 1),
            [(0, 4)] = SavedAdl("B", 0, 4)
        };
        var displayA = new AmdAdlWhitePoint.EnumeratedDisplay(0, 1, "A", true);
        var displayBAtAIndex = new AmdAdlWhitePoint.EnumeratedDisplay(0, 1, "B", true);
        var displayEmptyAtAIndex = new AmdAdlWhitePoint.EnumeratedDisplay(0, 1, string.Empty, true);
        var displayBAtOwnIndex = new AmdAdlWhitePoint.EnumeratedDisplay(0, 4, "B", true);
        Assert(AmdAdlWhitePoint.IsSameIndexBackupCompatible(savedLookup[(0, 1)], displayA),
            "Same-index backup compatible when identities match");
        Assert(!AmdAdlWhitePoint.IsSameIndexBackupCompatible(savedLookup[(0, 1)], displayBAtAIndex),
            "Same-index backup incompatible when identities differ");
        Assert(AmdAdlWhitePoint.IsSameIndexBackupCompatible(savedLookup[(0, 1)], displayEmptyAtAIndex),
            "Same-index backup compatible when current identity is unavailable");
        AssertEqual(AmdAdlWhitePoint.FindSavedKeyForDisplay(savedLookup, displayA), ((int, int)?)(0, 1),
            "Matching same-index backup key found");
        Assert(AmdAdlWhitePoint.FindSavedKeyForDisplay(savedLookup, displayBAtAIndex) is null,
            "Incompatible same-index backup key rejected even if another entry shares its identity");
        AssertEqual(AmdAdlWhitePoint.FindSavedKeyForDisplay(savedLookup, displayEmptyAtAIndex), ((int, int)?)(0, 1),
            "Index fallback finds same-index backup when current identity is unavailable");
        AssertEqual(AmdAdlWhitePoint.FindSavedKeyForDisplay(savedLookup, displayBAtOwnIndex), ((int, int)?)(0, 4),
            "Matching same-index entry with own identity found");

        // Two current duplicate-identity displays must each capture their own original.
        var duplicateCurrentKeys = new HashSet<(int AdapterIndex, int DisplayIndex)> { (0, 1), (0, 2) };
        var duplicateSaved = new Dictionary<(int AdapterIndex, int DisplayIndex), AmdAdlWhitePoint.SavedDisplay>();
        var duplicateFirst = new AmdAdlWhitePoint.EnumeratedDisplay(0, 2, "A", true);
        var duplicateSecond = new AmdAdlWhitePoint.EnumeratedDisplay(0, 1, "A", true);
        Assert(AmdAdlWhitePoint.SelectRemapKeyForDisplay(duplicateSaved, duplicateFirst, duplicateCurrentKeys) is null,
            "Fresh duplicate-identity display captures its own backup first");
        duplicateSaved[(0, 2)] = SavedAdl("A", 0, 2);
        Assert(AmdAdlWhitePoint.SelectRemapKeyForDisplay(duplicateSaved, duplicateSecond, duplicateCurrentKeys) is null,
            "Second duplicate-identity display does not steal a backup at another current display's key");
        duplicateSaved[(0, 1)] = SavedAdl("A", 0, 1);
        // CI-F04 / HB-F03: verify production key retention instead of counting test inserts.
        var keptDupKeys = AmdAdlWhitePoint.SelectSavedKeysToKeepForApply(
            duplicateSaved,
            [duplicateFirst, duplicateSecond],
            duplicateCurrentKeys);
        Assert(keptDupKeys.Contains((0, 1)) && keptDupKeys.Contains((0, 2)) && keptDupKeys.Count == 2,
            "CI-F04: duplicate-identity displays keep both own backup keys");

        var renumberedSaved = new Dictionary<(int AdapterIndex, int DisplayIndex), AmdAdlWhitePoint.SavedDisplay>
        {
            [(0, 1)] = SavedAdl("A", 0, 1),
            [(0, 2)] = SavedAdl("A", 0, 2)
        };
        var renumberedTargets = new[]
        {
            new AmdAdlWhitePoint.EnumeratedDisplay(0, 3, "A", true),
            new AmdAdlWhitePoint.EnumeratedDisplay(0, 4, "A", true)
        };
        var renumberedCurrent = new HashSet<(int AdapterIndex, int DisplayIndex)> { (0, 3), (0, 4) };
        var keptRenumbered = AmdAdlWhitePoint.SelectSavedKeysToKeepForApply(
            renumberedSaved, renumberedTargets, renumberedCurrent);
        Assert(keptRenumbered.Contains((0, 1)) && keptRenumbered.Contains((0, 2)) && keptRenumbered.Count == 2,
            "HB-F03: two renumbered duplicate-identity displays claim distinct backup keys");

        var staleKeySaved = new Dictionary<(int AdapterIndex, int DisplayIndex), AmdAdlWhitePoint.SavedDisplay>
        {
            [(0, 5)] = SavedAdl("A", 0, 5)
        };
        AssertEqual(
            AmdAdlWhitePoint.SelectRemapKeyForDisplay(staleKeySaved, duplicateSecond, duplicateCurrentKeys),
            ((int, int)?)(0, 5),
            "Unoccupied renumbered backup key can still be remapped by identity");
        var occupiedKeys = new HashSet<(int AdapterIndex, int DisplayIndex)> { (0, 1), (0, 2), (0, 5) };
        Assert(AmdAdlWhitePoint.SelectRemapKeyForDisplay(staleKeySaved, duplicateSecond, occupiedKeys) is null,
            "Backup key occupied by a current display is never remapped away");

        // Apply keeps compatible backups for target displays instead of restoring and re-capturing them.
        var applySaved = new Dictionary<(int AdapterIndex, int DisplayIndex), AmdAdlWhitePoint.SavedDisplay>
        {
            [(0, 1)] = SavedAdl("A", 0, 1),
            [(0, 2)] = SavedAdl("OLD", 0, 2),
            [(0, 5)] = SavedAdl("C", 0, 5),
            [(0, 9)] = SavedAdl("LEFTOVER", 0, 9)
        };
        var applyTargets = new List<AmdAdlWhitePoint.EnumeratedDisplay>
        {
            new(0, 1, "A", true),
            new(0, 2, "NEW", true),
            new(0, 3, "C", true)
        };
        var applyCurrentKeys = new HashSet<(int AdapterIndex, int DisplayIndex)> { (0, 1), (0, 2), (0, 3) };
        var keepForApply = AmdAdlWhitePoint.SelectSavedKeysToKeepForApply(applySaved, applyTargets, applyCurrentKeys);
        Assert(keepForApply.Contains((0, 1)), "Same-index compatible backup is reused during Apply");
        Assert(keepForApply.Contains((0, 5)), "Vacant identity-matched backup is kept for remap during Apply");
        Assert(!keepForApply.Contains((0, 2)), "Conflicting same-index backup is not kept during Apply");
        Assert(!keepForApply.Contains((0, 9)), "Leftover backup for a non-target display is restored/pruned during Apply");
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
        AssertEqual(
            HardwareSelfTestService.CountLineStatuses(sampleReport),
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
        Assert(cpuSummary.Contains("(tier=U5)", StringComparison.Ordinal),
            "CPU summary keeps tier=U5 format");
        var qcomSummary = HardwareSelfTestService.FormatCpuSummary("Snapdragon X Elite X1E-80-100");
        Assert(qcomSummary.Contains("(tier=XE)", StringComparison.Ordinal),
            "Snapdragon summary exposes tier=XE");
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
}
