using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace HonorMagicBookHelper;

/// <summary>
/// Whether a UAC prompt may be shown for a command if the background task is not
/// yet registered or points to the previous application path.
/// </summary>
internal enum Elevation
{
    /// <summary>The command goes only through the task: a human did not initiate it.</summary>
    Never,

    // Silent wake writes may retry only when the command definitely did not run.
    Recovery,

    // A busy or unconfirmed command cannot authorize an automatic overlay fallback.
    AutomaticPower,

    /// <summary>
    /// The prompt is allowed until a human declines it in this session: otherwise
    /// repeated interactive-fallback actions would show the UAC window again and again.
    /// </summary>
    UnlessDeclined,

    /// <summary>A user action: asking is always allowed.</summary>
    Interactive
}

/// <summary>
/// The privileged instance executed the command, but the hardware rejected it.
/// The message is what the privileged instance wrote.
/// </summary>
internal sealed class PrivilegedCommandException(string message) : InvalidOperationException(message);

/// <summary>
/// The elevated fallback instance stopped without completing normally (timeout, exit code 1,
/// or exit code 2). Throwing prevents a second UAC prompt for the same command.
/// </summary>
internal sealed class ElevationHandledException : Exception;

/// <summary>
/// The command slot is occupied by someone else's command or was replaced while waiting.
/// An action from the menu reports this to the user immediately instead of
/// silently waiting for the timeout and going for UAC.
/// </summary>
internal sealed class HardwareCommandBusyException(string message) : InvalidOperationException(message);

/// <summary>
/// The privileged instance took the command, but no result arrived in time.
///
/// This is neither a refusal nor a command that never ran: the task may still be writing,
/// or it was killed at the scheduler's own time limit. Repeating the command through UAC
/// would write the same registers a second time, and the second write can land after the
/// first one and leave the setting at a value the person did not choose. The caller reports
/// that the outcome is not confirmed and lets the next sensor read tell what happened.
/// </summary>
internal sealed class HardwareCommandUnconfirmedException(string message) : InvalidOperationException(message);

internal enum PrivilegedTaskState
{
    Ready,
    NotRegistered,
    PathMismatch,
    InvalidArguments,
    Disabled,
    NotElevated,
    PrincipalMismatch,
    Unavailable
}

internal enum PrivilegedTaskRebindOutcome
{
    Bound,
    Declined,
    Failed
}

internal sealed record PrivilegedTaskInspection(
    PrivilegedTaskState State,
    string? RegisteredPath,
    string ExpectedPath,
    string? Error = null);

internal static class PrivilegedHardware
{
    private const string TaskName = "Honor MagicBook Helper Privileged Hardware";

    /// <summary>
    /// The names this application registered the same task under before the current one. Older
    /// builds pointed them at their own executable; nothing starts them, since neither carries
    /// a trigger, but they outlive an uninstall as long as they are not deleted by name.
    ///
    /// Both are named in docs/control-panel-design.md. A survey of the machine found no other
    /// task name belonging to this application.
    /// </summary>
    private static readonly string[] LegacyTaskNames =
    [
        "Honor Magic Book Helper Privileged Hardware",
        "Honor PC Helper Privileged Hardware"
    ];

    /// <summary>
    /// The scheduler's own limit for one run. Longer than the longest result budget below,
    /// so that the caller gives up before the task is killed: a task killed at this limit
    /// would leave a caller waiting for a result that can no longer arrive.
    /// </summary>
    private const string TaskTimeLimit = "PT5M";

    /// <summary>
    /// TASK_INSTANCES_QUEUE. A start that arrives while an instance is running waits for it
    /// instead of being refused. The default is IgnoreNew, which drops the start silently, and
    /// a dropped start is what made a setting restored after wake-up disappear while another
    /// command was still writing.
    /// </summary>
    private const int TaskInstancesQueue = 1;

    /// <summary>
    /// Bumped whenever the task definition settings change so an existing elevated task
    /// re-registers itself with current settings without prompting for UAC.
    /// </summary>
    private const int TaskVersion = 2;

    /// <summary>TASK_STATE_RUNNING.</summary>
    private const int TaskStateRunning = 4;

    // A write takes well under a second, so the wait is over almost at once in the normal
    // case. The limit is what a person is willing to watch before being told the task is busy.
    private const int RunningTaskWaitMilliseconds = 5_000;
    private const int TaskStatePollMilliseconds = 50;
    private const char CommandSeparator = '\u001F';
    private const string BacklightStateArgument = "--apply-keyboard-backlight-state";
    private const string ResumeStateArgument = "--apply-resume-state";
    private const string FnLockArgument = "--apply-fn-lock";
    private const string LidOpenPowerOnArgument = "--apply-lid-open-power-on";
    private const string ReadChargerWattsArgument = "--read-charger-watts";
    private const string BatteryThresholdsArgument = "--apply-battery-thresholds";
    private static readonly SemaphoreSlim ChargerCheckLock = new(1, 1);
    // The task is started by the scheduler, not immediately: on this machine the first
    // start after the exe was replaced and a start right after waking from sleep took
    // about ten seconds. A ten-second wait was not enough - the command was
    // marked as not picked up, and the caller went for UAC even though the task
    // did take it after all.
    private const int PickupTimeoutMilliseconds = 15_000;
    // Sized for a battery or backlight write, which the firmware answers at once.
    private const int ResultTimeoutMilliseconds = 30_000;
    // HONOR services are the exception: four services are stopped with a ten-second
    // wait each, and the leftover processes are swept afterwards, so one command can
    // take about a minute. The budget has to cover the slowest command - otherwise a
    // task that is still working is reported as one that never ran, and the same
    // command is repeated through UAC beside it.
    private const int LongRunningResultTimeoutMilliseconds = 120_000;
    // A slot is cleared by its owner or by the task that picks it up. If the
    // application dies in between, the value stays behind, and every later command
    // reports "another setting is being applied" with no way out but editing the
    // registry: the task is only started after a slot is taken. A value older than
    // this is treated as such a leftover.
    private const int StaleSlotMilliseconds = 120_000;
    // How long a second command waits for the pipeline before it is told the pipeline is
    // busy. The lock is held for a whole run, which can be five minutes, and a person who
    // pressed a button cannot be left watching a setting that does nothing.
    private const int LockWaitMilliseconds = 2_000;
    private static readonly object RunLock = new();
    // Tracks the command currently holding RunLock (and the previous one still exiting in Task
    // Scheduler) so callers blocked after slot pickup still know who owns the pipeline.
    private static volatile string? _inFlightArgument;
    private static volatile string? _lastTaskArgument;

    // A human closed the UAC prompt. Background actions no longer ask
    // until the end of the session; actions from the menu still ask as before.
    private static volatile bool _elevationDeclined;

    // Checking the task creates a COM object of the scheduler and costs tens of
    // milliseconds, while a command goes out on every setting change and every
    // sensor poll. The result is cached and reset as soon as running the
    // task fails - then the next attempt checks the registration again.
    private static volatile bool _tasksVerified;
    // Also volatile: the check runs on the pool and in the tray, and a torn read here would
    // mean the same explanation written to the log more than once per run.
    private static volatile bool _taskMismatchReported;
    // An int rather than a flag: the settings check reads two COM properties before it is
    // done, and two threads arrive there at once on startup. Exchange makes the first one win.
    private static int _taskSettingsReported;

    internal static void EnsureRegistered()
    {
        dynamic? service = null;
        dynamic? folder = null;
        dynamic? definition = null;
        dynamic? action = null;
        try
        {
            service = CreateService();
            folder = service.GetFolder("\\");
            definition = service.NewTask(0);
            definition.RegistrationInfo.Description = "Honor MagicBook Helper privileged hardware control";
            definition.Principal.UserId = WindowsIdentity.GetCurrent().Name;
            definition.Principal.LogonType = 3;
            definition.Principal.RunLevel = 1;
            definition.Settings.Enabled = true;
            definition.Settings.AllowDemandStart = true;
            definition.Settings.DisallowStartIfOnBatteries = false;
            definition.Settings.StopIfGoingOnBatteries = false;
            // Longer than the longest result budget below: the scheduler kills the
            // task at this limit, and the caller would then wait for a result that
            // can no longer arrive.
            definition.Settings.ExecutionTimeLimit = TaskTimeLimit;
            // Queue rather than the default: a start that arrives while a command is still
            // writing has to be held, not thrown away. Two instances would read the same slot
            // and could both take the command, so this is not set to run them in parallel.
            definition.Settings.MultipleInstances = TaskInstancesQueue;

            action = definition.Actions.Create(0);
            action.Path = GetExecutablePath();
            action.Arguments = "--run-pending-hardware-command";
            folder.RegisterTaskDefinition(TaskName, definition, 6, null, null, 3, null);
            _tasksVerified = true;
            HardwareSettings.PrivilegedTaskVersion = TaskVersion;
            // The task is now ours: if another build takes it over again,
            // that is worth reporting once more.
            _taskMismatchReported = false;
            Interlocked.Exchange(ref _taskSettingsReported, 0);
            // After the current task, so that a refused deletion cannot take the registration
            // with it. This is the only moment an installation of this application is sure to
            // hold administrator rights, which is what deleting a task needs.
            DeleteLegacyTasks(folder);
        }
        finally
        {
            Release(action);
            Release(definition);
            Release(folder);
            Release(service);
        }
    }

