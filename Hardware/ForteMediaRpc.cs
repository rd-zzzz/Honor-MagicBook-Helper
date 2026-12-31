using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using Microsoft.Win32;

namespace HonorMagicBookHelper;

/// <summary>
/// Switches microphone pickup zones through ForteMedia's local RPC service
/// (<c>FMAPOService</c>, dynamic <c>ncalrpc</c> endpoint, interface
/// <c>944be8cf-bd2b-46e4-90a9-2b947b152a6d</c> v1.0).
///
/// The transport uses <see cref="LocalRpcClient"/> with <c>RpcEpResolveBinding</c> for the
/// dynamic endpoint, and passes the default capture endpoint's <c>PKEY_AudioEndpoint_GUID</c>
/// (<c>{xxxxxxxx-...}</c>) rather than the full MMDevice ID. All calls run strictly in user
/// mode and never restart <c>FMAPOService</c>.
/// </summary>
internal static class ForteMediaRpc
{
    private const string RegistryKeyPath = @"SOFTWARE\Fortemedia";
    private const string ServiceName = "FMAPOService";
    private static readonly Guid InterfaceUuid = new("944be8cf-bd2b-46e4-90a9-2b947b152a6d");
    private const ushort InterfaceMajorVersion = 1;
    private const ushort InterfaceMinorVersion = 0;

    private const uint ProcConnect = 0;
    private const uint ProcDisconnect = 1;
    private const uint ProcSetFunctionStatus = 5;
    private const uint ProcGetFunctionStatus = 6;

    internal const uint FuncBeamforming = 0;
    internal const uint FuncNoiseReduction = 1;
    internal const uint FuncByPass = 6;

    private const int ContextHandleLength = 20;
    private const int CallTimeoutMilliseconds = 2_000;
    private const int MaxResponseBytes = 4096;

    /// <summary>Decodes ForteMedia beamforming, noise-reduction, and bypass flags into a scene.</summary>
    internal static MicrophoneScene? DecodeScene(bool beamforming, bool noiseReduction, bool bypass)
    {
        if (bypass)
            return MicrophoneScene.Ambient;
        if (noiseReduction && beamforming)
            return MicrophoneScene.Single;
        if (noiseReduction && !beamforming)
            return MicrophoneScene.Group;
        return null;
    }

    /// <summary>Returns the ordered <c>SetFMFunctionStatus</c> calls matching HONOR PC Manager.</summary>
    internal static IReadOnlyList<(uint FuncId, uint Enable)> EncodeSetCalls(MicrophoneScene scene) => scene switch
    {
        MicrophoneScene.Single => [(FuncByPass, 0u), (FuncBeamforming, 1u), (FuncNoiseReduction, 1u)],
        MicrophoneScene.Group => [(FuncByPass, 0u), (FuncBeamforming, 0u), (FuncNoiseReduction, 1u)],
        MicrophoneScene.Ambient => [(FuncByPass, 1u)],
        _ => []
    };

