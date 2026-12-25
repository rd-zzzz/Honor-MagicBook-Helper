using System.Globalization;
using System.Management;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace HonorMagicBookHelper;

internal sealed record SelfTestReport(
    int SupportedCount,
    int UnsupportedCount,
    int AttentionCount,
    string FilePath,
    string ReportText);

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

    internal static string ReportPath => Path.Combine(Path.GetDirectoryName(AppLog.FilePath)!, ReportFileName);

    /// <summary>
    /// Optional provider wired by the tray context to include observed unknown/diagnostic
    /// OemWMIEvent codes from the current session without holding a hard reference to the
    /// watcher service.
    /// </summary>
    internal static Func<IReadOnlyList<uint>>? UnknownEventCodesProvider { get; set; }

    internal static Task<SelfTestReport> RunAsync() => Task.Run(Execute);

    private static SelfTestReport Execute()
    {
        var supported = 0;
        var unsupported = 0;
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
        AddNote($"Language: {L.Language}, System theme: {(SystemTheme.IsDark ? "Dark" : "Light")}");

        var elevated = IsProcessElevated();
        var tasksAvailable = SafeCheck(PrivilegedHardware.AreTasksAvailable, out var taskErr);
        if (tasksAvailable)
            AddOk("Privileged task", $"registered (process elevated={elevated})");
        else if (taskErr is null)
            AddAttention("Privileged task", $"not registered yet (process elevated={elevated})");
        else
            AddAttention("Privileged task", $"check failed ({taskErr})");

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
        var wmiDirectAccessible = ProbeHonorWmi(AddOk, AddUnsupported, AddAttention);
        ProbeAcpiAcl(wmiDirectAccessible, AddOk, AddAttention);

        var wmiBrightness = SafeCall(BrightnessController.Read, out var brightErr);
        if (wmiBrightness is { } lvl)
            AddOk("Internal WmiMonitorBrightness", $"{lvl}%");
        else if (brightErr is null)
            AddUnsupported("Internal WmiMonitorBrightness", "not reported");
        else
            AddAttention("Internal WmiMonitorBrightness", brightErr);

        var batteryWatts = SafeCall(() => PowerSensors.BatteryWatts(allowBlocking: true), out _);
        if (batteryWatts is { } watts)
            AddOk("Battery telemetry", $"{watts:0.0} W");
        else
            AddUnsupported("Battery telemetry", "unavailable");

        if (SafeCall(PowerSensors.ProcessorAvailable, out _))
        {
            var cpuWatts = PowerSensors.ProcessorWatts();
            AddOk("CPU energy meter (RAPL/PDH)", cpuWatts is { } w ? $"{w:0.1} W" : "counter ready (warming up)");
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
            AddUnsupported("Battery capacity", "unavailable");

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
        ProbeHidSubsystems(AddOk, AddUnsupported, AddAttention);

        // --- Display / Color / DDC-CI ---
        AddSection("Display, Colour & DDC/CI");
        ProbeDisplaySubsystems(AddOk, AddUnsupported, AddAttention);

        // --- Audio ---
        AddSection("Audio");
        if (SafeCall(() => SpeakerEffectController.IsAvailable, out _))
        {
            var backend = SpeakerEffectController.BackendDisplayName(SpeakerEffectController.ActiveBackend);
            var profile = SafeCall(() => SpeakerEffectController.Current, out _);
            AddOk("Speaker effect presets", $"available ({backend}), current={profile?.ToString() ?? "default"}");
        }
        else
        {
            var detail = SafeCall(SpeakerEffectController.ProbeDiagnosticsSummary, out var probeErr)
                ?? $"unavailable ({probeErr})";
            AddUnsupported("Speaker effect presets", detail);
        }

        if (SafeCall(() => MicrophoneSceneController.IsAvailable, out _))
        {
            var backend = MicrophoneSceneController.BackendDisplayName(MicrophoneSceneController.ActiveBackend);
            var scene = SafeCall(MicrophoneSceneController.Read, out _);
            AddOk("Microphone pickup scenes", $"available ({backend}), current={scene?.ToString() ?? "unknown"}");
        }
        else
        {
            var detail = SafeCall(MicrophoneSceneController.ProbeDiagnosticsSummary, out var probeErr)
                ?? $"unavailable ({probeErr})";
            AddUnsupported("Microphone pickup scenes", detail);
        }

        // --- Summary footer ---
        var header = new List<string>
        {
            "# Honor MagicBook Helper Compatibility Self-Test Report",
            $"Summary: Supported={supported}, Unsupported={unsupported}, Attention={attention}",
            "Privacy: Serial numbers, usernames, hostnames, user paths and personal audio names omitted."
        };
        header.AddRange(lines);
        var reportText = string.Join(Environment.NewLine, header) + Environment.NewLine;

        var outputPath = ReportPath;
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
        File.WriteAllText(outputPath, reportText, Encoding.UTF8);

        return new SelfTestReport(supported, unsupported, attention, outputPath, reportText);
    }

    private static bool ProbeHonorWmi(
        Action<string, string> addOk,
        Action<string, string> addUnsupported,
        Action<string, string> addAttention)
    {
        var classFound = false;
        try
        {
            var scope = new ManagementScope(@"\\.\root\wmi");
            scope.Connect();
            using var searcher = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT * FROM OemWMIMethod"));
            using var instances = searcher.Get();
            classFound = instances.Cast<ManagementObject>().Any();
        }
        catch (ManagementException exception) when (exception.ErrorCode == ManagementStatus.InvalidClass)
        {
            addUnsupported("BIOS WMI (OemWMIMethod)", "class not found");
            return false;
        }
        catch (Exception exception) when (HonorAcpiDirect.IsAccessDenied(exception))
        {
            var state = DeviceState.Read();
            var snapshotInfo = state.HasHardwareState ? "cached telemetry fresh" : "no live direct access without elevation";
            addAttention("BIOS WMI (OemWMIMethod)", $"present, direct user read denied ({snapshotInfo})");
            return false;
        }
        catch (Exception exception)
        {
            addAttention("BIOS WMI (OemWMIMethod)", $"query error ({exception.Message})");
            return false;
        }

        if (!classFound)
        {
            addUnsupported("BIOS WMI (OemWMIMethod)", "no WMI instance");
            return false;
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
            addAttention("BIOS WMI (OemWMIMethod)", $"present, direct user read denied ({snapshotInfo})");
        }
        catch (Exception exception)
        {
            addAttention("BIOS WMI (OemWMIMethod)", $"call error ({exception.Message})");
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
                addAttention("Lid-open power-on (0x1E06)", $"call error ({exception.Message})");
            }

            ProbeReadOnlyWmiCommands(addOk, addUnsupported, addAttention);
        }
        else
        {
            AppendCachedSnapshotSummary(addOk, addUnsupported);
        }

        AppendUnknownEventCodes(addOk, addUnsupported);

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

        return directAccessible;
    }

    private static void ProbeAcpiAcl(bool wmiDirectAccessible, Action<string, string> addOk, Action<string, string> addAttention)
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
                addAttention("ACPI-WMI direct ACL", "not granted yet (brightness/Fn key fallback applies)");
        }
        catch (Exception exception)
        {
            addAttention("ACPI-WMI direct ACL", $"restricted or not granted ({exception.Message})");
        }
    }

    private static void ProbeHidSubsystems(
        Action<string, string> addOk,
        Action<string, string> addUnsupported,
        Action<string, string> addAttention)
    {
        try
        {
            var hidDevices = HidDevice.Enumerate();
            var allowedTouchpads = TouchpadVendorLink.GetCandidateDevices();
            var touchpadMatches = hidDevices
                .Where(dev => dev.UsagePage == 0xFF00
                    && dev.Usage == 0x0001
                    && allowedTouchpads.Any(pair =>
                        pair.Vendor == dev.VendorId && pair.Product == dev.ProductId))
                .Select(dev => $"VID_{dev.VendorId:X4}&PID_{dev.ProductId:X4} (In={dev.InputReportLength}/Out={dev.OutputReportLength})")
                .Distinct()
                .ToList();
            var discoveryNote = SafeCall(TouchpadVendorLink.DescribeDiscovery, out _) ?? "discovery unavailable";

            if (touchpadMatches.Count > 0)
            {
                addOk("Touchpad vendor HID", $"{string.Join(", ", touchpadMatches)}; {discoveryNote}");
            }
            else
            {
                var candidates = hidDevices
                    .Where(dev => (dev.UsagePage == 0x000D && dev.Usage == 0x0005)
                        || (dev.UsagePage == 0xFF00 && dev.VendorId != 0))
                    .Select(dev => $"VID_{dev.VendorId:X4}&PID_{dev.ProductId:X4} (UP=0x{dev.UsagePage:X4}/U=0x{dev.Usage:X4})")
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
            addAttention("Touchpad vendor HID", $"scan failed ({exception.Message})");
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
                addUnsupported("HID Touchscreen", "not present");
            }
        }
        catch (Exception exception)
        {
            addAttention("HID Touchscreen", $"probe failed ({exception.Message})");
        }

        ProbeCameraAndAudioIds(addOk, addUnsupported, addAttention);
    }

    private static void ProbeDisplaySubsystems(
        Action<string, string> addOk,
        Action<string, string> addUnsupported,
        Action<string, string> addAttention)
    {
        var paths = SafeCall(DisplayTopology.QueryActivePaths, out _ ) ?? [];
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

        var externalMonitors = SafeCall(ExternalMonitorBrightness.ProbeAll, out var ddcErr) ?? [];
        if (ddcErr is not null)
        {
            addAttention("External DDC/CI brightness", ddcErr);
        }
        else if (externalMonitors.Count == 0)
        {
            addUnsupported("External DDC/CI brightness", "no external monitor connected");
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

        var hdr = SafeCall(AdvancedColor.IsEnabled, out _);
        if (hdr)
            addAttention("Advanced colour / HDR", "enabled (blocks gamma ramp / 3D LUT eye-comfort)");
        else
            addOk("Advanced colour / HDR", "off");

        var hasIcc = File.Exists(DisplayColorProfile.NativeProfilePath);
        var hasPrimaries = DisplayColorProfile.IsAvailable();
        if (hasIcc && hasPrimaries)
        {
            addOk("Panel colour profile (ICC)", $"HonorNative.icc readable; associated={DisplayColorProfile.GetAssociated() ?? "none"}");
        }
        else
        {
            var candidates = SafeCall(() => ListHonorColorProfileNames(DisplayColorProfile.ColorDirectoryPath), out _) ?? [];
            var extra = candidates.Count > 0 ? $"; honorProfiles=[{string.Join(", ", candidates)}]" : string.Empty;
            addUnsupported("Panel colour profile (ICC)", $"fileExists={hasIcc}, primariesParsed={hasPrimaries}{extra}");
        }

        if (SafeCall(PixelTransformation.IsAvailable, out _))
        {
            var has1d = SafeCall(PixelTransformation.IsOneDLutAvailable, out _);
            var modeCount = Enum.GetValues<EyeCareColorSpace>().Count(ColorModeController.IsModeAvailable);
            addOk("Intel 3D LUT (ControlLib)",
                $"available (1D LUT={(has1d ? "yes" : "no")}), supported colour modes={modeCount}/{Enum.GetValues<EyeCareColorSpace>().Length}");
        }
        else
        {
            var has1d = SafeCall(PixelTransformation.IsOneDLutAvailable, out _);
            addUnsupported("Intel 3D LUT (ControlLib)", has1d ? "3D LUT unavailable (1D LUT available)" : "unavailable (GDI Gamma fallback)");
        }

        var (gammaTotal, gammaReadable) = GammaRamp.ProbeReadSupport();
        if (gammaTotal > 0 && gammaReadable == gammaTotal)
            addOk("Display GammaRamp", $"readable on {gammaReadable}/{gammaTotal} screen(s)");
        else if (gammaTotal > 0)
            addAttention("Display GammaRamp", $"readable on {gammaReadable}/{gammaTotal} screen(s)");
        else
            addUnsupported("Display GammaRamp", "no desktop screens found");
    }

    private static void ProbeReadOnlyWmiCommands(
        Action<string, string> addOk,
        Action<string, string> addUnsupported,
        Action<string, string> addAttention)
    {
        var probes = new (string Label, ulong Command)[]
        {
            ("Charge thresholds (0x1103)", 0x00001103),
            ("Performance mode (0x0E04)", 0x00000E04),
            ("Fan 0 speed (0x0802)", 0x00000802),
            ("Fan 1 speed (0x010802)", 0x00010802),
            ("CPU temp zone 0 (0x0202)", 0x00000202),
            ("Charger contract port 0 mV (0x0902)", 0x00000902),
            ("Charger contract port 0 mA (0x100902)", 0x00100902),
            ("Charger contract port 1 mV (0x010902)", 0x00010902),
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
            ("BIOS color calibration (0x2C06)", 0x00002C06)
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

        var age = snapshot.IsFresh ? "fresh" : "stale";
        addOk("Cached WMI sensor snapshot",
            $"{age}, cpu={snapshot.CpuTemperature?.ToString() ?? "n/a"} C, bat={snapshot.BatteryTemperature?.ToString() ?? "n/a"} C, "
            + $"fan1={snapshot.Fan1Rpm?.ToString() ?? "n/a"}, fan2={snapshot.Fan2Rpm?.ToString() ?? "n/a"}, "
            + $"backlight={snapshot.KeyboardBacklightMode?.ToString() ?? "n/a"}, "
            + $"limits={snapshot.ChargeStart?.ToString() ?? "n/a"}/{snapshot.ChargeEnd?.ToString() ?? "n/a"}, "
            + $"perf={snapshot.PerformanceMode?.ToString() ?? "n/a"}, "
            + $"fnLock={snapshot.FnLockMode?.ToString() ?? "n/a"}, "
            + $"lidOpen={snapshot.LidOpenPowerOn?.ToString() ?? "n/a"}, "
            + $"chargerW={snapshot.ChargerWatts?.ToString() ?? "n/a"}");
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

    private static void ProbeCameraAndAudioIds(
        Action<string, string> addOk,
        Action<string, string> addUnsupported,
        Action<string, string> addAttention)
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
                addUnsupported("Camera IDs & ASvidDMFT", "none detected");
        }
        catch (Exception exception)
        {
            addAttention("Camera IDs & ASvidDMFT", $"probe failed ({exception.Message})");
        }

        try
        {
            var audioIds = QueryPnpHardwareIdTokens("SELECT PNPDeviceID FROM Win32_PnPEntity WHERE PNPClass='MEDIA'");
            if (audioIds.Count > 0)
                addOk("Audio hardware IDs", string.Join(", ", audioIds));
            else
                addUnsupported("Audio hardware IDs", "none detected");
        }
        catch (Exception exception)
        {
            addAttention("Audio hardware IDs", $"probe failed ({exception.Message})");
        }
    }

    private static List<string> QueryPnpHardwareIdTokens(string query)
    {
        var tokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var searcher = new ManagementObjectSearcher(query);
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
            using var csSearcher = new ManagementObjectSearcher("SELECT Manufacturer, Model, SystemFamily, SystemSKUNumber FROM Win32_ComputerSystem");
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
            using var boardSearcher = new ManagementObjectSearcher("SELECT Product FROM Win32_BaseBoard");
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
            using var biosSearcher = new ManagementObjectSearcher("SELECT SMBIOSBIOSVersion FROM Win32_BIOS");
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
}
