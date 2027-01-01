namespace HonorMagicBookHelper;

/// <summary>
/// Pure capability evaluation rules shared by the tray, control panel, self-test, and
/// privileged execution paths. BIOS high performance mode (0x0F04) is enabled across HONOR
/// models unless explicitly rejected or transiently unavailable; automatic activation still
/// requires matching fresh evidence, transient failures remain retryable without hiding
/// existing features, and any model or BIOS firmware change invalidates cached records.
/// </summary>
internal static class HardwareCapabilityPolicy
{
    internal static HardwareCapabilityRecord? ReconcileRecordForIdentity(
        HardwareCapabilityRecord? cached,
        string currentFingerprint)
    {
        if (cached is not { } record
            || record.SchemaVersion != HardwareCapabilityRecord.CurrentSchemaVersion
            || string.IsNullOrWhiteSpace(currentFingerprint)
            || string.IsNullOrWhiteSpace(record.Fingerprint))
            return null;

        return string.Equals(record.Fingerprint, currentFingerprint, StringComparison.Ordinal)
            ? record
            : null;
    }

    internal static HardwareProbeOutcome MergeProbeOutcome(
        HardwareProbeOutcome previous,
        HardwareProbeOutcome current)
        => current == HardwareProbeOutcome.Unknown ? previous : current;

    internal static HardwareCapabilityState ToState(HardwareProbeOutcome outcome) => outcome switch
    {
        HardwareProbeOutcome.Supported => HardwareCapabilityState.Supported,
        HardwareProbeOutcome.Unsupported => HardwareCapabilityState.Unsupported,
        HardwareProbeOutcome.Unavailable => HardwareCapabilityState.Unavailable,
        _ => HardwareCapabilityState.Unknown
    };

    internal static HardwareCapabilityState ToLegacyReadState(
        HardwareProbeOutcome probed,
        bool? legacySupported)
    {
        if (probed != HardwareProbeOutcome.Unknown)
            return ToState(probed);

        return legacySupported switch
        {
            true => HardwareCapabilityState.Supported,
            false => HardwareCapabilityState.Unsupported,
            null => HardwareCapabilityState.Unknown
        };
    }

    internal static HardwareCapabilityEntry EvaluatePairedReadWrite(
        HardwareCapabilityState readState,
        string? readReason = null)
    {
        var writeState = readState switch
        {
            HardwareCapabilityState.Supported => HardwareCapabilityState.Supported,
            HardwareCapabilityState.Unsupported => HardwareCapabilityState.Unsupported,
            HardwareCapabilityState.Unavailable => HardwareCapabilityState.Unavailable,
            _ => HardwareCapabilityState.Unknown
        };
        return new HardwareCapabilityEntry(readState, writeState, readReason);
    }

    internal static HardwareCapabilityEntry EvaluateLegacyCoreFeature(HardwareProbeOutcome readOutcome)
    {
        var readState = ToState(readOutcome);
        var writeState = readState switch
        {
            HardwareCapabilityState.Unsupported => HardwareCapabilityState.Unsupported,
            HardwareCapabilityState.Unavailable => HardwareCapabilityState.Unavailable,
            HardwareCapabilityState.Supported => HardwareCapabilityState.Unverified,
            _ => HardwareCapabilityState.Unknown
        };
        var reason = writeState switch
        {
            HardwareCapabilityState.Unsupported => "BIOS rejected read probe",
            HardwareCapabilityState.Unavailable => "last probe unavailable; retry allowed",
            HardwareCapabilityState.Unverified => "read confirmed; write not separately probed",
            _ => "not probed yet"
        };
        return new HardwareCapabilityEntry(readState, writeState, reason);
    }

    internal static HardwareCapabilityEntry EvaluatePerformanceMode(
        HardwareProbeOutcome readOutcome,
        PerformanceWriteEvidence writeEvidence)
    {
        var readState = ToState(readOutcome);

        if (writeEvidence == PerformanceWriteEvidence.ExplicitlyRejected)
            return new HardwareCapabilityEntry(readState, HardwareCapabilityState.Unsupported, "BIOS rejected 0x0F04 write");

        if (readState == HardwareCapabilityState.Unsupported)
            return new HardwareCapabilityEntry(readState, HardwareCapabilityState.Unsupported, "BIOS rejected 0x0E04 read");

        if (readState == HardwareCapabilityState.Unavailable)
            return new HardwareCapabilityEntry(readState, HardwareCapabilityState.Unavailable, "last 0x0E04 probe unavailable; retry allowed");

        if (writeEvidence == PerformanceWriteEvidence.ConfirmedWrite)
            return new HardwareCapabilityEntry(readState, HardwareCapabilityState.Supported, "0x0F04 write confirmed on this BIOS");

        if (writeEvidence == PerformanceWriteEvidence.VerifiedModel)
            return new HardwareCapabilityEntry(readState, HardwareCapabilityState.Supported, "verified model (0x0F04)");

        return new HardwareCapabilityEntry(
            readState,
            HardwareCapabilityState.Supported,
            readState == HardwareCapabilityState.Supported
                ? "supported across HONOR models (0x0F04)"
                : "supported by default across HONOR models (0x0F04)");
    }

