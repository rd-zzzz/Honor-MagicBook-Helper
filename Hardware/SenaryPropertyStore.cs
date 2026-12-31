using System.Runtime.InteropServices;

namespace HonorMagicBookHelper;

internal enum MicrophoneWriteStatus
{
    Applied,
    NeedsElevation,
    Unsupported,
    Failed
}

/// <summary>
/// Switches microphone pickup zones through Senary/Conexant's native Core Audio
/// <c>IPropertyStore</c> keys (<c>{0664584f-180d-7e4a-5a33-58e820ef7d3e}</c>).
///
/// The probe requires both PID 11 (noise-reduction enable) and PID 30 (pickup mode) to be
/// present as <c>VT_UI4</c> on an active built-in capture endpoint (excluding 3.5 mm headset
/// mics identified by <c>PKEY({eae55ec0-b6b2-4066-afdc-9d1659cd0210}, 0) == 2</c>). When
/// writing, if a Senary-capable 3.5 mm headset mic is also active, Group mode is mapped to
/// Single on that endpoint to match HONOR PC Manager.
/// </summary>
internal static class SenaryPropertyStore
{
    internal static readonly Guid SenaryFormatId = new("0664584f-180d-7e4a-5a33-58e820ef7d3e");
    internal static readonly Guid EndpointTypeFormatId = new("eae55ec0-b6b2-4066-afdc-9d1659cd0210");

    internal const int PidEnableBase = 0;
    internal const int PidEnableStrength = 10;
    internal const int PidEnableState = 11;
    internal const int PidPickupMode = 30;
    internal const int PidEndpointType = 0;
    internal const uint EndpointTypeHeadset35mm = 2;

    internal static CoreAudio.PropertyKey KeyEnableBase => new() { FormatId = SenaryFormatId, PropertyId = PidEnableBase };
    internal static CoreAudio.PropertyKey KeyEnableStrength => new() { FormatId = SenaryFormatId, PropertyId = PidEnableStrength };
    internal static CoreAudio.PropertyKey KeyEnableState => new() { FormatId = SenaryFormatId, PropertyId = PidEnableState };
    internal static CoreAudio.PropertyKey KeyPickupMode => new() { FormatId = SenaryFormatId, PropertyId = PidPickupMode };
    internal static CoreAudio.PropertyKey KeyEndpointType => new() { FormatId = EndpointTypeFormatId, PropertyId = PidEndpointType };

    /// <summary>Decodes Senary PID 11 and PID 30 values into a pickup mode.</summary>
    internal static MicrophoneScene? DecodeScene(uint pid11, uint pid30)
    {
        if (pid11 == 0)
            return MicrophoneScene.Ambient;

        return pid30 switch
        {
            0 => MicrophoneScene.Group,
            1 => MicrophoneScene.Single,
            _ => null
        };
    }

    /// <summary>
    /// Maps the requested scene to the effective scene for the target endpoint.
    /// On a 3.5 mm headset microphone, Group degrades to Single to match HONOR PC Manager.
    /// </summary>
    internal static MicrophoneScene EffectiveScene(MicrophoneScene scene, bool isHeadset35mm)
        => isHeadset35mm && scene == MicrophoneScene.Group ? MicrophoneScene.Single : scene;

    /// <summary>
    /// PID 0 and PID 10 are optional companion enable keys; PC Manager checks that each exists
    /// before writing and ignores non-access-denied failures on them.
    /// </summary>
    internal static bool IsOptionalEnableKey(int propertyId) => propertyId is PidEnableBase or PidEnableStrength;

    /// <summary>
    /// Returns the ordered (PID, value) writes required to switch a Senary endpoint:
    /// enable group (PID 11, 0, 10) first, followed by pickup mode (PID 30).
    /// </summary>
    internal static IReadOnlyList<(int PropertyId, uint Value)> EncodeValues(MicrophoneScene scene, bool isHeadset35mm)
    {
        var effective = EffectiveScene(scene, isHeadset35mm);
        var enable = effective != MicrophoneScene.Ambient;
        return
        [
            (PidEnableState, enable ? 2u : 0u),
            (PidEnableBase, enable ? 1u : 0u),
            (PidEnableStrength, enable ? 25u : 0u),
            (PidPickupMode, effective == MicrophoneScene.Single ? 1u : 0u)
        ];
    }

