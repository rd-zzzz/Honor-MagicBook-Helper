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
/// report is a separate event. 0x01 is inferred from the PC Manager property IDs
/// (0x2400002 -&gt; 0x01, 0x2400003 -&gt; 0x02, ... 0x240000A -&gt; 0x09); it still needs a
/// live-device confirmation. PC Manager mirrors the state in
/// HKCU\SOFTWARE\PCManager\TouchPadSetting, but the registry there is only storage:
/// this report is what actually applies the setting.
/// </summary>
internal static class TouchpadVendorLink
{
    internal const byte ReportId = 0x0E;
    internal const byte PressureSensitivityCommand = 0x01;
    internal const byte HapticsCommand = 0x02;
    /// <summary>Arrives in an incoming report when swiping along the edge; the value is the direction.</summary>
    internal const byte GestureEventCommand = 0x03;
    internal const byte EdgeBrightnessCommand = 0x07;
    internal const byte EdgeVolumeCommand = 0x08;
    internal const byte EdgeControlCenterCommand = 0x09;
    internal const byte WindowCornerCommand = 0x0A;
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
    private const ushort VendorUsagePage = 0xFF00;
    private const ushort VendorUsage = 0x0001;

    private const string HonorHwidKeyPath = @"SOFTWARE\HONOR\HWID";
    private const string GoodixForcePadMarker = "GoodixForcePad";

    /// <summary>Fallback VID/PID whitelist when <c>HKLM\SOFTWARE\HONOR\HWID</c> has no GoodixForcePad entry.</summary>
    internal static readonly (ushort Vendor, ushort Product)[] SupportedDevices =
    [
        (0x27C6, 0x0F9A),
        (0x35CC, 0x0104)
    ];

    // Enumerating HID devices opens a handle to every device in the system and
    // costs tens of milliseconds, yet the touchpad is queried on every tray menu
    // opening and on every setting write. The found device is cached until the
    // next WM_DEVICECHANGE or the first failed write.
    private static readonly Lock CacheGate = new();
    private static HidDeviceInfo? _cachedDevice;
    private static bool _cacheValid;
    private static (ushort Vendor, ushort Product)[]? _cachedCandidates;
    private static (ushort Vendor, ushort Product)[]? _cachedRegistryDevices;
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
        return matched is not null
            ? $"source={source}, hwid=[{hwidText}], candidates={candidates.Length}"
            : $"source=none, hwid=[{hwidText}], candidates={candidates.Length}";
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

    /// <summary>Resets the device and HWID candidate caches: called when a HID device changes.</summary>
    internal static void InvalidateCache()
    {
        lock (CacheGate)
        {
            _cachedDevice = null;
            _cacheValid = false;
            _cachedCandidates = null;
            _cachedRegistryDevices = null;
            _nextEnumeration = 0;
        }
    }

    /// <summary>
    /// Writes a subcommand to the firmware. Throws an exception if the device
    /// is not found or the report could not be written.
    /// </summary>
    internal static void Send(byte command, byte value)
    {
        // The first attempt uses the cached path; if the device was reconnected
        // in the meantime, the path is dead - the cache is reset and the attempt
        // is repeated with a fresh enumeration.
        for (var attempt = 0; ; attempt++)
        {
            var device = FindDevice()
                ?? throw new InvalidOperationException(L.T(
                    "Совместимый тачпад Honor не найден.",
                    "No compatible Honor touchpad was found.",
                    "未找到兼容的荣耀触控板。"));

            if (TrySend(device, command, value, out var error))
                return;

            InvalidateCache();
            if (attempt > 0)
                throw error;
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

        if (!NativeMethods.WriteFile(handle, report, (uint)report.Length, out var written, IntPtr.Zero)
            || written != report.Length)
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

    private static SafeFileHandle Open(string path) => NativeMethods.CreateFile(
        path, NativeMethods.GenericWrite,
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
                _cachedDevice = FindDeviceCore();
                _cacheValid = true;
                return _cachedDevice;
            }
            catch (Exception exception)
            {
                AppLog.Error("Failed to enumerate HID devices for the Honor touchpad", exception);
                _nextEnumeration = now + EnumerationRetryDelayMilliseconds;
                return null;
            }
        }
    }

    private static HidDeviceInfo? FindDeviceCore()
    {
        var candidates = GetCandidateDevices();
        return HidDevice.Enumerate().FirstOrDefault(device =>
            candidates.Contains((device.VendorId, device.ProductId))
            && device.UsagePage == VendorUsagePage
            && device.Usage == VendorUsage
            && device.OutputReportLength >= 3);
    }
}
