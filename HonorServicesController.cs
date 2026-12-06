using System.Diagnostics;

namespace HonorMagicBookHelper;

/// <summary>
/// Enabling and disabling HONOR background services (PC Manager, OSD, updates,
/// Guard) that may conflict with this application. It is performed through a
/// one-off privilege request, like the other hardware commands - the application
/// itself does not hold elevated rights all the time.
///
/// Verified on a machine with HONOR PC Manager 20.0.0.60 (MagicBook Pro 14):
/// all the services listed above have Start = 2 (Automatic) in their initial state,
/// so restoring autostart writes exactly 2. There is no autostart through the
/// scheduler or HKCU\…\Run for these services - everything rests on the SCM.
///
/// QAXDefender.SDK is kept separate (the QiAnXin antivirus SDK that ships with
/// PC Manager): it is a real protection component, not merely a
/// tray/OSD one, so disabling it is a standalone, explicit action
/// that is not part of the main "disable/enable HONOR services" pair.
/// </summary>
internal static class HonorServicesController
{
    /// <summary>
    /// Outcome of the last action on the services. It is stored as a separate registry
    /// value so as not to extend the command result format that earlier builds
    /// of the application also read.
    /// </summary>
    internal readonly record struct HonorServiceActionResult(
        DateTime Timestamp,
        string Target,
        bool Enabled,
        int Services,
        int ProcessesStopped,
        int ProcessesRemaining,
        string? Error)
    {
        internal string Serialize() => string.Join('|',
            Timestamp.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
            Target,
            Enabled ? 1 : 0,
            Services,
            ProcessesStopped,
            ProcessesRemaining,
            Sanitize(Error));

        /// <summary>
        /// Older records may lack some fields (for example, the process
        /// counter) - missing ones are read as "unknown", not as an error.
        /// </summary>
        internal static bool TryParse(string? value, out HonorServiceActionResult result)
        {
            result = default;
            var parts = value?.Split('|');
            if (parts is not { Length: >= 6 }
                || !DateTime.TryParse(parts[0], System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.RoundtripKind, out var timestamp)
                || !int.TryParse(parts[3], out var services)
                || !int.TryParse(parts[4], out var processesStopped))
                return false;

            result = new HonorServiceActionResult(
                timestamp, parts[1], parts[2] == "1", services,
                processesStopped,
                parts.Length > 5 && int.TryParse(parts[5], out var remaining) ? remaining : -1,
                parts.Length > 6 && parts[6].Length > 0 ? parts[6] : null);
            return true;
        }

        private static string Sanitize(string? text)
            => text is null ? string.Empty : text.Replace('|', '/').ReplaceLineEndings(" ");
    }

    /// <summary>Summary of a single service for verifying the result without administrator rights.</summary>
    internal readonly record struct HonorServiceState(string Name, bool Installed, bool Running, bool AutostartDisabled);

    private readonly record struct ActionOutcome(bool Ok, int Services, int ProcessesStopped, int ProcessesRemaining);

    // Order matters when disabling: MBAMainService owns the child
    // MBAProcessWatcher, which restarts killed child processes
    // (tray, notification center, antivirus, etc.) - it must be stopped
    // first so that nobody is left to bring them back up. GuardService may,
    // judging by its name, also watch processes, so it goes next,
    // before OSD and updates.
    private static readonly string[] CoreServiceNames =
        ["MBAMainService", "GuardService", "OSDServer", "HnUpdateService"];

    private const string SecuritySdkServiceName = "QAXDefender.SDK";

    /// <summary>
    /// Directories containing PC Manager processes. A service stops only its
    /// own process: child exes are not part of a shared Job object (unlike
    /// OSD_Daemon, which exits together with osdservice) and keep running -
    /// and with them the tray icon, the notification center, the performance
    /// mode arbiter and the background "decision makers"
    /// (AwarenessDecision, CollabrativeDecision and the like).
    ///
    /// They cannot be listed by name: some files rename themselves during
    /// self-update (on the verified machine one was running as
    /// AwarenessDecision.exe202612611...), and any list of names would become
    /// stale with the next PC Manager update. That is why all processes whose
    /// file lies inside the directories the services themselves live in are taken.
    /// </summary>
    private static List<string> InstallRoots()
    {
        var roots = new List<string>();
        foreach (var name in CoreServiceNames)
        {
            var imagePath = ServiceImagePath(name);
            if (imagePath is null)
                continue;
            var root = InstallationRootFor(imagePath);
            if (root is null)
                continue;
            if (!roots.Contains(root, StringComparer.OrdinalIgnoreCase))
                roots.Add(root);
        }
        return roots;
    }

