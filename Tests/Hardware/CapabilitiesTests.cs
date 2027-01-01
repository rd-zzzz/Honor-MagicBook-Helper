using Probe = HonorMagicBookHelper.HardwareProbeOutcome;
using Feature = HonorMagicBookHelper.HardwareFeature;
using State = HonorMagicBookHelper.HardwareCapabilityState;

namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static void VerifyCoreVisibility()
    {
        var now = DateTime.UtcNow;
        var id = new HardwareIdentityInfo("HONOR", "Model", "1", "", "");
        var cache = new CoreControlCache();
        string? stored = null;
        CoreControlVisibility Read(bool recover = false)
        {
            var caps = HardwareCapabilitiesReader.Evaluate(id,
                HardwareCapabilityRecord.TryParse(stored, out var parsed) ? parsed : null,
                false, null, null, null, false, now);
            return cache.Evaluate(caps, now, recover, recover, recover);
        }
        AssertEqual(Read(), default(CoreControlVisibility), "Fresh install");
        var rejected = HardwareCapabilityRecord.Create(id.Fingerprint, now, Probe.Unsupported,
            Probe.Unsupported, Probe.Unsupported, Probe.Unknown, PerformanceWriteEvidence.None,
            Probe.Unknown, Probe.Unknown, false);
        stored = rejected.Serialize();
        AssertEqual(Read(), new CoreControlVisibility(true, true, true), "Explicit rejection on old schema");
        AssertEqual(Read(true), default(CoreControlVisibility), "Keep restore and schedule access");
        Assert(Read().HideCharge, "Recovery flag clears");
        stored = (rejected with { BacklightFixedRead = Probe.Supported }).Serialize();
        AssertEqual(Read(), new CoreControlVisibility(true, false, true), "Independent timeout");
        stored = (rejected with { BacklightTimeoutRead = Probe.Unavailable }).Serialize();
        AssertEqual(Read(), new CoreControlVisibility(true, false, false), "Conflict and timeout remain usable");
        now = now.AddDays(1);
        AssertEqual(Read(), default(CoreControlVisibility), "Expired negative evidence");
        stored = (rejected with { SampledAtUtc = now }).Serialize();
        Assert(Read().HideLevel, "Recheck after expiry");
        id = id with { BiosVersion = "2" };
        AssertEqual(Read(), default(CoreControlVisibility), "BIOS change");
        stored = "broken";
        AssertEqual(Read(), default(CoreControlVisibility), "Corrupt external state");
        stored = (rejected with { Fingerprint = id.Fingerprint, SampledAtUtc = now.AddMinutes(1) }).Serialize();
        AssertEqual(Read(), default(CoreControlVisibility), "Future sample cannot hide features");
    }

    private static void VerifyHardwareCapabilities()
    {
        var zqcIdentity = new HardwareIdentityInfo("HONOR", "ZQC-P", "1.12", "ZhuqueC", "C233");
        var zqcBiosNext = new HardwareIdentityInfo("HONOR", "ZQC-P", "1.13", "ZhuqueC", "C233");
        var mraIdentity = new HardwareIdentityInfo("HONOR", "MRA-XXX", "3.05", "MRA-XXX", "C233");
        var dirtyIdentity = new HardwareIdentityInfo("Honor|Co", "MRA~W5651", "Default string", " ", "C233\nX");

        Assert(!dirtyIdentity.Fingerprint.Contains('|'), "fingerprint strips pipe delimiter");
        Assert(dirtyIdentity.Fingerprint.Contains("UNKNOWN", StringComparison.Ordinal), "placeholder BIOS normalizes to UNKNOWN");

        // 1. Fresh install (no cached record, no legacy flags).
        var freshMra = HardwareCapabilitiesReader.Evaluate(
            mraIdentity, null, snapshotFresh: false, sampledAtUtc: null,
            legacyFnLockSupported: null, legacyLidOpenSupported: null, hunterModeActive: false);
        AssertEqual(freshMra.Get(Feature.BatteryThresholds).Read, State.Unknown,
            "fresh install battery read starts Unknown");
        Assert(freshMra.ShouldExpose(Feature.BatteryThresholds), "existing core feature stays visible when Unknown");
        Assert(!freshMra.ShouldExpose(Feature.FnLock), "FnLock hidden until probed");
        Assert(!freshMra.ShouldExpose(Feature.KeyboardBacklightAuto), "Auto backlight hidden when Unverified");
        Assert(!freshMra.ShouldExpose(Feature.MagneticCamera), "Magnetic camera hidden when Unknown");
        Assert(freshMra.ShouldExpose(Feature.PerformanceMode),
            "performance mode is exposed by default across HONOR models");
        Assert(freshMra.CanAuthorizeWrite(Feature.PerformanceMode, requireFresh: false),
            "interactive performance mode write is allowed by default across HONOR models");
        Assert(!freshMra.CanAuthorizeWrite(Feature.PerformanceMode, requireFresh: true),
            "automatic performance activation requires a fresh capability snapshot");

        // 2. Legacy v3.2.5 upgrade (null capability cache, legacy FnLock/LidOpen flags present).
        var upgradedZqc = HardwareCapabilitiesReader.Evaluate(
            zqcIdentity, null, snapshotFresh: false, sampledAtUtc: null,
            legacyFnLockSupported: true, legacyLidOpenSupported: false, hunterModeActive: false);
        AssertEqual(upgradedZqc.Get(Feature.FnLock).Read, State.Supported,
            "legacy FnLockSupported=true preserved on upgrade");
        Assert(upgradedZqc.ShouldExpose(Feature.FnLock), "legacy FnLock remains visible");
        AssertEqual(upgradedZqc.Get(Feature.LidOpenPowerOn).Read, State.Unsupported,
            "legacy LidOpenPowerOnSupported=false preserved on upgrade");
        Assert(!upgradedZqc.ShouldExpose(Feature.LidOpenPowerOn), "legacy unsupported LidOpen remains hidden");
        Assert(upgradedZqc.ShouldExpose(Feature.PerformanceMode), "ZQC-P performance mode remains visible on upgrade");

        // 3. Upgrade from model-whitelisted build: PerformanceWriteEvidence.None on MRA still enables 0x0F04.
        var t0 = new DateTime(2026, 12, 30, 8, 0, 0, DateTimeKind.Utc);
        var mraReadOnly = HardwareCapabilityRecord.Create(
            mraIdentity.Fingerprint, t0,
            Probe.Supported,
            Probe.Supported,
            Probe.Supported,
            Probe.Supported,
            PerformanceWriteEvidence.None,
            Probe.Supported,
            Probe.Unsupported,
            hunterModeObserved: false);
        var mraEvaluated = HardwareCapabilitiesReader.Evaluate(
            mraIdentity, mraReadOnly, snapshotFresh: true, sampledAtUtc: t0,
            legacyFnLockSupported: null, legacyLidOpenSupported: null, hunterModeActive: false, utcNow: t0);
        AssertEqual(mraEvaluated.Get(Feature.PerformanceMode).Read, State.Supported,
            "MRA 0x0E04 read reports Supported");
        AssertEqual(mraEvaluated.Get(Feature.PerformanceMode).Write, State.Supported,
            "MRA 0x0F04 write is enabled across HONOR models");
        Assert(mraEvaluated.ShouldExpose(Feature.PerformanceMode), "MRA performance toggle is shown");
        Assert(mraEvaluated.CanAuthorizeWrite(Feature.PerformanceMode, requireFresh: true),
            "fresh matching MRA snapshot authorizes performance write");
        Assert(mraEvaluated.CanAuthorizeWrite(Feature.BatteryThresholds, requireFresh: true),
            "fresh supported core battery read allows existing write path");

        // 4. Transient failure (Unavailable) -> retryable, blocks new write authorization, then recovers.
        var zqcUnavailableRecord = HardwareCapabilityRecord.Create(
            zqcIdentity.Fingerprint, t0,
            Probe.Unavailable,
            Probe.Unavailable,
            Probe.Unavailable,
            Probe.Unavailable,
            PerformanceWriteEvidence.ConfirmedWrite,
            Probe.Unavailable,
            Probe.Unavailable,
            hunterModeObserved: false);
        var zqcUnavailable = HardwareCapabilitiesReader.Evaluate(
            zqcIdentity, zqcUnavailableRecord, snapshotFresh: true, sampledAtUtc: t0,
            legacyFnLockSupported: true, legacyLidOpenSupported: true, hunterModeActive: false, utcNow: t0);
        AssertEqual(zqcUnavailable.Get(Feature.BatteryThresholds).Read, State.Unavailable,
            "transient battery failure maps to Unavailable");
        Assert(zqcUnavailable.ShouldExpose(Feature.BatteryThresholds),
            "single transient failure does not permanently hide battery protection");
        Assert(zqcUnavailable.ShouldExpose(Feature.PerformanceMode),
            "transient failure keeps performance entry visible for retry");
        Assert(!zqcUnavailable.CanAuthorizeWrite(Feature.PerformanceMode, requireFresh: true),
            "Unavailable blocks performance write authorization");
        Assert(!zqcUnavailable.CanAuthorizeWrite(Feature.BatteryThresholds, requireFresh: true),
            "Unavailable blocks battery write authorization");
        AssertEqual(zqcUnavailable.Get(Feature.FnLock).Read, State.Unavailable,
            "fresh Unavailable probe overrides legacy FnLock flag");

        var zqcRecoveredRecord = zqcUnavailableRecord with
        {
            SampledAtUtc = t0.AddSeconds(10),
            BatteryThresholdsRead = Probe.Supported,
            BacklightFixedRead = Probe.Supported,
            PerformanceModeRead = Probe.Supported,
            FnLockRead = Probe.Supported
        };
        var zqcRecovered = HardwareCapabilitiesReader.Evaluate(
            zqcIdentity, zqcRecoveredRecord, snapshotFresh: true, sampledAtUtc: t0.AddSeconds(10),
            legacyFnLockSupported: true, legacyLidOpenSupported: true, hunterModeActive: false, utcNow: t0.AddSeconds(11));
        Assert(zqcRecovered.CanAuthorizeWrite(Feature.PerformanceMode, requireFresh: true),
            "recovery after transient failure restores write authorization");
        AssertEqual(zqcRecovered.Get(Feature.FnLock).Read, State.Supported, "recovery restores FnLock read");

        // 5. Stale snapshot must not authorize fresh-required writes.
        var zqcStale = HardwareCapabilitiesReader.Evaluate(
            zqcIdentity, zqcRecoveredRecord, snapshotFresh: false, sampledAtUtc: t0,
            legacyFnLockSupported: true, legacyLidOpenSupported: true, hunterModeActive: false);
        Assert(!zqcStale.IsFresh, "stale snapshot clears IsFresh");
        Assert(!zqcStale.CanAuthorizeWrite(Feature.PerformanceMode, requireFresh: true),
            "stale snapshot cannot authorize fresh-required write");
        Assert(zqcStale.CanAuthorizeWrite(Feature.PerformanceMode, requireFresh: false),
            "performance mode remains interactively actionable when poll is merely aged");

        // 6. Explicit rejection hides entry until BIOS update invalidates record.
        var rejectedRecord = zqcRecoveredRecord with { PerformanceModeWrite = PerformanceWriteEvidence.ExplicitlyRejected };
        var zqcRejected = HardwareCapabilitiesReader.Evaluate(
            zqcIdentity, rejectedRecord, snapshotFresh: true, sampledAtUtc: t0,
            legacyFnLockSupported: true, legacyLidOpenSupported: true, hunterModeActive: false, utcNow: t0);
        AssertEqual(zqcRejected.Get(Feature.PerformanceMode).Write, State.Unsupported,
            "explicit BIOS rejection disables performance write");
        Assert(!zqcRejected.ShouldExpose(Feature.PerformanceMode), "rejected performance write hides entry");

        var afterBiosUpdate = HardwareCapabilitiesReader.Evaluate(
            zqcBiosNext, rejectedRecord, snapshotFresh: true, sampledAtUtc: t0,
            legacyFnLockSupported: null, legacyLidOpenSupported: null, hunterModeActive: false, utcNow: t0);
        AssertEqual(afterBiosUpdate.Get(Feature.PerformanceMode).Read, State.Unknown,
            "BIOS version change invalidates cached probe results");
        AssertEqual(afterBiosUpdate.Get(Feature.PerformanceMode).Write, State.Supported,
            "BIOS version change clears stale rejection and restores default support");
        Assert(!afterBiosUpdate.IsFresh, "mismatched fingerprint cannot produce a fresh capability view");

        // 7. Serialization round-trip (including legacy VerifiedModel token) + corrupt/mixed overwrite matrix.
        var serialized = mraReadOnly.Serialize();
        Assert(HardwareCapabilityRecord.TryParse(serialized, out var parsed), "valid capability record parses");
        AssertEqual(parsed, mraReadOnly, "capability record round-trips exactly");
        var legacyVerifiedRaw = (mraReadOnly with { PerformanceModeWrite = PerformanceWriteEvidence.VerifiedModel }).Serialize();
        Assert(HardwareCapabilityRecord.TryParse(legacyVerifiedRaw, out var legacyParsed)
            && legacyParsed.PerformanceModeWrite == PerformanceWriteEvidence.VerifiedModel,
            "legacy VerifiedModel token still parses cleanly");
        Assert(!HardwareCapabilityRecord.TryParse(null, out _), "null rejected");
        Assert(!HardwareCapabilityRecord.TryParse("99|" + serialized[2..], out _), "unknown schema rejected");
        Assert(!HardwareCapabilityRecord.TryParse("1||1|Supported|Supported|Supported|Supported|None|Supported|Supported|0", out _),
            "empty fingerprint rejected");
        Assert(!HardwareCapabilityRecord.TryParse("1|FP|999999999999999999999|Supported|Supported|Supported|Supported|None|Supported|Supported|0", out _),
            "out-of-range ticks rejected");
        Assert(!HardwareCapabilityRecord.TryParse("1|FP|1|Bogus|Supported|Supported|Supported|None|Supported|Supported|0", out _),
            "invalid enum rejected");
        AssertEqual(HardwareCapabilityPolicy.MergeProbeOutcome(Probe.Supported, Probe.Unknown),
            Probe.Supported, "Unknown does not overwrite prior probe outcome");
        AssertEqual(HardwareCapabilityPolicy.MergeProbeOutcome(Probe.Supported, Probe.Unavailable),
            Probe.Unavailable, "Unavailable replaces stale success until retry succeeds");
        var summary = mraEvaluated.FormatSummaryLines();
        foreach (var feature in Enum.GetValues<Feature>())
            Assert(summary.Count(line => line.StartsWith($"{feature}:", StringComparison.Ordinal)) == 1,
                $"Summary includes {feature} once");
    }
}
