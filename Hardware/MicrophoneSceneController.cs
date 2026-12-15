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
/// The pickup mode lives in the effects property store of the capture endpoint - the store the
/// APO itself opens, not the device property store that <c>IMMDevice::OpenPropertyStore</c>
/// returns. Those are two different places: writing the device store changes nothing the APO
/// reads, which is exactly what the first attempt did.
///
/// The effects store is reached by activating <c>IAudioSystemEffectsPropertyStore</c> on the
/// endpoint with a store-context GUID as the activation parameter. Each APO has its own
/// context; the one to use is the context whose subkey already holds our property, so the GUID
/// is discovered from the registry instead of being hard-coded.
///
/// No administrator rights are needed: the user store of an endpoint accepts writes from a
/// normal process.
/// </summary>
internal static class MicrophoneSceneController
{
    private static readonly Guid EffectsStoreId = new("302AE7F9-D7E0-43E4-971B-1F8293613D2A");
    private static readonly Guid SceneSet = new("16b04f29-43a8-4bf5-81e8-3a2c52be0913");
    private const string SceneValueName = "{16b04f29-43a8-4bf5-81e8-3a2c52be0913},0";
    private const short VariantClsid = 72;
    private const ushort VariantUInt32 = 19;
    private const int StorageReadOnly = 0;
    private const int StorageReadWrite = 2;
    private const int ContextAll = 23;

    private readonly record struct StoreTarget(string DeviceId, Guid Context);

    private enum StoreScope
    {
        User,
        Volatile,
        Default
    }

    internal static string Name(MicrophoneScene scene) => scene switch
    {
        MicrophoneScene.Single => L.T("Один человек", "Single person", "单人场景"),
        MicrophoneScene.Group => L.T("Группа", "Group", "多人场景"),
        _ => L.T("Окружение", "Surroundings", "周围环境音")
    };

    // Temporarily disabled after hardware verification against HONOR PC Manager:
    // PC Manager switches microphone pickup modes through Realtek's private RtkAudioService COM
    // interface, which rewrites 17 additional APO state blobs alongside {16b04f29-...},0. Writing
    // only the scene value caused the Ambient mode to capture digital silence on real hardware.
    // Keep the UI/menu hidden until a safe, model-independent trigger is verified.
    internal static bool IsAvailable => false;

