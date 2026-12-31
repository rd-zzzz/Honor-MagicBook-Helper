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

internal enum MicrophoneBackendKind
{
    None,
    RealtekCom,
    SenaryElevocRpc,
    SenaryPropertyStore,
    ForteMediaRpc
}

internal readonly record struct MicrophoneSelfTestProbe(
    MicrophoneBackendKind Backend,
    string Detail);

/// <summary>
/// Switches microphone pickup zones through whichever backend matches the machine's audio
/// driver, strictly in this priority order:
/// <list type="number">
///   <item>Realtek <c>RtkAudioUniversalService</c> COM server (<c>0x10000220/222/223</c>), user mode.</item>
///   <item>Senary Elevoc local RPC (<c>ElevocRpcEndpoint</c>), gated on <c>APOAlgoType == 1</c>, user mode.</item>
///   <item>Senary native Core Audio <c>IPropertyStore</c> (<c>{0664584f-...}</c>), user mode with
///         <c>E_ACCESSDENIED</c> escalation via the privileged task.</item>
///   <item>ForteMedia <c>FMAPOService</c> dynamic local RPC, user mode.</item>
/// </list>
/// If none of the four probes succeeds, the UI stays hidden instead of showing a dead control.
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
    private const uint CmdCallNoiseSupport = 0x10000225;
    private const uint CmdCallNoiseGet = 0x10000226;
    private const uint CmdCallNoiseSet = 0x10000227;
    private const uint CmdPostGroup = 0x10000229;
    private const uint CmdPostOther = 0x1000022B;

    private const string SceneValueName = "{16b04f29-43a8-4bf5-81e8-3a2c52be0913},0";

    private static readonly Lock Gate = new();
    private static readonly Lock SceneStateGate = new();
    private static readonly Lock ProbeStateGate = new();
    private static int _cachedBackendRaw;
    private static long _lastFalseProbeTick;
    private static bool _probeInFlight;
    private static long _probeStartedTick;
    private static int _activeProbeId;
    private static int _inFlightProbeId;
    private static int _stuckProbeCount;
    private static int _readInFlight;
    private static int _cachedScene = -1;
    private static int _sceneVersion;
    private const long FalseProbeCooldownMilliseconds = 5_000;
    internal const long ProbeStuckThresholdMilliseconds = 15_000;
    internal const int MaxStuckBackgroundProbes = 2;

    /// <summary>Raised outside the lock when probing discovers or replaces the microphone backend.</summary>
    internal static event Action? BackendResolved;

    internal static bool ShouldAllowBackgroundProbeRetry(long startedTick, long nowTick, int stuckCount)
        => startedTick > 0
           && nowTick - startedTick >= ProbeStuckThresholdMilliseconds
           && stuckCount < MaxStuckBackgroundProbes;

    internal static bool ShouldAcceptProbeResult(
        int probeId,
        int activeProbeId,
        MicrophoneBackendKind currentCached)
        => currentCached == MicrophoneBackendKind.None
           && (probeId == 0 || probeId == activeProbeId);

    internal static MicrophoneBackendKind ReconcileSelfTestBackend(
        MicrophoneBackendKind cached,
        MicrophoneBackendKind fresh,
        out bool replaceCache)
    {
        if (fresh != MicrophoneBackendKind.None)
        {
            // Keep a higher-priority cached backend (lower enum ordinal) against transient
            // fallback hits during self-test re-probing.
            if (cached != MicrophoneBackendKind.None && fresh > cached)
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

    internal static MicrophoneScene? CachedScene
    {
        get
        {
            var raw = Volatile.Read(ref _cachedScene);
            return raw >= 0 && Enum.IsDefined((MicrophoneScene)raw) ? (MicrophoneScene)raw : null;
        }
    }

    internal static MicrophoneBackendKind CachedBackend
        => (MicrophoneBackendKind)Volatile.Read(ref _cachedBackendRaw);

    internal static MicrophoneBackendKind ActiveBackend => ResolveBackend();

    internal static string BackendDisplayName(MicrophoneBackendKind backend) => backend switch
    {
        MicrophoneBackendKind.RealtekCom => "Realtek COM",
        MicrophoneBackendKind.SenaryElevocRpc => "Senary Elevoc RPC",
        MicrophoneBackendKind.SenaryPropertyStore => "Senary PropertyStore",
        MicrophoneBackendKind.ForteMediaRpc => "ForteMedia RPC",
        _ => "none"
    };

    internal static string Name(MicrophoneScene scene) => scene switch
    {
        MicrophoneScene.Single => L.T("Один человек", "Single person", "单人场景"),
        MicrophoneScene.Group => L.T("Группа", "Group", "多人场景"),
        _ => L.T("Окружение", "Surroundings", "周围环境音")
    };

    internal static bool IsAvailable => ResolveBackend() != MicrophoneBackendKind.None;

    /// <summary>
    /// Non-blocking availability check for UI paths (panel navigation, tray menu, page layout).
    /// Returns the last cached probe result and schedules a single-flight background probe when
    /// uncached and outside the failure cooldown, keeping COM/ncalrpc calls off the UI thread.
    /// </summary>
    internal static bool IsAvailableCached
    {
        get
        {
            if (CachedBackend != MicrophoneBackendKind.None)
                return true;

            StartBackgroundProbeIfNeeded();
            return false;
        }
    }

    internal static void StartBackgroundProbeIfNeeded()
    {
        if (CachedBackend != MicrophoneBackendKind.None)
            return;

        var now = Environment.TickCount64;
        var lastFalse = Interlocked.Read(ref _lastFalseProbeTick);
        if (lastFalse != 0 && now - lastFalse < FalseProbeCooldownMilliseconds)
            return;

        int probeId;
        int? retryAttempt = null;
        // Guard the four transition fields together so a stalled task unwinding cannot race
        // between updating _probeStartedTick and advancing _activeProbeId.
        lock (ProbeStateGate)
        {
            if (CachedBackend != MicrophoneBackendKind.None)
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
            AppLog.Info($"Previous microphone backend probe appears stalled; starting bounded retry {attempt}/{MaxStuckBackgroundProbes}");

        _ = Task.Run(() =>
        {
            try
            {
                ResolveBackend(probeId);
            }
            catch (Exception exception)
            {
                AppLog.Error("Background microphone backend probe failed", exception);
            }
            finally
            {
                lock (ProbeStateGate)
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

    /// <summary>Returns a read-only summary of all four backend probes for the self-test report.</summary>
    internal static string ProbeDiagnosticsSummary() => ProbeForSelfTest().Detail;

    /// <summary>
    /// Fresh synchronous probe for the self-test: ignores the failure cooldown, supersedes any
    /// stalled background probe, and keeps the reported backend aligned with the cache that
    /// Read/Write actually use.
    /// </summary>
    internal static MicrophoneSelfTestProbe ProbeForSelfTest(bool publish = true)
    {
        if (publish)
        {
            lock (ProbeStateGate)
                _activeProbeId++;
        }

        var realtek = ProbeRealtekSupport();
        var (elevocSupported, elevocSummary) = SenaryElevocRpc.ProbeDiagnostics();
        var (propSupported, propSummary) = SenaryPropertyStore.ProbeDiagnostics();
        var (forteSupported, forteSummary) = ForteMediaRpc.ProbeDiagnostics();
        var fresh = realtek
            ? MicrophoneBackendKind.RealtekCom
            : elevocSupported
                ? MicrophoneBackendKind.SenaryElevocRpc
                : propSupported
                    ? MicrophoneBackendKind.SenaryPropertyStore
                    : forteSupported
                        ? MicrophoneBackendKind.ForteMediaRpc
                        : MicrophoneBackendKind.None;
        var detail = $"realtek={(realtek ? "ok" : "no")}; elevoc=({elevocSummary}); senaryProps=({propSummary}); fortemedia=({forteSummary})";

        MicrophoneBackendKind effective;
        var notify = false;
        lock (Gate)
        {
            var cached = (MicrophoneBackendKind)Volatile.Read(ref _cachedBackendRaw);
            effective = ReconcileSelfTestBackend(cached, fresh, out var replaceCache);
            if (!publish)
                return new MicrophoneSelfTestProbe(effective, detail);
            if (replaceCache)
            {
                Volatile.Write(ref _cachedBackendRaw, (int)fresh);
                Interlocked.Exchange(ref _lastFalseProbeTick, 0);
                AppLog.Info($"Microphone pickup backend selected: {BackendDisplayName(fresh)}");
                notify = true;
            }
            else if (fresh == MicrophoneBackendKind.None)
            {
                Interlocked.Exchange(ref _lastFalseProbeTick, Environment.TickCount64);
                if (cached != MicrophoneBackendKind.None)
                    detail = $"cached={BackendDisplayName(cached)} (re-probe failed); {detail}";
            }
        }

        if (notify)
            NotifyBackendResolved();

        return new MicrophoneSelfTestProbe(effective, detail);
    }

    /// <summary>The mode reported by the active microphone backend.</summary>
    internal static MicrophoneScene? Read(bool commit = true)
    {
        // DI-A1: ncalrpc timeouts are ineffective, so avoid stacking blocked read threads.
        if (Interlocked.Exchange(ref _readInFlight, 1) != 0)
            return CachedScene;

        int versionBefore;
        lock (SceneStateGate)
            versionBefore = _sceneVersion;

        try
        {
            var backend = ResolveBackend();
            var scene = backend switch
            {
                MicrophoneBackendKind.RealtekCom => ReadRealtek(),
                MicrophoneBackendKind.SenaryElevocRpc => SenaryElevocRpc.Read(),
                MicrophoneBackendKind.SenaryPropertyStore => SenaryPropertyStore.Read(),
                MicrophoneBackendKind.ForteMediaRpc => ForteMediaRpc.Read(),
                _ => null
            };

            lock (SceneStateGate)
            {
                if (!CanCommitRead(versionBefore, _sceneVersion))
                {
                    // A write landed while this read was in flight: its result is newer.
                    return CachedScene;
                }

                // HB-F10: clear stale cached selection when the backend reports an unmapped mode
                // (such as Elevoc special/voiceid) or when the read fails. A bounded self-test
                // probe must not publish a late result after its caller already gave up.
                if (commit)
                    Volatile.Write(ref _cachedScene, scene is { } resolved ? (int)resolved : -1);
                return scene;
            }
        }
        finally
        {
            Volatile.Write(ref _readInFlight, 0);
        }
    }

    internal static bool CanCommitRead(int capturedVersion, int currentVersion)
        => capturedVersion == currentVersion;

    // A successful write from the privileged child process happens outside this process's
    // backend cache: commit it here so the parent never reports the pre-write mode.
    internal static void CommitAppliedWrite(MicrophoneScene scene)
    {
        lock (SceneStateGate)
        {
            Volatile.Write(ref _cachedScene, (int)scene);
            _sceneVersion++;
        }
    }

    /// <summary>
    /// Attempts a direct write in the current process security context. Returns
    /// <see cref="MicrophoneWriteStatus.NeedsElevation"/> when the driver requires admin rights
    /// (currently <c>E_ACCESSDENIED</c> on Senary <c>IPropertyStore</c>), so the caller can
    /// escalate through <see cref="HardwareCommand"/> instead of failing or prompting twice.
    /// </summary>
    internal static MicrophoneWriteStatus WriteDirect(MicrophoneScene scene)
    {
        var backend = ResolveBackend();
        var status = backend switch
        {
            MicrophoneBackendKind.RealtekCom => WriteRealtek(scene),
            MicrophoneBackendKind.SenaryElevocRpc => SenaryElevocRpc.Write(scene),
            MicrophoneBackendKind.SenaryPropertyStore => SenaryPropertyStore.Write(scene),
            MicrophoneBackendKind.ForteMediaRpc => ForteMediaRpc.Write(scene),
            _ => MicrophoneWriteStatus.Unsupported
        };

        if (status == MicrophoneWriteStatus.Applied)
            CommitAppliedWrite(scene);

        return status;
    }

    /// <summary>Convenience wrapper returning true only when the write was applied and verified.</summary>
    internal static bool Write(MicrophoneScene scene) => WriteDirect(scene) == MicrophoneWriteStatus.Applied;

    private static MicrophoneBackendKind ResolveBackend(int probeId = 0)
    {
        lock (Gate)
        {
            var cached = (MicrophoneBackendKind)Volatile.Read(ref _cachedBackendRaw);
            if (cached != MicrophoneBackendKind.None)
                return cached;

            var lastFalse = Interlocked.Read(ref _lastFalseProbeTick);
            if (lastFalse != 0
                && Environment.TickCount64 - lastFalse < FalseProbeCooldownMilliseconds)
                return MicrophoneBackendKind.None;
        }

        // Run COM/ncalrpc probing outside Gate so a wedged server never deadlocks other callers.
        var detected = ProbeBackends();
        var newlyResolved = false;
        MicrophoneBackendKind result;
        lock (Gate)
        {
            var cached = (MicrophoneBackendKind)Volatile.Read(ref _cachedBackendRaw);
            var activeProbeId = Volatile.Read(ref _activeProbeId);
            if (cached != MicrophoneBackendKind.None)
            {
                result = cached;
            }
            else if (!ShouldAcceptProbeResult(probeId, activeProbeId, cached))
            {
                // HB-F09: drop results from a superseded background probe that finished after
                // a retry or self-test probe already became active.
                result = cached;
            }
            else if (detected != MicrophoneBackendKind.None)
            {
                Volatile.Write(ref _cachedBackendRaw, (int)detected);
                Interlocked.Exchange(ref _lastFalseProbeTick, 0);
                AppLog.Info($"Microphone pickup backend selected: {BackendDisplayName(detected)}");
                result = detected;
                newlyResolved = true;
            }
            else
            {
                Interlocked.Exchange(ref _lastFalseProbeTick, Environment.TickCount64);
                result = MicrophoneBackendKind.None;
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
                AppLog.Error("Microphone backend availability handler failed", exception);
            }
        }
    }

    private static MicrophoneBackendKind ProbeBackends()
    {
        if (ProbeRealtekSupport())
            return MicrophoneBackendKind.RealtekCom;

        if (SenaryElevocRpc.IsSupported())
            return MicrophoneBackendKind.SenaryElevocRpc;

        if (SenaryPropertyStore.IsSupported())
            return MicrophoneBackendKind.SenaryPropertyStore;

        if (ForteMediaRpc.IsSupported())
            return MicrophoneBackendKind.ForteMediaRpc;

        return MicrophoneBackendKind.None;
    }

    private static MicrophoneScene? ReadRealtek()
    {
        try
        {
            using var client = ServiceClient.Open();
            if (client is null)
                return null;

            foreach (var endpointId in RealtekCandidateEndpointIds())
            {
                if (client.TryGetScene(endpointId, out var scene))
                    return scene;
            }

            return null;
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not read the Realtek microphone scene", exception);
            return null;
        }
    }

    private static MicrophoneWriteStatus WriteRealtek(MicrophoneScene scene)
    {
        try
        {
            using var client = ServiceClient.Open();
            if (client is null)
                return MicrophoneWriteStatus.Failed;

            var foundSupported = false;
            foreach (var endpointId in RealtekCandidateEndpointIds())
            {
                if (!client.SupportsMicAlgorithm(endpointId))
                    continue;

                foundSupported = true;
                if (!client.TrySetScene(endpointId, scene))
                    continue;

                // Verify the real state from the service before reporting success.
                if (!client.TryGetScene(endpointId, out var readback) || readback != scene)
                {
                    AppLog.Error($"Microphone scene readback mismatch: expected {scene}, got {readback}");
                    return MicrophoneWriteStatus.Failed;
                }

                // Follow-up command issued by PC Manager after switching; failure is non-fatal.
                client.SendPostSwitchBestEffort(endpointId, scene);
                return MicrophoneWriteStatus.Applied;
            }

            return foundSupported ? MicrophoneWriteStatus.Failed : MicrophoneWriteStatus.Unsupported;
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not set the microphone scene to {scene}", exception);
            return MicrophoneWriteStatus.Failed;
        }
    }

    internal static bool IsRealtekServiceRegistered()
    {
        try
        {
            using var clsidKey = Registry.LocalMachine.OpenSubKey($@"SOFTWARE\Classes\CLSID\{ServiceClsidText}");
            return clsidKey is not null;
        }
        catch (Exception exception)
        {
            AppLog.Info($"Could not inspect Realtek COM registration: {exception.Message}");
            return false;
        }
    }

    internal static ServiceClient? OpenRealtekService() => ServiceClient.Open();

    private static bool ProbeRealtekSupport()
    {
        try
        {
            if (!IsRealtekServiceRegistered())
                return false;

            var endpoints = RealtekCandidateEndpointIds();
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
            AppLog.Error("Realtek microphone scene capability probe failed", exception);
            return false;
        }
    }

    /// <summary>
    /// Active capture endpoints whose <c>FxProperties</c> already carry the Realtek scene
    /// property. Passing this exact endpoint ID to the Realtek service prevents an external
    /// USB or Bluetooth default microphone from hijacking calls meant for the built-in array.
    /// </summary>
    private static List<string> RealtekCandidateEndpointIds()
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
            if (enumerator.EnumAudioEndpoints(CoreAudio.DataFlowCapture, CoreAudio.DeviceStateActive, out var list) != 0
                || list == IntPtr.Zero)
                return ids;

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

    internal sealed class ServiceClient : IDisposable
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

        internal bool SupportsCallNoiseReduction(string endpointId)
        {
            if (_service is null)
                return false;

            var hr = _service.ServiceCommandIntWithIndex(endpointId, CmdCallNoiseSupport, 0, 0, out var supported);
            return hr == 0 && supported != 0;
        }

        internal bool TryGetCallNoiseReduction(string endpointId, out bool enabled)
        {
            enabled = false;
            if (_service is null)
                return false;

            var hr = _service.ServiceCommandIntWithIndex(endpointId, CmdCallNoiseGet, 0, 0, out var raw);
            if (hr != 0)
                return false;

            enabled = raw != 0;
            return true;
        }

        internal bool TrySetCallNoiseReduction(string endpointId, bool enabled)
        {
            if (_service is null)
                return false;

            var hr = _service.ServiceCommandIntWithIndex(endpointId, CmdCallNoiseSet, 0, enabled ? 1 : 0, out _);
            return hr == 0;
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
}
