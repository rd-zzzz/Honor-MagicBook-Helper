using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace HonorMagicBookHelper;

/// <summary>
/// Enabling and disabling HONOR background services (PC Manager, OSD, updates,
/// Guard) that may conflict with this application. It is performed through a
/// one-off privilege request, like the other hardware commands - the application
/// itself does not hold elevated rights all the time.
///
/// Verified on a machine with HONOR PC Manager 20.0.0.60 (MagicBook Pro 14):
/// all the services listed above have Start = 2 (Automatic) in their initial state,
/// but the controller still captures the actual Start and DelayedAutostart values
/// before disabling and restores them, because other PC Manager versions install
/// Manual or delayed-autostart services. There is no autostart through the
/// scheduler or HKCU\…\Run for these services - everything rests on the SCM.
///
/// QAXDefender.SDK is kept separate (the QiAnXin antivirus SDK that ships with
/// PC Manager): it is a real protection component, not merely a
/// tray/OSD one, so disabling it is a standalone, explicit action
/// that is not part of the main "disable/enable HONOR services" pair.
/// </summary>
internal static partial class HonorServicesController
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

    // SCM access rights and start types from winsvc.h. The start type must be
    // changed through ChangeServiceConfig rather than by writing the Start
    // registry value: the running SCM keeps its own copy of the service record,
    // and a direct registry write does not update it. That is exactly what made
    // "re-enable" fail with ERROR_SERVICE_DISABLED (1058) even though the
    // registry already said Automatic.
    private const uint ScManagerConnect = 0x0001;
    private const uint ServiceQueryConfig = 0x0001;
    private const uint ServiceChangeConfig = 0x0002;
    private const uint ServiceNoChange = 0xFFFFFFFF;
    private const uint ServiceAutoStart = 0x00000002;
    private const uint ServiceDisabled = 0x00000004;
    private const uint ServiceConfigDelayedAutoStartInfo = 3;
    private const int ErrorServiceDoesNotExist = 1060;

    /// <summary>
    /// The start state that was in effect before this application disabled a
    /// service. Restoring the captured values rather than a hard-coded "2"
    /// keeps Manual or delayed-autostart services exactly as PC Manager
    /// installed them; different PC Manager versions do not all use the same
    /// start type.
    /// </summary>
    private readonly record struct ServiceStartState(uint StartType, bool DelayedAutostart);

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceDelayedAutoStartInfo
    {
        // BOOL, kept as int so the structure stays blittable.
        internal int DelayedAutostart;
    }

    [LibraryImport("advapi32.dll", EntryPoint = "OpenSCManagerW", SetLastError = true,
        StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr OpenSCManager(string? machineName, string? databaseName, uint desiredAccess);

    [LibraryImport("advapi32.dll", EntryPoint = "OpenServiceW", SetLastError = true,
        StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr OpenService(IntPtr scManager, string serviceName, uint desiredAccess);

    [LibraryImport("advapi32.dll", EntryPoint = "ChangeServiceConfigW", SetLastError = true,
        StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ChangeServiceConfig(
        IntPtr service, uint serviceType, uint startType, uint errorControl,
        string? binaryPathName, string? loadOrderGroup, IntPtr tagId,
        string? dependencies, string? serviceStartName, string? password,
        string? displayName);

    [LibraryImport("advapi32.dll", EntryPoint = "ChangeServiceConfig2W", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ChangeServiceConfig2(
        IntPtr service, uint infoLevel, ref ServiceDelayedAutoStartInfo info);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseServiceHandle(IntPtr handle);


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
    /// Fallback names for the main PC Manager components. The path-based sweep
    /// below is the primary mechanism; these names only keep a protected
    /// process in the list when its module path cannot be read, and let the
    /// enable path report which components came back. A name list alone would
    /// go stale with the next PC Manager update, so it is not used as the
    /// primary filter.
    /// </summary>
    private static readonly string[] KnownComponentProcessNames =
    [
        WatcherProcessName,
        "HnRSMService",
        "HnTrustCircleService",
        "HnCloudService",
        "HnServiceMonitor"
    ];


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
            Record("core", enabled, outcome, outcome.Ok ? null : enabled
                ? L.T("Не все службы HONOR удалось включить. Подробности в журнале.",
                    "Not all HONOR services could be re-enabled. See the log for details.",
                    "部分荣耀服务未能恢复，详情见日志。")
                : L.T("Не все службы или процессы HONOR удалось остановить. Подробности в журнале.",
                    "Not all HONOR services or processes could be stopped. See the log for details.",
                    "部分荣耀服务或进程未能停止，详情见日志。"));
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
                ? EnableAll([SecuritySdkServiceName], observeComponents: false)
                : DisableSecuritySdk();
            Record("security", enabled, outcome, outcome.Ok ? null : enabled
                ? L.T("Не удалось включить защиту QiAnXin. Подробности в журнале.",
                    "Could not re-enable QiAnXin protection. See the log for details.",
                    "未能恢复奇安信防护，详情见日志。")
                : L.T("Не удалось отключить защиту QiAnXin. Подробности в журнале.",
                    "Could not disable QiAnXin protection. See the log for details.",
                    "未能禁用奇安信防护，详情见日志。"));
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

    /// <summary>
    /// State of the QiAnXin SDK service, read the same way as the core services and without
    /// administrator rights, so the window can show it next to the title of its card.
    /// </summary>
    internal static HonorServiceState QuerySecuritySdk() => QueryService(SecuritySdkServiceName);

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
            var installed = QueryService(name).Installed;
            // Stopping and disabling autostart are separate attempts: if the
            // service did not manage to stop in time, disabling autostart
            // must still go through, otherwise after a failed stop the service
            // would keep starting up on every boot.
            var stopped = TryStopService(name);
            var disabled = TryDisableAutostart(name);
            if (installed && stopped && disabled)
                handled++;
            if (!stopped || !disabled)
                ok = false;
        }

        var (processesOk, killed, remaining) = StopLeftoverProcesses();
        return new ActionOutcome(ok && processesOk, handled, killed, remaining);
    }

    /// <summary>
    /// QiAnXin is a separate service whose process is not stoppable through the
    /// SCM (<c>sc queryex</c> reports NOT_STOPPABLE), so it must not use the
    /// core sweep: that sweep is rooted at the whole HONOR directory and would
    /// take the PC Manager tray and its helpers with it. Only the qspublic
    /// directory is touched here, and the service is stopped by terminating
    /// its own process; its autostart type is restored on the next enable.
    /// </summary>
    private static ActionOutcome DisableSecuritySdk()
    {
        var installed = QueryService(SecuritySdkServiceName).Installed;
        var disabled = TryDisableAutostart(SecuritySdkServiceName);
        var root = SecuritySdkRoot();
        if (root is null)
        {
            AppLog.Error("Could not determine the QiAnXin installation directory");
            return new ActionOutcome(false, installed && disabled ? 1 : 0, 0, -1);
        }

        // Only sweep the QiAnXin directory: matching KnownComponentProcessNames here would
        // pull in unrelated PC Manager core processes when their MainModule is inaccessible.
        var killed = KillUnderRoots([root], includeKept: true, matchKnownComponents: false);
        Thread.Sleep(500);
        var remaining = RemainingUnderRoots([root], includeKept: true, matchKnownComponents: false);
        if (remaining.Count > 0)
        {
            killed += KillUnderRoots([root], includeKept: true, matchKnownComponents: false);
            Thread.Sleep(500);
            remaining = RemainingUnderRoots([root], includeKept: true, matchKnownComponents: false);
        }

        // The service only reaches Stopped after its process is gone; give the
        // SCM a moment to update the record before judging the outcome.
        var deadline = Environment.TickCount64 + 3000;
        while (Environment.TickCount64 < deadline && QueryService(SecuritySdkServiceName).Running)
            Thread.Sleep(200);

        var stopped = !QueryService(SecuritySdkServiceName).Running;
        var ok = disabled && stopped && remaining.Count == 0;
        return new ActionOutcome(ok, installed && disabled ? 1 : 0, killed, remaining.Count);
    }

    private static string? SecuritySdkRoot()
    {
        var image = ServiceImagePath(SecuritySdkServiceName);
        return image is null ? null : System.IO.Path.GetDirectoryName(image);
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
        {
            killed += KillUnderRoots(roots);
            Thread.Sleep(200);
        }

        var remaining = RemainingUnderRoots(roots);
        if (remaining.Count > 0)
        {
            // Some component may have been re-raised by a watcher that was
            // not visible yet. One more pass after a short pause is cheap and
            // avoids reporting "still running" for a process that is already
            // on its way out.
            killed += KillUnderRoots(roots);
            Thread.Sleep(500);
            remaining = RemainingUnderRoots(roots);
        }

        foreach (var name in remaining)
            AppLog.Error($"HONOR process {name} is still running after the kill attempts");
        return (remaining.Count == 0, killed, remaining.Count);
    }

    private static List<string> RemainingUnderRoots(List<string> roots, bool includeKept = false, bool matchKnownComponents = true)
    {
        var remaining = new List<string>();
        foreach (var (process, path) in ProcessesUnderRoots(roots, includeKept, matchKnownComponents))
        {
            using (process)
                remaining.Add($"{process.ProcessName} ({process.Id}) {path}");
        }
        return remaining;
    }

    /// <summary>
    /// All processes whose exe lies inside the installation directories. The path is
    /// returned together with the process: it gets into the log, and it later shows what
    /// exactly was closed if some hardware feature stops
    /// working.
    /// </summary>
    private static List<(Process Process, string Path)> ProcessesUnderRoots(List<string> roots, bool includeKept = false, bool matchKnownComponents = true)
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
                if (path is null)
                {
                    if (matchKnownComponents && IsKnownComponentProcess(process.ProcessName))
                        result.Add((process, "<unknown>"));
                    else
                        process.Dispose();
                    continue;
                }

                if (!IsUnder(path, roots) || (!includeKept && IsKept(path)))
                {
                    process.Dispose();
                    continue;
                }
                result.Add((process, path));
            }
            catch
            {
                // The process has exited, or its module is inaccessible without
                // rights. A known PC Manager component must still be attempted:
                // protected components are exactly the ones that would otherwise
                // survive the sweep while the UI reports success.
                if (matchKnownComponents && IsKnownComponentProcess(process.ProcessName))
                    result.Add((process, "<unknown>"));
                else
                    process.Dispose();
            }
        }
        return result;
    }

    private static bool IsKnownComponentProcess(string name)
    {
        foreach (var known in KnownComponentProcessNames)
        {
            if (string.Equals(known, name, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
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

    private static int KillUnderRoots(List<string> roots, bool includeKept = false, bool matchKnownComponents = true)
    {
        var killed = 0;
        foreach (var (process, path) in ProcessesUnderRoots(roots, includeKept, matchKnownComponents))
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
            // Entire tree, not just the parent: PC Manager components often
            // spawn helpers that would otherwise keep the tray or notification
            // centre alive after the visible process is gone. A protected child
            // can deny the tree walk even to an elevated caller; in that case
            // still terminate the process itself and let the final sweep report
            // whatever survives.
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (AggregateException)
            {
                process.Kill();
            }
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

    private static ActionOutcome EnableAll(string[] names, bool observeComponents = true)
    {
        var ok = true;
        var handled = 0;
        // GuardService starts and immediately exits; waiting for it must not
        // hold back OSD and updates, which are the services the person
        // actually notices. Start it last.
        foreach (var name in EnableOrder(names))
        {
            var installed = QueryService(name).Installed;
            // Autostart is restored before the service starts: on the verified machine
            // GuardService starts up and immediately exits, and waiting for
            // Running always times out for it, but that is not counted as a failure.
            var restored = TryRestoreAutostart(name);
            var started = TryStartService(name);
            if (installed && restored && started)
                handled++;
            if (!restored || !started)
                ok = false;
        }
        // A short observation of the component layer: MBAMainService is the
        // service that keeps the tray, decision engines and TrustCircle alive.
        // The services are already the source of truth for success; the log
        // makes it clear whether the component layer actually came back.
        if (ok && observeComponents)
            WaitForComponentProcesses();

        return new ActionOutcome(ok, handled, 0, 0);
    }

    private static List<string> EnableOrder(string[] names)
    {
        var ordered = new List<string>(names.Length);
        foreach (var name in names)
        {
            if (!IsGuardService(name))
                ordered.Add(name);
        }
        foreach (var name in names)
        {
            if (IsGuardService(name))
                ordered.Add(name);
        }
        return ordered;
    }

    private static bool IsGuardService(string name)
        => string.Equals(name, "GuardService", StringComparison.OrdinalIgnoreCase);

    private static void WaitForComponentProcesses()
    {
        var deadline = Environment.TickCount64 + 10000;
        while (Environment.TickCount64 < deadline && !IsProcessRunning(WatcherProcessName))
            Thread.Sleep(250);

        var present = new List<string>();
        foreach (var name in KnownComponentProcessNames)
        {
            if (IsProcessRunning(name))
                present.Add(name);
        }

        AppLog.Info(present.Count == 0
            ? "No HONOR component process is running after enable"
            : $"HONOR component processes after enable: {string.Join(", ", present)}");
    }

    private static bool IsProcessRunning(string name)
    {
        Process[] processes;
        try
        {
            processes = Process.GetProcessesByName(name);
        }
        catch
        {
            return false;
        }

        try
        {
            return processes.Length > 0;
        }
        finally
        {
            foreach (var process in processes)
                process.Dispose();
        }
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
                // GuardService exits on its own almost immediately; a long
                // wait here used to add ten seconds to every re-enable.
                service.WaitForStatus(
                    System.ServiceProcess.ServiceControllerStatus.Running,
                    TimeSpan.FromSeconds(IsGuardService(name) ? 2 : 10));
            }
            AppLog.Info($"HONOR service started: {name}");
            return true;
        }
        catch (System.ServiceProcess.TimeoutException)
        {
            // GuardService is a special case: on the verified machine it starts
            // and immediately exits, so waiting for Running always times out.
            // For MBAMainService, OSD and updates a timeout means they did not
            // come up and the caller must see the failure.
            if (IsGuardService(name)
                || string.Equals(name, SecuritySdkServiceName, StringComparison.OrdinalIgnoreCase))
            {
                // GuardService exits immediately by design; the QiAnXin SDK is
                // known to take longer than the wait on some installations and
                // is a separate, explicitly chosen switch. Neither should turn
                // a slow start into a hard failure of the core services.
                AppLog.Info($"HONOR service {name} did not reach Running in time; autostart is restored");
                return true;
            }

            AppLog.Error($"HONOR service {name} did not reach Running in time");
            return false;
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
        var state = CaptureStartState(name);
        if (state is null)
        {
            // No service key means there is no autostart to turn off either.
            AppLog.Info($"HONOR service {name} is not installed; nothing to disable");
            return true;
        }

        // Save before the change: if the service was already disabled by an
        // older build and no record exists yet, CaptureStartState supplies the
        // automatic default so a later enable still has something to restore.
        SaveStartState(name, state.Value);
        return TrySetServiceStartType(name, ServiceDisabled, false);
    }

    private static bool TryRestoreAutostart(string name)
    {
        var states = ReadSavedStartStates();
        var state = states.TryGetValue(name, out var saved)
            ? saved
            : new ServiceStartState(ServiceAutoStart, false);

        // Never restore a service into the Disabled state: a missing or
        // malformed record must fall back to the usual Automatic.
        if (state.StartType == ServiceDisabled)
            state = new ServiceStartState(ServiceAutoStart, false);

        return TrySetServiceStartType(name, state.StartType, state.DelayedAutostart);
    }

    /// <summary>
    /// Changes the start type through the SCM, not through the registry.
    /// <c>ChangeServiceConfig</c> updates the running SCM's service record
    /// immediately, so the following <c>Start</c> is accepted in the same
    /// session; a direct registry write leaves the SCM with the old
    /// Disabled state and the start fails with 1058.
    /// </summary>
    private static bool TrySetServiceStartType(string name, uint startType, bool delayedAutostart)
    {
        var scManager = IntPtr.Zero;
        var service = IntPtr.Zero;
        try
        {
            scManager = OpenSCManager(null, null, ScManagerConnect);
            if (scManager == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error());

            service = OpenService(scManager, name, ServiceQueryConfig | ServiceChangeConfig);
            if (service == IntPtr.Zero)
            {
                var error = Marshal.GetLastWin32Error();
                if (error == ErrorServiceDoesNotExist)
                {
                    AppLog.Info($"HONOR service {name} is not installed; nothing to change");
                    return true;
                }
                throw new Win32Exception(error);
            }

            if (!ChangeServiceConfig(service, ServiceNoChange, startType, ServiceNoChange,
                    null, null, IntPtr.Zero, null, null, null, null))
                throw new Win32Exception(Marshal.GetLastWin32Error());

            if (startType == ServiceAutoStart)
            {
                var info = new ServiceDelayedAutoStartInfo
                {
                    DelayedAutostart = delayedAutostart ? 1 : 0
                };
                if (!ChangeServiceConfig2(service, ServiceConfigDelayedAutoStartInfo, ref info))
                {
                    // The start type is already right; delayed autostart is a
                    // scheduling detail, not a reason to declare the whole
                    // restore failed.
                    AppLog.Error($"Could not set delayed autostart for HONOR service {name}",
                        new Win32Exception(Marshal.GetLastWin32Error()));
                }
            }

            return true;
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not set start type of HONOR service {name}", exception);
            return false;
        }
        finally
        {
            if (service != IntPtr.Zero)
                CloseServiceHandle(service);
            if (scManager != IntPtr.Zero)
                CloseServiceHandle(scManager);
        }
    }

    /// <summary>
    /// Start state before disabling. null - the service key does not exist.
    /// If the service is already Disabled and a previous capture exists, that
    /// capture wins: it holds the installation's original value, not 4.
    /// </summary>
    private static ServiceStartState? CaptureStartState(string name)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Services\" + name);
            if (key?.GetValue("Start") is not int start)
                return null;

            if (start == (int)ServiceDisabled)
            {
                var saved = ReadSavedStartStates();
                return saved.TryGetValue(name, out var state)
                    ? state
                    : new ServiceStartState(ServiceAutoStart, false);
            }

            if (start is < 0 or > 4)
                return new ServiceStartState(ServiceAutoStart, false);

            var delayed = (key.GetValue("DelayedAutostart") as int? ?? 0) != 0;
            return new ServiceStartState((uint)start, delayed);
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not read the start state of HONOR service {name}", exception);
            return null;
        }
    }

    private static Dictionary<string, ServiceStartState> ReadSavedStartStates()
    {
        var result = new Dictionary<string, ServiceStartState>(StringComparer.OrdinalIgnoreCase);
        var raw = HardwareSettings.HonorServiceStartState;
        if (string.IsNullOrWhiteSpace(raw))
            return result;

        foreach (var entry in raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var separator = entry.IndexOf('=');
            if (separator <= 0)
                continue;

            var values = entry[(separator + 1)..].Split(',');
            if (values.Length != 2 || !uint.TryParse(values[0], out var start))
                continue;

            result[entry[..separator]] = new ServiceStartState(start, values[1] == "1");
        }
        return result;
    }

    private static void SaveStartState(string name, ServiceStartState state)
    {
        var states = ReadSavedStartStates();
        states[name] = state;

        var builder = new StringBuilder();
        foreach (var (serviceName, serviceState) in states)
        {
            if (builder.Length > 0)
                builder.Append(';');
            builder.Append(serviceName)
                .Append('=')
                .Append(serviceState.StartType)
                .Append(',')
                .Append(serviceState.DelayedAutostart ? '1' : '0');
        }
        HardwareSettings.HonorServiceStartState = builder.ToString();
    }
}
