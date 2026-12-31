using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace HonorMagicBookHelper;

/// <summary>
/// Switches microphone pickup zones through Senary's Elevoc local RPC service
/// (<c>ncalrpc</c> endpoint <c>ElevocRpcEndpoint</c>, interface
/// <c>6f761170-1054-4339-a573-063dd08c7e16</c> v4.0, ProcNum 0).
///
/// The transport uses <see cref="LocalRpcClient"/> (<c>I_RpcGetBuffer</c> /
/// <c>I_RpcSendReceive</c> / <c>I_RpcFreeBuffer</c>) with the exact NDR 2.0
/// <c>FC_C_WSTRING</c> wire encoding produced by MIDL for an <c>[in, out, string] wchar_t*</c>
/// parameter, rather than <c>NdrClientCall3</c>. That avoids uncatchable Win32 SEH exceptions
/// in .NET when the Elevoc service is unavailable or stopped, and eliminates fragile
/// <c>MIDL_STUB_DESC</c> / <c>midl_user_allocate</c> callbacks while speaking the same local
/// RPC protocol strictly in user mode.
/// </summary>
internal static class SenaryElevocRpc
{
    private const string SoundClassKeyPath = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e96c-e325-11ce-bfc1-08002be10318}";
    private const string EndpointName = "ElevocRpcEndpoint";
    private static readonly Guid InterfaceUuid = new("6f761170-1054-4339-a573-063dd08c7e16");
    private const ushort InterfaceMajorVersion = 4;
    private const ushort InterfaceMinorVersion = 0;

    private const int CallTimeoutMilliseconds = 2_000;
    internal const int MaxStringChars = 0x5000; // 20480 wchar_t: [size_is(20480)] ServerCorrCheck requirement.
    private const int MaxResponseBytes = LocalRpcClient.DefaultMaxResponseBytes;

    internal static string BuildGetFunctionsRequest(string endpointId)
        => JsonSerializer.Serialize(new { request = "GetFunctionsByEndpoint", endpoint = endpointId });

    internal static string BuildGetModeRequest(string endpointId)
        => JsonSerializer.Serialize(new { request = "GetMode", link = "app_uplink", endpoint = endpointId });

    internal static string? BuildSetModeRequest(string endpointId, MicrophoneScene scene)
    {
        var mode = SceneToModeName(scene);
        if (mode is null)
            return null;

        return JsonSerializer.Serialize(new
        {
            request = "SetMode",
            link = "uplink",
            mode,
            CALLER = "SDK",
            endpoint = endpointId
        });
    }

    internal static string? SceneToModeName(MicrophoneScene scene) => scene switch
    {
        MicrophoneScene.Single => "private",
        MicrophoneScene.Group => "shared",
        MicrophoneScene.Ambient => "environmental",
        _ => null
    };

    internal static bool IsKnownElevocMode(string? mode) => mode is
        "environmental" or "shared" or "private" or "special" or "voiceid";

    internal static MicrophoneScene? ModeNameToScene(string? mode) => mode switch
    {
        "private" => MicrophoneScene.Single,
        "shared" => MicrophoneScene.Group,
        "environmental" => MicrophoneScene.Ambient,
        _ => null
    };

    internal static bool TryParseSupportsUplink(string? json) => UplinkSupport(json) == true;

    internal static bool? UplinkSupport(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty("Content", out var content)
                || content.ValueKind != JsonValueKind.Object)
                return null;

            if (!content.TryGetProperty("supported_functions", out var functions)
                || functions.ValueKind != JsonValueKind.Array)
                return null;

            foreach (var item in functions.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String
                    && string.Equals(item.GetString(), "uplink", StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Parses <c>Content.mode</c> when it is any mode recognized by Elevoc (including
    /// <c>special</c> and <c>voiceid</c>, which are valid active states even though they do not
    /// map to one of the three UI radio buttons).
    /// </summary>
    internal static bool TryParseKnownMode(string? json, out string mode)
    {
        mode = string.Empty;
        if (string.IsNullOrWhiteSpace(json))
            return false;

        try
        {
            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("Content", out var content)
                || content.ValueKind != JsonValueKind.Object)
                return false;

            if (!content.TryGetProperty("mode", out var modeElement)
                || modeElement.ValueKind != JsonValueKind.String)
                return false;

            var value = modeElement.GetString();
            if (!IsKnownElevocMode(value))
                return false;

            mode = value!;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    internal static bool TryParseMode(string? json, out MicrophoneScene scene)
    {
        scene = default;
        if (!TryParseKnownMode(json, out var mode))
            return false;

        if (ModeNameToScene(mode) is not { } parsed)
            return false;

        scene = parsed;
        return true;
    }

    /// <summary>
    /// Encodes a UTF-16 string as an NDR 2.0 conformant varying wide string (<c>FC_C_WSTRING</c>)
    /// for <c>[in, out, string, size_is(20480)] wchar_t*</c>. <c>MaxCount</c> must match the
    /// server's <c>ServerCorrCheck</c> constant (<c>0x5000</c>) or the call fails with error 1783.
    /// </summary>
    internal static byte[] EncodeNdrConformantWString(string text)
        => LocalRpcClient.EncodeConformantWString(text, MaxStringChars);

    internal static string FormatLogSnippet(string? json, int maxLength = 240)
    {
        if (string.IsNullOrWhiteSpace(json))
            return "(empty)";

        var singleLine = json.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return singleLine.Length <= maxLength ? singleLine : singleLine[..maxLength] + "...";
    }

    /// <summary>Decodes an NDR 2.0 conformant varying wide string (<c>FC_C_WSTRING</c>) response payload.</summary>
    internal static bool TryDecodeNdrConformantWString(ReadOnlySpan<byte> payload, out string text)
        => LocalRpcClient.TryDecodeConformantWString(payload, MaxResponseBytes, out text);

    /// <summary>
    /// Reads <c>APOAlgoType</c> under the Windows sound driver class key. Returns <c>1</c> when
    /// Elevoc is selected, another integer if present, or <c>null</c> if absent.
    /// </summary>
    internal static int? ReadApoAlgoType()
    {
        try
        {
            using var classKey = Registry.LocalMachine.OpenSubKey(SoundClassKeyPath);
            if (classKey is null)
                return null;

            int? fallback = null;
            foreach (var subKeyName in classKey.GetSubKeyNames())
            {
                if (subKeyName.Length != 4 || !subKeyName.All(char.IsDigit))
                    continue;

                using var adapterKey = classKey.OpenSubKey(subKeyName);
                if (adapterKey is null)
                    continue;

                // Match SenaryInterface.dll: inspect <adapter>\Settings\OEM\APOAlgoType first.
                using (var oemKey = adapterKey.OpenSubKey(@"Settings\OEM"))
                {
                    if (oemKey is not null && TryReadAlgoTypeValue(oemKey, out var oemValue))
                    {
                        if (oemValue == 1)
                            return 1;
                        fallback ??= oemValue;
                    }
                }

                // Fallback scan must never short-circuit on a non-1 value before checking siblings.
                if (TryFindAlgoTypeOne(adapterKey, remainingDepth: 2, ref fallback))
                    return 1;
            }

            return fallback;
        }
        catch (Exception exception)
        {
            AppLog.Info($"Could not inspect APOAlgoType registry key: {exception.Message}");
            return null;
        }
    }

    private static bool TryReadAlgoTypeValue(RegistryKey key, out int value)
    {
        value = 0;
        var raw = key.GetValue("APOAlgoType");
        if (raw is int intValue)
        {
            value = intValue;
            return true;
        }

        if (raw is string text && int.TryParse(text, out var parsed))
        {
            value = parsed;
            return true;
        }

        return false;
    }

    private static bool TryFindAlgoTypeOne(RegistryKey key, int remainingDepth, ref int? fallback)
    {
        if (TryReadAlgoTypeValue(key, out var value))
        {
            if (value == 1)
                return true;
            fallback ??= value;
        }

        if (remainingDepth <= 0)
            return false;

        foreach (var childName in key.GetSubKeyNames())
        {
            try
            {
                using var child = key.OpenSubKey(childName);
                if (child is not null && TryFindAlgoTypeOne(child, remainingDepth - 1, ref fallback))
                    return true;
            }
            catch (Exception)
            {
            }
        }

        return false;
    }

    internal static (bool Supported, string Summary) ProbeDiagnostics()
    {
        try
        {
            var algoType = ReadApoAlgoType();
            if (algoType != 1)
                return (false, $"APOAlgoType={algoType?.ToString() ?? "absent"}");

            if (!TryOpenBinding(out var binding, out var bindStatus))
                return (false, $"APOAlgoType=1, bind failed (status {bindStatus})");

            try
            {
                var listenStatus = LocalRpcClient.CheckServerListening(binding);
                if (listenStatus != LocalRpcClient.RpcSuccess && listenStatus != LocalRpcClient.RpcAccessDenied)
                    return (false, $"APOAlgoType=1, server offline (status {listenStatus})");

                var endpoints = CandidateEndpoints();
                if (endpoints.Count == 0)
                    return (false, "APOAlgoType=1, no active capture endpoint");

                foreach (var (endpointId, _) in endpoints)
                {
                    if (TryCallJson(binding, BuildGetFunctionsRequest(endpointId), out var fnJson, out var rpcStatus)
                        && TryParseSupportsUplink(fnJson)
                        && TryCallJson(binding, BuildGetModeRequest(endpointId), out var modeJson, out _)
                        && TryParseKnownMode(modeJson, out var currentMode))
                    {
                        return (true, $"APOAlgoType=1, uplink ready (mode={currentMode})");
                    }

                    if (rpcStatus != LocalRpcClient.RpcSuccess)
                        return (false, $"APOAlgoType=1, RPC status {rpcStatus}");
                }

                return (false, "APOAlgoType=1, no uplink endpoint");
            }
            finally
            {
                LocalRpcClient.FreeBinding(ref binding);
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
        if (ReadApoAlgoType() != 1)
            return null;

        if (!TryOpenBinding(out var binding, out _))
            return null;

        try
        {
            var listenStatus = LocalRpcClient.CheckServerListening(binding);
            if (listenStatus != LocalRpcClient.RpcSuccess && listenStatus != LocalRpcClient.RpcAccessDenied)
                return null;

            foreach (var (endpointId, _) in CandidateEndpoints())
            {
                if (!TryCallJson(binding, BuildGetFunctionsRequest(endpointId), out var fnJson, out _)
                    || !TryParseSupportsUplink(fnJson))
                    continue;

                if (TryCallJson(binding, BuildGetModeRequest(endpointId), out var modeJson, out _)
                    && TryParseMode(modeJson, out var scene))
                    return scene;
            }

            return null;
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not read Elevoc RPC microphone scene", exception);
            return null;
        }
        finally
        {
            LocalRpcClient.FreeBinding(ref binding);
        }
    }

    internal static MicrophoneWriteStatus Write(MicrophoneScene scene)
    {
        if (ReadApoAlgoType() != 1)
            return MicrophoneWriteStatus.Unsupported;

        if (!TryOpenBinding(out var binding, out var bindStatus))
        {
            AppLog.Error($"Elevoc RPC binding failed with status {bindStatus}");
            return MicrophoneWriteStatus.Failed;
        }

        try
        {
            var listenStatus = LocalRpcClient.CheckServerListening(binding);
            if (listenStatus != LocalRpcClient.RpcSuccess && listenStatus != LocalRpcClient.RpcAccessDenied)
            {
                AppLog.Error($"Elevoc RPC server is not listening (status {listenStatus})");
                return MicrophoneWriteStatus.Failed;
            }

            var appliedEndpoints = new List<string>();
            var failedEndpoints = new List<string>();
            foreach (var (endpointId, isHeadset35mm) in CandidateEndpoints())
            {
                if (!TryCallJson(binding, BuildGetFunctionsRequest(endpointId), out var fnJson, out _)
                    || UplinkSupport(fnJson) is not { } supported)
                {
                    failedEndpoints.Add(endpointId);
                    continue;
                }
                if (!supported)
                    continue;

                var effectiveScene = SenaryPropertyStore.EffectiveScene(scene, isHeadset35mm);
                var request = BuildSetModeRequest(endpointId, effectiveScene);
                if (request is null)
                {
                    failedEndpoints.Add(endpointId);
                    continue;
                }

                if (!TryCallJson(binding, request, out var setRespJson, out var setStatus))
                {
                    AppLog.Error($"Elevoc RPC SetMode failed for {endpointId} (status {setStatus}): {FormatLogSnippet(setRespJson)}");
                    failedEndpoints.Add(endpointId);
                    continue;
                }

                if (!TryCallJson(binding, BuildGetModeRequest(endpointId), out var modeJson, out var getStatus)
                    || !TryParseMode(modeJson, out var readback)
                    || readback != effectiveScene)
                {
                    AppLog.Error(
                        $"Elevoc RPC readback mismatch on {endpointId}: expected {effectiveScene}, " +
                        $"status {getStatus}, setResp={FormatLogSnippet(setRespJson)}, getResp={FormatLogSnippet(modeJson)}");
                    failedEndpoints.Add(endpointId);
                    continue;
                }

                appliedEndpoints.Add(endpointId);
            }

            if (failedEndpoints.Count > 0)
            {
                if (appliedEndpoints.Count > 0)
                {
                    AppLog.Error(
                        $"Elevoc RPC partial write for {scene}: applied=[{string.Join(", ", appliedEndpoints)}], " +
                        $"failed=[{string.Join(", ", failedEndpoints)}]");
                }

                return MicrophoneWriteStatus.Failed;
            }

            return appliedEndpoints.Count > 0 ? MicrophoneWriteStatus.Applied : MicrophoneWriteStatus.Unsupported;
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not set Elevoc RPC microphone scene to {scene}", exception);
            return MicrophoneWriteStatus.Failed;
        }
        finally
        {
            LocalRpcClient.FreeBinding(ref binding);
        }
    }

    private static List<(string DeviceId, bool IsHeadset35mm)> CandidateEndpoints()
    {
        var primary = new List<(string DeviceId, bool IsHeadset35mm)>();
        var headset = new List<(string DeviceId, bool IsHeadset35mm)>();
        var enumerator = CoreAudio.CreateEnumerator();
        try
        {
            if (enumerator.EnumAudioEndpoints(CoreAudio.DataFlowCapture, CoreAudio.DeviceStateActive, out var list) != 0
                || list == IntPtr.Zero)
                return primary;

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

                        var isHeadset35mm = false;
                        if (device.OpenPropertyStore(CoreAudio.StgmRead, out var storePtr) == 0 && storePtr != IntPtr.Zero)
                        {
                            CoreAudio.IPropertyStore? store = null;
                            var variant = default(CoreAudio.PropVariant);
                            try
                            {
                                store = (CoreAudio.IPropertyStore)Marshal.GetObjectForIUnknown(storePtr);
                                var key = SenaryPropertyStore.KeyEndpointType;
                                if (store.GetValue(ref key, out variant) == 0
                                    && variant.TryGetUInt32(out var type)
                                    && type == SenaryPropertyStore.EndpointTypeHeadset35mm)
                                    isHeadset35mm = true;
                            }
                            finally
                            {
                                _ = CoreAudio.PropVariantClear(ref variant);
                                if (store is not null)
                                    Marshal.ReleaseComObject(store);
                                Marshal.Release(storePtr);
                            }
                        }

                        if (isHeadset35mm)
                            headset.Add((deviceId, true));
                        else
                            primary.Add((deviceId, false));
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

        primary.AddRange(headset);
        return primary;
    }

    internal static bool TryOpenBinding(out IntPtr binding, out int status)
        => LocalRpcClient.TryOpenBinding(
            EndpointName,
            InterfaceUuid,
            InterfaceMajorVersion,
            InterfaceMinorVersion,
            CallTimeoutMilliseconds,
            out binding,
            out status);

    internal static bool TryCallJson(IntPtr binding, string requestJson, out string responseJson, out int status)
    {
        responseJson = string.Empty;
        var payload = EncodeNdrConformantWString(requestJson);
        if (!LocalRpcClient.TryCall(
                binding,
                InterfaceUuid,
                InterfaceMajorVersion,
                InterfaceMinorVersion,
                procNum: 0,
                payload,
                MaxResponseBytes,
                out var responsePayload,
                out status))
            return false;

        return TryDecodeNdrConformantWString(responsePayload, out responseJson);
    }
}
