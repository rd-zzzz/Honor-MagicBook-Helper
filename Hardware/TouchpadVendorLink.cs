using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace HonorMagicBookHelper;

/// <summary>
/// Control channel for the Honor touchpad firmware (Goodix force pad).
///
/// All settings go out as an ordinary 9-byte output report to the vendor collection
/// COL07 (UsagePage 0xFF00, Usage 0x01, In=9 / Out=9):
///
///     0E &lt;subcommand&gt; &lt;value&gt; 00 00 00 00 00 00
///
/// where 0x0E is the Report ID. The known subcommands were captured by intercepting WriteFile
/// in MBAMessageCenter.exe (the host of MagicTouchPadPlugin.dll) while changing
/// settings in MagicTouchPadSettingUI.exe:
///
/// | 0x01 | press sensitivity              | 0 low / 1 high            |
/// | 0x02 | vibration intensity            | 0 low / 1 medium / 2 high |
/// | 0x03 | edge gesture event (input)     | 1 / 2 - brightness direction |
/// | 0x07 | brightness gesture, left edge  | 0 / 1                     |
/// | 0x08 | volume gesture, right edge     | 0 / 1                     |
/// | 0x09 | Control Center event source    | 0 / 1                     |
/// | 0x0A | corner setting; input event 0E 0A 03 - Control Center swipe |
///
/// 0x09 enables the firmware event source; it does not perform the action itself.
/// While it is on, the two-finger swipe from the right edge arrives as
/// 0E 0A 03 and <see cref="TouchpadBrightnessService"/> toggles the helper's panel.
/// 0x0A is also the output subcommand for the corner setting; the incoming 0x0A
/// report is a separate event. 0x01 (sensitivity) is confirmed from <c>MagicTouchPadPlugin.dll</c>,
/// which also queries the 13-gesture capability bitmap via <c>0E F0 00</c> (not <c>0E 0E 00</c>,
/// which only logs telemetry); live <c>ZQC-P</c> capture returned <c>0E F0 78 80 15 08 00 00 00</c>.
/// PC Manager mirrors the state in HKCU\SOFTWARE\PCManager\TouchPadSetting, but the registry there
/// is only storage: this report is what actually applies the setting.
/// </summary>
internal static class TouchpadVendorLink
{
    internal const byte ReportId = 0x0E;
    internal const byte PressureSensitivityCommand = 0x01;
    internal const byte HapticsCommand = 0x02;
    /// <summary>Arrives in an incoming report when swiping along the edge; the value is the direction.</summary>
    internal const byte GestureEventCommand = 0x03;
    /// <summary>Incoming report for right-edge volume swipe on models that delegate volume to the host (1 = up, 2 = down).</summary>
    internal const byte VolumeEventCommand = 0x04;
    /// <summary>Periodic firmware status/telemetry frame (0E 0E xx); PC Manager only logs it as event 633001003.</summary>
    internal const byte TelemetryStatusEventCommand = 0x0E;
    internal const byte EdgeBrightnessCommand = 0x07;
    internal const byte EdgeVolumeCommand = 0x08;
    internal const byte EdgeControlCenterCommand = 0x09;
    internal const byte WindowCornerCommand = 0x0A;
    /// <summary>Queries the firmware gesture-capability bitmap via <c>0E F0 00</c> (reply arrives on COL07).</summary>
    internal const byte GestureSupportQueryCommand = 0xF0;

    /// <summary>Official <c>GestureAlgorithmType</c> IDs reported in the <c>0E F0</c> capability bitmap.</summary>
    internal static readonly int[] KnownGestureIds = [1, 2, 3, 4, 5, 6, 15, 16, 17, 18, 20, 26, 27];
    /// <summary>
    /// Incoming report for the two-finger Control Center swipe. The report shares
    /// the 0x0A subcommand with the corner setting, but this is a separate event:
    /// the third byte is 0x03. It only arrives while 0x09 is enabled.
    /// </summary>
    internal const byte ControlCenterEventCommand = 0x0A;
    internal const byte ControlCenterEventValue = 0x03;

