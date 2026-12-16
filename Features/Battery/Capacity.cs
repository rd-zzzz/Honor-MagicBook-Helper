using System.Globalization;
using System.Management;

namespace HonorMagicBookHelper;

/// <summary>
/// Design and full-charge capacity as the battery firmware reports them. Both come from
/// root\WMI classes a normal user can read (unlike the ACPI thermal zones and the storage
/// reliability counters, which are closed to unelevated callers), and the pair is what
/// says how much of the original capacity is left.
///
/// The value changes once a month at most, so it is cached for a minute instead of being
/// read on every page refresh.
/// </summary>
internal readonly record struct BatteryCapacity(long DesignMilliwattHours, long FullChargeMilliwattHours)
{
    /// <summary>The share of the design capacity that a full charge still holds, in percent.</summary>
    internal int? HealthPercent => DesignMilliwattHours > 0
        // A fresh battery can hold slightly more than its design capacity; "103%" would
        // read as an error, so the scale stops at 100.
        ? Math.Clamp((int)Math.Round(FullChargeMilliwattHours * 100.0 / DesignMilliwattHours), 0, 100)
        : null;
}

internal static class BatteryCapacityReader
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(1);
    private static readonly Lock CacheLock = new();
    private static BatteryCapacity? _cached;
    private static DateTime _cachedAt;

    /// <summary>
    /// Null when the machine does not expose the classes (a desktop without a battery, or
    /// a firmware that does not implement them): the page then says the capacity is
    /// unknown rather than showing a percentage of nothing.
    /// </summary>
    internal static BatteryCapacity? Read()
    {
        lock (CacheLock)
        {
            if (_cachedAt != default && DateTime.UtcNow - _cachedAt < Lifetime)
                return _cached;

            _cached = Query();
            _cachedAt = DateTime.UtcNow;
            return _cached;
        }
    }

    private static BatteryCapacity? Query()
    {
        try
        {
            var design = ReadValue("SELECT DesignedCapacity FROM BatteryStaticData", "DesignedCapacity");
            var full = ReadValue("SELECT FullChargedCapacity FROM BatteryFullChargedCapacity", "FullChargedCapacity");
            return design is > 0 && full is > 0
                ? new BatteryCapacity(design.Value, full.Value)
                : null;
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not read the battery capacity", exception);
            return null;
        }
    }

    /// <summary>
    /// One value out of one root\WMI class. The classes are keyed by the same instance but
    /// there is only ever one battery, so the first row is the answer.
    /// </summary>
    private static long? ReadValue(string query, string property)
    {
        using var searcher = new ManagementObjectSearcher("root\\WMI", query);
        using var results = searcher.Get();
        foreach (ManagementBaseObject item in results)
        {
            using (item)
            {
                var text = Convert.ToString(item[property], CultureInfo.InvariantCulture);
                if (long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value > 0)
                    return value;
            }
        }

        return null;
    }
}
