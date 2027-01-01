using System.Globalization;
using System.Management;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace HonorMagicBookHelper;

internal enum SelfTestStatus
{
    Supported,
    Unsupported,
    NotPresent,
    Unavailable,
    Unverified,
    Attention
}

internal readonly record struct SelfTestCounts(
    int Supported,
    int Unsupported,
    int NotPresent,
    int Unavailable,
    int Unverified,
    int Attention);

internal readonly record struct EdidSummary(
    string ManufacturerId,
    ushort ProductCode,
    string? DisplayName,
    bool HasValidChromaticity,
    string ChromaticitySummary);

internal sealed record SelfTestReport(
    int SupportedCount,
    int UnsupportedCount,
    int AttentionCount,
    string FilePath,
    string ReportText,
    int NotPresentCount = 0,
    int UnavailableCount = 0,
    int UnverifiedCount = 0);

/// <summary>
/// Performs a strictly read-only, offline compatibility self-test across WMI, ACPI, HID,
/// display topology / colour gamut / DDC/CI, and audio subsystems, then writes a sanitized
/// plain-text report suitable for pasting into issue reports without leaking serials,
/// usernames, hostnames, or personal device paths.
/// </summary>
internal static class HardwareSelfTestService
{
    private const string ReportFileName = "hardware-self-test.txt";
    private const string WmiSecurityKeyPath = @"SYSTEM\CurrentControlSet\Control\WMI\Security";
    private const string HonorDataBlockGuid = "abbc0f5b-8ea1-11d1-a000-c90629100000";
    private static readonly TimeSpan RpcProbeTimeout = TimeSpan.FromSeconds(5);
    private static readonly Lock RunGate = new();
    private static readonly Lock WriteGate = new();
    private static Task<SelfTestReport>? _activeRun;
    private static int _activeGeneration;

    internal static string ReportPath => Path.Combine(Path.GetDirectoryName(AppLog.FilePath)!, ReportFileName);

    /// <summary>
    /// Currently running self-test task, if any, so a rebuilt settings page can attach to
    /// the in-flight run instead of launching a concurrent duplicate.
    /// </summary>
    internal static Task<SelfTestReport>? ActiveRun
    {
        get
        {
            lock (RunGate)
                return _activeRun;
        }
    }

    /// <summary>
    /// Optional provider wired by the tray context to include observed unknown/diagnostic
    /// OemWMIEvent codes from the current session without holding a hard reference to the
    /// watcher service.
    /// </summary>
    internal static Func<IReadOnlyList<uint>>? UnknownEventCodesProvider { get; set; }

    /// <summary>
    /// Optional provider for observed known diagnostic WMI events (such as 0x2B4 auto backlight
    /// and 0x2E0-0x2E3 magnetic camera slot/orientation notices).
    /// </summary>
    internal static Func<IReadOnlyList<uint>>? DiagnosticEventCodesProvider { get; set; }

    internal static Task<SelfTestReport> RunAsync(Task sensorRefresh)
    {
        lock (RunGate)
        {
            if (_activeRun is { IsCompleted: false } existing)
                return existing;

            var generation = ++_activeGeneration;
            var task = Task.Run(async () =>
            {
                try
                {
                    // The tray owns the underlying work even if the diagnostic budget expires.
                    try { await sensorRefresh.WaitAsync(TimeSpan.FromSeconds(3)); }
                    catch (TimeoutException) { AppLog.Info("Self-test using cached sensor evidence after timeout"); }
                    catch (Exception error) { AppLog.Error("Self-test sensor refresh unavailable", error); }
                    return Execute(generation);
                }
                finally
                {
                    lock (RunGate)
                    {
                        if (generation == _activeGeneration)
                            _activeRun = null;
                    }
                }
            });
            _activeRun = task;
            return task;
        }
    }

    internal static IEnumerable<string> DescribeCoreControls(HardwareCapabilities caps,
        CoreControlVisibility controls, DateTime now)
    {
        var sampled = caps.SampledAtUtc;
        var status = sampled is null || sampled == DateTime.UnixEpoch ? "no full probe"
            : sampled > now ? "future timestamp"
            : CoreControlCache.IsCurrent(sampled, now) ? "within 24h" : "expired";
        yield return $"Capability snapshot: fresh={caps.IsFresh}, source={caps.ProbeSource}, cache={status}, "
            + $"sample UTC={(sampled is null || sampled == DateTime.UnixEpoch ? "none" : sampled.Value.ToString("u"))}";

        foreach (var (feature, shown) in new[]
        {
            (HardwareFeature.BatteryThresholds, controls.ShowCharge),
            (HardwareFeature.KeyboardBacklightFixed, controls.ShowLevel),
            (HardwareFeature.KeyboardBacklightTimeout, controls.ShowTimeout)
        })
        {
            var read = caps.Get(feature).Read;
            var reason = !shown ? "firmware rejection"
                : read == HardwareCapabilityState.Unsupported ? "recovery, conflicting or stale evidence"
                : read == HardwareCapabilityState.Supported ? "read supported" : "awaiting reliable evidence";
            yield return $"{feature} control: {(shown ? "visible" : "hidden")} ({reason})";
        }
    }

