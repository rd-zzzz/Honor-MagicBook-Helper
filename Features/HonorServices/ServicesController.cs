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
        string? Error,
        int Kept = 0,
        int External = 0)
    {
        internal string Serialize() => string.Join('|',
            Timestamp.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
            Target,
            Enabled ? 1 : 0,
            Services,
            ProcessesStopped,
            ProcessesRemaining,
            Sanitize(Error),
            Kept,
            External);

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
                parts.Length > 6 && parts[6].Length > 0 ? parts[6] : null,
                parts.Length > 7 && int.TryParse(parts[7], out var kept) ? kept : 0,
                parts.Length > 8 && int.TryParse(parts[8], out var external) ? external : 0);
            return true;
        }

        private static string Sanitize(string? text)
            => text is null ? string.Empty : text.Replace('|', '/').ReplaceLineEndings(" ");
    }

    /// <summary>Summary of a single service for verifying the result without administrator rights.</summary>
    internal readonly record struct HonorServiceState(string Name, bool Installed, bool Running, bool AutostartDisabled);

    private readonly record struct ActionOutcome(bool Ok, int Services, int ProcessesStopped, int ProcessesRemaining, int Kept = 0, int External = 0);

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
    private const uint ServiceDemandStart = 0x00000003;
    private const uint ServiceDisabled = 0x00000004;
    private const uint ServiceConfigDelayedAutoStartInfo = 3;
    private const uint ServiceAcceptStop = 0x00000001;
    private const int ScStatusProcessInfo = 0;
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
                ? EnableAll(EnableOrder(SecurityServiceNames).ToArray(), observeComponents: false, isSecurity: true)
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
            outcome.ProcessesStopped, outcome.ProcessesRemaining, error, outcome.Kept, outcome.External).Serialize();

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
            disabledByName[name] = TryDisableAutostart(name, isSecurity: false);

        var protectedIds = CollectProtectedProcessIds();
        var killedDuringStop = 0;
        var stopOkByName = new Dictionary<string, bool>(names.Length, StringComparer.OrdinalIgnoreCase);
        foreach (var name in names)
        {
            stopOkByName[name] = TryStopService(name);
            // Once MBAMainService stops, kill MBAProcessWatcher right away so it does not keep
            // respawning companion components while the remaining services wind down.
            if (string.Equals(name, "MBAMainService", StringComparison.OrdinalIgnoreCase))
                killedDuringStop += KillProcesses(WatcherProcessName, protectedIds);
        }

        var (processesOk, killedLeftover, remaining) = StopLeftoverProcesses(roots, protectedIds, installedCount);
        // SV-F02: give SCM a bounded moment to leave STOP_PENDING after leftover processes are gone
        // before deciding whether a slow service truly settled at Stopped.
        WaitForServicesStopped(names, 3000);
        if (remaining >= 0 && roots.Count > 0)
        {
            remaining = RemainingMatching(roots, false, KnownComponentProcessNames, null).Count;
            processesOk = remaining == 0;
        }
        var handled = 0;
        var allDisabled = true;
        var allStopped = true;
        foreach (var name in names)
        {
            var disabled = disabledByName[name];
            var (queryOk, status) = QueryServiceStopStatus(name);
            var stopped = IsServiceSettledStopped(queryOk, status);
            if (!stopped)
            {
                AppLog.Error($"HONOR service {name} did not reach Stopped (queryOk={queryOk}, status={status}, stopReturned={stopOkByName[name]})");
                allStopped = false;
            }
            if (!disabled)
                allDisabled = false;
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
        var targetPids = new Dictionary<int, DateTime?>();
        foreach (var name in SecurityServiceNames)
        {
            disabledByName[name] = TryDisableAutostart(name, isSecurity: true);
            var (running, acceptsStop, pid) = QueryServiceRuntime(name);
            if (pid > 0)
                targetPids[pid] = TryGetProcessStartTimeUtc(pid);

            var dir = SecurityServiceDirectory(name);
            if (dir is not null && !roots.Contains(dir, StringComparer.OrdinalIgnoreCase))
                roots.Add(dir);

            if (running && acceptsStop)
                _ = TryStopService(name);
        }

        RefreshSecurityPids(targetPids);

        var killed = 0;
        var remaining = new List<string>();
        if (roots.Count > 0 || targetPids.Count > 0 || AnyProcessRunning(KnownSecurityProcessNames))
        {
            killed += KillMatching(roots, includeKept: true, KnownSecurityProcessNames, targetPids);
            Thread.Sleep(500);
            RefreshSecurityPids(targetPids);
            remaining = RemainingMatching(roots, includeKept: true, KnownSecurityProcessNames, targetPids);
            if (remaining.Count > 0 || AnyServiceNotStopped(SecurityServiceNames))
            {
                killed += KillMatching(roots, includeKept: true, KnownSecurityProcessNames, targetPids);
                Thread.Sleep(500);
                RefreshSecurityPids(targetPids);
                remaining = RemainingMatching(roots, includeKept: true, KnownSecurityProcessNames, targetPids);
            }
        }

        // The service only reaches Stopped after its process is gone; give the
        // SCM a moment to update the record before judging the outcome.
        WaitForServicesStopped(SecurityServiceNames, 3000);
        remaining = RemainingMatching(roots, true, KnownSecurityProcessNames, targetPids);
        // A name alone is insufficient to terminate a process. Report uncertainty
        // instead of claiming the component is absent when ownership is unknown.
        if (remaining.Count == 0 && AnyProcessRunning(KnownSecurityProcessNames))
            remaining.Add("unverified process identity");

        foreach (var item in remaining)
            AppLog.Error($"QiAnXin process {item} is still running after the kill attempts");

        var handled = 0;
        var allOk = true;
        foreach (var name in SecurityServiceNames)
        {
            var disabled = disabledByName[name];
            var (queryOk, status) = QueryServiceStopStatus(name);
            var stopped = IsServiceSettledStopped(queryOk, status);
            if (!stopped)
                AppLog.Error($"QiAnXin service {name} did not reach Stopped (queryOk={queryOk}, status={status})");
            if (!disabled || !stopped)
                allOk = false;
            if (installedByName[name] && disabled && stopped)
                handled++;
        }

        var ok = allOk && remaining.Count == 0;
        return new ActionOutcome(ok, handled, killed, remaining.Count);
    }

    internal static bool IsServiceSettledStopped(bool queryOk, System.ServiceProcess.ServiceControllerStatus? status)
        => queryOk && (status is null || status == System.ServiceProcess.ServiceControllerStatus.Stopped);

    private static (bool Ok, System.ServiceProcess.ServiceControllerStatus? Status) QueryServiceStopStatus(string name)
    {
        try
        {
            using var service = new System.ServiceProcess.ServiceController(name);
            return (true, service.Status);
        }
        catch (Exception exception) when (IsServiceMissing(exception))
        {
            return (true, null);
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not query status of HONOR service {name}", exception);
            return (false, null);
        }
    }

    private static void WaitForServicesStopped(string[] names, int timeoutMs)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline && AnyServiceNotStopped(names))
            Thread.Sleep(200);
    }

    private static bool AnyServiceNotStopped(string[] names)
    {
        foreach (var name in names)
        {
            var (queryOk, status) = QueryServiceStopStatus(name);
            if (!IsServiceSettledStopped(queryOk, status))
                return true;
        }
        return false;
    }

    private static void RefreshSecurityPids(Dictionary<int, DateTime?> targetPids)
    {
        var current = new Dictionary<int, DateTime?>();
        foreach (var name in SecurityServiceNames)
        {
            var (_, _, pid) = QueryServiceRuntime(name);
            if (pid <= 0)
                continue;

            current[pid] = targetPids.TryGetValue(pid, out var existing)
                ? existing
                : TryGetProcessStartTimeUtc(pid);
        }

        targetPids.Clear();
        foreach (var (pid, start) in current)
            targetPids[pid] = start;
    }

    private static DateTime? TryGetProcessStartTimeUtc(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return TryGetProcessStartTimeUtc(process);
        }
        catch
        {
            return null;
        }
    }

    private static DateTime? TryGetProcessStartTimeUtc(Process process)
    {
        try
        {
            return process.StartTime.ToUniversalTime();
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Verifies that a fallback SCM PID still refers to the same process (matching captured
    /// start time when both are readable, or falling back to install root / known QiAnXin name)
    /// so PID reuse cannot kill an unrelated process or count it as remaining.
    /// </summary>
    internal static bool IsFallbackPidMatch(
        int processId,
        DateTime? processStartTimeUtc,
        string? processName,
        string? processPath,
        IReadOnlyDictionary<int, DateTime?>? fallbackPids,
        string[]? fallbackNames,
        IReadOnlyList<string> roots)
    {
        if (fallbackPids is null || !fallbackPids.TryGetValue(processId, out var capturedStart))
            return false;

        if (capturedStart.HasValue && processStartTimeUtc.HasValue)
            return capturedStart.Value == processStartTimeUtc.Value;

        if (processPath is not null && IsUnder(processPath, roots))
            return true;

        return processName is not null && fallbackNames is not null && IsKnownName(processName, fallbackNames);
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
        List<string> roots, bool includeKept, string[] fallbackNames, IReadOnlyDictionary<int, DateTime?>? fallbackIds)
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
        List<string> roots, bool includeKept, string[]? fallbackNames, IReadOnlyDictionary<int, DateTime?>? fallbackIds)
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

            var startTimeUtc = fallbackIds is not null ? TryGetProcessStartTimeUtc(process) : null;
            var fallbackMatch = IsFallbackPidMatch(
                process.Id, startTimeUtc, process.ProcessName, path, fallbackIds, fallbackNames, roots);

            if (path is not null)
            {
                var kept = !includeKept && IsKeptProcessPath(path);
                // With no install roots and no captured service PID, a readable known
                // process name is the only ownership hint left; do not ignore it just
                // because its binary path is readable.
                var knownNameOnly = roots.Count == 0
                    && (fallbackIds is null || fallbackIds.Count == 0)
                    && fallbackNames is not null
                    && IsKnownName(process.ProcessName, fallbackNames);
                if (!kept && (IsUnder(path, roots) || fallbackMatch || knownNameOnly))
                {
                    result.Add((process, path));
                    continue;
                }

                process.Dispose();
                continue;
            }

            if (fallbackMatch || (fallbackNames is not null && IsKnownName(process.ProcessName, fallbackNames)))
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

    private static bool IsUnder(string path, IReadOnlyList<string> roots)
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
        IReadOnlyDictionary<int, DateTime?>? fallbackIds,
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
            if (processId == Environment.ProcessId || protectedIds?.Contains(processId) == true)
                return false;

            // Terminate only the matched HONOR process itself, never the entire process tree:
            // StopLeftoverProcesses sweeps HONOR roots across multiple passes, while entireProcessTree
            // would also terminate unrelated user apps (such as a browser) opened from PC Manager.
            process.Kill();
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

    private static ActionOutcome EnableAll(string[] names, bool observeComponents = true, bool isSecurity = false)
    {
        var installedCount = 0;
        foreach (var name in names)
        {
            if (QueryService(name).Installed)
                installedCount++;
        }
        if (installedCount == 0)
        {
            // Nothing left to restore; drop stale helper ownership so a future manual
            // disable after reinstalling the component is treated as the person's choice.
            ClearHelperOwnership(names, isSecurity);
            return new ActionOutcome(true, 0, 0, 0);
        }

        var ok = true;
        var handled = 0;
        var kept = 0;
        var external = 0;
        var restoreFailed = false;
        var succeeded = new List<string>(names.Length);
        // Convert a legacy group-only latch before touching records so removing restored
        // names does not leave the remaining failure relying on the old group fallback.
        EnsureChangedByHelperNames(isSecurity);
        var runnableCount = 0;
        var disabledCount = 0;
        var anyHelperOwned = false;
        foreach (var name in names)
        {
            if (!QueryService(name).Installed || IsServiceBinaryMissing(name))
                continue;

            runnableCount++;
            if (ReadRegistryStartState(name)?.StartType == ServiceDisabled)
                disabledCount++;
            if (IsServiceChangedByHelper(name, isSecurity))
                anyHelperOwned = true;
        }
        var forceFallback = ShouldFallbackRestoreDisabledGroup(runnableCount, disabledCount, anyHelperOwned);
        // GuardService starts and immediately exits; waiting for it must not
        // hold back OSD and updates, which are the services the person
        // actually notices. Start it last.
        foreach (var name in EnableOrder(names))
        {
            if (!QueryService(name).Installed)
            {
                succeeded.Add(name);
                continue;
            }

            // Autostart is restored before starting: GuardService exits immediately and
            // Manual (demand-start) services such as HunterCampService are restored without forcing boot start.
            // Uninstalled leftovers (SCM record present, ImagePath binary deleted) are
            // skipped instead of re-enabling Auto start or failing the whole restore.
            if (IsServiceBinaryMissing(name))
            {
                AppLog.Info($"HONOR service {name} binary is missing; skipping restore");
                succeeded.Add(name);
                continue;
            }

            var helperOwned = IsServiceChangedByHelper(name, isSecurity);
            uint restoredStartType;
            RestoreOutcome restore;
            if (forceFallback)
            {
                restore = TryFallbackRestoreAutostart(name, out restoredStartType);
                AppLog.Info(
                    $"HONOR service {name} had no helper ownership record; falling back to Start={restoredStartType} on explicit re-enable");
            }
            else
            {
                restore = TryRestoreAutostart(name, helperOwned, out restoredStartType);
            }
            if (restore == RestoreOutcome.LeftDisabled)
            {
                // Left disabled because it was already disabled before the helper changed this
                // service. Counted apart so the page does not call it "not installed".
                kept++;
                succeeded.Add(name);
                AppLog.Info($"HONOR service {name} stays disabled: it was disabled before the helper changed it");
                continue;
            }

            if (restore == RestoreOutcome.LeftExternal)
            {
                // Left untouched because the service is no longer disabled outside the helper.
                external++;
                succeeded.Add(name);
                AppLog.Info($"HONOR service {name} is left as set outside the helper (Start={restoredStartType})");
                continue;
            }

            if (restore == RestoreOutcome.Restored)
                succeeded.Add(name);
            else
                restoreFailed = true;
            var restored = restore == RestoreOutcome.Restored;
            var started = restoredStartType == ServiceAutoStart
                ? TryStartService(name)
                : restored;
            if (restored && started)
                handled++;
            if (!restored || !started)
                ok = false;
        }

        // A service whose start type was restored (or intentionally skipped) no longer
        // belongs to the helper: removing its record now means a later manual disable is
        // never mistaken for the old pre-disable value. Failed restores keep both marker
        // and saved record for a retry.
        if (succeeded.Count > 0)
        {
            RemoveHelperChangedNames(succeeded, isSecurity);
            HardwareSettings.HonorServiceStartState =
                RemoveSavedStartStates(HardwareSettings.HonorServiceStartState, succeeded);
        }
        if (!restoreFailed)
        {
            SetDisabledByHelper(isSecurity, false);
            WriteChangedByHelperNames(isSecurity, null);
        }

        // A short observation of the component layer: MBAMainService is the
        // service that keeps the tray, decision engines and TrustCircle alive.
        // The services are already the source of truth for success; the log
        // makes it clear whether the component layer actually came back.
        if (ok && observeComponents && handled > 0)
            WaitForComponentProcesses();

        return new ActionOutcome(ok, handled, 0, 0, kept, external);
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
        catch (Exception exception) when (IsServiceMissing(exception) || IsServiceBinaryMissingError(exception))
        {
            AppLog.Info($"HONOR service {name} is not installed or its binary is missing; nothing to start");
            return true;
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not start HONOR service {name}", exception);
            return false;
        }
    }

    private static bool IsServiceBinaryMissing(string name)
    {
        var path = ServiceImagePath(name, requireFileExists: false);
        return path is not null && !System.IO.File.Exists(path);
    }

    /// <summary>ERROR_SERVICE_DOES_NOT_EXIST (1060): the service is not present on this machine.</summary>
    private static bool IsServiceMissing(Exception exception)
        => exception is System.ComponentModel.Win32Exception { NativeErrorCode: 1060 }
            || exception.InnerException is System.ComponentModel.Win32Exception { NativeErrorCode: 1060 };

    /// <summary>ERROR_FILE_NOT_FOUND (2) / ERROR_PATH_NOT_FOUND (3): orphaned SCM entry whose executable was removed.</summary>
    private static bool IsServiceBinaryMissingError(Exception exception)
        => exception is System.ComponentModel.Win32Exception { NativeErrorCode: 2 or 3 }
            || exception.InnerException is System.ComponentModel.Win32Exception { NativeErrorCode: 2 or 3 };

    private enum StartStateReadStatus
    {
        Missing,
        ReadError,
        Captured
    }

    private readonly record struct StartStateReadResult(StartStateReadStatus Status, ServiceStartState? State);

    private static void SetDisabledByHelper(bool isSecurity, bool value)
    {
        if (isSecurity)
            HardwareSettings.HonorSecurityServicesDisabledByHelper = value;
        else
            HardwareSettings.HonorCoreServicesDisabledByHelper = value;
    }

    private static string? ReadChangedByHelperNames(bool isSecurity)
        => isSecurity
            ? HardwareSettings.HonorSecurityServicesChangedByHelper
            : HardwareSettings.HonorCoreServicesChangedByHelper;

    private static void WriteChangedByHelperNames(bool isSecurity, string? value)
    {
        if (isSecurity)
            HardwareSettings.HonorSecurityServicesChangedByHelper = value;
        else
            HardwareSettings.HonorCoreServicesChangedByHelper = value;
    }

    private static bool IsServiceChangedByHelper(string name, bool isSecurity)
    {
        EnsureChangedByHelperNames(isSecurity);
        return ContainsHelperChangedName(ReadChangedByHelperNames(isSecurity), name);
    }

    internal static bool ShouldMarkHelperChanged(uint capturedStartType)
        => capturedStartType != ServiceDisabled;

    /// <summary>
    /// Selects legacy changed names only when every installed service in the group is
    /// currently disabled, the one state an interrupted legacy group disable leaves.
    /// Otherwise old saved non-disabled records are stale from a completed restore and
    /// must not make a manually disabled service helper-owned again.
    /// </summary>
    internal static string SelectLegacyHelperChangedNames(
        IEnumerable<string> savedNonDisabledNames,
        IReadOnlyCollection<string> installedNames,
        IReadOnlyDictionary<string, uint?> currentStartTypes)
    {
        var installed = new HashSet<string>(installedNames, StringComparer.OrdinalIgnoreCase);
        if (installed.Count == 0)
            return string.Empty;

        var starts = new Dictionary<string, uint?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, start) in currentStartTypes)
            starts[name] = start;
        foreach (var name in installed)
        {
            if (!starts.TryGetValue(name, out var start) || start != ServiceDisabled)
                return string.Empty;
        }

        return string.Join(';', savedNonDisabledNames
            .Where(installed.Contains)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase));
    }

    internal static bool ContainsHelperChangedName(string? recordedNames, string name)
        => !string.IsNullOrEmpty(recordedNames)
            && recordedNames.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Contains(name, StringComparer.OrdinalIgnoreCase);

    internal static string? AddHelperChangedName(string? recordedNames, string name)
    {
        var names = new HashSet<string>(
            (recordedNames ?? string.Empty).Split(';',
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            StringComparer.OrdinalIgnoreCase) { name };
        return string.Join(';', names.OrderBy(value => value, StringComparer.OrdinalIgnoreCase));
    }

    internal static string? RemoveHelperChangedNames(string? recordedNames, IEnumerable<string> names)
    {
        if (recordedNames is null)
            return null;

        var remove = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
        var remaining = recordedNames
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(value => !remove.Contains(value))
            .ToArray();
        return remaining.Length == 0 ? string.Empty : string.Join(';', remaining);
    }

    private static void EnsureChangedByHelperNames(bool isSecurity)
    {
        if (ReadChangedByHelperNames(isSecurity) is not null)
            return;

        var groupNames = isSecurity ? SecurityServiceNames : CoreServiceNames;
        var currentStarts = new Dictionary<string, uint?>(StringComparer.OrdinalIgnoreCase);
        var installed = new List<string>();
        foreach (var name in groupNames)
        {
            currentStarts[name] = ReadRegistryStartState(name)?.StartType;
            if (QueryService(name).Installed && !IsServiceBinaryMissing(name))
                installed.Add(name);
        }

        // Migrate legacy saved non-disabled start states whenever every installed runnable
        // service in the group is currently disabled. Builds prior to Honor*ServicesDisabled
        // saved HonorServiceStartState without writing the group latch, so gating migration on
        // IsDisabledByHelper would drop those records and strand the services in Disabled.
        var migrated = SelectLegacyHelperChangedNames(
            ReadSavedStartStates()
                .Where(pair => pair.Value.StartType != ServiceDisabled)
                .Select(pair => pair.Key),
            installed,
            currentStarts);
        WriteChangedByHelperNames(isSecurity, migrated);
    }

    private static void NoteServiceChangedByHelper(string name, bool isSecurity)
    {
        EnsureChangedByHelperNames(isSecurity);
        WriteChangedByHelperNames(isSecurity,
            AddHelperChangedName(ReadChangedByHelperNames(isSecurity), name));
        SetDisabledByHelper(isSecurity, true);
    }

    private static void RemoveHelperChangedNames(IEnumerable<string> names, bool isSecurity)
    {
        var recorded = ReadChangedByHelperNames(isSecurity);
        if (recorded is not null)
            WriteChangedByHelperNames(isSecurity, RemoveHelperChangedNames(recorded, names));
    }

    private static void ClearHelperOwnership(string[] names, bool isSecurity)
    {
        SetDisabledByHelper(isSecurity, false);
        WriteChangedByHelperNames(isSecurity, null);
        HardwareSettings.HonorServiceStartState =
            RemoveSavedStartStates(HardwareSettings.HonorServiceStartState, names);
    }

    /// <summary>
    /// Removes saved start states by service name while preserving the original order
    /// and any entries for names not being cleared.
    /// </summary>
    internal static string? RemoveSavedStartStates(string? raw, IEnumerable<string> names)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        var remove = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
        var remaining = raw
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(entry =>
            {
                var separator = entry.IndexOf('=');
                var entryName = separator > 0 ? entry[..separator].Trim() : entry.Trim();
                return !remove.Contains(entryName);
            })
            .ToArray();
        return remaining.Length == 0 ? null : string.Join(';', remaining);
    }

    private static bool TryDisableAutostart(string name, bool isSecurity)
    {
        var helperOwned = IsServiceChangedByHelper(name, isSecurity);
        var read = CaptureStartState(name, helperOwned);
        if (read.Status == StartStateReadStatus.Missing)
        {
            // No service key means there is no autostart to turn off either.
            AppLog.Info($"HONOR service {name} is not installed; nothing to disable");
            return true;
        }

        if (read.Status == StartStateReadStatus.ReadError || read.State is not { } state)
            return false;

        // Save before the change: a pre-disabled service outside helper ownership is
        // captured as disabled, overwriting a stale record left by an older build so a
        // later re-enable keeps the person's own choice.
        SaveStartState(name, state);
        var disabled = TrySetServiceStartType(name, ServiceDisabled, false);
        // Only mark ownership of services whose non-disabled state the helper changed.
        if (disabled)
        {
            if (ShouldMarkHelperChanged(state.StartType))
                NoteServiceChangedByHelper(name, isSecurity);
            else
                EnsureChangedByHelperNames(isSecurity);
        }
        return disabled;
    }

    /// <summary>
    /// Start type captured when disabling: actual non-disabled state wins (the helper is
    /// changing it now), while an already-disabled service keeps a captured value only when
    /// the helper already owns it; otherwise its current disabled state is recorded so a
    /// stale legacy saved record cannot revive a user-disabled service.
    /// </summary>
    internal static uint CapturedStartType(
        uint actualStartType, bool helperOwned, bool hasSavedState, uint savedStartType)
    {
        if (actualStartType != ServiceDisabled)
            return actualStartType;
        return helperOwned && hasSavedState && savedStartType != ServiceDisabled
            ? savedStartType
            : ServiceDisabled;
    }

    /// <summary>
    /// Start type to restore on re-enable. A saved value is trusted only for a service the
    /// helper owns; a service outside ownership is left disabled (null) or keeps its current
    /// non-disabled value, so stale saved records from older builds cannot restore a manual
    /// disable. Owned services go back to Automatic only when their record is lost and the
    /// current value is disabled; an unreadable current value falls back to Automatic.
    /// </summary>
    internal static bool IsAllowedRestoreStartType(uint startType)
        => startType is ServiceAutoStart or ServiceDemandStart;

    internal static uint? RestoredStartType(
        bool hasSavedState, uint savedStartType, uint? currentStartType, bool helperOwned)
    {
        if (helperOwned)
        {
            if (hasSavedState)
                return IsAllowedRestoreStartType(savedStartType) ? savedStartType : null;
            if (currentStartType is { } current)
                return current != ServiceDisabled ? current : ServiceAutoStart;
            return ServiceAutoStart;
        }

        if (hasSavedState && savedStartType == ServiceDisabled)
            return null;
        if (currentStartType is { } currentState)
            return currentState != ServiceDisabled ? currentState : null;
        return ServiceAutoStart;
    }

    internal enum RestoreOutcome
    {
        Restored,
        Failed,
        LeftDisabled,
        LeftExternal
    }

    /// <summary>
    /// Classifies a skipped restore: still disabled (or unreadable) counts as kept disabled,
    /// while any non-disabled Start value indicates the service was changed outside the helper.
    /// </summary>
    internal static RestoreOutcome ClassifySkippedRestore(uint? currentStartType)
        => currentStartType is { } actual && actual != ServiceDisabled
            ? RestoreOutcome.LeftExternal
            : RestoreOutcome.LeftDisabled;

    /// <summary>
    /// True when the user explicitly clicked re-enable on a group where every installed
    /// runnable service is currently disabled and none are owned by the helper. Returning
    /// "kept disabled" in that state would strand the group permanently with no UI recovery.
    /// </summary>
    internal static bool ShouldFallbackRestoreDisabledGroup(
        int runnableCount, int disabledCount, bool anyHelperOwned)
        => runnableCount > 0 && disabledCount == runnableCount && !anyHelperOwned;

    /// <summary>
    /// Start type used during fallback restore: keeps a saved non-disabled value if one
    /// still exists, otherwise falls back to Automatic.
    /// </summary>
    internal static uint FallbackRestoreStartType(bool hasSavedState, uint savedStartType)
        => hasSavedState && IsAllowedRestoreStartType(savedStartType) ? savedStartType : ServiceAutoStart;

    private static RestoreOutcome TryFallbackRestoreAutostart(string name, out uint restoredStartType)
    {
        var states = ReadSavedStartStates();
        var hasSaved = states.TryGetValue(name, out var saved);
        var target = FallbackRestoreStartType(hasSaved, hasSaved ? saved.StartType : ServiceDisabled);
        var delayed = hasSaved && IsAllowedRestoreStartType(saved.StartType) && saved.DelayedAutostart;
        restoredStartType = target;
        return TrySetServiceStartType(name, target, delayed)
            ? RestoreOutcome.Restored
            : RestoreOutcome.Failed;
    }

    private static RestoreOutcome TryRestoreAutostart(string name, bool helperOwned, out uint restoredStartType)
    {
        var states = ReadSavedStartStates();
        var hasSaved = states.TryGetValue(name, out var saved);
        var current = ReadRegistryStartState(name)?.StartType;
        var target = RestoredStartType(
            hasSaved, hasSaved ? saved.StartType : ServiceDisabled, current, helperOwned);
        if (target is null)
        {
            restoredStartType = current ?? ServiceDisabled;
            return ClassifySkippedRestore(current);
        }

        restoredStartType = target.Value;
        var ok = hasSaved && helperOwned
            ? TrySetServiceStartType(name, target.Value, saved.DelayedAutostart)
            // A saved state from outside helper ownership is stale; restore using the
            // current value only, matching the ownership rules above.
            : current == target.Value || TrySetServiceStartType(name, target.Value, false);
        return ok ? RestoreOutcome.Restored : RestoreOutcome.Failed;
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
    /// Start state before disabling. Distinguishes a missing service key from a
    /// malformed Start value or read failure so errors are never reported as disabled.
    /// A service already Disabled keeps its previous capture only when the helper owns it;
    /// otherwise a stale saved value is ignored and the disabled state is recorded.
    /// </summary>
    private static StartStateReadResult CaptureStartState(string name, bool helperOwned)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Services\" + name);
            if (key is null)
                return new StartStateReadResult(StartStateReadStatus.Missing, null);

            var rawStart = key.GetValue("Start");
            if (rawStart is null)
                return new StartStateReadResult(StartStateReadStatus.Missing, null);

            if (rawStart is not int start)
            {
                AppLog.Error($"HONOR service {name} has non-integer Start value ({rawStart.GetType().Name})");
                return new StartStateReadResult(StartStateReadStatus.ReadError, null);
            }

            if (start == (int)ServiceDisabled)
            {
                var saved = ReadSavedStartStates();
                var hasSaved = saved.TryGetValue(name, out var state);
                if (helperOwned && hasSaved && state.StartType != ServiceDisabled)
                    return new StartStateReadResult(StartStateReadStatus.Captured, state);

                // Already disabled outside an owned record: keep the person's own choice
                // rather than a stale saved non-disabled value from an older build.
                return new StartStateReadResult(
                    StartStateReadStatus.Captured,
                    new ServiceStartState(
                        CapturedStartType(
                            ServiceDisabled, helperOwned, hasSaved,
                            hasSaved ? state.StartType : ServiceDisabled),
                        false));
            }

            if (start is < 0 or > 4)
                return new StartStateReadResult(StartStateReadStatus.Captured, new ServiceStartState(ServiceAutoStart, false));

            var delayed = (key.GetValue("DelayedAutostart") as int? ?? 0) != 0;
            return new StartStateReadResult(StartStateReadStatus.Captured, new ServiceStartState((uint)start, delayed));
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not read the start state of HONOR service {name}", exception);
            return new StartStateReadResult(StartStateReadStatus.ReadError, null);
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
