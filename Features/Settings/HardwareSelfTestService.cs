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
            AddOk("Battery telemetry (WMI)", $"{watts:0.0} W");
        else
            AddUnsupported("Battery telemetry (WMI)", "unavailable");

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
        if (SafeCall(() => NahimicAudio.IsAvailable, out _))
        {
            var profile = SafeCall(() => NahimicAudio.Current, out _);
            AddOk("Nahimic speaker presets", $"available, current={profile?.ToString() ?? "default"}");
        }
        else
        {
            AddUnsupported("Nahimic speaker presets", "unavailable");
        }

        if (SafeCall(() => MicrophoneSceneController.IsAvailable, out _))
        {
            var scene = SafeCall(MicrophoneSceneController.Read, out _);
            AddOk("Microphone pickup scenes", $"available, current={scene?.ToString() ?? "unknown"}");
        }
        else
        {
            AddUnsupported("Microphone pickup scenes", "unavailable");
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
        }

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
            var touchpadMatches = hidDevices
                .Where(dev => dev.UsagePage == 0xFF00
                    && dev.Usage == 0x0001
                    && TouchpadVendorLink.SupportedDevices.Any(pair =>
                        pair.Vendor == dev.VendorId && pair.Product == dev.ProductId))
                .Select(dev => $"VID_{dev.VendorId:X4}&PID_{dev.ProductId:X4} (In={dev.InputReportLength}/Out={dev.OutputReportLength})")
                .Distinct()
                .ToList();

            if (touchpadMatches.Count > 0)
                addOk("Touchpad vendor HID", string.Join(", ", touchpadMatches));
            else
                addUnsupported("Touchpad vendor HID", $"not found (total HID interfaces scanned: {hidDevices.Count})");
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
                addOk("HID Touchscreen", $"present (enabled={enabled?.ToString() ?? "unknown"})");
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
            addOk("Panel colour profile (ICC)", $"HonorNative.icc readable; associated={DisplayColorProfile.GetAssociated() ?? "none"}");
        else
            addUnsupported("Panel colour profile (ICC)", $"fileExists={hasIcc}, primariesParsed={hasPrimaries}");

        if (SafeCall(PixelTransformation.IsAvailable, out _))
        {
            var modeCount = Enum.GetValues<EyeCareColorSpace>().Count(ColorModeController.IsModeAvailable);
            addOk("Intel 3D LUT (ControlLib)", $"available, supported colour modes={modeCount}/{Enum.GetValues<EyeCareColorSpace>().Length}");
        }
        else
        {
            addUnsupported("Intel 3D LUT (ControlLib)", "unavailable");
        }

        var (gammaTotal, gammaReadable) = GammaRamp.ProbeReadSupport();
        if (gammaTotal > 0 && gammaReadable == gammaTotal)
            addOk("Display GammaRamp", $"readable on {gammaReadable}/{gammaTotal} screen(s)");
        else if (gammaTotal > 0)
            addAttention("Display GammaRamp", $"readable on {gammaReadable}/{gammaTotal} screen(s)");
        else
            addUnsupported("Display GammaRamp", "no desktop screens found");
    }

    private static (string Vendor, string Model, string BiosVersion) ReadSystemIdentity()
    {
        var vendor = "Unknown";
        var model = "Unknown";
        var bios = "Unknown";

        try
        {
            using var csSearcher = new ManagementObjectSearcher("SELECT Manufacturer, Model, SystemFamily FROM Win32_ComputerSystem");
            using var csResults = csSearcher.Get();
            var cs = csResults.Cast<ManagementObject>().FirstOrDefault();
            if (cs is not null)
            {
                vendor = (cs["Manufacturer"]?.ToString() ?? vendor).Trim();
                model = (cs["Model"]?.ToString() ?? cs["SystemFamily"]?.ToString() ?? model).Trim();
                cs.Dispose();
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
                bios = (b["SMBIOSBIOSVersion"]?.ToString() ?? bios).Trim();
                b.Dispose();
            }
        }
        catch (Exception)
        {
        }

        return (vendor, model, bios);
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
