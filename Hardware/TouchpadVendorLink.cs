using System.ComponentModel;
using System.Runtime.InteropServices;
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

    /// <summary>VID/PID of the Honor touchpads that the vendor protocol works with.</summary>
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
    // Enumerating every HID device costs tens of milliseconds, and a persistent
    // failure would repeat it on every tray menu opening: failed attempts wait a
    // little before trying again.
    private const int EnumerationRetryDelayMilliseconds = 5_000;
    private static long _nextEnumeration;

    internal static bool IsSupported() => FindDevice() is not null;

    /// <summary>Resets the device cache: called when a HID device is connected/disconnected.</summary>
    internal static void InvalidateCache()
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
        => HidDevice.Enumerate().FirstOrDefault(device =>
            SupportedDevices.Contains((device.VendorId, device.ProductId))
            && device.UsagePage == VendorUsagePage
            && device.Usage == VendorUsage
            && device.OutputReportLength >= 3);
}
