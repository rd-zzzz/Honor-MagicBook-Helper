using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;

namespace HonorMagicBookHelper;

internal enum CallNoiseReductionBackendKind
{
    None,
    RealtekCom,
    SenaryElevocRpc
}

internal enum CallNoiseReductionWriteStatus
{
    Applied,
    Unsupported,
    Failed
}

internal enum DownlinkSupportQuery
{
    ContainsDownlink,
    ExplicitlyAbsent,
    MissingOrEmpty
}

internal enum CallNoiseProbeScheduleStatus
{
    AlreadyResolved,
    Started,
    InFlight,
    Cooldown
}

internal enum SenaryEndpointSupportStatus
{
    Supported,
    Unsupported,
    Failed
}

internal readonly record struct CallNoiseReductionSelfTestProbe(
    CallNoiseReductionBackendKind Backend,
    bool? Enabled,
    string Detail);

/// <summary>
/// Controls PC Manager's call noise reduction (<c>CallEndNoiseReduction</c>, downlink speaker /
/// headphone playback noise reduction) in pure user mode without elevation, strictly in the
/// same priority order used by <c>AdjustSmartAudioScenes.dll</c>:
/// <list type="number">
///   <item>Realtek <c>RtkAudioUniversalService</c> COM server (<c>0x10000225/226/227</c>).</item>
///   <item>Senary Elevoc local RPC (<c>ElevocRpcEndpoint</c>, <c>downlink</c> / <c>app_downlink</c>),
///         gated on <c>APOAlgoType == 1</c>.</item>
/// </list>
/// Probing is completely independent of <see cref="MicrophoneSceneController"/> and
/// <see cref="SpeakerEffectController"/> so mixed-vendor laptops (such as Nahimic speakers with
/// Realtek call noise reduction, or Realtek without three-zone mic pickup) still match cleanly.
/// </summary>
internal static class CallNoiseReductionController
{
    private static readonly Lock Gate = new();
    private static readonly Lock ProbeStateGate = new();
    private static int _cachedBackendRaw;
    private static long _lastFalseProbeTick;
    private static bool _probeInFlight;
    private static long _probeStartedTick;
    private static int _activeProbeId;
    private static int _inFlightProbeId;
    private static int _stuckProbeCount;
    private static readonly CallNoiseStateCache StateCache = new();
    private static readonly SingleFlightBoolReader ReadCoordinator = new();
    private const long FalseProbeCooldownMilliseconds = 5_000;
    private const string PcManagerSmartAudioKeyPath = @"SOFTWARE\HONOR\PCManager\SmartAudio";
    private const string PcManagerCallNoiseStatusValue = "CallNoiseStatus";
    internal const long ProbeStuckThresholdMilliseconds = 15_000;
    internal const int MaxStuckBackgroundProbes = 2;

    /// <summary>Raised outside locks when probing discovers the call noise reduction backend.</summary>
    internal static event Action? BackendResolved;

    /// <summary>Raised outside locks when a background probe exits without finding a backend.</summary>
    internal static event Action? BackgroundProbeFailed;

    internal static bool IsBackgroundProbeInFlight
    {
        get
        {
            lock (ProbeStateGate)
                return _probeInFlight;
        }
    }

    internal static long RemainingProbeCooldownMilliseconds
    {
        get
        {
            var lastFalse = Interlocked.Read(ref _lastFalseProbeTick);
            if (lastFalse == 0)
                return 0;

            var remaining = FalseProbeCooldownMilliseconds - (Environment.TickCount64 - lastFalse);
            return remaining > 0 ? remaining + 200 : 0;
        }
    }

    internal static bool ShouldAllowBackgroundProbeRetry(long startedTick, long nowTick, int stuckCount)
        => startedTick > 0
           && nowTick - startedTick >= ProbeStuckThresholdMilliseconds
           && stuckCount < MaxStuckBackgroundProbes;

    internal static bool ShouldAcceptProbeResult(
        int probeId,
        int activeProbeId,
        CallNoiseReductionBackendKind currentCached)
        => currentCached == CallNoiseReductionBackendKind.None
           && (probeId == 0 || probeId == activeProbeId);

    internal static CallNoiseReductionBackendKind ReconcileSelfTestBackend(
        CallNoiseReductionBackendKind cached,
        CallNoiseReductionBackendKind fresh,
        out bool replaceCache)
    {
        if (fresh != CallNoiseReductionBackendKind.None)
        {
            if (cached != CallNoiseReductionBackendKind.None && fresh > cached)
            {
                replaceCache = false;
                return cached;
            }

            replaceCache = fresh != cached;
            return fresh;
        }

        replaceCache = false;
        return cached;
    }

    internal static bool? CachedEnabled => StateCache.CachedValue;

    internal sealed class CallNoiseStateCache
    {
        private readonly Lock _gate = new();
        private int _cachedRaw = -1;
        private long _generation;

        internal bool? CachedValue
        {
            get
            {
                lock (_gate)
                    return Decode(_cachedRaw);
            }
        }

        internal long CaptureGeneration()
        {
            lock (_gate)
                return _generation;
        }

        internal long BeginWrite()
        {
            lock (_gate)
                return ++_generation;
        }

        internal bool TryCommitRead(long capturedGeneration, bool? value)
        {
            lock (_gate)
            {
                if (capturedGeneration != _generation)
                    return false;

                _cachedRaw = Encode(value);
                return true;
            }
        }

        internal void CommitWrite(bool? value)
        {
            lock (_gate)
            {
                _generation++;
                _cachedRaw = Encode(value);
            }
        }

        private static int Encode(bool? value) => value is { } known ? (known ? 1 : 0) : -1;

        private static bool? Decode(int raw) => raw switch
        {
            0 => false,
            1 => true,
            _ => null
        };
    }

    internal static CallNoiseReductionBackendKind CachedBackend
        => (CallNoiseReductionBackendKind)Volatile.Read(ref _cachedBackendRaw);

    internal static string BackendDisplayName(CallNoiseReductionBackendKind backend) => backend switch
    {
        CallNoiseReductionBackendKind.RealtekCom => "Realtek COM",
        CallNoiseReductionBackendKind.SenaryElevocRpc => "Senary Elevoc RPC",
        _ => "none"
    };

    /// <summary>
    /// Non-blocking availability check for UI paths. Returns the cached probe result and
    /// schedules a single-flight background probe when uncached and outside cooldown.
    /// </summary>
    internal static bool IsAvailableCached
    {
        get
        {
            if (CachedBackend != CallNoiseReductionBackendKind.None)
                return true;

            StartBackgroundProbeIfNeeded();
            return false;
        }
    }

