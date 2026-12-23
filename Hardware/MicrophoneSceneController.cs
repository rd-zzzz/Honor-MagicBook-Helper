using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace HonorMagicBookHelper;

/// <summary>The three pickup modes of PC Manager's microphone page.</summary>
internal enum MicrophoneScene
{
    /// <summary>Picks up the cone in front of the laptop and removes the rest.</summary>
    Single = 2,

    /// <summary>360 degrees with the same noise reduction.</summary>
    Group = 3,

    /// <summary>Noise reduction off: everything around the laptop is picked up.</summary>
    Ambient = 19
}

/// <summary>
/// Switches microphone pickup zones through Realtek's built-in <c>RtkAudioUniversalService</c>
/// COM server (<c>RtkAudUServiceCOMObject</c>), the same call chain HONOR PC Manager uses.
///
/// Writing only the <c>FxProperties</c> scene value directly leaves 11 companion APO state
/// entries stale and causes Ambient mode to capture digital silence. Letting the Realtek
/// service execute command <c>0x10000223</c> updates the APO state blocks atomically, works
/// from a standard non-elevated user process without UAC, and takes effect immediately on
/// active capture streams.
///
/// Because the command codes are Realtek private IDs, <see cref="IsAvailable"/> gates strictly
/// on CLSID registration, COM activation, <c>AllowAccess</c>, capability probe
/// (<c>0x10000220</c>), and a valid scene readback (<c>0x10000222</c>). Unsupported models hide
/// the UI rather than falling back to direct property-store writes.
/// </summary>
internal static class MicrophoneSceneController
{
    private const string ServiceClsidText = "{615AC66B-72C3-4DEB-8F22-19B372142787}";
    private static readonly Guid ServiceClsid = new(ServiceClsidText);
    private static readonly Guid ServiceIid = new("5FF6484C-1BC1-49E6-B61F-A207D656CBDC");

    private const uint ClsCtxLocalServer = 4;
    private const int AccessCode = 0x9C6BE2;

    private const uint CmdQuerySupport = 0x10000220;
    private const uint CmdGetScene = 0x10000222;
    private const uint CmdSetScene = 0x10000223;
    private const uint CmdPostGroup = 0x10000229;
    private const uint CmdPostOther = 0x1000022B;

    private const string SceneValueName = "{16b04f29-43a8-4bf5-81e8-3a2c52be0913},0";

    private static readonly Lock Gate = new();
    private static bool _cachedAvailable;
    private static long _lastFalseProbeTick;
    private static int _cachedScene = -1;
    private const long FalseProbeCooldownMilliseconds = 5_000;

    internal static MicrophoneScene? CachedScene
    {
        get
        {
            var raw = Volatile.Read(ref _cachedScene);
            return raw >= 0 && Enum.IsDefined((MicrophoneScene)raw) ? (MicrophoneScene)raw : null;
        }
    }

    internal static string Name(MicrophoneScene scene) => scene switch
    {
        MicrophoneScene.Single => L.T("Один человек", "Single person", "单人场景"),
        MicrophoneScene.Group => L.T("Группа", "Group", "多人场景"),
        _ => L.T("Окружение", "Surroundings", "周围环境音")
    };

    internal static bool IsAvailable
    {
        get
        {
            lock (Gate)
            {
                if (_cachedAvailable)
                    return true;
                if (_lastFalseProbeTick != 0
                    && Environment.TickCount64 - _lastFalseProbeTick < FalseProbeCooldownMilliseconds)
                    return false;

                var supported = ProbeSupport();
                if (supported)
                {
                    _cachedAvailable = true;
                    _lastFalseProbeTick = 0;
                }
                else
                {
                    _lastFalseProbeTick = Environment.TickCount64;
                }
                return supported;
            }
        }
    }

