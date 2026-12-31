using System.Collections.Concurrent;
using System.Management;

namespace HonorMagicBookHelper;

internal sealed class PowerModeEventService : IDisposable
{
    // Microphone key; the code matches KEY_MICMUTE from huawei-wmi.
    private const uint MicMuteKeyCode = 0x287;

    // Camera key. Mainline Linux huawei-wmi maps 0x288 to KEY_CAMERA_ACCESS_TOGGLE
    // (0x289 is KEY_WLAN); on MagicBook keyboards F8 is the camera privacy key.
    private const uint CameraKeyCode = 0x288;

    // Screenshot key on F12. The code was captured from a MagicBook Pro 14. Along with the event
    // the firmware sends the scan code E0_78 without a virtual key, so neither Windows
    // nor PC Manager can assign an action to it. The scan code differs between models
    // (E0_77 has also been seen), while the event follows the same scheme as F7 and F8.
    // Note: PC Manager's HSPPPlugin.dll (0x6494A) also routes 0x28E to a power/performance
    // policy callback on some platforms; keep the F12 binding here until a conflicting model
    // is confirmed in the field.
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
    // Older Honor models report Fn+R with 0x2C0 instead of 0x2A7; pending live confirmation
    // on legacy firmware.
    private const uint LegacyRefreshRateKeyCode = 0x2C0;

    // Power and Thunderbolt alerts reported by firmware on some models; pending
    // live confirmation across models other than ZQC-P.
    private const uint WeakChargerEventCode = 0x296;
    // 0x293 is claimed as USB-C power error by some Honor utilities, but mainline Linux
    // huawei-wmi maps 0x293 to KEY_KBDILLUMTOGGLE (KE_IGNORE for ALS spam). Log once
    // instead of alerting until confirmed per model.
    private const uint AmbiguousUsbCOrBacklightEventCode = 0x293;
    private const uint ThunderboltPowerErrorEventCode = 0x2C2;

    // Performance mode failure / fallback event reported by some models (H-Super logs it as
    // PowerFail; Huawei-WMI #118 uses it alongside 0x2A0/0x2A1/0x2A6/0x2A8 to re-read GTUB).
    private const uint PerformanceModeFailedEventCode = 0x2A5;
    // Fn+Space keyboard backlight Auto mode on models with an ambient light sensor
    // (Art 14 MRA-XXX, Pro 16 DRA-XX/DRB-P); logged only until Auto UI exists.
    private const uint KeyboardBacklightAutoEventCode = 0x2B4;

