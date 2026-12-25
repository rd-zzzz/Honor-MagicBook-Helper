using System.Runtime.InteropServices;

namespace HonorMagicBookHelper;

internal sealed class TouchpadBrightnessService : IDisposable
{
    private const byte DirectionUp = 0x01;
    private const byte DirectionDown = 0x02;
    private const int RepeatSuppressMilliseconds = 150;
    // A corner press is a discrete click, not a continuous swipe: the window is
    // minimized or closed once, and a repeated report of the same press must not close
    // the next window that happens to come to the foreground in the meantime. A second
    // deliberate press still gets through, so the window is shorter than a double click
    // of a person but longer than the report burst.
    private const int CornerSuppressMilliseconds = 400;
    private const int UnknownReportLogIntervalMilliseconds = 1_000;
    // Step of the WmiSetBrightness fallback path: finer than the firmware's 10%,
    // so that movement along the touchpad edge changes brightness smoothly.
    private const int BrightnessStepPercent = 3;

    private readonly Action<string> _reportError;
    private readonly Action? _toggleControlPanel;
    private readonly Action<TouchpadWindowCorner>? _handleCorner;
    private readonly Action<int>? _stepExternalBrightness;
    private readonly Lock _actionLock = new();
    private readonly Lock _lifecycleLock = new();
    private CancellationTokenSource _cancellation = new();
    private (byte Type, byte Direction, long Time) _lastGesture;
    private (byte Type, byte Direction, long Time) _lastCorner;
    private long _lastUnknownReport;
    private readonly Dictionary<byte, long> _lastForeignReport = new();
    private bool _disposed;

    internal TouchpadBrightnessService(
        Action<string> reportError,
        Action? toggleControlPanel = null,
        Action<TouchpadWindowCorner>? handleCorner = null,
        Action<int>? stepExternalBrightness = null)
    {
        _reportError = reportError;
        _toggleControlPanel = toggleControlPanel;
        _handleCorner = handleCorner;
        _stepExternalBrightness = stepExternalBrightness;
    }

    private static readonly Lock KnownDeviceIdsLock = new();
    private static readonly HashSet<string> KnownDeviceIds = new(StringComparer.OrdinalIgnoreCase);

    // Checks by the device interface path (WM_DEVICECHANGE) whether it belongs
    // to the supported touchpads, so that readers are not restarted for foreign devices.
    // Both halves of the identity take part: the Goodix vendor id is also used by other
    // parts (a fingerprint reader, for one), and its device events must not restart
    // the readers or replay the firmware settings. I2C touchpads have no VID/PID in their
    // interface path (e.g. \\?\HID#TOPS010&COL07#...), so hardware ID prefixes discovered
    // at startup are matched as well.
    internal static bool IsSupportedDevicePath(string devicePath)
    {
        if (TouchpadVendorLink.GetCandidateDevices().Any(device =>
                devicePath.Contains($"vid_{device.Vendor:x4}", StringComparison.OrdinalIgnoreCase)
                && devicePath.Contains($"pid_{device.Product:x4}", StringComparison.OrdinalIgnoreCase)))
            return true;

        var prefix = ExtractDeviceIdPrefix(devicePath);
        if (prefix is null)
            return false;

        lock (KnownDeviceIdsLock)
            return KnownDeviceIds.Contains(prefix);
    }

    /// <summary>
    /// Extracts the hardware ID segment from a HID interface or instance path
    /// (e.g. <c>\\?\HID#TOPS010&amp;COL07#5&amp;...#{guid}</c> or <c>HID\TOPS010&amp;COL07\...</c>).
    /// </summary>
    internal static string? ExtractDeviceIdPrefix(string? devicePath)
    {
        if (string.IsNullOrWhiteSpace(devicePath))
            return null;

        var normalized = devicePath.Trim().Replace('\\', '#');
        const string marker = "hid#";
        var start = normalized.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (start < 0)
            return null;

        start += marker.Length;
        var end = normalized.IndexOf('#', start);
        var segment = end >= 0 ? normalized[start..end] : normalized[start..];
        return segment.Length > 0 ? segment : null;
    }

