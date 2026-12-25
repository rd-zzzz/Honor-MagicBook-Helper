using System.Management;
using System.Runtime.InteropServices;

namespace HonorMagicBookHelper;

/// <summary>
/// The two power readings of the overview strip. Both come from user-mode sources and need
/// neither the privileged task nor administrator rights, so they belong with
/// <see cref="SystemStateReader"/> rather than with the BIOS reads.
///
/// The battery value is what the battery is doing: positive while charging, negative while
/// discharging. On this platform it is also the whole machine's consumption while unplugged -
/// there is no reading of the adapter's input power, and the ACPI power meter reports zero as
/// soon as the adapter is connected (see docs/control-panel-design.md, the power round).
///
/// The processor value is the RAPL package power from the Windows energy meter counters: the
/// package only, not the machine. It is the one number that still says how hard the laptop is
/// working on AC power.
/// </summary>
internal static class PowerSensors
{
    // Non-blocking callers share at most one query per interval: the strip refreshes every
    // second and the tooltip reads the cached value; allowBlocking callers query directly.
    private const int CacheMilliseconds = 2_000;

    // A package that claims more than this is a broken counter, not a laptop processor.
    private const double PlausibleMaxWatts = 300;

    // The package instance of the energy meter. The counter set also carries per-core,
    // graphics and DRAM domains (pp0, pp1, dram) under the same package number.
    private static readonly string[] PackageInstances =
    [
        "rapl_package0_pkg", "rapl_package1_pkg", "rapl_package2_pkg", "rapl_package3_pkg"
    ];

    private static readonly object Gate = new();
    private static readonly object BatteryWmiGate = new();
    private static readonly TimeSpan WmiQueryTimeout = TimeSpan.FromSeconds(2);
    private static double? _batteryWatts;
    private static long _batteryTicks;
    private static bool _batteryRead;
    private static int _batteryRefreshing;
    private static double? _processorWatts;
    private static long _processorTicks;
    private static bool _processorRead;
    private static ProcessorPowerCounter? _processorCounter;
    private static bool _processorUnavailable;
    private static long _processorRetryAfterTicks;
    private const int ProcessorRetryBackoffMilliseconds = 30_000;
    private static ManagementObjectSearcher? _batterySearcher;

    /// <summary>
    /// Whether this machine reports package power at all. The strip asks once while it is
    /// being built: a machine without the Intel RAPL domains gets no cell instead of one
    /// that stays at "—" for the life of the process.
    /// </summary>
    internal static bool ProcessorAvailable()
    {
        lock (Gate)
            return ProcessorCounterOrNull() is not null;
    }

    /// <summary>
    /// Charge/discharge power in watts: positive while charging, negative while discharging.
    /// UI callers pass <paramref name="allowBlocking"/> = false so a slow or restarting WMI
    /// provider never stalls the UI thread or the low-level keyboard hook; a coalesced
    /// background refresh updates the cache for the next tick.
    /// </summary>
    internal static double? BatteryWatts(bool allowBlocking = false)
    {
        double? cached;
        bool fresh;
        lock (Gate)
        {
            cached = _batteryWatts;
            fresh = _batteryRead && Environment.TickCount64 - _batteryTicks < CacheMilliseconds;
        }

        if (fresh)
            return cached;

        if (allowBlocking)
            return RefreshBatteryWatts();

        TriggerBatteryRefresh();
        return cached;
    }

    private static void TriggerBatteryRefresh()
    {
        if (Interlocked.CompareExchange(ref _batteryRefreshing, 1, 0) != 0)
            return;

        _ = Task.Run(() =>
        {
            try
            {
                RefreshBatteryWatts();
            }
            finally
            {
                Interlocked.Exchange(ref _batteryRefreshing, 0);
            }
        });
    }

    private static double? RefreshBatteryWatts()
    {
        double? value;
        lock (BatteryWmiGate)
            value = BatteryCapacityReader.ReadBatteryWattsIoctl() ?? ReadBatteryWatts();

        lock (Gate)
        {
            _batteryWatts = value;
            _batteryTicks = Environment.TickCount64;
            _batteryRead = true;
            return _batteryWatts;
        }
    }

    /// <summary>Processor package power in watts, or null when the counter is missing or still warming up.</summary>
    internal static double? ProcessorWatts()
    {
        lock (Gate)
        {
            if (_processorRead && Environment.TickCount64 - _processorTicks < CacheMilliseconds)
                return _processorWatts;

            _processorWatts = ProcessorCounterOrNull()?.Read();
            _processorTicks = Environment.TickCount64;
            _processorRead = true;
            return _processorWatts;
        }
    }

    // The standard root\wmi BatteryStatus class: reuses one ManagementObjectSearcher and
    // connected WMI scope across 2 s refreshes, resetting on any read failure.
    private static double? ReadBatteryWatts()
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                var searcher = GetBatterySearcher();
                using var items = searcher.Get();
                foreach (ManagementBaseObject item in items)
                {
                    using (item)
                    {
                        var charge = Convert.ToUInt32(item["ChargeRate"] ?? 0u);
                        var discharge = Convert.ToUInt32(item["DischargeRate"] ?? 0u);
                        // ACPI reports BATTERY_UNKNOWN_RATE (0x80000000) or 0xFFFFFFFF right after
                        // an AC transition or wake; reject sentinel and implausible readings.
                        const uint unknownRate = 0x80000000u;
                        const uint maxPlausibleMilliwatts = 500_000u;
                        if (charge == unknownRate || discharge == unknownRate
                            || charge > maxPlausibleMilliwatts || discharge > maxPlausibleMilliwatts)
                            return null;
                        return ((long)charge - discharge) / 1000.0;
                    }
                }