    internal static (bool Supported, string Summary) ProbeDiagnostics()
    {
        try
        {
            var targets = EnumerateTargets();
            var primary = targets.Where(t => !t.IsHeadset35mm).ToList();
            if (primary.Count > 0)
                return (true, $"primary={primary.Count}, headset35={targets.Count - primary.Count}");

            if (targets.Count > 0)
                return (false, $"only 3.5mm headset matched (count={targets.Count})");

            return (false, "keys absent");
        }
        catch (Exception exception)
        {
            return (false, $"probe error ({exception.Message})");
        }
    }

    internal static bool IsSupported()
    {
        try
        {
            return EnumerateTargets().Any(t => !t.IsHeadset35mm);
        }
        catch (Exception exception)
        {
            AppLog.Error("Senary IPropertyStore capability probe failed", exception);
            return false;
        }
    }

    internal static MicrophoneScene? Read()
    {
        try
        {
            foreach (var target in EnumerateTargets())
            {
                if (target.IsHeadset35mm)
                    continue;

                if (TryReadScene(target.DeviceId, out var scene))
                    return scene;
            }

            return null;
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not read Senary IPropertyStore microphone scene", exception);
            return null;
        }
    }

    internal static MicrophoneWriteStatus Write(MicrophoneScene scene)
    {
        var writtenTargets = new List<(string DeviceId, bool IsHeadset35mm)>();
        string? activeDeviceId = null;
        try
        {
            var targets = EnumerateTargets();
            if (!targets.Any(t => !t.IsHeadset35mm))
                return MicrophoneWriteStatus.Unsupported;

            // Open all target property stores for read/write before mutating any of them so
            // an E_ACCESSDENIED on one endpoint does not leave endpoints out of sync.
            var enumerator = CoreAudio.CreateEnumerator();
            var opened = new List<(string DeviceId, bool IsHeadset35mm, CoreAudio.IMMDevice Device, CoreAudio.IPropertyStore Store, IntPtr StorePtr)>();
            try
            {
                foreach (var target in targets)
                {
                    if (enumerator.GetDevice(target.DeviceId, out var device) != 0 || device is null)
                        continue;

                    var hr = device.OpenPropertyStore(CoreAudio.StgmReadWrite, out var storePtr);
                    if (hr == CoreAudio.ErrorAccessDenied)
                    {
                        Marshal.ReleaseComObject(device);
                        return MicrophoneWriteStatus.NeedsElevation;
                    }

                    if (hr != 0 || storePtr == IntPtr.Zero)
                    {
                        Marshal.ReleaseComObject(device);
                        AppLog.Error($"Senary OpenPropertyStore(STGM_READWRITE) failed for {target.DeviceId}: 0x{hr:X8}");
                        return MicrophoneWriteStatus.Failed;
                    }

                    CoreAudio.IPropertyStore store;
                    try
                    {
                        store = (CoreAudio.IPropertyStore)Marshal.GetObjectForIUnknown(storePtr);
                    }
                    catch
                    {
                        Marshal.Release(storePtr);
                        Marshal.ReleaseComObject(device);
                        throw;
                    }

                    opened.Add((target.DeviceId, target.IsHeadset35mm, device, store, storePtr));
                }

                if (!opened.Any(item => !item.IsHeadset35mm))
                    return MicrophoneWriteStatus.Unsupported;

                using var rollback = new AudioWriteRollback();
                foreach (var entry in opened)
                {
                    activeDeviceId = entry.DeviceId;
                    foreach (var (pid, value) in EncodeValues(scene, entry.IsHeadset35mm))
                    {
                        var key = new CoreAudio.PropertyKey { FormatId = SenaryFormatId, PropertyId = pid };
                        var optional = IsOptionalEnableKey(pid);
                        if (optional)
                        {
                            var exists = TryReadPropertyExists(entry.Store, key, out var checkHr);
                            if (checkHr == CoreAudio.ErrorAccessDenied)
                            {
                                LogPartialCommit(scene, writtenTargets, entry.DeviceId);
                                return MicrophoneWriteStatus.NeedsElevation;
                            }
                            if (!exists)
                            {
                                AppLog.Info($"Senary optional PID {pid} absent on {entry.DeviceId}; skipped");
                                continue;
                            }
                        }

                        if (!TryReadUInt32(entry.Store, key, out var original))
                        {
                            AppLog.Error($"Missing original microphone property {pid} on {entry.DeviceId}");
                            return MicrophoneWriteStatus.Failed;
                        }
                        var variant = CoreAudio.PropVariant.FromUInt32(value);
                        var setHr = entry.Store.SetValue(ref key, ref variant);
                        if (setHr == 0)
                        {
                            rollback.Record(() =>
                            {
                                var undoKey = key;
                                var undo = CoreAudio.PropVariant.FromUInt32(original);
                                var checkKey = key;
                                return entry.Store.SetValue(ref undoKey, ref undo) == 0
                                    && entry.Store.Commit() == 0
                                    && TryReadUInt32(entry.Store, checkKey, out var restored)
                                    && restored == original;
                            });
                        }
                        if (setHr == CoreAudio.ErrorAccessDenied)
                        {
                            LogPartialCommit(scene, writtenTargets, entry.DeviceId);
                            return MicrophoneWriteStatus.NeedsElevation;
                        }
                        if (setHr != 0)
                        {
                            if (optional)
                            {
                                AppLog.Info($"Senary optional SetValue(PID {pid}={value}) skipped on {entry.DeviceId}: 0x{setHr:X8}");
                                continue;
                            }

                            AppLog.Error($"Senary SetValue(PID {pid}={value}) failed for {entry.DeviceId}: 0x{setHr:X8}");
                            LogPartialCommit(scene, writtenTargets, entry.DeviceId);
                            return MicrophoneWriteStatus.Failed;
                        }
                    }

                    var commitHr = entry.Store.Commit();
                    if (commitHr == CoreAudio.ErrorAccessDenied)
                    {
                        LogPartialCommit(scene, writtenTargets, entry.DeviceId);
                        return MicrophoneWriteStatus.NeedsElevation;
                    }
                    if (commitHr != 0)
                    {
                        AppLog.Error($"Senary IPropertyStore.Commit failed for {entry.DeviceId}: 0x{commitHr:X8}");
                        LogPartialCommit(scene, writtenTargets, entry.DeviceId);
                        return MicrophoneWriteStatus.Failed;
                    }

                    writtenTargets.Add((entry.DeviceId, entry.IsHeadset35mm));
                    activeDeviceId = null;
                }

                // Read back every written endpoint with STGM_READ to confirm the driver accepted it.
                foreach (var target in writtenTargets)
                {
                    var expected = EffectiveScene(scene, target.IsHeadset35mm);
                    if (!TryReadScene(target.DeviceId, out var actual) || actual != expected)
                    {
                        AppLog.Error($"Senary microphone readback mismatch on {target.DeviceId}: expected {expected}, got {actual}");
                        return MicrophoneWriteStatus.Failed;
                    }
                }

                rollback.Complete();
            }
            finally
            {
                foreach (var entry in opened)
                {
                    Marshal.ReleaseComObject(entry.Store);
                    Marshal.Release(entry.StorePtr);
                    Marshal.ReleaseComObject(entry.Device);
                }

                Marshal.ReleaseComObject(enumerator);
            }

            return MicrophoneWriteStatus.Applied;
        }
        catch (UnauthorizedAccessException)
        {
            LogPartialCommit(scene, writtenTargets, activeDeviceId ?? "unknown");
            return MicrophoneWriteStatus.NeedsElevation;
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not write Senary IPropertyStore microphone scene {scene}", exception);
            return MicrophoneWriteStatus.Failed;
        }
    }