    internal static void RememberDeviceIds(IEnumerable<string> devicePaths)
    {
        lock (KnownDeviceIdsLock)
        {
            foreach (var path in devicePaths)
            {
                if (ExtractDeviceIdPrefix(path) is { } prefix)
                    KnownDeviceIds.Add(prefix);
            }
        }
    }

    internal void Start()
    {
        lock (_lifecycleLock)
        {
            if (_disposed)
                return;
            if (!StartCore(_cancellation.Token))
                AppLog.Info("No compatible Honor touchpad was found");
        }
    }

    // Recreates the readers after the device is connected/disconnected
    // (sleep, touchpad driver reinstall): the old handles are dead by that moment.
    internal void Restart()
    {
        lock (_lifecycleLock)
        {
            if (_disposed)
                return;
            _cancellation.Cancel();
            _cancellation.Dispose();
            _cancellation = new CancellationTokenSource();
            if (StartCore(_cancellation.Token))
                AppLog.Info("Touchpad readers restarted after device change");
        }
    }

    private bool StartCore(CancellationToken cancellation)
    {
        try
        {
            var allowed = TouchpadVendorLink.GetCandidateDevices();
            var candidates = HidDevice.Enumerate()
                .Where(device => allowed.Contains((device.VendorId, device.ProductId)))
                .Where(device => device.UsagePage >= 0xFF00)
                .ToArray();

            RememberDeviceIds(candidates.Select(device => device.Path));

            foreach (var device in candidates)
                _ = ReadDevice(device, cancellation);

            return candidates.Length > 0;
        }
        catch (Exception exception)
        {
            _reportError(L.T(
                $"Ошибка запуска тачпада: {exception.Message}",
                $"Touchpad startup failed: {exception.Message}",
                $"触控板启动失败：{exception.Message}"));
            return false;
        }
    }

    public void Dispose()
    {
        lock (_lifecycleLock)
        {
            if (_disposed)
                return;
            _disposed = true;
            _cancellation.Cancel();
            _cancellation.Dispose();
        }
    }

