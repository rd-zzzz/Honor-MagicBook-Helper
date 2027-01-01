using System.Diagnostics;

namespace HonorMagicBookHelper;

internal sealed class HelperApplicationContext : ApplicationContext
{
    private const int SensorRefreshIntervalMilliseconds = 5_000;
    // The pointer has to rest on the icon before the sensors are read: crossing it on the way
    // to something else used to start a privileged instance for a tooltip nobody looked at.
    private const int TrayHoverSettleMilliseconds = 400;
    // And while it rests there, the snapshot is only useful for thirty seconds anyway - the
    // window's own freshness rule - so ten seconds of polling was three times the need.
    private const int TrayHoverIntervalMilliseconds = 30_000;
    // The mouse over the tray icon generates a stream of events, and building the tooltip reads
    // the registry and WMI - so the refresh is rate-limited.
    private const int TooltipMinIntervalMilliseconds = 750;
    // The shell decides itself how long to keep the notification; the value only
    // hints that the message is short and there is no need to hold it back.
    private const int NotificationTimeoutMilliseconds = 3_000;
    // A failure that ends the process is announced from another thread: the post is waited
    // for, but no longer than this - the interface thread may be the one that failed.
    private const int FailureNotificationWaitMilliseconds = 500;

    private readonly MessageWindow _window;
    private readonly Control _uiDispatcher;
    private readonly NotifyIcon _notifyIcon;
    private readonly System.Windows.Forms.Timer _trayHoverTimer;
    private readonly System.Windows.Forms.Timer _trayHoverSettleTimer;
    private readonly IntPtr _tooltipHandle;
    private readonly TouchpadBrightnessService _touchpadService;
    private PowerModeEventService? _powerModeEvents;
    private readonly BacklightScheduleService _backlightSchedule;
    private readonly BatteryProtectionService _batteryProtection;
    private readonly MicMuteService _micMute;
    private readonly CallNoiseSyncService _callNoiseSync = new();
    // Keeps rapid F7 toggles and their shell notifications in the same order as the mute
    // transitions, so the last card on screen matches the microphone's final state.
    private readonly Lock _cameraToggleNotificationLock = new();
    private readonly Lock _micToggleNotificationLock = new();
    private readonly CameraMuteService _cameraMute;
    private readonly RefreshRateService _refreshRate;
    private readonly EyeCareService _eyeCare;
    private readonly ExternalBrightnessService _externalBrightness;
    private readonly KeepAwakeService _keepAwake;
    private readonly WinKeyLockService _winKeyLock;
    private readonly PowerAlertService _powerAlerts;
    private readonly ApplicationUpdateWatcher _applicationUpdates;
    private Icon _trayIcon;
    private IntPtr _tooltipText;
    private bool _tooltipAdded;
    private volatile bool _disposed;
    private readonly Lock _sensorRefreshLock = new();
    private int _sensorRefreshInProgress;
    private int _sensorRefreshQueued;
    private int _silentModeRefreshPending;
    private int _silentModeRefreshDraining;
    private int _modeRefreshCheckPending;
    private Task _activeSensorRefresh = Task.CompletedTask;
    private readonly PerformanceProbeQueue _performanceProbes = new();
    // The Fn+P key shows the card only when the mode has been applied, so
    // the "this was a key press" flag survives the transition to the UI thread.
    private int _modeKeyNotificationPending;
    // Negative values, so that soon after system boot, when
    // TickCount64 is still small, the first sensor poll and the first display wake
    // do not fall under their own suppression intervals.
    private const int ErrorNotificationIntervalMilliseconds = 30_000;
    private long _lastErrorNotification = -ErrorNotificationIntervalMilliseconds;
    private long _lastSensorRefresh = -SensorRefreshIntervalMilliseconds;
    private long _suppressBacklightEventsUntil;
    private int _backlightUserChangeGeneration;
    private long _lastResumeRestore = -ResumeDebounceMilliseconds;
    private IntPtr _displayNotification;
    private IntPtr _hidNotification;
    private IntPtr _cameraNotification;
    private readonly Lock _magneticCameraGate = new();
    private MagneticCameraState _magneticCameraState = MagneticCameraState.Initial;
    private readonly System.Windows.Forms.Timer _deviceChangeTimer;
    private Point _lastTrayMousePosition;
    // A double click on the icon produces a second Click event; without this
    // interval the panel would open and immediately close again.
    private long _lastTrayLeftClick = -SystemInformation.DoubleClickTime;
    private string _tooltipCache = string.Empty;
    private long _lastTooltipUpdate;
    private const int ResumeSettleMilliseconds = 2000;
    private const int ResumeDebounceMilliseconds = 10000;
    // A display mode change at the moment of startup or wake coincides with the
    // driver restoring the output, so the refresh rate is checked later.
    private const int StartupRefreshRateDelayMilliseconds = 15_000;
    private const int ResumeRefreshRateDelayMilliseconds = 3_000;
    private const int StartupTrimDelayMilliseconds = 20_000;
    private const int ResumeRestoreCheckCount = WakeRecoveryPolicy.MaxAttempts;
    private readonly SemaphoreSlim _resumeRestoreLock = new(1, 1);
    private readonly Lock _resumeCancelLock = new();
    private CancellationTokenSource? _resumeCts;
    private int _resumeGeneration;
    private readonly SemaphoreSlim _autoPowerModeLock = new(1, 1);
    private EventWaitHandle? _activateEvent;
    private RegisteredWaitHandle? _activateWait;
    private int _openWindowCount;
    private int _lastPowerLineStatus = (int)SystemInformation.PowerStatus.PowerLineStatus;
    private int _pendingAcPerformanceOnCharge;
    private int _pendingManualPerformanceOnWake;
    private int _oneTimeRestoreFailureNotified;
    private int _startupRestorePending;
    // RS-F5: preserves a mode transition observed by a regular poll that beat a delayed 0x2A6.
    private int _pendingPollTransitionActive = -1;
    private long _pendingPollTransitionTick = -5000;

    internal static bool ShouldApplyModeRefreshEffects(bool hotkeysEnabled) => hotkeysEnabled;

    internal HelperApplicationContext()
    {
        _window = new MessageWindow(OnMenuTooltip, OnDisplayResume, OnHidDeviceChange);
        _uiDispatcher = new Control();
        _ = _uiDispatcher.Handle;
        // Register activation early so a rapid second launch during startup initialization is caught.
        RegisterSecondInstanceActivation();
        // Failures are reported through this thread: it owns the tray icon, and the
        // exception that has to be announced may have come from any other one.
        Program.ReportFailure = ReportFailure;
        _tooltipHandle = NativeMethods.CreateWindowEx(
            NativeMethods.WsExTopmost, "tooltips_class32", null,
            NativeMethods.WsPopup | NativeMethods.TtsNoPrefix | NativeMethods.TtsAlwaysTip,
            NativeMethods.CwUseDefault, NativeMethods.CwUseDefault,
            NativeMethods.CwUseDefault, NativeMethods.CwUseDefault,
            _window.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        NativeMethods.SendMessage(_tooltipHandle, NativeMethods.TtmSetMaxTipWidth, 0, 300);
        NativeMethods.SetWindowPos(
            _tooltipHandle,
            NativeMethods.HwndTopmost,
            0, 0, 0, 0,
            NativeMethods.SwpNoMove | NativeMethods.SwpNoSize | NativeMethods.SwpNoActivate);
        _backlightSchedule = new BacklightScheduleService();
        _batteryProtection = new BatteryProtectionService();
        _micMute = new MicMuteService();
        _cameraMute = new CameraMuteService();
        _eyeCare = new EyeCareService();
        _refreshRate = new RefreshRateService(() =>
        {
            if (!_disposed)
                _eyeCare.ReapplyAfterResume();
        });
        _externalBrightness = new ExternalBrightnessService();
        _keepAwake = new KeepAwakeService(RunOnUiThread, message => ShowNotification(message, PanelIcon.AwakeOff));
        // WH_KEYBOARD_LL runs on this UI thread, so RunOnUiThread would execute synchronously inside
        // the hook callback; PostOnUiThread forces BeginInvoke so registry I/O and UI stay off-hook.
        _winKeyLock = new WinKeyLockService(PostOnUiThread, (title, icon) => ShowNotification(title, icon));
        _winKeyLock.StateChanged += OnWinKeyLockStateChanged;
        _powerAlerts = new PowerAlertService(message => ShowNotification(message, PanelIcon.Battery));
        _applicationUpdates = new ApplicationUpdateWatcher();
        ApplicationUpdateWatcher.Changed += OnApplicationUpdateChanged;
        // Choices made before separate preferred registry values existed are carried over
        // before the first sensor poll so firmware-reset values cannot overwrite them.
        HardwareSettings.SeedPreferredBatteryProtection();
        HardwareSettings.SeedPreferredKeyboardBacklight();
        HardwareSettings.SeedPreferredFnLock();
        HardwareSettings.SeedPreferredPerformanceMode();
        StartupManager.ApplyDefaultIfNeeded();
        _trayIcon = TrayIconFactory.Create(
            HardwareSettings.PerformanceModeActive || HardwareSettings.HunterModeActive,
            ApplicationUpdateWatcher.Available is not null);
        // The tooltip queries WMI, so at startup the application name is shown
        // and the real text is substituted by the very first update:
        // the tray icon must not wait for the sensor poll.
        _tooltipCache = "Honor MagicBook Helper";
        _lastTooltipUpdate = 0;
        _notifyIcon = new NotifyIcon
        {
            Icon = _trayIcon,
            Text = _tooltipCache,
            Visible = true
        };
        _notifyIcon.MouseMove += OnTrayIconMouseMove;
        _notifyIcon.MouseClick += OnTrayIconMouseClick;
        _trayHoverTimer = new System.Windows.Forms.Timer
        {
            Interval = TrayHoverIntervalMilliseconds
        };
        _trayHoverTimer.Tick += OnTrayHoverTimerTick;
        _trayHoverSettleTimer = new System.Windows.Forms.Timer
        {
            Interval = TrayHoverSettleMilliseconds
        };
        _trayHoverSettleTimer.Tick += OnTrayHoverSettleTick;
        _deviceChangeTimer = new System.Windows.Forms.Timer { Interval = 1_000 };
        _deviceChangeTimer.Tick += OnDeviceChangeTimerTick;

        _touchpadService = new TouchpadBrightnessService(
            ReportVisibleError,
            ToggleControlPanelFromTouchpad,
            HandleTouchpadWindowCorner,
            delta => _externalBrightness.StepAllIfSynced(delta),
            StepVolumeFromTouchpad, _externalBrightness.NoteManualStepStarting);
        _hidNotification = NativeMethods.RegisterHidDeviceNotification(_window.Handle);
        _cameraNotification = NativeMethods.RegisterCameraDeviceNotification(_window.Handle);
        _cameraMute.StateChanged += OnCameraPrivacyStateChanged;
        Microsoft.Win32.SystemEvents.PowerModeChanged += OnSystemPowerModeChanged;
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        // Records the current theme baseline and reconciles the wallpaper in the background if
        // sync is enabled and the theme changed while this process was not running.
        WallpaperSync.Start();
        _displayNotification = NativeMethods.RegisterPowerSettingNotification(
            _window.Handle, NativeMethods.GuidConsoleDisplayState, NativeMethods.DeviceNotifyWindowHandle);

        _backlightSchedule.Start();
        _winKeyLock.Start();
        _eyeCare.Start();
        _externalBrightness.Start();
        ScheduleIdleTrimIfQuiet(StartupTrimDelayMilliseconds);
        MicrophoneSceneController.StartBackgroundProbeIfNeeded();
        CallNoiseReductionController.StartBackgroundProbeIfNeeded();
        if (!SpeakerEffectController.HasRegistryBackend)
            DtsAudioRpc.StartBackgroundProbeIfNeeded();
        _ = Task.Run(StartHardwareServices);
    }

    private void RegisterSecondInstanceActivation()
    {
        _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ActivateEventName);
        _activateWait = ThreadPool.RegisterWaitForSingleObject(
            _activateEvent,
            (_, _) => RunOnUiThread(ActivateControlPanel),
            state: null,
            millisecondsTimeOutInterval: Timeout.Infinite,
            executeOnlyOnce: false);
    }

    private void ActivateControlPanel()
    {
        if (_disposed)
            return;

        var existing = Application.OpenForms.OfType<ControlPanelForm>().FirstOrDefault();
        if (existing is { IsDisposed: false })
        {
            if (existing.IsHiding)
                existing.SlideIn();
            if (existing.WindowState == FormWindowState.Minimized)
                existing.WindowState = FormWindowState.Normal;
            NativeMethods.SetForegroundWindow(existing.Handle);
            existing.Activate();
            existing.BringToFront();
            return;
        }

        var panel = ShowControlPanel();
        if (!panel.IsDisposed)
            NativeMethods.SetForegroundWindow(panel.Handle);
    }

    private void ScheduleIdleTrimIfQuiet(int delayMilliseconds = 2_000)
        => ProcessMemory.ScheduleIdleTrim(
            delayMilliseconds,
            () => !_disposed && Volatile.Read(ref _openWindowCount) == 0);

