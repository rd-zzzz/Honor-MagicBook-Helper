using System.Runtime.InteropServices;

namespace HonorMagicBookHelper;

/// <summary>
/// Watches Core Audio render endpoint changes (default multimedia or communications switch, or
/// endpoint activation) and debounces replaying the user's saved call noise reduction preference,
/// matching PC Manager's <c>NotifyAudioDeviceChange</c> hot-plug sync without storing or writing
/// anything on fresh installs.
/// </summary>
internal sealed class CallNoiseSyncService : IDisposable
{
    private const int DefaultDebounceMilliseconds = 500;
    private const int DefaultBusyRetryMilliseconds = 1_000;
    private const int DefaultProbeCooldownRetryMilliseconds = 5_500;
    private const int DefaultReadErrorRetryMilliseconds = 1_000;
    private const int DefaultMaxBusyRetries = 6;
    private const int DefaultMaxProbeCooldownRetries = 1;
    private const int DefaultMaxReadErrorRetries = 2;
    private const int MaxCooldownRetryMilliseconds = 60_000;

    private readonly Lock _gate = new();
    private readonly NotificationClient _client;
    private readonly Func<string, CallNoiseSyncOutcome> _runSync;
    private readonly Func<bool> _isBackendAvailable;
    private readonly Func<bool> _isProbeInFlight;
    private readonly Func<long> _remainingProbeCooldownMs;
    private readonly Func<bool> _isWriteInFlight;
    private readonly Action<string, Exception> _logError;
    private readonly Action<Action, Action, Action<bool, CallNoiseReductionWriteStatus>> _subscribeEvents;
    private readonly Action<Action, Action, Action<bool, CallNoiseReductionWriteStatus>> _unsubscribeEvents;
    private readonly Func<bool>? _customRegisterNotifications;
    private readonly TimeProvider _timeProvider;
    private readonly int _debounceMilliseconds;
    private readonly int _busyRetryMilliseconds;
    private readonly int _probeCooldownRetryMilliseconds;
    private readonly int _readErrorRetryMilliseconds;
    private readonly int _maxBusyRetries;
    private readonly int _maxProbeCooldownRetries;
    private readonly int _maxReadErrorRetries;
    private CoreAudio.IMMDeviceEnumerator? _enumerator;
    private IntPtr _clientPtr;
    private ITimer? _debounceTimer;
    private string _pendingReason = string.Empty;
    private long _eventGeneration;
    private bool _pendingReplayAfterResolve;
    private bool _waitingForOwnProbe;
    private bool _pendingReplayAfterWriteCompleted;
    private int _busyRetryCount;
    private int _probeRetryCount;
    private int _readErrorRetryCount;
    private bool _eventsSubscribed;
    private bool _disposed;

    internal CallNoiseSyncService()
        : this(
            AudioController.SyncCallNoiseForDeviceChange,
            () => CallNoiseReductionController.CachedBackend != CallNoiseReductionBackendKind.None,
            () => CallNoiseReductionController.IsBackgroundProbeInFlight,
            () => CallNoiseReductionController.RemainingProbeCooldownMilliseconds,
            () => AudioController.IsCallNoiseWriteInFlight,
            AppLog.Error,
            (onBackendResolved, onProbeFailed, onWriteCompleted) =>
            {
                CallNoiseReductionController.BackendResolved += onBackendResolved;
                CallNoiseReductionController.BackgroundProbeFailed += onProbeFailed;
                AudioController.CallNoiseWriteCompleted += onWriteCompleted;
            },
            (onBackendResolved, onProbeFailed, onWriteCompleted) =>
            {
                CallNoiseReductionController.BackendResolved -= onBackendResolved;
                CallNoiseReductionController.BackgroundProbeFailed -= onProbeFailed;
                AudioController.CallNoiseWriteCompleted -= onWriteCompleted;
            },
            customRegisterNotifications: null,
            DefaultDebounceMilliseconds,
            DefaultBusyRetryMilliseconds,
            DefaultProbeCooldownRetryMilliseconds,
            DefaultReadErrorRetryMilliseconds,
            DefaultMaxBusyRetries,
            DefaultMaxProbeCooldownRetries,
            DefaultMaxReadErrorRetries)
    {
    }

