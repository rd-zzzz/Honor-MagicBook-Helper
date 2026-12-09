using System.Diagnostics;

namespace HonorMagicBookHelper;

internal static class Program
{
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
        if (args.Length == 0)
            return RunTray();

        var value = args.Length > 1 ? args[1] : null;
        return args[0] switch
        {
            "--set-battery-mode" => Interactive(AlsoRegister(SetBatteryMode), value),
            "--set-battery-thresholds" => Interactive(AlsoRegister(SetBatteryThresholds), value),
            "--set-power-unlock" => Interactive(AlsoRegister(SetPowerUnlock), value),
            "--set-keyboard-backlight" => Interactive(AlsoRegister(SetKeyboardBacklight), value),
            "--set-keyboard-backlight-timeout" => Interactive(AlsoRegister(SetKeyboardBacklightTimeout), value),
            "--set-camera-off" => Interactive(AlsoRegister(SetCameraOff), value),
            "--set-touchscreen-off" => Interactive(AlsoRegister(SetTouchscreenOff), value),
            "--set-honor-services" => Interactive(AlsoRegister(SetHonorServices), value),
            "--set-honor-security-sdk" => Interactive(AlsoRegister(SetHonorSecuritySdk), value),
            "--set-audio-profile" => Interactive(AlsoRegister(SetAudioProfile), value),
            "--read-sensors" => Interactive(AlsoRegister(ReadSensors), value),

            "--apply-battery-mode" => Silent(SetBatteryMode, value),
            "--apply-battery-thresholds" => Silent(SetBatteryThresholds, value),
            // The UAC fallback of the battery report: the privileged task is not installed
            // or did not answer, so this instance was raised elevated and writes it itself.
            // It registers the task on the way out, like every other --set-* command, so the
            // next export does not need the prompt again.
            "--write-battery-report" => Interactive(AlsoRegister(WriteBatteryReport), value),
            // The UAC fallback of the DPS repair: the privileged task is not installed or
            // did not answer, so this elevated instance changes the service itself. The
            // card has already asked the person before the command was sent.
            "--enable-diagnostic-policy" => Interactive(AlsoRegister(EnableDiagnosticPolicy), value),
            "--apply-power-unlock" => Silent(SetPowerUnlock, value),
            "--apply-keyboard-backlight" => Silent(SetKeyboardBacklight, value),
            "--apply-keyboard-backlight-timeout" => Silent(SetKeyboardBacklightTimeout, value),
            "--apply-honor-services" => Silent(SetHonorServices, value),
            "--apply-camera-off" => Silent(SetCameraOff, value),
            "--apply-honor-security-sdk" => Silent(SetHonorSecuritySdk, value),
            // The Nahimic settings live under HKLM: the tray reads them by itself, but writing
            // one needs administrator rights, so the speaker presets go through the task.
            "--apply-audio-profile" => Silent(SetAudioProfile, value),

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
            "--export-drivers" => DriverTransferService.Export(value),
            "--import-drivers" => DriverTransferService.Import(value),

            "--install-privileged-tasks" => Interactive(InstallPrivilegedTasks, value),
            "--uninstall-privileged-tasks" => Interactive(UninstallPrivilegedTasks, value),
            "--run-pending-hardware-command" => PrivilegedHardware.RunPendingCommand(),
            "--restart-after" => RunTrayAfter(value),

            // An unknown switch used to raise a full-fledged tray instance, and with
            // the application already running it returned 0, that is an invented success.
            _ => UnknownArgument(args[0])
        };
    }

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

    private static int RunTray()
    {
        using var mutex = new Mutex(false, "HonorMagicBookHelper.SingleInstance", out var createdNew);
        if (!createdNew)
            return 0;

        // A slot left by the previous process that died between reserving it and
        // starting the task would block every later command: nothing else can clear
        // it, and the task itself is only started after a slot is taken. The mutex
        // above guarantees that no live tray instance can still own the value.
        PrivilegedHardware.ClearPendingCommand();

        Task.Run(ApplicationUpdateService.RemoveUpdateLeftovers);
        ApplicationConfiguration.Initialize();
        Application.Run(new HelperApplicationContext());
        return 0;
    }

    /// <summary>
    /// User-initiated launch: the error has to be reported, otherwise the UAC window
    /// would just flash and the person would not understand why the setting did not apply.
    /// </summary>
    private static int Interactive(HardwareAction action, string? value)
    {
        try
        {
            return action(value) ? 0 : 2;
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
        catch
        {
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
    private static HardwareAction AlsoRegister(HardwareAction action) => value =>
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
                PrivilegedHardware.EnsureRegistered();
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
        if (!Enum.TryParse<BatteryProtectionMode>(value, true, out var mode))
            return false;

        new BatteryProtectionController().SetMode(mode);
        return true;
    }

    private static bool SetBatteryThresholds(string? value)
    {
        if (!BatteryProtectionController.TryParseThresholds(value, out var start, out var end))
            return false;

        new BatteryProtectionController().SetThresholds(start, end);
        return true;
    }

    /// <summary>The speaker preset: one string in the Nahimic settings, hence the elevation.</summary>
    private static bool SetAudioProfile(string? value)
    {
        if (!Enum.TryParse<AudioProfile>(value, true, out var profile))
            return false;

        NahimicAudio.Write(profile);
        return true;
    }

    /// <summary>
    /// The battery report of the elevated instance: powercfg needs administrator rights, so
    /// the only reason this process was started is that the privileged task could not do it.
    /// </summary>
    private static bool WriteBatteryReport(string? path)
    {
        BatteryReport.Write(string.IsNullOrWhiteSpace(path) ? BatteryReport.OutputPath : path);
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

    private static bool SetPowerUnlock(string? value)
    {
        if (!bool.TryParse(value, out var enabled))
            return false;

        new PowerUnlockController().SetEnabled(enabled);
        return true;
    }

    private static bool SetKeyboardBacklight(string? value)
    {
        if (!Enum.TryParse<KeyboardBacklightLevel>(value, true, out var level))
            return false;

        new KeyboardBacklightController().SetLevel(level);
        return true;
    }

    private static bool SetKeyboardBacklightTimeout(string? value)
    {
        if (!ushort.TryParse(value, out var seconds))
            return false;

        new KeyboardBacklightController().SetTimeout(seconds);
        return true;
    }

    private static bool SetCameraOff(string? value)
    {
        if (!bool.TryParse(value, out var off))
            return false;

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
                ? L.T("Не удалось включить антивирусный SDK HONOR.",
                    "Could not enable the HONOR antivirus SDK.",
                    "无法启用荣耀安全防护组件。")
                : L.T("Не удалось отключить антивирусный SDK HONOR.",
                    "Could not disable the HONOR antivirus SDK.",
                    "无法禁用荣耀安全防护组件。"));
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
        return true;
    }
}
