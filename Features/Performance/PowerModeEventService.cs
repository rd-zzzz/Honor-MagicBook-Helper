using System.Collections.Concurrent;
using System.Management;

namespace HonorMagicBookHelper;

internal sealed class PowerModeEventService : IDisposable
{
    // Microphone key; the code matches KEY_MICMUTE from huawei-wmi.
    private const uint MicMuteKeyCode = 0x287;

    // Camera key. The code was captured from a MagicBook Pro 14: huawei-wmi reports it
    // as KEY_WLAN, but on this keyboard F8 is exactly the camera.
    private const uint CameraKeyCode = 0x288;

    // Screenshot key on F12. The code was captured from a MagicBook Pro 14. Along with the event
    // the firmware sends the scan code E0_78 without a virtual key, so neither Windows
    // nor PC Manager can assign an action to it. The scan code differs between models
    // (E0_77 has also been seen), while the event follows the same scheme as F7 and F8.
    private const uint ScreenshotKeyCode = 0x28E;

    // Touchpad key F3. The panel is switched off and on by the firmware itself, and the event
    // carries the ready-made state: there are separate codes for off and for on.
    // Neither a registry flag nor the device state changes in the process.
    private const uint TouchpadOffKeyCode = 0x2A3;
    private const uint TouchpadOnKeyCode = 0x283;

    // Fn+R key. It used to be handled by the Honor PC Manager OSD: it switched
    // the panel refresh rate and showed its own card. The event only reveals
    // the fact of the press itself, so the application picks the refresh rate on its own.
    private const uint RefreshRateKeyCode = 0x2A7;

    // F10 opens HONOR PC Manager while it is installed. The firmware reports the
    // key with the same code huawei-wmi maps to KEY_CONFIG (the Huawei M button
    // and the HONOR share key), and with the manager removed nothing handles it.
    private const uint ControlPanelKeyCode = 0x28A;

    // The HONOR YOYO key. huawei-wmi maps it to KEY_NOTIFICATION_CENTER: Honor PC Manager
    // opened its own message centre, and with the manager removed the key does nothing at
    // all. It is a software action like F7, so it can be given to the mapping as well.
    private const uint YoyoKeyCode = 0x28B;

    // The key toggles state, so an extra event would be expensive.
    // On the machine tested, one press produces exactly one event, but with other
    // firmware this is not guaranteed. The threshold is suppressing - the countdown is extended
    // even by a suppressed event - so a burst of any length yields exactly one
    // toggle, from the first event and without delay.
    private const int HotkeyDebounceMilliseconds = 400;

    private readonly Action<bool> _onModeChanged;
    // The quiet variant: updates the icon and the state, but does not show a card.
    // The HUNTER event reports the mode, not an Fn+P press, and a "disabled" card
    // would be false here.
    private readonly Action<bool>? _onModeChangedSilent;
    private readonly Action<KeyboardBacklightLevel> _onBacklightChanged;
    private readonly Action _onMicMuteKey;
    private readonly Action _onCameraKey;
    private readonly Action _onScreenshotKey;
    private readonly Action<bool> _onTouchpadChanged;
    private readonly Action _onRefreshRateKey;
    private readonly Action _onControlPanelKey;
    private readonly Action? _onYoyoKey;
    private readonly Func<bool>? _shouldIgnoreBacklightEvent;
    private static readonly int[] ReconnectDelaysMilliseconds = [2_000, 5_000, 15_000, 30_000, 30_000];

    private readonly Lock _watcherLock = new();
    private ManagementEventWatcher? _watcher;
    private int _reconnectGeneration;
    private volatile bool _disposed;
    private long _lastEventTime = -500;
    // Negative values, so that soon after system boot, when
    // TickCount64 is still small, the first press does not fall under its own threshold.
    private long _lastMicMuteKeyTime = -HotkeyDebounceMilliseconds;
    private long _lastCameraKeyTime = -HotkeyDebounceMilliseconds;
    private long _lastScreenshotKeyTime = -HotkeyDebounceMilliseconds;
    // The touchpad has two codes for one press, so the countdown is shared by the pair.
    private long _lastTouchpadKeyTime = -HotkeyDebounceMilliseconds;
    private long _lastRefreshRateKeyTime = -HotkeyDebounceMilliseconds;
    private long _lastControlPanelKeyTime = -HotkeyDebounceMilliseconds;
    private long _lastYoyoKeyTime = -HotkeyDebounceMilliseconds;
    // Codes that reach the application without a handler are written to the log once:
    // this is how a key that does nothing on a particular model can be reported.
    private readonly ConcurrentDictionary<uint, byte> _reportedUnknownCodes = new();