    internal CallNoiseSyncService(
        Func<string, CallNoiseSyncOutcome> runSync,
        Func<bool> isBackendAvailable,
        Func<bool> isProbeInFlight,
        Func<long> remainingProbeCooldownMs,
        Func<bool> isWriteInFlight,
        Action<string, Exception> logError,
        Action<Action, Action, Action<bool, CallNoiseReductionWriteStatus>> subscribeEvents,
        Action<Action, Action, Action<bool, CallNoiseReductionWriteStatus>> unsubscribeEvents,
        Func<bool>? customRegisterNotifications,
        int debounceMilliseconds,
        int busyRetryMilliseconds,
        int probeCooldownRetryMilliseconds,
        int readErrorRetryMilliseconds,
        int maxBusyRetries,
        int maxProbeCooldownRetries,
        int maxReadErrorRetries,
        TimeProvider? timeProvider = null)
    {
        _client = new NotificationClient(ScheduleSync);
        _runSync = runSync;
        _isBackendAvailable = isBackendAvailable;
        _isProbeInFlight = isProbeInFlight;
        _remainingProbeCooldownMs = remainingProbeCooldownMs;
        _isWriteInFlight = isWriteInFlight;
        _logError = logError;
        _subscribeEvents = subscribeEvents;
        _unsubscribeEvents = unsubscribeEvents;
        _customRegisterNotifications = customRegisterNotifications;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _debounceMilliseconds = debounceMilliseconds;
        _busyRetryMilliseconds = busyRetryMilliseconds;
        _probeCooldownRetryMilliseconds = probeCooldownRetryMilliseconds;
        _readErrorRetryMilliseconds = readErrorRetryMilliseconds;
        _maxBusyRetries = maxBusyRetries;
        _maxProbeCooldownRetries = maxProbeCooldownRetries;
        _maxReadErrorRetries = maxReadErrorRetries;
    }

    internal static bool ShouldTriggerForStateChange(string? deviceId, int newState)
        => newState == CoreAudio.DeviceStateActive
           && !string.IsNullOrEmpty(deviceId)
           && deviceId.StartsWith("{0.0.0.", StringComparison.OrdinalIgnoreCase);

    internal static bool ShouldTriggerForDefaultChange(int flow, int role, string? deviceId)
        => flow == CoreAudio.DataFlowRender
           && role is CoreAudio.RoleMultimedia or CoreAudio.RoleCommunications
           && !string.IsNullOrEmpty(deviceId);

    internal void Start()
    {
        lock (_gate)
        {
            if (_disposed || _debounceTimer is not null)
                return;
        }

        if (_customRegisterNotifications is { } register)
        {
            bool registered;
            try
            {
                registered = register();
            }
            catch (Exception exception)
            {
                SafeLogError("Could not start call noise sync notifications", exception);
                return;
            }

            if (!registered)
                return;

            var attached = false;
            lock (_gate)
            {
                if (!_disposed && _debounceTimer is null)
                {
                    _debounceTimer = CreateDebounceTimer();
                    _eventsSubscribed = true;
                    attached = true;
                }
            }

            if (!attached)
                return;

            try
            {
                SubscribeEventsWithDisposeGuard();
            }
            catch (Exception exception)
            {
                RollbackFailedStart(enumerator: null, IntPtr.Zero, comRegistered: false, attached: true);
                SafeLogError("Could not subscribe call noise sync events", exception);
            }
            return;
        }

        CoreAudio.IMMDeviceEnumerator? enumerator = null;
        var clientPtr = IntPtr.Zero;
        var comRegistered = false;
        var comAttached = false;
        try
        {
            enumerator = CoreAudio.CreateEnumerator();
            clientPtr = Marshal.GetComInterfaceForObject<NotificationClient, CoreAudio.IMMNotificationClient>(_client);
            var hr = enumerator.RegisterEndpointNotificationCallback(clientPtr);
            if (hr != 0)
            {
                AppLog.Info($"Could not register audio endpoint notifications for call noise sync (hr=0x{hr:X8})");
                ReleaseComPair(enumerator, clientPtr, registered: false);
                return;
            }
            comRegistered = true;

            lock (_gate)
            {
                if (!_disposed && _debounceTimer is null)
                {
                    _debounceTimer = CreateDebounceTimer();
                    _enumerator = enumerator;
                    _clientPtr = clientPtr;
                    _eventsSubscribed = true;
                    comAttached = true;
                }
            }

            if (!comAttached)
            {
                ReleaseComPair(enumerator, clientPtr, registered: true);
                return;
            }

            SubscribeEventsWithDisposeGuard();
        }
        catch (Exception exception)
        {
            AppLog.Info($"Could not start audio endpoint notifications for call noise sync: {exception.Message}");
            RollbackFailedStart(enumerator, clientPtr, comRegistered, comAttached);
        }
    }

