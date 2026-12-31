using System.Buffers.Binary;
using System.ServiceProcess;

namespace HonorMagicBookHelper;

internal enum SpeakerWriteStatus
{
    Applied,
    NeedsElevation,
    Unsupported,
    Failed
}

/// <summary>How a single DTS:X Ultra probe observed the backend.</summary>
internal enum DtsProbeOutcome
{
    /// <summary>Service reachable and operating mode is 0..8.</summary>
    Ready,
    /// <summary>Service exists, but RPC denied user-mode access; a privileged write can succeed.</summary>
    NeedsElevation,
    /// <summary>Service exists but is not running (stopped/paused/pending).</summary>
    ServiceStopped,
    /// <summary>Service is not installed; no probe retry is scheduled.</summary>
    ServiceAbsent,
    /// <summary>Mode above 8 (unlicensed/not ready), treated as unsupported until it changes.</summary>
    NotReady,
    /// <summary>Temporary RPC/exception failure; keep the last confirmed availability/profile.</summary>
    TransientFailure
}

/// <summary>Result of a synchronous DTS:X Ultra probe.</summary>
internal readonly record struct DtsProbeResult(
    bool Available,
    bool NeedsElevation,
    AudioProfile? Profile,
    string Summary)
{
    internal bool Supported => Available;
}

/// <summary>Cacheable availability snapshot, kept pure so transitions can be regression-tested.</summary>
internal readonly record struct DtsAvailabilityState(
    bool ServiceAbsent,
    bool Ready,
    bool NeedsElevation,
    AudioProfile? Profile,
    string Summary,
    long LastFalseProbeTick)
{
    internal static DtsAvailabilityState Initial { get; } =
        new(false, false, false, null, "unprobed", 0);

    internal bool Available => Ready || NeedsElevation;
}

/// <summary>
/// Switches speaker presets through DTS:X Ultra's local RPC service (<c>DtsApo4Service</c>,
/// <c>ncalrpc</c> endpoint <c>DtsApoControllerRpcEndpoint</c>, interface
/// <c>ebfbd919-9b6f-4f03-a7a7-b6357f2f2d7c</c> v1.10).
///
/// Uses <see cref="LocalRpcClient"/> with only the verified core session/mode procedures
/// (<c>Proc 0</c> Connect, <c>Proc 1</c> Disconnect, <c>Proc 3</c> SetOperatingMode,
/// <c>Proc 4</c> GetOperatingMode) decoded from <c>DTSApo4xWinRTComponent.dll</c>.
/// Runs strictly in user mode first (falling back to elevation only on <c>RPC_E_ACCESSDENIED</c>)
/// and never starts or restarts <c>DtsApo4Service</c>.
/// </summary>
internal static class DtsAudioRpc
{
    private const string ServiceName = "DtsApo4Service";
    private const string Endpoint = "DtsApoControllerRpcEndpoint";
    private static readonly Guid InterfaceUuid = new("ebfbd919-9b6f-4f03-a7a7-b6357f2f2d7c");
    private const ushort InterfaceMajorVersion = 1;
    private const ushort InterfaceMinorVersion = 10;

    private const uint ProcConnect = 0;
    private const uint ProcDisconnect = 1;
    private const uint ProcSetOperatingMode = 3;
    private const uint ProcGetOperatingMode = 4;

    private const int ContextHandleLength = 20;
    private const int CallTimeoutMilliseconds = 2_000;
    private const int MaxResponseBytes = 256;

    private const ushort ModeMusic = 0;
    private const ushort ModeMovie = 1;
    private const ushort ModeVoice = 2;
    private const ushort ModeGame1 = 3;
    private const ushort ModeGame2 = 4;
    private const ushort ModeGame3 = 5;
    private const ushort ModeAutomatic = 8;

    private const long FalseProbeCooldownMilliseconds = 60_000;
    private const long StuckProbeThresholdMilliseconds = 15_000;
    internal const int MaxStuckBackgroundProbes = 2;

