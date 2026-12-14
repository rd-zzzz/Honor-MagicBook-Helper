using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace HonorMagicBookHelper;

/// <summary>
/// What the operating system reports about the machine as a whole, as opposed to the
/// firmware values in <see cref="DeviceState"/>. Everything here comes from user-mode
/// APIs - system times, memory info, drive info, interface counters, the battery and the
/// energy meter counters - so it needs neither the privileged task nor administrator
/// rights; that is also why it lives apart from the BIOS reads instead of extending
/// <see cref="DeviceState"/>.
///
/// The rate-based fields (CPU load, network) need two samples and stay null until the
/// second one; the caller shows a dash rather than an invented zero.
/// </summary>
internal readonly record struct SystemState(
    int? CpuLoadPercent,
    long? MemoryUsedBytes,
    long? MemoryTotalBytes,
    long? DiskFreeBytes,
    long? DiskTotalBytes,
    long? NetworkDownBytesPerSecond,
    long? NetworkUpBytesPerSecond,
    double? BatteryPowerWatts,
    double? CpuPackageWatts)
{
    internal static SystemState Empty => default;
}

/// <summary>
/// The sampler behind <see cref="SystemState"/>. Not thread-safe on purpose: it is driven
/// by the control panel's own timer on the UI thread, which is the only place these
/// numbers are shown.
/// </summary>
internal sealed class SystemStateReader
{
    // CPU load is the share of the time since the previous call that was not idle, so the
    // first call has no interval to divide by and reports nothing.
    private ulong _lastIdle;
    private ulong _lastKernel;
    private ulong _lastUser;
    private bool _hasCpuBaseline;

    // Interface counters are summed over the adapters that are up; a cable pulled between
    // two samples makes the sum smaller, which is a reset rather than negative traffic.
    private long _lastReceived;
    private long _lastSent;
    private bool _hasNetworkBaseline;
    private uint? _lastActiveInterface;

    private long _lastTimestamp;

    internal SystemState Read()
    {
        var now = Environment.TickCount64;
        var elapsed = _lastTimestamp == 0 ? 0 : now - _lastTimestamp;
        _lastTimestamp = now;

        var disk = ReadSystemDrive();
        var memory = ReadMemory();
        var (down, up) = ReadNetwork(elapsed);
        return new SystemState(
            ReadCpuLoad(),
            memory?.Used,
            memory?.Total,
            disk?.Free,
            disk?.Total,
            down,
            up,
            // Both are cached by their own readers: the strip samples every second, the
            // tooltip asks for the battery value again, and neither changes faster than that.
            PowerSensors.BatteryWatts(),
            PowerSensors.ProcessorWatts());
    }

