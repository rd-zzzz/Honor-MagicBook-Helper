using Microsoft.Win32.SafeHandles;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace HonorMagicBookHelper;

internal static partial class NativeMethods
{
    internal const uint MfString = 0x00000000;
    internal const uint MfSeparator = 0x00000800;
    internal const uint MfPopup = 0x00000010;
    internal const uint MfEnabled = 0x00000000;
    internal const uint MfGrayed = 0x00000001;
    internal const uint MfDisabled = 0x00000002;
    internal const uint MfChecked = 0x00000008;
    internal const uint TpmReturnCmd = 0x0100;
    internal const uint TpmLeftAlign = 0x0000;
    internal const uint TpmTopAlign = 0x0000;
    internal const uint TpmRightButton = 0x0002;
    internal const uint TtsAlwaysTip = 0x01;
    internal const uint TtsNoPrefix = 0x02;
    internal const uint TtfTrack = 0x0020;
    internal const uint TtfAbsolute = 0x0080;
    internal const uint TtfTransparent = 0x0100;
    internal const uint TtfIdIsHwnd = 0x0001;
    internal const uint TtmAddToolW = 0x0400 + 50;
    internal const uint TtmDelToolW = 0x0400 + 51;
    internal const uint TtmSetMaxTipWidth = 0x0400 + 24;
    internal const uint TtmTrackActivate = 0x0400 + 17;
    internal const uint TtmTrackPosition = 0x0400 + 18;
    internal const uint TtmUpdateTipTextW = 0x0400 + 57;
    internal const uint WsPopup = 0x80000000;
    internal const uint WsExTopmost = 0x00000008;
    internal const int CwUseDefault = unchecked((int)0x80000000);
    internal const uint SwpNoSize = 0x0001;
    internal const uint SwpNoMove = 0x0002;
    internal const uint SwpNoZOrder = 0x0004;
    internal const uint SwpNoActivate = 0x0010;
    internal const uint SwpFrameChanged = 0x0020;
    internal static readonly IntPtr HwndTopmost = new(-1);
    internal static readonly IntPtr HwndNoTopmost = new(-2);

    internal const uint DigcfPresent = 0x00000002;
    internal const uint DigcfAllClasses = 0x00000004;
    internal const uint DigcfDeviceInterface = 0x00000010;
    internal const uint GenericRead = 0x80000000;
    internal const uint GenericWrite = 0x40000000;
    internal const uint FileShareRead = 0x00000001;
    internal const uint FileShareWrite = 0x00000002;
    internal const uint OpenExisting = 3;
    internal const uint FileFlagOverlapped = 0x40000000;
    internal const int HidpStatusSuccess = 0x00110000;

    internal const int WmPowerBroadcast = 0x0218;
    internal const int PbtPowerSettingChange = 0x8013;
    internal const uint DeviceNotifyWindowHandle = 0x00000000;
    internal static readonly Guid GuidConsoleDisplayState = new("6fe69556-704a-47a0-8f24-c28d936fda47");

    internal const int WmDeviceChange = 0x0219;
    internal const int DbtDeviceArrival = 0x8000;
    internal const int DbtDeviceRemoveComplete = 0x8004;
    internal const int DbtDevTypDeviceInterface = 5;
    // DEV_BROADCAST_DEVICEINTERFACE_W: dbcc_size(4) + dbcc_devicetype(4) + dbcc_reserved(4) + dbcc_classguid(16).
    internal const int DevBroadcastNameOffset = 28;


    [StructLayout(LayoutKind.Sequential)]
    internal struct PowerBroadcastSetting
    {
        internal Guid PowerSetting;
        internal uint DataLength;
        internal byte Data;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial IntPtr RegisterPowerSettingNotification(IntPtr recipient, in Guid powerSettingGuid, uint flags);

    [StructLayout(LayoutKind.Sequential)]
    internal struct DevBroadcastDeviceInterface
    {
        internal int Size;
        internal int DeviceType;
        internal int Reserved;
        internal Guid ClassGuid;
    }