    /// <summary>
    /// Incoming reports for the corner press, captured on a live device (MagicBook Pro 14,
    /// Goodix HID, COL07): a press in the top-left corner arrives as <c>0E 08 00</c>, a press
    /// in the top-right corner as <c>0E 09 00</c>. One press produces exactly one report, and
    /// the third byte stayed 0x00 in every press of the test run.
    ///
    /// The press therefore does NOT arrive as a 0x0A event, although 0x0A is the subcommand
    /// that enables the gesture. 0x0A with the value 0x03 is the two-finger Control Center
    /// swipe. The incoming numbering overlaps the output subcommands (0x08 disables the volume
    /// gesture, 0x09 the Control Center event source), but the two directions are told apart by
    /// the report direction: this helper writes those values and reads these reports.
    /// </summary>
    internal const byte TopLeftCornerEventCommand = 0x08;
    internal const byte TopRightCornerEventCommand = 0x09;
    internal const byte CornerEventValue = 0x00;

    private const int DefaultReportLength = 9;
    // Minimum usable capability reply: the 0E F0 header plus three bitmap bytes.
    // A 3-byte echo (0E F0 00) carries no bitmap at all, and a reply shorter than this
    // cannot express the edge/corner gesture IDs the panel gates on. Treating either as
    // a stored empty bitmap would hide every gesture toggle, while unknown capabilities
    // must keep defaulting to all supported.
    private const int MinimumCapabilityReportLength = 5;
    private const ushort VendorUsagePage = 0xFF00;
    private const ushort VendorUsage = 0x0001;

    private const string HonorHwidKeyPath = @"SOFTWARE\HONOR\HWID";
    private const string GoodixForcePadMarker = "GoodixForcePad";

    /// <summary>Fallback VID/PID whitelist when <c>HKLM\SOFTWARE\HONOR\HWID</c> has no GoodixForcePad entry.</summary>
    internal static readonly (ushort Vendor, ushort Product)[] SupportedDevices =
    [
        (0x27C6, 0x0F9A),
        (0x35CC, 0x0104),
        // 2026 HONOR touchpad generation (e.g. WIN H7 / NWB2-G, ACPI\BLTP785): COL04 vendor
        // collection with 33-byte reports and report ID 0x0E. The edge gesture subcommands
        // 0x07-0x0A match the older layout; press sensitivity and haptics are only exposed
        // for the 9-byte force-pad layout.
        (0x347D, 0x7853)
    ];

    /// <summary>
    /// True for the 9-byte force-pad layout that carries press sensitivity (0x01) and
    /// haptic strength (0x02). The newer 33-byte generation has the same report ID and
    /// edge gesture commands but not those two subcommands.
    /// </summary>
    internal static bool SupportsForcePadFeel
        => FindDevice() is { } device && IsForcePadReportLength(device.OutputReportLength);

    internal static bool IsForcePadReportLength(int outputReportLength)
        => outputReportLength is > 0 and <= DefaultReportLength;

    internal static bool UsesSetOutputReport(int outputReportLength)
        => outputReportLength > DefaultReportLength;

    // Enumerating HID devices opens a handle to every device in the system and
    // costs tens of milliseconds, yet the touchpad is queried on every tray menu
    // opening and on every setting write. The found device is cached until the
    // next WM_DEVICECHANGE or the first failed write.
    private static readonly Lock CacheGate = new();
    private static HidDeviceInfo? _cachedDevice;
    private static bool _cacheValid;
    private static (ushort Vendor, ushort Product)[]? _cachedCandidates;
    private static (ushort Vendor, ushort Product)[]? _cachedRegistryDevices;
    private static byte[]? _capabilityReport;
    private static long _capabilityGeneration;

    /// <summary>
    /// Raised when a <c>0E F0</c> bitmap is stored or cleared (HID device change): an
    /// already open control panel has to re-gate its gesture switches. It can fire on the
    /// HID reader thread or on the thread invalidating the cache, so handlers must not
    /// touch UI controls directly and must marshal to the UI thread.
    /// </summary>
    internal static event Action? CapabilitiesChanged;
    // Enumerating every HID device costs tens of milliseconds, and a persistent
    // failure would repeat it on every tray menu opening: failed attempts wait a
    // little before trying again.
    private const int EnumerationRetryDelayMilliseconds = 5_000;
    private static long _nextEnumeration;