    internal PowerModeEventService(
        Action<bool> onModeChanged,
        Action<KeyboardBacklightLevel> onBacklightChanged,
        Action onMicMuteKey,
        Action onCameraKey,
        Action onScreenshotKey,
        Action<bool> onTouchpadChanged,
        Action onRefreshRateKey,
        Action onControlPanelKey,
        Func<bool>? shouldIgnoreBacklightEvent = null,
        Action<bool>? onModeChangedSilent = null,
        Action? onYoyoKey = null)
    {
        _onModeChanged = onModeChanged;
        _onModeChangedSilent = onModeChangedSilent;
        _onBacklightChanged = onBacklightChanged;
        _onMicMuteKey = onMicMuteKey;
        _onCameraKey = onCameraKey;
        _onScreenshotKey = onScreenshotKey;
        _onTouchpadChanged = onTouchpadChanged;
        _onRefreshRateKey = onRefreshRateKey;
        _onControlPanelKey = onControlPanelKey;
        _onYoyoKey = onYoyoKey;
        _shouldIgnoreBacklightEvent = shouldIgnoreBacklightEvent;
    }

    internal void Start()
    {
        lock (_watcherLock)
        {
            if (_disposed || _watcher is not null)
                return;

            StartWatcherLocked();
        }
    }

    public void Dispose()
    {
        lock (_watcherLock)
        {
            if (_disposed)
                return;

            _disposed = true;
            _reconnectGeneration++;
            StopWatcherLocked();
        }
    }

    private void StartWatcherLocked()
    {
        var scope = new ManagementScope(@"\\.\root\wmi");
        scope.Connect();
        var watcher = new ManagementEventWatcher(scope, new WqlEventQuery("SELECT * FROM OemWMIEvent"));
        watcher.EventArrived += OnEventArrived;
        watcher.Stopped += OnWatcherStopped;
        watcher.Start();
        _watcher = watcher;
    }

    private void StopWatcherLocked()
    {
        var watcher = Interlocked.Exchange(ref _watcher, null);
        if (watcher is null)
            return;

        watcher.EventArrived -= OnEventArrived;
        watcher.Stopped -= OnWatcherStopped;
        try
        {
            watcher.Stop();
        }
        catch (ManagementException)
        {
        }
        catch (System.Runtime.InteropServices.COMException)
        {
        }
        finally
        {
            watcher.Dispose();
        }
    }

    private void OnWatcherStopped(object sender, StoppedEventArgs eventArgs)
    {
        int generation;
        lock (_watcherLock)
        {
            if (_disposed || !ReferenceEquals(sender, _watcher))
                return;

            StopWatcherLocked();
            generation = ++_reconnectGeneration;
        }

        AppLog.Error($"HONOR WMI event monitoring stopped ({eventArgs.Status}); scheduling reconnect");
        ScheduleReconnect(attempt: 0, generation);
    }

    private void ScheduleReconnect(int attempt, int generation)
    {
        if (_disposed || attempt >= ReconnectDelaysMilliseconds.Length)
            return;

        var delay = ReconnectDelaysMilliseconds[attempt];
        _ = Task.Run(async () =>
        {
            await Task.Delay(delay).ConfigureAwait(false);
            if (_disposed)
                return;

            try
            {
                lock (_watcherLock)
                {
                    if (_disposed || generation != _reconnectGeneration)
                        return;

                    StartWatcherLocked();
                }

                AppLog.Info("HONOR WMI event monitoring restored");
            }
            catch (Exception exception)
            {
                lock (_watcherLock)
                {
                    if (_disposed || generation != _reconnectGeneration)
                        return;

                    StopWatcherLocked();
                }

                if (attempt + 1 < ReconnectDelaysMilliseconds.Length)
                {
                    AppLog.Error($"HONOR WMI reconnect attempt {attempt + 1} failed", exception);
                    ScheduleReconnect(attempt + 1, generation);
                }
                else
                {
                    AppLog.Error("HONOR WMI event monitoring could not be restored after retries", exception);
                }
            }
        });
    }