    [LibraryImport("user32.dll", EntryPoint = "RegisterDeviceNotificationW", SetLastError = true)]
    internal static partial IntPtr RegisterDeviceNotification(IntPtr recipient, IntPtr notificationFilter, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool UnregisterDeviceNotification(IntPtr handle);

    // Subscribes the window to WM_DEVICECHANGE for the HID device class.
    internal static IntPtr RegisterHidDeviceNotification(IntPtr windowHandle)
    {
        HidD_GetHidGuid(out var hidGuid);
        return RegisterDeviceInterfaceNotification(windowHandle, hidGuid);
    }

    // Subscribes the window to WM_DEVICECHANGE for camera interfaces (magnetic camera attach/detach).
    internal static IntPtr RegisterCameraDeviceNotification(IntPtr windowHandle)
        => RegisterDeviceInterfaceNotification(windowHandle, new Guid(MagneticCameraPolicy.VideoCameraInterfaceGuid));

    private static IntPtr RegisterDeviceInterfaceNotification(IntPtr windowHandle, Guid classGuid)
    {
        var filter = new DevBroadcastDeviceInterface
        {
            Size = Marshal.SizeOf<DevBroadcastDeviceInterface>(),
            DeviceType = DbtDevTypDeviceInterface,
            ClassGuid = classGuid
        };
        var buffer = Marshal.AllocHGlobal(filter.Size);
        try
        {
            Marshal.StructureToPtr(filter, buffer, false);
            return RegisterDeviceNotification(windowHandle, buffer, DeviceNotifyWindowHandle);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool UnregisterPowerSettingNotification(IntPtr handle);

    [StructLayout(LayoutKind.Sequential)]
    internal struct ToolInfo
    {
        internal uint Size;
        internal uint Flags;
        internal IntPtr Window;
        internal IntPtr Id;
        internal Rect Rect;
        internal IntPtr Instance;
        internal IntPtr Text;
        internal IntPtr Param;
        internal IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect { internal int Left; internal int Top; internal int Right; internal int Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SpDeviceInterfaceData
    {
        internal uint Size;
        internal Guid InterfaceClassGuid;
        internal uint Flags;
        internal IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct HiddAttributes
    {
        internal int Size;
        internal ushort VendorId;
        internal ushort ProductId;
        internal ushort VersionNumber;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct HidpCaps
    {
        internal ushort Usage;
        internal ushort UsagePage;
        internal ushort InputReportByteLength;
        internal ushort OutputReportByteLength;
        internal ushort FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] internal ushort[] Reserved;
        internal ushort NumberLinkCollectionNodes;
        internal ushort NumberInputButtonCaps;
        internal ushort NumberInputValueCaps;
        internal ushort NumberInputDataIndices;
        internal ushort NumberOutputButtonCaps;
        internal ushort NumberOutputValueCaps;
        internal ushort NumberOutputDataIndices;
        internal ushort NumberFeatureButtonCaps;
        internal ushort NumberFeatureValueCaps;
        internal ushort NumberFeatureDataIndices;
    }

    [LibraryImport("user32.dll")]
    internal static partial int GetSystemMetrics(int index);

    [LibraryImport("user32.dll", EntryPoint = "PrivateExtractIconsW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint PrivateExtractIcons(
        string fileName,
        int iconIndex,
        int cxIcon,
        int cyIcon,
        out IntPtr icon,
        out uint iconId,
        uint count,
        uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DestroyIcon(IntPtr icon);

    [LibraryImport("user32.dll")]
    internal static partial IntPtr CreatePopupMenu();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DestroyMenu(IntPtr menu);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool AppendMenuW(IntPtr menu, uint flags, IntPtr idNewItem, string? newItem);

    internal const uint AsfwAny = unchecked((uint)-1);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetForegroundWindow(IntPtr hWnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool AllowSetForegroundWindow(uint processId);

    [LibraryImport("user32.dll")]
    internal static partial int TrackPopupMenuEx(
        IntPtr menu, uint flags, int x, int y, IntPtr window, IntPtr tpmParams);

    [LibraryImport("user32.dll")]
    internal static partial int GetMenuItemCount(IntPtr menu);

    [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial IntPtr CreateWindowEx(
        uint dwExStyle, string lpClassName, string? lpWindowName, uint dwStyle,
        int x, int y, int nWidth, int nHeight,
        IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);

    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")]
    internal static partial IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, ref ToolInfo lParam);

    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")]
    internal static partial IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DestroyWindow(IntPtr hWnd);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetWindowPos(
        IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int width, int height, uint flags);

    [LibraryImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool HidD_GetAttributes(SafeFileHandle device, ref HiddAttributes attributes);

    [LibraryImport("hid.dll")]
    internal static partial void HidD_GetHidGuid(out Guid guid);

    [LibraryImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool HidD_GetPreparsedData(SafeFileHandle device, out IntPtr data);

    [LibraryImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool HidD_FreePreparsedData(IntPtr data);

    // Used by the 33-byte 2026 touchpad generation: WriteFile rejects its report with
    // ERROR_INVALID_PARAMETER while HidD_SetOutputReport accepts the same 33-byte buffer.
    [LibraryImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool HidD_SetOutputReport(SafeFileHandle device, [In] byte[] report, int reportLength);

    [DllImport("hid.dll")]
    internal static extern int HidP_GetCaps(IntPtr data, out HidpCaps caps);

    [LibraryImport("setupapi.dll", SetLastError = true)]
    internal static partial IntPtr SetupDiGetClassDevsW(
        ref Guid classGuid, IntPtr enumerator, IntPtr parent, uint flags);

    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetClassDevsW", SetLastError = true)]
    internal static partial IntPtr SetupDiGetAllPresentDevices(
        IntPtr classGuid, IntPtr enumerator, IntPtr parent, uint flags);

    [LibraryImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetupDiEnumDeviceInterfaces(
        IntPtr deviceInfoSet, IntPtr deviceInfoData, ref Guid interfaceClassGuid,
        uint memberIndex, ref SpDeviceInterfaceData deviceInterfaceData);

    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceInterfaceDetailW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetupDiGetDeviceInterfaceDetailSize(
        IntPtr deviceInfoSet, ref SpDeviceInterfaceData deviceInterfaceData,
        IntPtr detailData, uint detailDataSize, out uint requiredSize, IntPtr deviceInfoData);

    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceInterfaceDetailW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetupDiGetDeviceInterfaceDetail(
        IntPtr deviceInfoSet, ref SpDeviceInterfaceData deviceInterfaceData,
        IntPtr detailData, uint detailDataSize, out uint requiredSize, IntPtr deviceInfoData);

    [LibraryImport("setupapi.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    // --- Touchscreen ---
    //
    // The switch mirrors Device Manager: SetupAPI enumerates the
    // HID devices, cfgmgr32 disables and enables the node it found. Both
    // operations change the system state and require administrator rights,
    // so they are called only from the privileged instance.

    internal static readonly Guid GuidDevClassHid = new("745a17a0-74d3-11d0-b6fe-00a0c90f57da");

    internal const uint SpdrpHardwareId = 0x00000001;
    internal const uint DnHasProblem = 0x00000400;
    internal const uint CmProbDisabled = 22;
    internal const uint CmProbFailedInstall = 28;
    internal const uint CmLocateDevNodeNormal = 0;
    /// <summary>
    /// CM_DISABLE_PERSIST (Windows 10+): writes CONFIGFLAG_DISABLED to ConfigFlags so the
    /// disabled state survives a reboot. Without it, flags = 0 disables only for the current session.
    /// </summary>
    internal const uint CmDisablePersist = 0x00000008;
    internal const uint DevPropTypeString = 18;

    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct DevPropKey(Guid fmtId, uint pid)
    {
        internal readonly Guid FmtId = fmtId;
        internal readonly uint Pid = pid;
    }

    internal static readonly DevPropKey DevPKeyName = new(new Guid("b725f130-47ef-101a-a5f1-02608c9eebac"), 10);
    internal static readonly DevPropKey DevPKeyDeviceDesc = new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 2);
    internal static readonly DevPropKey DevPKeyDeviceClass = new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 9);
    internal static readonly DevPropKey DevPKeyDeviceDriverVersion = new(new Guid("a8b865dd-2e3d-4094-ad97-e593a70c75d6"), 3);
    internal static readonly DevPropKey DevPKeyDeviceDriverDesc = new(new Guid("a8b865dd-2e3d-4094-ad97-e593a70c75d6"), 4);
    internal static readonly DevPropKey DevPKeyDeviceDriverProvider = new(new Guid("a8b865dd-2e3d-4094-ad97-e593a70c75d6"), 9);

    /// <summary>MAX_DEVICE_ID_LEN from cfgmgr32.h: buffer for the node's string device ID.</summary>
    internal const int MaxDeviceIdLength = 200;

    /// <summary>
    /// cfgmgr32.h flags for CM_Reenumerate_DevNode. Combining synchronous + retry
    /// installation matches the existing enable path so child HID collections return.
    /// </summary>
    internal const uint CmReenumerateSynchronous = 1;
    internal const uint CmReenumerateRetryInstallation = 2;

    [StructLayout(LayoutKind.Sequential)]
    internal struct SpDevInfoData
    {
        internal uint Size;
        internal Guid ClassGuid;
        internal uint DevInst;
        internal IntPtr Reserved;
    }

    [LibraryImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetupDiEnumDeviceInfo(
        IntPtr deviceInfoSet, uint memberIndex, ref SpDevInfoData deviceInfoData);

    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceRegistryPropertyW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetupDiGetDeviceRegistryProperty(
        IntPtr deviceInfoSet, ref SpDevInfoData deviceInfoData, uint property,
        out uint propertyRegDataType, IntPtr propertyBuffer, uint propertyBufferSize, out uint requiredSize);

    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceInstanceIdW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetupDiGetDeviceInstanceId(
        IntPtr deviceInfoSet, ref SpDevInfoData deviceInfoData, IntPtr deviceInstanceId,
        uint deviceInstanceIdSize, out uint requiredSize);

    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetDevicePropertyW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetupDiGetDeviceProperty(
        IntPtr deviceInfoSet, ref SpDevInfoData deviceInfoData, in DevPropKey propertyKey,
        out uint propertyType, IntPtr propertyBuffer, uint propertyBufferSize,
        out uint requiredSize, uint flags);

    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Locate_DevNodeW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint CM_Locate_DevNode(out uint deviceInstance, string deviceId, uint flags);

    [LibraryImport("cfgmgr32.dll")]
    internal static partial uint CM_Get_DevNode_Status(
        out uint status, out uint problemNumber, uint deviceInstance, uint flags);

    [LibraryImport("cfgmgr32.dll")]
    internal static partial uint CM_Disable_DevNode(uint deviceInstance, uint flags);

    [LibraryImport("cfgmgr32.dll")]
    internal static partial uint CM_Enable_DevNode(uint deviceInstance, uint flags);

    [LibraryImport("cfgmgr32.dll")]
    internal static partial uint CM_Get_Parent(out uint parent, uint deviceInstance, uint flags);

    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_IDW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint CM_Get_Device_ID(uint deviceInstance, IntPtr buffer, uint bufferLength, uint flags);

    [LibraryImport("cfgmgr32.dll")]
    internal static partial uint CM_Reenumerate_DevNode(uint deviceInstance, uint flags);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial SafeFileHandle CreateFile(
        string fileName, uint desiredAccess, uint shareMode, IntPtr securityAttributes,
        uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool WriteFile(
        SafeFileHandle file, [In] byte[] buffer, uint bytesToWrite,
        out uint bytesWritten, IntPtr overlapped);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DeviceIoControl(
        SafeFileHandle device, uint ioControlCode,
        [In] byte[]? inBuffer, uint inBufferSize,
        [Out] byte[]? outBuffer, uint outBufferSize,
        out uint bytesReturned, IntPtr overlapped);

    // Battery device interface class (same GUID as GUID_DEVCLASS_BATTERY) and IOCTLs
    // from batclass.h, used to read design/full-charge capacity and cycle count directly
    // without elevation.
    internal static readonly Guid GuidDeviceBattery = new("72631e54-78a4-11d0-bcf7-00aa00b7b32a");
    internal const uint IoctlBatteryQueryTag = 0x00294040;
    internal const uint IoctlBatteryQueryInformation = 0x00294044;
    internal const uint IoctlBatteryQueryStatus = 0x0029404C;
    internal const uint BatteryCapacityRelative = 0x40000000;
    internal const int BatteryInformationLevel = 0;

    // --- Display ---
    //
    // DEVMODEW and DISPLAY_DEVICEW contain fixed-length strings, so DllImport
    // is needed for them: the LibraryImport generator does not
    // support such structures. CharSet.Unicode together with ExactSpelling selects the W
    // variant of the function without guessing the suffix from the method name.

    internal const uint CdsUpdateRegistry = 0x00000001;
    internal const uint CdsTest = 0x00000002;
    internal const int EnumCurrentSettings = -1;
    internal const int EnumRegistrySettings = -2;
    internal const int DispChangeSuccessful = 0;
    internal const int DisplayDeviceAttachedToDesktop = 0x00000001;
    internal const uint DmDisplayFlags = 0x00200000;
    internal const uint DmDisplayFrequency = 0x00400000;
    internal const uint DmInterlaced = 0x00000002;
    internal const int QunsBusy = 2;
    internal const int QunsRunningD3dFullScreen = 3;
    internal const int QunsPresentationMode = 4;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct DisplayDevice
    {
        internal int Size;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        internal string DeviceName;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        internal string DeviceString;

        internal int StateFlags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        internal string DeviceId;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        internal string DeviceKey;
    }

    /// <summary>
    /// DEVMODEW: 220 bytes, of which 64 are the device name and 64 the form name.
    /// The dmOrientation/dmPosition union fields take 16 bytes in both
    /// variants, so for a display they are described as coordinates and orientation.
    /// </summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        internal string DeviceName;

        internal ushort SpecVersion;
        internal ushort DriverVersion;
        internal ushort Size;
        internal ushort DriverExtra;
        internal uint Fields;
        internal int PositionX;
        internal int PositionY;
        internal uint DisplayOrientation;
        internal uint DisplayFixedOutput;
        internal short Color;
        internal short Duplex;
        internal short YResolution;
        internal short TTOption;
        internal short Collate;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        internal string FormName;

        internal ushort LogPixels;
        internal uint BitsPerPel;
        internal uint PelsWidth;
        internal uint PelsHeight;
        internal uint DisplayFlags;
        internal uint DisplayFrequency;
        internal uint IcmMethod;
        internal uint IcmIntent;
        internal uint MediaType;
        internal uint DitherType;
        internal uint Reserved1;
        internal uint Reserved2;
        internal uint PanningWidth;
        internal uint PanningHeight;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool EnumDisplayDevicesW(
        string? device, uint deviceNumber, ref DisplayDevice displayDevice, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool EnumDisplaySettingsW(
        string? deviceName, int modeNumber, ref DevMode devMode);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    internal static extern int ChangeDisplaySettingsExW(
        string? deviceName, ref DevMode devMode, IntPtr window, uint flags, IntPtr parameter);

    /// <summary>
    /// Shell state: QUNS_RUNNING_D3D_FULL_SCREEN and QUNS_PRESENTATION_MODE
    /// mean a full-screen application from which a mode change would tear a frame.
    /// </summary>
    [DllImport("shell32.dll")]
    internal static extern int SHQueryUserNotificationState(out int state);

    // --- Foreground window ---
    //
    // The window behind the touchpad corner press. The touchpad firmware only reports
    // the press, so the minimize/close operation is performed here, with the same
    // window checks that HONOR PC Manager's MagicTouchPadPlugin uses.

    internal const int GwlStyle = -16;
    internal const uint WsChild = 0x40000000;
    internal const uint WsMinimizeBox = 0x00020000;
    internal const uint GwOwner = 4;
    internal const uint WmClose = 0x0010;
    internal const uint WmSysCommand = 0x0112;
    internal const int ScMinimize = 0xF020;
    internal const int ScClose = 0xF060;
    internal const ushort VkControl = 0x11;
    internal const ushort VkW = 0x57;
    internal const ushort VkLShift = 0xA0;
    internal const ushort VkRShift = 0xA1;
    internal const ushort VkLControl = 0xA2;
    internal const ushort VkRControl = 0xA3;
    internal const ushort VkLMenu = 0xA4;
    internal const ushort VkRMenu = 0xA5;
    internal const ushort VkLWin = 0x5B;
    internal const ushort VkRWin = 0x5C;

    [LibraryImport("user32.dll")]
    internal static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll")]
    internal static partial uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [LibraryImport("user32.dll")]
    internal static partial IntPtr GetWindow(IntPtr window, uint command);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    internal static partial IntPtr GetWindowLongPtr(IntPtr window, int index);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsWindowVisible(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsIconic(IntPtr window);

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    // --- Low-level keyboard hook & input synthesis (WinKeyLock) ---

    internal const int WhKeyboardLl = 13;
    internal const int WmKeyDown = 0x0100;
    internal const int WmKeyUp = 0x0101;
    internal const int WmSysKeyDown = 0x0104;
    internal const int WmSysKeyUp = 0x0105;
    internal const uint LlkfInjected = 0x10;
    internal const uint InputKeyboard = 1;
    internal const uint KeyEventFKeyUp = 0x0002;
    internal const uint EventSystemDesktopSwitch = 0x0020;
    internal const uint WinEventOutOfContext = 0x0000;

    internal delegate IntPtr LowLevelKeyboardProc(int code, IntPtr wParam, IntPtr lParam);
    internal delegate void WinEventProc(
        IntPtr winEventHook, uint eventType, IntPtr window, int objectId, int childId, uint eventThread, uint eventTime);

    [StructLayout(LayoutKind.Sequential)]
    internal struct KbdLlHookStruct
    {
        internal uint VkCode;
        internal uint ScanCode;
        internal uint Flags;
        internal uint Time;
        internal UIntPtr DwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MouseInput
    {
        internal int Dx;
        internal int Dy;
        internal uint MouseData;
        internal uint DwFlags;
        internal uint Time;
        internal UIntPtr DwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct KeybdInput
    {
        internal ushort WVk;
        internal ushort WScan;
        internal uint DwFlags;
        internal uint Time;
        internal UIntPtr DwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct HardwareInput
    {
        internal uint UMsg;
        internal ushort WParamL;
        internal ushort WParamH;
    }

    [StructLayout(LayoutKind.Explicit)]
    internal struct InputUnion
    {
        [FieldOffset(0)] internal MouseInput Mi;
        [FieldOffset(0)] internal KeybdInput Ki;
        [FieldOffset(0)] internal HardwareInput Hi;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Input
    {
        internal uint Type;
        internal InputUnion Union;
    }

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern IntPtr SetWindowsHookExW(int idHook, LowLevelKeyboardProc lpfn, IntPtr module, uint threadId);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    internal static extern IntPtr SetWinEventHook(
        uint eventMin, uint eventMax, IntPtr moduleWinEventProc, WinEventProc winEventProc,
        uint processId, uint threadId, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool UnhookWinEvent(IntPtr winEventHook);

    [LibraryImport("user32.dll")]
    internal static partial IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);

    [LibraryImport("user32.dll")]
    internal static partial short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern uint SendInput(uint inputsCount, Input[] inputs, int structSize);

    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial IntPtr GetModuleHandle(string? moduleName);

    [LibraryImport("kernel32.dll")]
    internal static partial IntPtr GetCurrentProcess();

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetProcessWorkingSetSizeEx(
        IntPtr process,
        IntPtr minimumWorkingSetSize,
        IntPtr maximumWorkingSetSize,
        uint flags);

    internal static string GetDevicePath(IntPtr set, ref SpDeviceInterfaceData data)
    {
        var headerSize = IntPtr.Size == 8 ? 8 : 6;
        if (!SetupDiGetDeviceInterfaceDetailSize(set, ref data, IntPtr.Zero, 0, out var size, IntPtr.Zero))
        {
            var error = Marshal.GetLastWin32Error();
            if (error != 122) // ERROR_INSUFFICIENT_BUFFER
                throw new Win32Exception(error);
        }

        if (size < headerSize)
            throw new Win32Exception(122);

        var buffer = Marshal.AllocHGlobal(checked((int)size));
        try
        {
            Marshal.WriteInt32(buffer, headerSize);
            if (!SetupDiGetDeviceInterfaceDetail(set, ref data, buffer, size, out _, IntPtr.Zero))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            return Marshal.PtrToStringUni(buffer + 4)!;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }
}
