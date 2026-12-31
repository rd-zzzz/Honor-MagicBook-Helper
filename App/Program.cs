using System.Diagnostics;

namespace HonorMagicBookHelper;

internal static class Program
{
    internal const string ActivateEventName = "HonorMagicBookHelper.ActivatePanel";
    internal sealed record PowerUnlockOperations(Action<bool> Apply, Action<bool> SaveManualMode, Action Register);

    private static readonly PowerUnlockOperations DefaultPowerUnlockOperations = new(
        enabled => new PowerUnlockController().SetEnabled(enabled),
        SaveManualPowerUnlock,
        PrivilegedHardware.EnsureRegistered);

    /// <summary>
    /// Applies a single hardware setting. Returns false if the argument
    /// value was not parsed; throws an exception when the hardware refuses.
    /// </summary>
    private delegate bool HardwareAction(string? value);

    /// <summary>
    /// Without arguments the application runs as a tray icon. With arguments it is a
    /// service-mode launch of a single command:
    ///
    /// - --set-*   launch elevated through UAC: applies the setting,
    ///             registers the background task and shows the error to the user;
    /// - --apply-* the same set of settings from the background task, silently;
    /// - --export-drivers &lt;archive&gt; and --import-drivers &lt;source&gt;  transfer of
    ///             drivers with elevation: the parent process reads the outcome from a file;
    /// - --run-pending-hardware-command  entry point of the background task itself;
    /// - --restart-after &lt;pid&gt;  launch after a self-update: we wait for the previous build to exit.
    /// </summary>
    [STAThread]
    private static int Main(string[] args)
    {
        // Per monitor v2. The panel, the driver window and the notification card are placed on
        // the screen under the pointer, and a system-aware process is drawn by the shell as a
        // stretched bitmap of the monitor it opened on, which is soft on any screen with a
        // different scale. It has to be set before the first window exists. The tray sets the
        // same mode again through ApplicationConfiguration.Initialize; this call is what
        // covers the one-shot launches, whose only windows are message boxes.
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);

        // Where a crash is written down. The default behaviour of an interface thread
        // exception is a stock English dialog with Continue and Quit that records nothing,
        // and on a background thread there is no dialog at all: the process disappears and
        // the report from the person is "the icon is gone". The context adds its own handler
        // for the interface thread in RunTray, where the tray icon exists.
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        if (args.Length == 0)
            return RunTray();