    private void RollbackFailedStart(
        CoreAudio.IMMDeviceEnumerator? enumerator,
        IntPtr clientPtr,
        bool comRegistered,
        bool attached)
    {
        if (!attached)
        {
            ReleaseComPair(enumerator, clientPtr, comRegistered);
            return;
        }

        // Only release resources still owned by this instance so a concurrent Dispose() cannot
        // double-release the COM pair or timer.
        ITimer? ownedTimer = null;
        CoreAudio.IMMDeviceEnumerator? ownedEnumerator = null;
        var ownedClientPtr = IntPtr.Zero;
        var ownedUnsubscribe = false;
        lock (_gate)
        {
            if (enumerator is not null)
            {
                if (ReferenceEquals(_enumerator, enumerator))
                {
                    ownedEnumerator = _enumerator;
                    _enumerator = null;
                    ownedClientPtr = _clientPtr;
                    _clientPtr = IntPtr.Zero;
                    ownedTimer = _debounceTimer;
                    _debounceTimer = null;
                    ownedUnsubscribe = _eventsSubscribed;
                    _eventsSubscribed = false;
                }
            }
            else if (_enumerator is null && _debounceTimer is not null)
            {
                ownedTimer = _debounceTimer;
                _debounceTimer = null;
                ownedUnsubscribe = _eventsSubscribed;
                _eventsSubscribed = false;
            }
        }

        ownedTimer?.Dispose();
        if (ownedUnsubscribe)
            SafeUnsubscribeEvents();
        ReleaseComPair(ownedEnumerator, ownedClientPtr, comRegistered);
    }

    private void SubscribeEventsWithDisposeGuard()
    {
        _subscribeEvents(OnBackendResolved, OnBackgroundProbeFailed, OnWriteCompleted);
        AudioController.CallNoiseSlotReleased += OnSlotReleased;
        bool disposedDuringSubscribe;
        lock (_gate)
            disposedDuringSubscribe = _disposed;

        if (disposedDuringSubscribe)
            SafeUnsubscribeEvents();
    }

    private void SafeUnsubscribeEvents()
    {
        try
        {
            AudioController.CallNoiseSlotReleased -= OnSlotReleased;
            _unsubscribeEvents(OnBackendResolved, OnBackgroundProbeFailed, OnWriteCompleted);
        }
        catch (Exception exception)
        {
            SafeLogError("Could not unsubscribe call noise sync events", exception);
        }
    }

    private long ResolveCooldownDelay(long reportedRetryAfterMs)
    {
        var delay = reportedRetryAfterMs > 0 ? reportedRetryAfterMs : _probeCooldownRetryMilliseconds;
        return Math.Min(Math.Max(delay, 1), MaxCooldownRetryMilliseconds);
    }

    private ITimer CreateDebounceTimer()
        => _timeProvider.CreateTimer(OnDebounceTick, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);

    private void ScheduleTickLocked(long delayMilliseconds)
        => _debounceTimer?.Change(TimeSpan.FromMilliseconds(delayMilliseconds), Timeout.InfiniteTimeSpan);

    internal void ScheduleSync(string reason)
    {
        lock (_gate)
        {
            if (_disposed || _debounceTimer is null)
                return;

            _eventGeneration++;
            _pendingReason = reason;
            _busyRetryCount = 0;
            _probeRetryCount = 0;
            _readErrorRetryCount = 0;
            _waitingForOwnProbe = false;
            ScheduleTickLocked(_debounceMilliseconds);
        }
    }

    private void OnBackendResolved()
    {
        lock (_gate)
        {
            if (_disposed || !_pendingReplayAfterResolve || _debounceTimer is null)
                return;

            _pendingReplayAfterResolve = false;
            _waitingForOwnProbe = false;
            _probeRetryCount = 0;
            if (string.IsNullOrEmpty(_pendingReason))
                _pendingReason = "backend-resolved";
            ScheduleTickLocked(_debounceMilliseconds);
        }
    }