    internal static bool ShouldExposeEntry(
        HardwareFeature feature,
        HardwareCapabilityEntry entry)
        => feature switch
        {
            HardwareFeature.BatteryThresholds or HardwareFeature.KeyboardBacklightFixed
                or HardwareFeature.KeyboardBacklightTimeout
                => entry.Read != HardwareCapabilityState.Unsupported
                    && entry.Write != HardwareCapabilityState.Unsupported,
            HardwareFeature.FnLock or HardwareFeature.LidOpenPowerOn
                => entry.Read == HardwareCapabilityState.Supported,
            HardwareFeature.PerformanceMode
                => entry.Write is HardwareCapabilityState.Supported or HardwareCapabilityState.Unavailable,
            HardwareFeature.SpecialPerformance
                => entry.Read == HardwareCapabilityState.Supported,
            _ => entry.Read == HardwareCapabilityState.Supported
                && entry.Write == HardwareCapabilityState.Supported
        };

    internal static bool CanAuthorizeWrite(
        HardwareFeature feature,
        HardwareCapabilityEntry entry,
        bool isFresh,
        bool requireFresh)
    {
        if (entry.Write == HardwareCapabilityState.Unsupported
            || entry.Write == HardwareCapabilityState.Unavailable)
            return false;

        if (requireFresh && !isFresh)
            return false;

        return feature switch
        {
            HardwareFeature.BatteryThresholds or HardwareFeature.KeyboardBacklightFixed
                => entry.Write is HardwareCapabilityState.Supported or HardwareCapabilityState.Unverified
                    || (!requireFresh && entry.Write == HardwareCapabilityState.Unknown),
            HardwareFeature.PerformanceMode
                => entry.Write == HardwareCapabilityState.Supported,
            HardwareFeature.SpecialPerformance
                => false,
            _ => entry.Write == HardwareCapabilityState.Supported
        };
    }

    internal static IReadOnlyDictionary<HardwareFeature, HardwareCapabilityEntry> EvaluateAll(
        HardwareCapabilityRecord? cached,
        string currentFingerprint,
        bool? legacyFnLockSupported,
        bool? legacyLidOpenSupported,
        bool hunterModeActive)
    {
        var record = ReconcileRecordForIdentity(cached, currentFingerprint);

        var batteryRead = record?.BatteryThresholdsRead ?? HardwareProbeOutcome.Unknown;
        var backlightRead = record?.BacklightFixedRead ?? HardwareProbeOutcome.Unknown;
        var perfRead = record?.PerformanceModeRead ?? HardwareProbeOutcome.Unknown;
        var perfWrite = record?.PerformanceModeWrite ?? PerformanceWriteEvidence.None;
        var fnLockState = ToLegacyReadState(record?.FnLockRead ?? HardwareProbeOutcome.Unknown, legacyFnLockSupported);
        var lidOpenState = ToLegacyReadState(record?.LidOpenPowerOnRead ?? HardwareProbeOutcome.Unknown, legacyLidOpenSupported);
        var hunterObserved = hunterModeActive || record?.HunterModeObserved == true;

        return new Dictionary<HardwareFeature, HardwareCapabilityEntry>
        {
            [HardwareFeature.BatteryThresholds] = EvaluateLegacyCoreFeature(batteryRead),
            [HardwareFeature.KeyboardBacklightFixed] = EvaluateLegacyCoreFeature(backlightRead),
            [HardwareFeature.KeyboardBacklightTimeout] = EvaluateLegacyCoreFeature(record?.BacklightTimeoutRead ?? HardwareProbeOutcome.Unknown),
            [HardwareFeature.KeyboardBacklightAuto] = new(
                HardwareCapabilityState.Unverified,
                HardwareCapabilityState.Unverified,
                "auto backlight event/control pending model verification"),
            [HardwareFeature.FnLock] = EvaluatePairedReadWrite(
                fnLockState,
                fnLockState == HardwareCapabilityState.Unavailable ? "last 0x0604 probe unavailable; retry allowed" : null),
            [HardwareFeature.PerformanceMode] = EvaluatePerformanceMode(
                perfRead,
                perfWrite),
            [HardwareFeature.SpecialPerformance] = new(
                hunterObserved ? HardwareCapabilityState.Supported : HardwareCapabilityState.Unknown,
                HardwareCapabilityState.Unsupported,
                hunterObserved ? "HUNTER observed (read-only)" : "read-only; managed by HONOR PC Manager"),
            [HardwareFeature.LidOpenPowerOn] = EvaluatePairedReadWrite(
                lidOpenState,
                lidOpenState == HardwareCapabilityState.Unavailable ? "last 0x1E06 probe unavailable; retry allowed" : null),
            [HardwareFeature.AmbientLightSensor] = new(
                HardwareCapabilityState.Unknown,
                HardwareCapabilityState.Unsupported,
                "not probed in routine sensor reads"),
            [HardwareFeature.MagneticCamera] = new(
                HardwareCapabilityState.Unknown,
                HardwareCapabilityState.Unsupported,
                "magnetic camera events logged only"),
            [HardwareFeature.TouchpadGestures] = new(
                HardwareCapabilityState.Unknown,
                HardwareCapabilityState.Unknown,
                "evaluated via TouchpadVendorLink")
        };
    }
}