    /// <summary>
    /// Everything that talks to WMI and HID is brought up in the background: enumerating
    /// HID devices and connecting to root\wmi take hundreds of milliseconds,
    /// while the tray icon must appear immediately after launch.
    /// </summary>
    private void StartHardwareServices()
    {
        if (_disposed)
            return;

        try
        {
            _touchpadService.Start();
        }
        catch (ObjectDisposedException)
        {
            return;
        }
        if (_disposed)
            return;
        _callNoiseSync.Start();
        // The tray menu asks whether a touchpad is present every time it opens - let
        // the answer already be in the cache by the moment the user clicks the icon.
        TouchpadVendorLink.IsSupported();
        // The pressure level, vibration level and gestures live in the touchpad firmware
        // and are reset on reboot.
        _ = TouchpadApplyService.ReplayAsync(() => !_disposed);
        // The firmware does not restore the microphone indicator: after a reboot
        // it could have stayed on while the microphone was live.
        _micMute.Sync();

        // The background task is checked in advance: otherwise the first time-sensitive
        // command (thresholds when the adapter is connected) would learn about its
        // absence too late and silently do nothing. Only
        // elevation can recreate the task - the next
        // interactive setting will do that.
        if (!PrivilegedHardware.AreTasksAvailable())
            AppLog.Error("Privileged hardware task is unavailable; background hardware changes will be skipped");

        try
        {
            var events = new PowerModeEventService(
                HandlePowerModeKey,
                HandleKeyboardBacklightChanged,
                () => RunHotkey(HotkeyKey.F7),
                () => RunHotkey(HotkeyKey.F8),
                () => RunHotkey(HotkeyKey.F12),
                HandleTouchpadChanged,
                () => RunHotkey(HotkeyKey.FnR),
                () => RunHotkey(HotkeyKey.F10),
                ShouldIgnoreBacklightEvent,
                HandlePowerModeChanged,
                () => RunHotkey(HotkeyKey.Yoyo),
                () => HardwareSettings.FunctionHotkeysEnabled,
                _powerAlerts.HandleChargerEvent,
                () => RequestModeReadback(),
                () => RequestSilentModeRefresh(),
                HandleMagneticCameraEvent);
            events.Start();
            _powerModeEvents = events;
            HardwareSelfTestService.UnknownEventCodesProvider = events.GetObservedUnknownCodes;
            HardwareSelfTestService.DiagnosticEventCodesProvider = events.GetObservedDiagnosticCodes;
            // The application could have closed while the service was starting up.
            if (_disposed)
            {
                HardwareSelfTestService.UnknownEventCodesProvider = null;
                HardwareSelfTestService.DiagnosticEventCodesProvider = null;
                events.Dispose();
                return;
            }
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not start HONOR WMI event monitoring", exception);
            ReportVisibleError(L.T(
                $"Не удалось отслеживать Fn+P: {exception.Message}",
                $"Failed to monitor Fn+P: {exception.Message}",
                $"无法注册 Fn+P 监听：{exception.Message}"));
        }

        // The application could have been closed while the services were starting up,
        // and this watcher disposes its cancellation source: starting it afterwards
        // would throw ObjectDisposedException from a task nobody observes.
        if (_disposed)
            return;

        try
        {
            _applicationUpdates.Start();
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        // Write permission for the camera switch is granted in advance and aside from
        // the rest of the startup: otherwise the second spent on the privileged task
        // went to the first F8 press.
        _ = Task.Run(_cameraMute.Prepare);

        // On boot the system sets the rate from the firmware - on battery that is
        // 120 Hz even if the person chose 60. The check is delayed: right after
        // sign-in the driver is still applying the mode and answers with stale data.
        _ = ApplyRefreshRateAfterStartupAsync();
        if (WindowsPowerModeService.ResolveTargetForPowerLine(
                HardwareSettings.WindowsPowerModeAutoSwitch,
                SystemInformation.PowerStatus.PowerLineStatus,
                HardwareSettings.WindowsPowerModeOnBattery,
                HardwareSettings.WindowsPowerModeOnAc) is { } startupPowerMode
            && startupPowerMode != WindowsPowerMode.BestPerformance
            && !HardwareSettings.PerformanceModeActive)
        {
            WindowsPowerModeService.TrySetOverlayIfBalanced(startupPowerMode, "startup");
        }
        _powerAlerts.Observe();

        _ = VerifyStartupBatteryAndSensorsAsync();
    }

    private async Task VerifyStartupBatteryAndSensorsAsync()
    {
        var backlightUserGeneration = HardwareSettings.BacklightPreferenceGeneration;
        var fnLockUserGeneration = HardwareSettings.FnLockPreferenceGeneration;
        var batteryUserGeneration = HardwareSettings.BatteryPreferenceGeneration;

        // End a one-time full charge before reading sensors/verifying limits so the two tasks
        // do not race for RunLock and the startup snapshot already sees any restored limit.
        await _batteryProtection.CheckOneTimeFullChargeRestoreAsync(
            "startup", NotifyOneTimeFullChargeRestored, NotifyOneTimeFullChargeRestoreFailed);
        if (_disposed)
            return;

        // Read the actual EC state first so startup restores compare against real hardware
        // instead of stale pre-shutdown registry values (e.g. PerformanceModeActive left true
        // from before shutdown would otherwise skip re-enabling BestPerformance on AC).
        var startupSensors = RefreshSensorsAsync();
        await startupSensors;
        if (_disposed)
            return;

        await RestoreStartupHardwareStateAsync(backlightUserGeneration, fnLockUserGeneration, batteryUserGeneration);
        if (_disposed)
            return;

        await ApplyAutoWindowsPowerModeAsync("startup");
        if (_disposed)
            return;

        await RestoreManualPerformanceModeAsync("startup");
        if (_disposed)
            return;

        await _powerAlerts.CheckChargerOnStartupAsync(() => _disposed);
    }

    private async Task RestoreStartupHardwareStateAsync(
        int backlightUserGeneration,
        int fnLockUserGeneration,
        int batteryUserGeneration)
    {
        if (_disposed)
            return;
        if (!PrivilegedHardware.AreTasksAvailable())
        {
            // CS-08: replay startup restore once the user binds the privileged task.
            Interlocked.Exchange(ref _startupRestorePending, 1);
            return;
        }
        Interlocked.Exchange(ref _startupRestorePending, 0);

        HardwareSensorSnapshot? freshSnapshot = HardwareSensorSnapshot.TryParse(HardwareSettings.SensorSnapshot, out var parsed)
            && parsed.IsFresh
            ? parsed
            : null;
        var snapshotBacklight = freshSnapshot?.KeyboardBacklightMode;
        var snapshotBacklightTimeout = freshSnapshot?.KeyboardBacklightTimeout;
        var snapshotFnLock = freshSnapshot?.FnLockMode;

        var userChangedBacklight = HardwareSettings.BacklightPreferenceGeneration != backlightUserGeneration;
        var desiredBacklight = userChangedBacklight ? null : _backlightSchedule.DesiredStartupLevel();
        var hasStoredTimeout = HardwareSettings.HasStoredKeyboardBacklightTimeout;
        var storedTimeout = hasStoredTimeout ? HardwareSettings.KeyboardBacklightTimeout : (ushort?)null;
        var restoreBacklight = !userChangedBacklight
            && BacklightScheduleService.ShouldRestoreBacklightAtStartup(
                desiredBacklight, snapshotBacklight, hasStoredTimeout, snapshotBacklightTimeout, storedTimeout);

        // Evaluate battery threshold drift immediately while the startup snapshot is fresh
        // and batch it into the same privileged launch so a slow restore cannot age out the snapshot.
        var userChangedBattery = HardwareSettings.BatteryPreferenceGeneration != batteryUserGeneration;
        var targetBattery = userChangedBattery ? null : _batteryProtection.StartupDriftedMode(freshSnapshot);

        var userChangedFnLock = HardwareSettings.FnLockPreferenceGeneration != fnLockUserGeneration;
        var preferredFnLock = userChangedFnLock ? null : HardwareSettings.PreferredFnLock;
        var targetFnLock = !userChangedFnLock && FnLockController.ShouldRestoreAtStartup(
            FnLockController.IsSupported(), preferredFnLock, snapshotFnLock)
            ? preferredFnLock
            : null;

        if (!restoreBacklight && !targetBattery.HasValue && !targetFnLock.HasValue)
            return;

        try
        {
            var targetBacklight = restoreBacklight ? desiredBacklight : null;
            if (targetBacklight.HasValue || targetBattery.HasValue || targetFnLock.HasValue)
            {
                var timeout = HardwareSettings.KeyboardBacklightTimeout;
                if (targetBacklight is { } level)
                    AppLog.Info($"Restoring keyboard backlight at startup: {level}, timeout {timeout}s");
                if (targetBattery is { } battery)
                    AppLog.Info($"Charge thresholds drifted at startup, restoring {battery}");
                if (targetFnLock is { } fn)
                    AppLog.Info($"Restoring Fn Lock at startup: {fn}");

                if (await PrivilegedHardware.TryRunResumeStateTaskSilentlyAsync(
                        targetBacklight, timeout, targetBattery, targetFnLock))
                {
                    if (_disposed)
                        return;

                    if (targetBacklight is { } appliedBacklight)
                    {
                        if (HardwareSettings.BacklightPreferenceGeneration == backlightUserGeneration)
                        {
                            HardwareSettings.KeyboardBacklight = appliedBacklight;
                        }
                        else if (!_disposed
                            && HardwareSettings.PreferredKeyboardBacklight is { } userLevel
                            && userLevel != appliedBacklight)
                        {
                            if (await PrivilegedHardware.TryRunBacklightTaskAsync(userLevel, Elevation.Never) && !_disposed)
                                HardwareSettings.KeyboardBacklight = userLevel;
                        }
                    }

                    if (_disposed)
                        return;

                    if (targetBattery is { } appliedBattery)
                    {
                        if (HardwareSettings.BatteryPreferenceGeneration == batteryUserGeneration)
                        {
                            HardwareSettings.BatteryProtection = appliedBattery;
                            _batteryProtection.NoteRestoredMode(appliedBattery);
                        }
                        else if (!_disposed
                            && _batteryProtection.DesiredResumeMode() is { } latestBattery
                            && latestBattery != appliedBattery)
                        {
                            if (await PrivilegedHardware.TryRunBatteryTaskSilentlyAsync(latestBattery) && !_disposed)
                            {
                                HardwareSettings.BatteryProtection = latestBattery;
                                _batteryProtection.NoteRestoredMode(latestBattery);
                            }
                        }
                    }

                    if (targetFnLock is { } appliedFnLock)
                    {
                        if (HardwareSettings.FnLockPreferenceGeneration == fnLockUserGeneration)
                        {
                            HardwareSettings.FnLock = appliedFnLock;
                        }
                        else if (!_disposed
                            && HardwareSettings.PreferredFnLock is { } userFnLock
                            && userFnLock != appliedFnLock)
                        {
                            if (await PrivilegedHardware.TryRunFnLockTaskAsync(userFnLock, Elevation.Never) && !_disposed)
                                HardwareSettings.FnLock = userFnLock;
                        }
                    }
                }
                else if (targetBattery is { } failedBattery)
                {
                    var expected = BatteryProtectionController.Thresholds(failedBattery);
                    AppLog.Error($"Charge thresholds {expected.Start}–{expected.End} were not restored at startup; the next power event will retry");
                }
            }

            if (!_disposed && restoreBacklight && !targetBacklight.HasValue && hasStoredTimeout)
            {
                var timeout = HardwareSettings.KeyboardBacklightTimeout;
                AppLog.Info($"Restoring keyboard backlight timeout at startup: {timeout}s");
                _ = await PrivilegedHardware.TryRunBacklightTimeoutTaskAsync(timeout, Elevation.Never);
            }
        }
        catch (Exception exception)
        {
            AppLog.Error("Hardware state restore at startup failed", exception);
        }
    }

    private async Task RestoreManualPerformanceModeAsync(string trigger)
    {
        if (_disposed || !PrivilegedHardware.AreTasksAvailable())
            return;

        if (HardwareSettings.WindowsPowerModeAutoSwitch || HardwareSettings.PreferredPerformanceMode != true
            || HardwareSettings.HunterModeActive || HardwareSettings.PerformanceModeActive)
            return;

        if (await PreparePerformanceAsync(PerformanceProbeIntent.AutomaticEnable, retry: true) != PerformanceReadiness.Ready)
            return;

        var canEnable = PerformanceModePolicy.CanEnable(out _);
        if (!PerformanceModePolicy.ShouldRestoreManualAtStartup(
                HardwareSettings.WindowsPowerModeAutoSwitch,
                HardwareSettings.PreferredPerformanceMode,
                HardwareSettings.PerformanceModeActive,
                HardwareSettings.HunterModeActive,
                canEnable))
        {
            // Right after wake, AC/battery telemetry can briefly report Unknown or < 20% while
            // settling; arm a one-shot retry on the next power status event.
            if (string.Equals(trigger, "resume", StringComparison.Ordinal)
                && !canEnable
                && !HardwareSettings.WindowsPowerModeAutoSwitch
                && HardwareSettings.PreferredPerformanceMode == true
                && !HardwareSettings.PerformanceModeActive
                && !HardwareSettings.HunterModeActive
                && SystemInformation.PowerStatus.PowerLineStatus != PowerLineStatus.Offline)
            {
                Interlocked.Exchange(ref _pendingManualPerformanceOnWake, 1);
            }
            return;
        }

        Interlocked.Exchange(ref _pendingManualPerformanceOnWake, 0);
        var performanceGeneration = HardwareSettings.PerformancePreferenceGeneration;
        var wake = Volatile.Read(ref _resumeGeneration);

        try
        {
            WindowsPowerModeService.RememberCurrentBeforePerformance();
            if (!await PrivilegedHardware.TryRunPowerUnlockTaskAsync(true, Elevation.Never))
                return;

            if (_disposed || wake != Volatile.Read(ref _resumeGeneration))
            {
                await ReconcileLatePerformanceEnableAsync(trigger, performanceGeneration);
                return;
            }

            if (HardwareSettings.PerformancePreferenceGeneration != performanceGeneration)
            {
                if (HardwareSettings.PreferredPerformanceMode == false)
                {
                    var rollbackGeneration = HardwareSettings.PerformancePreferenceGeneration;
                    await PerformanceApplyService.RollbackInvalidEnableAsync(
                        trigger, RequestSilentModeRefresh, rollbackGeneration);
                    RefreshPerformanceUiOnUiThread(clearPendingAutoAc: false);
                }
                return;
            }

            if (SystemInformation.PowerStatus.PowerLineStatus != PowerLineStatus.Online
                || !PerformanceModePolicy.CanEnable(out _)
                || HardwareSettings.HunterModeActive)
            {
                var rollbackGeneration = HardwareSettings.PerformancePreferenceGeneration;
                await PerformanceApplyService.RollbackInvalidEnableAsync(
                    trigger, RequestSilentModeRefresh, rollbackGeneration);
                RefreshPerformanceUiOnUiThread(clearPendingAutoAc: false);
                return;
            }

            HardwareSettings.PerformanceModeActive = true;
            var synced = WindowsPowerModeService.SyncForPerformanceMode(true, trigger);
            RefreshPerformanceUiOnUiThread(clearPendingAutoAc: false);
            if (synced)
                AppLog.Info($"Restored manual performance mode ({trigger})");
            else
                AppLog.Error($"Restored BIOS performance mode but Windows overlay failed ({trigger})");
        }
        catch (Exception exception)
        {
            AppLog.Error($"Manual performance mode restore ({trigger}) failed", exception);
        }
    }

    /// <summary>
    /// Refresh rate check after application startup.
    /// </summary>
    private async Task ApplyRefreshRateAfterStartupAsync()
    {
        await Task.Delay(StartupRefreshRateDelayMilliseconds);
        if (_disposed)
            return;

        await _refreshRate.ApplyAsync("startup");
    }

    /// <summary>
    /// Refresh rate check after the display turns on. The delay is needed for the same
    /// reason as at startup: right after wake the mode is still changing,
    /// and the rate read belongs to the previous state.
    /// </summary>
    private async Task ApplyRefreshRateAfterResumeAsync()
    {
        await Task.Delay(ResumeRefreshRateDelayMilliseconds);
        if (_disposed)
            return;

        var outcome = await _refreshRate.ApplyAsync("resume");
        if (outcome != RefreshRateApplyOutcome.Applied && !_disposed)
        {
            // Some GPU drivers drop or coalesce DisplaySettingsChanged after a mode switch;
            // re-apply EyeCare LUT/gamma once the display has settled. Applied already
            // schedules the same re-apply from RefreshRateService.
            await Task.Delay(300);
            if (!_disposed)
                _ = Task.Run(_eyeCare.ReapplyAfterResume);
        }
    }

    private void CancelActiveResumeRecovery()
    {
        Interlocked.Increment(ref _resumeGeneration);
        lock (_resumeCancelLock)
            _resumeCts?.Cancel();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            // Dispose keep-awake before flipping _disposed so its UI-thread cleanup clears
            // SetThreadExecutionState(ES_CONTINUOUS) instead of being dropped by RunOnUiThread.
            _keepAwake.Dispose();
            _disposed = true;
            lock (_sensorRefreshLock)
                _performanceProbes.CancelAll();
            CancelActiveResumeRecovery();
            Program.ReportFailure = null;
            // The window is closed before the services stop: its handlers still
            // access the backlight scheduler and the registry. Not Close(): a user closing
            // would be answered with a slide out, and the message loop is ending, so the
            // animation would be cut off halfway. This is also what lets FormClosed run,
            // which is where the static subscriptions and the frame thread are taken down.
            foreach (var panel in Application.OpenForms.OfType<ControlPanelForm>().ToArray())
                panel.CloseWithoutAnimation();
            _touchpadService.Dispose();
            _powerModeEvents?.Dispose();
            _backlightSchedule.Dispose();
            _batteryProtection.Dispose();
            // Drops the gamma curve: a tinted screen after the tray icon is gone would look
            // like a bug the person cannot undo.
            _eyeCare.Dispose();
            _externalBrightness.Dispose();
            _winKeyLock.StateChanged -= OnWinKeyLockStateChanged;
            _winKeyLock.Dispose();
            _micMute.Dispose();
            _callNoiseSync.Dispose();
            ApplicationUpdateWatcher.Changed -= OnApplicationUpdateChanged;
            _applicationUpdates.Dispose();
            HideNativeTooltip();
            if (_tooltipHandle != IntPtr.Zero)
                NativeMethods.DestroyWindow(_tooltipHandle);
            HardwareSelfTestService.UnknownEventCodesProvider = null;
            HardwareSelfTestService.DiagnosticEventCodesProvider = null;
        Microsoft.Win32.SystemEvents.PowerModeChanged -= OnSystemPowerModeChanged;
            Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            if (_displayNotification != IntPtr.Zero)
            {
                NativeMethods.UnregisterPowerSettingNotification(_displayNotification);
                _displayNotification = IntPtr.Zero;
            }
            if (_hidNotification != IntPtr.Zero)
            {
                NativeMethods.UnregisterDeviceNotification(_hidNotification);
                _hidNotification = IntPtr.Zero;
            }
            if (_cameraNotification != IntPtr.Zero)
            {
                NativeMethods.UnregisterDeviceNotification(_cameraNotification);
                _cameraNotification = IntPtr.Zero;
            }
            _cameraMute.StateChanged -= OnCameraPrivacyStateChanged;
            NotificationOverlay.Shutdown();
            _activateWait?.Unregister(null);
            _activateWait = null;
            _activateEvent?.Dispose();
            _activateEvent = null;
            _uiDispatcher.Dispose();
            _trayHoverTimer.Dispose();
            _trayHoverSettleTimer.Dispose();
            _deviceChangeTimer.Dispose();
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _window.DestroyHandle();
        }
        base.Dispose(disposing);
    }

