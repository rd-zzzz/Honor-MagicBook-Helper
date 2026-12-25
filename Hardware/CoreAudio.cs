using System.Runtime.InteropServices;

namespace HonorMagicBookHelper;

/// <summary>
/// Minimal Core Audio interop: the default capture endpoint
/// and its shared "muted" flag.
///
/// The F7 key on Honor mutes not the application mixer but the input itself, so
/// the endpoint's IAudioEndpointVolume is used here, not the session regulator:
/// every program sees such a mute and the Windows sound settings show it.
///
/// The interface methods are declared with PreserveSig and in vtable order;
/// the tail the application does not need is omitted - this does not affect the layout.
/// </summary>
internal static class CoreAudio
{
    internal const int DataFlowCapture = 1;
    internal const int DeviceStateActive = 1;
    // eConsole - the very "default device" that the sound settings display.
    internal const int RoleConsole = 0;
    internal const int RoleMultimedia = 1;
    internal const int ClsCtxInprocServer = 1;

    internal const int StgmRead = 0;
    internal const int StgmReadWrite = 2;

    internal const int ErrorAccessDenied = unchecked((int)0x80070005);
    internal const int ErrorNotFound = unchecked((int)0x80070490);

    private static readonly Guid DeviceEnumeratorClass = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    internal static Guid AudioEndpointVolumeId = new("5CDF2C82-841E-4546-9722-0CF74078229A");

    // Offset of the bMuted field in AUDIO_VOLUME_NOTIFICATION_DATA:
    // the GUID guidEventContext (16 bytes), then the BOOL bMuted.
    internal const int MutedOffset = 16;

    internal static IMMDeviceEnumerator CreateEnumerator()
    {
        var type = Type.GetTypeFromCLSID(DeviceEnumeratorClass)
            ?? throw new InvalidOperationException("Core Audio device enumerator is unavailable.");
        return (IMMDeviceEnumerator)(Activator.CreateInstance(type)
            ?? throw new InvalidOperationException("Could not create the Core Audio device enumerator."));
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice? device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice? device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr client);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr client);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDevice
    {
        [PreserveSig] int Activate(
            ref Guid interfaceId, int classContext, IntPtr activationParams,
            [MarshalAs(UnmanagedType.IUnknown)] out object? instance);
        [PreserveSig] int OpenPropertyStore(int access, out IntPtr store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string? id);
        [PreserveSig] int GetState(out int state);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IAudioEndpointVolumeCallback callback);
        [PreserveSig] int UnregisterControlChangeNotify(IAudioEndpointVolumeCallback callback);
        [PreserveSig] int GetChannelCount(out int count);
        [PreserveSig] int SetMasterVolumeLevel(float level, IntPtr eventContext);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, IntPtr eventContext);
        [PreserveSig] int GetMasterVolumeLevel(out float level);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(int channel, float level, IntPtr eventContext);
        [PreserveSig] int SetChannelVolumeLevelScalar(int channel, float level, IntPtr eventContext);
        [PreserveSig] int GetChannelVolumeLevel(int channel, out float level);
        [PreserveSig] int GetChannelVolumeLevelScalar(int channel, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, IntPtr eventContext);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    [ComImport, Guid("657804FA-D6AD-4496-8A60-352752AF4F89"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioEndpointVolumeCallback
    {
        [PreserveSig] int OnNotify(IntPtr notificationData);
    }

    // Device notifications: without them, a change of the default microphone
    // did not reach the indicator until the user pressed F7.
    [ComImport, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMNotificationClient
    {
        [PreserveSig] int OnDeviceStateChanged(
            [MarshalAs(UnmanagedType.LPWStr)] string deviceId, int newState);
        [PreserveSig] int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string deviceId);
        [PreserveSig] int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string deviceId);
        [PreserveSig] int OnDefaultDeviceChanged(
            int flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string? defaultDeviceId);
        [PreserveSig] int OnPropertyValueChanged(
            [MarshalAs(UnmanagedType.LPWStr)] string deviceId, PropertyKey key);
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PropertyKey
    {
        public Guid FormatId;
        public int PropertyId;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    internal struct PropVariant
    {
        internal const ushort VtEmpty = 0;
        internal const ushort VtUInt4 = 0x0013;
        internal const ushort VtLpWstr = 0x001F;

        [FieldOffset(0)] public ushort Vt;
        [FieldOffset(2)] public ushort Reserved1;
        [FieldOffset(4)] public ushort Reserved2;
        [FieldOffset(6)] public ushort Reserved3;
        [FieldOffset(8)] public uint UIntValue;
        [FieldOffset(8)] public int IntValue;
        [FieldOffset(8)] public IntPtr PointerValue;

        internal static PropVariant FromUInt32(uint value) => new()
        {
            Vt = VtUInt4,
            UIntValue = value
        };

        internal readonly bool TryGetUInt32(out uint value)
        {
            if (Vt == VtUInt4)
            {
                value = UIntValue;
                return true;
            }

            value = 0;
            return false;
        }

        internal readonly bool TryGetString(out string value)
        {
            if (Vt == VtLpWstr && PointerValue != IntPtr.Zero)
            {
                var text = Marshal.PtrToStringUni(PointerValue);
                if (!string.IsNullOrEmpty(text))
                {
                    value = text;
                    return true;
                }
            }

            value = string.Empty;
            return false;
        }
    }

    internal static PropertyKey KeyAudioEndpointFormFactor => new()
    {
        FormatId = new Guid("1da5d803-d492-4edd-8c23-e0c0ffee7f0e"),
        PropertyId = 0
    };

    internal static PropertyKey KeyAudioEndpointGuid => new()
    {
        FormatId = new Guid("1da5d803-d492-4edd-8c23-e0c0ffee7f0e"),
        PropertyId = 4
    };

    internal static PropertyKey KeyDeviceEnumeratorName => new()
    {
        FormatId = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"),
        PropertyId = 24
    };

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int Item(int index, out IMMDevice? device);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
        [PreserveSig] int SetValue(ref PropertyKey key, ref PropVariant value);
        [PreserveSig] int Commit();
    }

    [DllImport("ole32.dll")]
    internal static extern int PropVariantClear(ref PropVariant variant);
}