    internal static void StartBackgroundProbeIfNeeded()
        => _ = TryStartBackgroundProbe(out _);

    internal static CallNoiseProbeScheduleStatus TryStartBackgroundProbe(out long retryAfterMilliseconds)
    {
        retryAfterMilliseconds = 0;
        if (CachedBackend != CallNoiseReductionBackendKind.None)
            return CallNoiseProbeScheduleStatus.AlreadyResolved;

        var now = Environment.TickCount64;
        var lastFalse = Interlocked.Read(ref _lastFalseProbeTick);
        if (lastFalse != 0 && now - lastFalse < FalseProbeCooldownMilliseconds)
        {
            // Pad past timer quantization so a scheduled retry never lands inside cooldown.
            retryAfterMilliseconds = FalseProbeCooldownMilliseconds - (now - lastFalse) + 200;
            return CallNoiseProbeScheduleStatus.Cooldown;
        }

        int probeId;
        int? retryAttempt = null;
        lock (ProbeStateGate)
        {
            if (CachedBackend != CallNoiseReductionBackendKind.None)
                return CallNoiseProbeScheduleStatus.AlreadyResolved;

            if (_probeInFlight)
            {
                if (!ShouldAllowBackgroundProbeRetry(_probeStartedTick, now, _stuckProbeCount))
                    return CallNoiseProbeScheduleStatus.InFlight;

                _stuckProbeCount++;
                retryAttempt = _stuckProbeCount;
            }

            _probeInFlight = true;
            _probeStartedTick = now;
            probeId = ++_activeProbeId;
            _inFlightProbeId = probeId;
        }

        if (retryAttempt is { } attempt)
            AppLog.Info($"Previous call noise reduction probe appears stalled; starting bounded retry {attempt}/{MaxStuckBackgroundProbes}");

        _ = Task.Run(() =>
        {
            var resolved = false;
            try
            {
                resolved = ResolveBackend(probeId) != CallNoiseReductionBackendKind.None;
            }
            catch (Exception exception)
            {
                AppLog.Error("Background call noise reduction probe failed", exception);
            }
            finally
            {
                var isLatest = false;
                lock (ProbeStateGate)
                {
                    if (probeId == _inFlightProbeId)
                    {
                        _probeInFlight = false;
                        _probeStartedTick = 0;
                        _stuckProbeCount = 0;
                        isLatest = true;
                    }
                }

                if (isLatest && !resolved && CachedBackend == CallNoiseReductionBackendKind.None)
                    NotifyBackgroundProbeFailed();
            }
        });

        return CallNoiseProbeScheduleStatus.Started;
    }

    internal static CallNoiseReductionSelfTestProbe ProbeForSelfTest(bool publish = true)
    {
        if (publish)
        {
            lock (ProbeStateGate)
                _activeProbeId++;
        }

        var probeStateGen = StateCache.CaptureGeneration();
        var (realtekSupported, realtekEnabled, realtekSummary) = ProbeRealtekDiagnostics();
        var (elevocSupported, elevocEnabled, elevocSummary) = ProbeSenaryDiagnostics();
        var fresh = realtekSupported
            ? CallNoiseReductionBackendKind.RealtekCom
            : elevocSupported
                ? CallNoiseReductionBackendKind.SenaryElevocRpc
                : CallNoiseReductionBackendKind.None;
        bool? freshEnabled = realtekSupported
            ? realtekEnabled
            : elevocSupported
                ? elevocEnabled
                : null;
        var detail = $"realtek=({realtekSummary}); elevoc=({elevocSummary})";

        CallNoiseReductionBackendKind effective;
        bool? reportedEnabled;
        var notify = false;
        lock (Gate)
        {
            var cached = (CallNoiseReductionBackendKind)Volatile.Read(ref _cachedBackendRaw);
            effective = ReconcileSelfTestBackend(cached, fresh, out var replaceCache);
            if (!publish)
                return new CallNoiseReductionSelfTestProbe(effective, freshEnabled, detail);
            if (replaceCache)
            {
                Volatile.Write(ref _cachedBackendRaw, (int)fresh);
                Interlocked.Exchange(ref _lastFalseProbeTick, 0);
                AppLog.Info($"Call noise reduction backend selected: {BackendDisplayName(fresh)}");
                notify = true;
            }
            else if (fresh == CallNoiseReductionBackendKind.None)
            {
                Interlocked.Exchange(ref _lastFalseProbeTick, Environment.TickCount64);
                if (cached != CallNoiseReductionBackendKind.None)
                    detail = $"cached={BackendDisplayName(cached)} (re-probe failed); {detail}";
            }

            if (effective == fresh && freshEnabled is { } known)
                reportedEnabled = StateCache.TryCommitRead(probeStateGen, known) ? known : StateCache.CachedValue;
            else
                reportedEnabled = StateCache.CachedValue;
        }

        if (notify)
            NotifyBackendResolved();

        return new CallNoiseReductionSelfTestProbe(effective, reportedEnabled, detail);
    }

    /// <summary>Reads the live downlink noise reduction state from the active backend.</summary>
    internal static bool? Read()
        => ReadCoordinator.ReadOrCached(ReadCore, () => CachedEnabled);

    /// <summary>
    /// Awaits an in-flight read when one is already running or starts a single background read,
    /// so tray menu clicks with an unknown cached state do not race their own prefetch and no-op.
    /// </summary>
    internal static Task<bool?> ReadSharedAsync()
        => ReadCoordinator.ReadSharedAsync(ReadCore);

    private static bool? ReadCore()
    {
        var stateGen = StateCache.CaptureGeneration();
        var backend = ResolveBackend();
        var enabled = backend switch
        {
            CallNoiseReductionBackendKind.RealtekCom => ReadRealtek(),
            CallNoiseReductionBackendKind.SenaryElevocRpc => ReadSenary(),
            _ => null
        };

        return StateCache.TryCommitRead(stateGen, enabled) ? enabled : StateCache.CachedValue;
    }

    internal sealed class SingleFlightBoolReader
    {
        private readonly Lock _gate = new();
        private TaskCompletionSource<bool?>? _activeRead;
        private PendingRead? _pendingRead;

        private sealed record PendingRead(Func<bool?> Read, TaskCompletionSource<bool?> Completion);