    /// <summary>
    /// Path to a service exe from its registry key. ImagePath may be quoted and
    /// carry arguments; a path via \SystemRoot\ or \??\ is not parsed - such
    /// services simply yield no root.
    /// </summary>
    private static string? ServiceImagePath(string name)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Services\" + name);
            if (key?.GetValue("ImagePath") is not string raw || string.IsNullOrWhiteSpace(raw))
                return null;

            var path = raw.Trim();
            if (path.StartsWith('"'))
            {
                var end = path.IndexOf('"', 1);
                path = end > 1 ? path[1..end] : path.Trim('"');
            }
            else
            {
                var exe = path.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
                if (exe > 0)
                    path = path[..(exe + 4)];
            }
            return System.IO.Path.IsPathRooted(path) && System.IO.File.Exists(path) ? path : null;
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not read the image path of HONOR service {name}", exception);
            return null;
        }
    }

    /// <summary>
    /// Installation directory - the nearest ancestor named HONOR, and if there is
    /// none (osdservice lives in System32\RPC\OSD), the directory of the exe itself.
    /// The second case yields a narrow root: nothing but OSD files lies under it.
    /// </summary>
    private static string? InstallationRootFor(string imagePath)
    {
        var directory = System.IO.Path.GetDirectoryName(imagePath);
        if (string.IsNullOrEmpty(directory))
            return null;

        for (var current = directory; !string.IsNullOrEmpty(current); current = System.IO.Path.GetDirectoryName(current))
        {
            if (string.Equals(System.IO.Path.GetFileName(current), "HONOR", StringComparison.OrdinalIgnoreCase))
                return current;
        }
        return directory;
    }

    private const string WatcherProcessName = "MBAProcessWatcher";

    /// <summary>
    /// What deliberately keeps running. The QiAnXin antivirus SDK is a
    /// separate switch, real protection must not go dark together with the
    /// tray; HnLcdEnhancement is a screen enhancement unrelated to the tray and
    /// OSD, has no service behind it, and will be brought up again anyway.
    ///
    /// \Driver\ was added in advance, although it currently holds no running files:
    /// it is the directory where components tied to hardware rather than to the
    /// PC Manager UI live. The exclusion list grows as things come up, that is,
    /// it always lags behind reality - while this directory covers a whole class
    /// of future exclusions without waiting for something to break.
    /// </summary>
    private static readonly string[] KeptPathFragments =
    [
        @"\PCManager\qspublic\",
        @"\HnLcdEnhancement\",
        @"\Driver\"
    ];

    internal static bool SetEnabled(bool enabled)
    {
        try
        {
            var outcome = enabled ? EnableAll(CoreServiceNames) : DisableAll(CoreServiceNames);
            Record("core", enabled, outcome);
            return outcome.Ok;
        }
        catch (Exception exception)
        {
            Record("core", enabled, new ActionOutcome(false, 0, 0, -1), exception.Message);
            throw;
        }
    }

    /// <summary>
    /// Separate switch for the antivirus SDK: it is disabled only by an
    /// explicit call and is not part of <see cref="SetEnabled"/>.
    /// </summary>
    internal static bool SetSecuritySdkEnabled(bool enabled)
    {
        try
        {
            var outcome = enabled
                ? EnableAll([SecuritySdkServiceName])
                : DisableAll([SecuritySdkServiceName]);
            Record("security", enabled, outcome);
            return outcome.Ok;
        }
        catch (Exception exception)
        {
            Record("security", enabled, new ActionOutcome(false, 0, 0, -1), exception.Message);
            throw;
        }
    }

    /// <summary>
    /// State of the four core services for verifying the result from the window:
    /// Status and Start are read without administrator rights, so the window can
    /// confirm "really stopped and disabled" on its own, without relying on
    /// the report of the privileged instance.
    /// </summary>
    internal static IReadOnlyList<HonorServiceState> QueryCoreServices()
    {
        var states = new List<HonorServiceState>(CoreServiceNames.Length);
        foreach (var name in CoreServiceNames)
            states.Add(QueryService(name));
        return states;
    }

    private static HonorServiceState QueryService(string name)
    {
        var installed = false;
        var running = false;
        try
        {
            using var service = new System.ServiceProcess.ServiceController(name);
            installed = true;
            running = service.Status is System.ServiceProcess.ServiceControllerStatus.Running
                or System.ServiceProcess.ServiceControllerStatus.StartPending;
        }
        catch (Exception)
        {
            // The service is absent or the SCM is unavailable: we will try the registry key below.
        }

        var disabled = false;
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Services\" + name);
            if (key?.GetValue("Start") is int start)
            {
                installed = true;
                disabled = start == 4;
            }
        }
        catch (Exception)
        {
        }

        return new HonorServiceState(name, installed, running, disabled);
    }

    private static void Record(string target, bool enabled, ActionOutcome outcome, string? error = null)
        => HardwareSettings.HonorServiceActionResult = new HonorServiceActionResult(
            DateTime.Now, target, enabled, outcome.Services,
            outcome.ProcessesStopped, outcome.ProcessesRemaining, error).Serialize();

    private static ActionOutcome DisableAll(string[] names)
    {
        var ok = true;
        var handled = 0;
        foreach (var name in names)
        {
            // Stopping and disabling autostart are separate attempts: if the
            // service did not manage to stop in time, disabling autostart
            // must still go through, otherwise after a failed stop the service
            // would keep starting up on every boot.
            var stopped = TryStopService(name);
            var disabled = TryDisableAutostart(name);
            if (stopped && disabled)
                handled++;
            if (!stopped || !disabled)
                ok = false;
        }

        var (processesOk, killed, remaining) = StopLeftoverProcesses();
        return new ActionOutcome(ok && processesOk, handled, killed, remaining);
    }

    /// <summary>
    /// Finishes off what is left after the services stop: first the watcher, then
    /// all processes inside the installation directories. The second pass is needed
    /// because of the watcher - it could have managed to raise a neighbour between the passes.
    ///
    /// The outcome is judged by the final state, not by each attempt: on the
    /// test machine HnRSMService did not manage to close within the allotted three
    /// seconds, but disappeared on its own a little later - a hasty failure would
    /// have shown "could not disable" although the goal was actually reached.
    /// </summary>
    private static (bool Ok, int Killed, int Remaining) StopLeftoverProcesses()
    {
        // The watcher brings killed neighbours back up, so it goes down first.
        var killed = KillProcesses(WatcherProcessName);
        Thread.Sleep(300);

        var roots = InstallRoots();
        if (roots.Count == 0)
        {
            // Without roots there is nothing to enumerate: an honest failure is better
            // than a success report while the PC Manager tray is still running.
            AppLog.Error("Could not determine the HONOR installation directories");
            return (false, killed, -1);
        }
        AppLog.Info($"HONOR installation directories: {string.Join("; ", roots)}");

        for (var pass = 0; pass < 2; pass++)
            killed += KillUnderRoots(roots);

        var remaining = new List<string>();
        foreach (var (process, path) in ProcessesUnderRoots(roots))
        {
            using (process)
                remaining.Add($"{process.ProcessName} ({process.Id}) {path}");
        }

        foreach (var name in remaining)
            AppLog.Error($"HONOR process {name} is still running after the kill attempts");
        return (remaining.Count == 0, killed, remaining.Count);
    }

    /// <summary>
    /// All processes whose exe lies inside the installation directories. The path is
    /// returned together with the process: it gets into the log, and it later shows what
    /// exactly was closed if some hardware feature stops
    /// working.
    /// </summary>
    private static List<(Process Process, string Path)> ProcessesUnderRoots(List<string> roots)
    {
        var result = new List<(Process, string)>();
        foreach (var process in Process.GetProcesses())
        {
            try
            {
                if (process.Id == Environment.ProcessId)
                {
                    process.Dispose();
                    continue;
                }

                var path = process.MainModule?.FileName;
                if (path is null || !IsUnder(path, roots) || IsKept(path))
                {
                    process.Dispose();
                    continue;
                }
                result.Add((process, path));
            }
            catch
            {
                // The process has exited, or its module is inaccessible without rights -
                // in either case this is not what is being looked for here.
                process.Dispose();
            }
        }
        return result;
    }

    private static bool IsUnder(string path, List<string> roots)
    {
        foreach (var root in roots)
        {
            // The separator is mandatory: otherwise "…\HONOR2" would fall under "…\HONOR".
            if (path.StartsWith(root + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static bool IsKept(string path)
    {
        foreach (var fragment in KeptPathFragments)
        {
            if (path.Contains(fragment, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return string.Equals(System.IO.Path.GetFileName(path), "HonorMagicBookHelper.exe", StringComparison.OrdinalIgnoreCase);
    }

    private static int KillUnderRoots(List<string> roots)
    {
        var killed = 0;
        foreach (var (process, path) in ProcessesUnderRoots(roots))
        {
            using (process)
            {
                if (Kill(process, process.ProcessName, path))
                    killed++;
            }
        }
        return killed;
    }

    private static int KillProcesses(string name)
    {
        Process[] processes;
        try
        {
            processes = Process.GetProcessesByName(name);
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not enumerate HONOR process {name}", exception);
            return 0;
        }

        var killed = 0;
        foreach (var process in processes)
        {
            using (process)
            {
                if (Kill(process, name))
                    killed++;
            }
        }
        return killed;
    }

    private static bool Kill(Process process, string name, string? path = null)
    {
        var location = path is null ? string.Empty : $" {path}";
        try
        {
            var processId = process.Id;
            process.Kill();
            if (process.WaitForExit(3000))
                AppLog.Info($"HONOR process stopped: {name} ({processId}){location}");
            else
                // Not a verdict: StopLeftoverProcesses decides based on the
                // state after the second pass.
                AppLog.Info($"HONOR process {name} ({processId}) is still terminating{location}");
            return true;
        }
        catch (Exception exception)
        {
            // The process may have exited on its own between enumeration and kill - that is not
            // an error, but there is no way left to check it: HasExited on an already closed
            // object throws as well.
            AppLog.Error($"Could not stop HONOR process {name}", exception);
            return false;
        }
    }

    private static ActionOutcome EnableAll(string[] names)
    {
        var ok = true;
        var handled = 0;
        foreach (var name in names)
        {
            // Autostart is restored before the service starts: on the verified machine
            // GuardService starts up and immediately exits, and waiting for
            // Running always times out for it, but that is not counted as a failure.
            var restored = TryRestoreAutostart(name);
            var started = TryStartService(name);
            if (restored && started)
                handled++;
            if (!restored || !started)
                ok = false;
        }
        return new ActionOutcome(ok, handled, 0, 0);
    }

    private static bool TryStopService(string name)
    {
        try
        {
            using var service = new System.ServiceProcess.ServiceController(name);
            if (service.Status is not System.ServiceProcess.ServiceControllerStatus.Stopped
                and not System.ServiceProcess.ServiceControllerStatus.StopPending)
            {
                service.Stop();
                service.WaitForStatus(System.ServiceProcess.ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(10));
            }
            AppLog.Info($"HONOR service stopped: {name}");
            return true;
        }
        catch (Exception exception) when (IsServiceMissing(exception))
        {
            // The service is absent - nothing to stop, the goal is already reached. This is not
            // an error: other models and PC Manager versions have a different set of services.
            AppLog.Info($"HONOR service {name} is not installed; nothing to stop");
            return true;
        }
        catch (Exception exception)
        {
            // The service may be missing (another model, another PC Manager version,
            // or it was already removed) - no reason to abort disabling the rest.
            AppLog.Error($"Could not stop HONOR service {name}", exception);
            return false;
        }
    }

    private static bool TryStartService(string name)
    {
        try
        {
            using var service = new System.ServiceProcess.ServiceController(name);
            if (service.Status is not System.ServiceProcess.ServiceControllerStatus.Running
                and not System.ServiceProcess.ServiceControllerStatus.StartPending)
            {
                service.Start();
                service.WaitForStatus(System.ServiceProcess.ServiceControllerStatus.Running, TimeSpan.FromSeconds(10));
            }
            AppLog.Info($"HONOR service started: {name}");
            return true;
        }
        catch (System.ServiceProcess.TimeoutException)
        {
            // Autostart has already been restored, and the service will come up by itself. On the
            // verified machine GuardService starts and immediately exits, so
            // waiting for Running always times out - that is not counted as a failure.
            AppLog.Info($"HONOR service {name} did not reach Running in time; autostart is restored");
            return true;
        }
        catch (Exception exception) when (IsServiceMissing(exception))
        {
            AppLog.Info($"HONOR service {name} is not installed; nothing to start");
            return true;
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not start HONOR service {name}", exception);
            return false;
        }
    }

    /// <summary>ERROR_SERVICE_DOES_NOT_EXIST (1060): the service is not present on this machine.</summary>
    private static bool IsServiceMissing(Exception exception)
        => exception is System.ComponentModel.Win32Exception { NativeErrorCode: 1060 }
            || exception.InnerException is System.ComponentModel.Win32Exception { NativeErrorCode: 1060 };

    private static bool TryDisableAutostart(string name)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Services\" + name, writable: true);
            if (key is null)
            {
                // No service key means there is no autostart to turn off either.
                AppLog.Info($"HONOR service {name} is not installed; nothing to disable");
                return true;
            }
            // 4 = Disabled.
            key.SetValue("Start", 4, Microsoft.Win32.RegistryValueKind.DWord);
            return true;
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not disable autostart for {name}", exception);
            return false;
        }
    }

    private static bool TryRestoreAutostart(string name)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Services\" + name, writable: true);
            if (key is null)
            {
                AppLog.Info($"HONOR service {name} is not installed; nothing to restore");
                return true;
            }
            // 2 = Automatic. Verified on a real installation: for all services
            // in CoreServiceNames and for QAXDefender.SDK the initial value is
            // exactly 2, so restoring writes it - not an
            // approximation but an exact rollback.
            key.SetValue("Start", 2, Microsoft.Win32.RegistryValueKind.DWord);
            return true;
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not restore autostart for {name}", exception);
            return false;
        }
    }
}