    /// <summary>The mode the Realtek service currently reports for the internal capture endpoint.</summary>
    internal static MicrophoneScene? Read()
    {
        try
        {
            using var client = ServiceClient.Open();
            if (client is null)
                return null;

            foreach (var endpointId in CandidateEndpointIds())
            {
                if (client.TryGetScene(endpointId, out var scene))
                {
                    Volatile.Write(ref _cachedScene, (int)scene);
                    return scene;
                }
            }

            return null;
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not read the microphone scene", exception);
            return null;
        }
    }

    /// <summary>Writes the mode through the Realtek service and verifies via readback.</summary>
    internal static bool Write(MicrophoneScene scene)
    {
        try
        {
            using var client = ServiceClient.Open();
            if (client is null)
                return false;

            foreach (var endpointId in CandidateEndpointIds())
            {
                if (!client.SupportsMicAlgorithm(endpointId))
                    continue;

                if (!client.TrySetScene(endpointId, scene))
                    continue;

                // Verify the real state from the service before reporting success.
                if (!client.TryGetScene(endpointId, out var readback) || readback != scene)
                {
                    AppLog.Error($"Microphone scene readback mismatch: expected {scene}, got {readback}");
                    return false;
                }

                // Follow-up command issued by PC Manager after switching; failure is non-fatal.
                Volatile.Write(ref _cachedScene, (int)scene);
                client.SendPostSwitchBestEffort(endpointId, scene);
                return true;
            }

            return false;
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not set the microphone scene to {scene}", exception);
            return false;
        }
    }

    private static bool ProbeSupport()
    {
        try
        {
            using var clsidKey = Registry.LocalMachine.OpenSubKey($@"SOFTWARE\Classes\CLSID\{ServiceClsidText}");
            if (clsidKey is null)
                return false;

            var endpoints = CandidateEndpointIds();
            if (endpoints.Count == 0)
                return false;

            using var client = ServiceClient.Open();
            if (client is null)
                return false;

            foreach (var endpointId in endpoints)
            {
                if (client.SupportsMicAlgorithm(endpointId) && client.TryGetScene(endpointId, out _))
                    return true;
            }

            return false;
        }
        catch (Exception exception)
        {
            AppLog.Error("Microphone scene capability probe failed", exception);
            return false;
        }
    }

    /// <summary>
    /// Active capture endpoints whose <c>FxProperties</c> already carry the Realtek scene
    /// property. Passing this exact endpoint ID to the Realtek service prevents an external
    /// USB or Bluetooth default microphone from hijacking calls meant for the built-in array.
    /// </summary>
    private static List<string> CandidateEndpointIds()
    {
        var ids = new List<string>();
        foreach (var (deviceId, registryId) in ActiveCaptureEndpoints())
        {
            using var fx = Registry.LocalMachine.OpenSubKey(
                $@"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Capture\{registryId}\FxProperties");
            if (fx is null)
                continue;

            var matched = false;
            foreach (var name in fx.GetSubKeyNames())
            {
                if (!Guid.TryParse(name, out _))
                    continue;

                foreach (var scope in new[] { "User", "Default", "Volatile" })
                {
                    using var key = fx.OpenSubKey($@"{name}\{scope}");
                    if (key?.GetValue(SceneValueName) is not int)
                        continue;

                    ids.Add(deviceId);
                    matched = true;
                    break;
                }

                if (matched)
                    break;
            }
        }

        return ids;
    }