        return RunCommand(args);
    }

    internal static int RunCommand(string[] args, PowerUnlockOperations? powerUnlock = null)
    {
        var power = powerUnlock ?? DefaultPowerUnlockOperations;
        var value = args.Length > 1 ? args[1] : null;
        return args[0] switch
        {
            "--set-battery-mode" => Interactive(AlsoRegister(SetBatteryMode), value),
            "--set-battery-thresholds" => Interactive(AlsoRegister(SetBatteryThresholds), value),
            "--set-power-unlock" => Interactive(AlsoRegister(
                setting => ApplyPowerUnlock(setting, power, saveManualMode: true), power.Register), value),
            // Automatic switches and validated UI applies persist preferences in the caller.
            PrivilegedHardware.PowerUnlockElevationArgument => Interactive(AlsoRegister(
                setting => ApplyPowerUnlock(setting, power), power.Register), value, reportPerformanceRejection: true),
            "--set-keyboard-backlight" => Interactive(AlsoRegister(SetKeyboardBacklight), value),
            "--set-keyboard-backlight-timeout" => Interactive(AlsoRegister(SetKeyboardBacklightTimeout), value),
            "--set-fn-lock" => Interactive(AlsoRegister(SetFnLock), value),
            "--set-lid-open-power-on" => Interactive(AlsoRegister(SetLidOpenPowerOn), value),
            "--set-camera-off" => Interactive(AlsoRegister(SetCameraOff), value),
            "--set-touchscreen-off" => Interactive(AlsoRegister(SetTouchscreenOff), value),
            "--set-honor-services" => Interactive(AlsoRegister(SetHonorServices), value),
            "--set-honor-security-sdk" => Interactive(AlsoRegister(SetHonorSecuritySdk), value),
            "--set-audio-profile" => Interactive(AlsoRegister(SetAudioProfile), value),
            "--set-microphone-scene" => Interactive(AlsoRegister(SetMicrophoneScene), value),
            BiosColorCalibration.RestoreInteractiveArgument => Interactive(AlsoRegister(RestoreBiosColorProfile), value),
            "--read-sensors" => Interactive(AlsoRegister(ReadSensors), value),

            "--apply-battery-mode" => Silent(ApplyBatteryMode, value),
            "--apply-battery-thresholds" => Silent(ApplyBatteryThresholds, value),
            // The UAC fallback of the battery report: the privileged task is not installed
            // or did not answer, so this instance was raised elevated and writes it itself.
            // It registers the task on the way out, like every other --set-* command, so the
            // next export does not need the prompt again.
            "--write-battery-report" => Interactive(AlsoRegister(WriteBatteryReport), value),
            // The UAC fallback of the DPS repair: the privileged task is not installed or
            // did not answer, so this elevated instance changes the service itself. The
            // card has already asked the person before the command was sent.
            "--enable-diagnostic-policy" => Interactive(AlsoRegister(EnableDiagnosticPolicy), value),
            PrivilegedHardware.PowerUnlockTaskArgument => Silent(setting => ApplyPowerUnlock(setting, power), value),
            PrivilegedHardware.ScheduledBacklightElevation => Interactive(AlsoRegister(ApplyKeyboardBacklight), value),
            "--apply-keyboard-backlight" => Silent(ApplyKeyboardBacklight, value),
            "--apply-keyboard-backlight-timeout" => Silent(ApplyKeyboardBacklightTimeout, value),
            "--apply-fn-lock" => Silent(ApplyFnLock, value),
            "--apply-lid-open-power-on" => Silent(SetLidOpenPowerOn, value),
            "--apply-honor-services" => Silent(SetHonorServices, value),
            "--apply-camera-off" => Silent(SetCameraOff, value),
            "--apply-touchscreen-off" => Silent(SetTouchscreenOff, value),
            "--apply-honor-security-sdk" => Silent(SetHonorSecuritySdk, value),
            // The Nahimic settings live under HKLM: the tray reads them by itself, but writing
            // one needs administrator rights, so the speaker presets go through the task.
            "--apply-audio-profile" => Silent(SetAudioProfile, value),
            "--apply-microphone-scene" => Silent(SetMicrophoneScene, value),
            BiosColorCalibration.RestoreArgument => Silent(RestoreBiosColorProfile, value),

            // It arrives both with a value (through the background task) and without one,
            // when the task is not installed yet and the application is raised through UAC.
            // The user did not initiate this run, so we do not show an error window.
            "--grant-brightness-access" => Logged(AlsoRegister(GrantBrightnessAccess), value,
                "Could not grant Honor ACPI brightness access"),

            // Also arrives without human involvement - on the first press of F8.
            "--grant-camera-access" => Logged(AlsoRegister(GrantCameraAccess), value,
                "Could not grant camera switch access"),

            // Child process of the drivers window: it works silently and passes
            // the result in a file, so it does not need the MessageBox wrappers.
            "--export-drivers" => DriverTransferService.Export(value, args.Length > 2 ? args[2] : null),
            "--import-drivers" => DriverTransferService.Import(value, args.Length > 2 ? args[2] : null),

            "--install-privileged-tasks" => Interactive(InstallPrivilegedTasks, value),
            "--uninstall-privileged-tasks" => Interactive(UninstallPrivilegedTasks, value),
            // The one elevated step of the uninstall cleanup. It is silent by design: the
            // settings card reads the exit code and reports the outcome in place, and an
            // error window here would be a second place saying the same thing.
            "--remove-privileged-task" => RemovePrivilegedTaskExitCode(),
            "--run-pending-hardware-command" => PrivilegedHardware.RunPendingCommand(),
            "--restart-after" => RunTrayAfter(value),

            // An unknown switch used to raise a full-fledged tray instance, and with
            // the application already running it returned 0, that is an invented success.
            _ => UnknownArgument(args[0])
        };
    }

    /// <summary>
    /// Set by the tray context while its icon exists. A terminating exception can arrive on
    /// any thread, and the process is gone as soon as the handler returns: the context posts
    /// the message to the thread that owns the icon and waits for it, so the call is
    /// synchronous even though it reaches another thread.
    /// </summary>
    internal static Action<string>? ReportFailure { get; set; }

    // The interface keeps running after a failed message; a card for every repetition would
    // fill the screen when the exception comes from a paint handler.
    private const int FailureReportIntervalMilliseconds = 30_000;
    private static readonly object FailureReportLock = new();
    private static long _lastFailureReport = -FailureReportIntervalMilliseconds;

    private static int UnknownArgument(string argument)
    {
        AppLog.Error($"Unknown command line argument: {argument}");
        return 2;
    }

    /// <summary>
    /// Launch of the updated build: the previous process still holds the single
    /// instance mutex, so we first wait for it to exit.
    /// </summary>
    private static int RunTrayAfter(string? processIdText)
    {
        if (int.TryParse(processIdText, out var processId))
        {
            try
            {
                using var previous = Process.GetProcessById(processId);
                if (!previous.WaitForExit(TimeSpan.FromSeconds(30)))
                {
                    // The previous instance holds the mutex: the new one would exit silently right now,
                    // so the return code must differ from success.
                    AppLog.Error($"Previous instance {processId} did not exit before restart");
                    return 1;
                }
            }
            catch (ArgumentException)
            {
                // The previous process has already exited.
            }
        }

        return RunTray();
    }

    private static void SignalRunningInstance()
    {
        for (var attempt = 0; attempt < 30; attempt++)
        {
            if (EventWaitHandle.TryOpenExisting(ActivateEventName, out var activateEvent))
            {
                using (activateEvent)
                {
                    NativeMethods.AllowSetForegroundWindow(NativeMethods.AsfwAny);
                    activateEvent.Set();
                }
                return;
            }

            Thread.Sleep(50);
        }
    }

    private static int RunTray()
    {
        using var mutex = new Mutex(false, "HonorMagicBookHelper.SingleInstance", out var createdNew);
        if (!createdNew)
        {
            SignalRunningInstance();
            return 0;
        }

        // A slot left by the previous process that died between reserving it and
        // starting the task would block every later command: nothing else can clear
        // it, and the task itself is only started after a slot is taken. The mutex
        // above guarantees that no live tray instance can still own the value.
        PrivilegedHardware.ClearPendingCommand();

        Task.Run(ApplicationUpdateService.RemoveUpdateLeftovers);
        // Our handler replaces the stock dialog that says "Unhandled exception has occurred
        // in your application" and offers Continue or Quit. It must be installed before the
        // first window exists, and the mode has to be explicit: the automatic one decides
        // per exception and lets the process end.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += OnThreadException;
        ApplicationConfiguration.Initialize();
        Application.Run(new HelperApplicationContext());
        // The uninstall cleanup deletes the settings key and the local data here. Until the
        // message loop ends there is always something that would put them back: any access
        // through HardwareSettings recreates the key, and the panel stores its bounds into
        // it while it closes.
        UninstallService.RemoveApplicationState();
        return 0;
    }

    /// <summary>
    /// An exception the interface thread could not handle. The window it came from may be
    /// half drawn, but the person keeps the tray icon, and the log now says what happened.
    /// </summary>
    private static void OnThreadException(object sender, ThreadExceptionEventArgs eventArgs)
    {
        AppLog.Error("Unhandled exception on the interface thread", eventArgs.Exception);
        if (!TryClaimFailureReport())
            return;

        Report(L.T(
            "Сбой в интерфейсе. Приложение продолжает работать, подробности в журнале HonorMagicBookHelper.log.",
            "The interface failed. The application keeps running; the details are in HonorMagicBookHelper.log.",
            "界面出错，程序仍在运行，详情见日志 HonorMagicBookHelper.log。"));
    }

    /// <summary>
    /// An exception outside every try block. On the interface thread it is caught by
    /// <see cref="OnThreadException"/>; here it comes from a background thread, where the
    /// process ends as soon as this returns.
    /// </summary>
    private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs eventArgs)
    {
        if (eventArgs.ExceptionObject is Exception exception)
            AppLog.Error("Unhandled exception", exception);
        else
            AppLog.Error($"Unhandled exception: {eventArgs.ExceptionObject}");

        if (!eventArgs.IsTerminating)
            return;

        // No rate limit here: this is the last thing the process does, and one message is all
        // the person gets before the icon disappears.
        Report(L.T(
            "Приложение остановлено из-за ошибки. Подробности в журнале HonorMagicBookHelper.log.",
            "The application stopped because of an error. The details are in HonorMagicBookHelper.log.",
            "程序因错误退出，详情见日志 HonorMagicBookHelper.log。"));
    }

    /// <summary>
    /// A task nobody awaited; the runtime would otherwise end the process when it is
    /// collected, long after the read that failed.
    /// </summary>
    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs eventArgs)
    {
        AppLog.Error("Unobserved task exception", eventArgs.Exception);
        eventArgs.SetObserved();
    }

    private static void Report(string message)
    {
        try
        {
            ReportFailure?.Invoke(message);
        }
        catch (Exception exception)
        {
            // Reporting a failure must not become the failure.
            AppLog.Error("Could not report the failure", exception);
        }
    }

    private static bool TryClaimFailureReport()
    {
        lock (FailureReportLock)
        {
            var now = Environment.TickCount64;
            if (now - _lastFailureReport < FailureReportIntervalMilliseconds)
                return false;

            _lastFailureReport = now;
            return true;
        }
    }

    /// <summary>
    /// User-initiated launch: the error has to be reported, otherwise the UAC window
    /// would just flash and the person would not understand why the setting did not apply.
    /// </summary>
    private static int Interactive(HardwareAction action, string? value, bool reportPerformanceRejection = false)
    {
        try
        {
            return action(value) ? 0 : 2;
        }
        catch (PerformanceRejectedException exception) when (reportPerformanceRejection)
        {
            AppLog.Error("Elevated BIOS performance request rejected", exception);
            return PerformanceRejectedException.ExitCode;
        }
        catch (Exception exception)
        {
            MessageBox.Show(exception.Message, "Honor MagicBook Helper", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }

    /// <summary>Launch from the background task: there is no UI, the result is read from the return code.</summary>
    private static int Silent(HardwareAction action, string? value)
    {
        try
        {
            return action(value) ? 0 : 2;
        }
        catch (Exception exception)
        {
            // No window here, so the log is the only place the reason can appear at all. The
            // exit code alone says that something failed, never what.
            AppLog.Error("A hardware command launched without a window failed", exception);
            return 1;
        }
    }

    private static int Logged(HardwareAction action, string? value, string message)
    {
        try
        {
            return action(value) ? 0 : 2;
        }
        catch (Exception exception)
        {
            AppLog.Error(message, exception);
            return 1;
        }
    }

    /// <summary>
    /// Adds background task registration to the action: since the process has been
    /// raised with administrator rights, next time it can do without UAC.
    /// </summary>
    private static HardwareAction AlsoRegister(HardwareAction action, Action? register = null) => value =>
    {
        try
        {
            return action(value);
        }
        finally
        {
            // The process already has administrator rights, and this is the only moment
            // the background task can be installed without a second UAC prompt. The
            // command succeeding is not a precondition: a hardware refusal must not
            // cost every later attempt another prompt.
            try
            {
                (register ?? PrivilegedHardware.EnsureRegistered)();
            }
            catch (Exception exception)
            {
                // Registration is a side benefit of this run: an unelevated launch or a
                // read-only installation must not turn a working command into a failure.
                AppLog.Error("Could not register the privileged hardware task", exception);
            }
        }
    };

    private static bool SetBatteryMode(string? value)
    {
        if (!PrivilegedHardware.TryParseDefined<BatteryProtectionMode>(value, out var mode))
            return false;

        new BatteryProtectionController().SetMode(mode);
        // Keep persisted preferences aligned with direct CLI invocations so startup and
        // post-wake verification do not overwrite the chosen mode back to an older preset.
        BatteryProtectionService.ClearOneTimeFullCharge();
        HardwareSettings.BatteryProtection = mode;
        HardwareSettings.PreferredBatteryProtection = mode;
        return true;
    }

    private static bool ApplyBatteryMode(string? value)
    {
        if (!PrivilegedHardware.TryParseDefined<BatteryProtectionMode>(value, out var mode))
            return false;

        new BatteryProtectionController().SetMode(mode);
        return true;
    }

    private static bool SetBatteryThresholds(string? value)
    {
        if (!BatteryProtectionController.TryParseThresholds(value, out var start, out var end))
            return false;

        new BatteryProtectionController().SetThresholds(start, end);
        // Custom ranges have no matching preset: clear PreferredBatteryProtection so the
        // tray app does not revert the EC back to a previous preset on startup or resume.
        var matchedMode = BatteryProtectionController.FromThresholds(start, end);
        BatteryProtectionService.ClearOneTimeFullCharge();
        HardwareSettings.BatteryProtection = matchedMode;
        HardwareSettings.PreferredBatteryProtection = matchedMode;
        return true;
    }

    private static bool ApplyBatteryThresholds(string? value)
    {
        if (!BatteryProtectionController.TryParseThresholds(value, out var start, out var end))
            return false;

        new BatteryProtectionController().SetThresholds(start, end);
        return true;
    }

    /// <summary>The speaker preset: written under HKLM by the active audio backend, hence the elevation.</summary>
    private static bool SetAudioProfile(string? value)
    {
        if (!PrivilegedHardware.TryParseDefined<AudioProfile>(value, out var profile))
            return false;

        SpeakerEffectController.Write(profile);
        return true;
    }

    private static bool SetMicrophoneScene(string? value)
    {
        if (!Enum.TryParse<MicrophoneScene>(value, true, out var scene) || !Enum.IsDefined(scene))
            return false;

        if (!MicrophoneSceneController.Write(scene))
            throw new PrivilegedCommandException(L.T(
                "Драйвер не принял режим микрофона.",
                "The driver did not accept the microphone mode.",
                "驱动没有接受麦克风拾音模式。"));
        return true;
    }

    private static bool RestoreBiosColorProfile(string? _)
    {
        BiosColorCalibration.ReadAndRestoreNativeProfile();
        return true;
    }

    /// <summary>
    /// The battery report of the elevated instance: powercfg needs administrator rights, so
    /// the only reason this process was started is that the privileged task could not do it.
    /// </summary>
    private static bool WriteBatteryReport(string? path)
    {
        if (!string.IsNullOrWhiteSpace(path) && !BatteryReport.IsAllowedOutputPath(path))
            return false;

        BatteryReport.Write(BatteryReport.OutputPath);
        return true;
    }

    /// <summary>
    /// The DPS repair of the elevated instance: turning the service back on is the whole
    /// job, and the value carries nothing.
    /// </summary>
    private static bool EnableDiagnosticPolicy(string? _)
    {
        BatteryReport.EnableDiagnosticService();
        return true;
    }

    private static bool ApplyPowerUnlock(string? value, PowerUnlockOperations power, bool saveManualMode = false)
    {
        if (!bool.TryParse(value, out var enabled))
            return false;

        power.Apply(enabled);
        if (saveManualMode)
            power.SaveManualMode(enabled);
        return true;
    }

    private static void SaveManualPowerUnlock(bool enabled)
    {
        HardwareSettings.PerformanceModeActive = enabled;
        HardwareSettings.PreferredPerformanceMode = enabled;
    }

    private static bool SetKeyboardBacklight(string? value)
    {
        if (!PrivilegedHardware.TryParseDefined<KeyboardBacklightLevel>(value, out var level))
            return false;

        new KeyboardBacklightController().SetLevel(level);
        HardwareSettings.KeyboardBacklight = level;
        HardwareSettings.PreferredKeyboardBacklight = level;
        return true;
    }

    private static bool ApplyKeyboardBacklight(string? value)
    {
        if (!PrivilegedHardware.TryParseDefined<KeyboardBacklightLevel>(value, out var level))
            return false;

        new KeyboardBacklightController().SetLevel(level);
        return true;
    }

    private static bool SetKeyboardBacklightTimeout(string? value)
    {
        if (!ushort.TryParse(value, out var seconds))
            return false;

        new KeyboardBacklightController().SetTimeout(seconds);
        HardwareSettings.KeyboardBacklightTimeout = KeyboardBacklightController.ClampTimeout(seconds);
        return true;
    }

    private static bool ApplyKeyboardBacklightTimeout(string? value)
    {
        if (!ushort.TryParse(value, out var seconds))
            return false;

        new KeyboardBacklightController().SetTimeout(seconds);
        return true;
    }

    private static bool SetFnLock(string? value)
    {
        if (!Enum.TryParse<FnLockMode>(value, true, out var mode) || !Enum.IsDefined(mode))
            return false;

        new FnLockController().SetMode(mode);
        HardwareSettings.FnLock = mode;
        HardwareSettings.PreferredFnLock = mode;
        return true;
    }

    private static bool ApplyFnLock(string? value)
    {
        if (!Enum.TryParse<FnLockMode>(value, true, out var mode) || !Enum.IsDefined(mode))
            return false;

        new FnLockController().SetMode(mode);
        return true;
    }

    private static bool SetLidOpenPowerOn(string? value)
    {
        if (!bool.TryParse(value, out var enabled))
            return false;

        new LidOpenPowerOnController().SetEnabled(enabled);
        return true;
    }

    private static bool SetCameraOff(string? value)
    {
        if (!bool.TryParse(value, out var off))
            return false;

        CameraMuteController.EnsureSupported(CameraMuteController.IsSupported());
        CameraMuteController.SetCameraOff(off);
        return true;
    }

    private static bool SetTouchscreenOff(string? value)
    {
        if (!bool.TryParse(value, out var off))
            return false;

        TouchscreenController.SetOff(off);
        return true;
    }

    private static bool SetHonorServices(string? value)
    {
        if (!bool.TryParse(value, out var enabled))
            return false;

        if (!HonorServicesController.SetEnabled(enabled))
            throw new PrivilegedCommandException(enabled
                ? L.T("Не удалось включить службы HONOR.", "Could not enable the HONOR services.", "无法启用荣耀服务。")
                : L.T("Не удалось отключить службы HONOR.", "Could not disable the HONOR services.", "无法禁用荣耀服务。"));
        return true;
    }

    private static bool SetHonorSecuritySdk(string? value)
    {
        if (!bool.TryParse(value, out var enabled))
            return false;

        if (!HonorServicesController.SetSecuritySdkEnabled(enabled))
            throw new PrivilegedCommandException(enabled
                ? L.T("Не удалось включить защиту QiAnXin.",
                    "Could not enable QiAnXin protection.",
                    "无法启用奇安信防护。")
                : L.T("Не удалось отключить защиту QiAnXin.",
                    "Could not disable QiAnXin protection.",
                    "无法禁用奇安信防护。"));
        return true;
    }

    private static bool ReadSensors(string? requestId)
    {
        if (string.IsNullOrEmpty(requestId))
            return false;

        HardwareSensorController.ReadAndStore(requestId);
        return true;
    }

    // Grants the current user the right to call the ACPI-WMI data block.
    private static bool GrantBrightnessAccess(string? _)
    {
        HonorAcpiDirect.GrantAccess();
        return true;
    }

    // Grants the current user the right to switch the camera.
    private static bool GrantCameraAccess(string? _)
    {
        CameraMuteController.GrantAccess();
        return true;
    }

    private static bool InstallPrivilegedTasks(string? _)
    {
        PrivilegedHardware.EnsureRegistered();
        return true;
    }

    private static bool UninstallPrivilegedTasks(string? _)
    {
        PrivilegedHardware.RemoveRegistered();
        return RevokePrivilegedGrantsBestEffort();
    }

    private static int RemovePrivilegedTaskExitCode()
    {
        try
        {
            if (PrivilegedHardware.IsCommandPending() || DriverTransferService.HasActiveTransfer())
            {
                AppLog.Info("Refusing elevated uninstall cleanup while work is still active");
                return UninstallService.BusyExitCode;
            }

            return RemovePrivilegedTask(null) ? 0 : 2;
        }
        catch (Exception exception)
        {
            AppLog.Error("A hardware command launched without a window failed", exception);
            return 1;
        }
    }

    private static bool RemovePrivilegedTask(string? _)
    {
        PrivilegedHardware.RemoveRegistered();
        // The installed directory may be protected (Program Files); removing legacy
        // update backups needs this elevated pass because the tray's later cleanup
        // cannot delete them as a standard user.
        ApplicationUpdateService.RemoveInstalledBackups();
        return RevokePrivilegedGrantsBestEffort();
    }

    private static bool RevokePrivilegedGrantsBestEffort()
    {
        var allSucceeded = true;

        try
        {
            HonorAcpiDirect.RevokeAccess();
        }
        catch (Exception exception)
        {
            allSucceeded = false;
            AppLog.Error("Could not revoke Honor ACPI direct access during cleanup", exception);
        }

        try
        {
            CameraMuteController.RevokeAccess();
        }
        catch (Exception exception)
        {
            allSucceeded = false;
            AppLog.Error("Could not revoke camera switch access during cleanup", exception);
        }

        try
        {
            if (!TouchscreenController.CleanupMachineState())
                allSucceeded = false;
        }
        catch (Exception exception)
        {
            allSucceeded = false;
            AppLog.Error("Could not clean up touchscreen state during cleanup", exception);
        }

        if (!DriverTransferService.CleanupProgramData())
            allSucceeded = false;

        return allSucceeded;
    }
}
