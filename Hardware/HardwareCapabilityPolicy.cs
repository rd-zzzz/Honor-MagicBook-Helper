namespace HonorMagicBookHelper;

/// <summary>
/// Pure capability evaluation rules shared by the tray, control panel, self-test, and
/// privileged execution paths. Read capability never implicitly unlocks unverified BIOS
/// writes, transient failures remain retryable without hiding existing features, and any
/// model or BIOS firmware change invalidates cached capability records.
/// </summary>
internal static class HardwareCapabilityPolicy
{
    private static readonly HashSet<string> VerifiedPerformanceWriteModels = new(StringComparer.Ordinal)
    {
        "ZQCP",
        "ZHUQUEC"
    };

    internal static bool IsVerifiedPerformanceWriteModel(HardwareIdentityInfo identity)
        => IsVerifiedPerformanceWriteModel(identity.Model, identity.DeviceTypeEx);

    internal static bool IsVerifiedPerformanceWriteModel(string? model, string? deviceTypeEx)
        => VerifiedPerformanceWriteModels.Contains(NormalizeModelToken(model))
            || VerifiedPerformanceWriteModels.Contains(NormalizeModelToken(deviceTypeEx));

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
        PerformanceWriteEvidence writeEvidence,
        bool isVerifiedModel)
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

        if (isVerifiedModel)
            return new HardwareCapabilityEntry(readState, HardwareCapabilityState.Supported, "verified model (0x0F04)");

        // Read success alone never unlocks BIOS performance mode writes on unverified models.
        return new HardwareCapabilityEntry(
            readState,
            HardwareCapabilityState.Unverified,
            readState == HardwareCapabilityState.Supported
                ? "0x0E04 read-only; 0x0F04 write unverified for this model"
                : "0x0F04 write unverified for this model");
    }

    internal static bool ShouldExposeEntry(
        HardwareFeature feature,
        HardwareCapabilityEntry entry,
        bool isVerifiedPerformanceModel)
        => feature switch
        {
            HardwareFeature.BatteryThresholds or HardwareFeature.KeyboardBacklightFixed
                => entry.Read != HardwareCapabilityState.Unsupported
                    && entry.Write != HardwareCapabilityState.Unsupported,
            HardwareFeature.FnLock or HardwareFeature.LidOpenPowerOn
                => entry.Read == HardwareCapabilityState.Supported,
            HardwareFeature.PerformanceMode
                => entry.Write == HardwareCapabilityState.Supported
                    || (isVerifiedPerformanceModel && entry.Write == HardwareCapabilityState.Unavailable),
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
        bool isVerifiedPerformanceModel,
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
            [HardwareFeature.KeyboardBacklightAuto] = new(
                HardwareCapabilityState.Unverified,
                HardwareCapabilityState.Unverified,
                "auto backlight event/control pending model verification"),
            [HardwareFeature.FnLock] = EvaluatePairedReadWrite(
                fnLockState,
                fnLockState == HardwareCapabilityState.Unavailable ? "last 0x0604 probe unavailable; retry allowed" : null),
            [HardwareFeature.PerformanceMode] = EvaluatePerformanceMode(
                perfRead,
                perfWrite,
                isVerifiedPerformanceModel),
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

    private static string NormalizeModelToken(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        return new string(value.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
    }
}