    private static SelfTestReport Execute(int generation)
    {
        var supported = 0;
        var unsupported = 0;
        var notPresent = 0;
        var unavailable = 0;
        var unverified = 0;
        var attention = 0;
        var lines = new List<string>();
        var sanitizedMachineInfo = ReadSystemIdentity();

        void AddSection(string title)
        {
            if (lines.Count > 0)
                lines.Add(string.Empty);
            lines.Add($"## {title}");
        }

        void AddOk(string area, string detail)
        {
            supported++;
            lines.Add($"- [OK] {area}: {Sanitize(detail)}");
        }

        void AddUnsupported(string area, string detail)
        {
            unsupported++;
            lines.Add($"- [--] {area}: {Sanitize(detail)}");
        }

        void AddNotPresent(string area, string detail)
        {
            notPresent++;
            lines.Add($"- [NP] {area}: {Sanitize(detail)}");
        }

        void AddUnavailable(string area, string detail)
        {
            unavailable++;
            lines.Add($"- [UA] {area}: {Sanitize(detail)}");
        }

        void AddUnverified(string area, string detail)
        {
            unverified++;
            lines.Add($"- [UV] {area}: {Sanitize(detail)}");
        }

        void AddAttention(string area, string detail)
        {
            attention++;
            lines.Add($"- [!] {area}: {Sanitize(detail)}");
        }

        void AddNote(string text) => lines.Add($"- {Sanitize(text)}");

        // --- System & runtime ---
        AddSection("System & Environment");
        AddNote($"Helper version: {Application.ProductVersion.Split('+')[0]}");
        AddNote($"Timestamp (UTC): {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}Z");
        AddNote($"OS: Windows {Environment.OSVersion.Version} ({(Environment.Is64BitOperatingSystem ? "x64" : "x86")})");
        AddNote($"Model: {sanitizedMachineInfo.Vendor} / {sanitizedMachineInfo.Model}");
        AddNote($"BaseBoard: {sanitizedMachineInfo.BaseBoard}");
        var honorIdDetail = $"DeviceTypeEx={sanitizedMachineInfo.DeviceTypeEx}, CVersion={sanitizedMachineInfo.CVersion}";
        if (sanitizedMachineInfo.DeviceTypeEx == "Unknown" || sanitizedMachineInfo.CVersion == "Unknown")
            honorIdDetail += $", fallbackSku={sanitizedMachineInfo.SystemSku}";
        AddNote($"HONOR ID: {honorIdDetail}");
        AddNote($"BIOS: {sanitizedMachineInfo.BiosVersion}");
        var cpuName = SafeCall(ReadProcessorName, out _);
        AddNote($"CPU: {FormatCpuSummary(cpuName)}");
        AddNote($"Driver catalog hint: {DriverUpdateService.DescribeMachineCatalogHint(sanitizedMachineInfo.Model, sanitizedMachineInfo.DeviceTypeEx, sanitizedMachineInfo.CVersion, cpuName)}");
        AddNote($"Language: {L.Language}, System theme: {(SystemTheme.IsDark ? "Dark" : "Light")}");

        var elevated = IsProcessElevated();
        var tasksAvailable = SafeCheck(PrivilegedHardware.AreTasksAvailable, out var taskErr);
        if (tasksAvailable)
            AddOk("Privileged task", $"registered (process elevated={elevated})");
        else if (taskErr is null)
            AddUnavailable("Privileged task", $"not registered yet (process elevated={elevated})");
        else
            AddUnavailable("Privileged task", $"check failed ({taskErr})");

        // --- Honor services ---
        try
        {
            var core = HonorServicesController.QueryCoreServices();
            var running = core.Count(item => item.Running);
            var installed = core.Count(item => item.Installed);
            var security = HonorServicesController.QuerySecurityServices();
            var secInstalled = security.Count(item => item.Installed);
            var secRunning = security.Count(item => item.Running);
            if (installed == 0 && secInstalled == 0)
                AddOk("HONOR PC Manager services", "none installed");
            else if (running > 0 || secRunning > 0)
                AddAttention("HONOR PC Manager services",
                    $"installed={installed}, running={running}, Security installed={secInstalled}, running={secRunning}");
            else
                AddOk("HONOR PC Manager services",
                    $"installed={installed}, all stopped (Security installed={secInstalled})");
        }
        catch (Exception exception)
        {
            AddAttention("HONOR PC Manager services", $"probe failed ({exception.Message})");
        }

        // --- WMI / ACPI / Sensors ---
        AddSection("WMI / ACPI & Power");
        var wmiDirectAccessible = ProbeHonorWmi(AddOk, AddUnsupported, AddUnavailable, AddAttention);
        ProbeAcpiAcl(wmiDirectAccessible, AddOk, AddUnavailable);

        var deviceState = DeviceState.Read();
        if (deviceState.Capabilities is { } capabilities)
        {
            foreach (var detail in DescribeCoreControls(capabilities, deviceState.Controls, DateTime.UtcNow))
                AddNote(detail);
            foreach (var capLine in capabilities.FormatSummaryLines())
                AddNote(capLine);

            var perfWrite = capabilities.Get(HardwareFeature.PerformanceMode).Write;
            var perfDetail = capabilities.Get(HardwareFeature.PerformanceMode).Reason ?? "no extra note";
            switch (perfWrite)
            {
                case HardwareCapabilityState.Supported:
                    AddOk("Performance mode write (0x0F04)", perfDetail);
                    break;
                case HardwareCapabilityState.Unsupported:
                    AddUnsupported("Performance mode write (0x0F04)", perfDetail);
                    break;
                case HardwareCapabilityState.Unavailable:
                    AddUnavailable("Performance mode write (0x0F04)", perfDetail);
                    break;
                default:
                    AddUnverified("Performance mode write (0x0F04)", perfDetail);
                    break;
            }
        }

        ProbeAmbientLightSensor(AddNotPresent, AddUnavailable, AddUnverified);

        var wmiBrightness = SafeCall(BrightnessController.Read, out var brightErr);
        if (wmiBrightness is { } lvl)
            AddOk("Internal WmiMonitorBrightness", $"{lvl}%");
        else if (brightErr is null)
            AddUnsupported("Internal WmiMonitorBrightness", "not reported");
        else
            AddAttention("Internal WmiMonitorBrightness", brightErr);

        var batteryWatts = SafeCallWithTimeout(
            () => PowerSensors.BatteryWatts(allowBlocking: true), RpcProbeTimeout, out _, out _);
        if (batteryWatts is { } watts)
            AddOk("Battery telemetry", FormatWatts(watts));
        else
            AddUnavailable("Battery telemetry", "unavailable");

        if (SafeCall(PowerSensors.ProcessorAvailable, out _))
        {
            var cpuWatts = PowerSensors.ProcessorWatts();
            AddOk("CPU energy meter (RAPL/PDH)", cpuWatts is { } w ? FormatWatts(w) : "counter ready (warming up)");
        }
        else
        {
            AddUnsupported("CPU energy meter (RAPL/PDH)", "unavailable");
        }

        var capacity = SafeCall(BatteryCapacityReader.Read, out _);
        if (capacity is { } cap)
        {
            var cycleText = cap.CycleCount is > 0 ? $", cycles={cap.CycleCount}" : string.Empty;
            AddOk("Battery capacity", $"full={cap.FullChargeMilliwattHours} mWh, design={cap.DesignMilliwattHours} mWh, health={cap.HealthPercent}%{cycleText}");
        }
        else
            AddUnavailable("Battery capacity", "unavailable");

        var scheme = WindowsPowerModeController.GetActiveScheme();
        var overlay = WindowsPowerModeController.IsOverlaySupported;
        if (overlay)
        {
            var schemeKind = scheme == WindowsPowerModeController.BalancedSchemeGuid ? "Balanced" : $"Other ({scheme})";
            AddOk("Windows power overlay", $"supported, active scheme={schemeKind}");
        }
        else
        {
            AddUnsupported("Windows power overlay", $"unsupported (active scheme={scheme})");
        }

        // --- HID & Input ---
        AddSection("HID & Input");
        ProbeHidSubsystems(AddOk, AddUnsupported, AddNotPresent, AddUnavailable, AddUnverified, AddAttention);

        // --- Display / Color / DDC-CI ---
        AddSection("Display, Colour & DDC/CI");
        AddNote($"ICC directory source={DisplayColorProfile.DirectorySource}, accessible={Directory.Exists(DisplayColorProfile.ColorDirectoryPath)}");
        ProbeDisplaySubsystems(AddOk, AddUnsupported, AddNotPresent, AddUnavailable, AddAttention);

        // --- Audio ---
        AddSection("Audio");
        var speakerProbe = SafeCallStructWithTimeout(
            SpeakerEffectController.ProbeForSelfTest, RpcProbeTimeout, out var speakerTimedOut, out var speakerProbeError);
        var microphoneProbe = SafeCallStructWithTimeout(
            () => MicrophoneSceneController.ProbeForSelfTest(publish: false), RpcProbeTimeout, out var microphoneTimedOut, out var microphoneProbeError);
        if (microphoneTimedOut)
        {
            AddUnavailable("Microphone pickup scenes", "probe timed out");
        }
        else if (microphoneProbe is { } microphone && microphone.Backend != MicrophoneBackendKind.None)
        {
            var backend = MicrophoneSceneController.BackendDisplayName(microphone.Backend);
            var scene = SafeCallWithTimeout(
                () => AudioController.ReadMicrophoneAsync(commit: false).GetAwaiter().GetResult(), RpcProbeTimeout,
                out var readTimedOut, out _);
            var currentText = readTimedOut ? "timed out" : scene?.ToString() ?? "unknown";
            AddOk(
                "Microphone pickup scenes",
                $"available ({backend}), current={currentText}, {microphone.Detail}");
        }
        else
        {
            var detail = microphoneProbe?.Detail ?? $"unavailable ({microphoneProbeError})";
            if (microphoneProbeError is not null)
                AddUnavailable("Microphone pickup scenes", detail);
            else
                AddUnsupported("Microphone pickup scenes", detail);
        }

        var callNoiseProbe = SafeCallStructWithTimeout(
            () => CallNoiseReductionController.ProbeForSelfTest(publish: false), RpcProbeTimeout, out var callNoiseTimedOut, out var callNoiseProbeError);
        if (callNoiseTimedOut)
        {
            AddUnavailable("Call noise reduction", "probe timed out");
        }
        else if (callNoiseProbe is { } callNoise && callNoise.Backend != CallNoiseReductionBackendKind.None)
        {
            var backend = CallNoiseReductionController.BackendDisplayName(callNoise.Backend);
            var enabledText = callNoise.Enabled is { } value ? value.ToString() : "unknown";
            AddOk(
                "Call noise reduction",
                $"available ({backend}), enabled={enabledText}, {callNoise.Detail}");
        }
        else
        {
            var detail = callNoiseProbe?.Detail ?? $"unavailable ({callNoiseProbeError})";
            if (callNoiseProbeError is not null)
                AddUnavailable("Call noise reduction", detail);
            else
                AddUnsupported("Call noise reduction", detail);
        }

        var audioStackResults = SafeCallWithTimeout(
            () => AudioDiagnostics.Collect(
                speakerProbe,
                speakerTimedOut,
                microphoneProbe?.Backend ?? MicrophoneBackendKind.None,
                microphoneTimedOut,
                callNoiseProbe?.Backend ?? CallNoiseReductionBackendKind.None,
                callNoiseTimedOut),
            TimeSpan.FromSeconds(12), out _, out var audioDiagErr);
        if (speakerTimedOut)
        {
            AddUnavailable("Speaker effect presets", "probe timed out");
        }
        else if (speakerProbe is { } speaker && speaker.Backend != SpeakerBackendKind.None)
        {
            var dtsDetail = speaker.Backend == SpeakerBackendKind.DtsXUltra
                ? speaker.Detail
                : SafeCall(() => SpeakerEffectController.FormatSelfTestDetail(speaker.Profile), out _)
                    ?? $"current={speaker.Profile?.ToString() ?? "default"}";
            var name = speaker.Backend switch
            {
                SpeakerBackendKind.HonorHisten => "Histen",
                SpeakerBackendKind.Awinic => "Awinic",
                SpeakerBackendKind.Nahimic => "Nahimic",
                _ => "DTS"
            };
            if (speaker.Backend == SpeakerBackendKind.DtsXUltra ||
                audioStackResults?.Any(item => item.Name == name && item.Status == AudioStackStatus.Supported) == true)
                AddOk("Speaker effect presets", $"available ({SpeakerEffectController.BackendDisplayName(speaker.Backend)}), {dtsDetail}");
            else
                AddUnverified("Speaker effect presets", $"{name} registry backend detected, control not confirmed");
        }
        else
        {
            var detail = speakerProbe?.Detail ?? $"unavailable ({speakerProbeError})";
            if (speakerProbeError is not null)
                AddUnavailable("Speaker effect presets", detail);
            else
                AddUnsupported("Speaker effect presets", detail);
        }

        if (audioDiagErr is not null)
        {
            AddUnavailable("Audio stack diagnostics", $"probe failed ({audioDiagErr})");
        }
        else if (audioStackResults is not null)
        {
            foreach (var diag in audioStackResults)
            {
                var label = $"Audio stack [{diag.Name}]";
                switch (diag.Status)
                {
                    case AudioStackStatus.Supported:
                        AddOk(label, diag.Detail);
                        break;
                    case AudioStackStatus.HardwareMissing:
                        AddNotPresent(label, diag.Detail);
                        break;
                    case AudioStackStatus.ServiceUnavailable:
                        AddUnavailable(label, diag.Detail);
                        break;
                    case AudioStackStatus.Unadapted:
                        AddUnverified(label, diag.Detail);
                        break;
                    case AudioStackStatus.ComponentMissing:
                    case AudioStackStatus.InterfaceUnsupported:
                    default:
                        AddUnsupported(label, diag.Detail);
                        break;
                }
            }
        }

        // --- Summary header ---
        var header = new List<string>
        {
            "# Honor MagicBook Helper Compatibility Self-Test Report",
            $"Summary: Supported={supported}, Unsupported={unsupported}, NotPresent={notPresent}, Unavailable={unavailable}, Unverified={unverified}, Attention={attention}",
            "Tags: [OK]=Supported [--]=Unsupported [NP]=NotPresent [UA]=Unavailable [UV]=Unverified [!]=Attention",
            "Privacy: Serial numbers, EDID serials, full USB paths, usernames, hostnames, user paths and personal audio names omitted."
        };
        header.AddRange(lines);
        var reportText = string.Join(Environment.NewLine, header) + Environment.NewLine;

        var outputPath = ReportPath;
        WriteReportAtomically(outputPath, reportText, generation);

        return new SelfTestReport(
            supported, unsupported, attention, outputPath, reportText,
            notPresent, unavailable, unverified);
    }