    private void OnEventArrived(object sender, EventArrivedEventArgs eventArgs)
    {
        try
        {
            ProcessEvent(eventArgs);
        }
        catch (Exception exception)
        {
            AppLog.Error("HONOR WMI event processing failed", exception);
        }
    }

    private void ProcessEvent(EventArrivedEventArgs eventArgs)
    {
        using var newEvent = eventArgs.NewEvent;
        var value = newEvent?.Properties["Force"]?.Value;
        if (value is null)
            return;

        var code = Convert.ToUInt32(value) & 0xFFFF;
        if (code == MicMuteKeyCode)
        {
            if (Accept(ref _lastMicMuteKeyTime))
                _onMicMuteKey();
            return;
        }

        if (code == CameraKeyCode)
        {
            if (Accept(ref _lastCameraKeyTime))
                _onCameraKey();
            return;
        }

        if (code == ScreenshotKeyCode)
        {
            if (Accept(ref _lastScreenshotKeyTime))
                _onScreenshotKey();
            return;
        }

        if (code is TouchpadOffKeyCode or TouchpadOnKeyCode)
        {
            if (Accept(ref _lastTouchpadKeyTime))
                _onTouchpadChanged(code == TouchpadOffKeyCode);
            return;
        }

        if (code == RefreshRateKeyCode)
        {
            if (Accept(ref _lastRefreshRateKeyTime))
                _onRefreshRateKey();
            return;
        }

        if (code == ControlPanelKeyCode)
        {
            if (Accept(ref _lastControlPanelKeyTime))
                _onControlPanelKey();
            return;
        }

        if (code == YoyoKeyCode)
        {
            if (Accept(ref _lastYoyoKeyTime))
                _onYoyoKey?.Invoke();
            return;
        }

        if (code is 0x2B1 or 0x2B2 or 0x2B3)
        {
            // Right after wake the firmware re-initializes the backlight and emits
            // a spurious level event; ignoring it prevents a false manual override.
            if (_shouldIgnoreBacklightEvent?.Invoke() == true)
                return;

            var level = code switch
            {
                0x2B1 => KeyboardBacklightLevel.Off,
                0x2B2 => KeyboardBacklightLevel.Low,
                _ => KeyboardBacklightLevel.High
            };
            HardwareSettings.KeyboardBacklight = level;
            // The firmware changed the level; the cached snapshot still holds the previous
            // one and is preferred while fresh, so the panel and the tooltip would show the
            // old level until the next sensor read.
            HardwareSensorController.NoteWrittenBacklight(level);
            _onBacklightChanged(level);
            return;
        }

        if (code == 0x2A8)
        {
            // HUNTER on gaming models (issue #7). The event reports the resulting
            // mode, not a press, so a repeat is harmless and no threshold is needed.
            HardwareSettings.HunterModeActive = true;
            HardwareSettings.PerformanceModeActive = false;
            // Not _onModeChanged: that one sets the "Fn+P pressed" flag and would show
            // a card about the mode being switched off, even though the person switched to HUNTER.
            _onModeChangedSilent?.Invoke(false);
            return;
        }

        if (code is not (0x2A0 or 0x2A1 or 0x2A6))
        {
            if (_reportedUnknownCodes.TryAdd(code, 0))
                AppLog.Info($"Unhandled HONOR WMI event 0x{code:X}");
            return;
        }

        var now = Environment.TickCount64;
        if (now - Interlocked.Read(ref _lastEventTime) < 500)
            return;

        Interlocked.Exchange(ref _lastEventTime, now);
        // 0x2A6 reports only the fact of a toggle, so the new state
        // is taken from the actual value in the registry: the copy read when the
        // service was created went stale after a mode change from the menu or a sensor
        // poll, and the toggle started from the wrong state.
        var newState = code switch
        {
            0x2A0 => false,
            0x2A1 => true,
            _ => !HardwareSettings.PerformanceModeActive
        };
        HardwareSettings.HunterModeActive = false;
        HardwareSettings.PerformanceModeActive = newState;
        _onModeChanged(newState);
    }

    /// <summary>
    /// Lets the first event of a burst through and suppresses the rest. The countdown is moved
    /// forward by a suppressed event too: while the firmware repeats the press, the threshold does not expire.
    /// </summary>
    private static bool Accept(ref long lastTime)
    {
        var now = Environment.TickCount64;
        var previous = Interlocked.Exchange(ref lastTime, now);
        return now - previous >= HotkeyDebounceMilliseconds;
    }
}