    private void OnBackgroundProbeFailed()
    {
        lock (_gate)
        {
            if (_disposed || !_pendingReplayAfterResolve || _debounceTimer is null)
                return;

            if (_waitingForOwnProbe)
            {
                // A probe launched after this device change already completed without finding a backend.
                _pendingReplayAfterResolve = false;
                _waitingForOwnProbe = false;
                return;
            }

            if (_probeRetryCount < _maxProbeCooldownRetries)
            {
                // The failed probe may have started before the headset arrived; schedule one retry
                // strictly after its cooldown window closes.
                _probeRetryCount++;
                ScheduleTickLocked(ResolveCooldownDelay(_remainingProbeCooldownMs()));
            }
            else
            {
                _pendingReplayAfterResolve = false;
            }
        }
    }

    private void OnSlotReleased() => OnWriteCompleted(default, default);

    private void OnWriteCompleted(bool target, CallNoiseReductionWriteStatus status)
    {
        lock (_gate)
        {
            if (_disposed || !_pendingReplayAfterWriteCompleted || _debounceTimer is null)
                return;

            _pendingReplayAfterWriteCompleted = false;
            _busyRetryCount = 0;
            if (string.IsNullOrEmpty(_pendingReason))
                _pendingReason = "write-completed";
            ScheduleTickLocked(_debounceMilliseconds);
        }
    }

    private void OnDebounceTick(object? state)
    {
        // System timers run on the ThreadPool; an unhandled exception here terminates
        // the process, so contain everything including preference reads and retry scheduling.
        try
        {
            string reason;
            long generation;
            lock (_gate)
            {
                if (_disposed)
                    return;

                reason = _pendingReason;
                generation = _eventGeneration;
            }

            var outcome = _runSync(reason);

            lock (_gate)
            {
                if (_disposed || _debounceTimer is null || _eventGeneration != generation)
                    return;

                switch (outcome.Result)
                {
                    case CallNoiseSyncAttemptResult.DeferredNoBackend:
                        _readErrorRetryCount = 0;
                        // Read in-flight state before availability: CallNoiseReductionController
                        // publishes CachedBackend before clearing _probeInFlight, so checking
                        // availability first can observe (false, false) and drop the replay.
                        var probeStillInFlight = _isProbeInFlight();
                        if (_isBackendAvailable() || outcome.ProbeStatus == CallNoiseProbeScheduleStatus.AlreadyResolved)
                        {
                            // Probe finished between runSync checking the cache and re-acquiring _gate.
                            _pendingReplayAfterResolve = false;
                            _waitingForOwnProbe = false;
                            _probeRetryCount = 0;
                            ScheduleTickLocked(_debounceMilliseconds);
                        }
                        else if (outcome.ProbeStatus == CallNoiseProbeScheduleStatus.Started)
                        {
                            if (!probeStillInFlight)
                            {
                                // Our probe already exited before we re-acquired _gate.
                                _pendingReplayAfterResolve = false;
                                _waitingForOwnProbe = false;
                            }
                            else
                            {
                                _pendingReplayAfterResolve = true;
                                _waitingForOwnProbe = true;
                            }
                        }
                        else if (outcome.ProbeStatus == CallNoiseProbeScheduleStatus.InFlight)
                        {
                            _waitingForOwnProbe = false;
                            if (!probeStillInFlight)
                            {
                                // The earlier in-flight probe already exited before we re-acquired _gate.
                                if (_probeRetryCount < _maxProbeCooldownRetries)
                                {
                                    _pendingReplayAfterResolve = true;
                                    _probeRetryCount++;
                                    ScheduleTickLocked(ResolveCooldownDelay(_remainingProbeCooldownMs()));
                                }
                                else
                                {
                                    _pendingReplayAfterResolve = false;
                                }
                            }
                            else
                            {
                                _pendingReplayAfterResolve = true;
                            }
                        }
                        else
                        {
                            _waitingForOwnProbe = false;
                            if (_probeRetryCount < _maxProbeCooldownRetries)
                            {
                                _pendingReplayAfterResolve = true;
                                _probeRetryCount++;
                                ScheduleTickLocked(ResolveCooldownDelay(outcome.RetryAfterMilliseconds));
                            }
                            else
                            {
                                _pendingReplayAfterResolve = false;
                            }
                        }
                        break;

                    case CallNoiseSyncAttemptResult.DeferredBusy:
                        _readErrorRetryCount = 0;
                        _waitingForOwnProbe = false;
                        if (!_isWriteInFlight())
                        {
                            // In-flight write finished between TryBeginCallNoiseWrite and re-acquiring _gate.
                            _pendingReplayAfterWriteCompleted = false;
                            _busyRetryCount = 0;
                            ScheduleTickLocked(_debounceMilliseconds);
                        }
                        else
                        {
                            _pendingReplayAfterWriteCompleted = true;
                            if (_busyRetryCount < _maxBusyRetries)
                            {
                                _busyRetryCount++;
                                ScheduleTickLocked(_busyRetryMilliseconds);
                            }
                        }
                        break;

                    case CallNoiseSyncAttemptResult.DeferredWriteError:
                    case CallNoiseSyncAttemptResult.DeferredReadError:
                        _pendingReplayAfterResolve = false;
                        _waitingForOwnProbe = false;
                        _pendingReplayAfterWriteCompleted = false;
                        _busyRetryCount = 0;
                        _probeRetryCount = 0;
                        if (_readErrorRetryCount < _maxReadErrorRetries)
                        {
                            _readErrorRetryCount++;
                            ScheduleTickLocked(_readErrorRetryMilliseconds);
                        }
                        else
                        {
                            _readErrorRetryCount = 0;
                        }
                        break;

                    default:
                        _pendingReplayAfterResolve = false;
                        _waitingForOwnProbe = false;
                        _pendingReplayAfterWriteCompleted = false;
                        _busyRetryCount = 0;
                        _probeRetryCount = 0;
                        _readErrorRetryCount = 0;
                        break;
                }
            }
        }
        catch (Exception exception)
        {
            SafeLogError("Call noise reduction debounce tick failed", exception);
        }
    }