    /// <summary>
    /// Extracts unique <c>(Vendor, Product)</c> pairs from <c>HKLM\SOFTWARE\HONOR\HWID</c> entries
    /// whose value name contains <c>GoodixForcePad</c>. Each semicolon-delimited segment is parsed
    /// independently so a VID from one token can never pair with a PID from another.
    /// </summary>
    internal static (ushort Vendor, ushort Product)[] ParseHardwareIds(
        IEnumerable<(string Name, string Value)> entries)
    {
        var result = new List<(ushort Vendor, ushort Product)>();
        var seen = new HashSet<(ushort Vendor, ushort Product)>();

        foreach (var (name, value) in entries)
        {
            if (string.IsNullOrWhiteSpace(name)
                || !name.Contains(GoodixForcePadMarker, StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrWhiteSpace(value))
                continue;

            foreach (var segment in value.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var vidMatch = Regex.Match(segment, @"VID_([0-9A-Fa-f]{4})", RegexOptions.IgnoreCase);
                var pidMatch = Regex.Match(segment, @"PID_([0-9A-Fa-f]{4})", RegexOptions.IgnoreCase);
                if (!vidMatch.Success || !pidMatch.Success)
                    continue;

                if (!ushort.TryParse(vidMatch.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var vendor)
                    || !ushort.TryParse(pidMatch.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var product))
                    continue;

                if (vendor == 0 || product == 0)
                    continue;

                if (seen.Add((vendor, product)))
                    result.Add((vendor, product));
            }
        }

        return [.. result];
    }

    internal static (ushort Vendor, ushort Product)[] GetCandidateDevices()
    {
        lock (CacheGate)
        {
            if (_cachedCandidates is not null)
                return _cachedCandidates;

            var registryDevices = ReadRegistryForcePadDevices();
            _cachedRegistryDevices = registryDevices;
            _cachedCandidates = MergeCandidates(registryDevices, SupportedDevices);
            return _cachedCandidates;
        }
    }

    internal static (ushort Vendor, ushort Product)[] MergeCandidates(
        IEnumerable<(ushort Vendor, ushort Product)> primary,
        IEnumerable<(ushort Vendor, ushort Product)> fallback)
    {
        var merged = new List<(ushort Vendor, ushort Product)>();
        var seen = new HashSet<(ushort Vendor, ushort Product)>();
        foreach (var pair in primary.Concat(fallback))
        {
            if (seen.Add(pair))
                merged.Add(pair);
        }

        return [.. merged];
    }

    /// <summary>Sanitized discovery summary for the self-test report (VID/PID tokens only).</summary>
    internal static string DescribeDiscovery()
    {
        var candidates = GetCandidateDevices();
        (ushort Vendor, ushort Product)[] registryDevices;
        lock (CacheGate)
            registryDevices = _cachedRegistryDevices ?? [];

        var matched = FindDevice();
        var source = matched is null
            ? "none"
            : registryDevices.Contains((matched.VendorId, matched.ProductId)) ? "HWID" : "whitelist";
        var hwidText = registryDevices.Length > 0
            ? string.Join(", ", registryDevices.Select(pair => $"VID_{pair.Vendor:X4}&PID_{pair.Product:X4}"))
            : "absent";
        var capsText = DescribeCapabilities();
        return matched is not null
            ? $"source={source}, hwid=[{hwidText}], candidates={candidates.Length}, caps=[{capsText}]"
            : $"source=none, hwid=[{hwidText}], candidates={candidates.Length}";
    }

    /// <summary>
    /// Decodes a single gesture bit from a <c>0E F0</c> capability report using
    /// <c>ULOpermpl::IsSupportCurrentGesture</c>: <c>maxBits = (len * 8) - 16</c>,
    /// bit <c>(id % 8)</c> of byte <c>(id / 8) + 2</c>.
    /// </summary>
    internal static bool IsGestureIdSupported(ReadOnlySpan<byte> report, int gestureId)
    {
        if (gestureId < 0 || report.Length < 3 || report[0] != ReportId || report[1] != GestureSupportQueryCommand)
            return false;

        var maxBits = (report.Length * 8) - 16;
        if (gestureId >= maxBits)
            return false;

        var byteIndex = (gestureId / 8) + 2;
        return byteIndex < report.Length && (report[byteIndex] & (1 << (gestureId % 8))) != 0;
    }

    internal static bool IsEdgeGestureSupported(ReadOnlySpan<byte> report, TouchpadEdgeGesture gesture)
        => gesture switch
        {
            TouchpadEdgeGesture.Brightness => IsGestureIdSupported(report, 3) || IsGestureIdSupported(report, 4),
            TouchpadEdgeGesture.Volume => IsGestureIdSupported(report, 5) || IsGestureIdSupported(report, 6),
            TouchpadEdgeGesture.ControlCenter => IsGestureIdSupported(report, 18),
            TouchpadEdgeGesture.WindowCorners => IsGestureIdSupported(report, 15) || IsGestureIdSupported(report, 16),
            _ => true
        };

    internal static int[] DecodeSupportedGestureIds(ReadOnlySpan<byte> report)
    {
        if (report.Length < 3 || report[0] != ReportId || report[1] != GestureSupportQueryCommand)
            return [];

        var result = new List<int>(KnownGestureIds.Length);
        foreach (var id in KnownGestureIds)
        {
            if (IsGestureIdSupported(report, id))
                result.Add(id);
        }

        return [.. result];
    }

    /// <summary>
    /// True when the report is a plausible <c>0E F0</c> capability bitmap: it has at
    /// least three bitmap bytes and at least one supported bit set. A bare echo of the
    /// query or an all-zero reply is treated as "unknown" instead of "nothing supported".
    /// </summary>
    internal static bool IsPlausibleCapabilityReport(ReadOnlySpan<byte> report)
    {
        if (report.Length < MinimumCapabilityReportLength
            || report[0] != ReportId
            || report[1] != GestureSupportQueryCommand)
            return false;

        foreach (var value in report[2..])
        {
            if (value != 0)
                return true;
        }

        return false;
    }

    internal static bool TryStoreCapabilities(ReadOnlySpan<byte> report)
        => TryStoreCapabilities(report, CapabilityGeneration);

    internal static bool TryStoreCapabilities(ReadOnlySpan<byte> report, long generation)
    {
        if (!IsPlausibleCapabilityReport(report))
            return false;

        lock (CacheGate)
        {
            if (generation != _capabilityGeneration)
                return false;
            _capabilityReport = report.ToArray();
        }

        RaiseCapabilitiesChanged();
        return true;
    }

    private static void RaiseCapabilitiesChanged()
    {
        try
        {
            CapabilitiesChanged?.Invoke();
        }
        catch (Exception exception)
        {
            // A listener must never take the reader down with it.
            AppLog.Error("Touchpad capability listener failed", exception);
        }
    }

    /// <summary>
    /// The capability generation a reader captures when it starts. Replies read under an
    /// older generation are rejected after the cache is invalidated or the readers restart,
    /// so a completing old read cannot overwrite a newer bitmap.
    /// </summary>
    internal static long CapabilityGeneration
    {
        get
        {
            lock (CacheGate)
                return _capabilityGeneration;
        }
    }

    /// <summary>Advances the generation so replies from the previous reader are ignored.</summary>
    internal static void AdvanceCapabilityGeneration()
    {
        lock (CacheGate)
            _capabilityGeneration++;
    }

    /// <summary>
    /// Returns whether the firmware supports <paramref name="gesture"/>. Defaults to <c>true</c>
    /// until a <c>0E F0</c> bitmap reply arrives so older firmware without query support is unchanged.
    /// </summary>
    internal static bool IsGestureSupported(TouchpadEdgeGesture gesture)
    {
        lock (CacheGate)
            return _capabilityReport is null || IsEdgeGestureSupported(_capabilityReport, gesture);
    }

    internal static int[]? GetSupportedGestureIds()
    {
        lock (CacheGate)
            return _capabilityReport is null ? null : DecodeSupportedGestureIds(_capabilityReport);
    }

    internal static string DescribeCapabilities()
        => GetSupportedGestureIds() is { } ids
            ? ids.Length > 0 ? string.Join(",", ids) : "none"
            : "unknown";

    /// <summary>Sends <c>0E F0 00</c> best-effort; caller must already hold an active COL07 read.</summary>
    internal static void TryQueryCapabilities()
    {
        try
        {
            Send(GestureSupportQueryCommand, 0x00);
        }
        catch (Exception exception)
        {
            AppLog.Info($"Could not query touchpad gesture capabilities (0xF0): {exception.Message}");
        }
    }

    private static (ushort Vendor, ushort Product)[] ReadRegistryForcePadDevices()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(HonorHwidKeyPath);
            if (key is null)
                return [];

            var entries = new List<(string Name, string Value)>();
            foreach (var name in key.GetValueNames())
            {
                if (key.GetValue(name) is string value)
                    entries.Add((name, value));
            }

            return ParseHardwareIds(entries);
        }
        catch (Exception exception)
        {
            AppLog.Info($"Could not inspect {HonorHwidKeyPath}: {exception.Message}");
            return [];
        }
    }

    internal static bool IsSupported() => FindDevice() is not null;

    /// <summary>
    /// Resets the device path, the HWID candidates and the gesture capabilities: called when a
    /// HID device changes.
    /// </summary>
    internal static void InvalidateCache()
    {
        bool hadCapabilities;
        lock (CacheGate)
        {
            hadCapabilities = _capabilityReport is not null;
            _capabilityGeneration++;
            InvalidateDevicePath();
            _cachedCandidates = null;
            _cachedRegistryDevices = null;
            _capabilityReport = null;
        }

        if (hadCapabilities)
            RaiseCapabilitiesChanged();
    }

    /// <summary>
    /// Drops only the path of the touchpad that was found earlier: for a write that failed
    /// and is repeated with a fresh enumeration. The HWID candidates and the gesture
    /// capabilities stay. The reader asks the firmware for the capability bitmap once per
    /// run, so a bitmap dropped here would be missing until the device changed, and every
    /// gesture would be shown as supported in the meantime. A device that really was
    /// reconnected is a HID change and goes through <see cref="InvalidateCache"/> anyway.
    /// </summary>
    internal static void InvalidateDevicePath()
    {
        lock (CacheGate)
        {
            _cachedDevice = null;
            _cacheValid = false;
            _nextEnumeration = 0;
        }
    }

    /// <summary>
    /// Writes a subcommand to the firmware. Throws an exception if the device
    /// is not found or the report could not be written.
    /// </summary>
    private static readonly Lock SendLock = new();

    internal static void Send(byte command, byte value)
    {
        // CCL-05: serialize panel writes and wake/reconnect Reapply calls across the HID wire.
        lock (SendLock)
        {
            // The first attempt uses the cached path; if the device was reconnected
            // in the meantime, the path is dead - the cached path is dropped and the
            // attempt is repeated with a fresh enumeration.
            for (var attempt = 0; ; attempt++)
            {
                var device = FindDevice()
                    ?? throw new InvalidOperationException(L.T(
                        "Совместимый тачпад Honor не найден.",
                        "No compatible Honor touchpad was found.",
                        "未找到兼容的荣耀触控板。"));

                if (TrySend(device, command, value, out var error))
                    return;

                InvalidateDevicePath();
                if (attempt > 0)
                    throw error;
            }
        }
    }

    private static bool TrySend(HidDeviceInfo device, byte command, byte value, out Win32Exception error)
    {
        using var handle = Open(device.Path);
        if (handle.IsInvalid)
        {
            error = new Win32Exception(Marshal.GetLastWin32Error(), L.T(
                "Не удалось открыть тачпад для записи.",
                "Could not open the touchpad for writing.",
                "无法打开触控板以写入设置。"));
            return false;
        }

        // The buffer length must match the device's OutputReportByteLength,
        // otherwise the HID stack rejects the write with ERROR_INVALID_PARAMETER.
        var length = device.OutputReportLength > 0 ? device.OutputReportLength : DefaultReportLength;
        var report = new byte[length];
        report[0] = ReportId;
        report[1] = command;
        report[2] = value;

        // The 33-byte 2026 generation rejects WriteFile with ERROR_INVALID_PARAMETER for
        // the same buffer that HidD_SetOutputReport accepts (verified on VID_347D:7853).
        // The 9-byte force pad keeps the original WriteFile path.
        if (UsesSetOutputReport(device.OutputReportLength))
        {
            if (!NativeMethods.HidD_SetOutputReport(handle, report, report.Length))
            {
                error = new Win32Exception(Marshal.GetLastWin32Error(), L.T(
                    "Не удалось записать настройку в тачпад.",
                    "Could not write the setting to the touchpad.",
                    "设置未能写入触控板。"));
                return false;
            }

            error = null!;
            return true;
        }

        if (!NativeMethods.WriteFile(handle, report, (uint)report.Length, out var written, IntPtr.Zero))
        {
            error = new Win32Exception(Marshal.GetLastWin32Error(), L.T(
                "Не удалось записать настройку в тачпад.",
                "Could not write the setting to the touchpad.",
                "设置未能写入触控板。"));
            return false;
        }

        if (written != report.Length)
        {
            // HWT-F06: WriteFile returned true, so last-error is stale; report the exact byte count.
            error = new Win32Exception(29 /* ERROR_WRITE_FAULT */, L.T(
                $"Не удалось полностью записать настройку в тачпад ({written}/{report.Length} байт).",
                $"Short write to the touchpad ({written}/{report.Length} bytes).",
                $"写入触控板不完整（{written}/{report.Length} 字节）。"));
            return false;
        }

        error = null!;
        return true;
    }

    private static SafeFileHandle Open(string path) => NativeMethods.CreateFile(
        path, NativeMethods.GenericRead | NativeMethods.GenericWrite,
        NativeMethods.FileShareRead | NativeMethods.FileShareWrite,
        IntPtr.Zero, NativeMethods.OpenExisting, 0, IntPtr.Zero);

    private static HidDeviceInfo? FindDevice()
    {
        lock (CacheGate)
        {
            if (_cacheValid)
                return _cachedDevice;

            // An enumeration failure is not the same answer as "there is no touchpad":
            // caching it as absent would hide every touchpad setting until the device
            // happens to be reconnected, and the failure itself produces no device
            // notification that could invalidate the cache. Retry after a short pause so
            // that a persistent failure does not open a handle to every HID device on
            // each tray menu opening.
            var now = Environment.TickCount64;
            if (now < _nextEnumeration)
                return null;

            try
            {
                var found = FindDeviceCore();
                _cachedDevice = found;
                if (found is not null)
                    _cacheValid = true;
                else
                    _nextEnumeration = now + EnumerationRetryDelayMilliseconds;
                return found;
            }
            catch (Exception exception)
            {
                AppLog.Error("Failed to enumerate HID devices for the Honor touchpad", exception);
                _nextEnumeration = now + EnumerationRetryDelayMilliseconds;
                return null;
            }
        }
    }

    internal static bool IsControlDevice(HidDeviceInfo device, (ushort Vendor, ushort Product)[] candidates)
        => candidates.Contains((device.VendorId, device.ProductId))
            && device.UsagePage == VendorUsagePage
            && device.Usage == VendorUsage
            && device.OutputReportLength >= 3;

    // Sharing a VID/PID with a Precision Touchpad collection is a diagnostic hint only.
    // Never feed this list into FindDeviceCore or send vendor reports to test candidates.
    internal static string[] DescribeReadOnlyCandidates(IReadOnlyList<HidDeviceInfo> devices,
        (ushort Vendor, ushort Product)[] allowed)
    {
        var pads = devices.Where(d => d.UsagePage == 0x0D && d.Usage == 0x05 && d.VendorId != 0)
            .Select(d => (d.VendorId, d.ProductId)).ToHashSet();
        var known = devices.Where(d => IsControlDevice(d, allowed))
            .Select(d => (d.VendorId, d.ProductId)).ToHashSet();
        return devices.Where(d => !known.Contains((d.VendorId, d.ProductId))
                && ((d.VendorId == 0x27C6 && d.ProductId == 0x01E0)
                    || (pads.Contains((d.VendorId, d.ProductId)) && d.UsagePage == VendorUsagePage
                        && d.Usage == VendorUsage && d.OutputReportLength >= 3)))
            .OrderByDescending(d => d.UsagePage == VendorUsagePage && d.Usage == VendorUsage)
            .Select(d => $"VID_{d.VendorId:X4}&PID_{d.ProductId:X4} "
                + $"(UP=0x{d.UsagePage:X4}/U=0x{d.Usage:X4}, In={d.InputReportLength}/Out={d.OutputReportLength}, "
                + $"touchpadPeer={pads.Contains((d.VendorId, d.ProductId))})")
            .Distinct().Take(8).ToArray();
    }

    private static HidDeviceInfo? FindDeviceCore()
    {
        var candidates = GetCandidateDevices();
        return HidDevice.Enumerate().FirstOrDefault(device => IsControlDevice(device, candidates));
    }
}