    private NativePopupMenu CreateMenu()
    {
        var menu = new NativePopupMenu();

        // The main entry to the panel: the first item before the first separator.
        // At the bottom it would end up next to "Exit".
        menu.AddItem(
            L.T("Открыть панель управления", "Open control panel", "打开控制面板"),
            () => ShowControlPanel());
        menu.AddSeparator();

        var controls = DeviceState.Read().Controls;
        if (controls.ShowCharge)
        {
            var batterySub = menu.AddSubMenu(
                L.T("Ограничение заряда", "Charge limit", "充电限制"),
                L.T("Ограничение диапазона заряда для продления срока службы батареи.",
                    "Limit the charge range to extend battery lifespan.",
                    "限制充电上限，延长电池寿命。"));
            BatteryProtectionMenu.Build(batterySub);
        }

        var backlightSub = menu.AddSubMenu(
            L.T("Клавиатура", "Keyboard", "键盘"));
        KeyboardBacklightMenu.Build(backlightSub, controls, _backlightSchedule, _winKeyLock,
            (title, icon) => ShowNotification(title, icon));

        if (TouchpadVendorLink.IsSupported())
        {
            var touchpadSub = menu.AddSubMenu(
                L.T("Тачпад", "Touchpad", "触控板"));
            TouchpadMenu.Build(touchpadSub);
        }

        if (TouchscreenController.IsSupported())
        {
            menu.AddItem(
                L.T("Сенсорный экран", "Touchscreen", "触摸屏"),
                ToggleTouchscreen,
                @checked: TouchscreenController.IsEnabled() == true,
                tooltip: L.T(
                    "Выключает сенсорный экран, чтобы случайные касания не мешали работе.",
                    "Turns the touchscreen off so accidental touches do not interfere.",
                    "关闭触摸屏，避免误触。"));
        }

        PowerUnlockMenu.Build(menu, () => RefreshPerformanceUi(), RequestSilentModeRefresh, PrepareInteractivePerformanceAsync);

        var displaySub = menu.AddSubMenu(
            L.T("Частота обновления", "Refresh rate", "刷新率"));
        RefreshRateMenu.Build(
            displaySub,
            () => _ = _refreshRate.ApplyAsync("menu", force: true, allowMultiDisplay: true),
            rate => _ = _refreshRate.ApplyManualAsync(rate, "menu-now"),
            () => _ = _refreshRate.ApplyAsync("menu", force: true, allowMultiDisplay: false));

        var eyeCareSub = menu.AddSubMenu(
            L.T("Экран и зрение", "Display & eye comfort", "屏幕与护眼"));
        EyeCareMenu.Build(eyeCareSub, _eyeCare);

        if (AudioController.IsSupported)
        {
            var audioSub = menu.AddSubMenu(
                L.T("Звук", "Audio", "音频"));
            AudioMenu.Build(audioSub);
        }

        var keepAwakeSub = menu.AddSubMenu(
            L.T("Не усыплять", "Keep awake", "保持亮屏"),
            L.T("Не даёт экрану погаснуть и компьютеру уснуть.",
                "Keeps the screen on and prevents sleep.",
                "保持屏幕常亮并阻止系统休眠。"));
        KeepAwakeMenu.Build(keepAwakeSub, _keepAwake);

        if (ApplicationUpdateWatcher.Available is { } applicationUpdate)
        {
            var version = applicationUpdate.Version.ToString(3);
            menu.AddItem(
                L.T($"Обновить до {version}", $"Update to {version}", $"更新到 {version}"),
                () => InstallApplicationUpdate(applicationUpdate),
                tooltip: L.T(
                    $"Скачать и установить Honor MagicBook Helper {version}. Приложение перезапустится.",
                    $"Download and install Honor MagicBook Helper {version}. The app will restart.",
                    $"下载并安装 Honor MagicBook Helper {version}，完成后程序会自动重启。"));
        }

        menu.AddItem(
            L.T("Драйвера", "Drivers", "驱动程序"),
            () => ShowDriverManager(),
            tooltip: L.T(
                "Проверка и установка драйверов и прошивок с сервера HONOR.",
                "Check and install drivers and firmware from HONOR.",
                "检查并安装荣耀驱动程序和固件。"));
        menu.AddSeparator();
        var honorServicesSub = menu.AddSubMenu(
            L.T("Службы HONOR", "HONOR services", "荣耀服务"),
            L.T("Останавливает фоновые службы HONOR PC Manager и закрывает оставшиеся процессы.",
                "Stops the HONOR PC Manager background services and closes their leftover processes.",
                "禁用电脑管家的后台服务，并关闭残留进程。"));
        HonorServicesMenu.Build(honorServicesSub);
        menu.AddSeparator();
        menu.AddItem(
            L.T("Запускать вместе с Windows", "Start with Windows", "开机自启动"),
            ToggleStartup,
            @checked: StartupManager.IsEnabled);
        menu.AddItem(L.T("Выход", "Exit", "退出"), () =>
        {
            if (MaintenanceGate.Busy || DriverTransferService.HasActiveTransfer())
                ShowNotification(MaintenanceGate.BusyMessage, PanelIcon.Download);
            else
                ExitThread();
        });

        return menu;
    }

    private ControlPanelForm ShowControlPanel(
        int pageIndex = 0,
        bool animate = true,
        int scrollOffset = 0,
        PanelPageKind? pageKind = null,
        Screen? preferredScreen = null)
    {
        var form = Application.OpenForms.OfType<ControlPanelForm>().FirstOrDefault();
        if (form is null || form.IsDisposed)
        {
            // The window is built from scratch - this is the only moment when a theme change
            // in the system can be picked up without restarting the application. A pinned
            // theme ignores the system and keeps its palette.
            AppTheme.RefreshFromSystem();
            form = new ControlPanelForm(
                _backlightSchedule,
                _eyeCare,
                _externalBrightness,
                _keepAwake,
                _winKeyLock,
                _micMute,
                _cameraMute,
                ShowDriverManager,
                allowMultiDisplay => _refreshRate.ApplyAsync("panel", force: true, allowMultiDisplay),
                () => _refreshRate.CycleToNextAsync("panel"),
                () =>
                {
                    Interlocked.Exchange(ref _pendingAcPerformanceOnCharge, 0);
                    UpdateTrayIcon();
                },
                // The overview asks for a read when the panel is opened some way that does
                // not touch the tray icon - a function key or the touchpad gesture - and its
                // snapshot is already too old to show.
                () => _ = RefreshSensorsAsync(force: true),
                (title, icon) => ShowNotification(title, icon),
                // A language or theme change closes the window and rebuilds it from the
                // same factories, so the new controls read the new strings and colors. It is
                // not a dismissal: the replacement appears on the same screen and page kind.
                (kind, offset, screen) =>
                {
                    Application.OpenForms.OfType<ControlPanelForm>().FirstOrDefault()?.CloseWithoutAnimation();
                    ShowControlPanel(animate: false, scrollOffset: offset, pageKind: kind, preferredScreen: screen);
                },
                // The uninstall card is the only thing on the panel that ends the tray. The
                // window is not closed first: the process is leaving in a moment, and closing
                // it would store its bounds in the settings key that is about to be deleted.
                ExitThread,
                preferredScreen);
            // The page is built and laid out while the window is still below the screen edge,
            // and the first paint is forced before the clock starts: building a page and
            // painting a window that has never been on screen both take longer than a frame,
            // and paying for them inside the animation is what made the first movement late.
            var resolvedIndex = pageKind is { } targetKind && form.PageIndex(targetKind) is >= 0 and var mapped
                ? mapped
                : pageIndex;
            form.SetPowerCallbacks(intent => PreparePerformanceAsync(intent, retry: false),
                () => Interlocked.Exchange(ref _pendingAcPerformanceOnCharge, 1),
                () =>
                {
                    if (Interlocked.Exchange(ref _startupRestorePending, 0) == 1 && !_disposed)
                        _ = VerifyStartupBatteryAndSensorsAsync();
                });
            form.SelectPage(resolvedIndex);
            Interlocked.Increment(ref _openWindowCount);
            form.FormClosed += (_, _) =>
            {
                Interlocked.Decrement(ref _openWindowCount);
                ScheduleIdleTrimIfQuiet();
            };
            form.SlideIn(animate);
            form.Show();
            form.RestorePageScroll(scrollOffset);
            form.Update();
            form.StartPendingSlide();
            if (!form.IsDisposed && form.IsHandleCreated)
            {
                NativeMethods.SetForegroundWindow(form.Handle);
                form.Activate();
            }
        }
        else
        {
            // The window may still be sliding out from a previous dismissal: opening it now
            // means catching it on the way down, not letting it finish and vanish.
            if (form.IsHiding)
                form.SlideIn();

            if (form.WindowState == FormWindowState.Minimized)
                form.WindowState = FormWindowState.Normal;
            if (!form.IsDisposed && form.IsHandleCreated)
                NativeMethods.SetForegroundWindow(form.Handle);
            form.Activate();
            form.BringToFront();
            form.SelectPage(pageIndex);
        }
        return form;
    }

    /// <summary>
    /// The tray icon's left button and the F10 key share one switch: a window that is
    /// already in front is closed, otherwise it is brought forward. Closing a window
    /// the person cannot see would look like the key did nothing.
    /// </summary>
    private void ToggleControlPanel()
    {
        if (_disposed)
            return;

        var form = Application.OpenForms.OfType<ControlPanelForm>().FirstOrDefault();
        if (form is null || form.IsDisposed)
        {
            ShowControlPanel();
            return;
        }

        // Pressed while the panel is still moving: the same key has to turn it around, not
        // queue a second animation behind the first.
        if (form.IsSliding)
        {
            form.ReverseSlide();
            return;
        }

        if (form.WindowState == FormWindowState.Minimized)
        {
            form.WindowState = FormWindowState.Normal;
            form.Activate();
            form.BringToFront();
            return;
        }

        // "In front" is the focus or the topmost flag: a topmost window cannot be behind
        // anything. Form.ActiveForm alone is not enough - Windows hands a tray application
        // the foreground only sometimes, and the panel could be the foreground window on
        // screen while the property stayed null. The key then brought it forward for ever
        // and never closed it, which is exactly what a second press looked like.
        if (ReferenceEquals(Form.ActiveForm, form) || form is { Visible: true, TopMost: true })
        {
            form.Close();
            return;
        }

        if (form.IsHandleCreated)
            NativeMethods.SetForegroundWindow(form.Handle);
        form.Activate();
        form.BringToFront();
    }

    private DriverManagerForm ShowDriverManager()
    {
        // The panel can be above all windows; a normal window cannot come above it
        // even when activated, and the driver window would open underneath. It
        // follows the panel for its own lifetime instead of becoming its child:
        // the driver window must survive closing the panel.
        var abovePanel = Application.OpenForms
            .OfType<ControlPanelForm>()
            .Any(panel => panel is { Visible: true, TopMostEnabled: true });

        var form = Application.OpenForms.OfType<DriverManagerForm>().FirstOrDefault();
        if (form is null || form.IsDisposed)
        {
            form = new DriverManagerForm(
                // A window dragged to a monitor of another scale is rebuilt there: every
                // control was built with the factor of the screen it opened on. The window is
                // passed in so that a rebuild queued by one instance can only close itself.
                window =>
                {
                    if (window.IsDisposed)
                        return;

                    // Closing a window from inside its own DPI message would tear it down while
                    // that message is still being handled: the rebuild runs one message later.
                    window.BeginInvoke(() =>
                    {
                        if (window.IsDisposed)
                            return;

                        window.Close();
                        _ = ShowDriverManager();
                    });
                })
            {
                TopMost = abovePanel
            };
            Interlocked.Increment(ref _openWindowCount);
            form.FormClosed += (_, _) =>
            {
                Interlocked.Decrement(ref _openWindowCount);
                ScheduleIdleTrimIfQuiet();
            };
            form.Show();
            form.Activate();
            form.BringToFront();
        }
        else
        {
            form.TopMost = abovePanel;
            form.WindowState = FormWindowState.Normal;
            form.Activate();
            form.BringToFront();
        }
        return form;
    }

    /// <summary>
    /// Updating from the tray opens the settings page, which owns the download bar: the
    /// check, the progress and the result are one place, and no driver list is involved.
    /// </summary>
    private void InstallApplicationUpdate(ApplicationUpdate update)
        => ShowControlPanel().InstallApplicationUpdate(update);

    private void OnApplicationUpdateChanged()
    {
        if (_disposed || _uiDispatcher.IsDisposed)
            return;

        try
        {
            _uiDispatcher.BeginInvoke(UpdateTrayIcon);
        }
        catch (InvalidOperationException)
        {
        }
    }

    /// <summary>
    /// The touchscreen switch. The device is disabled in the device
    /// tree, and that changes the system state, so the command goes to
    /// the privileged instance - like the other hardware settings.
    /// </summary>
    private void ToggleTouchscreen()
    {
        var off = TouchscreenController.IsEnabled() != false;
        ApplyTouchscreenToggle(off);
    }

    private void ApplyTouchscreenToggle(bool off)
    {
        _ = HardwareCommand.ApplyAsync(
            () => PrivilegedHardware.TryRunTouchscreenTaskAsync(off),
            "--set-touchscreen-off",
            off.ToString(),
            L.T("Не удалось запустить переключение сенсорного экрана.",
                "Could not start the touchscreen switch.",
                "无法切换触摸屏。"),
            () => ShowNotification(
                off
                    ? L.T("Сенсорный экран выключен", "Touchscreen is off", "触摸屏已关闭")
                    : L.T("Сенсорный экран включён", "Touchscreen is on", "触摸屏已开启"),
                off ? PanelIcon.TouchscreenOff : PanelIcon.Touchscreen));
    }