    /// <summary>Encodes Proc 5 (<c>SetFMFunctionStatus</c>) request payload in NDR 2.0 layout.</summary>
    internal static byte[] EncodeSetStatusRequest(ReadOnlySpan<byte> contextHandle, string deviceGuid, uint funcId, uint enable)
    {
        if (contextHandle.Length != ContextHandleLength)
            throw new ArgumentException($"Context handle must be {ContextHandleLength} bytes.", nameof(contextHandle));

        var encodedId = LocalRpcClient.EncodeConformantWString(deviceGuid);
        var buffer = new byte[ContextHandleLength + encodedId.Length + 8];
        contextHandle.CopyTo(buffer.AsSpan(0, ContextHandleLength));
        encodedId.CopyTo(buffer.AsSpan(ContextHandleLength));
        var tail = ContextHandleLength + encodedId.Length;
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(tail, 4), funcId);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(tail + 4, 4), enable);
        return buffer;
    }

    /// <summary>Encodes Proc 6 (<c>GetFMFunctionStatus</c>) request payload in NDR 2.0 layout.</summary>
    internal static byte[] EncodeGetStatusRequest(ReadOnlySpan<byte> contextHandle, string deviceGuid, uint funcId)
    {
        if (contextHandle.Length != ContextHandleLength)
            throw new ArgumentException($"Context handle must be {ContextHandleLength} bytes.", nameof(contextHandle));

        var encodedId = LocalRpcClient.EncodeConformantWString(deviceGuid);
        var buffer = new byte[ContextHandleLength + encodedId.Length + 4];
        contextHandle.CopyTo(buffer.AsSpan(0, ContextHandleLength));
        encodedId.CopyTo(buffer.AsSpan(ContextHandleLength));
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(ContextHandleLength + encodedId.Length, 4), funcId);
        return buffer;
    }

    /// <summary>Decodes Proc 5 response (<c>int32 returnValue</c>; non-zero indicates success).</summary>
    internal static bool TryDecodeSetStatusResponse(ReadOnlySpan<byte> payload, out int returnValue)
    {
        returnValue = 0;
        if (payload.Length < 4)
            return false;

        returnValue = BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(0, 4));
        return true;
    }

    /// <summary>Decodes Proc 6 response (<c>uint32 status</c>, <c>int32 returnValue</c>).</summary>
    internal static bool TryDecodeGetStatusResponse(ReadOnlySpan<byte> payload, out bool enabled, out int returnValue)
    {
        enabled = false;
        returnValue = 0;
        if (payload.Length < 8)
            return false;

        enabled = BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(0, 4)) != 0;
        returnValue = BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(4, 4));
        return true;
    }

    internal static bool IsValidContextHandle(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < ContextHandleLength)
            return false;

        for (var i = 0; i < ContextHandleLength; i++)
        {
            if (payload[i] != 0)
                return true;
        }

        return false;
    }

    private static readonly string[] ExternalEnumerators = ["USB", "BTHENUM", "BTHHFENUM"];
    private const uint FormFactorHeadset = 5;

    internal static bool IsBuiltInCaptureEndpoint(bool isHeadset35mm, uint? formFactor, string? enumeratorName)
    {
        if (isHeadset35mm || formFactor == FormFactorHeadset)
            return false;

        if (!string.IsNullOrWhiteSpace(enumeratorName))
        {
            foreach (var external in ExternalEnumerators)
            {
                if (string.Equals(enumeratorName, external, StringComparison.OrdinalIgnoreCase))
                    return false;
            }
        }

        return true;
    }

    internal static (bool Supported, string Summary) ProbeDiagnostics()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(RegistryKeyPath);
            if (key is null)
                return (false, "key absent");

            if (!IsServiceRunning(out var serviceState))
                return (false, $"service={serviceState}");

            var candidates = CandidateEndpointGuids();
            if (candidates.Count == 0)
                return (false, "no built-in capture endpoint");

            if (!TryOpenSession(out var binding, out var context, out var status))
                return (false, $"connect failed (status {status})");

            try
            {
                foreach (var endpointGuid in candidates)
                {
                    if (TryReadFlags(binding, context, endpointGuid, out var bf, out var nr, out var bypass, out status))
                    {
                        var scene = DecodeScene(bf, nr, bypass);
                        return (true, $"ready (bf={bf}, nr={nr}, bypass={bypass}, scene={scene?.ToString() ?? "custom"})");
                    }
                }

                return (false, $"query failed (status {status})");
            }
            finally
            {
                CloseSession(ref binding, context);
            }
        }
        catch (Exception exception)
        {
            return (false, $"probe error ({exception.Message})");
        }
    }

    internal static bool IsSupported() => ProbeDiagnostics().Supported;

    internal static MicrophoneScene? Read()
    {
        try
        {
            if (!IsServiceRunning(out _))
                return null;

            var candidates = CandidateEndpointGuids();
            if (candidates.Count == 0)
                return null;

            if (!TryOpenSession(out var binding, out var context, out _))
                return null;

            try
            {
                foreach (var endpointGuid in candidates)
                {
                    if (TryReadFlags(binding, context, endpointGuid, out var bf, out var nr, out var bypass, out _))
                        return DecodeScene(bf, nr, bypass);
                }

                return null;
            }
            finally
            {
                CloseSession(ref binding, context);
            }
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not read ForteMedia RPC microphone scene", exception);
            return null;
        }
    }

    internal static MicrophoneWriteStatus Write(MicrophoneScene scene)
    {
        var calls = EncodeSetCalls(scene);
        if (calls.Count == 0)
            return MicrophoneWriteStatus.Failed;

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(RegistryKeyPath);
            if (key is null)
                return MicrophoneWriteStatus.Unsupported;

            if (!IsServiceRunning(out _))
                return MicrophoneWriteStatus.Failed;

            var candidates = CandidateEndpointGuids();
            if (candidates.Count == 0)
                return MicrophoneWriteStatus.Unsupported;

            if (!TryOpenSession(out var binding, out var context, out var openStatus))
            {
                AppLog.Error($"ForteMedia RPC connect failed (status {openStatus})");
                return MicrophoneWriteStatus.Failed;
            }

            try
            {
                string? targetGuid = null;
                bool oldBf = false, oldNr = false, oldBypass = false;
                foreach (var candidate in candidates)
                {
                    if (TryReadFlags(binding, context, candidate, out oldBf, out oldNr, out oldBypass, out _))
                    {
                        targetGuid = candidate;
                        break;
                    }
                }

                if (targetGuid is null)
                    return MicrophoneWriteStatus.Unsupported;

                using var rollback = new AudioWriteRollback();
                foreach (var (funcId, enable) in calls)
                {
                    var old = funcId == FuncByPass ? oldBypass : funcId == FuncBeamforming ? oldBf : oldNr;
                    var undo = EncodeSetStatusRequest(context, targetGuid, funcId, old ? 1u : 0u);
                    rollback.Record(() => LocalRpcClient.TryCall(
                        binding, InterfaceUuid, InterfaceMajorVersion, InterfaceMinorVersion,
                        ProcSetFunctionStatus, undo, MaxResponseBytes, out var response, out _)
                        && TryDecodeSetStatusResponse(response, out var code) && code != 0);
                    var req = EncodeSetStatusRequest(context, targetGuid, funcId, enable);
                    if (!LocalRpcClient.TryCall(
                            binding, InterfaceUuid, InterfaceMajorVersion, InterfaceMinorVersion,
                            ProcSetFunctionStatus, req, MaxResponseBytes, out var resp, out var rpcStatus)
                        || !TryDecodeSetStatusResponse(resp, out var ret)
                        || ret == 0)
                    {
                        AppLog.Error($"ForteMedia SetFMFunctionStatus({funcId}, {enable}) failed (rpcStatus {rpcStatus})");
                        return MicrophoneWriteStatus.Failed;
                    }
                }

                if (!TryReadFlags(binding, context, targetGuid, out var bf, out var nr, out var bypass, out var readStatus))
                {
                    AppLog.Error($"ForteMedia readback failed (rpcStatus {readStatus})");
                    return MicrophoneWriteStatus.Failed;
                }

                var readback = DecodeScene(bf, nr, bypass);
                if (readback != scene)
                {
                    AppLog.Error($"ForteMedia readback mismatch: expected {scene}, got {readback?.ToString() ?? "null"} (bf={bf}, nr={nr}, bypass={bypass})");
                    return MicrophoneWriteStatus.Failed;
                }

                rollback.Complete();
                return MicrophoneWriteStatus.Applied;
            }
            finally
            {
                CloseSession(ref binding, context);
            }
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not set ForteMedia RPC microphone scene to {scene}", exception);
            return MicrophoneWriteStatus.Failed;
        }
    }

    private static bool TryReadFlags(
        IntPtr binding,
        ReadOnlySpan<byte> context,
        string endpointGuid,
        out bool beamforming,
        out bool noiseReduction,
        out bool bypass,
        out int status)
    {
        beamforming = false;
        noiseReduction = false;
        bypass = false;

        return TryGetFlag(binding, context, endpointGuid, FuncBeamforming, out beamforming, out status)
            && TryGetFlag(binding, context, endpointGuid, FuncNoiseReduction, out noiseReduction, out status)
            && TryGetFlag(binding, context, endpointGuid, FuncByPass, out bypass, out status);
    }

    private static bool TryGetFlag(
        IntPtr binding,
        ReadOnlySpan<byte> context,
        string endpointGuid,
        uint funcId,
        out bool enabled,
        out int status)
    {
        enabled = false;
        var req = EncodeGetStatusRequest(context, endpointGuid, funcId);
        if (!LocalRpcClient.TryCall(
                binding, InterfaceUuid, InterfaceMajorVersion, InterfaceMinorVersion,
                ProcGetFunctionStatus, req, MaxResponseBytes, out var resp, out status))
            return false;

        if (!TryDecodeGetStatusResponse(resp, out enabled, out var ret) || ret == 0)
            return false;

        return true;
    }

    private static bool TryOpenSession(out IntPtr binding, out byte[] contextHandle, out int status)
    {
        contextHandle = [];
        if (!LocalRpcClient.TryOpenBinding(
                endpoint: null,
                InterfaceUuid,
                InterfaceMajorVersion,
                InterfaceMinorVersion,
                CallTimeoutMilliseconds,
                out binding,
                out status))
            return false;

        var listenStatus = LocalRpcClient.CheckServerListening(binding);
        if (listenStatus != LocalRpcClient.RpcSuccess && listenStatus != LocalRpcClient.RpcAccessDenied)
        {
            status = listenStatus;
            LocalRpcClient.FreeBinding(ref binding);
            return false;
        }

        if (!LocalRpcClient.TryCall(
                binding, InterfaceUuid, InterfaceMajorVersion, InterfaceMinorVersion,
                ProcConnect, ReadOnlySpan<byte>.Empty, MaxResponseBytes, out var connectResp, out status)
            || !IsValidContextHandle(connectResp))
        {
            LocalRpcClient.FreeBinding(ref binding);
            return false;
        }

        contextHandle = connectResp[..ContextHandleLength];
        return true;
    }

    private static void CloseSession(ref IntPtr binding, byte[] contextHandle)
    {
        try
        {
            if (binding != IntPtr.Zero && contextHandle.Length == ContextHandleLength)
            {
                _ = LocalRpcClient.TryCall(
                    binding, InterfaceUuid, InterfaceMajorVersion, InterfaceMinorVersion,
                    ProcDisconnect, contextHandle, MaxResponseBytes, out _, out _);
            }
        }
        catch (Exception exception)
        {
            AppLog.Info($"ForteMedia Disconnect skipped: {exception.Message}");
        }
        finally
        {
            LocalRpcClient.FreeBinding(ref binding);
        }
    }

    private static bool IsServiceRunning(out string state)
    {
        try
        {
            using var service = new ServiceController(ServiceName);
            var status = service.Status;
            state = status.ToString();
            return status == ServiceControllerStatus.Running;
        }
        catch (InvalidOperationException)
        {
            state = "absent";
            return false;
        }
        catch (Exception exception)
        {
            state = exception.Message;
            return false;
        }
    }

    private static List<string> CandidateEndpointGuids()
    {
        var results = new List<(string Guid, bool IsDefault)>();
        var enumerator = CoreAudio.CreateEnumerator();
        try
        {
            string? defaultId = null;
            if (enumerator.GetDefaultAudioEndpoint(CoreAudio.DataFlowCapture, CoreAudio.RoleMultimedia, out var defaultDevice) == 0
                && defaultDevice is not null)
            {
                try
                {
                    _ = defaultDevice.GetId(out defaultId);
                }
                finally
                {
                    Marshal.ReleaseComObject(defaultDevice);
                }
            }

            if (enumerator.EnumAudioEndpoints(CoreAudio.DataFlowCapture, CoreAudio.DeviceStateActive, out var collectionPtr) != 0
                || collectionPtr == IntPtr.Zero)
                return [];

            CoreAudio.IMMDeviceCollection? collection = null;
            try
            {
                collection = (CoreAudio.IMMDeviceCollection)Marshal.GetObjectForIUnknown(collectionPtr);
                if (collection.GetCount(out var count) != 0)
                    return [];

                for (var index = 0; index < count; index++)
                {
                    if (collection.Item(index, out var device) != 0 || device is null)
                        continue;

                    try
                    {
                        string? deviceId = null;
                        _ = device.GetId(out deviceId);
                        if (device.OpenPropertyStore(CoreAudio.StgmRead, out var storePtr) != 0 || storePtr == IntPtr.Zero)
                            continue;

                        CoreAudio.IPropertyStore? store = null;
                        try
                        {
                            store = (CoreAudio.IPropertyStore)Marshal.GetObjectForIUnknown(storePtr);
                            var guid = ReadPropertyString(store, CoreAudio.KeyAudioEndpointGuid);
                            if (string.IsNullOrWhiteSpace(guid))
                                continue;

                            var endpointType = ReadPropertyUInt32(store, SenaryPropertyStore.KeyEndpointType);
                            var formFactor = ReadPropertyUInt32(store, CoreAudio.KeyAudioEndpointFormFactor);
                            var enumeratorName = ReadPropertyString(store, CoreAudio.KeyDeviceEnumeratorName);
                            var isHeadset35mm = endpointType == SenaryPropertyStore.EndpointTypeHeadset35mm;

                            if (!IsBuiltInCaptureEndpoint(isHeadset35mm, formFactor, enumeratorName))
                                continue;

                            var isDefault = defaultId is not null
                                && string.Equals(deviceId, defaultId, StringComparison.OrdinalIgnoreCase);
                            if (!results.Any(r => string.Equals(r.Guid, guid, StringComparison.OrdinalIgnoreCase)))
                                results.Add((guid, isDefault));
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
                Marshal.Release(collectionPtr);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(enumerator);
        }

        return results
            .OrderByDescending(item => item.IsDefault)
            .Select(item => item.Guid)
            .ToList();
    }

    private static string? ReadPropertyString(CoreAudio.IPropertyStore store, CoreAudio.PropertyKey key)
    {
        var variant = default(CoreAudio.PropVariant);
        try
        {
            return store.GetValue(ref key, out variant) == 0 && variant.TryGetString(out var text)
                ? text
                : null;
        }
        finally
        {
            _ = CoreAudio.PropVariantClear(ref variant);
        }
    }

    private static uint? ReadPropertyUInt32(CoreAudio.IPropertyStore store, CoreAudio.PropertyKey key)
    {
        var variant = default(CoreAudio.PropVariant);
        try
        {
            return store.GetValue(ref key, out variant) == 0 && variant.TryGetUInt32(out var value)
                ? value
                : null;
        }
        finally
        {
            _ = CoreAudio.PropVariantClear(ref variant);
        }
    }
}
