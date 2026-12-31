using System.Runtime.InteropServices;

namespace HonorMagicBookHelper;

/// <summary>What should happen to a captured microphone LED update.</summary>
internal enum MicLedUpdateDecision
{
    /// <summary>Write the requested LED state.</summary>
    Apply,
    /// <summary>The indicator already shows the requested state.</summary>
    AlreadyCurrent,
    /// <summary>A newer mute transition superseded this update.</summary>
    Superseded
}

/// <summary>
/// F7 key: muting the microphone together with the indicator on the key itself.
///
/// On press the firmware only sends an OemWMIEvent 0x287 event - it touches
/// neither the audio nor the LED. Honor PC Manager did both; without it
/// the key is dead and the indicator stays in its previous position. Here we toggle
/// the shared mute of the capture endpoint (all programs and Windows sound
/// settings see it), and then the LED is brought to the same state.
///
/// The microphone state is monitored through IAudioEndpointVolumeCallback, so
/// muting the microphone bypassing the key - from the mixer or the sound settings -
/// also reaches the indicator.
/// </summary>
internal sealed class MicMuteService : IDisposable
{
    private readonly Lock _gate = new();
    // Serializes F7 toggles and their LED writes without blocking Dispose(), which only takes
    // _gate. A second F7 press waits here instead of building a notification for an older state.
    private readonly Lock _toggleLock = new();
    // Serializes BIOS LED writes independently from _gate so a slow ACPI-WMI call (up to 10 s)
    // never blocks Dispose() or the audio-engine callback (refreshes run on the thread pool).
    // A second F7 toggle waits for the in-flight write through _toggleLock so toggles and
    // their notifications stay ordered.
    // Lock rule: never acquire _gate while holding _ledLock, or _ledLock while holding _gate.
    private readonly Lock _ledLock = new();
    private readonly MuteStateReads _muteStateReads = new();
    private CoreAudio.IMMDeviceEnumerator? _enumerator;
    private CoreAudio.IAudioEndpointVolume? _volume;
    private MuteCallback? _callback;
    private DeviceNotificationClient? _notificationClient;
    private IntPtr _notificationPointer;
    private string? _endpointId;
    private bool _failureLogged;
    private volatile bool _disposed;
    // What was last written to the indicator: -1 - unknown, 0 - off, 1 - lit.
    // The audio engine notification arrives on every change of the microphone
    // volume as well, but a BIOS call is needed only when the mute flag itself changes.
    private int _ledState = -1;
    // Last mute state observed from notifications or Toggle() (-1 unknown, 0 unmuted, 1 muted);
    // _stateEpoch increments only on real mute transitions so volume sliders never cancel a write.
    private int _lastNotifiedMute = -1;
    private long _stateEpoch;

    // Trigger only: the payload from a COM notification can be stale by the time it is
    // dispatched, so consumers re-read the live endpoint instead of trusting a value.
    internal event Action? MuteChanged;

    /// <summary>Reads the default capture endpoint mute state without touching the LED.</summary>
    internal Task<bool?> ReadMutedAsync() => _muteStateReads.ReadAsync(GetMuted);

    private bool? GetMuted()
    {
        lock (_gate)
        {
            if (_disposed)
                return null;

            var volume = Resolve();
            if (volume is null || volume.GetMute(out var muted) != 0)
                return null;

            return muted;
        }
    }

    internal sealed class MuteStateReads
    {
        private readonly Lock _gate = new();
        private bool _running;
        private TaskCompletionSource<bool?>? _pending;

        internal Task<bool?> ReadAsync(Func<bool?> read)
        {
            lock (_gate)
            {
                // A request may follow a change that the running read missed. Coalesce all such
                // requests into one follow-up, even across control-panel rebuilds.
                if (_running)
                    return (_pending ??= new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;

                var first = new TaskCompletionSource<bool?>(TaskCreationOptions.RunContinuationsAsynchronously);
                _running = true;
                _ = Task.Run(() => Drain(read, first));
                return first.Task;
            }
        }

        private void Drain(Func<bool?> read, TaskCompletionSource<bool?> current)
        {
            while (true)
            {
                try
                {
                    current.SetResult(read());
                }
                catch (Exception exception)
                {
                    current.SetException(exception);
                }

                lock (_gate)
                {
                    if (_pending is not { } next)
                    {
                        _running = false;
                        return;
                    }

                    current = next;
                    _pending = null;
                }
            }
        }
    }

    private void RaiseMuteChanged()
    {
        var handler = MuteChanged;
        if (handler is null || _disposed)
            return;

        _ = Task.Run(() =>
        {
            if (!_disposed)
                handler();
        });
    }