    private static readonly Lock CacheGate = new();
    private static DtsAvailabilityState _state = DtsAvailabilityState.Initial;
    private static long _profileGeneration;
    private static bool _probeInFlight;
    private static long _probeStartedTick;
    private static int _activeProbeId;
    private static int _inFlightProbeId;
    private static int _stuckProbeCount;
    private static int _readInFlight;

    internal static event Action? BackendResolved;

    internal static bool ShouldAllowBackgroundProbeRetry(long startedTick, long nowTick, int stuckCount)
        => startedTick != 0
           && nowTick - startedTick >= StuckProbeThresholdMilliseconds
           && stuckCount < MaxStuckBackgroundProbes;

    internal static bool ShouldRetryProbeAfterFailure(bool serviceAbsent, long lastFalseTick, long nowTick)
        => !serviceAbsent
           && (lastFalseTick == 0 || nowTick - lastFalseTick >= FalseProbeCooldownMilliseconds);

    internal static bool IsActiveProbeResult(int probeId, int activeProbeId)
        => probeId == activeProbeId;

    internal static bool ShouldStoreCachedProfile(long capturedGeneration, long currentGeneration)
        => capturedGeneration == currentGeneration;

    internal static bool ShouldFallbackToCachedProfile(int rpcStatus)
        => rpcStatus == LocalRpcClient.RpcAccessDenied;

    /// <summary>Maps the shared five presets to DTS <c>OperatingModeEnum</c> values.</summary>
    internal static ushort ModeFor(AudioProfile profile) => profile switch
    {
        AudioProfile.Music => ModeMusic,
        AudioProfile.Movie => ModeMovie,
        AudioProfile.Call => ModeVoice,
        AudioProfile.Game => ModeGame3,
        _ => ModeAutomatic
    };

    /// <summary>
    /// PC Manager accepts operating modes 0..8; 9+ (unlicensed/not ready) must not make the
    /// backend look ready. Mode 8 (Automatic) stays supported.
    /// </summary>
    internal static bool IsSupportedMode(int mode) => mode is >= 0 and <= ModeAutomatic;

    /// <summary>Maps a DTS <c>OperatingModeEnum</c> value back to the shared preset, or null for Off/Custom/Unlicensed.</summary>
    internal static AudioProfile? ProfileFromMode(int mode) => mode switch
    {
        ModeMusic => AudioProfile.Music,
        ModeMovie => AudioProfile.Movie,
        ModeVoice => AudioProfile.Call,
        ModeGame1 or ModeGame2 or ModeGame3 => AudioProfile.Game,
        ModeAutomatic => AudioProfile.Smart,
        _ => null
    };

    /// <summary>
    /// Applies one probe outcome to the cached availability state. Kept pure so the
    /// permanent-absent, stopped, needs-elevation, not-ready and transient-preserve rules are
    /// covered without a live DTS service.
    /// </summary>
    internal static DtsAvailabilityState ApplyProbeOutcome(
        DtsAvailabilityState previous,
        DtsProbeOutcome outcome,
        string summary,
        AudioProfile? profile,
        long nowTick) => outcome switch
    {
        DtsProbeOutcome.Ready => new DtsAvailabilityState(false, true, false, profile, summary, 0),
        DtsProbeOutcome.NeedsElevation => new DtsAvailabilityState(false, false, true, previous.Profile, summary, 0),
        DtsProbeOutcome.ServiceAbsent => new DtsAvailabilityState(true, false, false, null, summary, 0),
        DtsProbeOutcome.ServiceStopped or DtsProbeOutcome.NotReady =>
            new DtsAvailabilityState(false, false, false, null, summary, nowTick),
        DtsProbeOutcome.TransientFailure => previous with
        {
            Profile = profile ?? previous.Profile,
            Summary = summary,
            LastFalseProbeTick = previous.Available ? previous.LastFalseProbeTick : nowTick
        },
        _ => previous
    };