        internal void Invalidate()
        {
            lock (_gate)
            {
                // Wake existing waiters with an unknown result, but keep the native read's slot
                // until the call returns. Invalidating it does not cancel COM or RPC.
                _activeRead?.TrySetResult(null);
                _pendingRead?.Completion.TrySetResult(null);
                _pendingRead = null;
            }
        }

        internal bool? ReadOrCached(Func<bool?> reader, Func<bool?> cachedFallback)
        {
            TaskCompletionSource<bool?> tcs;
            lock (_gate)
            {
                if (_activeRead is not null)
                    return cachedFallback();

                tcs = new TaskCompletionSource<bool?>(TaskCreationOptions.RunContinuationsAsynchronously);
                _activeRead = tcs;
            }

            return CompleteOwned(tcs, reader);
        }

        internal Task<bool?> ReadSharedAsync(Func<bool?> reader)
        {
            TaskCompletionSource<bool?> tcs;
            lock (_gate)
            {
                if (_activeRead is { } active)
                {
                    if (!active.Task.IsCompleted)
                        return active.Task;
                    // A newer sample must wait behind the invalidated native read. Only
                    // one follow-up can be queued, regardless of the number of refreshes.
                    _pendingRead ??= new PendingRead(reader, new(TaskCreationOptions.RunContinuationsAsynchronously));
                    return _pendingRead.Completion.Task;
                }

                tcs = new TaskCompletionSource<bool?>(TaskCreationOptions.RunContinuationsAsynchronously);
                _activeRead = tcs;
            }

            StartShared(reader, tcs);
            return tcs.Task;
        }

        private void StartShared(Func<bool?> reader, TaskCompletionSource<bool?> tcs)
        {
            try
            {
                _ = Task.Run(() =>
                {
                    try
                    {
                        CompleteOwned(tcs, reader);
                    }
                    catch (Exception exception)
                    {
                        AppLog.Error("Shared call noise reduction read failed", exception);
                    }
                });
            }
            catch (Exception exception)
            {
                tcs.TrySetException(exception);
                _ = tcs.Task.Exception;
                FinishOwned();
            }
        }

        private bool? CompleteOwned(TaskCompletionSource<bool?> tcs, Func<bool?> reader)
        {
            try
            {
                if (tcs.Task.IsCompleted)
                    return null;

                var value = reader();
                return tcs.TrySetResult(value) ? value : null;
            }
            catch (Exception exception)
            {
                if (!tcs.TrySetException(exception))
                {
                    AppLog.Error("Invalidated call noise reduction read failed", exception);
                    return null;
                }
                // Mark observed in case a fire-and-forget caller never awaits the shared task;
                // awaiting callers still receive the faulted exception.
                _ = tcs.Task.Exception;
                throw;
            }
            finally
            {
                FinishOwned();
            }
        }

        private void FinishOwned()
        {
            PendingRead? next;
            lock (_gate)
            {
                next = _pendingRead;
                _pendingRead = null;
                _activeRead = next?.Completion;
            }

            if (next is not null)
                StartShared(next.Read, next.Completion);
        }
    }

    /// <summary>Writes the downlink noise reduction state in user mode and verifies readback.</summary>
    internal static CallNoiseReductionWriteStatus WriteDirect(bool enabled)
    {
        var backend = ResolveBackend();
        // Invalidate in-flight reads before issuing the hardware write so stale reads cannot
        // overwrite the cache or be handed out by ReadSharedAsync after this write starts.
        ReadCoordinator.Invalidate();
        StateCache.BeginWrite();

        var status = backend switch
        {
            CallNoiseReductionBackendKind.RealtekCom => WriteRealtek(enabled),
            CallNoiseReductionBackendKind.SenaryElevocRpc => WriteSenary(enabled),
            _ => CallNoiseReductionWriteStatus.Unsupported
        };

        if (status == CallNoiseReductionWriteStatus.Applied)
        {
            StateCache.CommitWrite(enabled);
            MirrorPcManagerCallNoiseStatusIfKeyExists(enabled);
        }
        else if (status == CallNoiseReductionWriteStatus.Unsupported)
        {
            StateCache.CommitWrite(null);
        }

        return status;
    }

    /// <summary>
    /// Replays the user's preferred state across active supported render endpoints after an
    /// audio output device change, skipping endpoints that already match. Returns <c>null</c>
    /// when no backend is cached, no endpoint needed updating, or no endpoint supports it.
    /// </summary>
    internal static CallNoiseReductionWriteStatus? SyncPreferredState(bool target)
    {
        var backend = CachedBackend;
        if (backend == CallNoiseReductionBackendKind.None)
            return null;

        ReadCoordinator.Invalidate();
        var stateGen = StateCache.BeginWrite();

        var result = backend switch
        {
            CallNoiseReductionBackendKind.RealtekCom => SyncRealtekPreferred(target, stateGen),
            CallNoiseReductionBackendKind.SenaryElevocRpc => SyncSenaryPreferred(target, stateGen),
            _ => null
        };

        if (result == CallNoiseReductionWriteStatus.Applied)
            StateCache.CommitWrite(target);

        return result;
    }

    internal static bool ShouldMirrorPcManagerCallNoiseStatus(bool subKeyExists, CallNoiseReductionWriteStatus status)
        => subKeyExists && status == CallNoiseReductionWriteStatus.Applied;

    private static void MirrorPcManagerCallNoiseStatusIfKeyExists(bool enabled)
    {
        try
        {
            // Never create PC Manager's key on systems where it is absent or uninstalled.
            using var key = Registry.CurrentUser.OpenSubKey(PcManagerSmartAudioKeyPath, writable: true);
            if (!ShouldMirrorPcManagerCallNoiseStatus(key is not null, CallNoiseReductionWriteStatus.Applied))
                return;

            key!.SetValue(PcManagerCallNoiseStatusValue, enabled ? 1 : 0, RegistryValueKind.DWord);
        }
        catch (Exception exception)
        {
            AppLog.Info($"Could not mirror CallNoiseStatus to PC Manager registry key: {exception.Message}");
        }
    }

    // --- Pure Senary Elevoc downlink protocol helpers (covered by verify.ps1) ---

    internal static string BuildCheckDeviceSupportRequest(string endpointId)
        => JsonSerializer.Serialize(new { request = "CheckDeviceSupport", endpoint = endpointId });

    internal static string BuildGetGlobalFunctionsRequest()
        => JsonSerializer.Serialize(new { request = "GetFunctions" });

    internal static string BuildGetDeviceTypeRequest(string endpointId)
        => JsonSerializer.Serialize(new { request = "GetDeviceType", endpoint = endpointId });

