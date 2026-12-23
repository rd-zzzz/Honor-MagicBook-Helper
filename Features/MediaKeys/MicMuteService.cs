using System.Runtime.InteropServices;

namespace HonorMagicBookHelper;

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
    private CoreAudio.IMMDeviceEnumerator? _enumerator;
    private CoreAudio.IAudioEndpointVolume? _volume;
    private MuteCallback? _callback;
    private DeviceNotificationClient? _notificationClient;
    private IntPtr _notificationPointer;
    private string? _endpointId;
    private bool _failureLogged;
    private bool _disposed;
    // What was last written to the indicator: -1 - unknown, 0 - off, 1 - lit.
    // The audio engine notification arrives on every change of the microphone
    // volume as well, but a BIOS call is needed only when the mute flag itself changes.
    private int _ledState = -1;

    /// <summary>Brings the indicator to the current microphone state.</summary>
    internal void Sync()
    {
        lock (_gate)
        {
            if (_disposed)
                return;

            var volume = Resolve();
            if (volume is null || volume.GetMute(out var muted) != 0)
                return;

            // The firmware could have turned the indicator off during sleep, so the write is mandatory.
            // Sync runs on startup and resume without a key press, so it must not trigger UAC.
            UpdateLed(muted, force: true, allowElevation: false);
        }
    }

    /// <summary>
    /// Toggles the microphone and the indicator and returns the new state:
    /// true - muted. null - the toggle failed, the reason is already in the log.
    /// Called from the WMI event handler.
    /// </summary>
    internal bool? Toggle()
    {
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

            var target = !muted;
            var setStatus = volume.SetMute(target, IntPtr.Zero);
            if (setStatus != 0)
            {
                // The endpoint could have disappeared together with the device - the next
                // call will find it again.
                AppLog.Error($"Could not set microphone mute state (0x{setStatus:X8})");
                Release();
                return null;
            }

            UpdateLed(target, force: false, allowElevation: true);
            AppLog.Info($"Microphone {(target ? "muted" : "unmuted")} by Fn key");
            return target;
        }
    }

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

                if (_volume is not null && id == _endpointId)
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
    /// Brings the indicator to the microphone state. Without force the write is skipped
    /// if the indicator is already in the right position: a mute change via the key also
    /// produces an audio engine notification, and the LED would be written twice.
    /// </summary>
    private void UpdateLed(bool muted, bool force, bool allowElevation)
    {
        var state = muted ? 1 : 0;
        if (Interlocked.Exchange(ref _ledState, state) == state && !force)
            return;

        if (!MicMuteLedController.TrySet(muted, allowElevation))
            Interlocked.CompareExchange(ref _ledState, -1, state);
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
    /// The notification comes from the audio engine and must not be delayed,
    /// so the BIOS access goes to the thread pool.
    /// </summary>
    private sealed class MuteCallback(MicMuteService owner) : CoreAudio.IAudioEndpointVolumeCallback
    {
        public int OnNotify(IntPtr notificationData)
        {
            if (notificationData == IntPtr.Zero || owner._disposed)
                return 0;

            var muted = Marshal.ReadInt32(notificationData, CoreAudio.MutedOffset) != 0;
            if (Volatile.Read(ref owner._ledState) != (muted ? 1 : 0))
                _ = Task.Run(() => owner.UpdateLed(muted, force: false, allowElevation: false));
            return 0;
        }
    }
}