    private static bool ProbeHonorWmi(
        Action<string, string> addOk,
        Action<string, string> addUnsupported,
        Action<string, string> addUnavailable,
        Action<string, string> addAttention)
    {
        var classFound = false;
        try
        {
            var scope = new ManagementScope(@"\\.\root\wmi");
            scope.Options.Timeout = TimeSpan.FromSeconds(20);
            scope.Connect();
            using var searcher = new ManagementObjectSearcher(
                scope,
                new ObjectQuery("SELECT * FROM OemWMIMethod"),
                new System.Management.EnumerationOptions { Timeout = TimeSpan.FromSeconds(20) });
            using var instances = searcher.Get();
            classFound = instances.Cast<ManagementObject>().Any();
        }
        catch (ManagementException exception) when (exception.ErrorCode == ManagementStatus.InvalidClass)
        {
            addUnsupported("BIOS WMI (OemWMIMethod)", "class not found");
            return ReportCachedOnly();
        }
        catch (Exception exception) when (HonorAcpiDirect.IsAccessDenied(exception))
        {
            var state = DeviceState.Read();
            var snapshotInfo = state.HasHardwareState ? "cached telemetry fresh" : "no live direct access without elevation";
            addUnavailable("BIOS WMI (OemWMIMethod)", $"present, direct user read denied ({snapshotInfo})");
            return ReportCachedOnly();
        }
        catch (Exception exception)
        {
            addUnavailable("BIOS WMI (OemWMIMethod)", $"query error ({exception.Message})");
            return ReportCachedOnly();
        }

        if (!classFound)
        {
            addUnsupported("BIOS WMI (OemWMIMethod)", "no WMI instance");
            return ReportCachedOnly();
        }

        var directAccessible = false;
        // Read-only BIOS command probe: 0x0604 (FnLock/F1-F12 mode query). Never write registers.
        try
        {
            using var session = new HonorWmiSession();
            var output = session.Call(FnLockController.GetCommand, logFailure: false);
            var mode = output.Length > 1 ? FnLockController.FromRaw(output[1]) : null;
            addOk("BIOS WMI (OemWMIMethod)", $"accessible, F1-F12 mode query supported ({mode?.ToString() ?? "raw=" + (output.Length > 1 ? output[1] : 0)})");
            directAccessible = true;
        }
        catch (HonorWmiCommandException exception)
        {
            addOk("BIOS WMI (OemWMIMethod)", $"accessible; 0x0604 unsupported on this model (code {exception.ErrorCode})");
            directAccessible = true;
        }
        catch (InvalidOperationException exception)
            when (exception.InnerException is not null && HonorAcpiDirect.IsAccessDenied(exception.InnerException))
        {
            var state = DeviceState.Read();
            var snapshotInfo = state.HasHardwareState ? "cached telemetry fresh" : "no live direct access without elevation";
            addUnavailable("BIOS WMI (OemWMIMethod)", $"present, direct user read denied ({snapshotInfo})");
        }
        catch (Exception exception)
        {
            addUnavailable("BIOS WMI (OemWMIMethod)", $"call error ({exception.Message})");
        }

        if (directAccessible)
        {
            // Read-only BIOS command probe: 0x1E06 (lid-open power-on query). Never write registers.
            try
            {
                using var session = new HonorWmiSession();
                var output = session.Call(LidOpenPowerOnController.GetCommand, logFailure: false);
                var parsed = output.Length > 1 ? LidOpenPowerOnController.FromRaw(output[1]) : null;
                addOk("Lid-open power-on (0x1E06)", parsed is { } enabled
                    ? $"supported ({(enabled ? "enabled" : "disabled")})"
                    : $"unexpected response (raw={(output.Length > 1 ? output[1] : 0)})");
            }
            catch (HonorWmiCommandException exception)
            {
                addUnsupported("Lid-open power-on (0x1E06)", $"unsupported on this model (code {exception.ErrorCode})");
            }
            catch (Exception exception)
            {
                addUnavailable("Lid-open power-on (0x1E06)", $"call error ({exception.Message})");
            }

            ProbeReadOnlyWmiCommands(addOk, AddUnsupportedFromWmi, addUnavailable);
        }
        else
        {
            AppendCachedSnapshotSummary(addOk, addUnavailable);
        }

        AppendEvidence();

        bool ReportCachedOnly()
        {
            AppendCachedSnapshotSummary(addOk, addUnavailable);
            AppendEvidence();
            return false;
        }

        void AppendEvidence()
        {
            AppendUnknownEventCodes(addOk, addUnsupported);
            AppendDiagnosticEventCodes(addOk, addUnsupported);

            if (HardwareSettings.FnLockSupported is { } fnLockKnown)
            {
                if (fnLockKnown)
                    addOk("FnLock feature flag", $"supported (mode={HardwareSettings.FnLock})");
                else
                    addUnsupported("FnLock feature flag", "unsupported on this BIOS");
            }

            if (HardwareSettings.LidOpenPowerOnSupported is { } lidOpenKnown)
            {
                if (lidOpenKnown)
                    addOk("Lid-open power-on flag", $"supported (enabled={HardwareSettings.LidOpenPowerOn})");
                else
                    addUnsupported("Lid-open power-on flag", "unsupported on this BIOS");
            }
        }

        return directAccessible;

        void AddUnsupportedFromWmi(string area, string detail) => addUnsupported(area, detail);
    }