    private void ToggleStartup()
    {
        try
        {
            StartupManager.SetEnabled(!StartupManager.IsEnabled);
        }
        catch (Exception exception)
        {
            MessageBox.Show(L.T(
                    $"Не удалось изменить автозапуск: {exception.Message}",
                    $"Failed to change startup setting: {exception.Message}",
                    $"无法修改开机自启动设置：{exception.Message}"),
                "Honor MagicBook Helper", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void LogError(string message)
    {
        if (_disposed)
            return;

        AppLog.Error(message);
    }

    private void ReportVisibleError(string message)
    {
        if (_disposed)
            return;

        AppLog.Error(message);
        var now = Environment.TickCount64;
        var last = Interlocked.Read(ref _lastErrorNotification);
        if (now - last < ErrorNotificationIntervalMilliseconds)
            return;

        if (Interlocked.CompareExchange(ref _lastErrorNotification, now, last) != last)
            return;

        PostOnUiThread(() =>
        {
            if (!_disposed)
                ShowNotification(message);
        });
    }

    private async void ApplyPowerModeChange(bool enabled)
    {
        // async void: an exception from here would terminate the process.
        try
        {
            await ApplyPowerModeChangeCoreAsync(enabled);
        }
        catch (Exception exception)
        {
            AppLog.Error("Performance mode change failed", exception);
        }
    }

    private async Task ApplyPowerModeChangeCoreAsync(bool enabled)
    {
        if (_disposed)
        {
            // The press must not outlive the application and pop up as a card later.
            Interlocked.Exchange(ref _modeKeyNotificationPending, 0);
            return;
        }

        var notify = Interlocked.Exchange(ref _modeKeyNotificationPending, 0) == 1
            && HardwareSettings.FunctionHotkeysEnabled;
        if (notify)
            Interlocked.Exchange(ref _pendingAcPerformanceOnCharge, 0);

        if (!notify && !HardwareSettings.FunctionHotkeysEnabled)
        {
            RefreshPerformanceUi(clearPendingAutoAc: false);
            return;
        }

        if (enabled && !PerformanceModePolicy.CanEnable(out var reason))
        {
            // CS-09: a rejected Fn+P enable must not persist PreferredPerformanceMode=true.
            if (notify)
                HardwareSettings.PreferredPerformanceMode = false;
            // The person enabled the mode themselves with the Fn+P keys, so one UAC request
            // is acceptable here - but not after they have already declined.
            await DisablePerformanceModeAsync(Elevation.UnlessDeclined);
            LogError(reason);
            // The refusal is visible too: otherwise the key silently does nothing.
            ShowNotification(reason);
            return;
        }

        if (notify)
            HardwareSettings.PreferredPerformanceMode = enabled;
        Interlocked.Exchange(ref _pendingPollTransitionActive, -1);
        if (enabled)
            WindowsPowerModeService.RememberCurrentBeforePerformance();
        var synced = WindowsPowerModeService.SyncForPerformanceMode(enabled, notify ? "fn+p" : "firmware");
        if (!synced)
            AppLog.Error($"BIOS performance mode changed but Windows overlay sync failed ({(notify ? "fn+p" : "firmware")})");

        RefreshPerformanceUi(clearPendingAutoAc: false);

        if (notify)
        {
            if (synced)
                ShowPerformanceModeNotification(enabled);
            else
                ShowNotification(PerformanceApplyService.PowerModeSyncError(),
                    enabled ? PanelIcon.Bolt : PanelIcon.BoltOff);
        }
    }

    // The Fn+P key. The firmware enables the mode, the application brings the system
    // in line with it and shows the result in its card.
    private void HandlePowerModeKey(bool enabled)
    {
        if (_disposed)
            return;

        Interlocked.Exchange(ref _modeKeyNotificationPending, 1);
        HandlePowerModeChanged(enabled);
    }

    private void ShowPerformanceModeNotification(bool enabled)
        => ShowNotification(
            enabled
                ? L.T("Режим производительности включён",
                    "Performance mode is on",
                    "高性能模式已开启")
                : L.T("Режим производительности выключен",
                    "Performance mode is off",
                    "高性能模式已关闭"),
            enabled ? PanelIcon.Bolt : PanelIcon.BoltOff);

    private void HandlePowerModeChanged(bool enabled)
    {
        if (_disposed || _uiDispatcher.IsDisposed || _tooltipHandle == IntPtr.Zero)
        {
            // Otherwise the press flag would stay pending until the next mode change
            // and would produce a false card.
            Interlocked.Exchange(ref _modeKeyNotificationPending, 0);
            return;
        }

        try
        {
            _uiDispatcher.BeginInvoke(() => ApplyPowerModeChange(enabled));
        }
        catch (InvalidOperationException)
        {
        }
    }

    private bool ShouldIgnoreBacklightEvent()
        => Environment.TickCount64 < Interlocked.Read(ref _suppressBacklightEventsUntil);

    // Called from WndProc (UI thread) when an HID or camera device is connected/disconnected.
    // Debounced with a timer for HID: the system sends a burst of events for one physical connection.
    private void OnHidDeviceChange(string devicePath, bool isArrival)
    {
        if (_disposed)
            return;

        if (MagneticCameraPolicy.IsCameraDevicePath(devicePath))
        {
            HandleMagneticCameraEvent(isArrival
                ? MagneticCameraEventKind.DeviceConnected
                : MagneticCameraEventKind.DeviceDisconnected, devicePath);
            return;
        }

        if (!TouchpadBrightnessService.IsSupportedDevicePath(devicePath))
            return;

        _deviceChangeTimer.Stop();
        _deviceChangeTimer.Start();
    }

    private void OnCameraPrivacyStateChanged()
        => HandleMagneticCameraEvent(MagneticCameraEventKind.PrivacyChanged);

    private void HandleMagneticCameraEvent(MagneticCameraEventKind eventKind)
        => HandleMagneticCameraEvent(eventKind, null);

    private void HandleMagneticCameraEvent(MagneticCameraEventKind eventKind, string? devicePath)
    {
        if (_disposed)
            return;

        var privacyOff = CameraMuteController.IsCameraOff();
        MagneticCameraNotificationKind notification;
        lock (_magneticCameraGate)
        {
            _magneticCameraState = MagneticCameraPolicy.Transition(
                _magneticCameraState, eventKind, Environment.TickCount64, privacyOff, out notification, devicePath);
        }

        if (notification == MagneticCameraNotificationKind.None
            || MagneticCameraPolicy.NotificationText(notification) is not { } message
            || _disposed
            || _uiDispatcher.IsDisposed)
            return;

        var icon = notification is MagneticCameraNotificationKind.PrivacyOff
            or MagneticCameraNotificationKind.ConnectedPrivacyOff
            ? PanelIcon.CameraOff
            : PanelIcon.Camera;

        try
        {
            _uiDispatcher.BeginInvoke(() =>
            {
                if (!_disposed && HardwareSettings.NotificationsEnabled)
                    ShowNotification(message, icon);
            });
        }
        catch (InvalidOperationException)
        {
        }
    }

    private void OnDeviceChangeTimerTick(object? sender, EventArgs eventArgs)
    {
        _deviceChangeTimer.Stop();
        if (_disposed)
            return;

        // The device path found before reconnection is no longer valid.
        TouchpadVendorLink.InvalidateCache();
        _touchpadService.Restart();
        // The touchpad firmware forgets its settings on reconnection.
        _ = TouchpadApplyService.ReplayAsync(() => !_disposed);
    }

    // On modern standby (S0) systems the classic Resume power event is unreliable;
    // the display turning back on is the dependable wake signal.
    private void OnDisplayResume()
    {
        AppLog.Info("Display turned on, restoring keyboard backlight");
        RestoreAfterResume();
    }

    /// <summary>
    /// The common part of wake: power, backlight, indicators and display refresh rate.
    /// Called both on Resume and on display-on; the debounce is shared, so
    /// one wake does not perform the restore twice.
    /// </summary>
    private void RestoreAfterResume()
    {
        if (_disposed)
            return;

        var now = Environment.TickCount64;
        if (now - Interlocked.Read(ref _lastResumeRestore) < ResumeDebounceMilliseconds)
            return;

        Interlocked.Exchange(ref _lastResumeRestore, now);
        Interlocked.Exchange(ref _suppressBacklightEventsUntil, now + ResumeSettleMilliseconds);
        _ = RestoreHardwareAfterResumeAsync();
        // The driver drops the gamma curves on wake, so the eye-care mode is written again off the UI thread.
        _ = Task.Run(_eyeCare.ReapplyAfterResume);
        _ = ReplayTouchpadAfterWakeAsync(Volatile.Read(ref _resumeGeneration));
        // The firmware does not restore the microphone indicator after sleep.
        _ = Task.Run(_micMute.Sync);
        // After wake the driver returns the default rate, so
        // the display mode is checked again.
        _ = ApplyRefreshRateAfterResumeAsync();
    }

    private async Task ReplayTouchpadAfterWakeAsync(int generation)
    {
        bool Current() => !_disposed && generation == Volatile.Read(ref _resumeGeneration);
        try
        {
            for (var attempt = 0; attempt <= ResumeRestoreCheckCount && Current(); attempt++)
            {
                if (attempt > 0)
                {
                    await Task.Delay(WakeRecoveryPolicy.ResolveDelayMilliseconds(attempt - 1)).ConfigureAwait(false);
                    if (!Current())
                        return;
                    TouchpadVendorLink.InvalidateCache();
                }
                if (await TouchpadApplyService.ReplayAsync(Current).ConfigureAwait(false))
                {
                    if (Current() && TouchpadVendorLink.GetSupportedGestureIds() is null)
                        TouchpadVendorLink.TryQueryCapabilities();
                    return;
                }
            }
        }
        catch (Exception error) { AppLog.Error("Touchpad wake recovery failed", error); }
    }

    /// <summary>
    /// Reapplies keyboard backlight state, drifted battery charge limits, Fn Lock, and delayed
    /// HID touchpad initialization across bounded spaced checks after wake. Never re-sends an
    /// unconfirmed command and cancels cleanly on Suspend, consecutive Resume, or Dispose.
    /// </summary>
    private async Task RestoreHardwareAfterResumeAsync()
    {
        if (_disposed)
            return;

        var cts = new CancellationTokenSource();
        int generation;
        lock (_resumeCancelLock)
        {
            _resumeCts?.Cancel();
            _resumeCts = cts;
            generation = Interlocked.Increment(ref _resumeGeneration);
        }
        var token = cts.Token;

        var acquired = false;
        try
        {
            try
            {
                acquired = await _resumeRestoreLock.WaitAsync(TimeSpan.FromSeconds(1), token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            if (!acquired || _disposed || generation != Volatile.Read(ref _resumeGeneration))
                return;

            _backlightSchedule.PrepareResumeRestore();
            var backlightUserGeneration = HardwareSettings.BacklightPreferenceGeneration;
            var fnLockUserGeneration = HardwareSettings.FnLockPreferenceGeneration;
            var batteryUserGeneration = HardwareSettings.BatteryPreferenceGeneration;
            var backlightRestored = false;
            KeyboardBacklightLevel? lastBacklightLevel = null;
            var fnLockChecked = false;
            var outcome = WakeAttemptOutcome.BusyOrNotReady;

            for (var attempt = 0; attempt < ResumeRestoreCheckCount && !_disposed; attempt++)
            {
                if (generation != Volatile.Read(ref _resumeGeneration))
                    return;

                try
                {
                    await Task.Delay(WakeRecoveryPolicy.ResolveDelayMilliseconds(attempt), token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                if (_disposed || generation != Volatile.Read(ref _resumeGeneration))
                    return;

                if (!PrivilegedHardware.AreTasksAvailable())
                    break;

                var userChangedBacklight = HardwareSettings.BacklightPreferenceGeneration != backlightUserGeneration;
                var backlightLevel = userChangedBacklight ? null : _backlightSchedule.DesiredResumeLevel();
                var userChangedBattery = HardwareSettings.BatteryPreferenceGeneration != batteryUserGeneration;
                var batteryMode = userChangedBattery ? null : _batteryProtection.DesiredResumeMode();
                var userChangedFnLock = HardwareSettings.FnLockPreferenceGeneration != fnLockUserGeneration;
                var fnLockMode = !fnLockChecked && !userChangedFnLock && FnLockController.IsSupported()
                    ? HardwareSettings.PreferredFnLock
                    : null;
                if (!backlightLevel.HasValue && !batteryMode.HasValue && !fnLockMode.HasValue)
                    break;

                if (PrivilegedHardware.IsCommandPending())
                {
                    AppLog.Info($"Wake recovery attempt {attempt + 1}: command slot busy; deferring");
                    outcome = WakeAttemptOutcome.BusyOrNotReady;
                }
                else
                {
                    try
                    {
                        var succeeded = await PrivilegedHardware.TryRunResumeStateTaskSilentlyAsync(
                            backlightLevel, HardwareSettings.KeyboardBacklightTimeout, batteryMode, fnLockMode);
                        if (_disposed || generation != Volatile.Read(ref _resumeGeneration))
                            return;

                        outcome = succeeded ? WakeAttemptOutcome.Completed : WakeAttemptOutcome.BusyOrNotReady;
                        if (succeeded)
                        {
                            if (backlightLevel is { } appliedBacklight)
                            {
                                if (HardwareSettings.BacklightPreferenceGeneration == backlightUserGeneration)
                                {
                                    backlightRestored = true;
                                    lastBacklightLevel = appliedBacklight;
                                }
                                else if (!_disposed
                                    && HardwareSettings.PreferredKeyboardBacklight is { } userLevel
                                    && userLevel != appliedBacklight)
                                {
                                    // The user pressed Fn+Space or changed the panel while this resume write
                                    // was in flight; silently write the user's chosen level back once.
                                    if (await PrivilegedHardware.TryRunBacklightTaskAsync(userLevel, Elevation.Recovery)
                                        && !_disposed && generation == Volatile.Read(ref _resumeGeneration))
                                        HardwareSettings.KeyboardBacklight = userLevel;
                                }
                            }
                            if (_disposed || generation != Volatile.Read(ref _resumeGeneration))
                                return;
                            if (batteryMode is { } appliedBattery)
                            {
                                if (HardwareSettings.BatteryPreferenceGeneration == batteryUserGeneration
                                    && _batteryProtection.DesiredResumeMode() == appliedBattery)
                                {
                                    _batteryProtection.NoteRestoredMode(appliedBattery);
                                }
                                else if (!_disposed
                                    && _batteryProtection.DesiredResumeMode() is { } latestBattery
                                    && latestBattery != appliedBattery)
                                {
                                    if (await PrivilegedHardware.TryRunBatteryTaskSilentlyAsync(latestBattery, recovering: true)
                                        && !_disposed && generation == Volatile.Read(ref _resumeGeneration))
                                    {
                                        HardwareSettings.BatteryProtection = latestBattery;
                                        _batteryProtection.NoteRestoredMode(latestBattery);
                                    }
                                }
                            }
                            if (_disposed || generation != Volatile.Read(ref _resumeGeneration))
                                return;
                            if (fnLockMode is { } appliedFnLock)
                            {
                                if (HardwareSettings.FnLockPreferenceGeneration == fnLockUserGeneration)
                                {
                                    HardwareSettings.FnLock = appliedFnLock;
                                    fnLockChecked = true;
                                }
                                else if (!_disposed
                                    && HardwareSettings.PreferredFnLock is { } userFnLock
                                    && userFnLock != appliedFnLock)
                                {
                                    if (await PrivilegedHardware.TryRunFnLockTaskAsync(userFnLock, Elevation.Recovery)
                                        && !_disposed && generation == Volatile.Read(ref _resumeGeneration))
                                        HardwareSettings.FnLock = userFnLock;
                                    fnLockChecked = true;
                                }
                            }
                        }
                    }
                    catch (HardwareCommandUnconfirmedException exception)
                    {
                        // Never re-send a command whose task started with an unknown outcome.
                        AppLog.Error("Wake recovery command outcome is unconfirmed; aborting further retries", exception);
                        outcome = WakeAttemptOutcome.Unconfirmed;
                    }
                    catch (Exception exception)
                    {
                        AppLog.Error("Hardware state restore after resume failed", exception);
                        outcome = WakeAttemptOutcome.TransientFailure;
                    }
                }

                if (!WakeRecoveryPolicy.ShouldContinueAttempts(
                        attempt,
                        ResumeRestoreCheckCount,
                        outcome,
                        generation == Volatile.Read(ref _resumeGeneration),
                        _disposed))
                {
                    break;
                }
            }

            if (_disposed || generation != Volatile.Read(ref _resumeGeneration))
                return;

            var recovery = await WakeRecoveryPolicy.FinishBacklightAsync(
                    outcome, _backlightSchedule.RestoreScheduleTimer,
                    () => HardwareSettings.BacklightPreferenceGeneration == backlightUserGeneration
                        ? _backlightSchedule.FinishResumeRestoreAsync(lastBacklightLevel, backlightRestored)
                        : Task.CompletedTask);

            if (!_disposed && generation == Volatile.Read(ref _resumeGeneration))
            {
                var windowsOnly = recovery == WakePowerRecovery.WindowsOnly;
                await ApplyAutoWindowsPowerModeAsync("resume", overlayOnly: windowsOnly);
                if (!windowsOnly && !_disposed && generation == Volatile.Read(ref _resumeGeneration))
                    await RestoreManualPerformanceModeAsync("resume");
            }
        }
        finally
        {
            if (acquired)
                _resumeRestoreLock.Release();
            lock (_resumeCancelLock)
            {
                if (ReferenceEquals(_resumeCts, cts))
                    _resumeCts = null;
            }
            cts.Dispose();
        }
    }

    private void HandleKeyboardBacklightChanged(KeyboardBacklightLevel level)
    {
        Interlocked.Increment(ref _backlightUserChangeGeneration);
        if (_disposed || _uiDispatcher.IsDisposed)
            return;

        try
        {
            _uiDispatcher.BeginInvoke(() =>
            {
                if (_disposed)
                    return;
                HardwareSettings.KeyboardBacklight = level;
                HardwareSettings.PreferredKeyboardBacklight = level;
                _backlightSchedule.SetManualOverride();
                // CS-10: keep foreground KeyboardPage / OverviewPage in sync with Fn+Space.
                RefreshPerformanceUi(clearPendingAutoAc: false);
                if (HardwareSettings.FunctionHotkeysEnabled)
                    ShowBacklightNotification(level);
            });
        }
        catch (InvalidOperationException)
        {
        }
    }

    /// <summary>
    /// Fn+Space is handled by the firmware itself; the event only reports the level
    /// it has already applied. The card repeats the three steps of the cycle with a
    /// Windows 11-style progress bar and matching backlight icon.
    /// </summary>
    private void ShowBacklightNotification(KeyboardBacklightLevel level)
    {
        var (title, icon, step, valueText) = level switch
        {
            KeyboardBacklightLevel.Off => (
                L.T("Подсветка клавиатуры: выключена", "Keyboard backlight: off", "键盘背光：关闭"),
                PanelIcon.BacklightOff,
                0,
                L.T("Выкл", "Off", "关闭")),
            KeyboardBacklightLevel.Low => (
                L.T("Подсветка клавиатуры: слабая", "Keyboard backlight: weak", "键盘背光：弱"),
                PanelIcon.BacklightLow,
                1,
                L.T("Слаб.", "Low", "弱")),
            _ => (
                L.T("Подсветка клавиатуры: сильная", "Keyboard backlight: strong", "键盘背光：强"),
                PanelIcon.BacklightHigh,
                2,
                L.T("Сильн.", "High", "强"))
        };

        ShowNotification(
            title,
            icon,
            meter: new NotificationMeter(NotificationOverlay.StepProgress(step, 2), valueText, "backlight"));
    }

    /// <summary>
    /// The single entry for every remappable function key.
    ///
    /// The mapping is read on the WMI event thread: it is one registry value from the key
    /// that is already open, and everything slower is left to the action itself.
    /// </summary>
    private void RunHotkey(HotkeyKey key)
    {
        if (_disposed)
            return;

        var action = HotkeyBindings.Resolve(key);
        // A key that still does what it always did is not worth a log line on every press.
        // A remapped one is: that line is what a press behaving unexpectedly is explained by.
        if (action != HotkeyBindings.Default(key))
            AppLog.Info($"Function key {key} is mapped to {action}");

        switch (action)
        {
            case HotkeyAction.MicMute:
                ToggleMicrophone();
                break;
            case HotkeyAction.Camera:
                ToggleCamera();
                break;
            case HotkeyAction.Screenshot:
                OpenScreenshot();
                break;
            case HotkeyAction.ControlPanel:
                OpenControlPanel();
                break;
            case HotkeyAction.RefreshRate:
                CycleRefreshRate();
                break;
            case HotkeyAction.PerformanceMode:
                TogglePerformanceMode();
                break;
            case HotkeyAction.EyeCare:
                ToggleEyeCare();
                break;
            case HotkeyAction.BrightnessUp:
                _ = Task.Run(() => StepBrightness(up: true));
                break;
            case HotkeyAction.BrightnessDown:
                _ = Task.Run(() => StepBrightness(up: false));
                break;
            case HotkeyAction.BacklightCycle:
                _ = Task.Run(CycleBacklightAsync);
                break;
            case HotkeyAction.Touchscreen:
                _ = Task.Run(() =>
                {
                    var off = TouchscreenController.IsEnabled() != false;
                    if (_disposed || _uiDispatcher.IsDisposed)
                        return;
                    try
                    {
                        _uiDispatcher.BeginInvoke(() =>
                        {
                            if (!_disposed)
                                ApplyTouchscreenToggle(off);
                        });
                    }
                    catch (InvalidOperationException)
                    {
                    }
                });
                break;
            case HotkeyAction.VolumeUp:
                SystemKeys.Press(Keys.VolumeUp);
                break;
            case HotkeyAction.VolumeDown:
                SystemKeys.Press(Keys.VolumeDown);
                break;
            case HotkeyAction.VolumeMute:
                SystemKeys.Press(Keys.VolumeMute);
                break;
            case HotkeyAction.PlayPause:
                SystemKeys.Press(Keys.MediaPlayPause);
                break;
            case HotkeyAction.NextTrack:
                SystemKeys.Press(Keys.MediaNextTrack);
                break;
            case HotkeyAction.PreviousTrack:
                SystemKeys.Press(Keys.MediaPreviousTrack);
                break;
            case HotkeyAction.LockScreen:
                SystemKeys.LockScreen();
                break;
            case HotkeyAction.ScreenOff:
                _ = Task.Run(SystemKeys.TurnOffScreen);
                break;
            case HotkeyAction.Calculator:
                _ = Task.Run(StartCalculator);
                break;
            case HotkeyAction.SystemTheme:
                _ = Task.Run(ToggleSystemTheme);
                break;
            case HotkeyAction.KeepAwake:
                RunOnUiThread(ToggleKeepAwake);
                break;
            case HotkeyAction.WinKeyLock:
                RunOnUiThread(() => _winKeyLock.TryToggle(out _));
                break;
            default:
                AppLog.Info($"Function key {key} does nothing");
                break;
        }
    }

    /// <summary>
    /// The same switch the tray menu uses, on the UI thread: a policy refusal turns into a
    /// dialog there, and the tray icon is a control.
    /// </summary>
    private void TogglePerformanceMode()
    {
        if (_disposed || _uiDispatcher.IsDisposed)
            return;

        try
        {
            _uiDispatcher.BeginInvoke(() => _ = PowerUnlockMenu.ApplyModeAsync(
                () => RefreshPerformanceUi(), RequestSilentModeRefresh, PrepareInteractivePerformanceAsync));
        }
        catch (InvalidOperationException)
        {
        }
    }

    /// <summary>
    /// The eye comfort curve is written by the display driver, so it needs neither the
    /// privileged task nor the UI thread - only a thread that is not the firmware's.
    /// </summary>
    private void ToggleEyeCare()
    {
        _ = Task.Run(() =>
        {
            try
            {
                _eyeCare.SetEnabled(!HardwareSettings.EyeCareEnabled);
            }
            catch (Exception exception)
            {
                AppLog.Error("Eye comfort toggle by a function key failed", exception);
            }
        });
    }

    // Same order as PC Manager: the firmware makes the step and Windows draws the standard
    // OSD. The WMI fallback changes the value without an OSD, which is still better than a
    // dead key.
    private void StepBrightness(bool up)
    {
        try
        {
            // DI-D6: stamp before changing internal brightness so an early WMI echo is suppressed.
            _externalBrightness.NoteManualStepStarting();
            if (!HonorAcpiBrightness.TryStep(up) && BrightnessController.Change(up ? 10 : -10) < 0)
                return;
            _externalBrightness.StepAllIfSynced(up ? 10 : -10);
        }
        catch (Exception exception)
        {
            AppLog.Error("Brightness step by a function key failed", exception);
        }
    }

    /// <summary>
    /// Fn+Space is handled by the firmware and only reported to us; a key mapped to the
    /// backlight has to do the cycle itself. The level comes from the stored value, which the
    /// firmware events keep in step with the real one.
    /// </summary>
    private async Task CycleBacklightAsync()
    {
        if (!DeviceState.Read().Controls.ShowLevel)
            return;
        var next = HardwareSettings.KeyboardBacklight switch
        {
            KeyboardBacklightLevel.Off => KeyboardBacklightLevel.Low,
            KeyboardBacklightLevel.Low => KeyboardBacklightLevel.High,
            _ => KeyboardBacklightLevel.Off
        };

        try
        {
            await _backlightSchedule.RunManualAsync(() => HardwareCommand.ApplyAsync(
                () => PrivilegedHardware.TryRunBacklightTaskAsync(next),
                "--set-keyboard-backlight",
                next.ToString(),
                L.T("Не удалось изменить подсветку клавиатуры.",
                    "Could not change the keyboard backlight.",
                    "无法更改键盘背光。"),
                () =>
                {
                    HardwareSettings.KeyboardBacklight = next;
                    HardwareSettings.PreferredKeyboardBacklight = next;
                    _backlightSchedule.SetManualOverride();
                    ShowBacklightNotification(next);
                }));
        }
        catch (Exception exception)
        {
            AppLog.Error("Keyboard backlight cycle by a function key failed", exception);
        }
    }

    /// <summary>
    /// The Windows preference, not this window's: it repaints the taskbar, the Start menu and
    /// every application that follows the system - this one included, on its next activation.
    /// </summary>
    private static void ToggleSystemTheme()
    {
        try
        {
            SystemTheme.SetDark(!SystemTheme.IsDark);
        }
        catch (Exception exception)
        {
            AppLog.Error("Windows theme toggle by a function key failed", exception);
        }
    }

    private static void StartCalculator()
    {
        try
        {
            SystemKeys.OpenCalculator();
        }
        catch (Exception exception)
        {
            AppLog.Error("Calculator launch by a function key failed", exception);
        }
    }

    // The microphone toggle, the action F7 carries by default. Talking to the audio engine
    // and to the BIOS takes noticeable time, and the WMI event thread cannot be held: it is
    // shared by all firmware events.
    private void ToggleMicrophone()
    {
        if (_disposed)
            return;

        _ = Task.Run(() =>
        {
            lock (_micToggleNotificationLock)
            {
                if (_micMute.Toggle() is { } muted)
                    ShowMicrophoneNotification(muted);
            }
        });
    }

    /// <summary>
    /// The light on the key is visible only from behind the keyboard, and the sound itself disappears
    /// silently - so, as with the camera, the switch is reported by a shell
    /// notification.
    /// </summary>
    private void ShowMicrophoneNotification(bool muted)
    {
        ShowNotification(
            muted
                ? L.T("Микрофон выключен", "Microphone is off", "麦克风已关闭")
                : L.T("Микрофон включён", "Microphone is on", "麦克风已开启"),
            muted ? PanelIcon.MicrophoneOff : PanelIcon.Microphone);
    }

    // The camera switch, the action F8 carries by default. Writing to the registry and, on
    // the first press, starting the privileged task - the WMI event thread must not be held
    // for that.
    private void ToggleCamera()
    {
        if (_disposed)
            return;

        _ = Task.Run(() =>
        {
            if (!CameraMuteController.IsSupported())
            {
                AppLog.Info("Camera switch unavailable: ASvidDMFT filter is not installed");
                ShowNotification(
                    L.T("Переключатель камеры недоступен",
                        "Camera switch is unavailable",
                        "当前驱动不支持摄像头开关"),
                    PanelIcon.CameraOff);
                return;
            }

            lock (_cameraToggleNotificationLock)
            {
                if (_cameraMute.Toggle() is { } off)
                    ShowCameraNotification(off);
            }
        });
    }

    /// <summary>
    /// The camera state is not visible anywhere - neither a light on the key nor an indicator
    /// in the system - so the switch is reported by a shell notification.
    /// </summary>
    private void ShowCameraNotification(bool off)
    {
        ShowNotification(
            off
                ? L.T("Камера выключена", "Camera is off", "摄像头已关闭")
                : L.T("Камера включена", "Camera is on", "摄像头已开启"),
            off ? PanelIcon.CameraOff : PanelIcon.Camera);
    }

    // The F3 key. The firmware turns the panel off and on itself, and the event already carries
    // the ready state - with separate code for off and for on.
    // All the application has to do is show it: there is neither a light nor an indicator in the system.
    private void HandleTouchpadChanged(bool disabled)
    {
        if (_disposed)
            return;

        AppLog.Info($"Touchpad {(disabled ? "disabled" : "enabled")} by F3 key");
        ShowNotification(
            disabled
                ? L.T("Тачпад выключен", "Touchpad is off", "触控板已关闭")
                : L.T("Тачпад включён", "Touchpad is on", "触控板已开启"),
            disabled ? PanelIcon.TouchpadOff : PanelIcon.Touchpad);
    }

    // The refresh rate cycle, the action Fn+R carries by default. While Honor PC Manager was
    // installed, the rate was switched by its OSD; after its removal the key is silent, so
    // the rate choice is repeated here: the next supported rate in the current resolution,
    // cyclically.
    private void CycleRefreshRate()
    {
        if (_disposed)
            return;

        _ = Task.Run(async () =>
        {
            try
            {
                // CCL-01: cycle through RefreshRateService._applyLock so Fn+R serializes with auto-switches.
                var (outcome, next, rates) = await _refreshRate.CycleToNextAsync("function-key");
                if (outcome != RefreshRateApplyOutcome.Applied)
                {
                    if (outcome == RefreshRateApplyOutcome.Failed)
                        AppLog.Error($"Refresh rate switch to {next} Hz by a function key failed");
                    return;
                }

                ShowNotification(
                    L.T(
                        $"Частота обновления: {next} Гц",
                        $"Refresh rate: {next} Hz",
                        $"刷新率：{next} Hz"),
                    PanelIcon.RefreshRate,
                    meter: new NotificationMeter(
                        NotificationOverlay.RateProgress(next, rates),
                        L.T($"{next} Гц", $"{next} Hz", $"{next} Hz"),
                        "refresh-rate"));
                // CS-10: refresh foreground DisplayPage / OverviewPage after Fn+R.
                RefreshPerformanceUiOnUiThread(clearPendingAutoAc: false);
            }
            catch (Exception exception)
            {
                AppLog.Error("Refresh rate switch by a function key failed", exception);
            }
        });
    }

    // The touchpad's two-finger Control Center swipe arrives on the HID reader
    // thread. It shares the panel switch with the tray icon and F10, but must be
    // forwarded to the UI thread like the F10 path.
    private void ToggleControlPanelFromTouchpad()
    {
        if (_disposed || _uiDispatcher.IsDisposed)
            return;

        // The stored switch and firmware capability bitmap are checked here as well: the
        // firmware can keep reporting the swipe for a moment after the switch was turned
        // off, and the switch is what the menu and the panel show.
        if (!TouchpadGesturesController.IsActive(TouchpadEdgeGesture.ControlCenter))
            return;

        AppLog.Info("Control panel toggled by touchpad Control Center gesture");
        try
        {
            _uiDispatcher.BeginInvoke(ToggleControlPanel);
        }
        catch (InvalidOperationException)
        {
        }
    }

    // Right-edge volume swipe on models that delegate volume adjustments to the host
    // (0E 04 01/02). ZQC-P adjusts volume inside firmware and never emits this report.
    private void StepVolumeFromTouchpad(bool up)
    {
        if (_disposed || !TouchpadGesturesController.IsActive(TouchpadEdgeGesture.Volume))
            return;

        SystemKeys.Press(up ? Keys.VolumeUp : Keys.VolumeDown);
    }

    // The corner press arrives on the HID reader thread. It is handled right there
    // instead of being forwarded like the panel toggle: minimizing and closing act on
    // another process's window and never touch this application's UI thread.
    private void HandleTouchpadWindowCorner(TouchpadWindowCorner corner)
    {
        if (_disposed)
            return;

        // The stored switch and firmware capability bitmap are checked here as well: the
        // firmware can keep reporting the press for a moment after the switch was turned
        // off, and the switch is what the menu and the panel show.
        if (!TouchpadGesturesController.IsActive(TouchpadEdgeGesture.WindowCorners))
            return;

        try
        {
            WindowCornerActions.Apply(corner);
        }
        catch (Exception exception)
        {
            AppLog.Error($"Touchpad corner gesture {corner} failed", exception);
        }
    }

    // Opening the panel, the action F10 carries by default. Opening a window is a UI-thread
    // operation, so the WMI event thread only forwards the request.
    private void OpenControlPanel()
    {
        if (_disposed || _uiDispatcher.IsDisposed)
            return;

        AppLog.Info("Control panel toggled by a function key");
        try
        {
            _uiDispatcher.BeginInvoke(ToggleControlPanel);
        }
        catch (InvalidOperationException)
        {
        }
    }

    // Screen area selection, the action F12 carries by default - the same as Win+Shift+S.
    // Launching through the shell can take time, so it is not done on the WMI event thread.
    private void OpenScreenshot()
    {
        if (_disposed)
            return;

        _ = Task.Run(() =>
        {
            try
            {
                using var _ = Process.Start(new ProcessStartInfo("ms-screenclip:") { UseShellExecute = true });
            }
            catch (Exception exception)
            {
                AppLog.Error("Screen snip launch failed", exception);
            }
        });
    }

    // The notification is shown by the tray icon, and it lives on the UI thread.
    // First our own card is tried: the shell balloon does not replace the previous
    // message but queues it, and with frequent presses of the microphone
    // and camera keys the second notification was several seconds late.
    private void ShowNotification(string title, PanelIcon? icon = null, bool force = false, NotificationMeter? meter = null)
    {
        // The switch is on the settings page. A person who turned the cards off has no
        // light on the camera and microphone keys either, but that is their choice:
        // the alternative is a card reappearing after it was explicitly disabled.
        // A failure is not one of those cards: it is the only warning the person gets
        // before the process takes the icon away.
        if (_disposed || _uiDispatcher.IsDisposed || (!force && !HardwareSettings.NotificationsEnabled))
            return;

        try
        {
            _uiDispatcher.BeginInvoke(() => PresentNotification(title, icon, meter));
        }
        catch (InvalidOperationException)
        {
        }
    }

    private void PresentNotification(string title, PanelIcon? icon, NotificationMeter? meter = null)
    {
        try
        {
            if (_disposed)
                return;

            if (NotificationOverlay.TryPresent(title, icon, meter, () => ShowNotificationFallback(title)))
                return;
            ShowNotificationFallback(title);
        }
        catch (Exception error)
        {
            AppLog.Error("Notification presentation failed", error);
        }
    }

    private void ShowNotificationFallback(string title)
    {
        try
        {
            if (_disposed)
                return;
            _notifyIcon.ShowBalloonTip(
                NotificationTimeoutMilliseconds,
                title,
                string.Empty,
                ToolTipIcon.Info);
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not show the notification", exception);
        }
    }

    /// <summary>
    /// Puts a failure on screen from any thread, including one that is about to take the
    /// process down. A message that was only posted would never be drawn - the process ends
    /// as soon as the exception handler returns - so the post is waited for, briefly.
    /// </summary>
    private void ReportFailure(string message)
    {
        if (_disposed || _uiDispatcher.IsDisposed)
            return;

        try
        {
            if (!_uiDispatcher.InvokeRequired)
            {
                PresentNotification(message, null);
                return;
            }

            var presented = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _uiDispatcher.BeginInvoke(() =>
            {
                try
                {
                    PresentNotification(message, null);
                }
                finally
                {
                    presented.TrySetResult();
                }
            });
            _ = presented.Task.Wait(FailureNotificationWaitMilliseconds);
        }
        catch (InvalidOperationException)
        {
            // ObjectDisposedException is one of these: the window is already gone.
        }
    }

    private void OnTrayIconMouseMove(object? sender, MouseEventArgs eventArgs)
    {
        if (_disposed)
            return;

        try
        {
            _lastTrayMousePosition = Control.MousePosition;
            if (!_trayHoverTimer.Enabled)
                _trayHoverTimer.Start();

            // Restarted on every move, so it only fires once the pointer has settled on the
            // icon: a pointer that is merely crossing it never starts a read.
            _trayHoverSettleTimer.Stop();
            _trayHoverSettleTimer.Start();
            UpdateTrayTooltip();
        }
        catch (Exception exception)
        {
            AppLog.Error("Tray tooltip update failed", exception);
        }
    }

    private void OnTrayHoverSettleTick(object? sender, EventArgs eventArgs)
    {
        _trayHoverSettleTimer.Stop();
        if (_disposed || Control.MousePosition != _lastTrayMousePosition)
            return;

        _ = RefreshSensorsAsync();
    }

    private void OnTrayHoverTimerTick(object? sender, EventArgs eventArgs)
    {
        if (_disposed || Control.MousePosition != _lastTrayMousePosition)
        {
            _trayHoverTimer.Stop();
            return;
        }

        UpdateTrayTooltip();
        _ = RefreshSensorsAsync();
    }

    /// <summary>
    /// Rebuilds the tooltip no more often than once per <see cref="TooltipMinIntervalMilliseconds"/>,
    /// and talks to the shell only when the text has actually changed.
    /// </summary>
    private void UpdateTrayTooltip(bool force = false)
    {
        if (_disposed)
            return;

        var now = Environment.TickCount64;
        if (!force && now - _lastTooltipUpdate < TooltipMinIntervalMilliseconds)
            return;

        _lastTooltipUpdate = now;
        var text = DiagnosticsService.BuildCompactToolTip();
        if (_keepAwake.IsActive)
        {
            var awakeLine = L.T("Не усыплять: ", "Keep awake: ", "保持亮屏：") + _keepAwake.FormatStatus();
            var combined = $"{text}\n{awakeLine}";
            // NotifyIcon.Text has a 127-character Win32 limit.
            if (combined.Length <= 127)
                text = combined;
        }
        if (text == _tooltipCache)
            return;

        _tooltipCache = text;
        _notifyIcon.Text = text;
    }

    /// <summary>
    /// A <c>0x2A8</c> event asks for a silent performance-mode readback without using a
    /// forced refresh: the shared sensor throttle still applies, and the pending flag
    /// keeps the request so a mode change arriving inside that window is read afterwards.
    /// </summary>
    private void RequestSilentModeRefresh()
    {
        if (_disposed || !PrivilegedHardware.AreTasksAvailable())
            return;
        Interlocked.Exchange(ref _silentModeRefreshPending, 1);
        _ = DrainSilentModeRefreshAsync();
    }

    internal static int SilentModeRefreshDelayMilliseconds(long now, long lastRefresh, int interval)
        => (int)Math.Clamp(interval - (now - lastRefresh), 0, interval);

    private async Task DrainSilentModeRefreshAsync()
    {
        if (Interlocked.CompareExchange(ref _silentModeRefreshDraining, 1, 0) != 0)
            return;

        try
        {
            while (!_disposed && Interlocked.Exchange(ref _silentModeRefreshPending, 0) == 1)
            {
                var delay = SilentModeRefreshDelayMilliseconds(
                    Environment.TickCount64,
                    Interlocked.Read(ref _lastSensorRefresh),
                    SensorRefreshIntervalMilliseconds);
                if (delay > 0)
                {
                    await Task.Delay(delay);
                    if (_disposed)
                        return;
                }

                // Requests that arrived during the wait are answered by the read about
                // to run; only an event arriving after this point needs another pass.
                Interlocked.Exchange(ref _silentModeRefreshPending, 0);
                await RefreshSensorsAsync(requeueSilent: true);
            }
        }
        catch (Exception exception)
        {
            AppLog.Error("Silent performance mode refresh failed", exception);
        }
        finally
        {
            Interlocked.Exchange(ref _silentModeRefreshDraining, 0);
            if (!_disposed && Volatile.Read(ref _silentModeRefreshPending) == 1)
                _ = DrainSilentModeRefreshAsync();
        }
    }

    private Task RefreshSensorsAsync(bool force = false, bool requeueSilent = false)
    {
        if (_disposed)
            return Task.CompletedTask;

        lock (_sensorRefreshLock)
        {
            if (_sensorRefreshInProgress != 0)
            {
                if (force)
                    Interlocked.Exchange(ref _sensorRefreshQueued, 1);
                else if (requeueSilent)
                    Interlocked.Exchange(ref _silentModeRefreshPending, 1);
                return _activeSensorRefresh;
            }

            if (!force && Environment.TickCount64 - Interlocked.Read(ref _lastSensorRefresh) < SensorRefreshIntervalMilliseconds)
            {
                if (requeueSilent)
                {
                    Interlocked.Exchange(ref _silentModeRefreshPending, 1);
                    return Task.CompletedTask;
                }

                // Nothing was read, and a window waiting for a snapshot has to hear that:
                // otherwise it would keep saying that a read is in progress.
                NotifySensorsFinished(succeeded: false);
                return Task.CompletedTask;
            }

            _sensorRefreshInProgress = 1;
            Interlocked.Exchange(ref _lastSensorRefresh, Environment.TickCount64);
            _activeSensorRefresh = RunSensorRefreshAsync(requeueSilent);
            return _activeSensorRefresh;
        }
    }

    private void RequestModeReadback()
    {
        if (_disposed)
            return;

        // RS-F4: set pending and enqueue/start inside the same lock so a finishing poll
        // cannot clear _modeRefreshCheckPending right after this event set it.
        lock (_sensorRefreshLock)
        {
            if (_disposed)
                return;
            if (!PrivilegedHardware.AreTasksAvailable())
            {
                Interlocked.Exchange(ref _modeRefreshCheckPending, 0);
                return;
            }
            Interlocked.Exchange(ref _modeRefreshCheckPending, 1);
            if (_sensorRefreshInProgress != 0)
            {
                Interlocked.Exchange(ref _sensorRefreshQueued, 1);
                return;
            }
            _sensorRefreshInProgress = 1;
            Interlocked.Exchange(ref _lastSensorRefresh, Environment.TickCount64);
            _activeSensorRefresh = RunSensorRefreshAsync();
        }
    }

    private Task<bool> RequestPerformanceProbeAsync()
    {
        lock (_sensorRefreshLock)
        {
            if (_disposed || !PrivilegedHardware.AreTasksAvailable())
                return Task.FromResult(false);
            return _performanceProbes.Request(() => _ = RefreshSensorsAsync(force: true));
        }
    }

    private Task<PerformanceReadiness> PrepareInteractivePerformanceAsync()
        => PreparePerformanceAsync(PerformanceProbeIntent.Interactive, retry: false);

    private async Task<PerformanceReadiness> PreparePerformanceAsync(PerformanceProbeIntent intent, bool retry)
    {
        var wake = Volatile.Read(ref _resumeGeneration);
        var preference = HardwareSettings.PerformancePreferenceGeneration;
        var rules = HardwareSettings.AutoPowerModeGeneration;
        var line = SystemInformation.PowerStatus.PowerLineStatus;
        bool Current() => !_disposed && wake == Volatile.Read(ref _resumeGeneration)
            && preference == HardwareSettings.PerformancePreferenceGeneration
            && rules == HardwareSettings.AutoPowerModeGeneration
            && line == SystemInformation.PowerStatus.PowerLineStatus
            && !HardwareSettings.HunterModeActive;

        var result = await PerformanceProbePolicy.PrepareAsync(intent,
            () => DeviceState.Read().Capabilities, Current, RequestPerformanceProbeAsync,
            retry && PrivilegedHardware.AreTasksAvailable() ? () => Task.Delay(1500) : null,
            PrivilegedHardware.AreTasksAvailable);
        if (result != PerformanceReadiness.Ready)
            AppLog.Info($"BIOS performance request skipped ({result}, intent={intent})");
        return result;
    }

    private async Task RunSensorRefreshAsync(bool silentReadback = false)
    {
        // Each refresh starts under _sensorRefreshLock, including a queued follow-up.
        var probe = _performanceProbes.Start();
        var succeeded = false;
        var wasPerformanceActive = HardwareSettings.PerformanceModeActive;
        try
        {
            var eventRead = silentReadback || Volatile.Read(ref _modeRefreshCheckPending) == 1;
            for (var attempt = 0; !_disposed; attempt++)
            {
                var attemptStarted = Environment.TickCount64;
                try
                {
                    succeeded = await PrivilegedHardware.TryReadSensorsTaskAsync();
                }
                catch (Exception error) when (eventRead && attempt < 2)
                {
                    AppLog.Error("Mode readback failed; retrying", error);
                }
                if (succeeded || !eventRead || attempt >= 2 || _disposed
                    || Environment.TickCount64 - attemptStarted > 10_000)
                    break;
                await Task.Delay(1000);
            }
            if (!succeeded || _disposed || _uiDispatcher.IsDisposed)
                return;

            var isPerformanceActive = HardwareSettings.PerformanceModeActive;
            var isHunterActive = HardwareSettings.HunterModeActive;
            var checkModeEvent = Volatile.Read(ref _modeRefreshCheckPending) == 1;
            var transitionChanged = wasPerformanceActive != isPerformanceActive;
            if (!transitionChanged && checkModeEvent)
            {
                var recentPoll = Interlocked.Exchange(ref _pendingPollTransitionActive, -1);
                if (recentPoll >= 0
                    && (recentPoll == 1) == isPerformanceActive
                    && Environment.TickCount64 - Interlocked.Read(ref _pendingPollTransitionTick) < 2000)
                {
                    transitionChanged = true;
                    isPerformanceActive = recentPoll == 1;
                }
            }
            else if (transitionChanged && !checkModeEvent && !isHunterActive)
            {
                Interlocked.Exchange(ref _pendingPollTransitionActive, isPerformanceActive ? 1 : 0);
                Interlocked.Exchange(ref _pendingPollTransitionTick, Environment.TickCount64);
            }

            if (checkModeEvent && (transitionChanged || isHunterActive))
                Interlocked.Exchange(ref _modeRefreshCheckPending, 0);
            // The poll also verifies the mode against the firmware, so the icon is updated as well.
            _uiDispatcher.BeginInvoke(() =>
            {
                if (_disposed)
                    return;
                // RS-F1: when "handle hardware shortcuts" is disabled, do not rewrite Windows
                // power mode or show mode notification cards from firmware readbacks.
                // A prerequisite probe belongs to the caller's power transition.
                // Only an actual firmware event may override it from this callback.
                if (transitionChanged && !isHunterActive && (!probe || checkModeEvent)
                    && ShouldApplyModeRefreshEffects(HardwareSettings.FunctionHotkeysEnabled))
                {
                    if (checkModeEvent && isPerformanceActive && !PerformanceModePolicy.CanEnable(out _))
                    {
                        HandlePowerModeKey(true);
                        return;
                    }

                    if (isPerformanceActive)
                        WindowsPowerModeService.RememberCurrentBeforePerformance();
                    _ = WindowsPowerModeService.SyncForPerformanceMode(
                        isPerformanceActive, checkModeEvent ? "fn+p" : "sensors");
                    if (checkModeEvent)
                    {
                        UpdateTrayTooltip(force: true);
                        RefreshPerformanceUi(clearPendingAutoAc: false);
                        ShowPerformanceModeNotification(isPerformanceActive);
                        return;
                    }
                }
                UpdateTrayTooltip(force: true);
                RefreshPerformanceUi(clearPendingAutoAc: false);
            });
        }
        catch (Exception exception)
        {
            AppLog.Error("Hardware sensor refresh failed", exception);
        }
        finally
        {
            lock (_sensorRefreshLock)
            {
                if (probe)
                    _performanceProbes.Finish(succeeded && !_disposed);
                if (!_disposed && Interlocked.Exchange(ref _sensorRefreshQueued, 0) == 1)
                {
                    _sensorRefreshInProgress = 1;
                    Interlocked.Exchange(ref _lastSensorRefresh, Environment.TickCount64);
                    _activeSensorRefresh = RunSensorRefreshAsync();
                }
                else
                {
                    _sensorRefreshInProgress = 0;
                    var retryModeReadback = !_disposed && !succeeded
                        && Volatile.Read(ref _modeRefreshCheckPending) == 1;
                    if (retryModeReadback)
                    {
                        // A hotkey event is not lost just because the readback missed its
                        // first window: retry through the throttled silent-refresh loop.
                        Interlocked.Exchange(ref _silentModeRefreshPending, 1);
                        _ = DrainSilentModeRefreshAsync();
                    }
                    else
                    {
                        Interlocked.Exchange(ref _modeRefreshCheckPending, 0);
                    }
                }
            }
            NotifySensorsFinished(succeeded);
        }
    }

    /// <summary>
    /// Tells an open panel that the read it asked for has finished. The window still runs
    /// no poll of its own: it reads the snapshot the task wrote and repaints from it.
    /// </summary>
    private void NotifySensorsFinished(bool succeeded)
    {
        if (_disposed || _uiDispatcher.IsDisposed)
            return;

        try
        {
            _uiDispatcher.BeginInvoke(() =>
            {
                if (_disposed)
                    return;
                foreach (var panel in Application.OpenForms.OfType<ControlPanelForm>())
                    panel.NotifySensorsFinished(succeeded);
            });
        }
        catch (InvalidOperationException)
        {
            // The dispatcher went away between the check and the call: the panel went too.
        }
    }

    private void OnTrayIconMouseClick(object? sender, MouseEventArgs eventArgs)
    {
        if (_disposed)
            return;

        if (eventArgs.Button == MouseButtons.Left)
        {
            var now = Environment.TickCount64;
            if (now - Interlocked.Read(ref _lastTrayLeftClick) < SystemInformation.DoubleClickTime)
                return;

            Interlocked.Exchange(ref _lastTrayLeftClick, now);
            HideNativeTooltip();
            ToggleControlPanel();
            return;
        }

        if (eventArgs.Button == MouseButtons.Right)
        {
            using var menu = CreateMenu();
            var commandId = menu.Show(_window.Handle);
            HideNativeTooltip();
            var action = menu.GetCallback(commandId);
            if (action is null)
                return;

            if (_disposed || _uiDispatcher.IsDisposed)
                return;

            try
            {
                _uiDispatcher.BeginInvoke(action);
            }
            catch (InvalidOperationException)
            {
                // The tray is leaving between the menu and the post: like the other twelve
                // marshalling points, a closed dispatcher is not an error to report.
            }
        }
    }

    private void OnMenuTooltip(string? text)
    {
        if (_disposed || _uiDispatcher.IsDisposed)
            return;

        if (text == null)
        {
            HideNativeTooltip();
            return;
        }

        var mousePos = Control.MousePosition;
        var textPtr = System.Runtime.InteropServices.Marshal.StringToHGlobalUni(text);
        var previousText = _tooltipText;
        _tooltipText = textPtr;
        var ti = new NativeMethods.ToolInfo
        {
            Size = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.ToolInfo>(),
            Flags = NativeMethods.TtfIdIsHwnd | NativeMethods.TtfTrack | NativeMethods.TtfAbsolute | NativeMethods.TtfTransparent,
            Window = _window.Handle,
            Id = _window.Handle,
            Text = textPtr
        };
        if (_tooltipAdded)
            NativeMethods.SendMessage(_tooltipHandle, NativeMethods.TtmUpdateTipTextW, 0, ref ti);
        else
        {
            NativeMethods.SendMessage(_tooltipHandle, NativeMethods.TtmAddToolW, 0, ref ti);
            _tooltipAdded = true;
        }
        var pos = ((mousePos.Y + 20) << 16) | ((mousePos.X + 16) & 0xFFFF);
        NativeMethods.SendMessage(_tooltipHandle, NativeMethods.TtmTrackPosition, 0, pos);
        NativeMethods.SendMessage(_tooltipHandle, NativeMethods.TtmTrackActivate, 1, ref ti);
        if (previousText != IntPtr.Zero)
            System.Runtime.InteropServices.Marshal.FreeHGlobal(previousText);
    }

    private void HideNativeTooltip()
    {
        if (_tooltipHandle == IntPtr.Zero || !_tooltipAdded)
            return;

        var ti = new NativeMethods.ToolInfo
        {
            Size = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.ToolInfo>(),
            Flags = NativeMethods.TtfIdIsHwnd | NativeMethods.TtfTrack | NativeMethods.TtfAbsolute | NativeMethods.TtfTransparent,
            Window = _window.Handle,
            Id = _window.Handle,
            Text = _tooltipText
        };
        NativeMethods.SendMessage(_tooltipHandle, NativeMethods.TtmTrackActivate, 0, ref ti);
        NativeMethods.SendMessage(_tooltipHandle, NativeMethods.TtmDelToolW, 0, ref ti);
        _tooltipAdded = false;
        if (_tooltipText != IntPtr.Zero)
        {
            System.Runtime.InteropServices.Marshal.FreeHGlobal(_tooltipText);
            _tooltipText = IntPtr.Zero;
        }
    }

    private void OnUserPreferenceChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs eventArgs)
    {
        if (_disposed || _uiDispatcher.IsDisposed)
            return;

        try
        {
            _uiDispatcher.BeginInvoke(UpdateTheme);
        }
        catch (InvalidOperationException)
        {
        }

        // The same event is what a light/dark flip arrives as. The value is compared inside,
        // so the rest of the burst - any change of system settings raises this - costs one
        // registry read.
        WallpaperSync.Observe();
    }

    private void UpdateTheme()
    {
        UpdateTrayIcon();
        NotificationOverlay.InvalidateShellAppearance();
        Application.OpenForms.OfType<ControlPanelForm>().FirstOrDefault()?.NotifySystemThemeChanged();
    }

    private void UpdateTrayIcon()
    {
        // HUNTER has no separate icon: that is a performance mode as well.
        var icon = TrayIconFactory.Create(
            HardwareSettings.PerformanceModeActive || HardwareSettings.HunterModeActive,
            ApplicationUpdateWatcher.Available is not null);
        if (ReferenceEquals(icon, _trayIcon))
            return;

        _trayIcon = icon;
        _notifyIcon.Icon = icon;
    }

    private async void OnSystemPowerModeChanged(object sender, Microsoft.Win32.PowerModeChangedEventArgs eventArgs)
    {
        // async void: any icon registration or update error must not
        // reach the top level and crash the process.
        try
        {
            await OnSystemPowerModeChangedCoreAsync(eventArgs);
        }
        catch (Exception exception)
        {
            AppLog.Error("System power mode handling failed", exception);
        }
    }

    private async Task OnSystemPowerModeChangedCoreAsync(Microsoft.Win32.PowerModeChangedEventArgs eventArgs)
    {
        // The person does not associate going to sleep and unplugging the charger with the application:
        // a UAC window is unacceptable here, the mode is removed only through the background task.
        if (eventArgs.Mode == Microsoft.Win32.PowerModes.Suspend)
        {
            CancelActiveResumeRecovery();
            Interlocked.Exchange(ref _pendingAcPerformanceOnCharge, 0);
            Interlocked.Exchange(ref _pendingManualPerformanceOnWake, 0);
            // CS-04: reset resume debounce across distinct suspend cycles so quick wake/sleep/wake still restores.
            Interlocked.Exchange(ref _lastResumeRestore, -ResumeDebounceMilliseconds);
            _powerAlerts.CancelPendingChargerCheck();
            await DisablePerformanceModeAsync(Elevation.Never, suspending: true);
            return;
        }

        if (eventArgs.Mode == Microsoft.Win32.PowerModes.StatusChange)
        {
            var currentPowerLine = SystemInformation.PowerStatus.PowerLineStatus;
            var previousPowerLine = (PowerLineStatus)Interlocked.Exchange(
                ref _lastPowerLineStatus, (int)currentPowerLine);

            var wake = Volatile.Read(ref _resumeGeneration);
            var exitAttempted = HardwareSettings.PerformanceModeActive && !PerformanceModePolicy.CanEnable(out _);
            if (exitAttempted)
            {
                await DisablePerformanceModeAsync(Elevation.Never);
                if (_disposed || wake != Volatile.Read(ref _resumeGeneration)
                    || currentPowerLine != SystemInformation.PowerStatus.PowerLineStatus)
                    return;
            }

            // Unplugging and plugging in the charger is the only reason to change
            // the rate: battery-percentage StatusChange events must not override a manual rate.
            if (currentPowerLine != previousPowerLine)
                _ = _refreshRate.ApplyAsync("power");
            _ = _batteryProtection.CheckOneTimeFullChargeRestoreAsync(
                "power", NotifyOneTimeFullChargeRestored, NotifyOneTimeFullChargeRestoreFailed);
            if (previousPowerLine == PowerLineStatus.Online && currentPowerLine == PowerLineStatus.Offline)
                _keepAwake.OnPowerStatusChanged();
            if (currentPowerLine != previousPowerLine
                || WindowsPowerModeService.ShouldRetryAcPerformanceOnStatusChange(
                    Interlocked.CompareExchange(ref _pendingAcPerformanceOnCharge, 0, 0) == 1,
                    HardwareSettings.WindowsPowerModeAutoSwitch,
                    HardwareSettings.WindowsPowerModeOnAc,
                    previousPowerLine,
                    currentPowerLine,
                    PerformanceModePolicy.CanEnable(out _)))
            {
                await ApplyAutoWindowsPowerModeAsync("power", previousPowerLine, exitAttempted);
            }
            if (Interlocked.CompareExchange(ref _pendingManualPerformanceOnWake, 0, 0) == 1)
            {
                if (currentPowerLine == PowerLineStatus.Offline || HardwareSettings.WindowsPowerModeAutoSwitch)
                {
                    Interlocked.Exchange(ref _pendingManualPerformanceOnWake, 0);
                }
                else if (PerformanceModePolicy.CanEnable(out _))
                {
                    Interlocked.Exchange(ref _pendingManualPerformanceOnWake, 0);
                    await RestoreManualPerformanceModeAsync("power");
                }
            }
            _powerAlerts.Observe();
            if (currentPowerLine == PowerLineStatus.Offline)
                _powerAlerts.ResetChargerState();
            else if (PowerAlertService.ShouldCheckChargerOnPowerChange(previousPowerLine, currentPowerLine))
                _powerAlerts.SchedulePlugInChargerCheck(() => _disposed);
            return;
        }

        if (eventArgs.Mode == Microsoft.Win32.PowerModes.Resume)
        {
            Interlocked.Exchange(ref _pendingAcPerformanceOnCharge, 0);
            Interlocked.Exchange(ref _pendingManualPerformanceOnWake, 0);
            var resumePowerLine = SystemInformation.PowerStatus.PowerLineStatus;
            var previousPowerLine = (PowerLineStatus)Interlocked.Exchange(
                ref _lastPowerLineStatus, (int)resumePowerLine);
            if (previousPowerLine == PowerLineStatus.Online && resumePowerLine == PowerLineStatus.Offline)
                _keepAwake.OnPowerStatusChanged();
            Interlocked.Exchange(ref _pendingPollTransitionActive, -1);
            HardwareSettings.PerformanceModeActive = false;
            _ = WindowsPowerModeService.SyncForPerformanceMode(false, "resume");
            RefreshPerformanceUiOnUiThread(clearPendingAutoAc: false);
            // The same restore work as on display-on, and with the same
            // debounce. It runs on the UI thread: some steps touch
            // devices and the icon, and the power event arrives from another thread.
            PostRestoreAfterResume();
        }
    }

    private void RefreshPerformanceUi(bool clearPendingAutoAc = true)
    {
        if (_disposed)
            return;

        if (clearPendingAutoAc)
            Interlocked.Exchange(ref _pendingAcPerformanceOnCharge, 0);
        UpdateTrayIcon();
        Application.OpenForms.OfType<ControlPanelForm>().FirstOrDefault()?.RefreshCurrentAndOverview();
    }

    private void RefreshPerformanceUiOnUiThread(bool clearPendingAutoAc)
        => PostOnUiThread(() => RefreshPerformanceUi(clearPendingAutoAc));

    private void ApplyWindowsPowerOverlayOnly(WindowsPowerMode target, string trigger)
    {
        if (WindowsPowerModeService.TrySetOverlayIfBalanced(target, trigger))
            RefreshPerformanceUiOnUiThread(clearPendingAutoAc: false);
    }

    private async Task ApplyAutoWindowsPowerModeAsync(
        string trigger,
        PowerLineStatus? previousPowerLine = null,
        bool overlayOnly = false)
    {
        var wake = Volatile.Read(ref _resumeGeneration);
        if (_disposed || !HardwareSettings.WindowsPowerModeAutoSwitch || !WindowsPowerModeController.IsOverlaySupported)
            return;

        await _autoPowerModeLock.WaitAsync();
        try
        {
            if (_disposed || wake != Volatile.Read(ref _resumeGeneration)
                || !HardwareSettings.WindowsPowerModeAutoSwitch || !WindowsPowerModeController.IsBalancedSchemeActive())
                return;

            var currentPowerLine = SystemInformation.PowerStatus.PowerLineStatus;
            if (currentPowerLine is not (PowerLineStatus.Online or PowerLineStatus.Offline))
                return;

            var desiredMode = WindowsPowerModeService.ResolveTargetForPowerLine(
                HardwareSettings.WindowsPowerModeAutoSwitch,
                currentPowerLine,
                HardwareSettings.WindowsPowerModeOnBattery,
                HardwareSettings.WindowsPowerModeOnAc);
            if (desiredMode is not { } target)
                return;

            var startAutoGeneration = HardwareSettings.AutoPowerModeGeneration;

            if (previousPowerLine is { } prev && prev == currentPowerLine)
            {
                var pending = Interlocked.CompareExchange(ref _pendingAcPerformanceOnCharge, 0, 0) == 1;
                if (!WindowsPowerModeService.ShouldRetryAcPerformanceOnStatusChange(
                        pending,
                        HardwareSettings.WindowsPowerModeAutoSwitch,
                        HardwareSettings.WindowsPowerModeOnAc,
                        prev,
                        currentPowerLine,
                        PerformanceModePolicy.CanEnable(out _)))
                {
                    return;
                }
            }

            if (target == WindowsPowerMode.BestPerformance)
            {
                await PerformanceModePolicy.ExecuteAutoBestPerformanceAsync(
                    () => HardwareSettings.HunterModeActive,
                    () => PerformanceModePolicy.CanEnable(out _),
                    () => SystemInformation.PowerStatus.PowerLineStatus,
                    () => HardwareSettings.PerformanceModeActive,
                    WindowsPowerModeController.GetCurrentMode,
                    pending => Interlocked.Exchange(ref _pendingAcPerformanceOnCharge, pending ? 1 : 0),
                    mode => ApplyWindowsPowerOverlayOnly(mode, trigger),
                    () =>
                    {
                        _ = WindowsPowerModeService.SyncForPerformanceMode(true, trigger);
                        RefreshPerformanceUiOnUiThread(clearPendingAutoAc: false);
                    },
                    overlayOnly,
                    () => PreparePerformanceAsync(PerformanceProbeIntent.AutomaticEnable, retry: true),
                    () => !_disposed
                        && wake == Volatile.Read(ref _resumeGeneration)
                        && currentPowerLine == SystemInformation.PowerStatus.PowerLineStatus
                        && startAutoGeneration == HardwareSettings.AutoPowerModeGeneration
                        && WindowsPowerModeController.IsBalancedSchemeActive(),
                    async () =>
                    {
                        var preference = HardwareSettings.PerformancePreferenceGeneration;
                        WindowsPowerModeService.RememberCurrentBeforePerformance();
                        if (!await PerformanceModePolicy.TryAutomaticBiosChangeAsync(
                                () => PrivilegedHardware.TryRunPowerUnlockTaskAsync(true, Elevation.AutomaticPower)))
                        {
                            if (!_disposed && wake == Volatile.Read(ref _resumeGeneration)
                                && startAutoGeneration == HardwareSettings.AutoPowerModeGeneration
                                && !HardwareSettings.PerformanceModeActive)
                                HardwareSettings.WindowsPowerModeBeforePerformance = null;
                            return false;
                        }

                        if (_disposed || wake != Volatile.Read(ref _resumeGeneration))
                        {
                            await ReconcileLatePerformanceEnableAsync(trigger, preference);
                            return true;
                        }
                        if (preference != HardwareSettings.PerformancePreferenceGeneration)
                        {
                            RequestSilentModeRefresh();
                            return true;
                        }

                        // BP-03: re-check auto-switch state and AC target after awaiting elevation.
                        // Ignore unrelated OnBattery rule edits that leave the AC target unchanged.
                        var latestTarget = WindowsPowerModeService.ResolveTargetForPowerLine(
                            HardwareSettings.WindowsPowerModeAutoSwitch,
                            SystemInformation.PowerStatus.PowerLineStatus,
                            HardwareSettings.WindowsPowerModeOnBattery,
                            HardwareSettings.WindowsPowerModeOnAc);
                        if (SystemInformation.PowerStatus.PowerLineStatus != PowerLineStatus.Online
                            || !PerformanceModePolicy.CanEnable(out _)
                            || HardwareSettings.HunterModeActive
                            || !HardwareSettings.WindowsPowerModeAutoSwitch
                            || latestTarget != target)
                        {
                            if (!_disposed)
                            {
                                Interlocked.Exchange(ref _pendingPollTransitionActive, -1);
                                await PerformanceApplyService.RollbackInvalidEnableAsync(
                                    trigger, RequestSilentModeRefresh, preference);
                                RefreshPerformanceUiOnUiThread(clearPendingAutoAc: false);
                            }
                            return true;
                        }

                        Interlocked.Exchange(ref _pendingPollTransitionActive, -1);
                        HardwareSettings.PerformanceModeActive = true;
                        _ = WindowsPowerModeService.SyncForPerformanceMode(true, trigger);
                        RefreshPerformanceUiOnUiThread(clearPendingAutoAc: false);
                        return true;
                    });
                return;
            }

            if (overlayOnly)
            {
                ApplyWindowsPowerOverlayOnly(target, trigger);
                return;
            }

            Interlocked.Exchange(ref _pendingAcPerformanceOnCharge, 0);
            var disabledBios = false;
            if (HardwareSettings.PerformanceModeActive && !HardwareSettings.HunterModeActive)
            {
                var readiness = await PreparePerformanceAsync(PerformanceProbeIntent.AutomaticExit, retry: true);
                if (readiness == PerformanceReadiness.Superseded || _disposed
                    || wake != Volatile.Read(ref _resumeGeneration)
                    || startAutoGeneration != HardwareSettings.AutoPowerModeGeneration
                    || currentPowerLine != SystemInformation.PowerStatus.PowerLineStatus
                    || !WindowsPowerModeController.IsBalancedSchemeActive())
                    return;
                if (readiness == PerformanceReadiness.Ready && HardwareSettings.PerformanceModeActive
                    && await PerformanceModePolicy.TryAutomaticBiosChangeAsync(
                        () => PrivilegedHardware.TryRunPowerUnlockTaskAsync(false, Elevation.AutomaticPower)))
                {
                    if (_disposed || wake != Volatile.Read(ref _resumeGeneration))
                        return;
                    HardwareSettings.PerformanceModeActive = false;
                    disabledBios = true;
                }
                if (_disposed || wake != Volatile.Read(ref _resumeGeneration))
                    return;
            }

            var latestDisableTarget = WindowsPowerModeService.ResolveTargetForPowerLine(
                HardwareSettings.WindowsPowerModeAutoSwitch,
                SystemInformation.PowerStatus.PowerLineStatus,
                HardwareSettings.WindowsPowerModeOnBattery,
                HardwareSettings.WindowsPowerModeOnAc);
            if (currentPowerLine != SystemInformation.PowerStatus.PowerLineStatus
                || !WindowsPowerModeService.ShouldCommitAutoSwitch(
                    startAutoGeneration,
                    HardwareSettings.AutoPowerModeGeneration,
                    HardwareSettings.WindowsPowerModeAutoSwitch,
                    target,
                    latestDisableTarget))
            {
                if (disabledBios)
                {
                    _ = WindowsPowerModeService.SyncForPerformanceMode(false, trigger);
                    RefreshPerformanceUiOnUiThread(clearPendingAutoAc: false);
                }
                return;
            }

            if (WindowsPowerModeService.TrySetOverlayIfBalanced(target, trigger))
            {
                HardwareSettings.WindowsPowerModeBeforePerformance = null;
                RefreshPerformanceUiOnUiThread(clearPendingAutoAc: false);
            }
            else if (!WindowsPowerModeController.IsBalancedSchemeActive())
            {
                HardwareSettings.WindowsPowerModeBeforePerformance = null;
            }
        }
        catch (Exception exception)
        {
            AppLog.Error($"Automatic power mode sync failed ({trigger})", exception);
        }
        finally
        {
            _autoPowerModeLock.Release();
        }
    }

    private void PostOnUiThread(Action action)
    {
        if (_disposed || _uiDispatcher.IsDisposed)
            return;
        try
        {
            _uiDispatcher.BeginInvoke(() =>
            {
                if (!_disposed)
                    action();
            });
        }
        catch (InvalidOperationException)
        {
        }
    }

    private void RunOnUiThread(Action action)
    {
        if (_disposed || _uiDispatcher.IsDisposed)
            return;
        try
        {
            if (!_uiDispatcher.InvokeRequired)
            {
                action();
                return;
            }
            _uiDispatcher.BeginInvoke(() =>
            {
                if (!_disposed)
                    action();
            });
        }
        catch (InvalidOperationException)
        {
        }
    }

    private void ToggleKeepAwake()
    {
        var active = _keepAwake.Toggle();
        ShowNotification(
            active
                ? L.T("Режим «Не усыплять» включён", "Keep awake is on", "保持亮屏已开启")
                : L.T("Режим «Не усыплять» выключен", "Keep awake is off", "保持亮屏已关闭"),
            active ? PanelIcon.Awake : PanelIcon.AwakeOff);
    }

    private void OnWinKeyLockStateChanged()
    {
        if (_disposed)
            return;

        Application.OpenForms.OfType<ControlPanelForm>().FirstOrDefault()?.RefreshCurrentAndOverview();
    }

    private void NotifyOneTimeFullChargeRestored(BatteryProtectionMode mode)
    {
        Interlocked.Exchange(ref _oneTimeRestoreFailureNotified, 0);
        var name = mode switch
        {
            BatteryProtectionMode.Home => L.T("Дом", "Home", "居家"),
            BatteryProtectionMode.Office => L.T("Офис", "Office", "办公"),
            BatteryProtectionMode.Travel => L.T("Путешествия", "Travel", "出行"),
            _ => mode.ToString()
        };
        ShowNotification(
            string.Format(
                L.T("Ограничение заряда возвращено: {0}",
                    "Charge limit restored to {0}",
                    "充电上限已恢复为{0}"),
                name),
            PanelIcon.Battery);
        if (_disposed || _uiDispatcher.IsDisposed)
            return;
        try
        {
            _uiDispatcher.BeginInvoke(() =>
            {
                if (_disposed)
                    return;
                Application.OpenForms.OfType<ControlPanelForm>().FirstOrDefault()?.RefreshCurrentAndOverview();
            });
        }
        catch (InvalidOperationException)
        {
        }
    }

    private void NotifyOneTimeFullChargeRestoreFailed(BatteryProtectionMode mode)
    {
        if (Interlocked.Exchange(ref _oneTimeRestoreFailureNotified, 1) != 0)
            return;

        ShowNotification(
            L.T("Не удалось вернуть ограничение заряда. Повторим при отключении питания или перезагрузке.",
                "Could not restore the charge limit yet. Will retry on the next unplug or reboot.",
                "暂未能恢复充电上限，将在下次拔掉电源或重启时重试。"),
            PanelIcon.Battery);
    }

    private void PostRestoreAfterResume()
    {
        try
        {
            _uiDispatcher.BeginInvoke(RestoreAfterResume);
        }
        catch (InvalidOperationException)
        {
            // The application is already closing.
        }
    }

    /// <summary>
    /// Called from async void handlers, so it does not let errors out:
    /// an exception from there would terminate the process.
    /// </summary>
    private async Task ReconcileLatePerformanceEnableAsync(string trigger, int preference)
    {
        // Suspend can precede the write completion and miss the active flag entirely.
        if (HardwareSettings.HunterModeActive || preference != HardwareSettings.PerformancePreferenceGeneration)
        {
            if (!_disposed)
                RequestSilentModeRefresh();
            return;
        }
        await PerformanceApplyService.RollbackInvalidEnableAsync(trigger, () =>
        {
            if (!_disposed)
                RequestSilentModeRefresh();
        }, preference);
        if (!_disposed)
            RefreshPerformanceUiOnUiThread(clearPendingAutoAc: false);
    }

    private async Task DisablePerformanceModeAsync(Elevation elevation, bool suspending = false)
    {
        var preference = HardwareSettings.PerformancePreferenceGeneration;
        var wake = Volatile.Read(ref _resumeGeneration);
        if (!HardwareSettings.PerformanceModeActive || HardwareSettings.HunterModeActive)
            return;

        try
        {
            if (await PreparePerformanceAsync(PerformanceProbeIntent.AutomaticExit, retry: !suspending) != PerformanceReadiness.Ready
                || preference != HardwareSettings.PerformancePreferenceGeneration
                || !HardwareSettings.PerformanceModeActive || (!suspending && PerformanceModePolicy.CanEnable(out _)))
                return;
            if (!await PrivilegedHardware.TryRunPowerUnlockTaskAsync(false, elevation))
                return;
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not leave performance mode", exception);
            return;
        }
        if (_disposed || wake != Volatile.Read(ref _resumeGeneration))
            return;
        if (preference != HardwareSettings.PerformancePreferenceGeneration)
        {
            RequestSilentModeRefresh();
            return;
        }
        Interlocked.Exchange(ref _pendingPollTransitionActive, -1);
        HardwareSettings.PerformanceModeActive = false;
        // CS-02 / CCL-02 (Decision 0.2 = §63): app-initiated exit from performance mode always
        // restores the Windows power mode overlay even when "handle hardware shortcuts" is off.
        _ = WindowsPowerModeService.SyncForPerformanceMode(false, "policy");
        RefreshPerformanceUiOnUiThread(clearPendingAutoAc: false);
    }

    private sealed class MessageWindow : NativeWindow
    {
        private const int WmMenuSelect = 0x011F;
        private readonly Action<string?> _onTooltip;
        private readonly Action _onDisplayResume;
        private readonly Action<string, bool> _onDeviceChange;

        internal MessageWindow(Action<string?> onTooltip,
            Action onDisplayResume, Action<string, bool> onDeviceChange)
        {
            _onTooltip = onTooltip;
            _onDisplayResume = onDisplayResume;
            _onDeviceChange = onDeviceChange;
            CreateHandle(new CreateParams());
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == NativeMethods.WmPowerBroadcast
                && message.WParam.ToInt32() == NativeMethods.PbtPowerSettingChange
                && message.LParam != IntPtr.Zero)
            {
                var setting = System.Runtime.InteropServices.Marshal
                    .PtrToStructure<NativeMethods.PowerBroadcastSetting>(message.LParam);
                if (setting.PowerSetting == NativeMethods.GuidConsoleDisplayState && setting.Data == 1)
                    _onDisplayResume();
                base.WndProc(ref message);
                return;
            }
            if (message.Msg == NativeMethods.WmDeviceChange && message.LParam != IntPtr.Zero)
            {
                var eventType = (int)message.WParam.ToInt64();
                if (eventType is NativeMethods.DbtDeviceArrival or NativeMethods.DbtDeviceRemoveComplete
                    && System.Runtime.InteropServices.Marshal.ReadInt32(message.LParam, 4)
                        == NativeMethods.DbtDevTypDeviceInterface)
                {
                    var devicePath = System.Runtime.InteropServices.Marshal.PtrToStringUni(
                        message.LParam + NativeMethods.DevBroadcastNameOffset);
                    if (!string.IsNullOrEmpty(devicePath))
                        _onDeviceChange(devicePath, eventType == NativeMethods.DbtDeviceArrival);
                }
                base.WndProc(ref message);
                return;
            }
            if (message.Msg == WmMenuSelect)
            {
                var commandId = (int)(message.WParam.ToInt64() & 0xFFFF);
                var flags = (uint)((message.WParam.ToInt64() >> 16) & 0xFFFF);
                var menuHandle = message.LParam;
                if (menuHandle == IntPtr.Zero || commandId == 0xFFFF)
                    _onTooltip(null);
                else if ((flags & NativeMethods.MfPopup) != 0)
                    _onTooltip(NativePopupMenu.GetSubMenuTooltip(menuHandle, commandId));
                else
                    _onTooltip(NativePopupMenu.GetTooltip(commandId));
            }
            // The tray menu is owner-drawn, so the system asks this window for the size of
            // every item and hands it a device context to paint into. Both messages arrive
            // while TrackPopupMenuEx runs its own loop, on this thread.
            if (NativePopupMenu.TryHandleOwnerDrawMessage(ref message))
                return;

            base.WndProc(ref message);
        }
    }

}