    /// <summary>The mode the endpoint currently reports, or null when no store holds it.</summary>
    internal static MicrophoneScene? Read()
    {
        try
        {
            foreach (var target in Targets())
            {
                using var endpoint = Endpoint.Open(target.DeviceId);
                if (endpoint is null)
                    continue;

                // User wins over Volatile and Default so a saved setting matches after reboot
                // and after a write where the volatile store is unavailable, while a clean
                // machine that has never written User still falls back to the driver's Default.
                foreach (var scope in new[] { StoreScope.User, StoreScope.Volatile, StoreScope.Default })
                {
                    using var store = endpoint.OpenStore(target.Context, StorageReadOnly, scope);
                    if (store?.Read() is { } value && value is 2 or 3 or 19)
                        return (MicrophoneScene)value;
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

    /// <summary>Writes the mode and reads it back through the same store.</summary>
    internal static bool Write(MicrophoneScene scene)
    {
        try
        {
            foreach (var target in Targets())
            {
                using var endpoint = Endpoint.Open(target.DeviceId);
                if (endpoint is null)
                    continue;

                using var store = endpoint.OpenStore(target.Context, StorageReadWrite, StoreScope.User);
                if (store is null || !store.Write((uint)scene))
                    continue;

                // A running APO looks at the volatile copy first. If the driver refuses it the
                // value is still stored and applies the next time the endpoint is opened.
                using var volatileStore = endpoint.OpenStore(target.Context, StorageReadWrite, StoreScope.Volatile);
                if (volatileStore is null || !volatileStore.Write((uint)scene))
                    AppLog.Info($"Volatile microphone effect store was not updated for {scene}");

                return store.Read() == (uint)scene;
            }

            return false;
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not set the microphone scene to {scene}", exception);
            return false;
        }
    }

    /// <summary>
    /// Pairs each active capture endpoint with the <c>FxProperties</c> store-context GUID that
    /// already holds our property. Binding the context to its owning endpoint keeps an external
    /// Bluetooth or USB default microphone from hijacking writes meant for the internal array.
    /// </summary>
    private static List<StoreTarget> Targets()
    {
        var targets = new List<StoreTarget>();
        foreach (var (deviceId, registryId) in ActiveCaptureEndpoints())
        {
            using var fx = Registry.LocalMachine.OpenSubKey(
                $@"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Capture\{registryId}\FxProperties");
            if (fx is null)
                continue;

            foreach (var name in fx.GetSubKeyNames())
            {
                if (!Guid.TryParse(name, out var context))
                    continue;

                var candidate = new StoreTarget(deviceId, context);
                if (targets.Contains(candidate))
                    continue;

                foreach (var scope in new[] { "User", "Default", "Volatile" })
                {
                    using var key = fx.OpenSubKey($@"{name}\{scope}");
                    if (key?.GetValue(SceneValueName) is not int)
                        continue;

                    targets.Add(candidate);
                    break;
                }
            }
        }

        return targets;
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

    /// <summary>A specific capture endpoint, kept alive for the length of one read or write.</summary>
    private sealed class Endpoint : IDisposable
    {
        private readonly CoreAudio.IMMDevice _device;

        private Endpoint(CoreAudio.IMMDevice device) => _device = device;

        internal static Endpoint? Open(string deviceId)
        {
            var enumerator = CoreAudio.CreateEnumerator();
            CoreAudio.IMMDevice? device = null;
            try
            {
                var result = enumerator.GetDevice(deviceId, out device);
                if (result != 0 || device is null)
                    return null;

                var endpoint = new Endpoint(device);
                device = null;
                return endpoint;
            }
            finally
            {
                if (device is not null)
                    Marshal.ReleaseComObject(device);
                Marshal.ReleaseComObject(enumerator);
            }
        }

        internal StoreHandle? OpenStore(Guid context, int access, StoreScope scope)
        {
            var contextBytes = context.ToByteArray();
            var clsid = Marshal.AllocHGlobal(contextBytes.Length);
            var variant = Marshal.AllocHGlobal(24);
            object? instance = null;
            try
            {
                Marshal.Copy(contextBytes, 0, clsid, contextBytes.Length);
                for (var index = 0; index < 24; index++)
                    Marshal.WriteByte(variant, index, 0);
                Marshal.WriteInt16(variant, 0, VariantClsid);
                Marshal.WriteIntPtr(variant, 8, clsid);

                var iid = EffectsStoreId;
                if (_device.Activate(ref iid, ContextAll, variant, out instance) != 0 ||
                    instance is null)
                    return null;

                var effects = (Effects)instance;
                var opened = scope switch
                {
                    StoreScope.Default => effects.OpenDefaultPropertyStore(access, out var defaultStore) == 0 ? defaultStore : null,
                    StoreScope.Volatile => effects.OpenVolatilePropertyStore(access, out var volatileStore) == 0 ? volatileStore : null,
                    _ => effects.OpenUserPropertyStore(access, out var userStore) == 0 ? userStore : null
                };
                if (opened is null)
                    return null;

                instance = null;
                return new StoreHandle(opened, effects);
            }
            catch (Exception exception)
            {
                AppLog.Error($"Could not open the audio effect store {context}", exception);
                return null;
            }
            finally
            {
                if (instance is not null)
                    Marshal.ReleaseComObject(instance);
                Marshal.FreeHGlobal(variant);
                Marshal.FreeHGlobal(clsid);
            }
        }

        public void Dispose() => Marshal.ReleaseComObject(_device);
    }

    /// <summary>One property store plus the effects store it came from, released together.</summary>
    private sealed class StoreHandle : IDisposable
    {
        private readonly Store _store;
        private readonly Effects _effects;

        internal StoreHandle(Store store, Effects effects)
        {
            _store = store;
            _effects = effects;
        }

        internal uint? Read()
        {
            var key = new PropertyKey { Format = SceneSet, Id = 0 };
            if (_store.GetValue(ref key, out var value) != 0)
                return null;

            try
            {
                return value.VariantType == VariantUInt32 ? value.UInt32 : null;
            }
            finally
            {
                _ = PropVariantClear(ref value);
            }
        }

        internal bool Write(uint scene)
        {
            var key = new PropertyKey { Format = SceneSet, Id = 0 };
            var value = new PropVariant { VariantType = VariantUInt32, UInt32 = scene };
            return _store.SetValue(ref key, ref value) == 0 && _store.Commit() == 0;
        }

        public void Dispose()
        {
            Marshal.ReleaseComObject(_store);
            Marshal.ReleaseComObject(_effects);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey
    {
        public Guid Format;
        public uint Id;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropVariant
    {
        [FieldOffset(0)] public ushort VariantType;
        [FieldOffset(8)] public uint UInt32;
    }

    [ComImport, Guid("302AE7F9-D7E0-43E4-971B-1F8293613D2A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface Effects
    {
        [PreserveSig] int OpenDefaultPropertyStore(int access, out Store? store);
        [PreserveSig] int OpenUserPropertyStore(int access, out Store? store);
        [PreserveSig] int OpenVolatilePropertyStore(int access, out Store? store);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface Store
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
        [PreserveSig] int SetValue(ref PropertyKey key, ref PropVariant value);
        [PreserveSig] int Commit();
    }

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant value);

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface Collection
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int Item(int index, out CoreAudio.IMMDevice? device);
    }
}
