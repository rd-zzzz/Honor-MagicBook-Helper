using System.Management;
using Microsoft.Win32;

namespace HonorMagicBookHelper;

internal sealed record HardwareCapabilities(
    string Fingerprint,
    bool IsFresh,
    DateTime? SampledAtUtc,
    IReadOnlyDictionary<HardwareFeature, HardwareCapabilityEntry> Entries,
    string ProbeSource)
{
    internal HardwareCapabilityEntry Get(HardwareFeature feature)
        => Entries.TryGetValue(feature, out var entry)
            ? entry
            : new HardwareCapabilityEntry(HardwareCapabilityState.Unknown, HardwareCapabilityState.Unknown);

    internal bool ShouldExpose(HardwareFeature feature)
        => HardwareCapabilityPolicy.ShouldExposeEntry(feature, Get(feature));

    internal bool CanAuthorizeWrite(HardwareFeature feature, bool requireFresh = true)
        => HardwareCapabilityPolicy.CanAuthorizeWrite(feature, Get(feature), IsFresh, requireFresh);

    internal IReadOnlyList<string> FormatSummaryLines()
    {
        var ordered = new[]
        {
            HardwareFeature.BatteryThresholds,
            HardwareFeature.KeyboardBacklightFixed,
            HardwareFeature.KeyboardBacklightTimeout,
            HardwareFeature.KeyboardBacklightAuto,
            HardwareFeature.FnLock,
            HardwareFeature.PerformanceMode,
            HardwareFeature.SpecialPerformance,
            HardwareFeature.LidOpenPowerOn,
            HardwareFeature.AmbientLightSensor,
            HardwareFeature.MagneticCamera,
            HardwareFeature.TouchpadGestures
        };

        var lines = new List<string>(ordered.Length);
        foreach (var feature in ordered)
        {
            var entry = Get(feature);
            var reason = string.IsNullOrWhiteSpace(entry.Reason) ? string.Empty : $" ({entry.Reason})";
            lines.Add($"{feature}: read={entry.Read}, write={entry.Write}{reason}");
        }
        return lines;
    }
}

internal static class HardwareCapabilitiesReader
{
    private static readonly Lock IdentityGate = new();
    private static HardwareIdentityInfo? _cachedIdentity;

    internal static HardwareIdentityInfo GetCurrentIdentity()
    {
        lock (IdentityGate)
        {
            if (_cachedIdentity is { } cached)
                return cached;

            var read = ReadIdentityFromSystem();
            _cachedIdentity = read;
            return read;
        }
    }

    internal static HardwareCapabilities ReadCurrent(bool snapshotFresh, DateTime? sampledAtUtc, bool hunterModeActive)
    {
        var identity = GetCurrentIdentity();
        var raw = HardwareSettings.HardwareCapabilityCache;
        var valid = HardwareCapabilityRecord.TryParse(raw, out var parsed);
        var evaluated = Evaluate(
            identity,
            valid ? parsed : null,
            snapshotFresh,
            sampledAtUtc,
            HardwareSettings.FnLockSupported,
            HardwareSettings.LidOpenPowerOnSupported,
            hunterModeActive);
        return !valid && raw is not null ? evaluated with { ProbeSource = "invalid record or obsolete schema" } : evaluated;
    }

    internal static HardwareCapabilities Evaluate(
        HardwareIdentityInfo identity,
        HardwareCapabilityRecord? record,
        bool snapshotFresh,
        DateTime? sampledAtUtc,
        bool? legacyFnLockSupported,
        bool? legacyLidOpenSupported,
        bool hunterModeActive,
        DateTime? utcNow = null)
    {
        var fingerprint = identity.Fingerprint;
        var matchedRecord = HardwareCapabilityPolicy.ReconcileRecordForIdentity(record, fingerprint);
        var entries = HardwareCapabilityPolicy.EvaluateAll(
            matchedRecord,
            fingerprint,
            legacyFnLockSupported,
            legacyLidOpenSupported,
            hunterModeActive);
        // The two registry values are published separately. A new sensor snapshot
        // must never refresh evidence from another probe or an older task binary.
        var fresh = snapshotFresh && matchedRecord is { } sample
            && sampledAtUtc == sample.SampledAtUtc
            && HardwareSensorSnapshot.IsFreshAt(sample.SampledAtUtc, utcNow ?? DateTime.UtcNow);
        return new HardwareCapabilities(
            fingerprint,
            fresh,
            matchedRecord?.SampledAtUtc,
            entries,
            matchedRecord is not null ? "identity match" : record is null ? "missing" : "identity or schema changed");
    }

    internal static void RecordPerformanceReadOutcome(HardwareProbeOutcome outcome)
    {
        var identity = GetCurrentIdentity();
        var fingerprint = identity.Fingerprint;
        HardwareSettings.RewriteHardwareCapabilityCache(raw =>
        {
            HardwareCapabilityRecord? previous = HardwareCapabilityRecord.TryParse(raw, out var parsed)
                ? HardwareCapabilityPolicy.ReconcileRecordForIdentity(parsed, fingerprint)
                : null;
            // Preserve the existing SampledAtUtc (or UnixEpoch when absent) so a targeted
            // 0x0E04 check never makes an older SensorSnapshot look freshly sampled.
            var next = previous is { } existing
                ? existing with { PerformanceModeRead = outcome }
                : HardwareCapabilityRecord.Create(
                    fingerprint,
                    DateTime.UnixEpoch,
                    HardwareProbeOutcome.Unknown,
                    HardwareProbeOutcome.Unknown,
                    HardwareProbeOutcome.Unknown,
                    outcome,
                    PerformanceWriteEvidence.None,
                    HardwareProbeOutcome.Unknown,
                    HardwareProbeOutcome.Unknown,
                    hunterModeObserved: false);
            return next.Serialize();
        });
    }