    private static void ProbeAcpiAcl(bool wmiDirectAccessible, Action<string, string> addOk, Action<string, string> addUnavailable)
    {
        if (wmiDirectAccessible)
        {
            addOk("ACPI-WMI direct access", "accessible for current session");
            return;
        }

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(WmiSecurityKeyPath);
            var hasAcl = key?.GetValue(HonorDataBlockGuid) is byte[];
            if (hasAcl)
                addOk("ACPI-WMI direct ACL", "custom security descriptor present");
            else
                addUnavailable("ACPI-WMI direct ACL", "not granted yet (brightness/Fn key fallback applies)");
        }
        catch (Exception exception)
        {
            addUnavailable("ACPI-WMI direct ACL", $"restricted or not granted ({exception.Message})");
        }
    }

    private static void ProbeAmbientLightSensor(
        Action<string, string> addNotPresent,
        Action<string, string> addUnavailable,
        Action<string, string> addUnverified)
    {
        try
        {
            var tokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using var searcher = TimedSearcher("SELECT Name, PNPDeviceID FROM Win32_PnPEntity WHERE PNPClass='Sensor' OR PNPDeviceID LIKE '%ACPI0008%'");
            using var results = searcher.Get();
            foreach (ManagementBaseObject item in results)
            {
                using (item)
                {
                    foreach (var token in ExtractAlsHardwareTokens(item["PNPDeviceID"]?.ToString(), item["Name"]?.ToString()))
                        tokens.Add(token);
                }
            }

            if (tokens.Count > 0)
                addUnverified("Ambient light sensor", $"present ({string.Join(", ", tokens.OrderBy(t => t, StringComparer.OrdinalIgnoreCase).Take(6))}), live read backend pending");
            else
                addNotPresent("Ambient light sensor", "none detected");
        }
        catch (Exception exception)
        {
            addUnavailable("Ambient light sensor", $"probe failed ({exception.Message})");
        }
    }

    private static void ProbeHidSubsystems(
        Action<string, string> addOk,
        Action<string, string> addUnsupported,
        Action<string, string> addNotPresent,
        Action<string, string> addUnavailable,
        Action<string, string> addUnverified,
        Action<string, string> addAttention)
    {
        try
        {
            var hidDevices = HidDevice.Enumerate();
            var allowedTouchpads = TouchpadVendorLink.GetCandidateDevices();
            var touchpadMatches = hidDevices
                .Where(dev => TouchpadVendorLink.IsControlDevice(dev, allowedTouchpads))
                .Select(dev => $"VID_{dev.VendorId:X4}&PID_{dev.ProductId:X4} (In={dev.InputReportLength}/Out={dev.OutputReportLength})")
                .Distinct()
                .ToList();
            var discoveryNote = SafeCall(TouchpadVendorLink.DescribeDiscovery, out _) ?? "discovery unavailable";

            var readOnly = TouchpadVendorLink.DescribeReadOnlyCandidates(hidDevices, allowedTouchpads);
            if (readOnly.Length > 0)
                addUnverified("Touchpad read-only candidates",
                    $"{string.Join(", ", readOnly)}; gestures unverified, writes disabled"
                    + (touchpadMatches.Count == 0 ? $"; {discoveryNote}" : ""));

            if (touchpadMatches.Count > 0)
                addOk("Touchpad vendor HID", $"{string.Join(", ", touchpadMatches)}; {discoveryNote}");
            else if (readOnly.Length == 0)
            {
                var candidates = hidDevices
                    .Where(dev => (dev.UsagePage == 0x000D && dev.Usage == 0x0005)
                        || (dev.UsagePage == 0xFF00 && dev.VendorId != 0))
                    .Select(dev => $"VID_{dev.VendorId:X4}&PID_{dev.ProductId:X4} (UP=0x{dev.UsagePage:X4}/U=0x{dev.Usage:X4}, In={dev.InputReportLength}/Out={dev.OutputReportLength})")
                    .Distinct()
                    .Take(8)
                    .ToList();
                var candidateNote = candidates.Count > 0 ? $"; candidates: {string.Join(", ", candidates)}" : string.Empty;
                addUnsupported("Touchpad vendor HID",
                    $"not matched (total HID interfaces scanned: {hidDevices.Count}; {discoveryNote}{candidateNote})");
            }
        }
        catch (Exception exception)
        {
            addUnavailable("Touchpad vendor HID", $"scan failed ({exception.Message})");
        }

        try
        {
            var hasTouchscreen = TouchscreenController.IsSupported();
            if (hasTouchscreen)
            {
                var enabled = TouchscreenController.IsEnabled();
                var touchIds = HidDevice.Enumerate()
                    .Where(dev => dev.UsagePage == 0x000D && dev.Usage == 0x0004)
                    .Select(dev => $"VID_{dev.VendorId:X4}&PID_{dev.ProductId:X4}")
                    .Distinct()
                    .Take(4)
                    .ToList();
                var idNote = touchIds.Count > 0 ? $", ids={string.Join("/", touchIds)}" : string.Empty;
                addOk("HID Touchscreen", $"present (enabled={enabled?.ToString() ?? "unknown"}{idNote})");
            }
            else
            {
                addNotPresent("HID Touchscreen", "not present");
            }
        }
        catch (Exception exception)
        {
            addUnavailable("HID Touchscreen", $"probe failed ({exception.Message})");
        }

        ProbeCameraAndAudioIds(addOk, addNotPresent, addUnavailable);
    }

    private static void ProbeDisplaySubsystems(
        Action<string, string> addOk,
        Action<string, string> addUnsupported,
        Action<string, string> addNotPresent,
        Action<string, string> addUnavailable,
        Action<string, string> addAttention)
    {
        var topologyOk = false;
        string? topologyError = null;
        IReadOnlyList<DisplayTopology.ActivePath> paths = [];
        try
        {
            topologyOk = DisplayTopology.TryQueryActivePaths(out paths, out topologyError);
        }
        catch (Exception exception)
        {
            topologyError = exception.Message;
        }

        if (topologyOk)
        {
            var internalCount = paths.Count(path => path.IsInternal);
            var externalPaths = paths.Where(path => !path.IsInternal).ToList();
            addOk("Active display topology",
                $"internal={internalCount}, external={externalPaths.Count}, singleDisplay={RefreshRateController.IsSingleDisplay()}");

            var mode = RefreshRateController.Query();
            if (mode is { } current)
            {
                var rates = RefreshRateController.AvailableRates(current);
                var rateList = rates.Count > 0 ? string.Join(", ", rates.Select(r => $"{r} Hz")) : "none";
                addOk("Built-in refresh rates",
                    $"{current.Width}x{current.Height} @ {current.Hertz} Hz (supported: {rateList})");
            }
            else
            {
                addUnsupported("Built-in refresh rates", "internal active path unavailable or cloned");
            }
        }
        else
        {
            var reason = topologyError ?? "unknown error";
            addUnavailable("Active display topology", $"query failed ({reason})");
            addUnavailable("Built-in refresh rates", $"display topology query failed ({reason})");
        }

        ProbeEdidDiagnostics(addOk, addUnsupported, addNotPresent, addUnavailable);

        var externalMonitors = SafeCall(ExternalMonitorBrightness.ProbeAll, out var ddcErr) ?? [];
        if (ddcErr is not null)
        {
            addUnavailable("External DDC/CI brightness", ddcErr);
        }
        else if (externalMonitors.Count == 0 && !topologyOk)
        {
            addUnavailable("External DDC/CI brightness", $"display topology query failed ({topologyError ?? "unknown error"})");
        }
        else if (externalMonitors.Count == 0)
        {
            addNotPresent("External DDC/CI brightness", "no external monitor connected");
        }
        else
        {
            foreach (var monitor in externalMonitors)
            {
                var label = string.IsNullOrWhiteSpace(monitor.DisplayName) ? "External" : monitor.DisplayName;
                if (monitor.SupportsBrightness)
                    addOk($"External monitor [{label}]", $"DDC/CI supported (brightness={monitor.Percent}%)");
                else
                    addUnsupported($"External monitor [{label}]",
                        monitor.Error is null ? "DDC/CI brightness unsupported" : $"DDC/CI error ({monitor.Error})");
            }
        }

        bool hdrOk = false;
        bool hdr = false;
        string? hdrError = null;
        try
        {
            hdrOk = AdvancedColor.TryIsEnabled(out hdr, out hdrError);
        }
        catch (Exception exception)
        {
            hdrError = exception.Message;
        }

        if (!hdrOk)
            addUnavailable("Advanced colour / HDR", $"query failed ({hdrError ?? "unknown error"})");
        else if (hdr)
            addAttention("Advanced colour / HDR", "enabled (blocks gamma ramp / 3D LUT eye-comfort)");
        else
            addOk("Advanced colour / HDR", "off");

        var hasIcc = File.Exists(DisplayColorProfile.NativeProfilePath);
        var hasPrimaries = DisplayColorProfile.HasNativeIccPrimaries();
        if (hasIcc && hasPrimaries)
        {
            var associated = FormatAssociatedIccForReport(DisplayColorProfile.GetAssociated());
            addOk("Panel colour profile (ICC)", $"HonorNative.icc readable; associated={associated}");
        }
        else
        {
            var candidates = SafeCall(() => ListHonorColorProfileNames(DisplayColorProfile.ColorDirectoryPath), out _) ?? [];
            var extra = candidates.Count > 0 ? $"; honorProfiles=[{string.Join(", ", candidates)}]" : string.Empty;
            addUnsupported("Panel colour profile (ICC)", $"fileExists={hasIcc}, primariesParsed={hasPrimaries}{extra}");
        }

        if (SafeCall(PixelTransformation.ProbeUncached, out _))
        {
            var has1d = SafeCall(PixelTransformation.ProbeOneDLutUncached, out _);
            var modeCount = Enum.GetValues<EyeCareColorSpace>().Count(ColorModeController.IsModeAvailable);
            addOk("Intel 3D LUT (ControlLib)",
                $"available (1D LUT={(has1d ? "yes" : "no")}), supported colour modes={modeCount}/{Enum.GetValues<EyeCareColorSpace>().Length}");
        }
        else
        {
            var has1d = SafeCall(PixelTransformation.ProbeOneDLutUncached, out _);
            addUnsupported("Intel 3D LUT (ControlLib)", has1d ? "3D LUT unavailable (1D LUT available)" : "unavailable (GDI Gamma fallback)");
        }

        var (adlAvailable, adlSummary) = SafeCall(AmdAdlWhitePoint.ProbeDiagnostics, out var adlErr);
        if (adlErr is not null)
            addUnavailable("AMD ADL white-point", adlErr);
        else if (adlAvailable)
            addOk("AMD ADL white-point", adlSummary);
        else
            addUnsupported("AMD ADL white-point", adlSummary);

        var (gammaTotal, gammaReadable) = GammaRamp.ProbeReadSupport();
        if (gammaTotal > 0 && gammaReadable == gammaTotal)
            addOk("Display GammaRamp", $"readable on {gammaReadable}/{gammaTotal} screen(s)");
        else if (gammaTotal > 0)
            addAttention("Display GammaRamp", $"readable on {gammaReadable}/{gammaTotal} screen(s)");
        else
            addNotPresent("Display GammaRamp", "no desktop screens found");
    }

    private static void ProbeEdidDiagnostics(
        Action<string, string> addOk,
        Action<string, string> addUnsupported,
        Action<string, string> addNotPresent,
        Action<string, string> addUnavailable)
    {
        try
        {
            var summaries = new List<EdidSummary>();
            using var displayRoot = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\DISPLAY");
            if (displayRoot is not null)
            {
                foreach (var modelKeyName in displayRoot.GetSubKeyNames())
                {
                    using var modelKey = displayRoot.OpenSubKey(modelKeyName);
                    if (modelKey is null)
                        continue;

                    foreach (var instanceName in modelKey.GetSubKeyNames())
                    {
                        using var parameters = modelKey.OpenSubKey($@"{instanceName}\Device Parameters");
                        if (parameters?.GetValue("EDID") is byte[] edid && ParseEdidSummary(edid) is { } summary)
                            summaries.Add(summary);
                    }
                }
            }

            var distinct = summaries
                .GroupBy(item => (item.ManufacturerId, item.ProductCode, item.DisplayName))
                .Select(group => group.First())
                .Take(6)
                .ToList();
            if (distinct.Count == 0)
            {
                addNotPresent("Display EDID chromaticity", "no EDID blocks readable");
                return;
            }

            var description = string.Join("; ", distinct.Select(item =>
            {
                var namePart = string.IsNullOrWhiteSpace(item.DisplayName) ? string.Empty : $" {item.DisplayName}";
                return $"{item.ManufacturerId}/0x{item.ProductCode:X4}{namePart} ({item.ChromaticitySummary})";
            }));
            if (distinct.Any(item => item.HasValidChromaticity))
                addOk("Display EDID chromaticity", description);
            else
                addUnsupported("Display EDID chromaticity", description);
        }
        catch (Exception exception)
        {
            addUnavailable("Display EDID chromaticity", $"probe failed ({exception.Message})");
        }
    }

    private static void ProbeReadOnlyWmiCommands(
        Action<string, string> addOk,
        Action<string, string> addUnsupported,
        Action<string, string> addAttention)
    {
        var probes = new (string Label, ulong Command)[]
        {
            ("Charge thresholds (0x1103)", 0x00001103),
            ("Keyboard backlight timeout (0x1206)", 0x00001206),
            ("Performance mode (0x0E04)", 0x00000E04),
            ("Fan 0 speed (0x0802)", 0x00000802),
            ("Fan 1 speed (0x010802)", 0x00010802),
            ("CPU temp zone 0 (0x0202)", 0x00000202),
            ("Charger contract port 0 mV (0x0902)", 0x00000902),
            ("Charger contract port 0 mA (0x100902)", 0x00100902),
            ("Charger contract port 1 mV (0x010902)", 0x00010902),
            ("Charger contract port 1 mV alt (0x001902)", 0x00001902),
            ("Charger contract port 1 mA (0x110902)", 0x00110902),
            ("dGPU probe (0x2B06)", 0x00002B06),
            ("Charger 200W flag (0x3C06)", 0x00003C06),
            ("CPU type (0x0C03)", 0x00000C03),
            ("CPU PL1 / 0x0C03 arg1 (0x10C03)", 0x00010C03),
            ("ODVP5 (0x050E03)", 0x00050E03),
            ("BIOS switch 0 (0x240105)", 0x00240105),
            ("BIOS switch 1 (0x250105)", 0x00250105),
            ("BIOS switch 2 (0x260105)", 0x00260105),
            ("BIOS switch 3 (0x270105)", 0x00270105),
            ("BIOS color calibration (0x2C06)", 0x00002C06),
            // Strictly read-only diagnostics from PowerPolicyPlugin / HSPPPlugin / HardwareSdk.
            // Never probe 0x1303 (SmartCharge vs GetCoreNumber collision) or 0x0E06 (near driver write command).
            ("EC PROCHOT log (0x1B06)", 0x00001B06),
            ("ChargerTurbo status (0x3406)", 0x00003406),
            ("I2C lock / PD stop-charge (0x3F06)", 0x00003F06),
            ("VR work mode (0x1007)", 0x00001007),
            ("Platform TDP (0x0B03)", 0x00000B03),
            ("Battery status ext id=0 (0x0C02)", 0x00000C02),
            ("Charge IC status id=0 (0x0D02)", 0x00000D02),
            ("Power state (0x1704)", 0x00001704),
            ("Perf mode alt (0x1204)", 0x00001204),
            ("AC_OUT state (0x2606)", 0x00002606),
            ("SmartCharge AC duration hrs (0x1403)", 0x00001403),
            ("SmartCharge mode (0x1603)", 0x00001603),
            // Extended 0x0202 thermal zones (raw byte previews; mappings vary by platform).
            ("Temp zone 0x01 (GPU/Charger/Bat)", 0x00010202),
            ("Temp zone 0x02 (SOC NTC)", 0x00020202),
            ("Temp zone 0x05 (SOC NTC / GPU)", 0x00050202),
            ("Temp zone 0x06 (SOC / GPU NTC)", 0x00060202),
            ("Temp zone 0x07 (Type-C NTC)", 0x00070202),
            ("Temp zone 0x08 (Charger NTC)", 0x00080202),
            ("Temp zone 0x0B (DDR NTC)", 0x000B0202),
            ("Temp zone 0x0E (Battery NTC)", 0x000E0202),
            ("Temp zone 0x0F (Ambience NTC)", 0x000F0202),
            ("Temp zone 0x15 (Type-C NTC 2)", 0x00150202),
            ("Temp zone 0x16 (SOC NTC 2)", 0x00160202),
            ("Temp zone 0x1A (Battery MOS)", 0x001A0202),
            ("Temp zone 0x2B (dGPU alt)", 0x002B0202)
        };

        try
        {
            using var session = new HonorWmiSession();
            foreach (var (label, command) in probes)
            {
                try
                {
                    var output = session.Call(command, logFailure: false);
                    var preview = FormatBytePreview(output, maxBytes: 6);
                    addOk($"WMI read {label}", preview);
                }
                catch (HonorWmiCommandException exception)
                {
                    addUnsupported($"WMI read {label}", $"unsupported (code {exception.ErrorCode})");
                }
                catch (Exception exception)
                {
                    addAttention($"WMI read {label}", $"call error ({exception.Message})");
                }
            }
        }
        catch (Exception exception)
        {
            addAttention("WMI read-only snapshot", $"session failed ({exception.Message})");
        }
    }

    private static void AppendCachedSnapshotSummary(
        Action<string, string> addOk,
        Action<string, string> addUnsupported)
    {
        var raw = HardwareSettings.ReadTooltipState().SensorSnapshot;
        if (!HardwareSensorSnapshot.TryParse(raw, out var snapshot))
        {
            addUnsupported("Cached WMI sensor snapshot", "none recorded yet");
            return;
        }

        addOk("Cached WMI sensor snapshot", FormatCachedSnapshotSummary(snapshot));
    }

    private static string? ReadProcessorName()
    {
        using var searcher = TimedSearcher("SELECT Name FROM Win32_Processor");
        using var results = searcher.Get();
        foreach (ManagementBaseObject item in results)
        {
            using (item)
            {
                var name = item["Name"]?.ToString();
                if (!string.IsNullOrWhiteSpace(name))
                    return name.Trim();
            }
        }
        return null;
    }

    /// <summary>
    /// Formats a compact, sanitized CPU label (stripping integrated-GPU suffixes and
    /// unexpected punctuation) plus its normalized catalog tier (e.g. R5, R7, U7).
    /// </summary>
    internal static string FormatCpuSummary(string? rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName))
            return "unknown";

        var cleaned = rawName.Trim();
        var withIndex = cleaned.IndexOf(" w/", StringComparison.OrdinalIgnoreCase);
        if (withIndex > 0)
            cleaned = cleaned[..withIndex].Trim();
        var withComma = cleaned.IndexOf(" with ", StringComparison.OrdinalIgnoreCase);
        if (withComma > 0)
            cleaned = cleaned[..withComma].Trim();
        var filtered = new string(cleaned
            .Where(ch => char.IsLetterOrDigit(ch) || ch is ' ' or '-' or '.' or '(' or ')')
            .ToArray());
        filtered = System.Text.RegularExpressions.Regex.Replace(filtered, @"\s+", " ").Trim();
        if (filtered.Length > 64)
            filtered = filtered[..64].TrimEnd();
        if (filtered.Length == 0)
            return "unknown";

        var tiers = DriverUpdateService.ExtractProcessorTiers(rawName);
        if (tiers.Count == 0)
            return filtered;

        var tierList = string.Join(',', tiers.OrderBy(tier => tier, StringComparer.OrdinalIgnoreCase));
        return $"{filtered} (tier={tierList})";
    }

    internal static string FormatCachedSnapshotSummary(HardwareSensorSnapshot snapshot)
    {
        var age = snapshot.IsFresh ? "fresh" : "stale";
        return $"{age}, cpu={snapshot.CpuTemperature?.ToString() ?? "n/a"} C, bat={snapshot.BatteryTemperature?.ToString() ?? "n/a"} C, "
            + $"fan1={snapshot.Fan1Rpm?.ToString() ?? "n/a"}, fan2={snapshot.Fan2Rpm?.ToString() ?? "n/a"}, "
            + $"backlight={snapshot.KeyboardBacklightMode?.ToString() ?? "n/a"}, "
            + $"limits={snapshot.ChargeStart?.ToString() ?? "n/a"}/{snapshot.ChargeEnd?.ToString() ?? "n/a"}, "
            + $"perf={snapshot.PerformanceMode?.ToString() ?? "n/a"}, "
            + $"fnLock={snapshot.FnLockMode?.ToString() ?? "n/a"}, "
            + $"lidOpen={snapshot.LidOpenPowerOn?.ToString() ?? "n/a"}, "
            + $"timeout={snapshot.KeyboardBacklightTimeout?.ToString() ?? "n/a"}";
    }

    private static void AppendUnknownEventCodes(
        Action<string, string> addOk,
        Action<string, string> addUnsupported)
    {
        try
        {
            var codes = UnknownEventCodesProvider?.Invoke() ?? [];
            if (codes.Count == 0)
            {
                addUnsupported("Observed unknown OemWMIEvent", "none this session");
                return;
            }

            addOk("Observed unknown OemWMIEvent", string.Join(", ", codes.Select(code => $"0x{code:X}")));
        }
        catch (Exception exception)
        {
            addUnsupported("Observed unknown OemWMIEvent", $"unavailable ({exception.Message})");
        }
    }

    private static void AppendDiagnosticEventCodes(
        Action<string, string> addOk,
        Action<string, string> addUnsupported)
    {
        try
        {
            var codes = DiagnosticEventCodesProvider?.Invoke() ?? [];
            if (codes.Count == 0)
            {
                addUnsupported("Observed diagnostic OemWMIEvent", "none this session");
                return;
            }

            addOk("Observed diagnostic OemWMIEvent", string.Join(", ", codes.Select(code => $"0x{code:X}")));
        }
        catch (Exception exception)
        {
            addUnsupported("Observed diagnostic OemWMIEvent", $"unavailable ({exception.Message})");
        }
    }

    private static void ProbeCameraAndAudioIds(
        Action<string, string> addOk,
        Action<string, string> addNotPresent,
        Action<string, string> addUnavailable)
    {
        try
        {
            var cameraIds = QueryPnpHardwareIdTokens("SELECT PNPDeviceID FROM Win32_PnPEntity WHERE PNPClass='Camera' OR PNPClass='Image'");
            bool hasAsvid;
            using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\HONOR\ASvidDMFT\Settings"))
                hasAsvid = key is not null;

            if (cameraIds.Count > 0 || hasAsvid)
                addOk("Camera IDs & ASvidDMFT",
                    $"ids={(cameraIds.Count > 0 ? string.Join(", ", cameraIds) : "none")}, ASvidDMFT={(hasAsvid ? "present" : "absent")}");
            else
                addNotPresent("Camera IDs & ASvidDMFT", "none detected");
        }
        catch (Exception exception)
        {
            addUnavailable("Camera IDs & ASvidDMFT", $"probe failed ({exception.Message})");
        }

        try
        {
            var audioIds = QueryPnpHardwareIdTokens("SELECT PNPDeviceID FROM Win32_PnPEntity WHERE PNPClass='MEDIA'");
            if (audioIds.Count > 0)
                addOk("Audio hardware IDs", string.Join(", ", audioIds));
            else
                addNotPresent("Audio hardware IDs", "none detected");
        }
        catch (Exception exception)
        {
            addUnavailable("Audio hardware IDs", $"probe failed ({exception.Message})");
        }
    }

    /// <summary>
    /// Extracts sanitized tokens for ambient light sensors without exposing full instance paths.
    /// </summary>
    internal static IReadOnlyList<string> ExtractAlsHardwareTokens(string? pnpDeviceId, string? name)
    {
        var isAls = (!string.IsNullOrWhiteSpace(pnpDeviceId)
                && pnpDeviceId.Contains("ACPI0008", StringComparison.OrdinalIgnoreCase))
            || (!string.IsNullOrWhiteSpace(name)
                && (name.Contains("Ambient Light", StringComparison.OrdinalIgnoreCase)
                    || name.Contains("Light Sensor", StringComparison.OrdinalIgnoreCase)
                    || name.Contains("Illuminance", StringComparison.OrdinalIgnoreCase)
                    || System.Text.RegularExpressions.Regex.IsMatch(name, @"\bALS\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase)));
        if (!isAls)
            return [];

        var tokens = new List<string>();
        if (!string.IsNullOrWhiteSpace(pnpDeviceId)
            && pnpDeviceId.Contains("ACPI0008", StringComparison.OrdinalIgnoreCase))
            tokens.Add("ACPI0008");
        tokens.AddRange(ExtractHardwareIdTokens(pnpDeviceId));
        return tokens.Count > 0
            ? tokens.Distinct(StringComparer.Ordinal).ToArray()
            : ["SENSOR_ALS"];
    }

    /// <summary>
    /// Parses a base 128-byte EDID block strictly skipping binary serial bytes (12-15) and
    /// ASCII serial descriptors (tag 0xFF) so no panel serial number enters reports.
    /// </summary>
    internal static EdidSummary? ParseEdidSummary(ReadOnlySpan<byte> edid)
    {
        if (edid.Length < 128)
            return null;

        // Standard 8-byte EDID header.
        if (edid[0] != 0x00 || edid[1] != 0xFF || edid[2] != 0xFF || edid[3] != 0xFF
            || edid[4] != 0xFF || edid[5] != 0xFF || edid[6] != 0xFF || edid[7] != 0x00)
            return null;

        var rawMfg = (edid[8] << 8) | edid[9];
        var c1 = (char)(((rawMfg >> 10) & 0x1F) + 'A' - 1);
        var c2 = (char)(((rawMfg >> 5) & 0x1F) + 'A' - 1);
        var c3 = (char)((rawMfg & 0x1F) + 'A' - 1);
        var manufacturer = new string([c1, c2, c3]);
        var productCode = (ushort)(edid[10] | (edid[11] << 8));

        string? displayName = null;
        for (var offset = 54; offset <= 108; offset += 18)
        {
            // Only inspect descriptor tag 0xFC (monitor name); skip 0xFF (serial) and 0xFE (arbitrary text).
            if (edid[offset] == 0x00 && edid[offset + 1] == 0x00 && edid[offset + 2] == 0x00
                && edid[offset + 3] == 0xFC && edid[offset + 4] == 0x00)
            {
                var chars = new StringBuilder(13);
                for (var i = 5; i < 18; i++)
                {
                    var b = edid[offset + i];
                    if (b == 0x0A || b == 0x00)
                        break;
                    if (b >= 0x20 && b <= 0x7E)
                        chars.Append((char)b);
                }
                var cleaned = chars.ToString().Trim();
                if (cleaned.Length > 0)
                    displayName = cleaned.Length > 24 ? cleaned[..24] : cleaned;
            }
        }

        var rgLow = edid[25];
        var bwLow = edid[26];
        var rx = ((edid[27] << 2) | ((rgLow >> 6) & 0x03)) / 1024.0;
        var ry = ((edid[28] << 2) | ((rgLow >> 4) & 0x03)) / 1024.0;
        var gx = ((edid[29] << 2) | ((rgLow >> 2) & 0x03)) / 1024.0;
        var gy = ((edid[30] << 2) | (rgLow & 0x03)) / 1024.0;
        var bx = ((edid[31] << 2) | ((bwLow >> 6) & 0x03)) / 1024.0;
        var by = ((edid[32] << 2) | ((bwLow >> 4) & 0x03)) / 1024.0;
        var wx = ((edid[33] << 2) | ((bwLow >> 2) & 0x03)) / 1024.0;
        var wy = ((edid[34] << 2) | (bwLow & 0x03)) / 1024.0;

        var valid = DisplayColorProfile.ParseEdidPrimaries(edid) is not null;
        var summary = valid
            ? string.Create(CultureInfo.InvariantCulture,
                $"chroma=valid R({rx:0.000},{ry:0.000}) G({gx:0.000},{gy:0.000}) B({bx:0.000},{by:0.000}) W({wx:0.000},{wy:0.000})")
            : "chroma=invalid";
        return new EdidSummary(manufacturer, productCode, displayName, valid, summary);
    }

    internal static IReadOnlyList<string> DetectAudioComponentNames(IEnumerable<string> evidence)
    {
        var known = new[] { "Awinic", "Histen", "Nahimic", "DTS", "ForteMedia", "Senary", "Elevoc" };
        var matched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var text in evidence)
        {
            if (string.IsNullOrWhiteSpace(text))
                continue;
            foreach (var name in known)
            {
                if (name.Equals("DTS", StringComparison.OrdinalIgnoreCase)
                    ? System.Text.RegularExpressions.Regex.IsMatch(text, @"\bDTS\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
                    : text.Contains(name, StringComparison.OrdinalIgnoreCase))
                    matched.Add(name);
            }
        }
        return matched.OrderBy(item => item, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    internal static SelfTestCounts CountLineStatuses(string reportText)
    {
        int supported = 0, unsupported = 0, notPresent = 0, unavailable = 0, unverified = 0, attention = 0;
        foreach (var rawLine in reportText.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (rawLine.StartsWith("- [OK] ", StringComparison.Ordinal)) supported++;
            else if (rawLine.StartsWith("- [--] ", StringComparison.Ordinal)) unsupported++;
            else if (rawLine.StartsWith("- [NP] ", StringComparison.Ordinal)) notPresent++;
            else if (rawLine.StartsWith("- [UA] ", StringComparison.Ordinal)) unavailable++;
            else if (rawLine.StartsWith("- [UV] ", StringComparison.Ordinal)) unverified++;
            else if (rawLine.StartsWith("- [!] ", StringComparison.Ordinal)) attention++;
        }
        return new SelfTestCounts(supported, unsupported, notPresent, unavailable, unverified, attention);
    }

    private static List<string> QueryPnpHardwareIdTokens(string query)
    {
        var tokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var searcher = TimedSearcher(query);
        using var results = searcher.Get();
        foreach (ManagementBaseObject item in results)
        {
            using (item)
            {
                foreach (var token in ExtractHardwareIdTokens(item["PNPDeviceID"]?.ToString()))
                    tokens.Add(token);
            }
        }

        return tokens.OrderBy(item => item, StringComparer.OrdinalIgnoreCase).Take(12).ToList();
    }

    /// <summary>
    /// Extracts only vendor/product/subsystem identifiers (VID/PID, VEN/DEV, SUBSYS) from a
    /// PnP device instance ID so serial numbers and path segments never enter reports.
    /// </summary>
    internal static IReadOnlyList<string> ExtractHardwareIdTokens(string? pnpDeviceId)
    {
        if (string.IsNullOrWhiteSpace(pnpDeviceId))
            return [];

        var matches = System.Text.RegularExpressions.Regex.Matches(
            pnpDeviceId,
            @"(?:VID_[0-9A-Fa-f]{4}&PID_[0-9A-Fa-f]{4}|VEN_[0-9A-Fa-f]{4}&DEV_[0-9A-Fa-f]{4}|SUBSYS_[0-9A-Fa-f]{8})",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (matches.Count == 0)
            return [];

        return matches
            .Select(match => match.Value.ToUpperInvariant())
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    internal static string FormatWatts(double watts)
        => $"{watts.ToString("0.0", CultureInfo.InvariantCulture)} W";

    internal static string FormatBytePreview(byte[] output, int maxBytes = 6)
    {
        if (output.Length == 0)
            return "len=0";

        var count = Math.Min(output.Length, Math.Max(0, maxBytes));
        var hex = string.Join(' ', output.Take(count).Select(b => b.ToString("X2", CultureInfo.InvariantCulture)));
        return $"len={output.Length}, bytes=[{hex}]";
    }

    private static IReadOnlyList<string> ListHonorColorProfileNames(string colorDirectory)
        => Directory.Exists(colorDirectory)
            ? FilterHonorIccNames(Directory.EnumerateFiles(colorDirectory))
            : [];

    /// <summary>
    /// Returns only OEM-named ICC/ICM basenames so personal monitor calibration filenames
    /// (which often carry user names or monitor serials) never enter shared reports.
    /// </summary>
    internal static IReadOnlyList<string> FilterHonorIccNames(IEnumerable<string> paths)
        => paths
            .Select(Path.GetFileName)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name!)
            .Where(name =>
            {
                var ext = Path.GetExtension(name);
                if (!ext.Equals(".icc", StringComparison.OrdinalIgnoreCase)
                    && !ext.Equals(".icm", StringComparison.OrdinalIgnoreCase))
                    return false;
                return name.Contains("honor", StringComparison.OrdinalIgnoreCase)
                    || name.Contains("huawei", StringComparison.OrdinalIgnoreCase)
                    || name.Contains("magic", StringComparison.OrdinalIgnoreCase)
                    || name.Contains("native", StringComparison.OrdinalIgnoreCase);
            })
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .Take(8)
            .ToArray();

    /// <summary>
    /// Keeps short region/SKU codes (such as C233) visible when HONOR's registry CVersion is
    /// absent, while redacting longer unexpected strings that could carry device identifiers.
    /// </summary>
    internal static string FormatFallbackSku(string? raw)
    {
        var cleaned = CleanIdentityValue(raw);
        if (cleaned is null)
            return "absent";

        if (System.Text.RegularExpressions.Regex.IsMatch(cleaned, @"^C\d{2,4}[A-Za-z0-9_-]{0,8}$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
            || (cleaned.Length <= 12 && !System.Text.RegularExpressions.Regex.IsMatch(cleaned, @"\d{6,}")))
            return cleaned;

        return "present (redacted)";
    }

    private static (string Vendor, string Model, string BaseBoard, string DeviceTypeEx, string CVersion, string SystemSku, string BiosVersion) ReadSystemIdentity()
    {
        var vendor = "Unknown";
        var model = "Unknown";
        var baseBoard = "Unknown";
        var deviceTypeEx = "Unknown";
        var cVersion = "Unknown";
        string? rawSystemSku = null;
        var bios = "Unknown";

        try
        {
            using var honorKey = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\HONOR\BIOS");
            deviceTypeEx = CleanIdentityValue(honorKey?.GetValue("DeviceTypeEx")?.ToString()) ?? deviceTypeEx;
            cVersion = CleanIdentityValue(honorKey?.GetValue("CVersion")?.ToString()) ?? cVersion;
        }
        catch (Exception)
        {
        }

        try
        {
            using var csSearcher = TimedSearcher("SELECT Manufacturer, Model, SystemFamily, SystemSKUNumber FROM Win32_ComputerSystem");
            using var csResults = csSearcher.Get();
            var cs = csResults.Cast<ManagementObject>().FirstOrDefault();
            if (cs is not null)
            {
                vendor = CleanIdentityValue(cs["Manufacturer"]?.ToString()) ?? vendor;
                model = CleanIdentityValue(cs["Model"]?.ToString())
                    ?? CleanIdentityValue(cs["SystemFamily"]?.ToString())
                    ?? model;
                rawSystemSku = cs["SystemSKUNumber"]?.ToString();
                cs.Dispose();
            }
        }
        catch (Exception)
        {
        }

        if (CleanIdentityValue(rawSystemSku) is null)
        {
            try
            {
                rawSystemSku = Registry.GetValue(
                    @"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS", "SystemSKU", null)?.ToString();
            }
            catch (Exception)
            {
            }
        }

        try
        {
            using var boardSearcher = TimedSearcher("SELECT Product FROM Win32_BaseBoard");
            using var boardResults = boardSearcher.Get();
            var board = boardResults.Cast<ManagementObject>().FirstOrDefault();
            if (board is not null)
            {
                baseBoard = CleanIdentityValue(board["Product"]?.ToString()) ?? baseBoard;
                board.Dispose();
            }
        }
        catch (Exception)
        {
        }

        try
        {
            using var biosSearcher = TimedSearcher("SELECT SMBIOSBIOSVersion FROM Win32_BIOS");
            using var biosResults = biosSearcher.Get();
            var b = biosResults.Cast<ManagementObject>().FirstOrDefault();
            if (b is not null)
            {
                bios = CleanIdentityValue(b["SMBIOSBIOSVersion"]?.ToString()) ?? bios;
                b.Dispose();
            }
        }
        catch (Exception)
        {
        }

        return (vendor, model, baseBoard, deviceTypeEx, cVersion, FormatFallbackSku(rawSystemSku), bios);
    }

    private static string? CleanIdentityValue(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var trimmed = value.Trim();
        if (trimmed.Equals("To be filled by O.E.M.", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("Default string", StringComparison.OrdinalIgnoreCase))
            return null;

        return trimmed;
    }

    internal static string Sanitize(string text)
        => SanitizeText(
            text,
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.UserName,
            Environment.MachineName);

    internal static string SanitizeText(string text, string? userProfile, string? userName, string? machineName)
    {
        if (string.IsNullOrEmpty(text))
            return text;

        var result = text;
        if (!string.IsNullOrEmpty(userProfile))
            result = result.Replace(userProfile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);

        result = ReplaceSensitiveToken(result, userName, "<USER>");
        result = ReplaceSensitiveToken(result, machineName, "<HOST>");
        return result;
    }

    private static string ReplaceSensitiveToken(string text, string? token, string replacement)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length < 2)
            return text;

        var escaped = System.Text.RegularExpressions.Regex.Escape(token);
        // Short 2-3 character names (such as "Al", "PC", "IO") collide with technical words in
        // hardware reports if replaced everywhere; match them only in path/account contexts.
        var pattern = token.Length < 4
            ? $@"(?<=[\\/]){escaped}(?=[\\/:\s]|$)"
            : $@"(?<![A-Za-z0-9]){escaped}(?![A-Za-z0-9])";

        return System.Text.RegularExpressions.Regex.Replace(
            text,
            pattern,
            replacement,
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }

    private static bool IsProcessElevated()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    private static bool SafeCheck(Func<bool> func, out string? error)
    {
        try
        {
            error = null;
            return func();
        }
        catch (Exception exception)
        {
            error = exception.Message;
            return false;
        }
    }

    private static T? SafeCall<T>(Func<T> func, out string? error)
    {
        try
        {
            error = null;
            return func();
        }
        catch (Exception exception)
        {
            error = exception.Message;
            return default;
        }
    }

    /// <summary>
    /// Applies the OEM ICC whitelist to the currently associated profile name on the success
    /// branch as well so personal calibration filenames never leak into shared reports.
    /// </summary>
    internal static string FormatAssociatedIccForReport(string? associated)
    {
        if (string.IsNullOrWhiteSpace(associated))
            return "none";

        var filtered = FilterHonorIccNames([associated]);
        return filtered.Count > 0 ? filtered[0] : "custom (name redacted)";
    }

    internal static void WriteReportAtomically(string outputPath, string reportText, int generation)
    {
        lock (WriteGate)
        {
            if (generation != Volatile.Read(ref _activeGeneration))
                return;

            var directory = Path.GetDirectoryName(outputPath)!;
            Directory.CreateDirectory(directory);
            var tempPath = $"{outputPath}.{generation}.tmp";
            try
            {
                File.WriteAllText(tempPath, reportText, Encoding.UTF8);
                File.Move(tempPath, outputPath, overwrite: true);
            }
            finally
            {
                try
                {
                    if (File.Exists(tempPath))
                        File.Delete(tempPath);
                }
                catch (IOException)
                {
                }
            }
        }
    }

    internal static void ForgetRun(Task<SelfTestReport> run)
    {
        lock (RunGate)
        {
            if (ReferenceEquals(_activeRun, run))
                _activeRun = null;
        }
    }

    private static ManagementObjectSearcher TimedSearcher(string query, int timeoutSeconds = 5)
    {
        var searcher = new ManagementObjectSearcher(query);
        var timeout = TimeSpan.FromSeconds(timeoutSeconds);
        searcher.Options.Timeout = timeout;
        searcher.Scope.Options.Timeout = timeout;
        return searcher;
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<System.Reflection.MethodInfo, byte> RunningProbes = new();

    private static T RunBoundedProbe<T>(Func<T> func, TimeSpan timeout)
    {
        // The timeout only bounds the caller. Keep the native worker registered until
        // it really exits so retrying a report cannot accumulate hung RPC calls.
        if (!RunningProbes.TryAdd(func.Method, 0))
            throw new TimeoutException();
        var worker = Task.Run(() =>
        {
            try { return func(); }
            finally { RunningProbes.TryRemove(func.Method, out _); }
        });
        _ = worker.ContinueWith(failed => _ = failed.Exception, CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return worker.WaitAsync(timeout).GetAwaiter().GetResult();
    }

    internal static T? SafeCallWithTimeout<T>(Func<T> func, TimeSpan timeout, out bool timedOut, out string? error)
    {
        timedOut = false;
        error = null;
        try
        {
            return RunBoundedProbe(func, timeout);
        }
        catch (TimeoutException)
        {
            timedOut = true;
            error = "probe timed out";
            return default;
        }
        catch (Exception exception)
        {
            error = exception.Message;
            return default;
        }
    }

    internal static T? SafeCallStructWithTimeout<T>(Func<T> func, TimeSpan timeout, out bool timedOut, out string? error) where T : struct
    {
        timedOut = false;
        error = null;
        try
        {
            return RunBoundedProbe(func, timeout);
        }
        catch (TimeoutException)
        {
            timedOut = true;
            error = "probe timed out";
            return null;
        }
        catch (Exception exception)
        {
            error = exception.Message;
            return null;
        }
    }

    private static T? SafeCallStruct<T>(Func<T> func, out string? error) where T : struct
    {
        try
        {
            error = null;
            return func();
        }
        catch (Exception exception)
        {
            error = exception.Message;
            return null;
        }
    }
}
