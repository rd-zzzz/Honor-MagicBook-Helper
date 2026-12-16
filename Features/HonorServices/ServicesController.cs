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
/// The bundled QiAnXin protection (QAXDefender.SDK and its companion QaxEngManager
/// engine service) is kept separate: it is a real protection component rather than
/// a tray/OSD one, so disabling it is a standalone, explicit action that is not
/// part of the main "disable/enable HONOR services" pair.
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
            if (parts is not { Length: >= 5 }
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
        ["MBAMainService", "GuardService", "OSDServer", "HnUpdateService", "HunterCampService"];

    // QaxEngManager (...\qianxin\ifl\QaxEngManager.exe) ships alongside QAXDefender.SDK
    // as part of the bundled HONOR QiAnXin protection ("qaxry") and keeps running as an
    // unstoppable LocalSystem service unless both are managed together.
    private static readonly string[] SecurityServiceNames =
        ["QAXDefender.SDK", "QaxEngManager"];

    // SCM access rights and start types from winsvc.h. The start type must be
    // changed through ChangeServiceConfig rather than by writing the Start
    // registry value: the running SCM keeps its own copy of the service record,
    // and a direct registry write does not update it. That is exactly what made
    // "re-enable" fail with ERROR_SERVICE_DISABLED (1058) even though the
    // registry already said Automatic.
    private const uint ScManagerConnect = 0x0001;
    private const uint ServiceQueryConfig = 0x0001;
    private const uint ServiceChangeConfig = 0x0002;
    private const uint ServiceQueryStatus = 0x0004;
    private const uint ServiceNoChange = 0xFFFFFFFF;
    private const uint ServiceAutoStart = 0x00000002;
    private const uint ServiceDisabled = 0x00000004;
    private const uint ServiceConfigDelayedAutoStartInfo = 3;
    private const uint ServiceAcceptStop = 0x00000001;
    private const int ScStatusProcessInfo = 0;
    private const uint Th32csSnapProcess = 0x00000002;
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

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatusProcess
    {
        internal uint ServiceType;
        internal uint CurrentState;
        internal uint ControlsAccepted;
        internal uint Win32ExitCode;
        internal uint ServiceSpecificExitCode;
        internal uint CheckPoint;
        internal uint WaitHint;
        internal int ProcessId;
        internal uint ServiceFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct ProcessEntry32
    {
        internal uint Size;
        internal uint Usage;
        internal int ProcessId;
        internal IntPtr DefaultHeapId;
        internal uint ModuleId;
        internal uint Threads;
        internal int ParentProcessId;
        internal int PriorityClassBase;
        internal uint Flags;
        internal fixed ushort ExeFile[260];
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
    private static partial bool QueryServiceStatusEx(
        IntPtr service, int infoLevel, out ServiceStatusProcess status, int bufferSize, out int bytesNeeded);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseServiceHandle(IntPtr handle);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

    [LibraryImport("kernel32.dll", EntryPoint = "Process32FirstW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool Process32First(IntPtr snapshot, ref ProcessEntry32 entry);

    [LibraryImport("kernel32.dll", EntryPoint = "Process32NextW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool Process32Next(IntPtr snapshot, ref ProcessEntry32 entry);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(IntPtr handle);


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
    private static List<string> InstallRoots(string[] serviceNames)
    {
        var roots = new List<string>();
        foreach (var name in serviceNames)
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
    private static string? ServiceImagePath(string name, bool requireFileExists = true)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Services\" + name);
            var parsed = ParseImagePath(key?.GetValue("ImagePath") as string);
            if (parsed is null)
                return null;
            return !requireFileExists || System.IO.File.Exists(parsed) ? parsed : null;
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not read the image path of HONOR service {name}", exception);
            return null;
        }
    }

    internal static string? ParseImagePath(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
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

        // Kernel/NT object paths such as \??\ or \SystemRoot\ cannot be passed to Directory/Path
        // checks directly; require a rooted Win32 drive or UNC path without device prefixes.
        if (!System.IO.Path.IsPathRooted(path)
            || path.StartsWith(@"\??\", StringComparison.Ordinal)
            || path.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase))
            return null;

        return path;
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

    private static readonly string[] KnownSecurityProcessNames =
    [
        "qaxdefender",
        "QAXDefenderHelper",
        "QaxEngManager",
        "BaeHelper",
        "QesSelfProtectRules",
        "trantorAgent",
        "logagent"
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
                ? EnableAll(EnableOrder(SecurityServiceNames).ToArray(), observeComponents: false)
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
        => QueryServices(CoreServiceNames);

    /// <summary>
    /// State of the QiAnXin protection services (QAXDefender.SDK and QaxEngManager), read
    /// without administrator rights so the window and self-test reflect both together.
    /// </summary>
    internal static IReadOnlyList<HonorServiceState> QuerySecurityServices()
        => QueryServices(SecurityServiceNames);

    private static IReadOnlyList<HonorServiceState> QueryServices(string[] names)
    {
        var states = new List<HonorServiceState>(names.Length);
        foreach (var name in names)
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
            // ServiceController(name) does not hit the SCM until .Status is read; only mark
            // installed after .Status succeeds so ERROR_SERVICE_DOES_NOT_EXIST (1060) stays false.
            var status = service.Status;
            installed = true;
            running = status is System.ServiceProcess.ServiceControllerStatus.Running
                or System.ServiceProcess.ServiceControllerStatus.StartPending;
        }
        catch (Exception exception) when (IsServiceMissing(exception))
        {
        }
        catch (Exception)
        {
            // Fall through to the registry Start check when the SCM query itself fails.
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

    private const uint ServiceStateStartPending = 2;
    private const uint ServiceStateRunning = 4;

    private static ActionOutcome DisableAll(string[] names)
    {
        var installedByName = new Dictionary<string, bool>(names.Length, StringComparer.OrdinalIgnoreCase);
        var installedCount = 0;
        foreach (var name in names)
        {
            var installed = QueryService(name).Installed;
            installedByName[name] = installed;
            if (installed)
                installedCount++;
        }

        // Capture install roots before altering service state, in case registry queries fail later.
        var roots = InstallRoots(names);
        if (installedCount == 0 && roots.Count == 0 && !AnyProcessRunning(KnownComponentProcessNames))
            return new ActionOutcome(true, 0, 0, 0);

        // Disable autostart for all target services BEFORE stopping any of them:
        // ChangeServiceConfig(DISABLED) does not prevent stopping a running service,
        // and immediately blocks SCM failure-recovery restarts or watchdogs from calling StartService.
        var disabledByName = new Dictionary<string, bool>(names.Length, StringComparer.OrdinalIgnoreCase);
        foreach (var name in names)
            disabledByName[name] = TryDisableAutostart(name);

        var protectedIds = CollectProtectedProcessIds();
        var killedDuringStop = 0;
        foreach (var name in names)
        {
            TryStopService(name);
            // Once MBAMainService stops, kill MBAProcessWatcher right away so it does not keep
            // respawning companion components while the remaining services wind down.
            if (string.Equals(name, "MBAMainService", StringComparison.OrdinalIgnoreCase))
                killedDuringStop += KillProcesses(WatcherProcessName, protectedIds);
        }

        var (processesOk, killedLeftover, remaining) = StopLeftoverProcesses(roots, protectedIds, installedCount);
        var handled = 0;
        var allDisabled = true;
        var allStopped = true;
        foreach (var name in names)
        {
            var disabled = disabledByName[name];
            var stopped = !QueryService(name).Running;
            if (!disabled)
                allDisabled = false;
            if (!stopped)
                allStopped = false;
            if (installedByName[name] && disabled && stopped)
                handled++;
        }

        return new ActionOutcome(allDisabled && allStopped && processesOk, handled, killedDuringStop + killedLeftover, remaining);
    }

    /// <summary>
    /// QiAnXin protection ships as QAXDefender.SDK paired with QaxEngManager, both of
    /// which report NOT_STOPPABLE through the SCM. Disabling uses only their own service
    /// roots and SCM PIDs so the rest of PC Manager is never swept.
    /// </summary>
    private static ActionOutcome DisableSecuritySdk()
    {
        var installedByName = new Dictionary<string, bool>(SecurityServiceNames.Length, StringComparer.OrdinalIgnoreCase);
        var installedCount = 0;
        foreach (var name in SecurityServiceNames)
        {
            var installed = QueryService(name).Installed;
            installedByName[name] = installed;
            if (installed)
                installedCount++;
        }

        if (installedCount == 0 && !AnyProcessRunning(KnownSecurityProcessNames))
            return new ActionOutcome(true, 0, 0, 0);

        var disabledByName = new Dictionary<string, bool>(SecurityServiceNames.Length, StringComparer.OrdinalIgnoreCase);
        var roots = new List<string>();
        var targetPids = new HashSet<int>();
        foreach (var name in SecurityServiceNames)
        {
            disabledByName[name] = TryDisableAutostart(name);
            var (running, acceptsStop, pid) = QueryServiceRuntime(name);
            if (pid > 0)
                targetPids.Add(pid);

            var dir = SecurityServiceDirectory(name);
            if (dir is not null && !roots.Contains(dir, StringComparer.OrdinalIgnoreCase))
                roots.Add(dir);

            if (running && acceptsStop)
                TryStopService(name);
        }

        foreach (var name in SecurityServiceNames)
        {
            var (_, _, pid) = QueryServiceRuntime(name);
            if (pid > 0)
                targetPids.Add(pid);
        }

        var killed = 0;
        var remaining = new List<string>();
        if (roots.Count > 0 || targetPids.Count > 0 || AnyProcessRunning(KnownSecurityProcessNames))
        {
            killed += KillMatching(roots, includeKept: true, KnownSecurityProcessNames, targetPids);
            Thread.Sleep(500);
            RefreshSecurityPids(targetPids);
            remaining = RemainingMatching(roots, includeKept: true, KnownSecurityProcessNames, targetPids);
            if (remaining.Count > 0 || AnyServiceRunning(SecurityServiceNames))
            {
                killed += KillMatching(roots, includeKept: true, KnownSecurityProcessNames, targetPids);
                Thread.Sleep(500);
                RefreshSecurityPids(targetPids);
                remaining = RemainingMatching(roots, includeKept: true, KnownSecurityProcessNames, targetPids);
            }
        }

        // The service only reaches Stopped after its process is gone; give the
        // SCM a moment to update the record before judging the outcome.
        var deadline = Environment.TickCount64 + 3000;
        while (Environment.TickCount64 < deadline && AnyServiceRunning(SecurityServiceNames))
            Thread.Sleep(200);

        foreach (var item in remaining)
            AppLog.Error($"QiAnXin process {item} is still running after the kill attempts");

        var handled = 0;
        var allOk = true;
        foreach (var name in SecurityServiceNames)
        {
            var disabled = disabledByName[name];
            var stopped = !QueryService(name).Running;
            if (!disabled || !stopped)
                allOk = false;
            if (installedByName[name] && disabled && stopped)
                handled++;
        }

        var ok = allOk && remaining.Count == 0;
        return new ActionOutcome(ok, handled, killed, remaining.Count);
    }

    private static void RefreshSecurityPids(HashSet<int> targetPids)
    {
        foreach (var name in SecurityServiceNames)
        {
            var (_, _, pid) = QueryServiceRuntime(name);
            if (pid > 0)
                targetPids.Add(pid);
        }
    }

    private static bool AnyServiceRunning(string[] names)
    {
        foreach (var name in names)
        {
            if (QueryService(name).Running)
                return true;
        }
        return false;
    }

    private static bool AnyProcessRunning(string[] names)
    {
        foreach (var name in names)
        {
            if (IsProcessRunning(name))
                return true;
        }
        return false;
    }

    private static string? SecurityServiceDirectory(string name)
    {
        var image = ServiceImagePath(name, requireFileExists: false);
        var directory = image is null ? null : System.IO.Path.GetDirectoryName(image);
        return !string.IsNullOrEmpty(directory) && System.IO.Directory.Exists(directory)
            ? directory
            : null;
    }

    private static (bool Ok, int Killed, int Remaining) StopLeftoverProcesses(
        List<string> roots, HashSet<int> protectedIds, int installedCoreCount)
    {
        // The watchdogs bring killed neighbours back up, so they go down first.
        var killed = KillProcesses(WatcherProcessName, protectedIds);
        killed += KillProcesses("HnServiceMonitor", protectedIds);
        Thread.Sleep(300);

        if (roots.Count == 0)
        {
            if (installedCoreCount == 0 && !AnyProcessRunning(KnownComponentProcessNames))
                return (true, killed, 0);

            // Services exist or components are running without a root to enumerate:
            // an honest failure is better than claiming success.
            AppLog.Error("Could not determine the HONOR installation directories");
            return (false, killed, -1);
        }
        AppLog.Info($"HONOR installation directories: {string.Join("; ", roots)}");

        for (var pass = 0; pass < 2; pass++)
        {
            killed += KillMatching(roots, includeKept: false, KnownComponentProcessNames, fallbackIds: null, protectedIds);
            Thread.Sleep(200);
        }

        var remaining = RemainingMatching(roots, includeKept: false, KnownComponentProcessNames, fallbackIds: null);
        if (remaining.Count > 0)
        {
            // Some component may have been re-raised by a watcher that was
            // not visible yet. One more pass after a short pause is cheap and
            // avoids reporting "still running" for a process that is already
            // on its way out.
            killed += KillMatching(roots, includeKept: false, KnownComponentProcessNames, fallbackIds: null, protectedIds);
            Thread.Sleep(500);
            remaining = RemainingMatching(roots, includeKept: false, KnownComponentProcessNames, fallbackIds: null);
        }

        foreach (var name in remaining)
            AppLog.Error($"HONOR process {name} is still running after the kill attempts");
        return (remaining.Count == 0, killed, remaining.Count);
    }

    private static List<string> RemainingMatching(
        List<string> roots, bool includeKept, string[] fallbackNames, HashSet<int>? fallbackIds)
    {
        var remaining = new List<string>();
        foreach (var (process, path) in ProcessesMatching(roots, includeKept, fallbackNames, fallbackIds))
        {
            using (process)
                remaining.Add($"{process.ProcessName} ({process.Id}) {path}");
        }
        return remaining;
    }

    private static List<(Process Process, string Path)> ProcessesMatching(
        List<string> roots, bool includeKept, string[]? fallbackNames, HashSet<int>? fallbackIds)
    {
        var result = new List<(Process, string)>();
        foreach (var process in Process.GetProcesses())
        {
            if (process.Id == Environment.ProcessId)
            {
                process.Dispose();
                continue;
            }

            string? path = null;
            try
            {
                path = process.MainModule?.FileName;
            }
            catch
            {
                // The process has exited, or its module is inaccessible (for example WOW64/self-protected).
            }

            if (path is not null)
            {
                var kept = !includeKept && IsKeptProcessPath(path);
                if (!kept && (IsUnder(path, roots) || fallbackIds?.Contains(process.Id) == true))
                {
                    result.Add((process, path));
                    continue;
                }

                process.Dispose();
                continue;
            }

            if (fallbackIds?.Contains(process.Id) == true
                || (fallbackNames is not null && IsKnownName(process.ProcessName, fallbackNames)))
            {
                result.Add((process, "<unknown>"));
            }
            else
            {
                process.Dispose();
            }
        }
        return result;
    }

    private static bool IsKnownName(string name, string[] names)
    {
        foreach (var known in names)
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

    internal static bool IsKeptProcessPath(string path)
    {
        foreach (var fragment in KeptPathFragments)
        {
            if (path.Contains(fragment, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return string.Equals(System.IO.Path.GetFileName(path), "HonorMagicBookHelper.exe", StringComparison.OrdinalIgnoreCase);
    }

    private static int KillMatching(
        List<string> roots,
        bool includeKept,
        string[]? fallbackNames,
        HashSet<int>? fallbackIds,
        HashSet<int>? protectedIds = null)
    {
        var killed = 0;
        foreach (var (process, path) in ProcessesMatching(roots, includeKept, fallbackNames, fallbackIds))
        {
            using (process)
            {
                if (Kill(process, process.ProcessName, path, protectedIds))
                    killed++;
            }
        }
        return killed;
    }

    private static int KillProcesses(string name, HashSet<int>? protectedIds = null)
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
                if (Kill(process, name, path: null, protectedIds))
                    killed++;
            }
        }
        return killed;
    }

    private static bool Kill(Process process, string name, string? path = null, HashSet<int>? protectedIds = null)
    {
        var location = path is null ? string.Empty : $" {path}";
        try
        {
            var processId = process.Id;
            if (protectedIds is { Count: > 0 }
                && SubtreeContainsProtected(processId, protectedIds, out var safeDescendants))
            {
                // A kept process sits below this parent; terminate only the non-protected nodes
                // instead of entireProcessTree so KeptPathFragments cannot be bypassed.
                process.Kill();
                foreach (var childId in safeDescendants)
                    KillNonTreeById(childId);
            }
            else
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (AggregateException)
                {
                    process.Kill();
                }
            }
            var exited = process.WaitForExit(3000);
            if (exited)
                AppLog.Info($"HONOR process stopped: {name} ({processId}){location}");
            else
                // Do not count a still-running process as stopped; StopLeftoverProcesses runs another pass.
                AppLog.Info($"HONOR process {name} ({processId}) is still terminating{location}");
            return exited;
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

    private static HashSet<int> CollectProtectedProcessIds()
    {
        var protectedIds = new HashSet<int> { Environment.ProcessId };
        foreach (var name in SecurityServiceNames)
        {
            var (_, _, pid) = QueryServiceRuntime(name);
            if (pid > 0)
                protectedIds.Add(pid);
        }

        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.Id == Environment.ProcessId)
                        continue;
                    var path = process.MainModule?.FileName;
                    if (path is not null && IsKeptProcessPath(path))
                        protectedIds.Add(process.Id);
                }
                catch
                {
                }
            }
        }
        return protectedIds;
    }

    private static void KillNonTreeById(int processId)
    {
        try
        {
            using var child = Process.GetProcessById(processId);
            child.Kill();
        }
        catch
        {
        }
    }

    private static bool SubtreeContainsProtected(
        int rootId, HashSet<int> protectedIds, out List<int> safeDescendants)
    {
        safeDescendants = new List<int>();
        var childrenByParent = SnapshotProcessChildren();
        if (childrenByParent.Count == 0)
            return false;

        var hitProtected = false;
        var visited = new HashSet<int> { rootId };
        var queue = new Queue<int>();
        queue.Enqueue(rootId);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!childrenByParent.TryGetValue(current, out var children))
                continue;
            foreach (var childId in children)
            {
                if (!visited.Add(childId))
                    continue;
                if (protectedIds.Contains(childId))
                {
                    hitProtected = true;
                    continue;
                }
                safeDescendants.Add(childId);
                queue.Enqueue(childId);
            }
        }
        return hitProtected;
    }

    private static unsafe Dictionary<int, List<int>> SnapshotProcessChildren()
    {
        var map = new Dictionary<int, List<int>>();
        var snapshot = CreateToolhelp32Snapshot(Th32csSnapProcess, 0);
        if (snapshot == IntPtr.Zero || snapshot == new IntPtr(-1))
            return map;

        try
        {
            var entry = new ProcessEntry32 { Size = (uint)sizeof(ProcessEntry32) };
            if (!Process32First(snapshot, ref entry))
                return map;

            do
            {
                if (entry.ProcessId != 0 && entry.ParentProcessId != entry.ProcessId)
                {
                    if (!map.TryGetValue(entry.ParentProcessId, out var list))
                    {
                        list = new List<int>();
                        map[entry.ParentProcessId] = list;
                    }
                    list.Add(entry.ProcessId);
                }
            } while (Process32Next(snapshot, ref entry));
        }
        finally
        {
            CloseHandle(snapshot);
        }
        return map;
    }

    private static (bool Running, bool AcceptsStop, int ProcessId) QueryServiceRuntime(string name)
    {
        var scManager = IntPtr.Zero;
        var service = IntPtr.Zero;
        try
        {
            scManager = OpenSCManager(null, null, ScManagerConnect);
            if (scManager == IntPtr.Zero)
                return default;

            service = OpenService(scManager, name, ServiceQueryStatus);
            if (service == IntPtr.Zero)
                return default;

            if (!QueryServiceStatusEx(service, ScStatusProcessInfo, out var status,
                    Marshal.SizeOf<ServiceStatusProcess>(), out _))
                return default;

            var running = status.CurrentState is ServiceStateRunning or ServiceStateStartPending;
            var acceptsStop = (status.ControlsAccepted & ServiceAcceptStop) != 0;
            return (running, acceptsStop, status.ProcessId);
        }
        catch
        {
            return default;
        }
        finally
        {
            if (service != IntPtr.Zero)
                CloseServiceHandle(service);
            if (scManager != IntPtr.Zero)
                CloseServiceHandle(scManager);
        }
    }

    private static ActionOutcome EnableAll(string[] names, bool observeComponents = true)
    {
        var installedCount = 0;
        foreach (var name in names)
        {
            if (QueryService(name).Installed)
                installedCount++;
        }
        if (installedCount == 0)
            return new ActionOutcome(true, 0, 0, 0);

        var ok = true;
        var handled = 0;
        // GuardService starts and immediately exits; waiting for it must not
        // hold back OSD and updates, which are the services the person
        // actually notices. Start it last.
        foreach (var name in EnableOrder(names))
        {
            if (!QueryService(name).Installed)
                continue;

            // Autostart is restored before starting: GuardService exits immediately and
            // Manual (demand-start) services such as HunterCampService are restored without forcing boot start.
            var restored = TryRestoreAutostart(name, out var restoredStartType);
            var started = restoredStartType == ServiceAutoStart
                ? TryStartService(name)
                : restored;
            if (restored && started)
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
        // Bring QaxEngManager up before QAXDefender.SDK so the SDK sees its engine ready.
        foreach (var name in names)
        {
            if (string.Equals(name, "QaxEngManager", StringComparison.OrdinalIgnoreCase))
                ordered.Add(name);
        }
        foreach (var name in names)
        {
            if (!IsGuardService(name)
                && !string.Equals(name, "QaxEngManager", StringComparison.OrdinalIgnoreCase))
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

    private static bool IsSecurityService(string name)
        => IsKnownName(name, SecurityServiceNames);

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
            var status = service.Status;
            if (status != System.ServiceProcess.ServiceControllerStatus.Stopped)
            {
                if (status != System.ServiceProcess.ServiceControllerStatus.StopPending)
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
            var status = service.Status;
            if (status != System.ServiceProcess.ServiceControllerStatus.Running)
            {
                if (status != System.ServiceProcess.ServiceControllerStatus.StartPending)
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
            if (IsGuardService(name))
            {
                // GuardService exits immediately by design and should not mark core services failed.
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

    private static bool TryRestoreAutostart(string name, out uint restoredStartType)
    {
        var states = ReadSavedStartStates();
        if (states.TryGetValue(name, out var saved))
        {
            // Never restore a service into the Disabled state: a malformed record falls back to Automatic.
            var state = saved.StartType == ServiceDisabled
                ? new ServiceStartState(ServiceAutoStart, false)
                : saved;
            restoredStartType = state.StartType;
            return TrySetServiceStartType(name, state.StartType, state.DelayedAutostart);
        }

        // Without a saved capture, preserve an existing non-disabled start type (e.g. Manual)
        // instead of overwriting it with Automatic.
        var current = ReadRegistryStartState(name);
        if (current is { } existing && existing.StartType != ServiceDisabled)
        {
            restoredStartType = existing.StartType;
            return true;
        }

        restoredStartType = ServiceAutoStart;
        return TrySetServiceStartType(name, ServiceAutoStart, false);
    }

    private static ServiceStartState? ReadRegistryStartState(string name)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Services\" + name);
            if (key?.GetValue("Start") is not int start || start is < 0 or > 4)
                return null;

            var delayed = (key.GetValue("DelayedAutostart") as int? ?? 0) != 0;
            return new ServiceStartState((uint)start, delayed);
        }
        catch (Exception)
        {
            return null;
        }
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