    /// <summary>Brings the indicator to the current microphone state.</summary>
    internal void Sync()
    {
        bool muted;
        long epoch;
        lock (_gate)
        {
            if (_disposed)
                return;

            var volume = Resolve();
            if (volume is null)
            {
                RaiseMuteChanged();
                return;
            }
            if (!TryReadMuteStable(volume, out muted, out epoch))
                return;

            Interlocked.CompareExchange(ref _lastNotifiedMute, muted ? 1 : 0, -1);
        }

        RaiseMuteChanged();
        // The firmware could have turned the indicator off during sleep, so the write is mandatory.
        // Sync runs on startup and resume without a key press, so it must not trigger UAC.
        _ = UpdateLed(muted, force: true, allowElevation: false, epoch);
    }

    /// <summary>
    /// Toggles the microphone and the indicator and returns the new state:
    /// true - muted. null - the toggle failed, the reason is already in the log.
    /// Called from the WMI event handler.
    /// </summary>
    internal bool? Toggle()
    {
        lock (_toggleLock)
        {
            bool target;
            long epoch;
            lock (_gate)
            {
                if (_disposed)
                    return null;

                var volume = Resolve();
                if (volume is null)
                    return null;

                var getStatus = volume.GetMute(out var muted);
                if (getStatus != 0)
                {
                    AppLog.Error($"Could not read microphone mute state (0x{getStatus:X8})");
                    Release();
                    return null;
                }

                target = !muted;
                var setStatus = volume.SetMute(target, IntPtr.Zero);
                if (setStatus != 0)
                {
                    // The endpoint could have disappeared together with the device - the next
                    // call will find it again.
                    AppLog.Error($"Could not set microphone mute state (0x{setStatus:X8})");
                    Release();
                    return null;
                }

                // Mark the target before advancing the epoch: notifications caused by our own
                // SetMute see an equal value and do not advance it again, so the epoch captured
                // here stays the newest one for this transition.
                Interlocked.Exchange(ref _lastNotifiedMute, target ? 1 : 0);
                epoch = Interlocked.Increment(ref _stateEpoch);
            }

            var decision = UpdateLed(target, force: false, allowElevation: true, epoch);
            if (!ShouldReportToggle(decision))
            {
                // IN-M02: a delayed pre-Toggle COM notification can advance _stateEpoch without
                // changing the live endpoint. Verify outside OnNotify before suppressing the card.
                bool? liveMute = null;
                lock (_gate)
                {
                    if (!_disposed && Resolve() is { } volume && volume.GetMute(out var currentMuted) == 0)
                        liveMute = currentMuted;
                }
                if (!ShouldKeepToggleAfterSupersede(liveMute, target))
                {
                    AppLog.Info($"Microphone toggle to {(target ? "muted" : "unmuted")} was superseded by a newer state change");
                    return null;
                }
            }

            AppLog.Info($"Microphone {(target ? "muted" : "unmuted")} by Fn key");
            RaiseMuteChanged();
            return target;
        }
    }