    internal static void RecordPerformanceWriteOutcome(PerformanceWriteEvidence evidence)
    {
        var identity = GetCurrentIdentity();
        var fingerprint = identity.Fingerprint;
        HardwareSettings.RewriteHardwareCapabilityCache(raw =>
        {
            HardwareCapabilityRecord? previous = HardwareCapabilityRecord.TryParse(raw, out var parsed)
                ? HardwareCapabilityPolicy.ReconcileRecordForIdentity(parsed, fingerprint)
                : null;
            var next = previous is { } existing
                ? existing with { PerformanceModeWrite = evidence }
                : HardwareCapabilityRecord.Create(
                    fingerprint,
                    DateTime.UtcNow,
                    HardwareProbeOutcome.Unknown,
                    HardwareProbeOutcome.Unknown,
                    HardwareProbeOutcome.Unknown,
                    HardwareProbeOutcome.Unknown,
                    evidence,
                    HardwareProbeOutcome.Unknown,
                    HardwareProbeOutcome.Unknown,
                    hunterModeObserved: false);
            return next.Serialize();
        });
    }

    internal static void StoreProbeSnapshot(
        DateTime sampledAtUtc,
        HardwareProbeOutcome batteryThresholdsRead,
        HardwareProbeOutcome backlightFixedRead,
        HardwareProbeOutcome backlightTimeoutRead,
        HardwareProbeOutcome performanceModeRead,
        HardwareProbeOutcome fnLockRead,
        HardwareProbeOutcome lidOpenPowerOnRead,
        bool hunterModeObserved)
    {
        var identity = GetCurrentIdentity();
        var fingerprint = identity.Fingerprint;

        HardwareSettings.RewriteHardwareCapabilityCache(raw =>
        {
            HardwareCapabilityRecord? previous = HardwareCapabilityRecord.TryParse(raw, out var parsed)
                ? HardwareCapabilityPolicy.ReconcileRecordForIdentity(parsed, fingerprint)
                : null;
            var perfWrite = previous?.PerformanceModeWrite ?? PerformanceWriteEvidence.None;

            var next = HardwareCapabilityRecord.Create(
                fingerprint,
                sampledAtUtc,
                batteryThresholdsRead,
                backlightFixedRead,
                backlightTimeoutRead,
                performanceModeRead,
                perfWrite,
                fnLockRead,
                lidOpenPowerOnRead,
                hunterModeObserved || previous?.HunterModeObserved == true);
            return next.Serialize();
        });
    }

    private static HardwareIdentityInfo ReadIdentityFromSystem()
    {
        var vendor = "Unknown";
        var model = "Unknown";
        var bios = "Unknown";
        var deviceTypeEx = "Unknown";
        var cVersion = "Unknown";

        try
        {
            using var honorKey = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\HONOR\BIOS");
            deviceTypeEx = CleanValue(honorKey?.GetValue("DeviceTypeEx")?.ToString()) ?? deviceTypeEx;
            cVersion = CleanValue(honorKey?.GetValue("CVersion")?.ToString()) ?? cVersion;
        }
        catch (Exception)
        {
        }

        try
        {
            using var biosKey = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
            vendor = CleanValue(biosKey?.GetValue("SystemManufacturer")?.ToString()) ?? vendor;
            model = CleanValue(biosKey?.GetValue("SystemProductName")?.ToString())
                ?? CleanValue(biosKey?.GetValue("SystemFamily")?.ToString())
                ?? model;
            bios = ReadBiosVersionValue(biosKey?.GetValue("BIOSVersion")) ?? bios;
        }
        catch (Exception)
        {
        }

        if (vendor == "Unknown" || model == "Unknown")
        {
            try
            {
                using var csSearcher = new ManagementObjectSearcher("SELECT Manufacturer, Model, SystemFamily FROM Win32_ComputerSystem");
                using var csResults = csSearcher.Get();
                var cs = csResults.Cast<ManagementObject>().FirstOrDefault();
                if (cs is not null)
                {
                    vendor = vendor == "Unknown"
                        ? CleanValue(cs["Manufacturer"]?.ToString()) ?? vendor
                        : vendor;
                    model = model == "Unknown"
                        ? CleanValue(cs["Model"]?.ToString())
                            ?? CleanValue(cs["SystemFamily"]?.ToString())
                            ?? model
                        : model;
                    cs.Dispose();
                }
            }
            catch (Exception)
            {
            }
        }

        if (bios == "Unknown")
        {
            try
            {
                using var biosSearcher = new ManagementObjectSearcher("SELECT SMBIOSBIOSVersion FROM Win32_BIOS");
                using var biosResults = biosSearcher.Get();
                var biosItem = biosResults.Cast<ManagementObject>().FirstOrDefault();
                if (biosItem is not null)
                {
                    bios = CleanValue(biosItem["SMBIOSBIOSVersion"]?.ToString()) ?? bios;
                    biosItem.Dispose();
                }
            }
            catch (Exception)
            {
            }
        }

        return new HardwareIdentityInfo(vendor, model, bios, deviceTypeEx, cVersion);
    }

    private static string? ReadBiosVersionValue(object? raw) => raw switch
    {
        string text => CleanValue(text),
        string[] lines => lines.Select(CleanValue).FirstOrDefault(value => value is not null),
        _ => null
    };

    private static string? CleanValue(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var trimmed = value.Trim();
        if (trimmed.Equals("To be filled by O.E.M.", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("Default string", StringComparison.OrdinalIgnoreCase))
            return null;

        return trimmed;
    }
}