    private async Task ReadDevice(HidDeviceInfo device, CancellationToken cancellation)
    {
        using var handle = device.OpenForReading();
        if (handle.IsInvalid)
        {
            // A collection that cannot be opened produces no events at all, which looks
            // exactly like firmware that reports nothing. The corner gesture was
            // investigated once without this line, and the two cases were indistinguishable.
            AppLog.Error($"Touchpad reader could not open [{device.UsagePage:X4}:{device.Usage:X4}] " +
                $"(error {Marshal.GetLastWin32Error()})");
            return;
        }

        AppLog.Info($"Touchpad reader started for [{device.UsagePage:X4}:{device.Usage:X4}]");

        try
        {
            await using var stream = new FileStream(handle, FileAccess.Read,
                Math.Max(device.InputReportLength, (ushort)64), true);
            var buffer = new byte[Math.Max(device.InputReportLength, (ushort)64)];
            while (!cancellation.IsCancellationRequested)
            {
                var count = await stream.ReadAsync(buffer, cancellation).ConfigureAwait(false);
                // Zero means end of stream; without breaking out the loop would spin idle.
                if (count == 0)
                    break;
                if (count >= 3 && buffer[0] == TouchpadVendorLink.ReportId)
                    ProcessGesture(buffer, count);
                else
                    LogForeignReport(buffer, count, device);
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (ObjectDisposedException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            // The device disappeared (sleep, driver reinstall) - the reader terminates,
            // WM_DEVICECHANGE will restart it when the device shows up.
            AppLog.Error($"Touchpad reader stopped: {exception.Message}");
        }
    }

    private void ProcessGesture(byte[] report, int count)
    {
        var type = report[1];
        var value = report[2];

        if (value == TouchpadVendorLink.CornerEventValue)
        {
            var corner = type switch
            {
                TouchpadVendorLink.TopLeftCornerEventCommand => TouchpadWindowCorner.TopLeft,
                TouchpadVendorLink.TopRightCornerEventCommand => TouchpadWindowCorner.TopRight,
                _ => (TouchpadWindowCorner?)null
            };

            if (corner is not null)
            {
                if (IsRepeat(ref _lastCorner, type, value, CornerSuppressMilliseconds))
                    return;

                // The firmware only reports the press - the window operation is ours:
                // PC Manager performs it in its own plugin, which is not running here.
                AppLog.Info($"Touchpad corner press: {corner}");
                _handleCorner?.Invoke(corner.Value);
                return;
            }
        }

        if (type == TouchpadVendorLink.ControlCenterEventCommand)
        {
            if (value != TouchpadVendorLink.ControlCenterEventValue)
            {
                LogUnknownReport(report, count, "corner");
                return;
            }

            if (IsRepeat(ref _lastGesture, type, value, RepeatSuppressMilliseconds))
                return;

            // The firmware flag only opens the event source: PC Manager's own action
            // is disabled by TouchpadGesturesController while the helper owns the gesture.
            _toggleControlPanel?.Invoke();
            return;
        }

        if (type != TouchpadVendorLink.GestureEventCommand
            || value is not (DirectionUp or DirectionDown))
        {
            // Silence here would make a changed firmware report unexplainable: this is how
            // the corner mapping was left unverified in the first place.
            LogUnknownReport(report, count, "edge");
            return;
        }

        lock (_actionLock)
        {
            var now = Environment.TickCount64;
            if (_lastGesture.Type == type && _lastGesture.Direction == value
                && now - _lastGesture.Time < RepeatSuppressMilliseconds)
                return;
            _lastGesture = (type, value, now);

            try
            {
                var up = value == DirectionUp;
                // Same order as in PC Manager: Honor ACPI-WMI first - the firmware makes the step,
                // Windows draws the standard OSD itself. The fallback is WmiSetBrightness:
                // the brightness changes, but there will be no OSD.
                if (!HonorAcpiBrightness.TryStep(up))
                    BrightnessController.Change(up ? BrightnessStepPercent : -BrightnessStepPercent);
                _stepExternalBrightness?.Invoke(up ? BrightnessStepPercent : -BrightnessStepPercent);
            }
            catch (Exception exception)
            {
                _reportError(L.T(
                    $"Не удалось изменить яркость: {exception.Message}",
                    $"Could not change brightness: {exception.Message}",
                    $"无法调整亮度：{exception.Message}"));
            }
        }
    }

    /// <summary>
    /// True when the same report arrived within the suppression window. The decision and
    /// the timestamp update happen under one lock: the reader has one thread per HID
    /// collection, and two collections can report the same gesture.
    /// </summary>
    private bool IsRepeat(ref (byte Type, byte Direction, long Time) last, byte type, byte value, int window)
    {
        lock (_actionLock)
        {
            var now = Environment.TickCount64;
            if (last.Type == type && last.Direction == value && now - last.Time < window)
                return true;
            last = (type, value, now);
            return false;
        }
    }

    /// <summary>
    /// A report from a vendor collection that is not the 0x0E control channel. Logged
    /// because a gesture can arrive under another report ID, and until that is ruled out
    /// "the firmware reports nothing" cannot be told apart from "we listen on one channel
    /// only". Throttled per report ID: some collections stream continuously.
    /// </summary>
    private void LogForeignReport(byte[] report, int count, HidDeviceInfo device)
    {
        if (count < 1)
            return;

        lock (_actionLock)
        {
            var now = Environment.TickCount64;
            if (_lastForeignReport.TryGetValue(report[0], out var last)
                && now - last < UnknownReportLogIntervalMilliseconds * 5)
                return;
            _lastForeignReport[report[0]] = now;
        }

        AppLog.Info($"Touchpad report id 0x{report[0]:X2} on [{device.UsagePage:X4}:{device.Usage:X4}] " +
            $"is not handled: {Convert.ToHexString(report, 0, count)}");
    }

    /// <summary>
    /// A vendor report that no handler claims. Throttled to one line per second: a firmware
    /// that keeps sending the same report must not turn the log into a stream of identical
    /// lines, while the first press of an unknown gesture always reaches the log.
    /// </summary>
    private void LogUnknownReport(byte[] report, int count, string source)
    {
        var now = Environment.TickCount64;
        if (now - _lastUnknownReport < UnknownReportLogIntervalMilliseconds)
            return;
        _lastUnknownReport = now;
        AppLog.Info($"Unhandled touchpad {source} report: {Convert.ToHexString(report, 0, count)}");
    }
}
