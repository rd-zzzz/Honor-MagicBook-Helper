using Adl = HonorMagicBookHelper.AmdAdlWhitePoint;
using BackupMatchKind = HonorMagicBookHelper.AmdAdlWhitePoint.BackupMatchKind;

namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static void VerifyGamutReadback()
    {
        // AMD ADL white-point helpers (BasicDisplayAdapter.dll sub_18005DF60 / sub_18005DB50).
        AssertEqual(Adl.DisplayLogicalIndexOffset, 0x00, "ADLDisplayInfo logical display index offset = 0x00");
        AssertEqual(Adl.DisplayLogicalAdapterIndexOffset, 0x08, "ADLDisplayInfo logical adapter index offset = 0x08");
        AssertEqual(Adl.DisplayInfoValueOffset, 0x224, "ADLDisplayInfo info value offset = 0x224");
        AssertEqual(Adl.GamutRefDestination, 0, "ADLGamutReference destination = 0");
        AssertEqual(Adl.GamutRefSource, 1, "ADL_GAMUT_REFERENCE_SOURCE = 1");
        AssertEqual(System.Runtime.InteropServices.Marshal.SizeOf<Adl.AdlGamutData>(), 0x2C,
            "ADLGamutData is 44 bytes (0x2C)");
        AssertEqual(Adl.ComputeWhitePoint10000(1.0, 1.0, 1.0), (3127, 3290),
            "Unit gains match CIE 1931 D65 white point");
        var warmWp = Adl.ComputeWhitePoint10000(1.0, 1.0, 0.81900);
        Assert(warmWp.X > 3127 && warmWp.Y > 3290, "Warm blue attenuation shifts white point warmer");
        AssertEqual(Adl.ComputeWhitePoint10000(0.0, 0.0, 0.0), (3127, 3290), "Zero gains fall back safely to D65");
        Assert(Adl.SupportsCustomWhitePoint(0x08, 0x10), "Custom gamut 0x08 + wp 0x10 supported");
        Assert(!Adl.SupportsCustomWhitePoint(0x07, 0x10), "Missing gamut custom bit rejected");
        Assert(!Adl.SupportsCustomWhitePoint(0x08, 0x0F), "Missing white-point custom bit rejected");
        var gamut = Adl.BuildWhitePointGamutData(warmWp.X, warmWp.Y);
        AssertEqual(gamut.Feature, Adl.GamutFeatureWhitePoint, "Gamut feature = WHITEPOINT (1)");
        AssertEqual(gamut.PredefinedGamut, Adl.GamutSpaceCustom, "Gamut space = CUSTOM (8)");
        AssertEqual(gamut.WhitePointX, warmWp.X, "Gamut white-point X stored");
        AssertEqual(gamut.WhitePointY, warmWp.Y, "Gamut white-point Y stored");

        // E4/E8/E10 helpers: readback tolerance, structured open failures, enumeration summary.
        var expectedGamut = Adl.BuildWhitePointGamutData(3127, 3290);
        var matchingGamut = expectedGamut;
        Assert(Adl.MatchesWhitePoint(expectedGamut, matchingGamut), "Readback exact match accepted");
        var nearGamut = expectedGamut;
        nearGamut.WhitePointX += Adl.WhitePointReadbackTolerance;
        nearGamut.WhitePointY -= Adl.WhitePointReadbackTolerance;
        Assert(Adl.MatchesWhitePoint(expectedGamut, nearGamut),
            "Readback within driver quantization tolerance accepted");
        var offGamut = expectedGamut;
        offGamut.WhitePointX += Adl.WhitePointReadbackTolerance + 1;
        Assert(!Adl.MatchesWhitePoint(expectedGamut, offGamut), "Readback outside tolerance rejected");
        var wrongFeature = matchingGamut;
        wrongFeature.Feature = 0;
        Assert(!Adl.MatchesWhitePoint(expectedGamut, wrongFeature), "Readback Feature mismatch rejected");
        var wrongGamut = matchingGamut;
        wrongGamut.PredefinedGamut = 7;
        Assert(!Adl.MatchesWhitePoint(expectedGamut, wrongGamut), "Readback PredefinedGamut mismatch rejected");

        Assert(Adl.IsPermanentOpenFailure(Adl.OpenFailure.LibraryAbsent),
            "Absent ADL library is a permanent probe failure");
        Assert(Adl.IsPermanentOpenFailure(Adl.OpenFailure.ExportsMissing),
            "Missing ADL exports are a permanent probe failure");
        Assert(!Adl.IsPermanentOpenFailure(Adl.OpenFailure.InitializationFailed), "ADL init failure stays transient");
        Assert(!Adl.IsPermanentOpenFailure(Adl.OpenFailure.None), "Successful open is not a failure");

        var capsAccumulator = new Adl.CapsAccumulator();
        capsAccumulator.Record(new Adl.AdlGamutInfo { SupportedGamutSpace = 0x07, SupportedWhitePoint = 0x10 });
        capsAccumulator.Record(new Adl.AdlGamutInfo { SupportedGamutSpace = 0x08, SupportedWhitePoint = 0x10 });
        capsAccumulator.Record(new Adl.AdlGamutInfo { SupportedGamutSpace = 0x09, SupportedWhitePoint = 0x11 });
        AssertEqual(capsAccumulator.Summary, "space=0x8, wp=0x10",
            "Probe summary reports first capable display caps, not last display caps");
        AssertEqual(capsAccumulator.FirstObserved, "space=0x7, wp=0x10",
            "First observed caps retained for diagnostics");
        var noCapableCaps = new Adl.CapsAccumulator();
        noCapableCaps.Record(new Adl.AdlGamutInfo { SupportedGamutSpace = 0x07, SupportedWhitePoint = 0x10 });
        noCapableCaps.Record(new Adl.AdlGamutInfo { SupportedGamutSpace = 0x09, SupportedWhitePoint = 0x0F });
        AssertEqual(noCapableCaps.Summary, "space=0x7, wp=0x10",
            "Without capable display summary keeps first observed caps");
        var qualifyingCaps = new Adl.CapsAccumulator();
        qualifyingCaps.Record(new Adl.AdlGamutInfo { SupportedGamutSpace = 0x07, SupportedWhitePoint = 0x10 });
        qualifyingCaps.Record(new Adl.AdlGamutInfo { SupportedGamutSpace = 0x0A, SupportedWhitePoint = 0x11 });
        qualifyingCaps.Record(new Adl.AdlGamutInfo { SupportedGamutSpace = 0x0C, SupportedWhitePoint = 0x12 });
        AssertEqual(qualifyingCaps.Summary, "space=0xA, wp=0x11",
            "First capable display caps are kept when a later capable display differs");
    }

    private static void VerifyDisplayIdentity()
    {
        // Display identity helpers for crash-safe ADL backup matching.
        AssertEqual(Adl.BuildDisplayIdentity(" PCI\\VEN_1002 ", " BOE CQ ", " BOE ", 3),
            "PCI\\VEN_1002|BOE CQ|BOE|c3", "Display identity trims and includes connector");
        AssertEqual(Adl.BuildDisplayIdentity("adapter", " ", " ", 3), string.Empty,
            "Display identity stays empty without display names so index fallback applies");
        var identityBuffer = new byte[12];
        System.Text.Encoding.ASCII.GetBytes("BOE CQ").CopyTo(identityBuffer, 0);
        AssertEqual(Adl.ReadFixedAnsiString(identityBuffer, 0, 12), "BOE CQ",
            "Fixed ADL string stops at NUL and trims");
        AssertEqual(Adl.ReadFixedAnsiString(new byte[] { 1, 2, 3 }, 0, 3), string.Empty,
            "Non-printable fixed string falls back to empty");
        AssertEqual(Adl.ReadFixedAnsiString(identityBuffer, 8, 12), string.Empty,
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
        _ = Adl.ProbeDiagnostics();
        AssertEqual((bool)probePermanentField.GetValue(null)!, beforePermanent,
            "ProbeDiagnostics leaves permanent probe cache unchanged");
        AssertEqual((long)probeTickField.GetValue(null)!, beforeTick,
            "ProbeDiagnostics leaves transient probe retry timestamp unchanged");
        AssertEqual((bool)probeAvailableField.GetValue(null)!, beforeAvailable,
            "ProbeDiagnostics leaves _available probe cache unchanged");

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
    }

    private static void VerifyBackupStorage()
    {
        // E5/E6 backup serialization and matching helpers.
        var backupEntries = new List<Adl.SavedDisplay>
        {
            new(1, 2, "PCI\\VEN_1002|BOE CQ|BOE|c3", new Adl.AdlGamutData
            {
                Feature = 1, PredefinedGamut = 8, PredefinedWhitePoint = 0,
                WhitePointX = 3127, WhitePointY = 3290,
                RedX = 111, RedY = 222, GreenX = 333, GreenY = 444, BlueX = 555, BlueY = 666
            }),
            new(0, 1, string.Empty, new Adl.AdlGamutData
            {
                Feature = 3, PredefinedGamut = 4, PredefinedWhitePoint = 5,
                WhitePointX = 6, WhitePointY = 7,
                RedX = 8, RedY = 9, GreenX = 10, GreenY = 11, BlueX = 12, BlueY = 13
            })
        };
        var serializedBackup = Adl.SerializeBackup(backupEntries);
        Assert(Adl.TryLoadOriginals(() => throw new FileNotFoundException(), out var empty) && empty.Count == 0,
            "A fresh install has no saved displays");
        var disk = serializedBackup;
        foreach (var read in new Func<byte[]>[] { () => throw new IOException(), () => throw new UnauthorizedAccessException(), () => [1] })
        {
            if (Adl.TryLoadOriginals(read, out _))
                disk = [];
            Assert(Adl.TryLoadOriginals(() => disk, out var recovered) && recovered.Count == 2,
                "Transient and malformed reads cannot replace the original backup");
        }
        Assert(Adl.TryDeserializeBackup(serializedBackup, out var parsedBackup) && parsedBackup.Count == 2,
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
        Assert(!Adl.TryDeserializeBackup(corruptMagic, out _), "Backup with bad magic rejected");
        Assert(!Adl.TryDeserializeBackup(serializedBackup.AsSpan(0, serializedBackup.Length - 1), out _),
            "Truncated backup rejected");
        Assert(!Adl.TryDeserializeBackup(serializedBackup.Concat(new byte[] { 0 }).ToArray(), out _),
            "Backup with trailing bytes rejected");
        var oversizedCount = (byte[])serializedBackup.Clone();
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(oversizedCount.AsSpan(8, 4), 1000);
        Assert(!Adl.TryDeserializeBackup(oversizedCount, out _), "Backup with excessive entry count rejected");
        var negativeIdentity = (byte[])serializedBackup.Clone();
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(negativeIdentity.AsSpan(20, 4), -1);
        Assert(!Adl.TryDeserializeBackup(negativeIdentity, out _), "Backup with negative identity length rejected");
        Assert(!Adl.TryDeserializeBackup(new byte[] { 1, 2, 3 }, out _), "Short backup rejected");

        var atomicBackupDir = Path.Combine(Path.GetTempPath(), "HonorAdlBackupTest_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(atomicBackupDir);
            var backupPath = Path.Combine(atomicBackupDir, "amd-adl-whitepoint.bin");
            Adl.WriteBackupAtomically(backupPath, backupEntries);
            Assert(File.ReadAllBytes(backupPath).SequenceEqual(serializedBackup),
                "Atomic ADL backup writes serialized bytes");
            Assert(Directory.GetFiles(atomicBackupDir, "*.tmp").Length == 0, "Atomic ADL backup leaves no temp file");
            Adl.WriteBackupAtomically(backupPath, [backupEntries[0]]);
            Assert(Adl.TryDeserializeBackup(File.ReadAllBytes(backupPath), out var overwritten)
                && overwritten.Count == 1 && overwritten[0].AdapterIndex == 1,
                "Atomic ADL backup overwrites atomically with new contents");
            Assert(Directory.GetFiles(atomicBackupDir, "*.tmp").Length == 0,
                "Atomic ADL overwrite leaves no temp file");
        }
        finally
        {
            try { Directory.Delete(atomicBackupDir, recursive: true); } catch { }
        }
    }

    private static void VerifyBackupMatching()
    {
        // E6/E5 matching: reindexed identity matches, stale displays prune only on complete enumeration.
        static Adl.SavedDisplay SavedAdl(string identity, int adapter, int display)
            => new(adapter, display, identity,
                new Adl.AdlGamutData { Feature = 1, PredefinedGamut = 8, WhitePointX = 10, WhitePointY = 20 });
        static Adl.DisplayRef CurrentAdl(string identity, int adapter, int display)
            => new(adapter, display, identity);

        var matchReindex = Adl.MatchBackupDisplays(
            [SavedAdl("A", 0, 1)],
            [CurrentAdl("A", 0, 3)],
            enumerationComplete: true);
        AssertEqual(matchReindex[0].Kind, Adl.BackupMatchKind.Matched,
            "Reindexed display matches saved backup by identity");
        AssertEqual(matchReindex[0].Current.DisplayIndex, 3, "Matched backup restores using current display index");

        static void Check(string identity, Adl.DisplayRef[] displays, bool complete,
            BackupMatchKind expected, string message)
        {
            var matches = Adl.MatchBackupDisplays([SavedAdl(identity, 0, 1)], displays, complete);
            AssertEqual(matches[0].Kind, expected, message);
        }

        Check("A", [CurrentAdl("B", 0, 1)], true, BackupMatchKind.Stale,
            "Saved display now replaced by different identity is stale on complete enumeration");
        Check("A", [CurrentAdl("B", 0, 1)], false, BackupMatchKind.Unknown,
            "Incomplete enumeration never prunes saved backup");
        Check("A", [], true, BackupMatchKind.Unknown,
            "Empty display enumeration never prunes saved backup");
        Check("A", [CurrentAdl(string.Empty, 0, 3)], true, BackupMatchKind.Unknown,
            "Missing current identities prevent pruning a saved backup");
        Check(string.Empty, [CurrentAdl("A", 0, 1)], true, BackupMatchKind.Matched,
            "Index fallback matches saved backup without identity");
        Check(string.Empty, [CurrentAdl("A", 0, 2)], true, BackupMatchKind.Stale,
            "Missing saved identity with changed index is stale on complete enumeration");
        var matchDuplicate = Adl.MatchBackupDisplays(
            [SavedAdl("A", 0, 1), SavedAdl("A", 0, 2)],
            [CurrentAdl("A", 0, 2), CurrentAdl("A", 0, 1)],
            enumerationComplete: true);
        AssertEqual(matchDuplicate[0].Current.DisplayIndex, 1, "Duplicate identical monitors prefer exact saved index");
        AssertEqual(matchDuplicate[1].Current.DisplayIndex, 2, "Duplicate identical monitors keep distinct matches");

        var matchDuplicateOneGone = Adl.MatchBackupDisplays(
            [SavedAdl("A", 0, 1), SavedAdl("A", 0, 2)],
            [CurrentAdl("A", 0, 1)],
            enumerationComplete: true);
        AssertEqual(matchDuplicateOneGone[0].Kind, Adl.BackupMatchKind.Matched, "Remaining duplicate monitor matches");
        AssertEqual(matchDuplicateOneGone[1].Kind, Adl.BackupMatchKind.Stale,
            "Disconnected duplicate monitor backup is stale");

        Check(string.Empty, [CurrentAdl("A", 0, 2), CurrentAdl(string.Empty, 0, 3)], true, BackupMatchKind.Unknown,
            "Unreliable current identities prevent pruning an identityless saved backup");
        Check(string.Empty, [CurrentAdl("A", 0, 2)], true, BackupMatchKind.Stale,
            "Reliable complete enumeration prunes an identityless missing saved backup");
        Check("A", [CurrentAdl("B", 0, 1), CurrentAdl(string.Empty, 0, 2)], false, BackupMatchKind.Unknown,
            "Conflicting same-index backup stays Unknown on incomplete enumeration");
        Check("A", [CurrentAdl("B", 0, 1), CurrentAdl(string.Empty, 0, 2)], true, BackupMatchKind.Unknown,
            "Conflicting same-index backup stays Unknown when another current identity is missing");

        var savedLookup = new Dictionary<(int AdapterIndex, int DisplayIndex), Adl.SavedDisplay>
        {
            [(0, 1)] = SavedAdl("A", 0, 1),
            [(0, 4)] = SavedAdl("B", 0, 4)
        };
        var displayA = new Adl.EnumeratedDisplay(0, 1, "A", true);
        var displayBAtAIndex = new Adl.EnumeratedDisplay(0, 1, "B", true);
        var displayEmptyAtAIndex = new Adl.EnumeratedDisplay(0, 1, string.Empty, true);
        var displayBAtOwnIndex = new Adl.EnumeratedDisplay(0, 4, "B", true);
        Assert(Adl.IsSameIndexBackupCompatible(savedLookup[(0, 1)], displayA),
            "Same-index backup compatible when identities match");
        Assert(!Adl.IsSameIndexBackupCompatible(savedLookup[(0, 1)], displayBAtAIndex),
            "Same-index backup incompatible when identities differ");
        Assert(Adl.IsSameIndexBackupCompatible(savedLookup[(0, 1)], displayEmptyAtAIndex),
            "Same-index backup compatible when current identity is unavailable");
        AssertEqual(Adl.FindSavedKeyForDisplay(savedLookup, displayA), ((int, int)?)(0, 1),
            "Matching same-index backup key found");
        Assert(Adl.FindSavedKeyForDisplay(savedLookup, displayBAtAIndex) is null,
            "Incompatible same-index backup key rejected even if another entry shares its identity");
        AssertEqual(Adl.FindSavedKeyForDisplay(savedLookup, displayEmptyAtAIndex), ((int, int)?)(0, 1),
            "Index fallback finds same-index backup when current identity is unavailable");
        AssertEqual(Adl.FindSavedKeyForDisplay(savedLookup, displayBAtOwnIndex), ((int, int)?)(0, 4),
            "Matching same-index entry with own identity found");

        // Two current duplicate-identity displays must each capture their own original.
        var duplicateCurrentKeys = new HashSet<(int AdapterIndex, int DisplayIndex)> { (0, 1), (0, 2) };
        var duplicateSaved = new Dictionary<(int AdapterIndex, int DisplayIndex), Adl.SavedDisplay>();
        var duplicateFirst = new Adl.EnumeratedDisplay(0, 2, "A", true);
        var duplicateSecond = new Adl.EnumeratedDisplay(0, 1, "A", true);
        Assert(Adl.SelectRemapKeyForDisplay(duplicateSaved, duplicateFirst, duplicateCurrentKeys) is null,
            "Fresh duplicate-identity display captures its own backup first");
        duplicateSaved[(0, 2)] = SavedAdl("A", 0, 2);
        Assert(Adl.SelectRemapKeyForDisplay(duplicateSaved, duplicateSecond, duplicateCurrentKeys) is null,
            "Second duplicate-identity display does not steal a backup at another current display's key");
        duplicateSaved[(0, 1)] = SavedAdl("A", 0, 1);
        // verify production key retention instead of counting test inserts.
        var keptDupKeys = Adl.SelectSavedKeysToKeepForApply(
            duplicateSaved,
            [duplicateFirst, duplicateSecond],
            duplicateCurrentKeys);
        Assert(keptDupKeys.Contains((0, 1)) && keptDupKeys.Contains((0, 2)) && keptDupKeys.Count == 2,
            "duplicate-identity displays keep both own backup keys");

        var renumberedSaved = new Dictionary<(int AdapterIndex, int DisplayIndex), Adl.SavedDisplay>
        {
            [(0, 1)] = SavedAdl("A", 0, 1),
            [(0, 2)] = SavedAdl("A", 0, 2)
        };
        var renumberedTargets = new[]
        {
            new Adl.EnumeratedDisplay(0, 3, "A", true),
            new Adl.EnumeratedDisplay(0, 4, "A", true)
        };
        var renumberedCurrent = new HashSet<(int AdapterIndex, int DisplayIndex)> { (0, 3), (0, 4) };
        var keptRenumbered = Adl.SelectSavedKeysToKeepForApply(
            renumberedSaved, renumberedTargets, renumberedCurrent);
        Assert(keptRenumbered.Contains((0, 1)) && keptRenumbered.Contains((0, 2)) && keptRenumbered.Count == 2,
            "two renumbered duplicate-identity displays claim distinct backup keys");

        var staleKeySaved = new Dictionary<(int AdapterIndex, int DisplayIndex), Adl.SavedDisplay>
        {
            [(0, 5)] = SavedAdl("A", 0, 5)
        };
        AssertEqual(Adl.SelectRemapKeyForDisplay(staleKeySaved, duplicateSecond, duplicateCurrentKeys),
            ((int, int)?)(0, 5),
            "Unoccupied renumbered backup key can still be remapped by identity");
        var occupiedKeys = new HashSet<(int AdapterIndex, int DisplayIndex)> { (0, 1), (0, 2), (0, 5) };
        Assert(Adl.SelectRemapKeyForDisplay(staleKeySaved, duplicateSecond, occupiedKeys) is null,
            "Backup key occupied by a current display is never remapped away");

        // Apply keeps compatible backups for target displays instead of restoring and re-capturing them.
        var applySaved = new Dictionary<(int AdapterIndex, int DisplayIndex), Adl.SavedDisplay>
        {
            [(0, 1)] = SavedAdl("A", 0, 1),
            [(0, 2)] = SavedAdl("OLD", 0, 2),
            [(0, 5)] = SavedAdl("C", 0, 5),
            [(0, 9)] = SavedAdl("LEFTOVER", 0, 9)
        };
        var applyTargets = new List<Adl.EnumeratedDisplay>
        {
            new(0, 1, "A", true),
            new(0, 2, "NEW", true),
            new(0, 3, "C", true)
        };
        var applyCurrentKeys = new HashSet<(int AdapterIndex, int DisplayIndex)> { (0, 1), (0, 2), (0, 3) };
        var keepForApply = Adl.SelectSavedKeysToKeepForApply(applySaved, applyTargets, applyCurrentKeys);
        Assert(keepForApply.Contains((0, 1)), "Same-index compatible backup is reused during Apply");
        Assert(keepForApply.Contains((0, 5)), "Vacant identity-matched backup is kept for remap during Apply");
        Assert(!keepForApply.Contains((0, 2)), "Conflicting same-index backup is not kept during Apply");
        Assert(!keepForApply.Contains((0, 9)), "Leftover backup for a non-target display is restored/pruned during Apply");
    }
}
