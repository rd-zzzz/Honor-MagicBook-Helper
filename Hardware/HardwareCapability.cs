using System.Globalization;

namespace HonorMagicBookHelper;

internal enum HardwareCapabilityState
{
    Unknown,
    Supported,
    Unsupported,
    Unavailable,
    Unverified
}

internal enum HardwareProbeOutcome
{
    Unknown,
    Supported,
    Unsupported,
    Unavailable
}

internal enum PerformanceWriteEvidence
{
    None,
    ConfirmedWrite,
    // Legacy persisted token from model-whitelisted builds; kept for parse compatibility.
    VerifiedModel,
    ExplicitlyRejected
}

internal enum HardwareFeature
{
    BatteryThresholds,
    KeyboardBacklightFixed,
    KeyboardBacklightAuto,
    FnLock,
    PerformanceMode,
    SpecialPerformance,
    LidOpenPowerOn,
    AmbientLightSensor,
    MagneticCamera,
    TouchpadGestures,
    KeyboardBacklightTimeout
}

internal readonly record struct HardwareCapabilityEntry(
    HardwareCapabilityState Read,
    HardwareCapabilityState Write,
    string? Reason = null)
{
    internal bool CanRead => Read == HardwareCapabilityState.Supported;
    internal bool CanWrite => Write == HardwareCapabilityState.Supported;
}

internal readonly record struct HardwareIdentityInfo(
    string Vendor,
    string Model,
    string BiosVersion,
    string DeviceTypeEx,
    string CVersion)
{
    internal string Fingerprint => BuildFingerprint(Vendor, Model, BiosVersion, DeviceTypeEx, CVersion);

    internal static string BuildFingerprint(
        string? vendor,
        string? model,
        string? biosVersion,
        string? deviceTypeEx,
        string? cVersion)
        => string.Join('~',
            NormalizePart(vendor),
            NormalizePart(model),
            NormalizePart(biosVersion),
            NormalizePart(deviceTypeEx),
            NormalizePart(cVersion));

    private static string NormalizePart(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "UNKNOWN";

        var trimmed = value.Trim();
        if (trimmed.Equals("To be filled by O.E.M.", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("Default string", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("Unknown", StringComparison.OrdinalIgnoreCase))
            return "UNKNOWN";

        return trimmed
            .Replace('|', '_')
            .Replace('~', '_')
            .Replace('\r', ' ')
            .Replace('\n', ' ')
            .ToUpperInvariant();
    }
}

/// <summary>
/// Persisted, non-sensitive summary of read-only hardware probes and verified write
/// outcomes, kept separate from the legacy 16-field <see cref="HardwareSensorSnapshot"/>
/// so older privileged task binaries remain wire-compatible.
/// </summary>
internal readonly record struct HardwareCapabilityRecord(
    int SchemaVersion,
    string Fingerprint,
    DateTime SampledAtUtc,
    HardwareProbeOutcome BatteryThresholdsRead,
    HardwareProbeOutcome BacklightFixedRead,
    HardwareProbeOutcome BacklightTimeoutRead,
    HardwareProbeOutcome PerformanceModeRead,
    PerformanceWriteEvidence PerformanceModeWrite,
    HardwareProbeOutcome FnLockRead,
    HardwareProbeOutcome LidOpenPowerOnRead,
    bool HunterModeObserved)
{
    internal const int CurrentSchemaVersion = 1;

    internal static HardwareCapabilityRecord Create(
        string fingerprint,
        DateTime sampledAtUtc,
        HardwareProbeOutcome batteryThresholdsRead,
        HardwareProbeOutcome backlightFixedRead,
        HardwareProbeOutcome backlightTimeoutRead,
        HardwareProbeOutcome performanceModeRead,
        PerformanceWriteEvidence performanceModeWrite,
        HardwareProbeOutcome fnLockRead,
        HardwareProbeOutcome lidOpenPowerOnRead,
        bool hunterModeObserved)
        => new(
            CurrentSchemaVersion,
            fingerprint,
            sampledAtUtc.Kind == DateTimeKind.Utc ? sampledAtUtc : sampledAtUtc.ToUniversalTime(),
            batteryThresholdsRead,
            backlightFixedRead,
            backlightTimeoutRead,
            performanceModeRead,
            performanceModeWrite,
            fnLockRead,
            lidOpenPowerOnRead,
            hunterModeObserved);

    internal string Serialize()
        => string.Join('|',
            SchemaVersion.ToString(CultureInfo.InvariantCulture),
            Fingerprint,
            SampledAtUtc.Ticks.ToString(CultureInfo.InvariantCulture),
            BatteryThresholdsRead,
            BacklightFixedRead,
            BacklightTimeoutRead,
            PerformanceModeRead,
            PerformanceModeWrite,
            FnLockRead,
            LidOpenPowerOnRead,
            HunterModeObserved ? "1" : "0");

    internal static bool TryParse(string? raw, out HardwareCapabilityRecord record)
    {
        record = default;
        var parts = raw?.Split('|');
        if (parts is not { Length: 11 }
            || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var schema)
            || schema != CurrentSchemaVersion
            || string.IsNullOrWhiteSpace(parts[1])
            || !long.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var ticks)
            || ticks < DateTime.MinValue.Ticks
            || ticks > DateTime.MaxValue.Ticks
            || !TryParseEnum<HardwareProbeOutcome>(parts[3], out var batteryRead)
            || !TryParseEnum<HardwareProbeOutcome>(parts[4], out var backlightRead)
            || !TryParseEnum<HardwareProbeOutcome>(parts[5], out var timeoutRead)
            || !TryParseEnum<HardwareProbeOutcome>(parts[6], out var perfRead)
            || !TryParseEnum<PerformanceWriteEvidence>(parts[7], out var perfWrite)
            || !TryParseEnum<HardwareProbeOutcome>(parts[8], out var fnLockRead)
            || !TryParseEnum<HardwareProbeOutcome>(parts[9], out var lidOpenRead)
            || parts[10] is not ("0" or "1"))
            return false;

        record = new HardwareCapabilityRecord(
            schema,
            parts[1],
            new DateTime(ticks, DateTimeKind.Utc),
            batteryRead,
            backlightRead,
            timeoutRead,
            perfRead,
            perfWrite,
            fnLockRead,
            lidOpenRead,
            parts[10] == "1");
        return true;
    }

    private static bool TryParseEnum<T>(string value, out T parsed) where T : struct, Enum
        => Enum.TryParse(value, ignoreCase: false, out parsed) && Enum.IsDefined(parsed);
}