    // Magnetic camera events seen on MagicBook Art 14 (MRA/MRB): 0x2E0/0x2E1 fire when the
    // module leaves/enters its storage slot (confirmed by art14-helper #36), and 0x2E2/0x2E3
    // report orientation changes / top-mount events. Logged with clear names without binding actions.
    private const uint CameraSlotRemovedEventCode = 0x2E0;
    private const uint CameraSlotStoredEventCode = 0x2E1;
    private const uint CameraOrientationFaceUserEventCode = 0x2E2;
    private const uint CameraOrientationFaceAwayEventCode = 0x2E3;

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
    private readonly Action<ChargerEventKind>? _onChargerEvent;
    private readonly Action? _onModeRefreshRequested;
    private readonly Action? _onSilentModeRefreshRequested;
    private readonly Action<MagneticCameraEventKind>? _onMagneticCameraEvent;
    private readonly Func<bool>? _shouldIgnoreBacklightEvent;
    private readonly Func<bool>? _areHotkeysEnabled;
    private readonly ResilientWmiWatcher _watcher;
    private volatile bool _disposed;
    private const int PowerModeDebounceMilliseconds = 500;
    private const int ToggleAfterExplicitSuppressMilliseconds = 1500;
    private long _lastEventTime = -PowerModeDebounceMilliseconds;
    private long _lastExplicitPowerModeTime = -ToggleAfterExplicitSuppressMilliseconds;
    private long _lastSilentModeRefreshTime = -PowerModeDebounceMilliseconds;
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
    // Known diagnostic/log-only codes are deduplicated separately so the self-test report's
    // "Observed unknown OemWMIEvent" line only lists genuinely unhandled firmware codes.
    private readonly ConcurrentDictionary<uint, byte> _loggedKnownCodes = new();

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
        Action? onYoyoKey = null,
        Func<bool>? areHotkeysEnabled = null,
        Action<ChargerEventKind>? onChargerEvent = null,
        Action? onModeRefreshRequested = null,
        Action? onSilentModeRefreshRequested = null,
        Action<MagneticCameraEventKind>? onMagneticCameraEvent = null)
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
        _onChargerEvent = onChargerEvent;
        _onModeRefreshRequested = onModeRefreshRequested;
        _onSilentModeRefreshRequested = onSilentModeRefreshRequested;
        _onMagneticCameraEvent = onMagneticCameraEvent;
        _shouldIgnoreBacklightEvent = shouldIgnoreBacklightEvent;
        _areHotkeysEnabled = areHotkeysEnabled;
        _watcher = new ResilientWmiWatcher(
            @"\\.\root\wmi",
            "SELECT * FROM OemWMIEvent",
            "HONOR WMI event",
            OnEventArrived);
    }

    internal IReadOnlyList<uint> GetObservedUnknownCodes()
        => _reportedUnknownCodes.Keys.OrderBy(code => code).ToArray();

    internal IReadOnlyList<uint> GetObservedDiagnosticCodes()
        => _loggedKnownCodes.Keys.OrderBy(code => code).ToArray();

    internal void Start()
    {
        if (!_disposed)
            _watcher.Sync(shouldRun: true, throwOnError: false);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _watcher.Dispose();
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

    internal enum HotkeyEventAction
    {
        Ignore,
        SyncOnly,
        Handle
    }

    internal static string? DescribeDiagnosticEvent(uint code) => code switch
    {
        // PowerPolicyPlugin.dll SmartPowerEvent / policy notifications (log-only until
        // verified across multiple models; never pop alerts blindly).
        0x297 => "voltage abnormal",
        0x298 => "current abnormal",
        0x299 => "notify ID message",
        0x29A => "cell voltage abnormal",
        0x29B => "charging abnormal",
        0x29C => "NTC temperature abnormal",
        0x29D => "cell voltage high",
        0x29E => "battery permanent failure status",
        0x29F => "power policy status notice",
        0x2A9 => "heat protection entered",
        0x2AA => "heat protection exited",
        0x2E9 => "power policy notice",
        // LCD_Service.exe MonitorHDMICallback HDMI/MUX notifications.
        0x279 => "HDMI mux to dGPU",
        0x27A => "HDMI mux to iGPU",
        0x27B => "HDMI plugged in",
        0x27C => "HDMI plugged out",
        _ => null
    };

    internal static HotkeyEventAction ClassifyEvent(uint code, bool hotkeysEnabled)
    {
        if (code is 0x2A5 or 0x2A6 or 0x2A8
            or WeakChargerEventCode or AmbiguousUsbCOrBacklightEventCode or ThunderboltPowerErrorEventCode
            or KeyboardBacklightAutoEventCode
            or CameraSlotRemovedEventCode or CameraSlotStoredEventCode
            or CameraOrientationFaceUserEventCode or CameraOrientationFaceAwayEventCode
            or 0x2E5 or 0x2E6 or 0x2E7 or 0x2E8
            || DescribeDiagnosticEvent(code) is not null)
            return HotkeyEventAction.SyncOnly;

        if (code is 0x2B1 or 0x2B2 or 0x2B3 or 0x2A0 or 0x2A1)
            return hotkeysEnabled ? HotkeyEventAction.Handle : HotkeyEventAction.SyncOnly;

        return hotkeysEnabled ? HotkeyEventAction.Handle : HotkeyEventAction.Ignore;
    }

    internal static ChargerEventKind? TryMapChargerEvent(uint code) => code switch
    {
        WeakChargerEventCode => ChargerEventKind.WeakCharger,
        ThunderboltPowerErrorEventCode => ChargerEventKind.ThunderboltPowerError,
        _ => null
    };

    private void ProcessEvent(EventArrivedEventArgs eventArgs)
    {
        using var newEvent = eventArgs.NewEvent;
        var value = newEvent?.Properties["Force"]?.Value;
        if (value is null)
            return;

        var code = Convert.ToUInt32(value) & 0xFFFF;
        var hotkeysEnabled = _areHotkeysEnabled?.Invoke() ?? true;
        var eventAction = ClassifyEvent(code, hotkeysEnabled);
        if (code is MicMuteKeyCode or CameraKeyCode or ScreenshotKeyCode
            or TouchpadOffKeyCode or TouchpadOnKeyCode
            or RefreshRateKeyCode or LegacyRefreshRateKeyCode
            or ControlPanelKeyCode or YoyoKeyCode
            && eventAction == HotkeyEventAction.Ignore)
        {
            return;
        }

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

        if (code is RefreshRateKeyCode or LegacyRefreshRateKeyCode)
        {
            if (Accept(ref _lastRefreshRateKeyTime))
                _onRefreshRateKey();
            return;
        }

        if (TryMapChargerEvent(code) is { } chargerEvent)
        {
            AppLog.Info($"HONOR WMI power event 0x{code:X} ({chargerEvent})");
            _onChargerEvent?.Invoke(chargerEvent);
            return;
        }

        if (code == AmbiguousUsbCOrBacklightEventCode)
        {
            if (_loggedKnownCodes.TryAdd(code, 0))
                AppLog.Info($"HONOR WMI event 0x{code:X} (ambiguous USB-C power error vs KEY_KBDILLUMTOGGLE/ALS, log-only)");
            return;
        }

        if (code is CameraSlotRemovedEventCode or CameraSlotStoredEventCode)
        {
            if (_loggedKnownCodes.TryAdd(code, 0))
            {
                var state = code == CameraSlotRemovedEventCode ? "removed from slot" : "stored in slot";
                AppLog.Info($"HONOR WMI camera slot event 0x{code:X} ({state})");
            }
            _onMagneticCameraEvent?.Invoke(code == CameraSlotRemovedEventCode
                ? MagneticCameraEventKind.SlotRemoved
                : MagneticCameraEventKind.SlotStored);
            return;
        }

        if (code is CameraOrientationFaceUserEventCode or CameraOrientationFaceAwayEventCode)
        {
            if (_loggedKnownCodes.TryAdd(code, 0))
            {
                var state = code == CameraOrientationFaceUserEventCode ? "facing user" : "facing away";
                AppLog.Info($"HONOR WMI magnetic camera event 0x{code:X} ({state})");
            }
            _onMagneticCameraEvent?.Invoke(code == CameraOrientationFaceUserEventCode
                ? MagneticCameraEventKind.OrientationFacingUser
                : MagneticCameraEventKind.OrientationFacingAway);
            return;
        }

        if (code == KeyboardBacklightAutoEventCode)
        {
            if (_loggedKnownCodes.TryAdd(code, 0))
                AppLog.Info($"HONOR WMI event 0x{code:X} (keyboard backlight auto mode, log-only)");
            return;
        }

        if (code == PerformanceModeFailedEventCode)
        {
            if (_loggedKnownCodes.TryAdd(code, 0))
                AppLog.Info($"HONOR WMI event 0x{code:X} (performance mode failure or status notice, log-only)");
            return;
        }

        if (DescribeDiagnosticEvent(code) is { } diagnostic)
        {
            if (_loggedKnownCodes.TryAdd(code, 0))
                AppLog.Info($"HONOR WMI event 0x{code:X} ({diagnostic}, log-only)");
            return;
        }

        if (code is 0x2E5 or 0x2E6 or 0x2E7 or 0x2E8)
        {
            // Candidate periodic EC status notifications: log once so real models reusing
            // these codes stay diagnosable instead of being silently swallowed.
            if (_loggedKnownCodes.TryAdd(code, 0))
                AppLog.Info($"HONOR WMI EC notification 0x{code:X} (ignored)");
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
            // Right after wake the firmware re-initializes the backlight and emits a spurious
            // Off (0x2B1) event; only suppress that reset event during the brief settle window so
            // an immediate Fn+Space press to Low or High is never ignored.
            // Note: PC Manager's SmartChargePlugin.dll (0x12FE8) also listens for 0x2B3 to
            // publish battery-temperature events on some platforms; keep Fn+Space High intact
            // for confirmed models such as ZQC-P.
            if (code == 0x2B1 && _shouldIgnoreBacklightEvent?.Invoke() == true)
                return;

            var level = code switch
            {
                0x2B1 => KeyboardBacklightLevel.Off,
                0x2B2 => KeyboardBacklightLevel.Low,
                _ => KeyboardBacklightLevel.High
            };
            using (HardwareSettings.LockSnapshot())
            {
                HardwareSettings.KeyboardBacklight = level;
                HardwareSettings.PreferredKeyboardBacklight = level;
                // The firmware changed the level; the cached snapshot still holds the previous
                // one and is preferred while fresh, so the panel and the tooltip would show the
                // old level until the next sensor read.
                HardwareSensorController.NoteWrittenBacklight(level);
                HardwareSettings.BumpCurrentStateRevision();
            }
            _onBacklightChanged(level);
            return;
        }

        if (code == 0x2A8)
        {
            // HUNTER on gaming models (issue #7), but PC Manager's HSPPPlugin.dll (0x6490C)
            // routes 0x2A8 to the same SchedulEngine power-status callback as 0x2A1. Never
            // latch HunterModeActive blindly (that would silently downgrade Windows power mode
            // and block automatic AC performance restore on non-HUNTER models): request a
            // silent BIOS 0x0E04 readback instead.
            var eventNow = Environment.TickCount64;
            var lastRefresh = Interlocked.Exchange(ref _lastSilentModeRefreshTime, eventNow);
            if (eventNow - lastRefresh < PowerModeDebounceMilliseconds)
                return;

            AppLog.Info($"HONOR WMI event 0x{code:X}; requesting silent performance mode readback");
            _onSilentModeRefreshRequested?.Invoke();
            return;
        }

        if (code is not (0x2A0 or 0x2A1 or 0x2A6))
        {
            if (_reportedUnknownCodes.TryAdd(code, 0))
                AppLog.Info($"Unhandled HONOR WMI event 0x{code:X}");
            return;
        }

        // Sliding debounce: keep pushing the window forward while a burst is arriving so
        // late duplicates in the same press cannot toggle the mode back.
        var now = Environment.TickCount64;
        var previous = Interlocked.Exchange(ref _lastEventTime, now);
        if (now - previous < PowerModeDebounceMilliseconds)
            return;

        if (code is 0x2A0 or 0x2A1)
        {
            Interlocked.Exchange(ref _lastExplicitPowerModeTime, now);
        }
        else if (now - Interlocked.Read(ref _lastExplicitPowerModeTime) < ToggleAfterExplicitSuppressMilliseconds)
        {
            // Some BIOS builds emit both an explicit 0x2A0/0x2A1 state code and a trailing
            // 0x2A6 event for the same Fn+P press; ignore the trailing event.
            return;
        }
        else
        {
            // Other models (e.g. DRB-P / HBB-WX9) emit 0x2A6 on mode-switch failures or
            // non-standard charger warnings rather than as an Fn+P toggle. Never invert
            // PerformanceModeActive blindly: request a real EC/BIOS readback instead.
            AppLog.Info($"HONOR WMI event 0x{code:X}; requesting performance mode readback");
            _onModeRefreshRequested?.Invoke();
            return;
        }

        var newState = code == 0x2A1;
        using (HardwareSettings.LockSnapshot())
        {
            HardwareSettings.HunterModeActive = false;
            HardwareSettings.PerformanceModeActive = newState;
            // CS-09: do not persist PreferredPerformanceMode before policy check; the handler
            // records it only after verifying AC / >=20% / HUNTER constraints.
            HardwareSettings.BumpCurrentStateRevision();
        }
        if (eventAction == HotkeyEventAction.Handle)
            _onModeChanged(newState);
        else
            _onModeChangedSilent?.Invoke(newState);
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