    internal static bool ShouldKeepToggleAfterSupersede(bool? liveMute, bool target)
        => liveMute.HasValue && liveMute.Value == target;

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            Release();
            ReleaseEnumerator();
        }
    }

    /// <summary>
    /// Returns the volume control of the default endpoint, reopening it
    /// when the input device has changed: otherwise the key would keep muting
    /// the previous microphone.
    /// </summary>
    private CoreAudio.IAudioEndpointVolume? Resolve()
    {
        try
        {
            if (_enumerator is not null && _notificationPointer == IntPtr.Zero)
                ReleaseEnumerator();
            _enumerator ??= CreateRegisteredEnumerator();

            var status = _enumerator.GetDefaultAudioEndpoint(
                CoreAudio.DataFlowCapture, CoreAudio.RoleConsole, out var device);
            if (status != 0 || device is null)
            {
                // On a machine without a microphone this is a normal reply, not a failure.
                if (status != CoreAudio.ErrorNotFound)
                    LogFailureOnce($"No default capture endpoint (0x{status:X8})");
                Release();
                return null;
            }

            try
            {
                if (device.GetId(out var id) != 0 || id is null)
                {
                    Release();
                    return null;
                }

                if (_volume is not null && _callback is not null && id == _endpointId)
                    return _volume;

                Release();

                var interfaceId = CoreAudio.AudioEndpointVolumeId;
                if (device.Activate(ref interfaceId, CoreAudio.ClsCtxInprocServer, IntPtr.Zero, out var instance) != 0
                    || instance is not CoreAudio.IAudioEndpointVolume volume)
                {
                    LogFailureOnce("Could not activate the capture endpoint volume");
                    return null;
                }

                _volume = volume;
                _endpointId = id;
                _callback = new MuteCallback(this);
                var notifyStatus = volume.RegisterControlChangeNotify(_callback);
                if (notifyStatus != 0)
                {
                    AppLog.Error($"Could not register microphone mute callback (0x{notifyStatus:X8})");
                    _callback = null;
                }

                _failureLogged = false;
                return volume;
            }
            finally
            {
                ReleaseComObject(device);
            }
        }
        catch (Exception exception)
        {
            LogFailureOnce($"Microphone mute is unavailable: {exception.Message}");
            Release();
            ReleaseEnumerator();
            return null;
        }
    }

    /// <summary>
    /// Opens the enumerator and subscribes to changes of the default
    /// device. Without the subscription Resolve() learned about a new microphone only
    /// on the next F7 press, and the indicator kept reflecting the old one.
    /// </summary>
    private CoreAudio.IMMDeviceEnumerator CreateRegisteredEnumerator()
    {
        var enumerator = CoreAudio.CreateEnumerator();
        var client = new DeviceNotificationClient(this);
        var pointer = Marshal.GetComInterfaceForObject(client, typeof(CoreAudio.IMMNotificationClient));
        if (enumerator.RegisterEndpointNotificationCallback(pointer) != 0)
        {
            Marshal.Release(pointer);
            LogFailureOnce("Could not subscribe to audio device notifications");
            return enumerator;
        }

        _notificationClient = client;
        _notificationPointer = pointer;
        return enumerator;
    }

    // Called only under _gate.
    private void ReleaseEnumerator()
    {
        if (_enumerator is not null && _notificationPointer != IntPtr.Zero)
        {
            try
            {
                _enumerator.UnregisterEndpointNotificationCallback(_notificationPointer);
            }
            catch (COMException)
            {
            }
        }

        if (_notificationPointer != IntPtr.Zero)
        {
            Marshal.Release(_notificationPointer);
            _notificationPointer = IntPtr.Zero;
        }

        _notificationClient = null;
        ReleaseComObject(_enumerator);
        _enumerator = null;
    }

    // Called only under _gate.
    private void Release()
    {
        if (_volume is not null)
        {
            if (_callback is not null)
            {
                try
                {
                    _volume.UnregisterControlChangeNotify(_callback);
                }
                catch (COMException)
                {
                }
            }

            ReleaseComObject(_volume);
        }

        _volume = null;
        _callback = null;
        _endpointId = null;
    }

    /// <summary>
    /// A mute read is only usable when no transition raced with it: OnNotify increments the
    /// epoch outside _gate, so reading it only after GetMute could tag a stale value with a
    /// newer epoch and let it through the LED guard.
    /// </summary>
    private bool TryReadMuteStable(CoreAudio.IAudioEndpointVolume volume, out bool muted, out long epoch)
    {
        const int maxAttempts = 4;
        for (var attempt = 0; attempt < maxAttempts; attempt++)
        {
            var before = Volatile.Read(ref _stateEpoch);
            if (volume.GetMute(out muted) != 0)
            {
                epoch = before;
                return false;
            }

            var after = Volatile.Read(ref _stateEpoch);
            if (IsStableEpochSnapshot(before, after))
            {
                epoch = after;
                return true;
            }
        }

        muted = false;
        epoch = Volatile.Read(ref _stateEpoch);
        return false;
    }

    internal static bool IsStableEpochSnapshot(long epochBefore, long epochAfter)
        => epochBefore == epochAfter;

    /// <summary>
    /// Decides whether a captured LED update should still be written once _ledLock is acquired.
    /// A newer mute transition (epoch mismatch) supersedes this update immediately.
    /// </summary>
    internal static MicLedUpdateDecision EvaluateLedUpdate(
        long capturedEpoch, long currentEpoch, int currentLedState, bool targetMuted, bool force)
    {
        if (capturedEpoch != currentEpoch)
            return MicLedUpdateDecision.Superseded;

        var targetState = targetMuted ? 1 : 0;
        return force || currentLedState != targetState
            ? MicLedUpdateDecision.Apply
            : MicLedUpdateDecision.AlreadyCurrent;
    }

    internal static bool ShouldApplyLedUpdate(
        long capturedEpoch, long currentEpoch, int currentLedState, bool targetMuted, bool force)
        => EvaluateLedUpdate(capturedEpoch, currentEpoch, currentLedState, targetMuted, force)
            == MicLedUpdateDecision.Apply;

    internal static bool ShouldReportToggle(MicLedUpdateDecision decision)
        => decision != MicLedUpdateDecision.Superseded;

    /// <summary>
    /// Brings the indicator to the microphone state. Serialized under _ledLock (never _gate)
    /// so ACPI-WMI latency cannot block Dispose() or F7 SetMute(). The epoch check drops any
    /// queued update superseded by a newer mute transition while waiting for _ledLock.
    /// </summary>
    private MicLedUpdateDecision UpdateLed(bool muted, bool force, bool allowElevation, long capturedEpoch)
    {
        lock (_ledLock)
        {
            if (_disposed)
                return MicLedUpdateDecision.Superseded;

            var state = muted ? 1 : 0;
            var decision = EvaluateLedUpdate(
                capturedEpoch,
                Volatile.Read(ref _stateEpoch),
                Volatile.Read(ref _ledState),
                muted,
                force);
            if (decision != MicLedUpdateDecision.Apply)
                return decision;

            Interlocked.Exchange(ref _ledState, state);
            if (!MicMuteLedController.TrySet(muted, allowElevation))
                Interlocked.CompareExchange(ref _ledState, -1, state);
            return MicLedUpdateDecision.Apply;
        }
    }

    /// <summary>
    /// Applies the current microphone state to the indicator from the audio-engine callback.
    /// The state and epoch are read under _gate and the LED write runs under _ledLock so a
    /// slow BIOS call never stalls Dispose() or F7 SetMute(), while a newer mute transition
    /// cancels any stale pending write.
    /// </summary>
    private void RefreshLedFromEndpoint()
    {
        bool muted;
        long epoch;
        lock (_gate)
        {
            if (_disposed)
                return;

            var volume = Resolve();
            if (volume is null || !TryReadMuteStable(volume, out muted, out epoch))
                return;

            Interlocked.CompareExchange(ref _lastNotifiedMute, muted ? 1 : 0, -1);
        }

        _ = UpdateLed(muted, force: false, allowElevation: false, epoch);
    }

    private void LogFailureOnce(string message)
    {
        if (_failureLogged)
            return;

        _failureLogged = true;
        AppLog.Error(message);
    }

    private static void ReleaseComObject(object? value)
    {
        if (value is not null && Marshal.IsComObject(value))
            Marshal.FinalReleaseComObject(value);
    }

    /// <summary>
    /// Core Audio notifications. They arrive from the audio engine thread, so
    /// the work with the microphone goes to the thread pool: here one must neither wait
    /// nor take the service lock.
    /// </summary>
    private sealed class DeviceNotificationClient(MicMuteService owner) : CoreAudio.IMMNotificationClient
    {
        public int OnDeviceStateChanged(string deviceId, int newState) => 0;

        public int OnDeviceAdded(string deviceId) => 0;

        public int OnDeviceRemoved(string deviceId)
        {
            // The device could have been the current endpoint - Resolve() will choose
            // the default microphone again. We do not touch other devices:
            // otherwise every headphone disconnection would write to the indicator.
            if (!owner._disposed
                && string.Equals(owner._endpointId, deviceId, StringComparison.OrdinalIgnoreCase))
                _ = Task.Run(owner.Sync);
            return 0;
        }

        public int OnDefaultDeviceChanged(int flow, int role, string? defaultDeviceId)
        {
            if (flow != CoreAudio.DataFlowCapture || role != CoreAudio.RoleConsole || owner._disposed)
                return 0;

            _ = Task.Run(owner.Sync);
            return 0;
        }

        public int OnPropertyValueChanged(string deviceId, CoreAudio.PropertyKey key) => 0;
    }

    /// <summary>
    /// The notification comes from the audio engine and must not be delayed, so the state is
    /// re-read and the BIOS access runs on the thread pool. The muted value read here is only
    /// the cheap pre-check that decides whether a task is worth scheduling.
    /// </summary>
    private sealed class MuteCallback(MicMuteService owner) : CoreAudio.IAudioEndpointVolumeCallback
    {
        public int OnNotify(IntPtr notificationData)
        {
            if (notificationData == IntPtr.Zero || owner._disposed)
                return 0;

            var muted = Marshal.ReadInt32(notificationData, CoreAudio.MutedOffset) != 0;
            var mutedInt = muted ? 1 : 0;
            // Advance the epoch only when the mute flag actually flips so volume-slider
            // notifications never supersede an in-flight LED update.
            if (Interlocked.Exchange(ref owner._lastNotifiedMute, mutedInt) != mutedInt)
            {
                Interlocked.Increment(ref owner._stateEpoch);
                owner.RaiseMuteChanged();
            }
            if (Volatile.Read(ref owner._ledState) != mutedInt)
                _ = Task.Run(owner.RefreshLedFromEndpoint);
            return 0;
        }
    }
}
