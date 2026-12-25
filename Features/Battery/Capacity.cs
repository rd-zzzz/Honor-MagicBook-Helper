using System.Buffers.Binary;
using System.ComponentModel;
using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;

namespace HonorMagicBookHelper;

/// <summary>
/// Design capacity, full-charge capacity, and cycle count reported by the battery firmware.
/// Reads directly via battery class IOCTLs (no elevation required) so cycle count is
/// available and machines with broken root\WMI BatteryStaticData still work, falling back
/// to the root\WMI classes if the IOCTL path fails or returns relative units.
///
/// The value changes once a month at most, so it is cached for a minute instead of being
/// read on every page refresh.
/// </summary>
internal readonly record struct BatteryCapacity(
    long DesignMilliwattHours,
    long FullChargeMilliwattHours,
    int? CycleCount = null)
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
    private const int BatteryInformationSize = 36;
    private const int BatteryQueryInformationSize = 12;
    private const int BatteryWaitStatusSize = 20;
    private const int BatteryStatusSize = 16;
    private const long MaxPlausibleMilliwatts = 500_000L;

    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(1);
    private static readonly Lock CacheLock = new();
    private static BatteryCapacity? _cached;
    private static DateTime _cachedAt;

    /// <summary>
    /// Null when the machine does not expose the battery interface or classes (a desktop
    /// without a battery, or a firmware that does not implement them): the page then says
    /// the capacity is unknown rather than showing a percentage of nothing.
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

    /// <summary>
    /// Parses a raw 36-byte BATTERY_INFORMATION buffer into a <see cref="BatteryCapacity"/>.
    /// Rejects relative-unit batteries (BATTERY_CAPACITY_RELATIVE) because their values are
    /// not mWh, and omits cycle counts of 0 or less.
    /// </summary>
    internal static BatteryCapacity? ParseBatteryInformation(ReadOnlySpan<byte> buffer)
    {
        if (buffer.Length < BatteryInformationSize)
            return null;

        var capabilities = BinaryPrimitives.ReadUInt32LittleEndian(buffer[..4]);
        if ((capabilities & NativeMethods.BatteryCapacityRelative) != 0)
            return null;

        var design = BinaryPrimitives.ReadUInt32LittleEndian(buffer.Slice(12, 4));
        var full = BinaryPrimitives.ReadUInt32LittleEndian(buffer.Slice(16, 4));
        var cycles = BinaryPrimitives.ReadUInt32LittleEndian(buffer.Slice(32, 4));
        if (design == 0 || full == 0)
            return null;

        int? cycleCount = cycles is > 0 and <= int.MaxValue ? (int)cycles : null;
        return new BatteryCapacity(design, full, cycleCount);
    }

    /// <summary>
    /// Parses a raw 16-byte BATTERY_STATUS buffer into charge/discharge watts (positive
    /// while charging, negative while discharging). Rejects BATTERY_UNKNOWN_RATE
    /// (int.MinValue / 0x80000000) and implausible readings above 500 W.
    /// </summary>
    internal static double? ParseBatteryStatusRate(ReadOnlySpan<byte> buffer)
    {
        if (buffer.Length < BatteryStatusSize)
            return null;

        var rate = BinaryPrimitives.ReadInt32LittleEndian(buffer.Slice(12, 4));
        if (rate == int.MinValue || Math.Abs((long)rate) > MaxPlausibleMilliwatts)
            return null;

        return rate / 1000.0;
    }

    /// <summary>
    /// Reads live battery charge/discharge power in watts via IOCTL_BATTERY_QUERY_STATUS
    /// without initializing WMI or requiring elevation.
    /// </summary>
    internal static double? ReadBatteryWattsIoctl()
    {
        return QueryFirstBattery((handle, tag) =>
        {
            var waitStatus = new byte[BatteryWaitStatusSize];
            BinaryPrimitives.WriteUInt32LittleEndian(waitStatus.AsSpan(0, 4), tag);
            var statusOutput = new byte[BatteryStatusSize];
            if (!NativeMethods.DeviceIoControl(
                    handle,
                    NativeMethods.IoctlBatteryQueryStatus,
                    waitStatus, (uint)waitStatus.Length,
                    statusOutput, (uint)statusOutput.Length,
                    out var statusBytes, IntPtr.Zero)
                || statusBytes < BatteryStatusSize)
                return null;

            return ParseBatteryStatusRate(statusOutput.AsSpan(0, (int)statusBytes));
        }, "Could not read battery power via IOCTL");
    }

    private static BatteryCapacity? Query()
    {
        var ioctl = QueryIoctl();
        if (ioctl is not null)
            return ioctl;

        return QueryWmi();
    }

    private static BatteryCapacity? QueryIoctl()
    {
        return QueryFirstBattery((handle, tag) =>
        {
            var queryInput = new byte[BatteryQueryInformationSize];
            BinaryPrimitives.WriteUInt32LittleEndian(queryInput.AsSpan(0, 4), tag);
            BinaryPrimitives.WriteInt32LittleEndian(queryInput.AsSpan(4, 4), NativeMethods.BatteryInformationLevel);
            var infoOutput = new byte[BatteryInformationSize];
            if (!NativeMethods.DeviceIoControl(
                    handle,
                    NativeMethods.IoctlBatteryQueryInformation,
                    queryInput, (uint)queryInput.Length,
                    infoOutput, (uint)infoOutput.Length,
                    out var infoBytes, IntPtr.Zero)
                || infoBytes < BatteryInformationSize)
                return null;

            return ParseBatteryInformation(infoOutput.AsSpan(0, (int)infoBytes));
        }, "Could not read the battery capacity via IOCTL");
    }

    private static T? QueryFirstBattery<T>(
        Func<Microsoft.Win32.SafeHandles.SafeFileHandle, uint, T?> query,
        string errorContext) where T : struct
    {
        var batteryGuid = NativeMethods.GuidDeviceBattery;
        var set = NativeMethods.SetupDiGetClassDevsW(
            ref batteryGuid, IntPtr.Zero, IntPtr.Zero,
            NativeMethods.DigcfPresent | NativeMethods.DigcfDeviceInterface);
        if (set == new IntPtr(-1))
        {
            AppLog.Error($"Could not enumerate battery devices (error {Marshal.GetLastWin32Error()})");
            return null;
        }

        try
        {
            for (uint index = 0; ; index++)
            {
                var interfaceData = new NativeMethods.SpDeviceInterfaceData
                {
                    Size = (uint)Marshal.SizeOf<NativeMethods.SpDeviceInterfaceData>()
                };
                if (!NativeMethods.SetupDiEnumDeviceInterfaces(
                        set, IntPtr.Zero, ref batteryGuid, index, ref interfaceData))
                    break;

                string path;
                try
                {
                    path = NativeMethods.GetDevicePath(set, ref interfaceData);
                }
                catch (Win32Exception)
                {
                    continue;
                }

                using var handle = NativeMethods.CreateFile(
                    path,
                    NativeMethods.GenericRead,
                    NativeMethods.FileShareRead | NativeMethods.FileShareWrite,
                    IntPtr.Zero,
                    NativeMethods.OpenExisting,
                    0,
                    IntPtr.Zero);
                if (handle.IsInvalid)
                    continue;

                var waitInput = new byte[4];
                var tagOutput = new byte[4];
                if (!NativeMethods.DeviceIoControl(
                        handle,
                        NativeMethods.IoctlBatteryQueryTag,
                        waitInput, (uint)waitInput.Length,
                        tagOutput, (uint)tagOutput.Length,
                        out var tagBytes, IntPtr.Zero)
                    || tagBytes < 4)
                    continue;

                var tag = BinaryPrimitives.ReadUInt32LittleEndian(tagOutput);
                if (tag == 0)
                    continue;

                if (query(handle, tag) is { } result)
                    return result;
            }
        }
        catch (Exception exception)
        {
            AppLog.Error(errorContext, exception);
        }
        finally
        {
            NativeMethods.SetupDiDestroyDeviceInfoList(set);
        }

        return null;
    }

    private static BatteryCapacity? QueryWmi()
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
            AppLog.Error("Could not read the battery capacity via WMI", exception);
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