    internal static string BuildGetDownlinkModeRequest(string endpointId)
        => JsonSerializer.Serialize(new { request = "GetMode", link = "app_downlink", endpoint = endpointId });

    internal static string BuildSetDownlinkModeRequest(string endpointId, bool enabled)
        => JsonSerializer.Serialize(new
        {
            request = "SetMode",
            link = "downlink",
            mode = enabled ? "enable" : "disable",
            CALLER = "SDK",
            endpoint = endpointId
        });

    /// <summary>
    /// Parses <c>Content.is_supported</c> from <c>CheckDeviceSupport</c>. Matches
    /// <c>SenaryInterface.dll</c> (`nlohmann::json::value_t::boolean == 4`): fails closed for
    /// missing or non-boolean fields.
    /// </summary>
    private static bool TryGetContentObject(JsonDocument document, out JsonElement content)
    {
        content = default;
        return document.RootElement.ValueKind == JsonValueKind.Object
               && document.RootElement.TryGetProperty("Content", out content)
               && content.ValueKind == JsonValueKind.Object;
    }

    internal static bool TryParseDeviceSupported(string? json, out bool isSupported)
    {
        isSupported = false;
        if (string.IsNullOrWhiteSpace(json))
            return false;

        try
        {
            using var document = JsonDocument.Parse(json);
            if (!TryGetContentObject(document, out var content))
                return false;

            if (!content.TryGetProperty("is_supported", out var supported))
                return false;

            if (supported.ValueKind == JsonValueKind.True)
            {
                isSupported = true;
                return true;
            }

            if (supported.ValueKind == JsonValueKind.False)
            {
                isSupported = false;
                return true;
            }

            return false;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    internal static bool TryParseSupportsDownlink(string? json, out DownlinkSupportQuery result)
    {
        result = DownlinkSupportQuery.MissingOrEmpty;
        if (string.IsNullOrWhiteSpace(json))
            return false;

        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return false;

            if (!document.RootElement.TryGetProperty("Content", out var content)
                || content.ValueKind != JsonValueKind.Object)
                return true;

            if (!content.TryGetProperty("supported_functions", out var functions)
                || functions.ValueKind != JsonValueKind.Array)
                return true;

            var count = 0;
            foreach (var item in functions.EnumerateArray())
            {
                count++;
                if (item.ValueKind == JsonValueKind.String
                    && string.Equals(item.GetString(), "downlink", StringComparison.OrdinalIgnoreCase))
                {
                    result = DownlinkSupportQuery.ContainsDownlink;
                    return true;
                }
            }

            result = count == 0 ? DownlinkSupportQuery.MissingOrEmpty : DownlinkSupportQuery.ExplicitlyAbsent;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    internal static DownlinkSupportQuery ParseSupportsDownlink(string? json)
    {
        _ = TryParseSupportsDownlink(json, out var result);
        return result;
    }

    internal static bool TryParseConnectionTypePayload(string? json, out string? connectionType)
    {
        connectionType = null;
        if (string.IsNullOrWhiteSpace(json))
            return false;

        try
        {
            using var document = JsonDocument.Parse(json);
            if (!TryGetContentObject(document, out var content))
                return false;

            if (!content.TryGetProperty("connection_type", out var typeElement)
                || typeElement.ValueKind == JsonValueKind.Null)
                return true;

            if (typeElement.ValueKind != JsonValueKind.String)
                return false;

            connectionType = typeElement.GetString();
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    internal static string? TryParseConnectionType(string? json)
        => TryParseConnectionTypePayload(json, out var connectionType) ? connectionType : null;

    /// <summary>
    /// Matches <c>SenaryInterface.dll::QuerySupportedByEndpoint</c>: only falls back to global
    /// <c>GetFunctions</c> when <c>GetFunctionsByEndpoint</c> was missing/empty and the endpoint
    /// type is empty, <c>"unknown"</c>, or <c>"3.5mm"</c> (never for explicit USB/Bluetooth lists).
    /// </summary>
    internal static bool ShouldFallbackToGlobalFunctions(DownlinkSupportQuery endpointResult, string? connectionType)
    {
        if (endpointResult != DownlinkSupportQuery.MissingOrEmpty)
            return false;

        return string.IsNullOrWhiteSpace(connectionType)
               || string.Equals(connectionType, "unknown", StringComparison.OrdinalIgnoreCase)
               || string.Equals(connectionType, "3.5mm", StringComparison.OrdinalIgnoreCase);
    }

    internal static SenaryEndpointSupportStatus ClassifyCheckDeviceSupport(
        bool callSucceeded,
        string? supportJson,
        int callStatus,
        out int resultStatus)
    {
        if (!callSucceeded)
        {
            resultStatus = callStatus;
            return SenaryEndpointSupportStatus.Failed;
        }

        if (!TryParseDeviceSupported(supportJson, out var isSupported))
        {
            // Keep RPC success distinct from an explicit false flag so malformed responses
            // report Failed instead of Unsupported and clearing the cached toggle state.
            resultStatus = LocalRpcClient.RpcSuccess;
            return SenaryEndpointSupportStatus.Failed;
        }

        resultStatus = LocalRpcClient.RpcSuccess;
        return isSupported
            ? SenaryEndpointSupportStatus.Supported
            : SenaryEndpointSupportStatus.Unsupported;
    }

    internal static SenaryEndpointSupportStatus ClassifySenaryDownlinkSupport(
        bool endpointCallSucceeded,
        string? endpointFunctionsJson,
        Func<(bool CallOk, string? ConnectionType, int RpcStatus)> readConnectionType,
        Func<(bool CallOk, DownlinkSupportQuery Query, int RpcStatus)> readGlobalFunctions,
        out DownlinkSupportQuery endpointResult,
        out int resultStatus)
    {
        resultStatus = LocalRpcClient.RpcSuccess;
        endpointResult = endpointCallSucceeded
            ? ParseSupportsDownlink(endpointFunctionsJson)
            : DownlinkSupportQuery.MissingOrEmpty;

        if (endpointResult == DownlinkSupportQuery.ContainsDownlink)
            return SenaryEndpointSupportStatus.Supported;

        if (endpointResult == DownlinkSupportQuery.ExplicitlyAbsent)
            return SenaryEndpointSupportStatus.Unsupported;

        var typeResult = readConnectionType();
        if (!typeResult.CallOk)
        {
            // Keep unverified endpoints out of global fallback so USB/Bluetooth limits cannot be bypassed.
            resultStatus = typeResult.RpcStatus;
            return SenaryEndpointSupportStatus.Failed;
        }

        if (!ShouldFallbackToGlobalFunctions(endpointResult, typeResult.ConnectionType))
            return SenaryEndpointSupportStatus.Unsupported;

        var globalResult = readGlobalFunctions();
        if (!globalResult.CallOk)
        {
            resultStatus = globalResult.RpcStatus;
            return SenaryEndpointSupportStatus.Failed;
        }

        return globalResult.Query == DownlinkSupportQuery.ContainsDownlink
            ? SenaryEndpointSupportStatus.Supported
            : SenaryEndpointSupportStatus.Unsupported;
    }

    /// <summary>
    /// Matches <c>SenaryInterface.dll::QuerySupportedByEndpoint</c>: treats a failed or empty
    /// <c>GetFunctionsByEndpoint</c> call as an empty endpoint list and conditionally falls back
    /// to global <c>GetFunctions</c> for empty, <c>"unknown"</c>, or <c>"3.5mm"</c> devices.
    /// </summary>
    internal static bool ResolveSenaryDownlinkSupport(
        bool endpointCallSucceeded,
        string? endpointFunctionsJson,
        Func<string?> readConnectionType,
        Func<DownlinkSupportQuery> readGlobalFunctions,
        out DownlinkSupportQuery endpointResult)
        => ClassifySenaryDownlinkSupport(
               endpointCallSucceeded,
               endpointFunctionsJson,
               () => (true, readConnectionType(), LocalRpcClient.RpcSuccess),
               () => (true, readGlobalFunctions(), LocalRpcClient.RpcSuccess),
               out endpointResult,
               out _)
           == SenaryEndpointSupportStatus.Supported;

    internal static CallNoiseReductionWriteStatus EvaluateRealtekWriteOutcome(
        bool defaultFailed,
        int appliedCount,
        int failedCount)
    {
        if (defaultFailed)
            return CallNoiseReductionWriteStatus.Failed;

        if (appliedCount > 0)
            return CallNoiseReductionWriteStatus.Applied;

        return failedCount > 0
            ? CallNoiseReductionWriteStatus.Failed
            : CallNoiseReductionWriteStatus.Unsupported;
    }

    internal static CallNoiseReductionWriteStatus EvaluateSenaryWriteOutcome(int appliedCount, int failedCount)
    {
        if (appliedCount > 0)
            return CallNoiseReductionWriteStatus.Applied;

        return failedCount > 0
            ? CallNoiseReductionWriteStatus.Failed
            : CallNoiseReductionWriteStatus.Unsupported;
    }

    internal static bool TryParseDownlinkEnabled(string? json, out bool enabled)
    {
        enabled = false;
        if (string.IsNullOrWhiteSpace(json))
            return false;

        try
        {
            using var document = JsonDocument.Parse(json);
            if (!TryGetContentObject(document, out var content))
                return false;

            if (!content.TryGetProperty("mode", out var modeElement)
                || modeElement.ValueKind != JsonValueKind.String)
                return false;

            var value = modeElement.GetString();
            if (string.Equals(value, "enable", StringComparison.OrdinalIgnoreCase))
            {
                enabled = true;
                return true;
            }

            // Accept common disabled/unset values returned by older Elevoc drivers while still
            // rejecting unrelated uplink mode names and unexpected error strings.
            if (string.IsNullOrWhiteSpace(value)
                || string.Equals(value, "disable", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "off", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "default", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "none", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "close", StringComparison.OrdinalIgnoreCase))
            {
                enabled = false;
                return true;
            }

            return false;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    // --- Backend resolution ---

    private static CallNoiseReductionBackendKind ResolveBackend(int probeId = 0)
    {
        lock (Gate)
        {
            var cached = (CallNoiseReductionBackendKind)Volatile.Read(ref _cachedBackendRaw);
            if (cached != CallNoiseReductionBackendKind.None)
                return cached;

            var lastFalse = Interlocked.Read(ref _lastFalseProbeTick);
            if (lastFalse != 0
                && Environment.TickCount64 - lastFalse < FalseProbeCooldownMilliseconds)
                return CallNoiseReductionBackendKind.None;
        }

        var probeStateGen = StateCache.CaptureGeneration();
        var (detected, detectedEnabled) = ProbeBackends();
        var newlyResolved = false;
        CallNoiseReductionBackendKind result;
        lock (Gate)
        {
            var cached = (CallNoiseReductionBackendKind)Volatile.Read(ref _cachedBackendRaw);
            var activeProbeId = Volatile.Read(ref _activeProbeId);
            if (cached != CallNoiseReductionBackendKind.None)
            {
                result = cached;
            }
            else if (!ShouldAcceptProbeResult(probeId, activeProbeId, cached))
            {
                result = cached;
            }
            else if (detected != CallNoiseReductionBackendKind.None)
            {
                Volatile.Write(ref _cachedBackendRaw, (int)detected);
                if (detectedEnabled is { } known)
                    StateCache.TryCommitRead(probeStateGen, known);
                Interlocked.Exchange(ref _lastFalseProbeTick, 0);
                AppLog.Info($"Call noise reduction backend selected: {BackendDisplayName(detected)}");
                result = detected;
                newlyResolved = true;
            }
            else
            {
                Interlocked.Exchange(ref _lastFalseProbeTick, Environment.TickCount64);
                result = CallNoiseReductionBackendKind.None;
            }
        }

        if (newlyResolved)
            NotifyBackendResolved();

        return result;
    }

    private static void NotifyBackendResolved()
    {
        if (BackendResolved is not { } handlers)
            return;

        foreach (var handler in handlers.GetInvocationList())
        {
            try
            {
                ((Action)handler)();
            }
            catch (Exception exception)
            {
                AppLog.Error("Call noise reduction availability handler failed", exception);
            }
        }
    }

    private static void NotifyBackgroundProbeFailed()
    {
        if (BackgroundProbeFailed is not { } handlers)
            return;

        foreach (var handler in handlers.GetInvocationList())
        {
            try
            {
                ((Action)handler)();
            }
            catch (Exception exception)
            {
                AppLog.Error("Call noise reduction probe-failure handler failed", exception);
            }
        }
    }

    private static (CallNoiseReductionBackendKind Backend, bool? Enabled) ProbeBackends()
    {
        var realtek = ProbeRealtekDiagnostics();
        if (realtek.Supported)
            return (CallNoiseReductionBackendKind.RealtekCom, realtek.Enabled);

        var elevoc = ProbeSenaryDiagnostics();
        if (elevoc.Supported)
            return (CallNoiseReductionBackendKind.SenaryElevocRpc, elevoc.Enabled);

        return (CallNoiseReductionBackendKind.None, null);
    }

    // --- Realtek COM backend (0x10000225 / 0x10000226 / 0x10000227) ---

    private static (bool Supported, bool? Enabled, string Summary) ProbeRealtekDiagnostics()
    {
        try
        {
            if (!MicrophoneSceneController.IsRealtekServiceRegistered())
                return (false, null, "clsid absent");

            var (endpoints, _) = ActiveRenderEndpoints();
            if (endpoints.Count == 0)
                return (false, null, "no active render endpoint");

            using var client = MicrophoneSceneController.OpenRealtekService();
            if (client is null)
                return (false, null, "service unavailable or access denied");

            var anySupportFlag = false;
            foreach (var endpointId in endpoints)
            {
                if (!client.SupportsCallNoiseReduction(endpointId))
                    continue;

                anySupportFlag = true;
                if (client.TryGetCallNoiseReduction(endpointId, out var enabled))
                    return (true, enabled, $"ok, enabled={enabled}");
            }

            return anySupportFlag
                ? (false, null, "0x10000225 ok but 0x10000226 failed")
                : (false, null, "no supported render endpoint");
        }
        catch (Exception exception)
        {
            return (false, null, $"probe error ({exception.Message})");
        }
    }

    private static bool? ReadRealtek()
    {
        try
        {
            using var client = MicrophoneSceneController.OpenRealtekService();
            if (client is null)
                return null;

            var (endpoints, _) = ActiveRenderEndpoints();
            foreach (var endpointId in endpoints)
            {
                if (!client.SupportsCallNoiseReduction(endpointId))
                    continue;

                if (client.TryGetCallNoiseReduction(endpointId, out var enabled))
                    return enabled;
            }

            return null;
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not read Realtek call noise reduction state", exception);
            return null;
        }
    }

    private static CallNoiseReductionWriteStatus WriteRealtek(bool enabled)
    {
        try
        {
            using var client = MicrophoneSceneController.OpenRealtekService();
            if (client is null)
                return CallNoiseReductionWriteStatus.Failed;

            // Mirror PC Manager: write the default multimedia endpoint first (failing fast if it
            // rejects the write), then best-effort sync secondary supported render endpoints.
            var (endpoints, defaultEndpointId) = ActiveRenderEndpoints();
            var appliedCount = 0;
            var failedCount = 0;
            var defaultFailed = false;
            foreach (var endpointId in endpoints)
            {
                if (!client.SupportsCallNoiseReduction(endpointId))
                    continue;

                var isDefault = defaultEndpointId is not null
                                && string.Equals(endpointId, defaultEndpointId, StringComparison.OrdinalIgnoreCase);

                if (!client.TrySetCallNoiseReduction(endpointId, enabled))
                {
                    AppLog.Error($"Realtek call noise reduction write failed on {endpointId} (default={isDefault}, target={enabled})");
                    failedCount++;
                    if (isDefault)
                    {
                        defaultFailed = true;
                        break;
                    }
                    continue;
                }

                if (!client.TryGetCallNoiseReduction(endpointId, out var readback) || readback != enabled)
                {
                    AppLog.Error($"Realtek call noise reduction readback mismatch on {endpointId} (default={isDefault}): expected {enabled}, got {readback}");
                    failedCount++;
                    if (isDefault)
                    {
                        defaultFailed = true;
                        break;
                    }
                    continue;
                }

                appliedCount++;
            }

            if (failedCount > 0 && appliedCount > 0)
                AppLog.Info($"Realtek call noise reduction secondary sync warnings (target={enabled}): applied={appliedCount}, failed={failedCount}");

            return EvaluateRealtekWriteOutcome(defaultFailed, appliedCount, failedCount);
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not set Realtek call noise reduction to {enabled}", exception);
            return CallNoiseReductionWriteStatus.Failed;
        }
    }

    private static CallNoiseReductionWriteStatus? SyncRealtekPreferred(bool target, long stateGen)
    {
        try
        {
            using var client = MicrophoneSceneController.OpenRealtekService();
            if (client is null)
                return CallNoiseReductionWriteStatus.Failed;

            var (endpoints, defaultEndpointId) = ActiveRenderEndpoints();
            var appliedCount = 0;
            var failedCount = 0;
            var defaultFailed = false;
            var alreadyMatched = 0;
            foreach (var endpointId in endpoints)
            {
                if (!client.SupportsCallNoiseReduction(endpointId))
                    continue;

                if (client.TryGetCallNoiseReduction(endpointId, out var current) && current == target)
                {
                    alreadyMatched++;
                    continue;
                }

                var isDefault = defaultEndpointId is not null
                                && string.Equals(endpointId, defaultEndpointId, StringComparison.OrdinalIgnoreCase);

                if (!client.TrySetCallNoiseReduction(endpointId, target)
                    || !client.TryGetCallNoiseReduction(endpointId, out var readback)
                    || readback != target)
                {
                    AppLog.Error($"Realtek call noise reduction device-change sync failed on {endpointId} (default={isDefault}, target={target})");
                    failedCount++;
                    if (isDefault)
                    {
                        defaultFailed = true;
                        break;
                    }
                    continue;
                }

                appliedCount++;
            }

            if (appliedCount == 0 && failedCount == 0)
            {
                if (alreadyMatched > 0)
                    StateCache.TryCommitRead(stateGen, target);
                return null;
            }

            if (appliedCount > 0)
                AppLog.Info($"Realtek call noise reduction synced after device change (target={target}): applied={appliedCount}, failed={failedCount}");

            return EvaluateRealtekWriteOutcome(defaultFailed, appliedCount, failedCount);
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not sync Realtek call noise reduction to {target}", exception);
            return CallNoiseReductionWriteStatus.Failed;
        }
    }

    // --- Senary Elevoc downlink backend (ElevocRpcEndpoint, Proc 0 JSON-over-RPC) ---

    private static (bool Supported, bool? Enabled, string Summary) ProbeSenaryDiagnostics()
    {
        try
        {
            var algoType = SenaryElevocRpc.ReadApoAlgoType();
            if (algoType != 1)
                return (false, null, $"APOAlgoType={algoType?.ToString() ?? "absent"}");

            if (!SenaryElevocRpc.TryOpenBinding(out var binding, out var bindStatus))
                return (false, null, $"APOAlgoType=1, bind failed (status {bindStatus})");

            try
            {
                var listenStatus = LocalRpcClient.CheckServerListening(binding);
                if (listenStatus != LocalRpcClient.RpcSuccess && listenStatus != LocalRpcClient.RpcAccessDenied)
                    return (false, null, $"APOAlgoType=1, server offline (status {listenStatus})");

                var (endpoints, _) = ActiveRenderEndpoints();
                if (endpoints.Count == 0)
                    return (false, null, "APOAlgoType=1, no active render endpoint");

                var globalQueryResult = (DownlinkSupportQuery?)null;
                var sawDownlinkSupport = false;
                var sawSupportFailure = false;
                var lastRpcError = LocalRpcClient.RpcSuccess;
                foreach (var endpointId in endpoints)
                {
                    var support = SupportsSenaryDownlink(binding, endpointId, ref globalQueryResult, out var rpcStatus);
                    if (support != SenaryEndpointSupportStatus.Supported)
                    {
                        if (support == SenaryEndpointSupportStatus.Failed)
                            sawSupportFailure = true;
                        if (rpcStatus != LocalRpcClient.RpcSuccess)
                            lastRpcError = rpcStatus;
                        continue;
                    }

                    sawDownlinkSupport = true;
                    if (TryReadSenaryDownlink(binding, endpointId, out var enabled, out var getStatus))
                        return (true, enabled, $"APOAlgoType=1, downlink ready (enabled={enabled})");

                    if (getStatus != LocalRpcClient.RpcSuccess)
                        lastRpcError = getStatus;
                }

                if (sawDownlinkSupport)
                    return (false, null, lastRpcError != LocalRpcClient.RpcSuccess
                        ? $"APOAlgoType=1, downlink read failed (status {lastRpcError})"
                        : "APOAlgoType=1, downlink mode unreadable");

                if (sawSupportFailure)
                    return (false, null, lastRpcError != LocalRpcClient.RpcSuccess
                        ? $"APOAlgoType=1, RPC status {lastRpcError}"
                        : "APOAlgoType=1, invalid support response");

                return (false, null, "APOAlgoType=1, no downlink endpoint");
            }
            finally
            {
                LocalRpcClient.FreeBinding(ref binding);
            }
        }
        catch (Exception exception)
        {
            return (false, null, $"probe error ({exception.Message})");
        }
    }

    private static bool? ReadSenary()
    {
        if (SenaryElevocRpc.ReadApoAlgoType() != 1)
            return null;

        if (!SenaryElevocRpc.TryOpenBinding(out var binding, out _))
            return null;

        try
        {
            var listenStatus = LocalRpcClient.CheckServerListening(binding);
            if (listenStatus != LocalRpcClient.RpcSuccess && listenStatus != LocalRpcClient.RpcAccessDenied)
                return null;

            DownlinkSupportQuery? globalQueryResult = null;
            var (endpoints, _) = ActiveRenderEndpoints();
            foreach (var endpointId in endpoints)
            {
                if (SupportsSenaryDownlink(binding, endpointId, ref globalQueryResult, out _) != SenaryEndpointSupportStatus.Supported)
                    continue;

                if (TryReadSenaryDownlink(binding, endpointId, out var enabled, out _))
                    return enabled;
            }

            return null;
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not read Elevoc RPC call noise reduction state", exception);
            return null;
        }
        finally
        {
            LocalRpcClient.FreeBinding(ref binding);
        }
    }

    private static CallNoiseReductionWriteStatus WriteSenary(bool enabled)
    {
        if (SenaryElevocRpc.ReadApoAlgoType() != 1)
            return CallNoiseReductionWriteStatus.Unsupported;

        if (!SenaryElevocRpc.TryOpenBinding(out var binding, out var bindStatus))
        {
            AppLog.Error($"Elevoc RPC binding failed for call noise reduction with status {bindStatus}");
            return CallNoiseReductionWriteStatus.Failed;
        }

        try
        {
            var listenStatus = LocalRpcClient.CheckServerListening(binding);
            if (listenStatus != LocalRpcClient.RpcSuccess && listenStatus != LocalRpcClient.RpcAccessDenied)
            {
                AppLog.Error($"Elevoc RPC server is not listening (status {listenStatus})");
                return CallNoiseReductionWriteStatus.Failed;
            }

            // Match PC Manager SenaryAudioAlgInterfaceImp::SetCallNoiseReductionEnable (0x15800):
            // iterate all supported active render endpoints and succeed if at least one applies.
            var appliedCount = 0;
            var failedCount = 0;
            DownlinkSupportQuery? globalQueryResult = null;
            var (endpoints, _) = ActiveRenderEndpoints();
            foreach (var endpointId in endpoints)
            {
                var support = SupportsSenaryDownlink(binding, endpointId, ref globalQueryResult, out var supportStatus);
                if (support == SenaryEndpointSupportStatus.Unsupported)
                    continue;
                if (support == SenaryEndpointSupportStatus.Failed)
                {
                    AppLog.Error($"Elevoc RPC downlink support check failed on {endpointId} (status {supportStatus})");
                    failedCount++;
                    continue;
                }

                var request = BuildSetDownlinkModeRequest(endpointId, enabled);
                if (!SenaryElevocRpc.TryCallJson(binding, request, out var setResp, out var setStatus))
                {
                    AppLog.Error($"Elevoc RPC SetMode(downlink) failed on {endpointId} (status {setStatus}): {SenaryElevocRpc.FormatLogSnippet(setResp)}");
                    failedCount++;
                    continue;
                }

                if (!TryReadSenaryDownlink(binding, endpointId, out var readback, out var getStatus) || readback != enabled)
                {
                    AppLog.Error(
                        $"Elevoc RPC downlink readback mismatch on {endpointId}: expected {enabled}, " +
                        $"status {getStatus}, setResp={SenaryElevocRpc.FormatLogSnippet(setResp)}");
                    failedCount++;
                    continue;
                }

                appliedCount++;
            }

            if (failedCount > 0 && appliedCount > 0)
                AppLog.Info($"Elevoc RPC downlink secondary sync warnings (target={enabled}): applied={appliedCount}, failed={failedCount}");

            return EvaluateSenaryWriteOutcome(appliedCount, failedCount);
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not set Elevoc RPC call noise reduction to {enabled}", exception);
            return CallNoiseReductionWriteStatus.Failed;
        }
        finally
        {
            LocalRpcClient.FreeBinding(ref binding);
        }
    }

    private static CallNoiseReductionWriteStatus? SyncSenaryPreferred(bool target, long stateGen)
    {
        if (SenaryElevocRpc.ReadApoAlgoType() != 1)
            return null;

        if (!SenaryElevocRpc.TryOpenBinding(out var binding, out _))
            return CallNoiseReductionWriteStatus.Failed;

        try
        {
            var listenStatus = LocalRpcClient.CheckServerListening(binding);
            if (listenStatus != LocalRpcClient.RpcSuccess && listenStatus != LocalRpcClient.RpcAccessDenied)
                return CallNoiseReductionWriteStatus.Failed;

            var appliedCount = 0;
            var failedCount = 0;
            var alreadyMatched = 0;
            DownlinkSupportQuery? globalQueryResult = null;
            var (endpoints, _) = ActiveRenderEndpoints();
            foreach (var endpointId in endpoints)
            {
                var support = SupportsSenaryDownlink(binding, endpointId, ref globalQueryResult, out var supportStatus);
                if (support == SenaryEndpointSupportStatus.Unsupported)
                    continue;
                if (support == SenaryEndpointSupportStatus.Failed)
                {
                    AppLog.Error($"Elevoc RPC downlink support check failed during device-change sync on {endpointId} (status {supportStatus})");
                    failedCount++;
                    continue;
                }

                if (TryReadSenaryDownlink(binding, endpointId, out var current, out _) && current == target)
                {
                    alreadyMatched++;
                    continue;
                }

                var request = BuildSetDownlinkModeRequest(endpointId, target);
                if (!SenaryElevocRpc.TryCallJson(binding, request, out var setResp, out var setStatus)
                    || !TryReadSenaryDownlink(binding, endpointId, out var readback, out var getStatus)
                    || readback != target)
                {
                    AppLog.Error($"Elevoc RPC downlink device-change sync failed on {endpointId} (target={target}, setStatus={setStatus}): {SenaryElevocRpc.FormatLogSnippet(setResp)}");
                    failedCount++;
                    continue;
                }

                appliedCount++;
            }

            if (appliedCount == 0 && failedCount == 0)
            {
                if (alreadyMatched > 0)
                    StateCache.TryCommitRead(stateGen, target);
                return null;
            }

            if (appliedCount > 0)
                AppLog.Info($"Elevoc RPC downlink synced after device change (target={target}): applied={appliedCount}, failed={failedCount}");

            return EvaluateSenaryWriteOutcome(appliedCount, failedCount);
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not sync Elevoc RPC call noise reduction to {target}", exception);
            return CallNoiseReductionWriteStatus.Failed;
        }
        finally
        {
            LocalRpcClient.FreeBinding(ref binding);
        }
    }

    private static SenaryEndpointSupportStatus SupportsSenaryDownlink(
        IntPtr binding,
        string endpointId,
        ref DownlinkSupportQuery? globalQueryResult,
        out int rpcStatus)
    {
        var checkOk = SenaryElevocRpc.TryCallJson(
            binding, BuildCheckDeviceSupportRequest(endpointId), out var supportJson, out var checkStatus);
        var checkResult = ClassifyCheckDeviceSupport(checkOk, supportJson, checkStatus, out rpcStatus);
        if (checkResult != SenaryEndpointSupportStatus.Supported)
            return checkResult;

        var endpointCallOk = SenaryElevocRpc.TryCallJson(
            binding, SenaryElevocRpc.BuildGetFunctionsRequest(endpointId), out var fnJson, out _);

        var cachedGlobal = globalQueryResult;
        var support = ClassifySenaryDownlinkSupport(
            endpointCallOk,
            fnJson,
            () =>
            {
                var ok = SenaryElevocRpc.TryCallJson(binding, BuildGetDeviceTypeRequest(endpointId), out var typeJson, out var typeStatus);
                if (!ok)
                    return (false, null, typeStatus);
                return TryParseConnectionTypePayload(typeJson, out var connectionType)
                    ? (true, connectionType, LocalRpcClient.RpcSuccess)
                    : (false, null, LocalRpcClient.RpcSuccess);
            },
            () =>
            {
                if (cachedGlobal is { } existing)
                    return (true, existing, LocalRpcClient.RpcSuccess);

                if (SenaryElevocRpc.TryCallJson(binding, BuildGetGlobalFunctionsRequest(), out var globalJson, out var globalStatus))
                {
                    if (!TryParseSupportsDownlink(globalJson, out var parsed))
                        return (false, DownlinkSupportQuery.MissingOrEmpty, LocalRpcClient.RpcSuccess);

                    cachedGlobal = parsed;
                    return (true, parsed, LocalRpcClient.RpcSuccess);
                }

                // Do not cache transient RPC failures as ExplicitlyAbsent so later endpoints
                // in the same loop can still query global functions.
                return (false, DownlinkSupportQuery.MissingOrEmpty, globalStatus);
            },
            out _,
            out rpcStatus);

        globalQueryResult = cachedGlobal;
        return support;
    }

    private static bool TryReadSenaryDownlink(IntPtr binding, string endpointId, out bool enabled, out int status)
    {
        enabled = false;
        if (!SenaryElevocRpc.TryCallJson(binding, BuildGetDownlinkModeRequest(endpointId), out var modeJson, out status))
            return false;

        return TryParseDownlinkEnabled(modeJson, out enabled);
    }

    // --- Core Audio active render endpoint enumeration (default multimedia first) ---

    private static (List<string> Endpoints, string? DefaultEndpointId) ActiveRenderEndpoints()
    {
        var ids = new List<string>();
        string? defaultEndpointId = null;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var enumerator = CoreAudio.CreateEnumerator();
        try
        {
            if (enumerator.GetDefaultAudioEndpoint(CoreAudio.DataFlowRender, CoreAudio.RoleMultimedia, out var defaultDevice) == 0
                && defaultDevice is not null)
            {
                try
                {
                    if (defaultDevice.GetId(out var defaultId) == 0
                        && !string.IsNullOrEmpty(defaultId)
                        && seen.Add(defaultId))
                    {
                        defaultEndpointId = defaultId;
                        ids.Add(defaultId);
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(defaultDevice);
                }
            }

            if (enumerator.EnumAudioEndpoints(CoreAudio.DataFlowRender, CoreAudio.DeviceStateActive, out var list) != 0
                || list == IntPtr.Zero)
                return (ids, defaultEndpointId);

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
                        if (device.GetId(out var id) == 0
                            && !string.IsNullOrEmpty(id)
                            && seen.Add(id))
                        {
                            ids.Add(id);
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

        return (ids, defaultEndpointId);
    }
}