    private int? ReadCpuLoad()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user))
            return null;

        var idleNow = ToUInt64(idle);
        var kernelNow = ToUInt64(kernel);
        var userNow = ToUInt64(user);

        if (!_hasCpuBaseline)
        {
            _lastIdle = idleNow;
            _lastKernel = kernelNow;
            _lastUser = userNow;
            _hasCpuBaseline = true;
            return null;
        }

        var idleDelta = idleNow - _lastIdle;
        var totalDelta = (kernelNow - _lastKernel) + (userNow - _lastUser);
        _lastIdle = idleNow;
        _lastKernel = kernelNow;
        _lastUser = userNow;

        if (totalDelta == 0)
            return null;

        // Kernel time includes the idle time, so busy is the total minus idle.
        var busy = totalDelta > idleDelta ? totalDelta - idleDelta : 0;
        return (int)Math.Clamp(Math.Round(busy * 100.0 / totalDelta), 0, 100);
    }

    private static (long Used, long Total)? ReadMemory()
    {
        var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        if (!GlobalMemoryStatusEx(ref status))
            return null;

        var total = (long)status.TotalPhys;
        var available = (long)status.AvailablePhys;
        return (Math.Max(0, total - available), total);
    }

    /// <summary>
    /// The drive Windows itself is installed on: free space there is what a person means
    /// by "how much room is left", and it exists on every machine.
    /// </summary>
    private static (long Free, long Total)? ReadSystemDrive()
    {
        try
        {
            var root = Path.GetPathRoot(Environment.SystemDirectory);
            if (string.IsNullOrEmpty(root))
                return null;

            var drive = new DriveInfo(root);
            return drive.IsReady ? (drive.TotalFreeSpace, drive.TotalSize) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                              or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private (long? Down, long? Up) ReadNetwork(long elapsedMilliseconds)
    {
        long received;
        long sent;
        uint? active;
        var matched = false;
        try
        {
            // Only the adapter Windows would actually use for the internet: a machine with a
            // Hyper-V or a WSL switch has several adapters that are "up" and see the same
            // packets, and summing them reports the traffic twice. With no route at all there
            // is nothing to show either way.
            active = ActiveInterfaceIndex();
            if (active is null)
            {
                _hasNetworkBaseline = false;
                _lastActiveInterface = null;
                return (null, null);
            }

            received = 0;
            sent = 0;
            foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (adapter.OperationalStatus != OperationalStatus.Up
                    || adapter.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                    continue;

                try
                {
                    if (adapter.GetIPProperties().GetIPv4Properties()?.Index != active.Value)
                        continue;

                    // The counters are 32-bit in the IP helper API even though the wrapper
                    // exposes them as long: the cast makes a wrap of the counter count as a
                    // reset instead of a huge number.
                    var statistics = adapter.GetIPv4Statistics();
                    received += unchecked((uint)statistics.BytesReceived);
                    sent += unchecked((uint)statistics.BytesSent);
                    matched = true;
                }
                catch (NetworkInformationException)
                {
                    // An adapter that disappeared between enumeration and the query.
                }
            }
        }
        catch (NetworkInformationException exception)
        {
            // Enumerating the interfaces itself failed - the whole stack was reset between
            // two samples. One missing reading is worth less than a second of the strip, and
            // the next sample starts its own baseline.
            AppLog.Info($"Could not enumerate the network interfaces: {exception.Message}");
            _hasNetworkBaseline = false;
            _lastActiveInterface = null;
            return (null, null);
        }

        if (!matched)
        {
            _hasNetworkBaseline = false;
            _lastActiveInterface = null;
            return (null, null);
        }

        if (!_hasNetworkBaseline || _lastActiveInterface != active || elapsedMilliseconds <= 0)
        {
            _hasNetworkBaseline = true;
            _lastActiveInterface = active;
            _lastReceived = received;
            _lastSent = sent;
            return (null, null);
        }

        var receivedDelta = received - _lastReceived;
        var sentDelta = sent - _lastSent;
        _lastReceived = received;
        _lastSent = sent;
        if (receivedDelta < 0 || sentDelta < 0)
            return (null, null);

        return (receivedDelta * 1000 / elapsedMilliseconds, sentDelta * 1000 / elapsedMilliseconds);
    }

    /// <summary>
    /// The interface a connection to the internet would leave through, or null when there
    /// is no route (offline machine, no default gateway).
    /// </summary>
    private static uint? ActiveInterfaceIndex()
    {
        // 1.1.1.1 in host byte order: any public address needs the default route.
        return GetBestInterface(0x01010101, out var index) == 0 ? index : null;
    }

    private static ulong ToUInt64(NativeFileTime time) => ((ulong)time.High << 32) | time.Low;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeFileTime
    {
        public uint Low;
        public uint High;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailablePhys;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out NativeFileTime idle, out NativeFileTime kernel, out NativeFileTime user);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    [DllImport("iphlpapi.dll")]
    private static extern uint GetBestInterface(uint destination, out uint index);
}

/// <summary>
/// The one place the current system values are held, so the overview (and anything added
/// later) reads the same numbers instead of sampling twice.
/// </summary>
internal static class SystemSensors
{
    private static readonly SystemStateReader Reader = new();

    internal static SystemState Current { get; private set; } = SystemState.Empty;

    /// <summary>Samples again and stores the result. Must be called on the UI thread.</summary>
    internal static SystemState Refresh()
    {
        Current = Reader.Read();
        return Current;
    }
}
