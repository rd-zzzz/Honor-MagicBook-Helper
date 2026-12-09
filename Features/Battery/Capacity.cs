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
internal readonly record struct BatteryCapacity(
    long DesignMilliwattHours,
    long FullChargeMilliwattHours,
    string? DeviceName,
    string? Manufacturer)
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
    private static BatteryCapacity? _cached;
    private static DateTime _cachedAt;

    /// <summary>
    /// Null when the machine does not expose the classes (a desktop without a battery, or
    /// a firmware that does not implement them): the page then says the capacity is
    /// unknown rather than showing a percentage of nothing.
    /// </summary>
    internal static BatteryCapacity? Read()
    {
        if (_cached is { } cached && DateTime.UtcNow - _cachedAt < Lifetime)
            return cached;

        _cached = Query();
        _cachedAt = DateTime.UtcNow;
        return _cached;
    }

    private static BatteryCapacity? Query()
    {
        try
        {
            var design = ReadDesign(out var device, out var manufacturer);
            var full = ReadValue("SELECT FullChargedCapacity FROM BatteryFullChargedCapacity", "FullChargedCapacity");
            return design is > 0 && full is > 0
                ? new BatteryCapacity(design.Value, full.Value, device, manufacturer)
                : null;
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not read the battery capacity", exception);
            return null;
        }
    }

    /// <summary>
    /// The design capacity together with the two strings of the same class. They come from
    /// one query because the report wants all three and a second round trip would only add
    /// latency to a page that refreshes.
    /// </summary>
    private static long? ReadDesign(out string? device, out string? manufacturer)
    {
        device = null;
        manufacturer = null;
        using var searcher = new ManagementObjectSearcher(
            "root\\WMI", "SELECT DesignedCapacity, DeviceName, ManufactureName FROM BatteryStaticData");
        using var results = searcher.Get();
        foreach (ManagementBaseObject item in results)
        {
            using (item)
            {
                device = Convert.ToString(item["DeviceName"], CultureInfo.InvariantCulture);
                manufacturer = Convert.ToString(item["ManufactureName"], CultureInfo.InvariantCulture);
                var text = Convert.ToString(item["DesignedCapacity"], CultureInfo.InvariantCulture);
                if (long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value > 0)
                    return value;
            }
        }

        return null;
    }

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