    private static void LogPartialCommit(
        MicrophoneScene scene,
        IReadOnlyList<(string DeviceId, bool IsHeadset35mm)> committed,
        string failedDeviceId)
    {
        if (committed.Count == 0)
            return;

        AppLog.Error(
            $"Senary IPropertyStore partial commit for {scene}: " +
            $"committed=[{string.Join(", ", committed.Select(item => item.DeviceId))}], " +
            $"failed=[{failedDeviceId}]");
    }

    private static List<(string DeviceId, bool IsHeadset35mm)> EnumerateTargets()
    {
        var targets = new List<(string DeviceId, bool IsHeadset35mm)>();
        var enumerator = CoreAudio.CreateEnumerator();
        try
        {
            if (enumerator.EnumAudioEndpoints(CoreAudio.DataFlowCapture, CoreAudio.DeviceStateActive, out var list) != 0
                || list == IntPtr.Zero)
                return targets;

            CoreAudio.IMMDeviceCollection? collection = null;
            try
            {
                collection = (CoreAudio.IMMDeviceCollection)Marshal.GetObjectForIUnknown(list);
                collection.GetCount(out var count);
                for (var index = 0; index < count; index++)
                {
                    collection.Item(index, out var device);
                    if (device is null)
                        continue;

                    try
                    {
                        if (device.GetId(out var deviceId) != 0 || string.IsNullOrEmpty(deviceId))
                            continue;

                        if (device.OpenPropertyStore(CoreAudio.StgmRead, out var storePtr) != 0 || storePtr == IntPtr.Zero)
                            continue;

                        CoreAudio.IPropertyStore? store = null;
                        try
                        {
                            store = (CoreAudio.IPropertyStore)Marshal.GetObjectForIUnknown(storePtr);
                            if (!TryReadUInt32(store, KeyEnableState, out _)
                                || !TryReadUInt32(store, KeyPickupMode, out _))
                                continue;

                            var isHeadset35mm = TryReadUInt32(store, KeyEndpointType, out var endpointType)
                                && endpointType == EndpointTypeHeadset35mm;
                            targets.Add((deviceId, isHeadset35mm));
                        }
                        finally
                        {
                            if (store is not null)
                                Marshal.ReleaseComObject(store);
                            Marshal.Release(storePtr);
                        }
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

        return targets;
    }

    private static bool TryReadScene(string deviceId, out MicrophoneScene scene)
    {
        scene = default;
        var enumerator = CoreAudio.CreateEnumerator();
        try
        {
            if (enumerator.GetDevice(deviceId, out var device) != 0 || device is null)
                return false;

            try
            {
                if (device.OpenPropertyStore(CoreAudio.StgmRead, out var storePtr) != 0 || storePtr == IntPtr.Zero)
                    return false;

                CoreAudio.IPropertyStore? store = null;
                try
                {
                    store = (CoreAudio.IPropertyStore)Marshal.GetObjectForIUnknown(storePtr);
                    if (!TryReadUInt32(store, KeyEnableState, out var pid11)
                        || !TryReadUInt32(store, KeyPickupMode, out var pid30))
                        return false;

                    if (DecodeScene(pid11, pid30) is not { } decoded)
                        return false;

                    scene = decoded;
                    return true;
                }
                finally
                {
                    if (store is not null)
                        Marshal.ReleaseComObject(store);
                    Marshal.Release(storePtr);
                }
            }
            finally
            {
                Marshal.ReleaseComObject(device);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(enumerator);
        }
    }

    private static bool TryReadPropertyExists(CoreAudio.IPropertyStore store, CoreAudio.PropertyKey key, out int hr)
    {
        var variant = default(CoreAudio.PropVariant);
        try
        {
            hr = store.GetValue(ref key, out variant);
            return hr == 0 && variant.Vt != CoreAudio.PropVariant.VtEmpty;
        }
        finally
        {
            _ = CoreAudio.PropVariantClear(ref variant);
        }
    }

    private static bool TryReadUInt32(CoreAudio.IPropertyStore store, CoreAudio.PropertyKey key, out uint value)
    {
        value = 0;
        var variant = default(CoreAudio.PropVariant);
        try
        {
            var hr = store.GetValue(ref key, out variant);
            return hr == 0 && variant.TryGetUInt32(out value);
        }
        finally
        {
            _ = CoreAudio.PropVariantClear(ref variant);
        }
    }
}