    /// <summary>Active capture endpoints with both full Core Audio id and registry key id.</summary>
    private static List<(string DeviceId, string RegistryId)> ActiveCaptureEndpoints()
    {
        var ids = new List<(string DeviceId, string RegistryId)>();
        var enumerator = CoreAudio.CreateEnumerator();
        try
        {
            if (enumerator.EnumAudioEndpoints(CoreAudio.DataFlowCapture, 1, out var list) != 0 ||
                list == IntPtr.Zero)
                return ids;

            Collection? collection = null;
            try
            {
                collection = (Collection)Marshal.GetObjectForIUnknown(list);
                collection.GetCount(out var count);
                for (var index = 0; index < count; index++)
                {
                    collection.Item(index, out var device);
                    if (device is null)
                        continue;

                    try
                    {
                        if (device.GetId(out var id) != 0 || string.IsNullOrEmpty(id))
                            continue;

                        var start = id.LastIndexOf('{');
                        ids.Add((id, start >= 0 ? id[start..] : id));
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(device);
                    }
                }
            }
            finally
            {
                if (collection is not null)
                    Marshal.ReleaseComObject(collection);
                Marshal.Release(list);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(enumerator);
        }

        return ids;
    }

    private sealed class ServiceClient : IDisposable
    {
        private IRtkAudUServiceCOMObject? _service;

        private ServiceClient(IRtkAudUServiceCOMObject service) => _service = service;

        internal static ServiceClient? Open()
        {
            var clsid = ServiceClsid;
            var iid = ServiceIid;
            var hr = CoCreateInstance(ref clsid, IntPtr.Zero, ClsCtxLocalServer, ref iid, out var instance);
            if (hr != 0 || instance is not IRtkAudUServiceCOMObject service)
            {
                if (instance is not null && Marshal.IsComObject(instance))
                    Marshal.ReleaseComObject(instance);
                return null;
            }

            // Invalid/denied calls on this COM server can return S_FALSE (0x1), so require hr == 0.
            var accessHr = service.AllowAccess(AccessCode);
            if (accessHr != 0)
            {
                Marshal.ReleaseComObject(service);
                return null;
            }

            return new ServiceClient(service);
        }

        internal bool SupportsMicAlgorithm(string endpointId)
        {
            if (_service is null)
                return false;

            var hr = _service.ServiceCommandIntWithIndex(endpointId, CmdQuerySupport, 0, 0, out var supported);
            return hr == 0 && supported != 0;
        }

        internal bool TryGetScene(string endpointId, out MicrophoneScene scene)
        {
            scene = default;
            if (_service is null)
                return false;

            var hr = _service.ServiceCommandIntWithIndex(endpointId, CmdGetScene, 0, 0, out var raw);
            if (hr != 0 || raw is not (2 or 3 or 19))
                return false;

            scene = (MicrophoneScene)raw;
            return true;
        }

        internal bool TrySetScene(string endpointId, MicrophoneScene scene)
        {
            if (_service is null)
                return false;

            var hr = _service.ServiceCommandIntWithIndex(endpointId, CmdSetScene, 0, (int)scene, out _);
            return hr == 0;
        }

        internal void SendPostSwitchBestEffort(string endpointId, MicrophoneScene scene)
        {
            if (_service is null)
                return;

            try
            {
                var command = scene == MicrophoneScene.Group ? CmdPostGroup : CmdPostOther;
                _ = _service.ServiceCommandIntWithIndex(endpointId, command, 1, 0, out _);
            }
            catch (Exception exception)
            {
                AppLog.Info($"Realtek post-switch command skipped: {exception.Message}");
            }
        }

        public void Dispose()
        {
            if (_service is not null)
            {
                Marshal.ReleaseComObject(_service);
                _service = null;
            }
        }
    }

    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(
        ref Guid clsid,
        IntPtr outer,
        uint context,
        ref Guid iid,
        [MarshalAs(UnmanagedType.IUnknown)] out object? instance);

    [ComImport, Guid("5FF6484C-1BC1-49E6-B61F-A207D656CBDC"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IRtkAudUServiceCOMObject
    {
        [PreserveSig] int AllowAccess(int accessCode);

        [PreserveSig] int ServiceCommandWithIndex(
            [MarshalAs(UnmanagedType.LPWStr)] string path,
            uint command,
            int index,
            IntPtr inBuffer,
            uint inBufferSize,
            IntPtr outBuffer,
            uint outBufferSize,
            out uint bytesReturned);

        [PreserveSig] int ServiceCommandIntWithIndex(
            [MarshalAs(UnmanagedType.LPWStr)] string path,
            uint command,
            int index,
            int inValue,
            out int outValue);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface Collection
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int Item(int index, out CoreAudio.IMMDevice? device);
    }
}