    /// <summary>Encodes Proc 3 (<c>SetOperatingMode</c>): 20-byte context handle + uint16 LE <c>FC_ENUM16</c>.</summary>
    internal static byte[] EncodeSetModeRequest(ReadOnlySpan<byte> contextHandle, ushort mode)
    {
        if (contextHandle.Length != ContextHandleLength)
            throw new ArgumentException($"Context handle must be {ContextHandleLength} bytes.", nameof(contextHandle));

        var buffer = new byte[ContextHandleLength + 2];
        contextHandle.CopyTo(buffer.AsSpan(0, ContextHandleLength));
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(ContextHandleLength, 2), mode);
        return buffer;
    }

    /// <summary>Decodes Proc 3 response (<c>FC_SMALL</c> boolean return value).</summary>
    internal static bool TryDecodeSetModeResponse(ReadOnlySpan<byte> payload, out bool succeeded)
    {
        succeeded = false;
        if (payload.Length < 1)
            return false;

        succeeded = payload[0] != 0;
        return true;
    }

    /// <summary>Decodes Proc 4 response (<c>FC_ENUM16 mode</c> + <c>FC_SMALL</c> boolean return value).</summary>
    internal static bool TryDecodeGetModeResponse(ReadOnlySpan<byte> payload, out ushort mode, out bool succeeded)
    {
        mode = 0;
        succeeded = false;
        if (payload.Length < 3)
            return false;

        mode = BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(0, 2));
        succeeded = payload[2] != 0;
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

    /// <summary>
    /// Fast cached availability check safe for UI/menu construction. Never performs SCM or RPC
    /// calls on the UI thread; schedules a single-flight background probe when unprobed or after
    /// the transient-failure cooldown.
    /// </summary>
    internal static bool IsAvailableCached
    {
        get
        {
            lock (CacheGate)
            {
                if (_state.ServiceAbsent)
                    return false;
                if (_state.Available)
                    return true;
            }

            StartBackgroundProbeIfNeeded();
            return false;
        }
    }

    internal static bool IsConfirmedAvailable
    {
        get
        {
            lock (CacheGate)
                return _state.Available;
        }
    }

    internal static AudioProfile? CachedProfile
    {
        get
        {
            lock (CacheGate)
                return _state.Profile;
        }
    }

    internal static void StartBackgroundProbeIfNeeded()
    {
        var now = Environment.TickCount64;
        int probeId;
        int? retryAttempt = null;
        lock (CacheGate)
        {
            if (_state.ServiceAbsent || _state.Available)
                return;

            if (!ShouldRetryProbeAfterFailure(_state.ServiceAbsent, _state.LastFalseProbeTick, now))
                return;

            if (_probeInFlight)
            {
                if (!ShouldAllowBackgroundProbeRetry(_probeStartedTick, now, _stuckProbeCount))
                    return;

                _stuckProbeCount++;
                retryAttempt = _stuckProbeCount;
            }

            _probeInFlight = true;
            _probeStartedTick = now;
            probeId = ++_activeProbeId;
            _inFlightProbeId = probeId;
        }

        if (retryAttempt is { } attempt)
            AppLog.Info($"Previous DTS:X Ultra probe appears stalled; starting bounded retry {attempt}/{MaxStuckBackgroundProbes}");

        _ = Task.Run(() =>
        {
            try
            {
                _ = ProbeDiagnostics(probeId);
            }
            catch (Exception exception)
            {
                AppLog.Error("Background DTS:X Ultra probe failed", exception);
            }
            finally
            {
                lock (CacheGate)
                {
                    if (probeId == _inFlightProbeId)
                    {
                        _probeInFlight = false;
                        _probeStartedTick = 0;
                        _stuckProbeCount = 0;
                    }
                }
            }
        });
    }

    /// <summary>
    /// Synchronous probe that always reports the current backend state and becomes the newest
    /// probe generation, so an older background probe cannot overwrite its result.
    /// </summary>
    internal static DtsProbeResult ProbeDiagnostics(bool publish = true)
    {
        var probeId = 0;
        if (publish)
        {
            lock (CacheGate)
                probeId = ++_activeProbeId;
        }

        return ProbeDiagnostics(probeId, publish);
    }

    private static DtsProbeResult ProbeDiagnostics(int probeId, bool publish = true)
    {
        DtsProbeOutcome outcome;
        var summary = string.Empty;
        AudioProfile? profile = null;

        try
        {
            var serviceStatus = QueryServiceStatus(out var serviceState);
            if (serviceStatus == DtsServiceStatus.QueryError)
            {
                outcome = DtsProbeOutcome.TransientFailure;
                summary = $"service query error ({serviceState})";
            }
            else if (serviceStatus != DtsServiceStatus.Running)
            {
                outcome = serviceStatus == DtsServiceStatus.Absent
                    ? DtsProbeOutcome.ServiceAbsent
                    : DtsProbeOutcome.ServiceStopped;
                summary = $"service={serviceState}";
            }
            else if (!TryOpenSession(out var binding, out var context, out var status))
            {
                outcome = status == LocalRpcClient.RpcAccessDenied
                    ? DtsProbeOutcome.NeedsElevation
                    : DtsProbeOutcome.TransientFailure;
                summary = $"connect failed (status {status})";
            }
            else
            {
                try
                {
                    if (!TryGetMode(binding, context, out var rawMode, out var ok, out var getStatus))
                    {
                        outcome = getStatus == LocalRpcClient.RpcAccessDenied
                            ? DtsProbeOutcome.NeedsElevation
                            : DtsProbeOutcome.TransientFailure;
                        summary = $"query failed (status {getStatus})";
                    }
                    else if (!ok)
                    {
                        outcome = DtsProbeOutcome.TransientFailure;
                        summary = $"query rejected (raw={rawMode})";
                    }
                    else if (!IsSupportedMode(rawMode))
                    {
                        outcome = DtsProbeOutcome.NotReady;
                        summary = $"not ready (raw={rawMode})";
                    }
                    else
                    {
                        outcome = DtsProbeOutcome.Ready;
                        profile = ProfileFromMode(rawMode);
                        summary = $"ready (raw={rawMode}, profile={profile?.ToString() ?? "other"})";
                    }
                }
                finally
                {
                    CloseSession(ref binding, context);
                }
            }
        }
        catch (Exception exception)
        {
            outcome = DtsProbeOutcome.TransientFailure;
            summary = $"probe error ({exception.Message})";
            profile = null;
        }

        if (publish)
        {
            var stored = StoreProbe(probeId, outcome, summary, profile);
            if (stored is { } accepted)
                return new DtsProbeResult(accepted.Available, accepted.NeedsElevation, accepted.Profile, summary);
        }

        var available = outcome is DtsProbeOutcome.Ready or DtsProbeOutcome.NeedsElevation;
        return new DtsProbeResult(available, outcome == DtsProbeOutcome.NeedsElevation, profile, summary);
    }

    internal static AudioProfile? Read()
    {
        // A deadlocked DtsApo4Service blocks the native call forever; do not let each menu
        // open or panel refresh create another stuck thread. One read at a time is enough.
        if (Interlocked.Exchange(ref _readInFlight, 1) != 0)
            return CachedProfile;

        try
        {
            long profileGeneration;
            lock (CacheGate)
                profileGeneration = _profileGeneration;

            try
            {
                var serviceStatus = QueryServiceStatus(out var state);
                switch (serviceStatus)
                {
                    case DtsServiceStatus.Absent:
                        StoreProbe(0, DtsProbeOutcome.ServiceAbsent, "service=absent", null);
                        return null;
                    case DtsServiceStatus.NotRunning:
                        StoreProbe(0, DtsProbeOutcome.ServiceStopped, $"service={state}", null);
                        return null;
                    case DtsServiceStatus.QueryError:
                        StoreProbe(0, DtsProbeOutcome.TransientFailure, $"service query error ({state})", null);
                        return null;
                }

                if (!TryOpenSession(out var binding, out var context, out var openStatus))
                {
                    // NeedsElevation cannot read the mode, but the cached confirmed profile is
                    // still the value the privileged path wrote and the menu shows.
                    return ShouldFallbackToCachedProfile(openStatus) ? CachedProfile : null;
                }

                try
                {
                    if (!TryGetMode(binding, context, out var rawMode, out var ok, out var getStatus))
                    {
                        return ShouldFallbackToCachedProfile(getStatus) ? CachedProfile : null;
                    }

                    if (!ok)
                        return null;

                    if (!IsSupportedMode(rawMode))
                    {
                        return StoreReadObservation(
                            profileGeneration,
                            DtsProbeOutcome.NotReady,
                            $"not ready (raw={rawMode})",
                            null);
                    }

                    var profile = ProfileFromMode(rawMode);
                    return StoreReadObservation(
                        profileGeneration,
                        DtsProbeOutcome.Ready,
                        $"ready (raw={rawMode}, profile={profile?.ToString() ?? "other"})",
                        profile);
                }
                finally
                {
                    CloseSession(ref binding, context);
                }
            }
            catch (Exception exception)
            {
                AppLog.Error("Could not read DTS:X Ultra operating mode", exception);
                return null;
            }
        }
        finally
        {
            Volatile.Write(ref _readInFlight, 0);
        }
    }

    internal static SpeakerWriteStatus Write(AudioProfile profile)
    {
        var targetMode = ModeFor(profile);
        try
        {
            var serviceStatus = QueryServiceStatus(out var state);
            if (serviceStatus == DtsServiceStatus.Absent)
            {
                StoreProbe(0, DtsProbeOutcome.ServiceAbsent, "service=absent", null);
                return SpeakerWriteStatus.Unsupported;
            }

            if (serviceStatus == DtsServiceStatus.NotRunning)
            {
                StoreProbe(0, DtsProbeOutcome.ServiceStopped, $"service={state}", null);
                return SpeakerWriteStatus.Failed;
            }

            if (serviceStatus == DtsServiceStatus.QueryError)
            {
                StoreProbe(0, DtsProbeOutcome.TransientFailure, $"service query error ({state})", null);
                return SpeakerWriteStatus.Failed;
            }

            if (!TryOpenSession(out var binding, out var context, out var openStatus))
            {
                AppLog.Error($"DTS:X Ultra RPC connect failed (status {openStatus})");
                return openStatus == LocalRpcClient.RpcAccessDenied
                    ? SpeakerWriteStatus.NeedsElevation
                    : SpeakerWriteStatus.Failed;
            }

            try
            {
                var req = EncodeSetModeRequest(context, targetMode);
                if (!LocalRpcClient.TryCall(
                        binding, InterfaceUuid, InterfaceMajorVersion, InterfaceMinorVersion,
                        ProcSetOperatingMode, req, MaxResponseBytes, out var resp, out var rpcStatus))
                {
                    AppLog.Error($"DTS:X Ultra SetOperatingMode({targetMode}) failed (rpcStatus {rpcStatus})");
                    return rpcStatus == LocalRpcClient.RpcAccessDenied
                        ? SpeakerWriteStatus.NeedsElevation
                        : SpeakerWriteStatus.Failed;
                }

                if (!TryDecodeSetModeResponse(resp, out var ok) || !ok)
                {
                    AppLog.Error($"DTS:X Ultra SetOperatingMode({targetMode}) rejected by service");
                    return SpeakerWriteStatus.Failed;
                }

                if (!TryGetMode(binding, context, out var readMode, out var readOk, out var readStatus) || !readOk)
                {
                    AppLog.Error($"DTS:X Ultra readback failed (rpcStatus {readStatus})");
                    return SpeakerWriteStatus.Failed;
                }

                if (ProfileFromMode(readMode) != profile)
                {
                    AppLog.Error($"DTS:X Ultra readback mismatch: expected {profile} ({targetMode}), got raw={readMode}");
                    return SpeakerWriteStatus.Failed;
                }

                StoreProbe(
                    0,
                    DtsProbeOutcome.Ready,
                    $"ready (raw={readMode}, profile={profile})",
                    profile);
                return SpeakerWriteStatus.Applied;
            }
            finally
            {
                CloseSession(ref binding, context);
            }
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not set DTS:X Ultra operating mode to {profile}", exception);
            return SpeakerWriteStatus.Failed;
        }
    }

    /// <summary>
    /// Records a profile confirmed by the privileged task's verified write and marks the
    /// backend ready again, superseding any earlier NotReady/Stopped observation so UI and
    /// menu caches stay usable without waiting out the failure cooldown.
    /// </summary>
    internal static void RecordConfirmedProfile(AudioProfile profile)
    {
        _ = StoreProbe(
            0,
            DtsProbeOutcome.Ready,
            $"ready (confirmed, profile={profile})",
            profile);
    }

    private static AudioProfile? StoreReadObservation(
        long profileGeneration,
        DtsProbeOutcome outcome,
        string summary,
        AudioProfile? profile)
    {
        bool availabilityChanged;
        lock (CacheGate)
        {
            if (!ShouldStoreCachedProfile(profileGeneration, _profileGeneration))
                return CachedProfile;

            _activeProbeId++;
            var previous = _state;
            var next = ApplyProbeOutcome(previous, outcome, summary, profile, Environment.TickCount64);
            _state = next;
            _profileGeneration++;
            availabilityChanged = previous.Available != next.Available;
        }

        if (availabilityChanged)
            RaiseBackendResolved();
        return profile;
    }

    private static DtsAvailabilityState? StoreProbe(int probeId, DtsProbeOutcome outcome, string summary, AudioProfile? profile)
    {
        bool availabilityChanged;
        DtsAvailabilityState next;
        lock (CacheGate)
        {
            if (probeId != 0 && !IsActiveProbeResult(probeId, _activeProbeId))
                return null;

            // A direct observation (0) supersedes any background probe still in flight.
            if (probeId == 0)
                _activeProbeId++;

            var previous = _state;
            next = ApplyProbeOutcome(previous, outcome, summary, profile, Environment.TickCount64);
            _state = next;
            _profileGeneration++;
            availabilityChanged = previous.Available != next.Available;
        }

        if (availabilityChanged)
            RaiseBackendResolved();

        return next;
    }

    private static void RaiseBackendResolved()
    {
        if (BackendResolved is not { } handlers)
            return;

        // A subscriber exception must not turn a successful probe into a failed one.
        foreach (var handler in handlers.GetInvocationList())
        {
            try
            {
                ((Action)handler)();
            }
            catch (Exception exception)
            {
                AppLog.Error("DTS:X Ultra availability handler failed", exception);
            }
        }
    }

    private static bool TryGetMode(
        IntPtr binding,
        ReadOnlySpan<byte> context,
        out ushort mode,
        out bool ok,
        out int status)
    {
        mode = 0;
        ok = false;
        if (!LocalRpcClient.TryCall(
                binding, InterfaceUuid, InterfaceMajorVersion, InterfaceMinorVersion,
                ProcGetOperatingMode, context, MaxResponseBytes, out var resp, out status))
            return false;

        return TryDecodeGetModeResponse(resp, out mode, out ok);
    }

    private static bool TryOpenSession(out IntPtr binding, out byte[] contextHandle, out int status)
    {
        contextHandle = [];
        if (!LocalRpcClient.TryOpenBinding(
                Endpoint,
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
            AppLog.Info($"DTS:X Ultra Disconnect skipped: {exception.Message}");
        }
        finally
        {
            LocalRpcClient.FreeBinding(ref binding);
        }
    }

    private enum DtsServiceStatus
    {
        Running,
        NotRunning,
        Absent,
        QueryError
    }

    private static DtsServiceStatus QueryServiceStatus(out string state)
    {
        try
        {
            using var service = new ServiceController(ServiceName);
            var status = service.Status;
            state = status.ToString();
            return status == ServiceControllerStatus.Running
                ? DtsServiceStatus.Running
                : DtsServiceStatus.NotRunning;
        }
        catch (InvalidOperationException)
        {
            state = "absent";
            return DtsServiceStatus.Absent;
        }
        catch (Exception exception)
        {
            state = exception.Message;
            return DtsServiceStatus.QueryError;
        }
    }
}
