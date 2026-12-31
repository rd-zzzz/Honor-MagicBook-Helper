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
    // The capability bitmap is asked for once when the control reader starts. A device that
    // is not awake yet (screen locked) accepts the write and never answers, and the reply
    // is the only source of the bitmap for the rest of the run: a couple of timed retries
    // cover that without turning an old firmware that never answers into a stream of writes.
    private const int CapabilityQueryAttempts = 3;
    private const int CapabilityQueryRetryDelayMilliseconds = 3_000;
    // Step of the WmiSetBrightness fallback path: finer than the firmware's 10%,
    // so that movement along the touchpad edge changes brightness smoothly.
    private const int BrightnessStepPercent = 3;

    private readonly Action<string> _reportError;
    private readonly Action? _toggleControlPanel;
    private readonly Action<TouchpadWindowCorner>? _handleCorner;
    private readonly Action<int>? _stepExternalBrightness;
    private readonly Action<bool>? _stepVolume;
    private readonly Lock _actionLock = new();
    private readonly Lock _lifecycleLock = new();
    private CancellationTokenSource _cancellation = new();
    // Repeat suppression is tracked per report type: a volume or Control Center report
    // between two brightness reports must not reset the brightness suppression window.
    private readonly Dictionary<byte, (byte Direction, long Time)> _lastGestureByType = new();
    private long _lastUnknownReport;
    private int _loggedTelemetryStatus;
    private readonly Dictionary<byte, long> _lastForeignReport = new();
    private bool _disposed;

    private readonly Action? _noteManualStep;

    internal static int BrightnessDelta(bool up, bool firmware)
        => (up ? 1 : -1) * (firmware ? 10 : BrightnessStepPercent);

    internal TouchpadBrightnessService(
        Action<string> reportError,
        Action? toggleControlPanel = null,
        Action<TouchpadWindowCorner>? handleCorner = null,
        Action<int>? stepExternalBrightness = null,
        Action<bool>? stepVolume = null, Action? noteManualStep = null)
    {
        _reportError = reportError;
        _toggleControlPanel = toggleControlPanel;
        _handleCorner = handleCorner;
        _stepExternalBrightness = stepExternalBrightness;
        _stepVolume = stepVolume;
        _noteManualStep = noteManualStep;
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
        var allowed = TouchpadVendorLink.GetCandidateDevices();
        string[] known;
        lock (KnownDeviceIdsLock)
            known = KnownDeviceIds.ToArray();

        return IsSupportedDevicePath(
            devicePath,
            allowed,
            known,
            enumerateCandidatePaths: () => HidDevice.Enumerate()
                .Where(device => allowed.Contains((device.VendorId, device.ProductId)))
                .Where(device => device.UsagePage >= 0xFF00)
                .Select(device => device.Path),
            rememberPaths: RememberDeviceIds);
    }

    internal static bool IsSupportedDevicePath(
        string devicePath,
        IReadOnlyCollection<(ushort Vendor, ushort Product)> allowedDevices,
        IReadOnlyCollection<string> knownPrefixes,
        Func<IEnumerable<string>>? enumerateCandidatePaths = null,
        Action<IEnumerable<string>>? rememberPaths = null)
    {
        if (allowedDevices.Any(device =>
                devicePath.Contains($"vid_{device.Vendor:x4}", StringComparison.OrdinalIgnoreCase)
                && devicePath.Contains($"pid_{device.Product:x4}", StringComparison.OrdinalIgnoreCase)))
            return true;

        var prefix = ExtractDeviceIdPrefix(devicePath);
        if (prefix is null)
            return false;

        if (knownPrefixes.Contains(prefix, StringComparer.OrdinalIgnoreCase))
            return true;

        // Cold-plug I2C touchpads have no VID/PID in the interface path; if StartCore() ran
        // before the device first appeared, learn its prefix from live candidate enumeration.
        if (enumerateCandidatePaths is null)
            return false;

        try
        {
            var candidatePaths = enumerateCandidatePaths().ToArray();
            if (candidatePaths.Length == 0)
                return false;

            rememberPaths?.Invoke(candidatePaths);
            return candidatePaths.Any(path =>
                string.Equals(ExtractDeviceIdPrefix(path), prefix, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception exception)
        {
            AppLog.Error("Failed to check arrived HID device against touchpad candidates", exception);
            return false;
        }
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
            // Replies still completing on the cancelled readers belong to the previous
            // generation and must not overwrite the bitmap read after the restart.
            TouchpadVendorLink.AdvanceCapabilityGeneration();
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

            var capabilityGeneration = TouchpadVendorLink.CapabilityGeneration;
            foreach (var device in candidates)
                _ = ReadDevice(device, cancellation, capabilityGeneration);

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

    private async Task ReadDevice(HidDeviceInfo device, CancellationToken cancellation, long capabilityGeneration)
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
            var isControlCollection = device.UsagePage == 0xFF00 && device.Usage == 0x0001;
            var queriedCapabilities = false;
            while (!cancellation.IsCancellationRequested)
            {
                var readTask = stream.ReadAsync(buffer, cancellation);
                if (isControlCollection && !queriedCapabilities)
                {
                    queriedCapabilities = true;
                    // Queue the overlapped read before sending 0E F0 00 so the reply cannot race ahead of it.
                    _ = Task.Run(() =>
                    {
                        if (!cancellation.IsCancellationRequested)
                            TouchpadVendorLink.TryQueryCapabilities();
                    });
                    _ = RetryCapabilityQueryAsync(cancellation);
                }

                var count = await readTask.ConfigureAwait(false);
                // The read can complete after cancellation was requested; do not act on
                // a report from a reader that has already been replaced or disposed.
                if (cancellation.IsCancellationRequested)
                    break;
                // Zero means end of stream; without breaking out the loop would spin idle.
                if (count == 0)
                    break;
                if (count >= 3 && buffer[0] == TouchpadVendorLink.ReportId)
                    ProcessGesture(buffer, count, capabilityGeneration);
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

    private static async Task RetryCapabilityQueryAsync(CancellationToken cancellation)
    {
        try
        {
            for (var attempt = 2; attempt <= CapabilityQueryAttempts; attempt++)
            {
                await Task.Delay(CapabilityQueryRetryDelayMilliseconds, cancellation).ConfigureAwait(false);
                if (cancellation.IsCancellationRequested || TouchpadVendorLink.GetSupportedGestureIds() is not null)
                    return;

                AppLog.Info($"Touchpad gesture capability query got no reply; retrying ({attempt}/{CapabilityQueryAttempts})");
                TouchpadVendorLink.TryQueryCapabilities();
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
    }

    internal enum TouchpadReportKind
    {
        Unknown,
        Capabilities,
        TelemetryStatus,
        TopLeftCorner,
        TopRightCorner,
        ControlCenter,
        BrightnessUp,
        BrightnessDown,
        VolumeUp,
        VolumeDown
    }

    internal static TouchpadReportKind ClassifyReport(byte type, byte value)
    {
        if (type == TouchpadVendorLink.GestureSupportQueryCommand)
            return TouchpadReportKind.Capabilities;

        if (type == TouchpadVendorLink.TelemetryStatusEventCommand)
            return TouchpadReportKind.TelemetryStatus;

        if (value == TouchpadVendorLink.CornerEventValue)
        {
            if (type == TouchpadVendorLink.TopLeftCornerEventCommand)
                return TouchpadReportKind.TopLeftCorner;
            if (type == TouchpadVendorLink.TopRightCornerEventCommand)
                return TouchpadReportKind.TopRightCorner;
        }

        if (type == TouchpadVendorLink.ControlCenterEventCommand
            && value == TouchpadVendorLink.ControlCenterEventValue)
            return TouchpadReportKind.ControlCenter;

        if (type == TouchpadVendorLink.GestureEventCommand)
        {
            if (value == DirectionUp)
                return TouchpadReportKind.BrightnessUp;
            if (value == DirectionDown)
                return TouchpadReportKind.BrightnessDown;
        }

        if (type == TouchpadVendorLink.VolumeEventCommand)
        {
            if (value == DirectionUp)
                return TouchpadReportKind.VolumeUp;
            if (value == DirectionDown)
                return TouchpadReportKind.VolumeDown;
        }

        return TouchpadReportKind.Unknown;
    }

    private void ProcessGesture(byte[] report, int count, long capabilityGeneration)
    {
        var type = report[1];
        var value = report[2];
        var kind = ClassifyReport(type, value);

        if (kind == TouchpadReportKind.Capabilities)
        {
            if (TouchpadVendorLink.TryStoreCapabilities(report.AsSpan(0, count), capabilityGeneration))
            {
                var ids = TouchpadVendorLink.GetSupportedGestureIds() ?? [];
                AppLog.Info($"Touchpad gesture capabilities (0xF0): [{string.Join(", ", ids)}]");
            }
            return;
        }

        if (kind == TouchpadReportKind.TelemetryStatus)
        {
            if (Interlocked.Exchange(ref _loggedTelemetryStatus, 1) == 0)
                AppLog.Info($"Touchpad status report (0x0E, telemetry only): {Convert.ToHexString(report, 0, count)}");
            return;
        }

        if (kind is TouchpadReportKind.TopLeftCorner or TouchpadReportKind.TopRightCorner)
        {
            var corner = kind == TouchpadReportKind.TopLeftCorner
                ? TouchpadWindowCorner.TopLeft
                : TouchpadWindowCorner.TopRight;
            if (IsRepeat(type, value, CornerSuppressMilliseconds))
                return;

            // The firmware only reports the press - the window operation is ours:
            // PC Manager performs it in its own plugin, which is not running here.
            AppLog.Info($"Touchpad corner press: {corner}");
            _handleCorner?.Invoke(corner);
            return;
        }

        if (kind == TouchpadReportKind.ControlCenter)
        {
            if (IsRepeat(type, value, RepeatSuppressMilliseconds))
                return;

            // The firmware flag only opens the event source: PC Manager's own action
            // is disabled by TouchpadGesturesController while the helper owns the gesture.
            _toggleControlPanel?.Invoke();
            return;
        }

        if (kind is TouchpadReportKind.VolumeUp or TouchpadReportKind.VolumeDown)
        {
            if (IsRepeat(type, value, RepeatSuppressMilliseconds))
                return;

            _stepVolume?.Invoke(kind == TouchpadReportKind.VolumeUp);
            return;
        }

        if (kind is not (TouchpadReportKind.BrightnessUp or TouchpadReportKind.BrightnessDown))
        {
            // Silence here would make a changed firmware report unexplainable: this is how
            // the corner mapping was left unverified in the first place.
            LogUnknownReport(report, count, type == TouchpadVendorLink.ControlCenterEventCommand ? "corner" : "edge");
            return;
        }

        // A report queued before the switch was turned off, or one for a gesture the
        // firmware bitmap omits, must not change the brightness.
        if (!TouchpadGesturesController.IsActive(TouchpadEdgeGesture.Brightness))
            return;

        lock (_actionLock)
        {
            var now = Environment.TickCount64;
            if (IsRepeatReport(_lastGestureByType, type, value, now, RepeatSuppressMilliseconds))
                return;

            try
            {
                var up = kind == TouchpadReportKind.BrightnessUp;
                // Same order as in PC Manager: Honor ACPI-WMI first - the firmware makes the step,
                // Windows draws the standard OSD itself. The fallback is WmiSetBrightness:
                // the brightness changes, but there will be no OSD.
                _noteManualStep?.Invoke();
                var firmware = HonorAcpiBrightness.TryStep(up);
                var delta = BrightnessDelta(up, firmware);
                if (firmware || BrightnessController.Change(delta) >= 0)
                    _stepExternalBrightness?.Invoke(delta);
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
    private bool IsRepeat(byte type, byte value, int window)
    {
        lock (_actionLock)
            return IsRepeatReport(_lastGestureByType, type, value, Environment.TickCount64, window);
    }

    /// <summary>
    /// Pure check-and-update for one report type. Brightness calls this while already
    /// holding <see cref="_actionLock"/> to keep suppression and the action atomic;
    /// callers looking at the dictionary must hold the same lock.
    /// </summary>
    internal static bool IsRepeatReport(
        Dictionary<byte, (byte Direction, long Time)> lastByType,
        byte type,
        byte value,
        long now,
        int window)
    {
        if (lastByType.TryGetValue(type, out var last)
            && last.Direction == value
            && now - last.Time < window)
            return true;
        lastByType[type] = (value, now);
        return false;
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