                return null;
            }
            catch (Exception exception) when (attempt == 0 && (exception is ManagementException or System.Runtime.InteropServices.COMException))
            {
                ResetBatterySearcher();
            }
            catch (Exception exception)
            {
                ResetBatterySearcher();
                AppLog.Error("Could not read battery power", exception);
                return null;
            }
        }

        return null;
    }

    private static ManagementObjectSearcher GetBatterySearcher()
    {
        if (_batterySearcher is not null)
            return _batterySearcher;

        var scope = new ManagementScope(@"\\.\root\wmi");
        scope.Options.Timeout = WmiQueryTimeout;
        scope.Connect();
        _batterySearcher = new ManagementObjectSearcher(
            scope,
            new ObjectQuery("SELECT ChargeRate, DischargeRate FROM BatteryStatus"))
        {
            Options = new System.Management.EnumerationOptions
            {
                Rewindable = false,
                ReturnImmediately = true,
                Timeout = WmiQueryTimeout
            }
        };
        return _batterySearcher;
    }

    private static void ResetBatterySearcher()
    {
        _batterySearcher?.Dispose();
        _batterySearcher = null;
    }

    // Opened once: a missing counter stays missing for the life of the process, and retrying
    // it on every second of the strip would only add P/Invoke calls to the interface thread.
    private static ProcessorPowerCounter? ProcessorCounterOrNull()
    {
        if (_processorCounter is not null)
            return _processorCounter;

        if (_processorUnavailable)
            return null;

        if (Environment.TickCount64 < _processorRetryAfterTicks)
            return null;

        var (counter, transientFailure) = ProcessorPowerCounter.TryOpen(PackageInstances);
        _processorCounter = counter;
        if (_processorCounter is null)
        {
            if (transientFailure)
                _processorRetryAfterTicks = Environment.TickCount64 + ProcessorRetryBackoffMilliseconds;
            else
                _processorUnavailable = true;
        }
        else
        {
            _processorRetryAfterTicks = 0;
            AppLog.Info($"Processor power counter opened: {_processorCounter.Instance}");
        }

        return _processorCounter;
    }

    /// <summary>
    /// One PDH query over the energy meter's package power counter. The counter is a rate
    /// (PERF_AVERAGE_BULK over 100 ns ticks) and reports nothing until two collections are
    /// separated in time, hence the baseline collection in <see cref="TryOpen"/>.
    /// </summary>
    private sealed class ProcessorPowerCounter
    {
        private const uint FormatDouble = 0x0000_0200;

        private readonly IntPtr _query;
        private readonly IntPtr _counter;

        private ProcessorPowerCounter(IntPtr query, IntPtr counter, string instance)
        {
            _query = query;
            _counter = counter;
            Instance = instance;
        }

        internal string Instance { get; }

        internal static (ProcessorPowerCounter? Counter, bool TransientFailure) TryOpen(IEnumerable<string> instances)
        {
            foreach (var instance in instances)
            {
                var openStatus = PdhOpenQuery(null, IntPtr.Zero, out var query);
                if (openStatus != 0)
                {
                    AppLog.Error($"PdhOpenQuery failed for processor power counter (0x{openStatus:X8})");
                    return (null, true);
                }

                // PdhAddEnglishCounter takes the name of the counter set in English, which is
                // what lets the same path work on a system with another display language.
                if (PdhAddEnglishCounter(query, $@"\Energy Meter({instance})\Power", IntPtr.Zero, out var counter) == 0)
                {
                    PdhCollectQueryData(query);
                    return (new ProcessorPowerCounter(query, counter, instance), false);
                }

                PdhCloseQuery(query);
            }

            return (null, false);
        }

        internal double? Read()
        {
            if (PdhCollectQueryData(_query) != 0)
                return null;

            if (PdhGetFormattedCounterValue(_counter, FormatDouble, out _, out var value) != 0)
                return null;

            // PDH_CSTATUS_VALID_DATA (0) and PDH_CSTATUS_NEW_DATA (1) are both usable values;
            // any other status reports a short interval, missing sample, or broken counter.
            if (value.Status is not (0u or 1u))
                return null;

            var watts = value.Value / 1000.0;
            return watts is >= 0 and < PlausibleMaxWatts ? watts : null;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FormattedCounterValue
    {
        public uint Status;
        public double Value;
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQuery(string? dataSource, IntPtr userData, out IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounter(IntPtr query, string path, IntPtr userData, out IntPtr counter);

    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(IntPtr query);

    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(IntPtr query);

    [DllImport("pdh.dll")]
    private static extern uint PdhGetFormattedCounterValue(IntPtr counter, uint format, out uint type, out FormattedCounterValue value);
}