    private void SafeLogError(string message, Exception exception)
    {
        try
        {
            _logError(message, exception);
        }
        catch
        {
        }
    }

    public void Dispose()
    {
        ITimer? timer;
        CoreAudio.IMMDeviceEnumerator? enumerator;
        IntPtr clientPtr;
        bool unsubscribe;
        lock (_gate)
        {
            if (_disposed)
                return;

            _disposed = true;
            timer = _debounceTimer;
            _debounceTimer = null;
            enumerator = _enumerator;
            _enumerator = null;
            clientPtr = _clientPtr;
            _clientPtr = IntPtr.Zero;
            unsubscribe = _eventsSubscribed;
            _eventsSubscribed = false;
        }

        timer?.Dispose();
        if (unsubscribe)
            SafeUnsubscribeEvents();
        ReleaseComPair(enumerator, clientPtr, registered: true);
    }

    private static void ReleaseComPair(
        CoreAudio.IMMDeviceEnumerator? enumerator,
        IntPtr clientPtr,
        bool registered)
    {
        if (enumerator is not null && clientPtr != IntPtr.Zero && registered)
        {
            try
            {
                _ = enumerator.UnregisterEndpointNotificationCallback(clientPtr);
            }
            catch (Exception exception)
            {
                AppLog.Info($"Could not unregister audio endpoint notifications: {exception.Message}");
            }
        }

        if (clientPtr != IntPtr.Zero)
            Marshal.Release(clientPtr);

        if (enumerator is not null)
            Marshal.ReleaseComObject(enumerator);
    }

    [ComVisible(true)]
    [ClassInterface(ClassInterfaceType.None)]
    private sealed class NotificationClient(Action<string> onEvent) : CoreAudio.IMMNotificationClient
    {
        public int OnDeviceStateChanged(string deviceId, int newState)
        {
            if (ShouldTriggerForStateChange(deviceId, newState))
                onEvent($"state-active:{deviceId}");
            return 0;
        }

        public int OnDeviceAdded(string deviceId) => 0;

        public int OnDeviceRemoved(string deviceId) => 0;

        public int OnDefaultDeviceChanged(int flow, int role, string? defaultDeviceId)
        {
            if (ShouldTriggerForDefaultChange(flow, role, defaultDeviceId))
                onEvent($"default:{defaultDeviceId}");
            return 0;
        }

        public int OnPropertyValueChanged(string deviceId, CoreAudio.PropertyKey key) => 0;
    }
}