    internal static bool AreTasksAvailable()
    {
        if (_tasksVerified)
            return true;

        var inspection = InspectTaskCore(logMismatch: true);
        _tasksVerified = inspection.State == PrivilegedTaskState.Ready;
        return _tasksVerified;
    }

    internal static PrivilegedTaskInspection InspectTask()
    {
        var inspection = InspectTaskCore(logMismatch: false);
        _tasksVerified = inspection.State == PrivilegedTaskState.Ready;
        if (inspection.State == PrivilegedTaskState.InvalidArguments)
            AppLog.Error($"Privileged task '{TaskName}' has unexpected arguments");
        else if (inspection.State == PrivilegedTaskState.Unavailable)
            AppLog.Error($"Could not inspect privileged task '{TaskName}': {inspection.Error}");
        return inspection;
    }

    internal static async Task<PrivilegedTaskRebindOutcome> RebindTaskElevatedAsync()
    {
        try
        {
            var startInfo = new ProcessStartInfo(GetExecutablePath())
            {
                UseShellExecute = true,
                Verb = "runas"
            };
            startInfo.ArgumentList.Add("--install-privileged-tasks");

            using var process = Process.Start(startInfo);
            if (process is null)
            {
                AppLog.Error("Could not start elevated process to bind the privileged hardware task");
                return PrivilegedTaskRebindOutcome.Failed;
            }

            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                AppLog.Error("Privileged task registration did not finish in time");
                return PrivilegedTaskRebindOutcome.Failed;
            }

            if (process.ExitCode != 0)
            {
                AppLog.Error($"Privileged task registration exited with code {process.ExitCode}");
                return PrivilegedTaskRebindOutcome.Failed;
            }

            _tasksVerified = false;
            _taskMismatchReported = false;
            Interlocked.Exchange(ref _taskSettingsReported, 0);
            var inspection = InspectTask();
            if (inspection.State != PrivilegedTaskState.Ready)
            {
                AppLog.Error($"Privileged task verification failed after binding: {inspection.State} ({inspection.Error ?? inspection.RegisteredPath ?? "none"})");
                return PrivilegedTaskRebindOutcome.Failed;
            }
            return PrivilegedTaskRebindOutcome.Bound;
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode == 1223)
        {
            return PrivilegedTaskRebindOutcome.Declined;
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not rebind the privileged hardware task", exception);
            return PrivilegedTaskRebindOutcome.Failed;
        }
    }

    private static PrivilegedTaskInspection InspectTaskCore(bool logMismatch)
    {
        var expected = GetExecutablePath();
        dynamic? service = null;
        dynamic? folder = null;
        dynamic? task = null;
        dynamic? definition = null;
        dynamic? action = null;
        dynamic? principal = null;
        dynamic? settings = null;
        try
        {
            service = CreateService();
            folder = service.GetFolder("\\");
            try
            {
                task = folder.GetTask(TaskName);
            }
            catch (FileNotFoundException)
            {
                return new PrivilegedTaskInspection(PrivilegedTaskState.NotRegistered, null, expected);
            }
            catch (COMException exception) when ((uint)exception.HResult == 0x80070002)
            {
                return new PrivilegedTaskInspection(PrivilegedTaskState.NotRegistered, null, expected);
            }

            definition = task.Definition;
            action = definition.Actions.Item(1);
            var registeredPath = Convert.ToString(action.Path);
            var arguments = Convert.ToString(action.Arguments)?.Trim();
            var pathMatches = !string.IsNullOrWhiteSpace(registeredPath)
                && File.Exists(registeredPath)
                && string.Equals(Path.GetFullPath(registeredPath), Path.GetFullPath(expected), StringComparison.OrdinalIgnoreCase);
            var argsValid = string.Equals(arguments, "--run-pending-hardware-command", StringComparison.Ordinal);

            settings = definition.Settings;
            principal = definition.Principal;
            var enabled = true;
            int? logonType = null;
            int? runLevel = null;
            string? userId = null;
            try
            {
                enabled = Convert.ToBoolean(settings.Enabled);
                logonType = Convert.ToInt32(principal.LogonType);
                runLevel = Convert.ToInt32(principal.RunLevel);
                userId = Convert.ToString(principal.UserId);
            }
            catch (Exception exception)
            {
                if (logMismatch)
                    AppLog.Error($"Could not read privileged task '{TaskName}' metadata", exception);
                return new PrivilegedTaskInspection(PrivilegedTaskState.Unavailable, registeredPath, expected, exception.Message);
            }

            using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            var state = EvaluateTaskReadiness(
                pathMatches, argsValid, enabled, logonType, runLevel, userId,
                identity.User?.Value, identity.Name);
            if (state != PrivilegedTaskState.Ready)
            {
                if (logMismatch)
                {
                    if (state is PrivilegedTaskState.PathMismatch or PrivilegedTaskState.InvalidArguments)
                        ReportTaskMismatch(registeredPath);
                    else
                        AppLog.Error($"Privileged task '{TaskName}' is not ready for the current user (state={state}, userId={userId ?? "<empty>"})");
                }
                return new PrivilegedTaskInspection(state, registeredPath, expected);
            }

            if (logMismatch)
                ReportTimeLimit(definition);
            return new PrivilegedTaskInspection(PrivilegedTaskState.Ready, registeredPath, expected);
        }
        catch (Exception exception)
        {
            return new PrivilegedTaskInspection(PrivilegedTaskState.Unavailable, null, expected, exception.Message);
        }
        finally
        {
            Release(principal);
            Release(settings);
            Release(action);
            Release(definition);
            Release(task);
            Release(folder);
            Release(service);
        }
    }

    internal static PrivilegedTaskState EvaluateTaskReadiness(
        bool pathMatches,
        bool argsValid,
        bool enabled,
        int? logonType,
        int? runLevel,
        string? userId,
        string? currentUserSid,
        string? currentUserName)
    {
        if (!pathMatches)
            return PrivilegedTaskState.PathMismatch;
        if (!argsValid)
            return PrivilegedTaskState.InvalidArguments;
        if (!enabled)
            return PrivilegedTaskState.Disabled;
        // TASK_LOGON_INTERACTIVE_TOKEN = 3, TASK_RUNLEVEL_HIGHEST = 1.
        if (runLevel is { } level && level != 1)
            return PrivilegedTaskState.NotElevated;
        if (logonType is { } logon && logon != 3)
            return PrivilegedTaskState.PrincipalMismatch;
        if (!string.IsNullOrWhiteSpace(userId) && !IsSamePrincipal(userId, currentUserSid, currentUserName))
            return PrivilegedTaskState.PrincipalMismatch;
        return PrivilegedTaskState.Ready;
    }

    internal static bool IsSamePrincipal(
        string taskUserId,
        string? currentUserSid,
        string? currentUserName,
        Func<string, string?>? resolveAccountToSid = null)
    {
        var trimmed = taskUserId.Trim();
        if (string.IsNullOrEmpty(trimmed))
            return false;
        if (!string.IsNullOrEmpty(currentUserSid)
            && string.Equals(trimmed, currentUserSid, StringComparison.OrdinalIgnoreCase))
            return true;
        if (!string.IsNullOrEmpty(currentUserName)
            && string.Equals(trimmed, currentUserName, StringComparison.OrdinalIgnoreCase))
            return true;
        if (string.IsNullOrEmpty(currentUserSid))
            return false;

        var resolver = resolveAccountToSid ?? TryTranslateAccountToSid;
        var resolvedSid = resolver(trimmed);
        return !string.IsNullOrEmpty(resolvedSid)
            && string.Equals(resolvedSid, currentUserSid, StringComparison.OrdinalIgnoreCase);
    }

    private static string? TryTranslateAccountToSid(string accountName)
    {
        try
        {
            return new System.Security.Principal.NTAccount(accountName)
                .Translate(typeof(System.Security.Principal.SecurityIdentifier))
                .Value;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Explains in the log why the task is considered unavailable. It is written once
    /// per run: the check is called on every sensor poll, and without the
    /// flag the log would be flooded with identical lines.
    /// </summary>
    private static void ReportTaskMismatch(string? registeredPath)
    {
        if (_taskMismatchReported)
            return;
        _taskMismatchReported = true;

        var expected = GetExecutablePath();
        if (string.IsNullOrWhiteSpace(registeredPath))
            AppLog.Error($"Privileged task '{TaskName}' has no executable path; expected {expected}");
        else if (!File.Exists(registeredPath))
            AppLog.Error($"Privileged task '{TaskName}' points to a missing file: {registeredPath}; expected {expected}");
        else if (!string.Equals(Path.GetFullPath(registeredPath), Path.GetFullPath(expected), StringComparison.OrdinalIgnoreCase))
            AppLog.Error(
                $"Privileged task '{TaskName}' points to another build: {registeredPath}; expected {expected}. " +
                "Hardware changes will fall back to an elevation prompt until the task is registered from this executable.");
        else
            AppLog.Error($"Privileged task '{TaskName}' has unexpected arguments.");
    }

    /// <summary>
    /// Makes the settings of the registered task visible when they are not the ones this build
    /// writes. Neither is rewritten from here: changing a task needs administrator rights, and
    /// this check runs in the tray. Both numbers matter for the same reason - a task killed at a
    /// shorter limit, or one whose start is dropped because another instance is running, looks
    /// exactly like a task that never ran.
    /// </summary>
    private static void ReportTimeLimit(dynamic definition)
    {
        // Reading two properties of the task definition is a COM round trip each, which is
        // long enough for a second thread to arrive at the same unchecked flag and log the
        // same line: this check runs on the pool and in the tray.
        if (Interlocked.Exchange(ref _taskSettingsReported, 1) == 1)
            return;

        try
        {
            var limit = Convert.ToString(definition.Settings.ExecutionTimeLimit);
            var instances = InstancePolicyName(Convert.ToInt32(definition.Settings.MultipleInstances));
            if (string.Equals(limit, TaskTimeLimit, StringComparison.OrdinalIgnoreCase)
                && instances == InstancePolicyName(TaskInstancesQueue))
                return;

            // "After --install-privileged-tasks" rather than "next time it is registered": a
            // task that keeps working is never registered again, so the old values would stay
            // for the life of the installation. The line says what actually changes them.
            AppLog.Info(
                $"Privileged task is registered as {limit} / {instances}; Queue and {TaskTimeLimit} take effect after --install-privileged-tasks");
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not read the settings of the privileged task", exception);
        }
    }

    /// <summary>TASK_INSTANCES_POLICY as the name the task definition uses.</summary>
    private static string InstancePolicyName(int policy) => policy switch
    {
        0 => "Parallel",
        1 => "Queue",
        2 => "IgnoreNew",
        3 => "StopExisting",
        _ => "Unknown"
    };

    internal static void RemoveRegistered()
    {
        dynamic? service = null;
        dynamic? folder = null;
        try
        {
            service = CreateService();
            folder = service.GetFolder("\\");
            _tasksVerified = false;
            DeleteTaskIfPresent(folder, TaskName);
            // The uninstall has to leave no task behind, including the ones registered under a
            // name this application no longer uses.
            DeleteLegacyTasks(folder);
        }
        finally
        {
            Release(folder);
            Release(service);
        }
    }

    internal static bool TryRunGrantBrightnessAccessTask(Elevation elevation = Elevation.UnlessDeclined)
        => TryRunTask(elevation, "--grant-brightness-access", "1");

    internal static bool TryRunCameraTask(bool off)
        => TryRunTask(Elevation.Interactive, "--apply-camera-off", off.ToString());

    internal static bool TryRunGrantCameraAccessTask(Elevation elevation)
        => TryRunTask(elevation, "--grant-camera-access", "1");

    internal static async Task<int?> TryReadChargerWattsSilentlyAsync()
    {
        if (!AreTasksAvailable() || !await ChargerCheckLock.WaitAsync(0))
            return null;

        try
        {
            HardwareSettings.LastChargerWatts = null;
            var ok = await Task.Run(() => TryRunTask(Elevation.Never, ReadChargerWattsArgument, "1"));
            var watts = ok ? HardwareSettings.LastChargerWatts : null;
            HardwareSettings.LastChargerWatts = null;
            return watts;
        }
        catch (Exception exception)
        {
            AppLog.Error("One-shot charger wattage read failed", exception);
            HardwareSettings.LastChargerWatts = null;
            return null;
        }
        finally
        {
            ChargerCheckLock.Release();
        }
    }

    internal const string ScheduledBacklightArgument = "--apply-scheduled-backlight";
    internal const string ScheduledBacklightElevation = "--apply-scheduled-backlight-elevated";

    internal static Task<bool> TryRunScheduledBacklightAsync(KeyboardBacklightLevel level, Elevation elevation)
        => Task.Run(() => TryRunTask(elevation, ScheduledBacklightArgument, level.ToString()));

    internal static Task<bool> TryRunBacklightTaskAsync(
        KeyboardBacklightLevel level, Elevation elevation = Elevation.Interactive)
        => Task.Run(() => TryRunTask(elevation, "--apply-keyboard-backlight", level.ToString()));

    internal static Task<bool> TryRunBacklightTimeoutTaskAsync(
        ushort seconds, Elevation elevation = Elevation.Interactive)
        => Task.Run(() => TryRunTask(elevation, "--apply-keyboard-backlight-timeout", seconds.ToString()));

    internal static Task<bool> TryRunFnLockTaskAsync(
        FnLockMode mode, Elevation elevation = Elevation.Interactive)
        => Task.Run(() => TryRunTask(elevation, FnLockArgument, mode.ToString()));

    internal static Task<bool> TryRunLidOpenPowerOnTaskAsync(
        bool enabled, Elevation elevation = Elevation.Interactive)
        => Task.Run(() => TryRunTask(elevation, LidOpenPowerOnArgument, enabled.ToString()));

    internal static Task<bool> TryRunBatteryTaskAsync(BatteryProtectionMode mode)
        => Task.Run(() => TryRunTask(Elevation.Interactive, "--apply-battery-mode", mode.ToString()));

    /// <summary>
    /// The native battery report is written by powercfg, which needs administrator rights;
    /// the value is the path the caller will look at afterwards. It gets the long budget:
    /// powercfg walks the battery history, and a report that is still being written must not
    /// be mistaken for a command that never ran.
    /// </summary>
    internal static Task<bool> TryRunBatteryReportTaskAsync(string path)
        => Task.Run(() => TryRunTask(Elevation.Interactive, BatteryReport.Argument, path,
            LongRunningResultTimeoutMilliseconds));

    /// <summary>
    /// Turns the Diagnostic Policy Service back on for the battery report. It is a system
    /// service, so it goes through the same task as powercfg; the value is unused, but the
    /// command slot always carries three parts.
    /// </summary>
    internal static Task<bool> TryRunEnableDiagnosticsTaskAsync()
        => Task.Run(() => TryRunTask(Elevation.Interactive, BatteryReport.EnableDiagnosticServiceArgument, "1",
            LongRunningResultTimeoutMilliseconds));

    /// <summary>An arbitrary pair of thresholds: level holding writes thresholds to the EC, not a mode.</summary>
    internal static Task<bool> TryRunBatteryThresholdsAsync(int start, int end)
        => Task.Run(() => TryRunTask(Elevation.Interactive, BatteryThresholdsArgument, $"{start},{end}"));

    internal const string PowerUnlockTaskArgument = "--apply-power-unlock";
    internal const string PowerUnlockElevationArgument = "--apply-power-unlock-elevated";

    internal static Task<bool> TryRunPowerUnlockTaskAsync(bool enabled, Elevation elevation = Elevation.Interactive)
        => Task.Run(() => TryRunTask(elevation, PowerUnlockTaskArgument, enabled.ToString()));

    internal static Task<bool> TryRunTouchscreenTaskAsync(bool off)
        => Task.Run(() => TryRunTask(Elevation.Interactive, "--apply-touchscreen-off", off.ToString()));

    internal static Task<bool> TryRunHonorServicesTaskAsync(bool enabled)
        => Task.Run(() => TryRunTask(Elevation.Interactive, "--apply-honor-services", enabled.ToString(),
            LongRunningResultTimeoutMilliseconds));

    internal static Task<bool> TryRunHonorSecuritySdkTaskAsync(bool enabled)
        => Task.Run(() => TryRunTask(Elevation.Interactive, "--apply-honor-security-sdk", enabled.ToString(),
            LongRunningResultTimeoutMilliseconds));

    /// <summary>
    /// The speaker preset is one string under HKLM\SOFTWARE\Nahimic, which a normal user cannot
    /// write: it goes through the task like the other hardware settings, even though nothing on
    /// the EC or in the firmware is involved.
    /// </summary>
    internal static Task<bool> TryRunAudioProfileTaskAsync(AudioProfile profile)
        => Task.Run(() => TryRunTask(Elevation.Interactive, "--apply-audio-profile", profile.ToString()));

    /// <summary>
    /// Escalates a microphone pickup scene write only when the active backend returned
    /// <see cref="MicrophoneWriteStatus.NeedsElevation"/> from a standard user process.
    /// </summary>
    internal static Task<bool> TryRunMicrophoneSceneTaskAsync(MicrophoneScene scene)
        => Task.Run(() => TryRunTask(Elevation.Interactive, "--apply-microphone-scene", scene.ToString()));

    /// <summary>
    /// Reads the factory <c>HonorNative.icc</c> profile from BIOS flash via <c>OemWMIfunEx</c>
    /// and writes it into Windows' colour directory. Only called on explicit user action.
    /// </summary>
    internal static Task<bool> TryRunBiosColorProfileRestoreTaskAsync()
        => Task.Run(() => TryRunTask(Elevation.Interactive, BiosColorCalibration.RestoreArgument, "restore",
            LongRunningResultTimeoutMilliseconds));

    internal static Task<bool> TryReadSensorsTaskAsync()
        => Task.Run(() => TryReadSensorsTask(Elevation.Never));

    internal static Task<bool> TryReadSensorsTaskAsync(Elevation elevation)
        => Task.Run(() => TryReadSensorsTask(elevation));

    /// <summary>
    /// Restoring settings after wake-up was not initiated by a human,
    /// so a UAC window is unacceptable there: without an installed background task
    /// the command simply does not run.
    /// </summary>
    internal static Task<bool> TryRunBatteryTaskSilentlyAsync(BatteryProtectionMode mode, bool recovering = false)
        => Task.Run(() => TryRunTask(recovering ? Elevation.Recovery : Elevation.Never, "--apply-battery-mode", mode.ToString()));

    internal static Task<bool> TryRunBatteryThresholdsSilentlyAsync(int start, int end)
        => Task.Run(() => TryRunTask(Elevation.Never, BatteryThresholdsArgument, $"{start},{end}"));

    /// <summary>
    /// Backlight level and timeout in one command: after wake-up they are
    /// reapplied several times in a row, and each separate command would cost
    /// another launch of the privileged instance.
    /// </summary>
    internal static Task<bool> TryRunBacklightStateTaskSilentlyAsync(KeyboardBacklightLevel level, ushort seconds)
        => Task.Run(() => TryRunTask(Elevation.Never, BacklightStateArgument, $"{level},{seconds}"));

    /// <summary>
    /// Combines backlight state, charge-limit and optional Fn Lock verification/restoration into
    /// one privileged launch for startup/post-wake recovery without contending on the command slot.
    /// </summary>
    internal static Task<bool> TryRunResumeStateTaskSilentlyAsync(
        KeyboardBacklightLevel? level,
        ushort seconds,
        BatteryProtectionMode? batteryMode,
        FnLockMode? fnLockMode = null,
        Func<Elevation, string, string, int, bool>? execute = null)
    {
        execute ??= TryRunTask;
        var payload = fnLockMode is { } fnLock
            ? $"{(level.HasValue ? level.Value.ToString() : "none")},{seconds},{(batteryMode.HasValue ? batteryMode.Value.ToString() : "none")},{fnLock}"
            : $"{(level.HasValue ? level.Value.ToString() : "none")},{seconds},{(batteryMode.HasValue ? batteryMode.Value.ToString() : "none")}";
        return Task.Run(() => execute(Elevation.Recovery, ResumeStateArgument, payload, ResultTimeoutMilliseconds));
    }

    /// <summary>Raised when a silent sensor reconciliation finishes with fresh hardware state.</summary>
    internal static event Action? SensorsReconciled;

    internal static Task<bool> TryReadSensorsSilentlyAsync()
        => Task.Run(() =>
        {
            var refreshed = TryReadSensorsTask(Elevation.Never);
            if (refreshed)
                SensorsReconciled?.Invoke();
            return refreshed;
        });

    /// <summary>Remembers the UAC refusal so that background actions no longer ask.</summary>
    internal static void NoteElevationDeclined() => _elevationDeclined = true;

    private static bool TryReadSensorsTask(Elevation elevation)
    {
        var requestId = Guid.NewGuid().ToString("N");
        // Leave room inside the task's PT5M limit for pickup, result publication and the
        // snapshot wait below; the body's nominal WMI budget is about 200 seconds.
        if (!TryRunTask(elevation, "--read-sensors", requestId, resultTimeoutMilliseconds: 280_000))
            return false;

        return WaitFor(
            () => HardwareSettings.SensorSnapshot?.StartsWith(requestId + '|', StringComparison.Ordinal) == true,
            5000);
    }

    /// <summary>
    /// Waits for the answer the privileged instance writes into the settings key.
    ///
    /// The answer is a registry write, so the wait is a registry notification instead of a
    /// poll: the old loop slept from five to fifty milliseconds and opened the key again each
    /// time, which cost up to fifty milliseconds of latency on every command and kept a pool
    /// thread busy doing nothing. The notification is armed before the result is checked, so
    /// a write that lands between the two is not missed.
    /// </summary>
    private static bool WaitFor(Func<bool> completed, int timeoutMilliseconds)
    {
        using var key = HardwareSettings.OpenForNotification();
        if (key is null)
            return PollFor(completed, timeoutMilliseconds);

        using var changed = new ManualResetEvent(false);
        var deadline = Environment.TickCount64 + timeoutMilliseconds;
        while (true)
        {
            changed.Reset();
            if (RegNotifyChangeKeyValue(key.Handle, false, RegNotifyChangeLastSet, changed.SafeWaitHandle, true) != 0)
            {
                // A key that cannot be watched (a policy, a service account) still has to work:
                // the poll is slower, but it is the same answer. Only what is left of the
                // budget is handed over - the time already spent waiting is spent.
                return PollFor(completed, (int)Math.Max(0, deadline - Environment.TickCount64));
            }

            if (completed())
                return true;

            var remaining = deadline - Environment.TickCount64;
            if (remaining <= 0)
                return false;

            changed.WaitOne((int)Math.Min(remaining, int.MaxValue));
        }
    }

    private const int RegNotifyChangeLastSet = 0x00000004;

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern int RegNotifyChangeKeyValue(
        SafeRegistryHandle key,
        bool watchSubtree,
        int notifyFilter,
        SafeWaitHandle eventHandle,
        bool asynchronous);

    private static bool PollFor(Func<bool> completed, int timeoutMilliseconds)
    {
        var deadline = Environment.TickCount64 + timeoutMilliseconds;
        var delay = 5;
        while (true)
        {
            if (completed())
                return true;
            if (Environment.TickCount64 >= deadline)
                return false;
            Thread.Sleep(delay);
            if (delay < 50)
                delay *= 2;
        }
    }

    /// <summary>
    /// Entry point of the background task. The command is stored in the registry together with the
    /// request ID, and the caller finds the outcome by that same ID: otherwise a BIOS refusal
    /// would look like success to the menu - it would only see that the command was picked up.
    /// </summary>
    internal static int RunPendingCommand()
    {
        string? command;
        string? requestId = null;
        if (!TryTakePendingCommand(out command, out requestId))
        {
            // Normal with a queued task: an instance started for a command that was already
            // taken by the instance before it, or withdrawn by a caller that gave up. An error
            // line here would suggest something is wrong when nothing is.
            AppLog.Info("Privileged instance found no pending command");
            return 2;
        }

        if (string.IsNullOrEmpty(requestId))
        {
            AppLog.Error($"Malformed pending hardware command: {command}");
            return 2;
        }

        var parts = command!.Split(CommandSeparator);
        if (parts.Length != 3)
        {
            AppLog.Error($"Malformed pending hardware command: {command}");
            return 2;
        }

        var (_, argument, value) = (parts[0], parts[1], parts[2]);
        try
        {
            var exitCode = Execute(argument, value) ? 0 : 2;
            HardwareSettings.HardwareCommandResult = string.Join(CommandSeparator, requestId, exitCode);
            // The result goes first so the caller's wait ends as early as it used to; the
            // readings follow, because they are the slower half and nobody is waiting on them.
            if (exitCode == 0 && argument != "--read-sensors" && argument != ReadChargerWattsArgument)
                RefreshSensorsBestEffort(argument, value);
            return exitCode;
        }
        catch (Exception exception)
        {
            AppLog.Error($"Privileged hardware command failed: {argument} {value}", exception);
            var code = exception is PerformanceRejectedException ? PerformanceRejectedException.ExitCode : 1;
            HardwareSettings.HardwareCommandResult = string.Join(CommandSeparator, requestId, code, exception.Message);
            return code;
        }
        finally
        {
            // Runs after the command result is written so the caller never waits for it.
            UpgradeRegistrationIfNeeded();
        }
    }

    /// <summary>
    /// Re-registers an outdated task definition from inside the already-elevated task process,
    /// avoiding a UAC prompt on upgrades.
    /// </summary>
    private static void UpgradeRegistrationIfNeeded()
    {
        if (HardwareSettings.PrivilegedTaskVersion >= TaskVersion)
            return;

        try
        {
            EnsureRegistered();
            AppLog.Info("Privileged hardware task re-registered with current settings");
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not re-register privileged hardware task", exception);
        }
    }

    /// <summary>
    /// Reads the sensors once a setting has been applied. This instance is already elevated
    /// and already talking to the firmware, so doing it here saves the tray a second launch,
    /// and the snapshot the panel reads next is the one the new setting produced instead of
    /// the one from before it.
    /// </summary>
    private static void RefreshSensorsBestEffort(string argument, string value)
    {
        try
        {
            var raw = HardwareSettings.SensorSnapshot;
            // Reuse the identifier of the snapshot being replaced: a sensor read that is
            // waiting for its own id in that value is satisfied by these newer numbers.
            var requestId = raw?.Split('|') is [var first, ..] && first.Length > 0
                ? first
                : Guid.NewGuid().ToString("N");
            // Only keep fields from a fresh snapshot: an older snapshot holds stale values
            // that NoteWritten* intentionally did not update, and passing it through would
            // resurrect those stale settings under a fresh timestamp.
            var cached = HardwareSensorSnapshot.TryParse(raw, out var parsed) && parsed.IsFresh
                ? parsed
                : (HardwareSensorSnapshot?)null;
            var patch = SnapshotPatchFor(argument, value);
            HardwareSensorController.ReadAndStore(requestId, cached, patch, updateFallbacks: false);
        }
        catch (Exception exception)
        {
            // The setting is applied and reported: a refresh that fails changes nothing.
            AppLog.Error("Could not refresh the sensor snapshot after a hardware command", exception);
        }
    }

    /// <summary>
    /// Preserves the setting that was just written when no fresh snapshot existed to carry it,
    /// because the EC may still report the previous value immediately after the write.
    /// </summary>
    private static int? ToBacklightMode(KeyboardBacklightLevel level) => level switch
    {
        KeyboardBacklightLevel.Off => 0x02,
        KeyboardBacklightLevel.Low => 0x03,
        KeyboardBacklightLevel.High => 0x04,
        _ => null
    };

    /// <summary>
    /// Parses a single named or numeric enum value while rejecting undefined numbers and
    /// comma-separated flag combinations (Enum.TryParse combines those even without [Flags]).
    /// </summary>
    internal static bool TryParseDefined<T>(string? value, out T result) where T : struct, Enum
        => TryParseDefined(value.AsSpan(), out result);

    internal static bool TryParseDefined<T>(ReadOnlySpan<char> value, out T result) where T : struct, Enum
    {
        if (value.IsEmpty || value.Contains(','))
        {
            result = default;
            return false;
        }

        return Enum.TryParse(value, true, out result) && Enum.IsDefined(result);
    }

    internal static Func<HardwareSensorSnapshot, HardwareSensorSnapshot>? SnapshotPatchFor(string argument, string value)
    {
        switch (argument)
        {
            case PowerUnlockTaskArgument when bool.TryParse(value, out var performance):
                return s => HardwareSensorController.WithPerformanceSetting(s, performance);

            case "--apply-keyboard-backlight" or ScheduledBacklightArgument when TryParseDefined<KeyboardBacklightLevel>(value, out var level):
                return ToBacklightMode(level) is { } m ? s => s with { KeyboardBacklightMode = m } : null;

            case "--apply-keyboard-backlight-timeout" when ushort.TryParse(value, out var timeoutSeconds):
                var clampedTimeout = KeyboardBacklightController.ClampTimeout(timeoutSeconds);
                return s => s with { KeyboardBacklightTimeout = clampedTimeout };

            case BacklightStateArgument when TryParseBacklightState(value, out var stateLevel, out var stateSeconds):
                var clampedStateTimeout = KeyboardBacklightController.ClampTimeout(stateSeconds);
                return ToBacklightMode(stateLevel) is { } stateMode
                    ? s => s with { KeyboardBacklightMode = stateMode, KeyboardBacklightTimeout = clampedStateTimeout }
                    : null;

            case ResumeStateArgument when TryParseResumeState(value, out var resumeLevel, out var resumeSeconds, out var resumeBattery, out var resumeFnLock):
                return s =>
                {
                    if (resumeLevel is { } targetLevel && ToBacklightMode(targetLevel) is { } resumeMode)
                        s = s with
                        {
                            KeyboardBacklightMode = resumeMode,
                            KeyboardBacklightTimeout = KeyboardBacklightController.ClampTimeout(resumeSeconds)
                        };
                    if (resumeBattery is { } targetBattery)
                    {
                        var (rStart, rEnd) = BatteryProtectionController.Thresholds(targetBattery);
                        s = s with { ChargeStart = rStart, ChargeEnd = rEnd };
                    }
                    if (resumeFnLock is { } targetFnLock)
                        s = s with { FnLockMode = FnLockController.ToRaw(targetFnLock) };
                    return s;
                };

            case "--apply-battery-mode" when TryParseDefined<BatteryProtectionMode>(value, out var batteryMode):
                var (start, end) = BatteryProtectionController.Thresholds(batteryMode);
                return s => s with { ChargeStart = start, ChargeEnd = end };

            case "--apply-battery-thresholds" when BatteryProtectionController.TryParseThresholds(value, out var tStart, out var tEnd):
                return s => s with { ChargeStart = tStart, ChargeEnd = tEnd };

            case FnLockArgument when Enum.TryParse<FnLockMode>(value, true, out var fnLockMode) && Enum.IsDefined(fnLockMode):
                return s => s with { FnLockMode = FnLockController.ToRaw(fnLockMode) };

            case LidOpenPowerOnArgument when bool.TryParse(value, out var lidOpenEnabled):
                return s => s with { LidOpenPowerOn = LidOpenPowerOnController.ToRaw(lidOpenEnabled) };

            default:
                return null;
        }
    }

    /// <summary>Executes the command; false - the command or its value was not parsed.</summary>
    private static bool Execute(string argument, string value)
    {
        switch (argument)
        {
            case "--apply-keyboard-backlight" or ScheduledBacklightArgument when TryParseDefined<KeyboardBacklightLevel>(value, out var level):
                new KeyboardBacklightController().SetLevel(level);
                return true;
            case "--apply-keyboard-backlight-timeout" when ushort.TryParse(value, out var seconds):
                new KeyboardBacklightController().SetTimeout(seconds);
                return true;
            case BacklightStateArgument when TryParseBacklightState(value, out var stateLevel, out var stateSeconds):
                new KeyboardBacklightController().SetState(stateLevel, stateSeconds);
                return true;
            case ResumeStateArgument when TryParseResumeState(value, out var resumeLevel, out var resumeSeconds, out var resumeBattery, out var resumeFnLock):
                if (resumeLevel is { } targetLevel)
                {
                    var (currentMode, currentTimeout) = HardwareSensorController.ReadKeyboardBacklightState();
                    if (!WakeRecoveryPolicy.ShouldSkipBacklightWrite(currentMode, currentTimeout, targetLevel, resumeSeconds))
                        new KeyboardBacklightController().SetState(targetLevel, resumeSeconds);
                }
                if (resumeBattery is { } targetBattery)
                {
                    var expected = BatteryProtectionController.Thresholds(targetBattery);
                    if (HardwareSensorController.ReadBatteryThresholds() != expected)
                        new BatteryProtectionController().SetMode(targetBattery);
                }
                if (resumeFnLock is { } targetFnLock && HardwareSensorController.ReadFnLockMode() != targetFnLock)
                    new FnLockController().SetMode(targetFnLock);
                return true;
            case FnLockArgument when Enum.TryParse<FnLockMode>(value, true, out var fnLockMode) && Enum.IsDefined(fnLockMode):
                new FnLockController().SetMode(fnLockMode);
                return true;
            case LidOpenPowerOnArgument when bool.TryParse(value, out var lidOpenEnabled):
                new LidOpenPowerOnController().SetEnabled(lidOpenEnabled);
                return true;
            case ReadChargerWattsArgument:
                HardwareSettings.LastChargerWatts = HardwareSensorController.ReadChargerWatts();
                return true;
            case "--apply-battery-mode" when TryParseDefined<BatteryProtectionMode>(value, out var mode):
                new BatteryProtectionController().SetMode(mode);
                return true;
            case BatteryThresholdsArgument when BatteryProtectionController.TryParseThresholds(value, out var start, out var end):
                new BatteryProtectionController().SetThresholds(start, end);
                return true;
            case PowerUnlockTaskArgument when bool.TryParse(value, out var enabled):
                new PowerUnlockController().SetEnabled(enabled);
                return true;
            case "--apply-camera-off" when bool.TryParse(value, out var cameraOff):
                CameraMuteController.SetCameraOff(cameraOff);
                return true;
            case "--apply-touchscreen-off" when bool.TryParse(value, out var touchscreenOff):
                TouchscreenController.SetOff(touchscreenOff);
                return true;
            case "--apply-honor-services" when bool.TryParse(value, out var honorServicesEnabled):
                // The outcome matters: if even one PC Manager process survived the attempt,
                // the menu must not show "disabled". Throwing here turns the failure into an
                // exit code 1 with a message, so HardwareCommand does not mistake it for a
                // task that never ran and repeat the same command through UAC.
                if (!HonorServicesController.SetEnabled(honorServicesEnabled))
                    throw new PrivilegedCommandException(honorServicesEnabled
                        ? L.T("Не удалось включить службы HONOR.",
                            "Could not enable the HONOR services.",
                            "无法启用荣耀服务。")
                        : L.T("Не удалось отключить службы HONOR.",
                            "Could not disable the HONOR services.",
                            "无法禁用荣耀服务。"));
                return true;
            case "--apply-honor-security-sdk" when bool.TryParse(value, out var securitySdkEnabled):
                if (!HonorServicesController.SetSecuritySdkEnabled(securitySdkEnabled))
                    throw new PrivilegedCommandException(securitySdkEnabled
                        ? L.T("Не удалось включить защиту QiAnXin.",
                            "Could not enable QiAnXin protection.",
                            "无法启用奇安信防护。")
                        : L.T("Не удалось отключить защиту QiAnXin.",
                            "Could not disable QiAnXin protection.",
                            "无法禁用奇安信防护。"));
                return true;
            case "--apply-audio-profile" when TryParseDefined<AudioProfile>(value, out var audioProfile):
                SpeakerEffectController.Write(audioProfile);
                return true;
            case "--apply-microphone-scene" when Enum.TryParse<MicrophoneScene>(value, true, out var microphoneScene) && Enum.IsDefined(microphoneScene):
                if (!MicrophoneSceneController.Write(microphoneScene))
                    throw new PrivilegedCommandException(L.T(
                        "Драйвер не принял режим микрофона.",
                        "The driver did not accept the microphone mode.",
                        "驱动没有接受麦克风拾音模式。"));
                return true;
            case BiosColorCalibration.RestoreArgument:
                BiosColorCalibration.ReadAndRestoreNativeProfile();
                return true;
            case "--grant-brightness-access":
                HonorAcpiDirect.GrantAccess();
                return true;
            case "--grant-camera-access":
                CameraMuteController.GrantAccess();
                return true;
            case "--read-sensors":
                HardwareSensorController.ReadAndStore(value);
                return true;
            // powercfg writes the battery report only with administrator rights. The value
            // is the destination path, so the elevated instance and the caller agree on the
            // file even when the data folder is redirected.
            case BatteryReport.Argument when string.IsNullOrWhiteSpace(value) || BatteryReport.IsAllowedOutputPath(value):
                BatteryReport.Write(BatteryReport.OutputPath);
                return true;
            case BatteryReport.EnableDiagnosticServiceArgument:
                BatteryReport.EnableDiagnosticService();
                return true;
            default:
                return false;
        }
    }

    private static bool TryParseBacklightState(string value, out KeyboardBacklightLevel level, out ushort seconds)
    {
        level = default;
        seconds = 0;
        var separator = value.IndexOf(',');
        return separator > 0
            && TryParseDefined(value.AsSpan(0, separator), out level)
            && ushort.TryParse(value.AsSpan(separator + 1), out seconds);
    }

    internal static bool TryParseResumeState(
        string value,
        out KeyboardBacklightLevel? level,
        out ushort seconds,
        out BatteryProtectionMode? batteryMode)
        => TryParseResumeState(value, out level, out seconds, out batteryMode, out _);

    internal static bool TryParseResumeState(
        string value,
        out KeyboardBacklightLevel? level,
        out ushort seconds,
        out BatteryProtectionMode? batteryMode,
        out FnLockMode? fnLockMode)
    {
        level = null;
        seconds = 0;
        batteryMode = null;
        fnLockMode = null;

        var parts = value.Split(',');
        if (parts.Length is not (3 or 4) || !ushort.TryParse(parts[1], out seconds))
            return false;

        if (!string.Equals(parts[0], "none", StringComparison.OrdinalIgnoreCase))
        {
            if (!TryParseDefined<KeyboardBacklightLevel>(parts[0], out var parsedLevel))
                return false;
            level = parsedLevel;
        }

        if (!string.Equals(parts[2], "none", StringComparison.OrdinalIgnoreCase))
        {
            if (!TryParseDefined<BatteryProtectionMode>(parts[2], out var parsedBattery))
                return false;
            batteryMode = parsedBattery;
        }

        if (parts.Length == 4 && !string.Equals(parts[3], "none", StringComparison.OrdinalIgnoreCase))
        {
            if (!Enum.TryParse<FnLockMode>(parts[3], true, out var parsedFnLock) || !Enum.IsDefined(parsedFnLock))
                return false;
            fnLockMode = parsedFnLock;
        }

        return level.HasValue || batteryMode.HasValue || fnLockMode.HasValue;
    }

    /// <summary>
    /// Hands the command to the background task and waits for its outcome. true - the command was executed;
    /// false - the task is unavailable or the command was withdrawn. Silent reads can
    /// also return false on timeout. Recovery and automatic power writes propagate
    /// unknown outcomes so callers cannot mistake them for permission to retry. If the privileged
    /// instance executed the command but the hardware rejected it, throws
    /// <see cref="PrivilegedCommandException"/> or <see cref="PerformanceRejectedException"/>.
    ///
    /// The PendingHardwareCommand slot is a single registry value, not a queue,
    /// so our command is never written over someone else's: before writing,
    /// the slot is checked for emptiness; after writing, the value is re-read,
    /// and the sign of pickup is not "the slot became empty" but "the slot no longer
    /// contains our command". A busy or replaced slot yields
    /// <see cref="HardwareCommandBusyException"/> for a menu action; background
    /// steps (sensors, restore after wake-up) are skipped silently -
    /// their data will update on its own.
    /// </summary>
    private static bool TryRunTask(Elevation elevation, string argument, string value,
        int resultTimeoutMilliseconds = ResultTimeoutMilliseconds)
    {
        if (!Monitor.TryEnter(RunLock, LockWaitMilliseconds))
        {
            // The lock covers the whole run, including an elevation wait of up to five
            // minutes, so a caller that cannot get in must not wait invisibly: an action a
            // person started hears that the pipeline is busy, and a background step skips
            // the cycle. The result slot is shared by every command, which is why the wait
            // cannot simply be moved outside the lock.
            ReportConflict(HardwareSettings.PendingHardwareCommand, elevation, _inFlightArgument);
            return false;
        }

        try
        {
            if (MaintenanceGate.CleaningUp)
            {
                if (CanElevate(elevation))
                    throw new HardwareCommandBusyException(MaintenanceGate.BusyMessage);
                return false;
            }
            _inFlightArgument = argument;
            if (!AreTasksAvailable())
                return CanElevate(elevation) && RunElevatedAndInstall(argument, value);

            var requestId = Guid.NewGuid().ToString("N");
            var command = string.Join(CommandSeparator, requestId, argument, value);

            dynamic? service = null;
            dynamic? folder = null;
            dynamic? task = null;
            dynamic? runningTask = null;
            var startAttempted = false;
            try
            {
                // The reservation sits inside the try: it writes the slot before the
                // task is started, so a failure in between has to withdraw the value -
                // a leftover would block every later command.
                if (!TryReserveSlot(command, elevation))
                    return false;

                service = CreateService();
                folder = service.GetFolder("\\");
                task = folder.GetTask(TaskName);
                // The wait sits before the start, not around the pickup: a start the scheduler
                // drops is not an error the caller can see, so the state is what has to be
                // looked at.
                if (!WaitWhileTaskRunning(task, elevation))
                    return false;
                HardwareSettings.HardwareCommandResult = null;
                _lastTaskArgument = argument;
                // COM may lose the reply after the scheduler has already launched the worker.
                startAttempted = true;
                runningTask = task.Run(null);

                if (!WaitForPickup(command, elevation))
                {
                    return ResolveMissingResult(elevation, ReleasePendingCommand(requestId));
                }
            }
            catch (HardwareCommandBusyException)
            {
                // The slot was replaced while waiting: this is not a task failure,
                // and going for UAC from here is not allowed.
                throw;
            }
            catch (HardwareCommandUnconfirmedException)
            {
                throw;
            }
            catch (ElevationHandledException)
            {
                // The privileged instance has already shown the result to the user;
                // repeating the command via UAC is not allowed.
                throw;
            }
            catch (Exception exception)
            {
                _tasksVerified = false;
                AppLog.Error($"Could not run privileged hardware command: {argument} {value}", exception);
                if (startAttempted)
                    return ResolveMissingResult(elevation, ReleasePendingCommand(requestId));
                if (CanElevate(elevation))
                {
                    ReleasePendingCommand(requestId);
                    return RunElevatedAndInstall(argument, value);
                }
                return false;
            }
            finally
            {
                ReleasePendingCommand(requestId);
                Release(runningTask);
                Release(task);
                Release(folder);
                Release(service);
            }

            try
            {
                return WaitForResult(requestId, argument, elevation, resultTimeoutMilliseconds);
            }
            catch (Exception exception) when (elevation == Elevation.Recovery
                && exception is not (HardwareCommandUnconfirmedException or PrivilegedCommandException))
            {
                AppLog.Error("Could not confirm wake command after pickup", exception);
                return ResolveMissingResult(elevation, withdrawn: false);
            }
        }
        finally
        {
            _inFlightArgument = null;
            Monitor.Exit(RunLock);
        }
    }

    private const string SlotMutexName = @"Local\HonorMagicBookHelper.CommandSlot";
    private static readonly Mutex SlotMutex = new(false, SlotMutexName);

    private static T WithSlotLock<T>(Func<T> action, T timeoutResult)
    {
        var acquired = false;
        try
        {
            try
            {
                acquired = SlotMutex.WaitOne(2_000);
            }
            catch (AbandonedMutexException)
            {
                acquired = true;
            }

            return acquired ? action() : timeoutResult;
        }
        finally
        {
            if (acquired)
                SlotMutex.ReleaseMutex();
        }
    }

    // The elevated task only opens an existing tray-created mutex so it never creates the
    // named object with a high-integrity DACL that the medium-integrity tray could not open.
    private static bool TryTakePendingCommand(out string? command, out string? requestId)
    {
        Mutex? existing = null;
        var acquired = false;
        try
        {
            if (Mutex.TryOpenExisting(SlotMutexName, out existing))
            {
                try
                {
                    acquired = existing.WaitOne(2_000);
                }
                catch (AbandonedMutexException)
                {
                    acquired = true;
                }

                // PH-02: keep the mutex-absent path (tray already exited) working, but never
                // read or clear the slot unlocked while the live tray holds SlotMutex.
                if (!acquired)
                {
                    AppLog.Error("Privileged hardware task could not acquire command slot mutex within 2 s; skipping slot read");
                    command = null;
                    requestId = null;
                    return false;
                }
            }

            command = HardwareSettings.PendingHardwareCommand;
            if (string.IsNullOrEmpty(command))
            {
                requestId = null;
                return false;
            }

            var separator = command.IndexOf(CommandSeparator);
            requestId = separator > 0 ? command[..separator] : null;
            HardwareSettings.PendingHardwareCommand = null;
            HardwareSettings.PendingHardwareCommandStamp = null;
            return true;
        }
        finally
        {
            if (acquired && existing is not null)
                existing.ReleaseMutex();
            existing?.Dispose();
        }
    }

    /// <summary>
    /// Occupies the slot only if it is empty, serialized across processes via
    /// <see cref="SlotMutex"/>. Someone else's command is left alone.
    ///
    /// Post-wake restores (<see cref="Elevation.Recovery"/>, excluding sensor reads) retry
    /// up to three times; sensor reads yield immediately because a fresh poll follows.
    /// </summary>
    private static bool TryReserveSlot(string command, Elevation elevation)
    {
        var isSensorRead = command.Contains($"{CommandSeparator}--read-sensors{CommandSeparator}", StringComparison.Ordinal);
        var attempts = (elevation is Elevation.Never or Elevation.Recovery or Elevation.AutomaticPower) && !isSensorRead ? 3 : 1;
        for (var attempt = 1; ; attempt++)
        {
            var occupant = WithSlotLock(() =>
            {
                ClearStaleSlotLocked();
                var current = HardwareSettings.PendingHardwareCommand;
                if (string.IsNullOrEmpty(current))
                {
                    HardwareSettings.PendingHardwareCommand = command;
                    // The stamp is what separates a command in flight from one whose owner
                    // died: without it a leftover would look busy forever.
                    HardwareSettings.PendingHardwareCommandStamp = Environment.TickCount64;
                    return string.Empty;
                }
                return current;
            }, "mutex-timeout");

            if (occupant.Length == 0)
                return true;

            if (attempt >= attempts)
            {
                ReportConflict(occupant, elevation);
                return false;
            }

            Thread.Sleep(700);
        }
    }

    /// <summary>
    /// Waits until the command is no longer ours. An emptied slot means it was
    /// picked up; a slot with another command means it was replaced, and that is a separate
    /// outcome, not "the task did not respond".
    /// </summary>
    private static bool WaitForPickup(string command, Elevation elevation)
    {
        string? occupant = null;
        var picked = WaitFor(() =>
        {
            var current = HardwareSettings.PendingHardwareCommand;
            if (string.IsNullOrEmpty(current))
                return true;
            if (string.Equals(current, command, StringComparison.Ordinal))
                return false;
            occupant = current;
            return true;
        }, PickupTimeoutMilliseconds);

        if (!picked)
        {
            // The slot could have emptied at the last moment when the wait had
            // already ended: the task may start working on the interval boundary.
            // Check once more before declaring that the command was not picked up.
            if (string.IsNullOrEmpty(HardwareSettings.PendingHardwareCommand))
                return true;

            // The task did not respond: perhaps it points to the previous application
            // path. The next command will check the registration again.
            _tasksVerified = false;
            AppLog.Error("Privileged hardware task did not pick up the command in time");
            return false;
        }

        if (occupant is null)
            return true;

        ReportConflict(occupant, elevation);
        return false;
    }

    /// <summary>
    /// Withdraws the command only if the slot still holds ours, serialized across processes
    /// via <see cref="SlotMutex"/> so another writer's reservation is never erased.
    /// </summary>
    private static bool ReleasePendingCommand(string requestId)
        => WithSlotLock(() =>
        {
            var current = HardwareSettings.PendingHardwareCommand;
            if (current is not null
                && current.StartsWith(requestId + CommandSeparator, StringComparison.Ordinal))
            {
                HardwareSettings.PendingHardwareCommand = null;
                HardwareSettings.PendingHardwareCommandStamp = null;
                return true;
            }
            return false;
        }, false);

    /// <summary>
    /// Drops a slot value that nobody will execute. The owner clears it when the
    /// command finishes and the task clears it when it picks the command up; a process
    /// that died between reserving the slot and starting the task leaves a value that
    /// no code path could ever remove, and an occupied slot is reported as "another
    /// setting is being applied" instead of falling back to UAC.
    /// </summary>
    internal static void ClearPendingCommand()
    {
        var hadCommand = WithSlotLock(() =>
        {
            var occupied = !string.IsNullOrEmpty(HardwareSettings.PendingHardwareCommand);
            HardwareSettings.PendingHardwareCommand = null;
            HardwareSettings.PendingHardwareCommandStamp = null;
            return occupied;
        }, false);
        if (hadCommand)
            AppLog.Info("Pending hardware command slot cleared");
    }

    /// <summary>
    /// Whether the slot holds a command or the scheduled task is currently executing one.
    /// The uninstall cleanup asks before deleting the task: removing it in the middle of a
    /// write would leave that setting half applied.
    /// </summary>
    internal static bool IsCommandPending(bool failClosedOnTaskQueryError = true)
    {
        if (_inFlightArgument is not null || Volatile.Read(ref _activeElevatedFallbackCount) > 0)
            return true;

        if (!string.IsNullOrEmpty(HardwareSettings.PendingHardwareCommand))
        {
            var now = Environment.TickCount64;
            var stamp = HardwareSettings.PendingHardwareCommandStamp;
            if (stamp is { } written && written <= now && now - written < StaleSlotMilliseconds)
                return true;
        }

        return IsTaskCurrentlyRunning(failClosedOnTaskQueryError);
    }

    private static bool IsTaskCurrentlyRunning(bool failClosedOnTaskQueryError)
    {
        dynamic? service = null;
        dynamic? folder = null;
        dynamic? task = null;
        try
        {
            service = CreateService();
            folder = service.GetFolder("\\");
            task = folder.GetTask(TaskName);
            return Convert.ToInt32(task.State) == TaskStateRunning;
        }
        catch (FileNotFoundException)
        {
            return false;
        }
        catch (COMException exception) when ((uint)exception.HResult == 0x80070002)
        {
            return false;
        }
        catch (Exception exception)
        {
            // PH-04: elevated cleanup fails closed so it does not delete a task mid-write;
            // unelevated tray preflight logs and defers the authoritative check to UAC so
            // restrictive task ACLs or transient scheduler errors cannot deadlock uninstall.
            AppLog.Error("Could not query privileged hardware task state", exception);
            return failClosedOnTaskQueryError;
        }
        finally
        {
            Release(task);
            Release(folder);
            Release(service);
        }
    }

    /// <summary>
    /// Waits for the instance of a previous command to finish before starting this one.
    ///
    /// The scheduler's policy decides what a start does while another instance runs: the one
    /// this build registers queues it, and an older registration carries the default, which
    /// throws the start away without a word. A dropped start is invisible to the caller - the
    /// command sits in its slot until the pickup wait expires, which looks exactly like a task
    /// that never ran. Five seconds covers every write; the long commands stop services for
    /// about a minute, and those are the ones a person should hear about rather than wait out.
    /// </summary>
    private static bool WaitWhileTaskRunning(dynamic task, Elevation elevation)
    {
        var deadline = Environment.TickCount64 + RunningTaskWaitMilliseconds;
        while (TaskIsRunning(task))
        {
            if (Environment.TickCount64 >= deadline)
            {
                AppLog.Info("The privileged task was still running a previous command after 5 s; the step is skipped");
                // The same outcome as an occupied slot: a menu action hears about it, a
                // background step drops the cycle. Neither goes for an elevation prompt.
                ReportConflict(null, elevation, _lastTaskArgument);
                return false;
            }

            Thread.Sleep(TaskStatePollMilliseconds);
        }

        return true;
    }

    private static bool TaskIsRunning(dynamic task)
    {
        try
        {
            return Convert.ToInt32(task.State) == TaskStateRunning;
        }
        catch (Exception exception)
        {
            // A state that cannot be read is not a reason to refuse the command: the start
            // itself works or it does not, and that answer arrives below.
            AppLog.Error("Could not read the state of the privileged task", exception);
            return false;
        }
    }

    private static void ClearStaleSlotLocked()
    {
        if (string.IsNullOrEmpty(HardwareSettings.PendingHardwareCommand))
            return;

        var now = Environment.TickCount64;
        var stamp = HardwareSettings.PendingHardwareCommandStamp;
        // A missing stamp means a value written before the stamp existed or from the
        // outside: there is no owner that could still be waiting for it. A stamp ahead
        // of the current tick counts as stale as well - that is a value from before a
        // reboot, which resets the tick counter.
        if (stamp is { } written && written <= now && now - written < StaleSlotMilliseconds)
            return;

        AppLog.Info("Discarding a stale pending hardware command");
        HardwareSettings.PendingHardwareCommand = null;
        HardwareSettings.PendingHardwareCommandStamp = null;
    }

    /// <summary>
    /// The slot is occupied by someone else's command. An action that a human has just started
    /// must say so: otherwise the caller will decide that the task did not respond
    /// and will go for UAC. Automatic power changes must distinguish busy from firmware refusal.
    /// </summary>
    private static void ReportConflict(string? occupant, Elevation elevation, string? fallbackArgument = null)
    {
        var argument = ResolveConflictArgument(occupant, fallbackArgument);
        AppLog.Info($"Pending hardware command slot is busy with {argument}; step skipped");

        if (elevation is not (Elevation.Interactive or Elevation.AutomaticPower))
            return;

        if (string.Equals(argument, "--read-sensors", StringComparison.OrdinalIgnoreCase))
        {
            throw new HardwareCommandBusyException(L.T(
                "Обновляются данные датчиков. Подождите пару секунд и повторите.",
                "Refreshing hardware sensors. Wait a moment and try again.",
                "正在刷新硬件读数，请稍候再试。"));
        }

        throw new HardwareCommandBusyException(L.T(
            "Другая настройка ещё применяется. Подождите пару секунд и повторите.",
            "Another setting is still being applied. Wait a moment and try again.",
            "另一项设置正在应用，请稍候再试。"));
    }

    internal static string ResolveConflictArgument(string? occupant, string? fallbackArgument = null)
    {
        var parts = occupant?.Split(CommandSeparator);
        if (parts is { Length: >= 2 } && !string.IsNullOrWhiteSpace(parts[1]))
            return parts[1];

        return string.IsNullOrWhiteSpace(fallbackArgument) ? "unknown" : fallbackArgument;
    }

    private static bool CanElevate(Elevation elevation) => elevation switch
    {
        Elevation.Interactive => true,
        Elevation.UnlessDeclined => !_elevationDeclined,
        _ => false
    };

    internal static bool ResolveMissingResult(Elevation elevation, bool withdrawn)
    {
        // Only atomic withdrawal proves a silent retry cannot duplicate a write.
        if (elevation == Elevation.Interactive
            || (!withdrawn && elevation is (Elevation.Recovery or Elevation.AutomaticPower)))
            throw new HardwareCommandUnconfirmedException(withdrawn
                ? NotPickedUpCommandMessage()
                : UnconfirmedCommandMessage());
        return false;
    }

    internal static string UnconfirmedCommandMessage() => L.T(
        "Настройка, возможно, ещё применяется. Проверьте состояние через несколько секунд.",
        "The setting may still be applying. Check its state in a few seconds.",
        "设置可能仍在应用中，请几秒后查看状态。");

    internal static string NotPickedUpCommandMessage() => L.T(
        "Фоновая задача не ответила вовремя, команда отменена. Повторите попытку.",
        "The background task did not respond in time and the command was cancelled. Please try again.",
        "后台任务未及时响应，命令已取消，请重试。");

    /// <summary>The outcome of a command that the privileged instance has already picked up.</summary>
    private static bool WaitForResult(string requestId, string argument, Elevation elevation,
        int timeoutMilliseconds)
    {
        string[]? result = null;
        if (!WaitFor(() =>
            {
                result = HardwareSettings.HardwareCommandResult?.Split(CommandSeparator);
                return result is { Length: >= 2 } && result[0] == requestId;
            }, timeoutMilliseconds)
            || result is null)
        {
            AppLog.Error($"Privileged hardware command {argument} returned no result");
            // While the task was executing the command, someone else could have taken the slot.
            // This is a different outcome than "the task did not respond", and going for UAC
            // is not needed in this case.
            var occupant = HardwareSettings.PendingHardwareCommand;
            if (!string.IsNullOrEmpty(occupant)
                && !occupant.StartsWith(requestId + CommandSeparator, StringComparison.Ordinal))
                ReportConflict(occupant, elevation);

            return DecodeCommandResult(argument, null, elevation);
        }

        HardwareSettings.HardwareCommandResult = null;
        return DecodeCommandResult(argument, result, elevation);
    }

    internal static bool DecodeCommandResult(string argument, string[]? result, Elevation elevation)
    {
        if (result is not { Length: >= 2 })
            return ResolveMissingResult(elevation, withdrawn: false);
        if (argument == PowerUnlockTaskArgument && result[1] == PerformanceRejectedException.ExitCode.ToString())
            throw new PerformanceRejectedException(result.Length > 2 ? result[2]
                : PowerUnlockController.WriteUnavailableError(HardwareCapabilityState.Unsupported));
        return result[1] switch
        {
            "0" => true,
            "1" => throw new PrivilegedCommandException(result.Length > 2 && !string.IsNullOrWhiteSpace(result[2])
                ? result[2]
                : L.T("Команда оборудования не выполнена.",
                    "The hardware command failed.",
                    "硬件命令执行失败。")),
            "2" => false,
            _ => ResolveMissingResult(elevation, withdrawn: false)
        };
    }

    private static int _activeElevatedFallbackCount;

    internal static string ResolveElevationArgument(string argument)
        => argument switch
        {
            PowerUnlockTaskArgument => PowerUnlockElevationArgument,
            ScheduledBacklightArgument => ScheduledBacklightElevation,
            _ => argument.Replace("--apply-", "--set-", StringComparison.Ordinal)
        };

    internal static void CheckElevatedPerformanceResult(string argument, int exitCode)
    {
        if (argument == PowerUnlockElevationArgument && exitCode == PerformanceRejectedException.ExitCode)
            throw new PerformanceRejectedException(PowerUnlockController.WriteUnavailableError(HardwareCapabilityState.Unsupported));
    }

    private static bool RunElevatedAndInstall(string argument, string value)
    {
        var startInfo = new ProcessStartInfo(GetExecutablePath())
        {
            UseShellExecute = true,
            Verb = "runas"
        };
        startInfo.ArgumentList.Add(ResolveElevationArgument(argument));
        startInfo.ArgumentList.Add(value);

        Interlocked.Increment(ref _activeElevatedFallbackCount);
        try
        {
            using var process = Process.Start(startInfo);
            if (process is null)
                return false;
            // The privileged instance shows the error itself; without waiting,
            // its dialog could be left without a parent, and the calling code
            // would wait for a response forever.
            if (!process.WaitForExit((int)TimeSpan.FromMinutes(5).TotalMilliseconds))
            {
                AppLog.Error($"Elevated hardware command {argument} did not finish in time");
                // CSB-07: report timeout as unconfirmed rather than a definite failure so the
                // caller does not silently drop it or label it "not applied" while it may still run.
                throw new HardwareCommandUnconfirmedException(UnconfirmedCommandMessage());
            }
            // Exit codes 1 and 2 stop here to avoid popping a second UAC prompt; log the code
            // because exit code 2 can also come from a missing or unparseable pending command.
            CheckElevatedPerformanceResult(ResolveElevationArgument(argument), process.ExitCode);
            if (process.ExitCode is 1 or 2)
            {
                AppLog.Error($"Elevated hardware command {argument} exited with code {process.ExitCode}");
                throw new ElevationHandledException();
            }
            return process.ExitCode == 0;
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode == 1223)
        {
            NoteElevationDeclined();
            throw;
        }
        catch (HardwareCommandUnconfirmedException)
        {
            throw;
        }
        catch (PerformanceRejectedException)
        {
            throw;
        }
        catch (ElevationHandledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not initialize privileged hardware control", exception);
            return false;
        }
        finally
        {
            Interlocked.Decrement(ref _activeElevatedFallbackCount);
        }
    }

    /// <summary>
    /// Deletes the task, or reports false when there was none to delete. A task folder that
    /// never held it is the ordinary case for the names this application used to register.
    /// </summary>
    private static bool DeleteTaskIfPresent(dynamic folder, string name)
    {
        try
        {
            folder.DeleteTask(name, 0);
            return true;
        }
        catch (FileNotFoundException)
        {
            return false;
        }
        catch (COMException exception) when ((uint)exception.HResult == 0x80070002)
        {
            return false;
        }
    }

    /// <summary>
    /// Deletes the tasks that earlier names of this application registered. They point at an
    /// executable that may be gone, and nothing starts them - neither carries a trigger - but
    /// they stay in the task folder, and an uninstall is supposed to leave none behind.
    ///
    /// A failure is only written down. The current task has been registered by the time this
    /// runs, and a leftover from an old name is not a reason to report the hardware control as
    /// broken or to fail the registration over it.
    /// </summary>
    private static void DeleteLegacyTasks(dynamic folder)
    {
        foreach (var name in LegacyTaskNames)
        {
            try
            {
                if (DeleteTaskIfPresent(folder, name))
                    AppLog.Info($"Deleted a privileged task left by an earlier name: {name}");
            }
            catch (Exception exception)
            {
                AppLog.Info($"Could not delete a privileged task left by an earlier name ({name}): {exception.Message}");
            }
        }
    }

    private static dynamic CreateService()
    {
        var serviceType = Type.GetTypeFromProgID("Schedule.Service")
            ?? throw new InvalidOperationException("Windows Task Scheduler is unavailable.");
        dynamic service = Activator.CreateInstance(serviceType)!;
        service.Connect();
        return service;
    }

    private static string GetExecutablePath() => Environment.ProcessPath
        ?? throw new InvalidOperationException("Could not determine the path to HonorMagicBookHelper.exe.");

    private static void Release(object? value)
    {
        if (value is not null && Marshal.IsComObject(value))
            Marshal.FinalReleaseComObject(value);
    }
}
