$ErrorActionPreference = 'Stop'

$root = $PSScriptRoot
$tempRoot = [System.IO.Path]::GetFullPath([System.IO.Path]::GetTempPath())
$tempDir = Join-Path $tempRoot ("HonorMagicBookHelperVerify_" + [System.Guid]::NewGuid().ToString('N'))
$tempDirCreated = $false

try {
    New-Item -ItemType Directory -Path $tempDir | Out-Null
    $tempDirCreated = $true

    $csproj = @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0-windows</TargetFramework>
    <UseWindowsForms>true</UseWindowsForms>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
    <RootNamespace>HonorMagicBookHelper</RootNamespace>
    <StartupObject>HonorMagicBookHelper.VerifyMain</StartupObject>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="System.Management" Version="10.0.0" />
    <PackageReference Include="System.ServiceProcess.ServiceController" Version="10.0.0" />
  </ItemGroup>
  <ItemGroup>
    <Compile Include="VerifyMain.cs" />
    <Compile Include="$root\**\*.cs" Exclude="$root\obj\**\*;$root\bin\**\*;$root\reverse_work\**\*;$root\media_work\**\*" />
  </ItemGroup>
</Project>
"@

    $programCs = @'
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace HonorMagicBookHelper;

internal static class VerifyMain
{
    private static int _passed;
    private static string _currentSuite = "Setup";

    [STAThread]
    private static int Main()
    {
        try
        {
            AppLog.UseDirectory(Path.Combine(AppContext.BaseDirectory, "logs"));
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            WindowsFormsSynchronizationContext.AutoInstall = false;
            VerifySuites();
            Console.WriteLine($"ALL {_passed} VERIFICATION SUITES PASSED.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"[FAIL] {_currentSuite} after {_passed} passed suites");
            Console.Error.WriteLine(exception);
            return 1;
        }
    }

    private static void VerifySuites()
    {
        Run("Verification.LogIsolation", VerifyLogIsolation);
        Run("ControlPanelForm.TryResolvePageShortcut", VerifyPageShortcuts);
        Run("ControlPanelForm.ShouldSaveBounds", VerifyShouldSaveBounds);
        Run("Controls.Accessibility", VerifyControlAccessibility);
        Run("WinKeyHookFilter", VerifyWinKeyHookFilter);
        Run("BrightnessRhythm.Scheduling", VerifyBrightnessRhythm);
        Run("BatteryProtectionController", VerifyBatteryProtection);
        Run("RefreshRateController", VerifyRefreshRates);
        Run("DisplayColorProfile", VerifyColorProfile);
        Run("HardwareSensorSnapshot", VerifySensorSnapshot);
        Run("LidOpenPowerOnController", VerifyLidOpenPowerOn);
        Run("PrivilegedHardware.ResumeAndPatch", VerifyPrivilegedResumeAndPatch);
        Run("DriverUpdateService.HostAndVersions", VerifyDriverHostAndVersions);
        Run("ApplicationUpdateService.ProxyRoute", VerifyProxyRoute);
        Run("ApplicationUpdateService.RateLimit", VerifyRateLimit);
        Run("DriverManagerForm.HaveComponentIdsChanged", VerifyDriverComponentDiff);
        Run("ResilientWmiWatcher.Backoff", VerifyWmiBackoff);
        Run("WindowsPowerModeService.Binding", VerifyWindowsPowerModeBinding);
        Run("HonorServices.ParsingAndFormatting", VerifyHonorServices);
        Run("AuditFixes.PureHelpers", VerifyAuditFixes);
        Run("OverviewPage.SensorHint", VerifySensorHint);
        Run("OverviewTileLayout", VerifyOverviewTileLayout);
        Run("Motion.NavPill", VerifyNavPillMotion);
        Run("NavItem.SelectionFade", VerifyNavSelectionFade);
        Run("Metrics.PanelDensity", VerifyPanelDensity);
        Run("OverviewTileLayout.AdaptiveGrid", VerifyAdaptiveTileGrid);
        Run("DeviceState.BatteryPercent", VerifyBatteryPercent);
        Run("BatteryCapacityReader.ParseBatteryInformation", VerifyBatteryCapacityIoctl);
        Run("HardwareSensors.NormalizeFanRpm", VerifyFanRpmFilter);
        Run("KeyboardBacklightController.FallbackForError", VerifyBacklightFallback);
        Run("PowerAlertService.ChargerEvents", VerifyChargerEventAlerts);
        Run("HardwareSelfTestService.SanitizedIds", VerifySelfTestHelpers);
        Run("SenaryMicrophoneBackends", VerifySenaryMicrophoneBackends);
        Run("TouchpadVendorLink.Discovery", VerifyTouchpadDiscovery);
        Run("ForteMediaMicrophoneBackend", VerifyForteMediaMicrophoneBackend);
        Run("SpeakerEffectBackends", VerifySpeakerEffectBackends);
        Run("CallNoiseReductionBackends", VerifyCallNoiseReductionBackends);
        Run("CallNoiseSyncService.Scheduling", VerifyCallNoiseSyncScheduling);
        Run("CallNoiseSyncService.SystemTimer", VerifyCallNoiseSyncSystemTimer);
        Run("BiosColorCalibration", VerifyBiosColorCalibration);
        Run("Batch1AuditFixes", VerifyBatch1AuditFixes);
        Run("Batch2AuditFixes", VerifyBatch2AuditFixes);
        Run("Batch3AuditFixes", VerifyBatch3AuditFixes);
        Run("Batch4AuditFixes", VerifyBatch4AuditFixes);
        Run("Batch5AuditFixes", VerifyBatch5AuditFixes);
        Run("Batch6AuditFixes", VerifyBatch6AuditFixes);
        Run("Batch7AuditFixes", VerifyBatch7AuditFixes);
        Run("Batch8AuditFixes", VerifyBatch8AuditFixes);
        Run("PostAuditReviewFixes", VerifyPostAuditReviewFixes);
        Run("ReviewFixes", VerifyReviewFixes);
        Run("OverviewReadAndScheduleRecovery", VerifyOverviewReadAndScheduleRecovery);
        Run("Overview.TouchscreenShortcut", () => VerifyTouchscreenTileReplacement().GetAwaiter().GetResult());
        Run("Performance.PowerUnlockCommand", VerifyPowerUnlockCommand);
        Run("Performance.FirmwareRejection", VerifyPerformanceRejection);
        Run("WakeRecovery.CommandResults", VerifyWakeCommandResults);
        Run("Performance.Rollback", VerifyPerformanceRollback);
        Run("DriverUpdateService.BrnH56CatalogAndOutcomes", VerifyBrnH56CatalogAndOutcomes);
        Run("DriverTransferService.ProgressAndState", VerifyDriverTransferProgressAndState);
        Run("DriverTransferService.ZipLimitsAndRoundTrip", VerifyDriverZipLimitsAndRoundTrip);
        Run("HardwareCapabilities.PolicyAndPersistence", VerifyHardwareCapabilities);
        Run("DriverUpdateService.MraCatalogAndBoundaries", VerifyMraCatalogAndBoundaries);
        Run("Performance.CapabilityGating", VerifyPerformanceCapabilityGating);
        Run("HardwareSelfTestService.EnhancedReportAndRedaction", VerifyEnhancedSelfTest);
        Run("MagneticCameraPolicy.Transitions", VerifyMagneticCameraPolicy);
        Run("WakeRecoveryPolicy.RetriesAndGuards", VerifyWakeRecoveryPolicy);
        Run("DisplayColorProfile.EdidFallbackAndPriority", VerifyEdidFallbackAndPriority);
        Run("AudioDiagnostics.Classification", VerifyAudioDiagnostics);
    }

    private static void Run(string name, Action body)
    {
        _currentSuite = name;
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        body();
        _passed++;
        Console.WriteLine($"[PASS] {name} ({stopwatch.ElapsedMilliseconds} ms)");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("Assertion failed: " + message);
    }

    private static void AssertEqual<T>(T actual, T expected, string message)
    {
        if (!EqualityComparer<T>.Default.Equals(actual, expected))
            throw new InvalidOperationException($"{message}: expected <{expected}>, got <{actual}>.");
    }

    private static void VerifyLogIsolation()
    {
        var expected = Path.Combine(AppContext.BaseDirectory, "logs", "HonorMagicBookHelper.log");
        AssertEqual(AppLog.FilePath, expected, "verification writes logs inside its temporary build");
        const string marker = "Verification log isolation marker";
        AppLog.Info(marker);
        Assert(File.ReadAllText(expected).Contains(marker, StringComparison.Ordinal),
            "production logger wrote the marker to the isolated log");
    }

    private static void VerifyPageShortcuts()
    {
        Assert(ControlPanelForm.TryResolvePageShortcut(Keys.Control | Keys.Tab, 0, 9, out var next), "Ctrl+Tab should resolve");
        AssertEqual(next, 1, "Ctrl+Tab from 0");
        Assert(ControlPanelForm.TryResolvePageShortcut(Keys.Control | Keys.Tab, 8, 9, out var wrapForward), "Ctrl+Tab wrap");
        AssertEqual(wrapForward, 0, "Ctrl+Tab wrap to 0");
        Assert(ControlPanelForm.TryResolvePageShortcut(Keys.Control | Keys.Shift | Keys.Tab, 0, 9, out var wrapBack), "Ctrl+Shift+Tab wrap");
        AssertEqual(wrapBack, 8, "Ctrl+Shift+Tab wrap to 8");
        Assert(ControlPanelForm.TryResolvePageShortcut(Keys.Alt | Keys.D3, 0, 9, out var alt3), "Alt+3");
        AssertEqual(alt3, 2, "Alt+3 maps to index 2");
        Assert(ControlPanelForm.TryResolvePageShortcut(Keys.Control | Keys.NumPad5, 0, 9, out var ctrlPad5), "Ctrl+NumPad5");
        AssertEqual(ctrlPad5, 4, "Ctrl+NumPad5 maps to index 4");
        Assert(!ControlPanelForm.TryResolvePageShortcut(Keys.Alt | Keys.D9, 0, 8, out _), "Out-of-range page index must not match");
        Assert(!ControlPanelForm.TryResolvePageShortcut(Keys.Control | Keys.Tab, 0, 0, out _), "Zero pages must not match");
        Assert(!ControlPanelForm.TryResolvePageShortcut(Keys.Control | Keys.Shift | Keys.D2, 0, 9, out _), "Ctrl+Shift+digit is not bound");

        Assert(ControlPanelForm.CanRunPendingReopen(disposed: false, hiding: false, closeAllowed: false, visible: true),
            "Pending rebuild reopens a visible live panel");
        Assert(!ControlPanelForm.CanRunPendingReopen(disposed: true, hiding: false, closeAllowed: false, visible: true),
            "Pending rebuild skips a disposed panel");
        Assert(!ControlPanelForm.CanRunPendingReopen(disposed: false, hiding: true, closeAllowed: false, visible: true),
            "Pending rebuild skips a panel sliding out");
        Assert(!ControlPanelForm.CanRunPendingReopen(disposed: false, hiding: false, closeAllowed: true, visible: true),
            "Pending rebuild skips a panel already closing");
        Assert(!ControlPanelForm.CanRunPendingReopen(disposed: false, hiding: false, closeAllowed: false, visible: false),
            "Pending rebuild skips a hidden panel");
    }

    private static void VerifyControlAccessibility()
    {
        using var slider = new FlatSlider { AccessibleName = "External Display", Value = 65 };
        AssertEqual(slider.AccessibilityObject.Role, AccessibleRole.Slider, "FlatSlider role");
        AssertEqual(slider.AccessibilityObject.Value, "65%", "FlatSlider initial value");
        slider.Value = 150;
        AssertEqual(slider.Value, 100, "FlatSlider clamp max");
        AssertEqual(slider.AccessibilityObject.Value, "100%", "FlatSlider clamped accessible value");

        using var stepper = new HourStepper { Caption = "Turn on at", Value = 8 };
        AssertEqual(stepper.AccessibilityObject.Role, AccessibleRole.SpinButton, "HourStepper role");
        AssertEqual(stepper.AccessibilityObject.Value, "08:00", "HourStepper value");
        AssertEqual(stepper.AccessibleName, "Turn on at", "HourStepper caption AccessibleName");

        using var scrollHost = new Form { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-20000, -20000), Size = new Size(300, 200) };
        var panel = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        panel.Controls.Add(new Panel { Location = new Point(0, 0), Size = new Size(200, 600) });
        scrollHost.Controls.Add(panel);
        scrollHost.Show();
        panel.PerformLayout();
        panel.AutoScrollPosition = new Point(0, 180);
        AssertEqual(-panel.AutoScrollPosition.Y, 180, "Scroll offset applied cleanly");
        scrollHost.Close();
    }

    private static void VerifyWinKeyHookFilter()
    {
        var filter = new WinKeyHookFilter();

        // Normal mode: LWin passes through without masking; Ctrl+Win toggles once on release.
        var downNormal = filter.ProcessKey(WinKeyLockMode.Normal, true, WinKeyHookFilter.VkLWin, true, false, false, 0, false, false, false, false);
        Assert(!downNormal.Suppress && !downNormal.EmitMaskKeyBeforePassThrough, "Normal LWin down");
        var upNormal = filter.ProcessKey(WinKeyLockMode.Normal, true, WinKeyHookFilter.VkLWin, false, true, false, 0, false, false, false, false);
        Assert(!upNormal.Suppress && !upNormal.ToggleLockMode, "Normal LWin up");

        // BlockAll: LWin down/up suppressed, own injected mask passes through.
        filter.Reset();
        var mask = filter.ProcessKey(WinKeyLockMode.BlockAll, true, WinKeyHookFilter.VkMask, true, false, true, WinKeyHookFilter.OwnExtraInfo, false, false, false, false);
        Assert(!mask.Suppress, "Own injected mask key must pass through");
        var blockDown = filter.ProcessKey(WinKeyLockMode.BlockAll, true, WinKeyHookFilter.VkLWin, true, false, false, 0, false, false, false, false);
        Assert(blockDown.Suppress, "BlockAll suppresses LWin down");
        var blockUp = filter.ProcessKey(WinKeyLockMode.BlockAll, true, WinKeyHookFilter.VkLWin, false, true, false, 0, false, false, false, false);
        Assert(blockUp.Suppress, "BlockAll suppresses matching LWin up");

        // BlockStandalone: Win+E leaves mask off; standalone Win emits mask before Win up.
        filter.Reset();
        _ = filter.ProcessKey(WinKeyLockMode.BlockStandalone, false, WinKeyHookFilter.VkLWin, true, false, false, 0, false, false, false, false);
        var aloneUp = filter.ProcessKey(WinKeyLockMode.BlockStandalone, false, WinKeyHookFilter.VkLWin, false, true, false, 0, false, false, false, false);
        Assert(!aloneUp.Suppress && aloneUp.EmitMaskKeyBeforePassThrough, "Standalone LWin up emits mask key");

        _ = filter.ProcessKey(WinKeyLockMode.BlockStandalone, false, WinKeyHookFilter.VkLWin, true, false, false, 0, false, false, false, false);
        _ = filter.ProcessKey(WinKeyLockMode.BlockStandalone, false, 'E', true, false, false, 0, false, false, false, false);
        var comboUp = filter.ProcessKey(WinKeyLockMode.BlockStandalone, false, WinKeyHookFilter.VkLWin, false, true, false, 0, false, false, false, false);
        Assert(!comboUp.Suppress && !comboUp.EmitMaskKeyBeforePassThrough, "Win+E up must not mask");

        // Ctrl+Win shortcut triggers toggle; Ctrl+Win+Right does not.
        filter.Reset();
        _ = filter.ProcessKey(WinKeyLockMode.Normal, true, WinKeyHookFilter.VkLWin, true, false, false, 0, true, true, false, false);
        var ctrlWinUp = filter.ProcessKey(WinKeyLockMode.Normal, true, WinKeyHookFilter.VkLWin, false, true, false, 0, true, true, false, false);
        Assert(ctrlWinUp.ToggleLockMode, "Ctrl+Win toggles lock mode");

        filter.Reset();
        _ = filter.ProcessKey(WinKeyLockMode.Normal, true, WinKeyHookFilter.VkLWin, true, false, false, 0, true, true, false, false);
        _ = filter.ProcessKey(WinKeyLockMode.Normal, true, (int)Keys.Right, true, false, false, 0, true, true, false, false);
        var ctrlWinRightUp = filter.ProcessKey(WinKeyLockMode.Normal, true, WinKeyHookFilter.VkLWin, false, true, false, 0, true, true, false, false);
        Assert(!ctrlWinRightUp.ToggleLockMode, "Ctrl+Win+Right must not toggle");
    }

    private static void VerifyBrightnessRhythm()
    {
        AssertEqual(BrightnessRhythm.ComputeNextDelayMilliseconds(0, 0, 0, 70, paused: true), 60_000, "Paused delay");
        AssertEqual(BrightnessRhythm.ComputeNextDelayMilliseconds(0, 0, 0, 70, paused: false), 15_000, "Plateau read delay");

        // Simulate 1 full minute with riseRange=5 and confirm every integer step 1..5 is visited cleanly.
        var visitedSteps = new HashSet<int>();
        long now = 0;
        long lastRead = 0;
        while (now <= 60_000)
        {
            var delay = BrightnessRhythm.ComputeNextDelayMilliseconds(now, 0, lastRead, 70, paused: false);
            now += delay;
            if (now - lastRead >= 15_000)
                lastRead = now;
            if (now >= 30_000 && now <= 60_000)
            {
                // CI-F03: drive the real production target calculation rather than a copied formula.
                var target = BrightnessRhythm.ComputeTarget(70, now / 1000.0);
                visitedSteps.Add(target - 70);
            }
        }
        for (var s = 0; s <= 5; s++)
            Assert(visitedSteps.Contains(s), $"Rhythm visited step {s}");
        AssertEqual(BrightnessRhythm.ComputeTarget(70, 0), 70, "CI-F03: plateau start is baseline 70");
        AssertEqual(BrightnessRhythm.ComputeTarget(70, 40), 75, "CI-F03: peak at 40s is baseline+5");
        AssertEqual(BrightnessRhythm.ComputeTarget(70, 60), 70, "CI-F03: cycle end returns to baseline 70");
    }

    private static void VerifyBatteryProtection()
    {
        AssertEqual(BatteryProtectionController.Thresholds(BatteryProtectionMode.Home), (40, 70), "Home thresholds");
        AssertEqual(BatteryProtectionController.Thresholds(BatteryProtectionMode.Office), (70, 90), "Office thresholds");
        AssertEqual(BatteryProtectionController.Thresholds(BatteryProtectionMode.Travel), (95, 100), "Travel thresholds");
        AssertEqual(BatteryProtectionController.Thresholds(BatteryProtectionMode.Disabled), (0, 100), "Disabled thresholds");
        AssertEqual(BatteryProtectionController.FromThresholds(70, 90), BatteryProtectionMode.Office, "Reverse thresholds");
        Assert(BatteryProtectionController.FromThresholds(50, 80) is null, "Custom pair returns null mode");
        Assert(BatteryProtectionController.TryParseThresholds("45,85", out var s, out var e) && s == 45 && e == 85, "TryParseThresholds");
        Assert(!BatteryProtectionController.TryParseThresholds("85,45", out _, out _), "Start >= End rejected");
        Assert(BatteryProtectionController.IsTransitional(0, 0), "(0,0) is the transitional pair");
        Assert(!BatteryProtectionController.IsTransitional(0, 100), "Disabled mode is not transitional");
        Assert(!BatteryProtectionController.IsTransitional(null, null), "Missing thresholds are not transitional");
        AssertEqual(DeviceState.ResolveBatteryMode(true, 40, 70, null), BatteryProtectionMode.Home, "Fresh thresholds resolve to their mode");
        AssertEqual(DeviceState.ResolveBatteryMode(true, 40, 70, BatteryProtectionMode.Office), BatteryProtectionMode.Home,
            "Fresh thresholds win over the stored mode");
        AssertEqual(DeviceState.ResolveBatteryMode(true, 0, 0, BatteryProtectionMode.Home), null,
            "Fresh transitional (0,0) thresholds resolve to unknown");
        AssertEqual(DeviceState.ResolveBatteryMode(false, 0, 0, BatteryProtectionMode.Home), BatteryProtectionMode.Home,
            "Stale (0,0) thresholds fall back to the stored mode");
        AssertEqual(DeviceState.ResolveBatteryMode(true, 10, 20, BatteryProtectionMode.Office), BatteryProtectionMode.Office,
            "Unknown fresh thresholds fall back to the stored mode");
    }

    private static void VerifyRefreshRates()
    {
        var normalized = RefreshRateController.NormalizeRates([59u, 60u, 119u, 120u, 143u, 144u, 164u, 165u, 239u, 240u, 0u]);
        Assert(normalized.SequenceEqual([60u, 120u, 144u, 165u, 240u]), "NormalizeRates drops NTSC twins and 0");
        AssertEqual(RefreshRateController.Nearest([60u, 90u, 144u], 120u), 144u, "Nearest prefers closest (144 is 24 away vs 30)");
        AssertEqual(RefreshRateController.Nearest([60u, 90u], 120u), 90u, "Nearest on 60/90 panel returns 90");
    }

    private static void VerifyColorProfile()
    {
        var id = new double[,] { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };
        var invId = DisplayColorProfile.Invert(id);
        Assert(invId is not null && Math.Abs(invId[0, 0] - 1.0) < 1e-9, "Identity inverse");

        var singular = new double[,] { { 1, 2, 3 }, { 2, 4, 6 }, { 0, 1, 1 } };
        Assert(DisplayColorProfile.Invert(singular) is null, "Singular matrix returns null");

        var truncated = new byte[40];
        Assert(DisplayColorProfile.ReadChad(truncated, 10) is null, "Truncated chad buffer returns null");
    }

    private static void VerifySensorSnapshot()
    {
        var now = new DateTime(DateTime.UtcNow.Ticks, DateTimeKind.Utc);
        var snap = new HardwareSensorSnapshot(now, 2100, 2200, 48, 32, 1, 70, 90, 2000, 2000, 0, 1, 1, 100, 60);
        var line = snap.Serialize("req-1");
        Assert(HardwareSensorSnapshot.TryParse(line, out var parsed), "16-field parse");
        AssertEqual(parsed, snap, "Snapshot roundtrip");

        var legacy15 = $"req-legacy15|{now.Ticks}|2100|2200|48|32|1|70|90|2000|2000|0|1|1|100";
        Assert(HardwareSensorSnapshot.TryParse(legacy15, out var parsed15) && parsed15.KeyboardBacklightTimeout is null,
            "15-field legacy snapshot parses with null KeyboardBacklightTimeout");

        var legacy14 = $"req-legacy14|{now.Ticks}|2100|2200|48|32|1|70|90|2000|2000|0|1|1";
        Assert(HardwareSensorSnapshot.TryParse(legacy14, out var parsed14) && parsed14.ChargerWatts is null && parsed14.KeyboardBacklightTimeout is null,
            "14-field legacy snapshot parses with null ChargerWatts and KeyboardBacklightTimeout");

        var legacy13 = $"req-legacy|{now.Ticks}|2100|2200|48|32|1|70|90|2000|2000|0|1";
        Assert(HardwareSensorSnapshot.TryParse(legacy13, out var parsed13) && parsed13.LidOpenPowerOn is null && parsed13.ChargerWatts is null && parsed13.KeyboardBacklightTimeout is null,
            "13-field legacy snapshot parses with null LidOpenPowerOn, ChargerWatts, and KeyboardBacklightTimeout");

        AssertEqual(HardwareSensorController.ParseKeyboardBacklightTimeout(new byte[] { 0x00, 0x00, 0x00 }), (ushort)0, "0x1206 never timeout");
        AssertEqual(HardwareSensorController.ParseKeyboardBacklightTimeout(new byte[] { 0x00, 0x3C, 0x00 }), (ushort)60, "0x1206 60s timeout");
        AssertEqual(HardwareSensorController.ParseKeyboardBacklightTimeout(new byte[] { 0x00, 0x2C, 0x01 }), (ushort)300, "0x1206 300s LE uint16 timeout");
        AssertEqual(HardwareSensorController.ParseKeyboardBacklightTimeout(new byte[] { 0x00, 0x58, 0x02 }), (ushort)600, "0x1206 accepts values above the UI 300s offer");
        AssertEqual(HardwareSensorController.ParseKeyboardBacklightTimeout(new byte[] { 0x00, 0xFF, 0xFF }), (ushort)65535, "0x1206 accepts the full uint16 boundary");
        AssertEqual(KeyboardBacklightController.ClampTimeout(600), (ushort)300, "Write timeout clamps values above 300s");
        AssertEqual(KeyboardBacklightController.ClampTimeout(65535), (ushort)300, "Write timeout clamps the uint16 boundary");
        AssertEqual(KeyboardBacklightController.ClampTimeout(0), (ushort)0, "Write timeout keeps never");
        Assert(HardwareSensorController.ParseKeyboardBacklightTimeout(new byte[] { 0x01, 0x3C, 0x00 }) is null, "0x1206 non-zero status rejected");
        Assert(HardwareSensorController.ParseKeyboardBacklightTimeout(new byte[] { 0x00, 0x3C }) is null, "0x1206 short response rejected");

        var cachedLegacy = new HardwareSensorSnapshot(now, 2100, 2200, 48, 32, 1, 70, 90, 2000, 2000, 0, 1, 1, 100);
        var freshlyRead = cachedLegacy with { KeyboardBacklightTimeout = 60 };
        AssertEqual(HardwareSensorController.KeepWrittenSettings(freshlyRead, cachedLegacy).KeyboardBacklightTimeout, 60,
            "Keep with a legacy snapshot without timeout preserves the fresh 0x1206 reading");
        var cachedTimeout = cachedLegacy with { KeyboardBacklightTimeout = 30 };
        AssertEqual(HardwareSensorController.KeepWrittenSettings(freshlyRead, cachedTimeout).KeyboardBacklightTimeout, 30,
            "Keep uses the cached timeout when it has one");
        AssertEqual(HardwareSensorController.KeepWrittenSettings(cachedLegacy, cachedTimeout).KeyboardBacklightTimeout, 30,
            "Keep still fills a missing fresh timeout from the cache");

        var legacyMissingGated = cachedLegacy with
        {
            KeyboardBacklightMode = null,
            ChargeStart = null,
            ChargeEnd = null,
            PerformanceMode = null,
            FnLockMode = null,
            LidOpenPowerOn = null,
            KeyboardBacklightTimeout = null
        };
        var freshGated = freshlyRead with
        {
            KeyboardBacklightMode = 4,
            ChargeStart = 40,
            ChargeEnd = 70,
            PerformanceMode = 1,
            FnLockMode = 2,
            LidOpenPowerOn = 1,
            KeyboardBacklightTimeout = 60
        };
        var keptLegacyGated = HardwareSensorController.KeepWrittenSettings(freshGated, legacyMissingGated);
        AssertEqual(keptLegacyGated.KeyboardBacklightMode, 4, "Keep legacy snapshot preserves fresh backlight mode");
        AssertEqual(keptLegacyGated.ChargeStart, 40, "Keep legacy snapshot preserves fresh charge start");
        AssertEqual(keptLegacyGated.ChargeEnd, 70, "Keep legacy snapshot preserves fresh charge end");
        AssertEqual(keptLegacyGated.PerformanceMode, 1, "Keep legacy snapshot preserves fresh performance mode");
        AssertEqual(keptLegacyGated.FnLockMode, 2, "Keep legacy snapshot preserves fresh Fn Lock mode");
        AssertEqual(keptLegacyGated.LidOpenPowerOn, 1, "Keep legacy snapshot preserves fresh lid-open power-on");
        AssertEqual(keptLegacyGated.KeyboardBacklightTimeout, 60, "Keep legacy snapshot preserves fresh timeout");

        var summaryWithTimeout = HardwareSelfTestService.FormatCachedSnapshotSummary(freshlyRead);
        Assert(summaryWithTimeout.Contains("timeout=60", StringComparison.Ordinal),
            "Self-test cached snapshot summary includes the timeout");
        Assert(HardwareSelfTestService.FormatCachedSnapshotSummary(cachedLegacy).Contains("timeout=n/a", StringComparison.Ordinal),
            "Self-test cached snapshot summary reports missing timeout as n/a");

        var timeoutState = new DeviceState(false, null, null, null, null, null, false, false, null, null, null, null, null, null, null, null, 30);
        AssertEqual(KeyboardPage.DisplayedTimeout(timeoutState), (ushort)30, "Keyboard page uses displayed hardware timeout");
        var timeoutNameMethod = typeof(ControlPanelPage).GetMethod("TimeoutName",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        Assert(timeoutNameMethod is not null, "TimeoutName helper exists");
        var arbitraryTimeoutName = (string?)timeoutNameMethod!.Invoke(null, new object?[] { (ushort)600 }) ?? string.Empty;
        Assert(arbitraryTimeoutName.Contains("600", StringComparison.Ordinal), "TimeoutName handles arbitrary values");
        AssertEqual(HelperApplicationContext.SilentModeRefreshDelayMilliseconds(10000, 7000, 5000), 2000,
            "Silent mode refresh waits the remainder of the 5s throttle");
        AssertEqual(HelperApplicationContext.SilentModeRefreshDelayMilliseconds(12000, 7000, 5000), 0,
            "Silent mode refresh runs immediately after the throttle elapsed");
        AssertEqual(HelperApplicationContext.SilentModeRefreshDelayMilliseconds(5000, 9000, 5000), 5000,
            "Silent mode refresh delay is capped by the interval");

        Assert(HardwareSensorController.NormalizeCpuTemperature(0) is null, "0 C CPU temperature treated as unknown");
        Assert(HardwareSensorController.NormalizeCpuTemperature(-1) is null, "Negative CPU temperature treated as unknown");
        AssertEqual(HardwareSensorController.NormalizeCpuTemperature(52), 52, "Positive CPU temperature kept");

        AssertEqual(HardwareSensorController.ComputeChargerWatts(20000L * 5000L), 100, "20V x 5A = 100 W");
        Assert(HardwareSensorController.ComputeChargerWatts(0) is null, "0 uW returns null");
        Assert(HardwareSensorController.ComputeChargerWatts(500_000_000L) is null, ">400 W rejected");

        AssertEqual(HardwareSensorController.ParseCharger200WFlag(new byte[] { 0x00, 0x01 }), 200, "0x3C06 [00 01] returns 200 W");
        Assert(HardwareSensorController.ParseCharger200WFlag(new byte[] { 0x00, 0x00 }) is null, "0x3C06 [00 00] returns null");
        Assert(HardwareSensorController.ParseCharger200WFlag(new byte[] { 0x01, 0x01 }) is null, "0x3C06 non-zero status rejected");
        Assert(HardwareSensorController.ParseCharger200WFlag(new byte[] { 0x00 }) is null, "0x3C06 short response rejected");

        AssertEqual(HardwareSensorController.ParseSignedTemperature(new byte[] { 0x00, 0x00, 48 }), 48, "Positive temperature");
        AssertEqual(HardwareSensorController.ParseSignedTemperature(new byte[] { 0x00, 0x00, 0 }), 0, "Zero temperature");
        AssertEqual(HardwareSensorController.ParseSignedTemperature(new byte[] { 0x00, 0x01, 5 }), -5, "Negative temperature sign byte");
        Assert(HardwareSensorController.ParseSignedTemperature(new byte[] { 0x00, 0x00 }) is null, "Short temperature response rejected");

        Assert(PowerAlertService.IsLowPowerCharger(45), "45 W charger triggers low-power alert");
        Assert(PowerAlertService.IsLowPowerCharger(20), "20 W charger triggers low-power alert");
        Assert(!PowerAlertService.IsLowPowerCharger(60), "60 W charger does not trigger alert");
        Assert(!PowerAlertService.IsLowPowerCharger(65), "65 W charger does not trigger alert");
        Assert(!PowerAlertService.IsLowPowerCharger(100), "100 W charger does not trigger alert");
        Assert(!PowerAlertService.IsLowPowerCharger(null), "Unknown wattage does not trigger alert");
        AssertEqual(PowerAlertService.ChargerAlertCeiling(false, null), 100,
            "Unknown or transitional battery mode uses a 100% charger alert ceiling");
        AssertEqual(PowerAlertService.ChargerAlertCeiling(false, BatteryProtectionMode.Home), 70,
            "Home charge limit uses its 70% ceiling");
        AssertEqual(PowerAlertService.ChargerAlertCeiling(false, BatteryProtectionMode.Office), 90,
            "Office charge limit uses its 90% ceiling");
        AssertEqual(PowerAlertService.ChargerAlertCeiling(true, BatteryProtectionMode.Home), 100,
            "One-time full charge overrides the stored limit with a 100% ceiling");
        Assert(PowerAlertService.ShouldCheckChargerOnPowerChange(PowerLineStatus.Offline, PowerLineStatus.Online), "Offline->Online triggers one-shot charger check");
        Assert(!PowerAlertService.ShouldCheckChargerOnPowerChange(PowerLineStatus.Online, PowerLineStatus.Online), "Online->Online does not re-check charger");
        Assert(!PowerAlertService.ShouldCheckChargerOnPowerChange(PowerLineStatus.Online, PowerLineStatus.Offline), "Online->Offline does not check charger");

        var future = snap with { SampledAt = DateTime.UtcNow.AddMinutes(5) };
        Assert(!future.IsFresh, "Future snapshot is not fresh");
        var stale = snap with { SampledAt = DateTime.UtcNow.AddSeconds(-35) };
        Assert(!stale.IsFresh, "35s old snapshot is not fresh");
        Assert(!HardwareSensorSnapshot.TryParse($"req|{long.MaxValue}|1|2|3|4|5|6|7|8|9|10|11|12", out _), "Out-of-range DateTime ticks fail safely");
    }

    private static void VerifyLidOpenPowerOn()
    {
        AssertEqual(LidOpenPowerOnController.FromRaw(1), true, "Raw 1 means enabled");
        AssertEqual(LidOpenPowerOnController.FromRaw(0), false, "Raw 0 means disabled");
        Assert(LidOpenPowerOnController.FromRaw(2) is null, "Unknown raw value returns null");
        Assert(LidOpenPowerOnController.FromRaw(null) is null, "Null raw value returns null");
        AssertEqual(LidOpenPowerOnController.ToRaw(true), (byte)1, "ToRaw(true)");
        AssertEqual(LidOpenPowerOnController.ToRaw(false), (byte)0, "ToRaw(false)");
        AssertEqual(LidOpenPowerOnController.BuildSetCommand(true), 0x00011D06UL, "Enable command code");
        AssertEqual(LidOpenPowerOnController.BuildSetCommand(false), 0x00001D06UL, "Disable command code");

        var patchOn = PrivilegedHardware.SnapshotPatchFor("--apply-lid-open-power-on", "True");
        Assert(patchOn is not null, "SnapshotPatchFor lid-open true");
        var patchedOn = patchOn!(new HardwareSensorSnapshot(DateTime.UtcNow, null, null, null, null, null, null, null, null, null, null));
        AssertEqual(patchedOn.LidOpenPowerOn, 1, "Patched lid-open enabled = 1");

        var patchOff = PrivilegedHardware.SnapshotPatchFor("--apply-lid-open-power-on", "False");
        Assert(patchOff is not null, "SnapshotPatchFor lid-open false");
        var patchedOff = patchOff!(new HardwareSensorSnapshot(DateTime.UtcNow, null, null, null, null, null, null, null, null, null, null));
        AssertEqual(patchedOff.LidOpenPowerOn, 0, "Patched lid-open disabled = 0");

        Assert(PrivilegedHardware.SnapshotPatchFor("--apply-lid-open-power-on", "invalid") is null, "Invalid bool rejected");
    }

    private static void VerifyPrivilegedResumeAndPatch()
    {
        Assert(PrivilegedHardware.TryParseResumeState("Low,30,Office", out var lvl, out var sec, out var bat), "Parse combined resume");
        AssertEqual(lvl, KeyboardBacklightLevel.Low, "Resume level");
        AssertEqual(sec, (ushort)30, "Resume seconds");
        AssertEqual(bat, BatteryProtectionMode.Office, "Resume battery");

        Assert(PrivilegedHardware.TryParseResumeState("none,0,Travel", out lvl, out sec, out bat), "Parse battery-only resume");
        Assert(lvl is null && sec == 0 && bat == BatteryProtectionMode.Travel, "Battery-only values");
        Assert(!PrivilegedHardware.TryParseResumeState("none,0,none", out _, out _, out _), "No-op resume rejected");

        var patch = PrivilegedHardware.SnapshotPatchFor("--apply-resume-state", "High,15,Home");
        Assert(patch is not null, "SnapshotPatchFor resume");
        var patched = patch!(new HardwareSensorSnapshot(DateTime.UtcNow, null, null, null, null, null, null, null, null, null, null));
        AssertEqual(patched.KeyboardBacklightMode, 4, "Patched High mode = 4");
        AssertEqual(patched.KeyboardBacklightTimeout, 15, "Patched timeout = 15");
        AssertEqual(patched.ChargeStart, 40, "Patched Home start = 40");
        AssertEqual(patched.ChargeEnd, 70, "Patched Home end = 70");

        var timeoutPatch = PrivilegedHardware.SnapshotPatchFor("--apply-keyboard-backlight-timeout", "300");
        Assert(timeoutPatch is not null, "SnapshotPatchFor backlight timeout");
        AssertEqual(timeoutPatch!(new HardwareSensorSnapshot(DateTime.UtcNow, null, null, null, null, null, null, null, null, null, null)).KeyboardBacklightTimeout, 300, "Patched timeout = 300");

        Assert(PrivilegedHardware.TryParseResumeState("Low,0,none,FunctionKeys", out lvl, out sec, out bat, out var fnLock), "Parse 4-part resume with FnLock");
        AssertEqual(lvl, KeyboardBacklightLevel.Low, "4-part resume level");
        AssertEqual(sec, (ushort)0, "4-part resume seconds");
        Assert(bat is null, "4-part resume battery none");
        AssertEqual(fnLock, FnLockMode.FunctionKeys, "4-part resume FnLock");

        Assert(PrivilegedHardware.TryParseResumeState("none,0,none,Multimedia", out lvl, out sec, out bat, out fnLock), "Parse FnLock-only resume");
        Assert(lvl is null && bat is null && fnLock == FnLockMode.Multimedia, "FnLock-only values");
        Assert(!PrivilegedHardware.TryParseResumeState("none,0,none,none", out _, out _, out _, out _), "4-part no-op rejected");
        Assert(!PrivilegedHardware.TryParseResumeState("none,0,none,InvalidMode", out _, out _, out _, out _), "Invalid FnLock rejected");

        var fnPatch = PrivilegedHardware.SnapshotPatchFor("--apply-resume-state", "Low,0,none,FunctionKeys");
        Assert(fnPatch is not null, "SnapshotPatchFor 4-part resume");
        var fnPatched = fnPatch!(new HardwareSensorSnapshot(DateTime.UtcNow, null, null, null, null, null, null, null, null, null, null));
        AssertEqual(fnPatched.KeyboardBacklightMode, 3, "Patched Low mode = 3");
        AssertEqual(fnPatched.FnLockMode, 2, "Patched FunctionKeys = 2");

        Assert(BacklightScheduleService.ShouldRestoreBacklightAtStartup(KeyboardBacklightLevel.Low, 0x02, false), "Backlight drifted from Low to Off restores");
        Assert(!BacklightScheduleService.ShouldRestoreBacklightAtStartup(KeyboardBacklightLevel.Low, 0x03, false), "Matching backlight without stored timeout skips");
        Assert(BacklightScheduleService.ShouldRestoreBacklightAtStartup(KeyboardBacklightLevel.Low, 0x03, true), "Matching backlight with stored timeout still reapplies when 0x1206 unknown");
        Assert(!BacklightScheduleService.ShouldRestoreBacklightAtStartup(KeyboardBacklightLevel.Low, 0x03, true, 0, 0), "Matching backlight and 0x1206 timeout skips restore");
        Assert(BacklightScheduleService.ShouldRestoreBacklightAtStartup(KeyboardBacklightLevel.Low, 0x03, true, 60, 0), "Drifted 0x1206 timeout restores");
        Assert(!BacklightScheduleService.ShouldRestoreBacklightAtStartup(null, 0x02, true, 30, 30), "Timeout-only preference matching 0x1206 skips");
        Assert(BacklightScheduleService.ShouldRestoreBacklightAtStartup(null, 0x02, true), "Timeout-only preference restores when 0x1206 unknown");
        Assert(!BacklightScheduleService.ShouldRestoreBacklightAtStartup(null, 0x02, false), "No backlight preference skips");

        Assert(FnLockController.ShouldRestoreAtStartup(true, FnLockMode.FunctionKeys, 1), "Drifted FnLock restores");
        Assert(!FnLockController.ShouldRestoreAtStartup(true, FnLockMode.FunctionKeys, 2), "Matching FnLock skips");
        Assert(!FnLockController.ShouldRestoreAtStartup(false, FnLockMode.FunctionKeys, 1), "Unsupported FnLock skips");
        Assert(!FnLockController.ShouldRestoreAtStartup(true, null, 1), "Unset FnLock skips");

        Assert(PerformanceModePolicy.ShouldRestoreManualAtStartup(false, true, false, false, true), "Manual performance restores on AC");
        Assert(!PerformanceModePolicy.ShouldRestoreManualAtStartup(true, true, false, false, true), "Auto-switch owns performance mode");
        Assert(!PerformanceModePolicy.ShouldRestoreManualAtStartup(false, false, false, false, true), "Explicitly disabled manual performance skips");
        Assert(!PerformanceModePolicy.ShouldRestoreManualAtStartup(false, true, true, false, true), "Already active performance skips");
        Assert(!PerformanceModePolicy.ShouldRestoreManualAtStartup(false, true, false, true, true), "HUNTER mode blocks manual performance restore");
        Assert(!PerformanceModePolicy.ShouldRestoreManualAtStartup(false, true, false, false, false), "Battery/low charge blocks manual performance restore");

        Assert(WallpaperSync.ShouldReconcileAtStartup(true, true, false, @"C:\w\light.jpg", @"C:\w\light.jpg", @"C:\w\dark.jpg"), "Opposite wallpaper reconciles on dark startup");
        Assert(WallpaperSync.ShouldReconcileAtStartup(true, false, false, @"C:\w\DARK.JPG", @"C:\w\light.jpg", @"C:\w\dark.jpg"), "Opposite wallpaper reconciles case-insensitively");
        Assert(!WallpaperSync.ShouldReconcileAtStartup(true, true, false, @"C:\w\dark.jpg", @"C:\w\light.jpg", @"C:\w\dark.jpg"), "Matching wallpaper skips");
        Assert(!WallpaperSync.ShouldReconcileAtStartup(true, true, false, @"C:\w\custom.jpg", @"C:\w\light.jpg", @"C:\w\dark.jpg"), "Manual wallpaper is left untouched");
        Assert(!WallpaperSync.ShouldReconcileAtStartup(true, true, true, @"C:\w\light.jpg", @"C:\w\light.jpg", @"C:\w\dark.jpg"), "Slideshow is left untouched");
        Assert(!WallpaperSync.ShouldReconcileAtStartup(false, true, false, @"C:\w\light.jpg", @"C:\w\light.jpg", @"C:\w\dark.jpg"), "Disabled sync skips");
    }

    private static void VerifyDriverHostAndVersions()
    {
        Assert(DriverUpdateService.IsOfficialDriverHost("honor.com"), "honor.com");
        Assert(DriverUpdateService.IsOfficialDriverHost("update.platform.hihonorcloud.com"), "hihonorcloud subdomain");
        Assert(DriverUpdateService.IsOfficialDriverHost("update.hihonorcdn.com"), "hihonorcdn subdomain");
        Assert(!DriverUpdateService.IsOfficialDriverHost("notahonor.com"), "notahonor.com rejected");
        Assert(!DriverUpdateService.IsOfficialDriverHost("hihonor.com.evil.example"), "suffix spoof rejected");

        Assert(DriverUpdateService.CompareVersions("2.1.0.5", "2.1.0.10") < 0, "Numeric version compare");
        Assert(DriverUpdateService.CompareVersions("1.12", "1.9") > 0, "BIOS version compare");
    }

    private static void VerifyProxyRoute()
    {
        var api = new Uri("https://api.github.com/repos/rd-zzzz/Honor-MagicBook-Helper/releases/latest");
        var plain = new Uri("http://example.com/file");

        // The WinINET "ProxyServer" value in the forms the tools actually write.
        AssertEqual(SystemProxyRoute.ParseProxyServer("127.0.0.1:7890", api)?.Port, 7890, "host:port");
        AssertEqual(SystemProxyRoute.ParseProxyServer("http://127.0.0.1:7890/", api)?.Port, 7890, "scheme form");
        AssertEqual(SystemProxyRoute.ParseProxyServer("http=127.0.0.1:7890;https=127.0.0.1:7891", api)?.Port, 7891,
            "https entry wins for an https target");
        AssertEqual(SystemProxyRoute.ParseProxyServer("http=127.0.0.1:7890;https=127.0.0.1:7891", plain)?.Port, 7890,
            "http entry wins for an http target");
        AssertEqual(SystemProxyRoute.ParseProxyServer("http=127.0.0.1:7890", api)?.Port, 7890,
            "http entry carries https when it is the only one");
        AssertEqual(SystemProxyRoute.ParseProxyServer("[::1]:7890", api)?.Port, 7890, "bracketed IPv6");
        AssertEqual(SystemProxyRoute.ParseProxyServer("proxy.local", api)?.Port, 80, "missing port defaults to 80");
        Assert(SystemProxyRoute.ParseProxyServer(null, api) is null, "no proxy server");
        Assert(SystemProxyRoute.ParseProxyServer("  ", api) is null, "blank proxy server");
        Assert(SystemProxyRoute.ParseProxyServer("socks=127.0.0.1:7891", api) is null, "SOCKS is not usable");
        Assert(SystemProxyRoute.ParseProxyServer("::1", api) is null, "bare IPv6 without a port");

        // The proxy override list: "*", a host or domain, and the intranet marker.
        Assert(SystemProxyRoute.IsBypassed("*", api), "wildcard override");
        Assert(SystemProxyRoute.IsBypassed("github.com", api), "domain override matches the apex");
        Assert(SystemProxyRoute.IsBypassed("*.github.com", api), "wildcard domain override");
        Assert(SystemProxyRoute.IsBypassed(".github.com", api), "dotted domain override");
        Assert(!SystemProxyRoute.IsBypassed("example.com", api), "unrelated override");
        Assert(!SystemProxyRoute.IsBypassed(null, api), "no override list");
        Assert(SystemProxyRoute.IsBypassed("<local>", new Uri("http://intranet/")), "<local> covers intranet names");
        Assert(!SystemProxyRoute.IsBypassed("<local>", api), "<local> leaves public names alone");

        // Only a request that reached no server sends the update down the direct route again.
        Assert(SystemProxyRoute.IsConnectionFailure(new HttpRequestException("refused"), CancellationToken.None),
            "connection failure");
        Assert(SystemProxyRoute.IsConnectionFailure(new OperationCanceledException(), CancellationToken.None),
            "proxy attempt timed out");
        Assert(!SystemProxyRoute.IsConnectionFailure(new HttpRequestException("refused"), new CancellationToken(true)),
            "the caller cancelled");
        Assert(!SystemProxyRoute.IsConnectionFailure(new InvalidDataException("jsonp"), CancellationToken.None),
            "unrelated failure");
    }

    private static void VerifyRateLimit()
    {
        Assert(ApplicationUpdateService.IsRateLimited(System.Net.HttpStatusCode.Forbidden, "0"),
            "primary limit answers 403 with no quota left");
        Assert(!ApplicationUpdateService.IsRateLimited(System.Net.HttpStatusCode.Forbidden, "42"),
            "403 with quota left is not the rate limit");
        Assert(!ApplicationUpdateService.IsRateLimited(System.Net.HttpStatusCode.Forbidden, null),
            "403 without the header is not the rate limit");
        Assert(ApplicationUpdateService.IsRateLimited(System.Net.HttpStatusCode.TooManyRequests, null),
            "secondary limit answers 429");
        Assert(!ApplicationUpdateService.IsRateLimited(System.Net.HttpStatusCode.BadGateway, null),
            "a proxy 502 stays a plain failure");
        Assert(!ApplicationUpdateService.IsRateLimited(System.Net.HttpStatusCode.OK, "0"),
            "a successful answer is never a limit");
    }

    private static void VerifyDriverComponentDiff()
    {
        var a = new DriverComponent(1, "pkg1", "Pkg 1", "1.0", "INF");
        var b = new DriverComponent(2, "pkg2", "Pkg 2", "1.0", "INF");
        var c = new DriverComponent(3, "pkg3", "Pkg 3", "1.0", "INF");
        Assert(!DriverManagerForm.HaveComponentIdsChanged([a, b], [a, b with { CurrentVersion = "1.1" }]), "Same component IDs keep rows");
        Assert(DriverManagerForm.HaveComponentIdsChanged([a, b], [a, c]), "Replaced ID with same count triggers rebuild");
        Assert(DriverManagerForm.HaveComponentIdsChanged([a, b], [a, b, c]), "Count mismatch triggers rebuild");
    }

    private static void VerifyWmiBackoff()
    {
        // Immediate async failure (<60 s) keeps advancing backoff instead of spinning at 2 s forever.
        AssertEqual(ResilientWmiWatcher.ComputeNextReconnectAttempt(10_000, 10_250, 2), 2, "Short failure keeps attempt");
        // Sustained healthy session (>=60 s) resets backoff back to initial 2 s delay.
        AssertEqual(ResilientWmiWatcher.ComputeNextReconnectAttempt(10_000, 75_000, 4), 0, "Healthy run resets attempt");
    }

    private static void VerifyWindowsPowerModeBinding()
    {
        AssertEqual(
            WindowsPowerModeService.NormalizeBatteryMode(WindowsPowerMode.BestPerformance),
            WindowsPowerMode.Balanced,
            "Battery clamps legacy BestPerformance to Balanced");
        AssertEqual(
            WindowsPowerModeService.NormalizeBatteryMode(WindowsPowerMode.BestPowerEfficiency),
            WindowsPowerMode.BestPowerEfficiency,
            "Battery preserves BestPowerEfficiency");

        AssertEqual(
            WindowsPowerModeService.ResolveTargetForPowerLine(
                false, PowerLineStatus.Online, WindowsPowerMode.BestPowerEfficiency, WindowsPowerMode.BestPerformance),
            null,
            "AutoSwitch off resolves null");
        AssertEqual(
            WindowsPowerModeService.ResolveTargetForPowerLine(
                true, PowerLineStatus.Online, WindowsPowerMode.BestPowerEfficiency, WindowsPowerMode.BestPerformance),
            WindowsPowerMode.BestPerformance,
            "AC rule allows BestPerformance");
        AssertEqual(
            WindowsPowerModeService.ResolveTargetForPowerLine(
                true, PowerLineStatus.Offline, WindowsPowerMode.BestPerformance, WindowsPowerMode.BestPerformance),
            WindowsPowerMode.Balanced,
            "Battery rule never selects BestPerformance");

        AssertEqual(
            WindowsPowerModeService.ResolveRestoreMode(
                true, PowerLineStatus.Offline, WindowsPowerMode.BestPowerEfficiency, WindowsPowerMode.Balanced, WindowsPowerMode.Balanced),
            WindowsPowerMode.BestPowerEfficiency,
            "Restore on battery uses battery auto rule");
        AssertEqual(
            WindowsPowerModeService.ResolveRestoreMode(
                true, PowerLineStatus.Online, WindowsPowerMode.BestPowerEfficiency, WindowsPowerMode.Balanced, WindowsPowerMode.BestPowerEfficiency),
            WindowsPowerMode.Balanced,
            "Restore on AC uses non-performance AC auto rule");
        AssertEqual(
            WindowsPowerModeService.ResolveRestoreMode(
                true, PowerLineStatus.Online, WindowsPowerMode.BestPowerEfficiency, WindowsPowerMode.BestPerformance, WindowsPowerMode.BestPowerEfficiency),
            WindowsPowerMode.BestPowerEfficiency,
            "Restore when AC rule is BestPerformance uses previous mode instead");
        AssertEqual(
            WindowsPowerModeService.ResolveRestoreMode(
                false, PowerLineStatus.Online, WindowsPowerMode.BestPowerEfficiency, WindowsPowerMode.Balanced, WindowsPowerMode.BestPerformance),
            WindowsPowerMode.Balanced,
            "Restore never falls back to BestPerformance");

        Assert(
            WindowsPowerModeService.ShouldRetryAcPerformanceOnStatusChange(
                false, true, WindowsPowerMode.BestPerformance, PowerLineStatus.Offline, PowerLineStatus.Online, true),
            "Offline -> Online triggers AC BestPerformance");
        Assert(
            !WindowsPowerModeService.ShouldRetryAcPerformanceOnStatusChange(
                false, true, WindowsPowerMode.BestPerformance, PowerLineStatus.Online, PowerLineStatus.Online, true),
            "1% charge tick does not re-enable manual off");
        Assert(
            WindowsPowerModeService.ShouldRetryAcPerformanceOnStatusChange(
                true, true, WindowsPowerMode.BestPerformance, PowerLineStatus.Online, PowerLineStatus.Online, true),
            "Pending AC BestPerformance retries once charge reaches 20%");
        Assert(
            !WindowsPowerModeService.ShouldRetryAcPerformanceOnStatusChange(
                true, true, WindowsPowerMode.BestPerformance, PowerLineStatus.Online, PowerLineStatus.Online, false),
            "Pending AC BestPerformance stays deferred below 20%");

        Assert(
            !WindowsPowerModeService.CanApplyOverlayForPerformanceMode(false, false),
            "No overlay API and no Balanced scheme: overlay is skipped");
        Assert(
            !WindowsPowerModeService.CanApplyOverlayForPerformanceMode(false, true),
            "No overlay API on a Balanced scheme: overlay is skipped");
        Assert(
            !WindowsPowerModeService.CanApplyOverlayForPerformanceMode(true, false),
            "Non-Balanced plan such as Honor Performance: overlay is skipped");
        Assert(
            WindowsPowerModeService.CanApplyOverlayForPerformanceMode(true, true),
            "Supported overlay on a Balanced scheme: overlay is applied");
    }

    private static void VerifyHonorServices()
    {
        AssertEqual(
            HonorServicesController.ParseImagePath("\"c:\\program files (x86)\\qianxin\\ifl\\QaxEngManager.exe\" /svc-QaxEngManager"),
            @"c:\program files (x86)\qianxin\ifl\QaxEngManager.exe",
            "Quoted ImagePath with arguments");
        AssertEqual(
            HonorServicesController.ParseImagePath(@"C:\Windows\System32\RPC\OSD\osdservice.exe"),
            @"C:\Windows\System32\RPC\OSD\osdservice.exe",
            "Unquoted ImagePath");
        AssertEqual(HonorServicesController.ParseImagePath(@"\SystemRoot\System32\svchost.exe"), null, "SystemRoot rejected");
        AssertEqual(HonorServicesController.ParseImagePath(@"\??\C:\driver.sys"), null, "NT device path rejected");

        Assert(HonorServicesController.IsKeptProcessPath(@"C:\Program Files\HONOR\PCManager\qspublic\qaxdefender.exe"), "qspublic kept");
        Assert(HonorServicesController.IsKeptProcessPath(@"C:\Program Files\HONOR\HnLcdEnhancement\LCD_Service.exe"), "HnLcdEnhancement kept");
        Assert(HonorServicesController.IsKeptProcessPath(@"C:\Program Files\HONOR\Driver\helper.exe"), "Driver kept");
        Assert(HonorServicesController.IsKeptProcessPath(@"D:\Portable Software\HonorMagicBookHelper.exe"), "Helper exe kept");
        Assert(!HonorServicesController.IsKeptProcessPath(@"C:\Program Files\HONOR\BasicService\HnCloudService.exe"), "Core component swept");

        AssertEqual(
            HonorServicesPage.FormatServicesSummary([
                new HonorServicesController.HonorServiceState("QAXDefender.SDK", false, false, false),
                new HonorServicesController.HonorServiceState("QaxEngManager", false, false, false)
            ], isCore: false),
            L.T("не установлена", "not installed", "未安装"),
            "Uninstalled security summary");

        AssertEqual(
            HonorServicesPage.FormatServicesSummary([
                new HonorServicesController.HonorServiceState("QAXDefender.SDK", true, false, true),
                new HonorServicesController.HonorServiceState("QaxEngManager", true, true, false)
            ], isCore: false),
            string.Format(L.T("работает {0} из {1}", "running {0} of {1}", "运行中 {0} / {1}"), 1, 2),
            "Partial running security summary shows 1 of 2");

        AssertEqual(
            HonorServicesPage.FormatServicesSummary([
                new HonorServicesController.HonorServiceState("QAXDefender.SDK", true, false, true),
                new HonorServicesController.HonorServiceState("QaxEngManager", true, false, true)
            ], isCore: false),
            L.T("отключена", "disabled", "已禁用"),
            "Both security services disabled summary");

        var (_, notInstalledError) = HonorServicesPage.FormatOperationLine(
            new HonorServicesController.HonorServiceActionResult(DateTime.Now, "security", false, 0, 0, 0, null));
        Assert(!notInstalledError, "Uninstalled security action is not an error");

        var (secFailLine, secFailError) = HonorServicesPage.FormatOperationLine(
            new HonorServicesController.HonorServiceActionResult(DateTime.Now, "security", false, 1, 0, 0, "未能禁用奇安信防护，详情见日志。"));
        Assert(secFailError, "Failed security disable is error");
        Assert(secFailLine.EndsWith(
                L.T("отключено частично · 1", "partially disabled · 1", "部分已禁用 · 1 项"),
                StringComparison.Ordinal),
            "Failed partial security disable must report partial disable");

        Assert(HonorServicesController.HonorServiceActionResult.TryParse(
                "2026-12-15T10:00:00.0000000+08:00|core|0|4|12", out var legacyResult)
            && legacyResult.ProcessesRemaining == -1,
            "Legacy 5-field service action result parses with unknown remaining count");

        var yesterday = DateTime.Now.Date.AddDays(-1).AddHours(14).AddMinutes(30);
        var (yesterdayLine, _) = HonorServicesPage.FormatOperationLine(
            new HonorServicesController.HonorServiceActionResult(yesterday, "core", false, 4, 2, 0, null));
        Assert(yesterdayLine.StartsWith(yesterday.ToString("yyyy-MM-dd HH:mm"), StringComparison.Ordinal),
            "Previous-day service action includes date prefix");

        var (restoredLine, restoredError) = HonorServicesPage.FormatOperationLine(
            new HonorServicesController.HonorServiceActionResult(DateTime.Now, "core", true, 5, 0, 0, null));
        Assert(!restoredError && restoredLine.EndsWith(
                L.T("службы HONOR восстановлены · 5", "HONOR services restored · 5", "已恢复 5 个荣耀服务"),
                StringComparison.Ordinal),
            "Core re-enable formats as restored");

        var (partialRestoreLine, partialRestoreError) = HonorServicesPage.FormatOperationLine(
            new HonorServicesController.HonorServiceActionResult(DateTime.Now, "core", true, 3, 0, 0, "部分荣耀服务未能恢复，详情见日志。"));
        Assert(partialRestoreError && partialRestoreLine.EndsWith(
                L.T("службы HONOR восстановлены частично · 3", "HONOR services partially restored · 3", "部分已恢复 3 个荣耀服务"),
                StringComparison.Ordinal),
            "Partial core restore uses restored phrasing");

        // A service that was already disabled before capture is recorded as disabled, and a
        // later re-enable leaves it alone instead of turning it back on.
        AssertEqual(HonorServicesController.CapturedStartType(4, false, false, 4), 4u, "Already-disabled service captured as disabled");
        AssertEqual(HonorServicesController.CapturedStartType(2, false, false, 4), 2u, "Current automatic state captured when disabling");
        AssertEqual(HonorServicesController.CapturedStartType(4, false, true, 2), 4u,
            "Stale saved automatic state is ignored for an unowned disabled service");
        AssertEqual(HonorServicesController.CapturedStartType(4, true, true, 3), 3u,
            "Owned service keeps its previous capture");
        AssertEqual(HonorServicesController.CapturedStartType(3, false, true, 2), 3u,
            "Current non-disabled state wins over a stale saved record");
        Assert(!HonorServicesController.ShouldMarkHelperChanged(HonorServicesController.CapturedStartType(4, false, true, 2)),
            "Saved=2 + current=4 without ownership is captured as Disabled and not marked");
        AssertEqual(HonorServicesController.RestoredStartType(true, 4, null, false), null, "Pre-disabled service is left disabled");
        AssertEqual(HonorServicesController.RestoredStartType(true, 4, 2, true), null, "Captured-disabled service changed outside is still left alone");
        AssertEqual(HonorServicesController.RestoredStartType(true, 3, 4, false), null,
            "Stale saved manual state is not restored without ownership");
        AssertEqual(HonorServicesController.RestoredStartType(true, 2, 4, false), null,
            "Stale saved automatic state is not restored without ownership");
        AssertEqual(HonorServicesController.RestoredStartType(true, 3, 4, true), 3u, "Owned manual capture restored");
        AssertEqual(HonorServicesController.RestoredStartType(true, 2, 4, true), 2u, "Owned automatic capture restored");
        AssertEqual(HonorServicesController.RestoredStartType(false, 4, 3, false), 3u, "Existing manual start preserved");
        AssertEqual(HonorServicesController.RestoredStartType(false, 4, 4, false), null, "Disabled without capture and never disabled by helper is left disabled");
        AssertEqual(HonorServicesController.RestoredStartType(false, 4, 4, true), 2u, "Disabled without capture after helper disabled restores automatic");
        AssertEqual(HonorServicesController.RestoredStartType(false, 4, null, false), 2u, "Unreadable start restores automatic");

        var legacyInstalled = new[] { "MBAMainService", "GuardService" };
        var legacyAllDisabled = new Dictionary<string, uint?>(StringComparer.OrdinalIgnoreCase)
        {
            ["MBAMainService"] = 4u,
            ["GuardService"] = 4u
        };
        AssertEqual(HonorServicesController.SelectLegacyHelperChangedNames(
                ["MBAMainService"], legacyInstalled, legacyAllDisabled),
            "MBAMainService", "Legacy migration keeps saved state when all installed group services are disabled");
        var legacyPartiallyRunning = new Dictionary<string, uint?>(StringComparer.OrdinalIgnoreCase)
        {
            ["MBAMainService"] = 4u,
            ["GuardService"] = 2u
        };
        AssertEqual(HonorServicesController.SelectLegacyHelperChangedNames(
                ["MBAMainService"], legacyInstalled, legacyPartiallyRunning),
            string.Empty,
            "Legacy migration drops stale saved state after a completed group restore");
        AssertEqual(HonorServicesController.SelectLegacyHelperChangedNames(
                ["MBAMainService", "OtherService"], legacyInstalled, legacyAllDisabled),
            "MBAMainService", "Legacy migration excludes saved records of uninstalled services");

        // Services left disabled because they were the person's own choice are not "not installed".
        var (keptLine, keptError) = HonorServicesPage.FormatOperationLine(
            new HonorServicesController.HonorServiceActionResult(DateTime.Now, "core", true, 0, 0, 0, null, 2));
        Assert(!keptError && keptLine.EndsWith(
                L.T("службы HONOR оставлены отключёнными · 2", "HONOR services kept disabled · 2", "荣耀服务保持禁用 2 项"),
                StringComparison.Ordinal),
            "Kept-disabled services use their own phrasing");
        var (keptSecurityLine, keptSecurityError) = HonorServicesPage.FormatOperationLine(
            new HonorServicesController.HonorServiceActionResult(DateTime.Now, "security", true, 0, 0, 0, null, 1));
        Assert(!keptSecurityError && keptSecurityLine.EndsWith(
                L.T("оставлено отключёнными · 1", "kept disabled · 1", "保持禁用 · 1 项"),
                StringComparison.Ordinal),
            "Kept-disabled security services use their own phrasing");
        var (zeroLine, _) = HonorServicesPage.FormatOperationLine(
            new HonorServicesController.HonorServiceActionResult(DateTime.Now, "core", true, 0, 0, 0, null));
        Assert(zeroLine.EndsWith(
                L.T("не установлены, делать нечего", "not installed, nothing to do", "未安装，无需操作"),
                StringComparison.Ordinal),
            "Zero counts without kept services still mean not installed");
        var keptResult = new HonorServicesController.HonorServiceActionResult(DateTime.Now, "core", true, 1, 0, 0, null, 2);
        Assert(HonorServicesController.HonorServiceActionResult.TryParse(keptResult.Serialize(), out var keptRoundtrip)
            && keptRoundtrip.Kept == 2 && keptRoundtrip.Services == 1 && keptRoundtrip.External == 0,
            "Kept count round-trips through serialization");

        // External changes are distinguished from services truly kept disabled.
        AssertEqual(HonorServicesController.ClassifySkippedRestore(4), HonorServicesController.RestoreOutcome.LeftDisabled,
            "Still-disabled service classifies as LeftDisabled");
        AssertEqual(HonorServicesController.ClassifySkippedRestore(null), HonorServicesController.RestoreOutcome.LeftDisabled,
            "Unreadable Start classifies as LeftDisabled");
        AssertEqual(HonorServicesController.ClassifySkippedRestore(2), HonorServicesController.RestoreOutcome.LeftExternal,
            "Automatic Start classifies as LeftExternal");
        AssertEqual(HonorServicesController.ClassifySkippedRestore(3), HonorServicesController.RestoreOutcome.LeftExternal,
            "Manual Start classifies as LeftExternal");

        Assert(HonorServicesController.HonorServiceActionResult.TryParse(
                "2026-12-26T10:00:00.0000000+08:00|core|1|0|0|0||2", out var legacy8Result)
            && legacy8Result.Kept == 2 && legacy8Result.External == 0,
            "Legacy 8-field service action result parses with External == 0");

        var externalResult = new HonorServicesController.HonorServiceActionResult(DateTime.Now, "core", true, 0, 0, 0, null, 1, 2);
        Assert(HonorServicesController.HonorServiceActionResult.TryParse(externalResult.Serialize(), out var externalRoundtrip)
            && externalRoundtrip.Kept == 1 && externalRoundtrip.External == 2,
            "Kept and External counts round-trip through 9-field serialization");

        var (externalLine, externalError) = HonorServicesPage.FormatOperationLine(
            new HonorServicesController.HonorServiceActionResult(DateTime.Now, "core", true, 0, 0, 0, null, 0, 1));
        Assert(!externalError && externalLine.EndsWith(
                L.T("оставлено без изменений · 1", "left as changed · 1", "保留外部设置 · 1 项"),
                StringComparison.Ordinal),
            "Externally changed core service does not claim kept disabled");

        var (mixedLine, mixedError) = HonorServicesPage.FormatOperationLine(
            new HonorServicesController.HonorServiceActionResult(DateTime.Now, "security", true, 0, 0, 0, null, 1, 1));
        Assert(!mixedError && mixedLine.EndsWith(
                L.T("оставлено отключёнными · 1 · без изменений · 1",
                    "kept disabled · 1 · left as changed · 1",
                    "保持禁用 · 1 项 · 保留外部设置 · 1 项"),
                StringComparison.Ordinal),
            "Mixed kept and externally changed counts format distinctly");

        // Restored services plus kept/external ones must report both parts of the outcome.
        var (restoredKeptLine, restoredKeptError) = HonorServicesPage.FormatOperationLine(
            new HonorServicesController.HonorServiceActionResult(DateTime.Now, "core", true, 4, 0, 0, null, 1));
        Assert(!restoredKeptError && restoredKeptLine.EndsWith(
                L.T("службы HONOR восстановлены · 4 · оставлено отключёнными · 1",
                    "HONOR services restored · 4 · kept disabled · 1",
                    "已恢复 4 个荣耀服务 · 保持禁用 · 1 项"),
                StringComparison.Ordinal),
            "Restored core services also report kept-disabled services");
        var (restoredExternalLine, restoredExternalError) = HonorServicesPage.FormatOperationLine(
            new HonorServicesController.HonorServiceActionResult(DateTime.Now, "core", true, 4, 0, 0, null, 0, 1));
        Assert(!restoredExternalError && restoredExternalLine.EndsWith(
                L.T("службы HONOR восстановлены · 4 · оставлено без изменений · 1",
                    "HONOR services restored · 4 · left as changed · 1",
                    "已恢复 4 个荣耀服务 · 保留外部设置 · 1 项"),
                StringComparison.Ordinal),
            "Restored core services also report externally changed services");
        var (restoredSecurityKeptLine, restoredSecurityKeptError) = HonorServicesPage.FormatOperationLine(
            new HonorServicesController.HonorServiceActionResult(DateTime.Now, "security", true, 4, 0, 0, null, 1));
        Assert(!restoredSecurityKeptError && restoredSecurityKeptLine.EndsWith(
                L.T("включено · 4 · оставлено отключёнными · 1",
                    "re-enabled · 4 · kept disabled · 1",
                    "已重新启用 4 项 · 保持禁用 · 1 项"),
                StringComparison.Ordinal),
            "Re-enabled security services also report kept-disabled services");
        var (partialRestoredKeptLine, partialRestoredKeptError) = HonorServicesPage.FormatOperationLine(
            new HonorServicesController.HonorServiceActionResult(DateTime.Now, "core", true, 4, 0, 0, "部分荣耀服务未能恢复，详情见日志。", 1));
        Assert(partialRestoredKeptError && partialRestoredKeptLine.EndsWith(
                L.T("службы HONOR восстановлены частично · 4 · оставлено отключёнными · 1",
                    "HONOR services partially restored · 4 · kept disabled · 1",
                    "部分已恢复 4 个荣耀服务 · 保持禁用 · 1 项"),
                StringComparison.Ordinal),
            "Partially restored core services also report kept-disabled services");

        AssertEqual(
            HonorServicesPage.FormatMixedStatus(false, 2, 1, 0),
            L.T("Службы HONOR · восстановлено · 2 · оставлено отключёнными · 1",
                "HONOR services · restored · 2 · kept disabled · 1",
                "荣耀服务 · 已恢复 2 项 · 保持禁用 · 1 项"),
            "Mixed core status line reports both restored and kept-disabled counts");
        AssertEqual(
            HonorServicesPage.FormatMixedStatus(true, 1, 0, 1),
            L.T("Защита QiAnXin · включено · 1 · оставлено без изменений · 1",
                "QiAnXin protection · re-enabled · 1 · left as changed · 1",
                "奇安信防护 · 已重新启用 1 项 · 保留外部设置 · 1 项"),
            "Mixed security status line reports both re-enabled and externally changed counts");
        AssertEqual(
            HonorServicesPage.FormatMixedStatus(false, 0, 2, 0),
            L.T("Службы HONOR · оставлено отключёнными · 2",
                "HONOR services · kept disabled · 2",
                "荣耀服务 · 保持禁用 · 2 项"),
            "Zero-restored mixed status line still reports only kept-disabled count");

        // Ending leftover processes succeeded even when no security service remained installed.
        var (securityProcessesLine, securityProcessesError) = HonorServicesPage.FormatOperationLine(
            new HonorServicesController.HonorServiceActionResult(DateTime.Now, "security", false, 0, 2, 0, null));
        Assert(!securityProcessesError && securityProcessesLine.EndsWith(
                L.T("завершено процессов · 2", "processes ended · 2", "已结束 2 个进程"),
                StringComparison.Ordinal),
            "Security disable ending processes without installed services reports success");
        var (securityFailedLine, securityFailedError) = HonorServicesPage.FormatOperationLine(
            new HonorServicesController.HonorServiceActionResult(DateTime.Now, "security", false, 0, 0, 0, "error"));
        Assert(securityFailedError && securityFailedLine.EndsWith(
                L.T("отключить не удалось", "could not be disabled", "禁用失败"),
                StringComparison.Ordinal),
            "Security disable with an error and no services still reports failure");

        // Only services whose state was not already disabled belong to the helper.
        Assert(HonorServicesController.ShouldMarkHelperChanged(2), "Disabling an automatic service marks helper ownership");
        Assert(HonorServicesController.ShouldMarkHelperChanged(3), "Disabling a manual service marks helper ownership");
        Assert(!HonorServicesController.ShouldMarkHelperChanged(4), "A pre-disabled service is not marked as helper-disabled");
        AssertEqual(HonorServicesController.AddHelperChangedName(null, "MBAMainService"), "MBAMainService",
            "Changed-name list starts with the first service");
        AssertEqual(HonorServicesController.AddHelperChangedName("MBAMainService", "mbamainservice"), "MBAMainService",
            "Changed-name list is case-insensitive and deduplicated");
        Assert(HonorServicesController.ContainsHelperChangedName("MBAMainService;GuardService", "guardservice"),
            "Changed-name lookup is case-insensitive");
        Assert(!HonorServicesController.ContainsHelperChangedName(null, "GuardService"),
            "Absent changed-name list contains nothing");
        AssertEqual(HonorServicesController.RemoveHelperChangedNames("MBAMainService;GuardService;OSDServer", ["GuardService"]),
            "MBAMainService;OSDServer", "Removing a changed name preserves the rest");
        AssertEqual(HonorServicesController.RemoveHelperChangedNames("GuardService", ["GuardService"]), string.Empty,
            "Removing the last changed name leaves an explicit empty list");
        AssertEqual(HonorServicesController.RemoveSavedStartStates("MBAMainService=2,0;GuardService=4,0;OSDServer=3,1", ["GuardService", "OSDServer"]),
            "MBAMainService=2,0", "Successful re-enable removes restored and skipped saved start states");
        Assert(HonorServicesController.RemoveSavedStartStates("GuardService=4,0", ["GuardService"]) is null,
            "Removing every saved start state clears the value");
        AssertEqual(HonorServicesController.RemoveSavedStartStates("MBAMainService=2,0;GuardService=4,0", ["MBAMainService"]),
            "GuardService=4,0", "Failed restore keeps its saved start state");
        Assert(HonorServicesController.ShouldFallbackRestoreDisabledGroup(runnableCount: 4, disabledCount: 4, anyHelperOwned: false),
            "All disabled runnable services without helper ownership trigger fallback restore");
        Assert(!HonorServicesController.ShouldFallbackRestoreDisabledGroup(runnableCount: 0, disabledCount: 0, anyHelperOwned: false),
            "No runnable services never trigger fallback restore");
        Assert(!HonorServicesController.ShouldFallbackRestoreDisabledGroup(runnableCount: 4, disabledCount: 3, anyHelperOwned: false),
            "Partially running group keeps manually disabled service untouched");
        Assert(!HonorServicesController.ShouldFallbackRestoreDisabledGroup(runnableCount: 4, disabledCount: 4, anyHelperOwned: true),
            "Group with helper-owned services uses per-service restore instead of fallback");
        AssertEqual(HonorServicesController.FallbackRestoreStartType(hasSavedState: true, savedStartType: 3), 3u,
            "Fallback restore keeps a saved manual start type");
        AssertEqual(HonorServicesController.FallbackRestoreStartType(hasSavedState: true, savedStartType: 4), 2u,
            "Fallback restore overrides a disabled saved record with Automatic");
        AssertEqual(HonorServicesController.FallbackRestoreStartType(hasSavedState: false, savedStartType: 4), 2u,
            "Fallback restore defaults to Automatic when no saved record exists");

        // Mic mute LED epoch guard prevents stale updates from overwriting newer mute transitions.
        Assert(MicMuteService.ShouldApplyLedUpdate(capturedEpoch: 2, currentEpoch: 2, currentLedState: 0, targetMuted: true, force: false),
            "Matching epoch with changed mute state applies LED update");
        Assert(!MicMuteService.ShouldApplyLedUpdate(capturedEpoch: 2, currentEpoch: 2, currentLedState: 1, targetMuted: true, force: false),
            "Matching epoch with unchanged LED skips duplicate write");
        Assert(MicMuteService.ShouldApplyLedUpdate(capturedEpoch: 2, currentEpoch: 2, currentLedState: 1, targetMuted: true, force: true),
            "Matching epoch with force rewrites LED");
        Assert(!MicMuteService.ShouldApplyLedUpdate(capturedEpoch: 1, currentEpoch: 2, currentLedState: -1, targetMuted: true, force: false),
            "Stale epoch update is dropped");
        Assert(!MicMuteService.ShouldApplyLedUpdate(capturedEpoch: 1, currentEpoch: 2, currentLedState: 0, targetMuted: true, force: true),
            "Stale epoch update is dropped even when force is true");
        Assert(MicMuteService.IsStableEpochSnapshot(7, 7), "Equal epoch before/after mute read is stable");
        Assert(!MicMuteService.IsStableEpochSnapshot(7, 8), "Epoch advancing during mute read is rejected");
        AssertEqual(MicMuteService.EvaluateLedUpdate(capturedEpoch: 2, currentEpoch: 2, currentLedState: 0, targetMuted: true, force: false),
            MicLedUpdateDecision.Apply, "Matching epoch and changed state applies");
        AssertEqual(MicMuteService.EvaluateLedUpdate(capturedEpoch: 2, currentEpoch: 2, currentLedState: 1, targetMuted: true, force: false),
            MicLedUpdateDecision.AlreadyCurrent, "Matching epoch and same state is already current");
        AssertEqual(MicMuteService.EvaluateLedUpdate(capturedEpoch: 1, currentEpoch: 2, currentLedState: 1, targetMuted: true, force: true),
            MicLedUpdateDecision.Superseded, "Stale epoch reports supersession");
        Assert(!MicMuteService.ShouldReportToggle(MicLedUpdateDecision.Superseded),
            "Superseded toggle suppresses stale notification");
        Assert(MicMuteService.ShouldReportToggle(MicLedUpdateDecision.Apply)
            && MicMuteService.ShouldReportToggle(MicLedUpdateDecision.AlreadyCurrent),
            "Applied and already-current toggles still notify");
    }

    private static void VerifyAuditFixes()
    {
        // Z5: conflict argument falls back to in-flight command after slot pickup.
        AssertEqual(
            PrivilegedHardware.ResolveConflictArgument("req1\u001F--apply-battery-mode\u001FOffice", "--read-sensors"),
            "--apply-battery-mode",
            "Slot occupant takes priority over fallback");
        AssertEqual(
            PrivilegedHardware.ResolveConflictArgument(null, "--read-sensors"),
            "--read-sensors",
            "Fallback in-flight argument used when slot already cleared");
        AssertEqual(
            PrivilegedHardware.ResolveConflictArgument(null, null),
            "unknown",
            "Missing occupant and fallback resolves to unknown");

        // Z11: tied support offerings conflict detection.
        Assert(
            !DriverUpdateService.HasConflictingTiedOfferings([
                new Dictionary<int, string> { [23] = "1.12", [10] = "2.0.1" },
                new Dictionary<int, string> { [23] = "1.12", [10] = "2.0.1" }
            ]),
            "Identical tied offerings do not conflict");
        Assert(
            DriverUpdateService.HasConflictingTiedOfferings([
                new Dictionary<int, string> { [23] = "1.12" },
                new Dictionary<int, string> { [23] = "1.10" }
            ]),
            "Disagreeing BIOS versions across tied offerings conflict");
        Assert(
            DriverUpdateService.HasConflictingTiedOfferings([
                new Dictionary<int, string> { [23] = "1.12", [10] = "2.0", [11] = "3.0" },
                new Dictionary<int, string> { [23] = "1.12", [10] = "2.1", [11] = "3.1" }
            ]),
            "Multiple disagreeing core drivers across tied offerings conflict");
        Assert(
            DriverUpdateService.HasConflictingTiedOfferings([
                new Dictionary<int, string> { [23] = "1.12", [10] = "2.0" },
                new Dictionary<int, string> { [23] = "1.12", [10] = "2.1" }
            ]),
            "Single disagreeing non-BIOS driver across tied offerings conflicts");

        // WinTrust offline revocation classification (never accepts CERT_E_REVOKED).
        Assert(WinTrust.IsOfflineRevocationStatus(0x800B010E), "CERT_E_REVOCATION_FAILURE is offline status");
        Assert(WinTrust.IsOfflineRevocationStatus(0x80092013), "CRYPT_E_REVOCATION_OFFLINE is offline status");
        Assert(!WinTrust.IsOfflineRevocationStatus(0x800B010C), "CERT_E_REVOKED must not be treated as offline");
        Assert(!WinTrust.IsOfflineRevocationStatus(0x800B0100), "TRUST_E_NOSIGNATURE must not be treated as offline");

        // #3: Task Manager StartupApproved\Run decoding.
        Assert(StartupManager.IsStartupApprovedEnabled(null), "Null StartupApproved means enabled");
        Assert(StartupManager.IsStartupApprovedEnabled([0x02, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]), "Even 0x02 means enabled");
        Assert(!StartupManager.IsStartupApprovedEnabled([0x03, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]), "Odd 0x03 means disabled");
        Assert(!StartupManager.IsStartupApprovedEnabled([0x07, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]), "Odd 0x07 means disabled");

        Assert(StartupManager.ShouldEnableByDefault(defaultApplied: false, hasExistingRunEntry: false), "Fresh launch enables autostart");
        Assert(!StartupManager.ShouldEnableByDefault(defaultApplied: true, hasExistingRunEntry: false), "Manual opt-out is preserved");
        Assert(!StartupManager.ShouldEnableByDefault(defaultApplied: false, hasExistingRunEntry: true), "Existing Run entry is left alone");
        Assert(!StartupManager.ShouldEnableByDefault(defaultApplied: true, hasExistingRunEntry: true), "Already initialized Run entry stays untouched");

        AssertEqual(HotkeyBindings.Default(HotkeyKey.F10), HotkeyAction.ControlPanel, "F10 defaults to ControlPanel");
        AssertEqual(HotkeyBindings.Default(HotkeyKey.Yoyo), HotkeyAction.ControlPanel, "YOYO defaults to ControlPanel");

        AssertEqual(PowerModeEventService.ClassifyEvent(0x287, true), PowerModeEventService.HotkeyEventAction.Handle, "F7 handled when hotkeys enabled");
        AssertEqual(PowerModeEventService.ClassifyEvent(0x287, false), PowerModeEventService.HotkeyEventAction.Ignore, "F7 ignored when hotkeys disabled");
        AssertEqual(PowerModeEventService.ClassifyEvent(0x28A, false), PowerModeEventService.HotkeyEventAction.Ignore, "F10 ignored when hotkeys disabled");
        AssertEqual(PowerModeEventService.ClassifyEvent(0x28B, false), PowerModeEventService.HotkeyEventAction.Ignore, "YOYO ignored when hotkeys disabled");
        AssertEqual(PowerModeEventService.ClassifyEvent(0x2A7, false), PowerModeEventService.HotkeyEventAction.Ignore, "Fn+R ignored when hotkeys disabled");
        AssertEqual(PowerModeEventService.ClassifyEvent(0x2A3, false), PowerModeEventService.HotkeyEventAction.Ignore, "F3 touchpad bubble ignored when hotkeys disabled");
        AssertEqual(PowerModeEventService.ClassifyEvent(0x2B2, true), PowerModeEventService.HotkeyEventAction.Handle, "Fn+Space notifies when hotkeys enabled");
        AssertEqual(PowerModeEventService.ClassifyEvent(0x2B2, false), PowerModeEventService.HotkeyEventAction.SyncOnly, "Fn+Space syncs silently when hotkeys disabled");
        AssertEqual(PowerModeEventService.ClassifyEvent(0x2A5, true), PowerModeEventService.HotkeyEventAction.SyncOnly, "Performance failure event 0x2A5 stays SyncOnly");
        AssertEqual(PowerModeEventService.ClassifyEvent(0x2A5, false), PowerModeEventService.HotkeyEventAction.SyncOnly, "Performance failure event 0x2A5 stays SyncOnly when hotkeys disabled");
        AssertEqual(PowerModeEventService.ClassifyEvent(0x2A6, true), PowerModeEventService.HotkeyEventAction.SyncOnly, "0x2A6 requests readback instead of blind hotkey toggle");
        AssertEqual(PowerModeEventService.ClassifyEvent(0x2A6, false), PowerModeEventService.HotkeyEventAction.SyncOnly, "0x2A6 syncs silently when hotkeys disabled");
        AssertEqual(PowerModeEventService.ClassifyEvent(0x2A8, true), PowerModeEventService.HotkeyEventAction.SyncOnly, "HUNTER always syncs silently");
        AssertEqual(PowerModeEventService.ClassifyEvent(0x2B4, true), PowerModeEventService.HotkeyEventAction.SyncOnly, "Keyboard backlight Auto 0x2B4 stays SyncOnly");
        AssertEqual(PowerModeEventService.ClassifyEvent(0x2B4, false), PowerModeEventService.HotkeyEventAction.SyncOnly, "Keyboard backlight Auto 0x2B4 stays SyncOnly when hotkeys disabled");
        AssertEqual(PowerModeEventService.ClassifyEvent(0x2C0, true), PowerModeEventService.HotkeyEventAction.Handle, "Legacy Fn+R handled when hotkeys enabled");
        AssertEqual(PowerModeEventService.ClassifyEvent(0x2C0, false), PowerModeEventService.HotkeyEventAction.Ignore, "Legacy Fn+R ignored when hotkeys disabled");
        AssertEqual(PowerModeEventService.ClassifyEvent(0x296, false), PowerModeEventService.HotkeyEventAction.SyncOnly, "Weak charger event bypasses hotkey switch");
        AssertEqual(PowerModeEventService.ClassifyEvent(0x293, false), PowerModeEventService.HotkeyEventAction.SyncOnly, "Ambiguous 0x293 bypasses hotkey switch as log-only");
        AssertEqual(PowerModeEventService.ClassifyEvent(0x2C2, false), PowerModeEventService.HotkeyEventAction.SyncOnly, "Thunderbolt power error bypasses hotkey switch");
        AssertEqual(PowerModeEventService.ClassifyEvent(0x2E0, false), PowerModeEventService.HotkeyEventAction.SyncOnly, "Camera slot removed event stays SyncOnly");
        AssertEqual(PowerModeEventService.ClassifyEvent(0x2E1, false), PowerModeEventService.HotkeyEventAction.SyncOnly, "Camera slot stored event stays SyncOnly");
        AssertEqual(PowerModeEventService.ClassifyEvent(0x2E2, false), PowerModeEventService.HotkeyEventAction.SyncOnly, "Camera orientation event 0x2E2 stays SyncOnly");
        AssertEqual(PowerModeEventService.ClassifyEvent(0x2E3, false), PowerModeEventService.HotkeyEventAction.SyncOnly, "Camera orientation event 0x2E3 stays SyncOnly");
        AssertEqual(PowerModeEventService.ClassifyEvent(0x2E5, false), PowerModeEventService.HotkeyEventAction.SyncOnly, "EC notice 0x2E5 stays SyncOnly");
        AssertEqual(PowerModeEventService.ClassifyEvent(0x2E8, false), PowerModeEventService.HotkeyEventAction.SyncOnly, "EC notice 0x2E8 stays SyncOnly");
        foreach (var diagCode in new uint[]
        {
            0x297, 0x298, 0x299, 0x29A, 0x29B, 0x29C, 0x29D, 0x29E, 0x29F,
            0x2A9, 0x2AA, 0x2E9, 0x279, 0x27A, 0x27B, 0x27C
        })
        {
            Assert(!string.IsNullOrWhiteSpace(PowerModeEventService.DescribeDiagnosticEvent(diagCode)),
                $"Diagnostic event 0x{diagCode:X} has semantic label");
            AssertEqual(PowerModeEventService.ClassifyEvent(diagCode, true), PowerModeEventService.HotkeyEventAction.SyncOnly,
                $"Diagnostic event 0x{diagCode:X} stays SyncOnly when hotkeys enabled");
            AssertEqual(PowerModeEventService.ClassifyEvent(diagCode, false), PowerModeEventService.HotkeyEventAction.SyncOnly,
                $"Diagnostic event 0x{diagCode:X} stays SyncOnly when hotkeys disabled");
            Assert(PowerModeEventService.TryMapChargerEvent(diagCode) is null,
                $"Diagnostic event 0x{diagCode:X} is log-only and not mapped to charger alert");
        }
        Assert(PowerModeEventService.DescribeDiagnosticEvent(0x2FF) is null, "Unknown code 0x2FF has no diagnostic label");
        AssertEqual(PowerModeEventService.ClassifyEvent(0x2FF, false), PowerModeEventService.HotkeyEventAction.Ignore, "Unknown code 0x2FF ignored when hotkeys disabled");
        AssertEqual(PowerModeEventService.TryMapChargerEvent(0x296), ChargerEventKind.WeakCharger, "0x296 maps to WeakCharger");
        Assert(PowerModeEventService.TryMapChargerEvent(0x293) is null, "0x293 is log-only due to KEY_KBDILLUMTOGGLE/ALS collision");
        AssertEqual(PowerModeEventService.TryMapChargerEvent(0x2C2), ChargerEventKind.ThunderboltPowerError, "0x2C2 maps to ThunderboltPowerError");
        Assert(PowerModeEventService.TryMapChargerEvent(0x2A5) is null, "0x2A5 is not a charger event");
        Assert(PowerModeEventService.TryMapChargerEvent(0x2A6) is null, "0x2A6 is not a charger event");
        Assert(PowerModeEventService.TryMapChargerEvent(0x2B4) is null, "0x2B4 is not a charger event");
        Assert(PowerModeEventService.TryMapChargerEvent(0x2A7) is null, "0x2A7 is not a charger event");

        // #6: Short username sanitization must not corrupt technical words.
        var sanitizedShort = HardwareSelfTestService.SanitizeText(
            @"Profile: C:\Users\Al\AppData\Local; Intel Display Audio / SerialIO / PC Manager / DOMAIN\Al",
            @"C:\Users\Al",
            "Al",
            "PC");
        Assert(sanitizedShort.Contains("%USERPROFILE%\\AppData\\Local", StringComparison.Ordinal), "UserProfile redacted");
        Assert(sanitizedShort.Contains("Intel Display Audio / SerialIO / PC Manager", StringComparison.Ordinal), "Short names do not corrupt prose/technical words");
        Assert(sanitizedShort.Contains(@"DOMAIN\<USER>", StringComparison.Ordinal), "Short name redacted in account path context");

        var sanitizedLong = HardwareSelfTestService.SanitizeText(
            @"User Rodney on HONOR-TEST-PC; RodneyDesktop",
            @"C:\Users\Rodney",
            "Rodney",
            "HONOR-TEST-PC");
        Assert(sanitizedLong.Contains("User <USER> on <HOST>; RodneyDesktop", StringComparison.Ordinal), "Long names redact on token boundaries only");

        // #15: HourStepper explicit ButtonWidth scaling.
        using var stepper = new HourStepper { ButtonWidth = 26 };
        AssertEqual(stepper.ButtonWidth, 26, "HourStepper ButtonWidth setter applies directly");

        // Windows 11 native-style NotificationOverlay accent & progress helpers.
        var samplePalette = new byte[32];
        samplePalette[4] = 64; samplePalette[5] = 189; samplePalette[6] = 255; // Dark Light2
        samplePalette[16] = 0; samplePalette[17] = 85; samplePalette[18] = 161; // Light Dark1
        AssertEqual(
            NotificationOverlay.ResolveAccentColor(samplePalette, null, dark: true),
            Color.FromArgb(64, 189, 255),
            "Dark shell accent uses AccentPalette Light2 (index 1)");
        AssertEqual(
            NotificationOverlay.ResolveAccentColor(samplePalette, null, dark: false),
            Color.FromArgb(0, 85, 161),
            "Light shell accent uses AccentPalette Dark1 (index 4)");
        AssertEqual(
            NotificationOverlay.ResolveAccentColor(null, unchecked((int)0xFFD06B10), dark: true),
            Color.FromArgb(0x10, 0x6B, 0xD0),
            "DWM ABGR fallback decodes RGB bytes correctly");
        AssertEqual(NotificationOverlay.StepProgress(0, 2), 0.0, "Backlight step 0 maps to 0.0");
        AssertEqual(NotificationOverlay.StepProgress(1, 2), 0.5, "Backlight step 1 maps to 0.5");
        AssertEqual(NotificationOverlay.StepProgress(2, 2), 1.0, "Backlight step 2 maps to 1.0");
        AssertEqual(NotificationOverlay.RateProgress(60, [60u, 120u]), 0.5, "60 Hz of 120 Hz maps to 0.5");
        AssertEqual(NotificationOverlay.RateProgress(120, [60u, 120u]), 1.0, "120 Hz of 120 Hz maps to 1.0");
        Assert(NotificationOverlay.ContainsCjk("麦克风已关闭"), "Chinese string detected as CJK");
        Assert(!NotificationOverlay.ContainsCjk("Микрофон выключен"), "Russian Cyrillic stays on Latin/Segoe UI font");
        Assert(!NotificationOverlay.ContainsCjk("120 Hz"), "ASCII rate stays on Latin font");
        AssertEqual(NotificationOverlay.ComputeFontPixels(isCjk: true, dpiScale: 1.0F, textScale: 1.0F), 14.0F, "CJK at 100% DPI enforces 14px readability floor");
        AssertEqual(NotificationOverlay.ComputeFontPixels(isCjk: false, dpiScale: 1.0F, textScale: 1.0F), 14.0F, "Latin/Cyrillic at 100% DPI stays 14.0px");
        Assert(NotificationOverlay.ComputeFontPixels(isCjk: true, dpiScale: 1.25F, textScale: 1.25F) > 20.0F, "Accessibility TextScaleFactor scales CJK font size");
        // The Text size setting stops at 225%; anything above it is not a setting a person can pick.
        AssertEqual(NotificationOverlay.ComputeFontPixels(isCjk: false, dpiScale: 1.0F, textScale: 2.25F), 31.5F, "Latin text honours the 225% Text size setting");
        AssertEqual(NotificationOverlay.ComputeFontPixels(isCjk: false, dpiScale: 1.0F, textScale: 9.0F), 31.5F, "Text scale is capped at 225%");
        AssertEqual(NotificationOverlay.ComputeFontPixels(isCjk: false, dpiScale: 1.0F, textScale: 0.5F), 14.0F, "Text scale never goes below 100%");

        // The Windows 11 card moves like the shell's flyout: fast start on the way in, fast end on the way
        // out, and TimeAt is what lets a slide continue from wherever the card already is.
        AssertEqual(Motion.Rise.Ease(0.0), 0.0, "Rise starts at rest");
        AssertEqual(Motion.Rise.Ease(1.0), 1.0, "Rise ends in place");
        Assert(Motion.Rise.Ease(0.5) > 0.8, "Rise covers most of the way in the first half of its time");
        Assert(Motion.Drop.Ease(0.5) < 0.2, "Drop covers little of the way in the first half of its time");
        AssertEqual(Motion.Rise.TimeAt(0.0), 0.0, "TimeAt starts at zero");
        AssertEqual(Motion.Rise.TimeAt(1.0), 1.0, "TimeAt ends at one");
        Assert(Math.Abs(Motion.Rise.TimeAt(Motion.Rise.Ease(0.37)) - 0.37) < 0.001, "Rise inverts itself");
        Assert(Math.Abs(Motion.Drop.TimeAt(Motion.Drop.Ease(0.62)) - 0.62) < 0.001, "Drop inverts itself");
        AssertEqual(Motion.RiseMilliseconds, 345, "Rise takes as long as the shell flyout did");
        AssertEqual(Motion.DropMilliseconds, 150, "Drop takes as long as the shell flyout did");

        Assert(NotificationOverlay.ShouldUseLayeredPopupForFullScreen(NativeMethods.QunsRunningD3dFullScreen, false), "Exclusive fullscreen switches to layered popup");
        Assert(NotificationOverlay.ShouldUseLayeredPopupForFullScreen(NativeMethods.QunsPresentationMode, false), "Presentation mode switches to layered popup");
        Assert(!NotificationOverlay.ShouldUseLayeredPopupForFullScreen(NativeMethods.QunsBusy, false), "Borderless/video at saved resolution keeps native Acrylic popup");
        Assert(NotificationOverlay.ShouldUseLayeredPopupForFullScreen(NativeMethods.QunsBusy, true), "QUNS_BUSY with temporary resolution switch uses layered popup");
        Assert(!NotificationOverlay.ShouldUseLayeredPopupForFullScreen(5, true), "Normal desktop state ignores resolution diff");
        Assert(!NotificationOverlay.ShouldUseLayeredPopupForFullScreen(null, true), "Query failure keeps native Acrylic popup");

        // Upstream v1.16.0 security & stability regression checks.
        var sampleHash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        Assert(
            ApplicationUpdateService.IsValidReleaseAsset(
                "v2.24.0",
                "HonorMagicBookHelper.exe",
                "https://github.com/rd-zzzz/Honor-MagicBook-Helper/releases/download/v2.24.0/HonorMagicBookHelper.exe",
                1024 * 1024,
                sampleHash),
            "Exact release asset URL with positive size and valid sha256 passes");
        Assert(
            !ApplicationUpdateService.IsValidReleaseAsset(
                "v2.24.0",
                "HonorMagicBookHelper.exe",
                "https://github.com/rd-zzzz/Honor-MagicBook-Helper/releases/download/v1.0.0/HonorMagicBookHelper.exe",
                1024 * 1024,
                sampleHash),
            "Mismatched tag URL rejected");
        Assert(
            !ApplicationUpdateService.IsValidReleaseAsset(
                "v2.24.0",
                "HonorMagicBookHelper.exe",
                "https://github.com/rd-zzzz/Honor-MagicBook-Helper/releases/download/v2.24.0/HonorMagicBookHelper.exe",
                0,
                sampleHash),
            "Zero asset size rejected");
        Assert(
            !ApplicationUpdateService.IsValidReleaseAsset(
                "v2.24.0",
                "HonorMagicBookHelper.exe",
                "https://github.com/rd-zzzz/Honor-MagicBook-Helper/releases/download/v2.24.0/HonorMagicBookHelper.exe",
                1024 * 1024,
                null),
            "Missing sha256 rejected");
        Assert(
            !ApplicationUpdateService.IsValidReleaseAsset(
                "v2.24.0/../evil",
                "HonorMagicBookHelper.exe",
                "https://github.com/rd-zzzz/Honor-MagicBook-Helper/releases/download/v2.24.0/../evil/HonorMagicBookHelper.exe",
                1024 * 1024,
                sampleHash),
            "Path traversal tag rejected");

        AssertEqual(
            TouchpadBrightnessService.ExtractDeviceIdPrefix(@"\\?\HID#TOPS010&COL07#5&1234abcd&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}"),
            "TOPS010&COL07",
            "I2C HID interface path extracts hardware ID segment");
        TouchpadBrightnessService.RememberDeviceIds([@"\\?\HID#TOPS010&COL07#5&1234abcd&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}"]);
        Assert(
            TouchpadBrightnessService.IsSupportedDevicePath(@"\\?\HID#TOPS010&COL07#5&9999&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}"),
            "I2C touchpad without VID/PID matches remembered device ID");
        Assert(
            !TouchpadBrightnessService.IsSupportedDevicePath(@"\\?\HID#TOPS0100&COL07#5&9999&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}"),
            "Prefix match is exact and does not accept unrelated device ID");
    }

    private static void VerifySensorHint()
    {
        // A fresh snapshot outranks everything: the title row carries no sentence at all.
        AssertEqual(OverviewPage.ResolveSensorHint(true, false, false), SensorHint.Values,
            "Values without a bound task still show the readings");
        AssertEqual(OverviewPage.ResolveSensorHint(true, true, null), SensorHint.Values,
            "A snapshot wins over a read that is still running");

        // A read under way outranks the missing binding it would otherwise hide.
        AssertEqual(OverviewPage.ResolveSensorHint(false, true, false), SensorHint.Reading,
            "Reading outranks a known missing binding");

        // The actionable reason is only named when the inspection actually answered no.
        AssertEqual(OverviewPage.ResolveSensorHint(false, false, false), SensorHint.NotAuthorized,
            "An unbound task offers the binding link");
        AssertEqual(OverviewPage.ResolveSensorHint(false, false, true), SensorHint.Stale,
            "A bound task with no readings stays a stale reading");
        AssertEqual(OverviewPage.ResolveSensorHint(false, false, null), SensorHint.Stale,
            "An unanswered inspection is not an accusation");
    }

    private static void VerifyBatteryPercent()
    {
        // Unknown is 0xFF (all bits set): bitwise AND must not treat High/Low/Critical/Charging as unknown.
        AssertEqual(DeviceState.BatteryPercent(BatteryChargeStatus.High | BatteryChargeStatus.Charging, 0.9f), 90,
            "High | Charging reports percentage");
        AssertEqual(DeviceState.BatteryPercent(BatteryChargeStatus.Charging, 0.5f), 50,
            "Charging reports percentage");
        AssertEqual(DeviceState.BatteryPercent(BatteryChargeStatus.High, 0.85f), 85,
            "High reports percentage");
        AssertEqual(DeviceState.BatteryPercent(BatteryChargeStatus.Low, 0.25f), 25,
            "Low reports percentage");
        AssertEqual(DeviceState.BatteryPercent(BatteryChargeStatus.Critical, 0.04f), 4,
            "Critical reports percentage");
        AssertEqual(DeviceState.BatteryPercent(0, 0.55f), 55,
            "Zero flag reports percentage");

        AssertEqual(DeviceState.BatteryPercent(BatteryChargeStatus.Unknown, 1.0f), null,
            "Unknown (0xFF) returns null even though WinForms clamps 255 to 1.0");
        AssertEqual(DeviceState.BatteryPercent(BatteryChargeStatus.NoSystemBattery, 0.0f), null,
            "NoSystemBattery returns null");
        AssertEqual(DeviceState.BatteryPercent(BatteryChargeStatus.High | BatteryChargeStatus.NoSystemBattery, 0.8f), null,
            "NoSystemBattery flag combined with other bits still returns null");
        AssertEqual(DeviceState.BatteryPercent(0, -0.01f), null,
            "Negative life percent returns null");
        AssertEqual(DeviceState.BatteryPercent(0, 1.01f), null,
            "Out-of-range life percent returns null");
    }

    private static void VerifyBatteryCapacityIoctl()
    {
        static byte[] BuildInfo(uint capabilities, uint design, uint full, uint cycles)
        {
            var buf = new byte[36];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(0, 4), capabilities);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(12, 4), design);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(16, 4), full);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(32, 4), cycles);
            return buf;
        }

        Assert(BatteryCapacityReader.ParseBatteryInformation(new byte[35]) is null, "Short buffer rejected");
        Assert(BatteryCapacityReader.ParseBatteryInformation(BuildInfo(NativeMethods.BatteryCapacityRelative, 60000, 58000, 12)) is null,
            "Relative capacity unit rejected");
        Assert(BatteryCapacityReader.ParseBatteryInformation(BuildInfo(0, 0, 58000, 12)) is null, "Zero design capacity rejected");
        Assert(BatteryCapacityReader.ParseBatteryInformation(BuildInfo(0, 60000, 0, 12)) is null, "Zero full capacity rejected");

        var zeroCycles = BatteryCapacityReader.ParseBatteryInformation(BuildInfo(0, 60000, 61500, 0));
        Assert(zeroCycles is { } zc && zc.DesignMilliwattHours == 60000 && zc.FullChargeMilliwattHours == 61500 && zc.CycleCount is null && zc.HealthPercent == 100,
            "Zero cycles omitted and health clamped to 100%");

        var normal = BatteryCapacityReader.ParseBatteryInformation(BuildInfo(0, 60000, 54000, 87));
        Assert(normal is { } nc && nc.CycleCount == 87 && nc.HealthPercent == 90,
            "Normal battery info parses cycle count and health");

        static byte[] BuildStatus(int rate)
        {
            var buf = new byte[16];
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(12, 4), rate);
            return buf;
        }

        Assert(BatteryCapacityReader.ParseBatteryStatusRate(new byte[15]) is null, "Short BATTERY_STATUS rejected");
        Assert(BatteryCapacityReader.ParseBatteryStatusRate(BuildStatus(int.MinValue)) is null, "BATTERY_UNKNOWN_RATE rejected");
        Assert(BatteryCapacityReader.ParseBatteryStatusRate(BuildStatus(600_000)) is null, ">500 W rejected");
        AssertEqual(BatteryCapacityReader.ParseBatteryStatusRate(BuildStatus(45_500)), 45.5, "Positive charge rate parsed");
        AssertEqual(BatteryCapacityReader.ParseBatteryStatusRate(BuildStatus(-12_300)), -12.3, "Negative discharge rate parsed");
        AssertEqual(BatteryCapacityReader.ParseBatteryStatusRate(BuildStatus(0)), 0.0, "Zero rate parsed");
    }

    private static void VerifyFanRpmFilter()
    {
        AssertEqual(HardwareSensorController.NormalizeFanRpm(0), 0, "0 RPM (fan stopped) kept");
        AssertEqual(HardwareSensorController.NormalizeFanRpm(2450), 2450, "Normal RPM kept");
        AssertEqual(HardwareSensorController.NormalizeFanRpm(8000), 8000, "Boundary 8000 RPM kept");
        Assert(HardwareSensorController.NormalizeFanRpm(8001) is null, "8001 RPM rejected");
        Assert(HardwareSensorController.NormalizeFanRpm(12269) is null, "Torn reading 12269 rejected");
        Assert(HardwareSensorController.NormalizeFanRpm(53645) is null, "Torn reading 53645 rejected");
        Assert(HardwareSensorController.NormalizeFanRpm(-1) is null, "Negative RPM rejected");

        // Response 02 08: actual speed in bytes 1-2, target in 3-4; both take the torn-read
        // filter because both come from the same EC update.
        AssertEqual(HardwareSensorController.ParseFanResponse([0x00, 0x40, 0x09, 0x50, 0x0C]),
            ((int?)0x0940, (int?)0x0C50), "Fan response parses actual and target");
        AssertEqual(HardwareSensorController.ParseFanResponse([0x00, 0x40, 0x09, 0x01, 0x39]),
            ((int?)0x0940, (int?)null), "Torn target speed is rejected");
        AssertEqual(HardwareSensorController.ParseFanResponse([0x00, 0x40, 0x09]),
            ((int?)0x0940, (int?)null), "Short fan response leaves the target unknown");

        // 0x0902/0x1902/0x100902/0x110902 signed word parsing (HotInterface::GetVoltageUSB*/GetCurrentUSB*).
        AssertEqual(HardwareSensorController.ParseSignedWord([0x00, 0x00, 0x20, 0x4E]), 20000, "Positive signed word parsed");
        AssertEqual(HardwareSensorController.ParseSignedWord([0x00, 0x01, 0xE8, 0x03]), -1000, "Negative sign byte negates magnitude");
        AssertEqual(HardwareSensorController.ParseSignedWord([0x01, 0x00, 0x20, 0x4E]), 0, "Non-zero status returns 0");
        AssertEqual(HardwareSensorController.ParseSignedWord([0x00, 0x00, 0x20]), 0, "Short buffer returns 0");
    }

    private static void VerifyBacklightFallback()
    {
        AssertEqual(KeyboardBacklightController.FallbackForError(KeyboardBacklightLevel.Off, 1), ((byte)0x10, (byte)0), "Off fallback");
        AssertEqual(KeyboardBacklightController.FallbackForError(KeyboardBacklightLevel.Low, 1), ((byte)0x10, (byte)50), "Low fallback");
        AssertEqual(KeyboardBacklightController.FallbackForError(KeyboardBacklightLevel.High, 1), ((byte)0x10, (byte)100), "High fallback");
        Assert(KeyboardBacklightController.FallbackForError(KeyboardBacklightLevel.High, 2) is null, "Non-1 error code does not fallback");
        Assert(KeyboardBacklightController.FallbackForError(KeyboardBacklightLevel.Low, 0) is null, "Zero error code does not fallback");
    }

    private static void VerifyChargerEventAlerts()
    {
        var service = new PowerAlertService(_ => { });
        Assert(service.TryClaimChargerAlert(ChargerEventKind.WeakCharger), "First weak charger alert claimed");
        Assert(!service.TryClaimChargerAlert(ChargerEventKind.WeakCharger), "Second weak charger alert deduplicated");
        Assert(service.TryClaimChargerAlert(ChargerEventKind.UsbCPowerError), "USB-C alert is independent of weak charger");
        Assert(!service.TryClaimChargerAlert(ChargerEventKind.UsbCPowerError), "Second USB-C alert deduplicated");
        Assert(service.TryClaimChargerAlert(ChargerEventKind.ThunderboltPowerError), "Thunderbolt alert is independent");
        Assert(!service.TryClaimChargerAlert(ChargerEventKind.ThunderboltPowerError), "Second Thunderbolt alert deduplicated");

        service.ResetChargerState();
        Assert(service.TryClaimChargerAlert(ChargerEventKind.WeakCharger), "Weak charger resets after unplug");
        Assert(service.TryClaimChargerAlert(ChargerEventKind.UsbCPowerError), "USB-C alert resets after unplug");
        Assert(service.TryClaimChargerAlert(ChargerEventKind.ThunderboltPowerError), "Thunderbolt alert resets after unplug");
    }

    private static void VerifySelfTestHelpers()
    {
        var cameraTokens = HardwareSelfTestService.ExtractHardwareIdTokens(
            @"USB\VID_04f2&PID_b75c&MI_00\6&12345678&0&0000_SERIALXYZ");
        AssertEqual(cameraTokens.Count, 1, "Camera extracts only VID/PID");
        AssertEqual(cameraTokens[0], "VID_04F2&PID_B75C", "Camera VID/PID uppercased without serial");

        var audioTokens = HardwareSelfTestService.ExtractHardwareIdTokens(
            @"HDAUDIO\FUNC_01&VEN_10ec&DEV_0256&SUBSYS_1ee7209d&REV_1000\4&11223344");
        AssertEqual(audioTokens.Count, 2, "Audio extracts VEN/DEV and SUBSYS");
        Assert(audioTokens.Contains("VEN_10EC&DEV_0256") && audioTokens.Contains("SUBSYS_1EE7209D"),
            "Audio tokens exclude instance suffix");

        AssertEqual(HardwareSelfTestService.ExtractHardwareIdTokens(null).Count, 0, "Null PnP ID returns empty");
        AssertEqual(HardwareSelfTestService.FormatWatts(3.0), "3.0 W", "Whole watts formatted with one decimal");
        AssertEqual(HardwareSelfTestService.FormatWatts(27.0), "27.0 W", "Two-digit watts formatted with one decimal");
        AssertEqual(HardwareSelfTestService.FormatWatts(12.34), "12.3 W", "Fractional watts rounded to one decimal");
        AssertEqual(HardwareSelfTestService.FormatBytePreview([]), "len=0", "Empty byte preview");
        AssertEqual(HardwareSelfTestService.FormatBytePreview([0x01, 0x28, 0x5A, 0x00, 0x02, 0x03, 0xFF]),
            "len=7, bytes=[01 28 5A 00 02 03]", "Byte preview truncates to 6 bytes");

        var iccNames = HardwareSelfTestService.FilterHonorIccNames([
            @"C:\Windows\System32\spool\drivers\color\HonorNative.icc",
            @"C:\Windows\System32\spool\drivers\color\MagicBook_sRGB.icm",
            @"C:\Windows\System32\spool\drivers\color\MyMonitor_SN123456.icc",
            @"C:\Windows\System32\spool\drivers\color\honor_notes.txt",
            @"C:\Windows\System32\spool\drivers\color\honornative.icc"
        ]);
        AssertEqual(iccNames.Count, 2, "Only deduplicated OEM ICC/ICM filenames kept");
        Assert(iccNames.Contains("HonorNative.icc") && iccNames.Contains("MagicBook_sRGB.icm"),
            "Personal calibration and non-ICC files excluded");

        AssertEqual(HardwareSelfTestService.FormatFallbackSku(null), "absent", "Null SKU is absent");
        AssertEqual(HardwareSelfTestService.FormatFallbackSku("Default string"), "absent", "Placeholder SKU is absent");
        AssertEqual(HardwareSelfTestService.FormatFallbackSku("C233"), "C233", "Region code SKU kept");
        AssertEqual(HardwareSelfTestService.FormatFallbackSku("C233_CN"), "C233_CN", "Extended region code kept");
        AssertEqual(HardwareSelfTestService.FormatFallbackSku("ABCDEF1234567890"), "present (redacted)", "Long SKU redacted");
        AssertEqual(HardwareSelfTestService.FormatFallbackSku("SN123456"), "present (redacted)", "Long numeric SKU redacted");

        // AMD ADL white-point helpers (BasicDisplayAdapter.dll sub_18005DF60 / sub_18005DB50).
        AssertEqual(AmdAdlWhitePoint.DisplayLogicalIndexOffset, 0x00,
            "ADLDisplayInfo logical display index offset = 0x00");
        AssertEqual(AmdAdlWhitePoint.DisplayLogicalAdapterIndexOffset, 0x08,
            "ADLDisplayInfo logical adapter index offset = 0x08");
        AssertEqual(AmdAdlWhitePoint.DisplayInfoValueOffset, 0x224,
            "ADLDisplayInfo info value offset = 0x224");
        AssertEqual(AmdAdlWhitePoint.GamutRefDestination, 0,
            "ADLGamutReference destination = 0");
        AssertEqual(AmdAdlWhitePoint.GamutRefSource, 1,
            "ADL_GAMUT_REFERENCE_SOURCE = 1");
        AssertEqual(System.Runtime.InteropServices.Marshal.SizeOf<AmdAdlWhitePoint.AdlGamutData>(), 0x2C,
            "ADLGamutData is 44 bytes (0x2C)");
        AssertEqual(AmdAdlWhitePoint.ComputeWhitePoint10000(1.0, 1.0, 1.0), (3127, 3290),
            "Unit gains match CIE 1931 D65 white point");
        var warmWp = AmdAdlWhitePoint.ComputeWhitePoint10000(1.0, 1.0, 0.81900);
        Assert(warmWp.X > 3127 && warmWp.Y > 3290, "Warm blue attenuation shifts white point warmer");
        AssertEqual(AmdAdlWhitePoint.ComputeWhitePoint10000(0.0, 0.0, 0.0), (3127, 3290),
            "Zero gains fall back safely to D65");
        Assert(AmdAdlWhitePoint.SupportsCustomWhitePoint(0x08, 0x10), "Custom gamut 0x08 + wp 0x10 supported");
        Assert(!AmdAdlWhitePoint.SupportsCustomWhitePoint(0x07, 0x10), "Missing gamut custom bit rejected");
        Assert(!AmdAdlWhitePoint.SupportsCustomWhitePoint(0x08, 0x0F), "Missing white-point custom bit rejected");
        var gamut = AmdAdlWhitePoint.BuildWhitePointGamutData(warmWp.X, warmWp.Y);
        AssertEqual(gamut.Feature, AmdAdlWhitePoint.GamutFeatureWhitePoint, "Gamut feature = WHITEPOINT (1)");
        AssertEqual(gamut.PredefinedGamut, AmdAdlWhitePoint.GamutSpaceCustom, "Gamut space = CUSTOM (8)");
        AssertEqual(gamut.WhitePointX, warmWp.X, "Gamut white-point X stored");
        AssertEqual(gamut.WhitePointY, warmWp.Y, "Gamut white-point Y stored");

        // E4/E8/E10 helpers: readback tolerance, structured open failures, enumeration summary.
        var expectedGamut = AmdAdlWhitePoint.BuildWhitePointGamutData(3127, 3290);
        var matchingGamut = expectedGamut;
        Assert(AmdAdlWhitePoint.MatchesWhitePoint(expectedGamut, matchingGamut),
            "Readback exact match accepted");
        var nearGamut = expectedGamut;
        nearGamut.WhitePointX += AmdAdlWhitePoint.WhitePointReadbackTolerance;
        nearGamut.WhitePointY -= AmdAdlWhitePoint.WhitePointReadbackTolerance;
        Assert(AmdAdlWhitePoint.MatchesWhitePoint(expectedGamut, nearGamut),
            "Readback within driver quantization tolerance accepted");
        var offGamut = expectedGamut;
        offGamut.WhitePointX += AmdAdlWhitePoint.WhitePointReadbackTolerance + 1;
        Assert(!AmdAdlWhitePoint.MatchesWhitePoint(expectedGamut, offGamut),
            "Readback outside tolerance rejected");
        var wrongFeature = matchingGamut;
        wrongFeature.Feature = 0;
        Assert(!AmdAdlWhitePoint.MatchesWhitePoint(expectedGamut, wrongFeature),
            "Readback Feature mismatch rejected");
        var wrongGamut = matchingGamut;
        wrongGamut.PredefinedGamut = 7;
        Assert(!AmdAdlWhitePoint.MatchesWhitePoint(expectedGamut, wrongGamut),
            "Readback PredefinedGamut mismatch rejected");

        Assert(AmdAdlWhitePoint.IsPermanentOpenFailure(AmdAdlWhitePoint.OpenFailure.LibraryAbsent),
            "Absent ADL library is a permanent probe failure");
        Assert(AmdAdlWhitePoint.IsPermanentOpenFailure(AmdAdlWhitePoint.OpenFailure.ExportsMissing),
            "Missing ADL exports are a permanent probe failure");
        Assert(!AmdAdlWhitePoint.IsPermanentOpenFailure(AmdAdlWhitePoint.OpenFailure.InitializationFailed),
            "ADL init failure stays transient");
        Assert(!AmdAdlWhitePoint.IsPermanentOpenFailure(AmdAdlWhitePoint.OpenFailure.None),
            "Successful open is not a failure");

        var capsAccumulator = new AmdAdlWhitePoint.CapsAccumulator();
        capsAccumulator.Record(new AmdAdlWhitePoint.AdlGamutInfo { SupportedGamutSpace = 0x07, SupportedWhitePoint = 0x10 });
        capsAccumulator.Record(new AmdAdlWhitePoint.AdlGamutInfo { SupportedGamutSpace = 0x08, SupportedWhitePoint = 0x10 });
        capsAccumulator.Record(new AmdAdlWhitePoint.AdlGamutInfo { SupportedGamutSpace = 0x09, SupportedWhitePoint = 0x11 });
        AssertEqual(capsAccumulator.Summary, "space=0x8, wp=0x10",
            "Probe summary reports first capable display caps, not last display caps");
        AssertEqual(capsAccumulator.FirstObserved, "space=0x7, wp=0x10",
            "First observed caps retained for diagnostics");
        var noCapableCaps = new AmdAdlWhitePoint.CapsAccumulator();
        noCapableCaps.Record(new AmdAdlWhitePoint.AdlGamutInfo { SupportedGamutSpace = 0x07, SupportedWhitePoint = 0x10 });
        noCapableCaps.Record(new AmdAdlWhitePoint.AdlGamutInfo { SupportedGamutSpace = 0x09, SupportedWhitePoint = 0x0F });
        AssertEqual(noCapableCaps.Summary, "space=0x7, wp=0x10",
            "Without capable display summary keeps first observed caps");
        var qualifyingCaps = new AmdAdlWhitePoint.CapsAccumulator();
        qualifyingCaps.Record(new AmdAdlWhitePoint.AdlGamutInfo { SupportedGamutSpace = 0x07, SupportedWhitePoint = 0x10 });
        qualifyingCaps.Record(new AmdAdlWhitePoint.AdlGamutInfo { SupportedGamutSpace = 0x0A, SupportedWhitePoint = 0x11 });
        qualifyingCaps.Record(new AmdAdlWhitePoint.AdlGamutInfo { SupportedGamutSpace = 0x0C, SupportedWhitePoint = 0x12 });
        AssertEqual(qualifyingCaps.Summary, "space=0xA, wp=0x11",
            "First capable display caps are kept when a later capable display differs");

        // Display identity helpers for crash-safe ADL backup matching.
        AssertEqual(AmdAdlWhitePoint.BuildDisplayIdentity(" PCI\\VEN_1002 ", " BOE CQ ", " BOE ", 3),
            "PCI\\VEN_1002|BOE CQ|BOE|c3", "Display identity trims and includes connector");
        AssertEqual(AmdAdlWhitePoint.BuildDisplayIdentity("adapter", " ", " ", 3), string.Empty,
            "Display identity stays empty without display names so index fallback applies");
        var identityBuffer = new byte[12];
        System.Text.Encoding.ASCII.GetBytes("BOE CQ").CopyTo(identityBuffer, 0);
        AssertEqual(AmdAdlWhitePoint.ReadFixedAnsiString(identityBuffer, 0, 12), "BOE CQ",
            "Fixed ADL string stops at NUL and trims");
        AssertEqual(AmdAdlWhitePoint.ReadFixedAnsiString(new byte[] { 1, 2, 3 }, 0, 3), string.Empty,
            "Non-printable fixed string falls back to empty");
        AssertEqual(AmdAdlWhitePoint.ReadFixedAnsiString(identityBuffer, 8, 12), string.Empty,
            "Out-of-range fixed string read is empty");

        // E1: self-test diagnostics must not mutate the cached probe state (including _available).
        var probePermanentField = typeof(AmdAdlWhitePoint).GetField(
            "_probedPermanently", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
        var probeTickField = typeof(AmdAdlWhitePoint).GetField(
            "_lastTransientProbeTick", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
        var probeAvailableField = typeof(AmdAdlWhitePoint).GetField(
            "_available", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
        Assert(probePermanentField is not null && probeTickField is not null && probeAvailableField is not null,
            "Probe cache fields discoverable");
        var beforePermanent = (bool)probePermanentField!.GetValue(null)!;
        var beforeTick = (long)probeTickField!.GetValue(null)!;
        var beforeAvailable = (bool)probeAvailableField!.GetValue(null)!;
        _ = AmdAdlWhitePoint.ProbeDiagnostics();
        AssertEqual((bool)probePermanentField.GetValue(null)!, beforePermanent,
            "ProbeDiagnostics leaves permanent probe cache unchanged");
        AssertEqual((long)probeTickField.GetValue(null)!, beforeTick,
            "ProbeDiagnostics leaves transient probe retry timestamp unchanged");
        AssertEqual((bool)probeAvailableField.GetValue(null)!, beforeAvailable,
            "CI-F06: ProbeDiagnostics leaves _available probe cache unchanged");

        // E3 guard for ADL state reuse.
        Assert(EyeCareService.CanReuseAmdAdlState(false, true, true, null, EyeCareTemperature.Warm, EyeCareTemperature.Warm),
            "Confirmed applied ADL state can be reused");
        Assert(!EyeCareService.CanReuseAmdAdlState(true, true, true, null, EyeCareTemperature.Warm, EyeCareTemperature.Warm),
            "Forced ADL apply is never skipped");
        Assert(!EyeCareService.CanReuseAmdAdlState(false, false, true, null, EyeCareTemperature.Warm, EyeCareTemperature.Warm),
            "Reuse requires ADL applied flag");
        Assert(!EyeCareService.CanReuseAmdAdlState(false, true, false, null, EyeCareTemperature.Warm, EyeCareTemperature.Warm),
            "Reuse requires confirmed applied state");
        Assert(!EyeCareService.CanReuseAmdAdlState(false, true, true, "failed", EyeCareTemperature.Warm, EyeCareTemperature.Warm),
            "Reuse is blocked while an error is pending");
        Assert(!EyeCareService.CanReuseAmdAdlState(false, true, true, null, EyeCareTemperature.Cool, EyeCareTemperature.Warm),
            "Reuse requires the same temperature");

        // E5/E6 backup serialization and matching helpers.
        var backupEntries = new List<AmdAdlWhitePoint.SavedDisplay>
        {
            new(1, 2, "PCI\\VEN_1002|BOE CQ|BOE|c3", new AmdAdlWhitePoint.AdlGamutData
            {
                Feature = 1, PredefinedGamut = 8, PredefinedWhitePoint = 0,
                WhitePointX = 3127, WhitePointY = 3290,
                RedX = 111, RedY = 222, GreenX = 333, GreenY = 444, BlueX = 555, BlueY = 666
            }),
            new(0, 1, string.Empty, new AmdAdlWhitePoint.AdlGamutData
            {
                Feature = 3, PredefinedGamut = 4, PredefinedWhitePoint = 5,
                WhitePointX = 6, WhitePointY = 7,
                RedX = 8, RedY = 9, GreenX = 10, GreenY = 11, BlueX = 12, BlueY = 13
            })
        };
        var serializedBackup = AmdAdlWhitePoint.SerializeBackup(backupEntries);
        Assert(AmdAdlWhitePoint.TryDeserializeBackup(serializedBackup, out var parsedBackup) && parsedBackup.Count == 2,
            "ADL white-point backup round-trips");
        AssertEqual(parsedBackup[0].AdapterIndex, 1, "Backup adapter index round-trips");
        AssertEqual(parsedBackup[0].DisplayIndex, 2, "Backup display index round-trips");
        AssertEqual(parsedBackup[0].Identity, "PCI\\VEN_1002|BOE CQ|BOE|c3", "Backup identity round-trips");
        AssertEqual(parsedBackup[0].Original.WhitePointX, 3127, "Backup white-point X round-trips");
        AssertEqual(parsedBackup[0].Original.BlueY, 666, "Backup RGBCMY fields round-trip");
        AssertEqual(parsedBackup[1].Identity, string.Empty, "Empty backup identity round-trips");
        AssertEqual(parsedBackup[1].Original.PredefinedWhitePoint, 5, "Backup all gamut words round-trip");

        var corruptMagic = (byte[])serializedBackup.Clone();
        corruptMagic[0] ^= 0xFF;
        Assert(!AmdAdlWhitePoint.TryDeserializeBackup(corruptMagic, out _), "Backup with bad magic rejected");
        Assert(!AmdAdlWhitePoint.TryDeserializeBackup(serializedBackup.AsSpan(0, serializedBackup.Length - 1), out _),
            "Truncated backup rejected");
        Assert(!AmdAdlWhitePoint.TryDeserializeBackup(serializedBackup.Concat(new byte[] { 0 }).ToArray(), out _),
            "Backup with trailing bytes rejected");
        var oversizedCount = (byte[])serializedBackup.Clone();
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(oversizedCount.AsSpan(8, 4), 1000);
        Assert(!AmdAdlWhitePoint.TryDeserializeBackup(oversizedCount, out _), "Backup with excessive entry count rejected");
        var negativeIdentity = (byte[])serializedBackup.Clone();
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(negativeIdentity.AsSpan(20, 4), -1);
        Assert(!AmdAdlWhitePoint.TryDeserializeBackup(negativeIdentity, out _), "Backup with negative identity length rejected");
        Assert(!AmdAdlWhitePoint.TryDeserializeBackup(new byte[] { 1, 2, 3 }, out _),
            "Short backup rejected");

        var atomicBackupDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "HonorAdlBackupTest_" + Guid.NewGuid().ToString("N"));
        try
        {
            System.IO.Directory.CreateDirectory(atomicBackupDir);
            var backupPath = System.IO.Path.Combine(atomicBackupDir, "amd-adl-whitepoint.bin");
            AmdAdlWhitePoint.WriteBackupAtomically(backupPath, backupEntries);
            Assert(System.IO.File.ReadAllBytes(backupPath).SequenceEqual(serializedBackup),
                "Atomic ADL backup writes serialized bytes");
            Assert(System.IO.Directory.GetFiles(atomicBackupDir, "*.tmp").Length == 0,
                "Atomic ADL backup leaves no temp file");
            AmdAdlWhitePoint.WriteBackupAtomically(backupPath, [backupEntries[0]]);
            Assert(AmdAdlWhitePoint.TryDeserializeBackup(System.IO.File.ReadAllBytes(backupPath), out var overwritten)
                && overwritten.Count == 1 && overwritten[0].AdapterIndex == 1,
                "Atomic ADL backup overwrites atomically with new contents");
            Assert(System.IO.Directory.GetFiles(atomicBackupDir, "*.tmp").Length == 0,
                "Atomic ADL overwrite leaves no temp file");
        }
        finally
        {
            try { System.IO.Directory.Delete(atomicBackupDir, recursive: true); } catch { }
        }

        // E6/E5 matching: reindexed identity matches, stale displays prune only on complete enumeration.
        static AmdAdlWhitePoint.SavedDisplay SavedAdl(string identity, int adapter, int display)
            => new(adapter, display, identity,
                new AmdAdlWhitePoint.AdlGamutData { Feature = 1, PredefinedGamut = 8, WhitePointX = 10, WhitePointY = 20 });
        static AmdAdlWhitePoint.DisplayRef CurrentAdl(string identity, int adapter, int display)
            => new(adapter, display, identity);

        var matchReindex = AmdAdlWhitePoint.MatchBackupDisplays(
            [SavedAdl("A", 0, 1)],
            [CurrentAdl("A", 0, 3)],
            enumerationComplete: true);
        AssertEqual(matchReindex[0].Kind, AmdAdlWhitePoint.BackupMatchKind.Matched,
            "Reindexed display matches saved backup by identity");
        AssertEqual(matchReindex[0].Current.DisplayIndex, 3, "Matched backup restores using current display index");

        var matchStale = AmdAdlWhitePoint.MatchBackupDisplays(
            [SavedAdl("A", 0, 1)],
            [CurrentAdl("B", 0, 1)],
            enumerationComplete: true);
        AssertEqual(matchStale[0].Kind, AmdAdlWhitePoint.BackupMatchKind.Stale,
            "Saved display now replaced by different identity is stale on complete enumeration");

        var matchIncomplete = AmdAdlWhitePoint.MatchBackupDisplays(
            [SavedAdl("A", 0, 1)],
            [CurrentAdl("B", 0, 1)],
            enumerationComplete: false);
        AssertEqual(matchIncomplete[0].Kind, AmdAdlWhitePoint.BackupMatchKind.Unknown,
            "Incomplete enumeration never prunes saved backup");

        var matchEmpty = AmdAdlWhitePoint.MatchBackupDisplays(
            [SavedAdl("A", 0, 1)],
            [],
            enumerationComplete: true);
        AssertEqual(matchEmpty[0].Kind, AmdAdlWhitePoint.BackupMatchKind.Unknown,
            "Empty display enumeration never prunes saved backup");

        var matchUnreliable = AmdAdlWhitePoint.MatchBackupDisplays(
            [SavedAdl("A", 0, 1)],
            [CurrentAdl(string.Empty, 0, 3)],
            enumerationComplete: true);
        AssertEqual(matchUnreliable[0].Kind, AmdAdlWhitePoint.BackupMatchKind.Unknown,
            "Missing current identities prevent pruning a saved backup");

        var matchEmptyIdentitySameIndex = AmdAdlWhitePoint.MatchBackupDisplays(
            [SavedAdl(string.Empty, 0, 1)],
            [CurrentAdl("A", 0, 1)],
            enumerationComplete: true);
        AssertEqual(matchEmptyIdentitySameIndex[0].Kind, AmdAdlWhitePoint.BackupMatchKind.Matched,
            "Index fallback matches saved backup without identity");

        var matchEmptyIdentityMoved = AmdAdlWhitePoint.MatchBackupDisplays(
            [SavedAdl(string.Empty, 0, 1)],
            [CurrentAdl("A", 0, 2)],
            enumerationComplete: true);
        AssertEqual(matchEmptyIdentityMoved[0].Kind, AmdAdlWhitePoint.BackupMatchKind.Stale,
            "Missing saved identity with changed index is stale on complete enumeration");

        var matchDuplicate = AmdAdlWhitePoint.MatchBackupDisplays(
            [SavedAdl("A", 0, 1), SavedAdl("A", 0, 2)],
            [CurrentAdl("A", 0, 2), CurrentAdl("A", 0, 1)],
            enumerationComplete: true);
        AssertEqual(matchDuplicate[0].Current.DisplayIndex, 1, "Duplicate identical monitors prefer exact saved index");
        AssertEqual(matchDuplicate[1].Current.DisplayIndex, 2, "Duplicate identical monitors keep distinct matches");

        var matchDuplicateOneGone = AmdAdlWhitePoint.MatchBackupDisplays(
            [SavedAdl("A", 0, 1), SavedAdl("A", 0, 2)],
            [CurrentAdl("A", 0, 1)],
            enumerationComplete: true);
        AssertEqual(matchDuplicateOneGone[0].Kind, AmdAdlWhitePoint.BackupMatchKind.Matched,
            "Remaining duplicate monitor matches");
        AssertEqual(matchDuplicateOneGone[1].Kind, AmdAdlWhitePoint.BackupMatchKind.Stale,
            "Disconnected duplicate monitor backup is stale");

        var matchEmptySavedIdentityToMissing = AmdAdlWhitePoint.MatchBackupDisplays(
            [SavedAdl(string.Empty, 0, 1)],
            [CurrentAdl("A", 0, 2), CurrentAdl(string.Empty, 0, 3)],
            enumerationComplete: true);
        AssertEqual(matchEmptySavedIdentityToMissing[0].Kind, AmdAdlWhitePoint.BackupMatchKind.Unknown,
            "Unreliable current identities prevent pruning an identityless saved backup");

        var matchEmptySavedIdentityMissingReliable = AmdAdlWhitePoint.MatchBackupDisplays(
            [SavedAdl(string.Empty, 0, 1)],
            [CurrentAdl("A", 0, 2)],
            enumerationComplete: true);
        AssertEqual(matchEmptySavedIdentityMissingReliable[0].Kind, AmdAdlWhitePoint.BackupMatchKind.Stale,
            "Reliable complete enumeration prunes an identityless missing saved backup");

        var matchConflictingSameIndexIncomplete = AmdAdlWhitePoint.MatchBackupDisplays(
            [SavedAdl("A", 0, 1)],
            [CurrentAdl("B", 0, 1), CurrentAdl(string.Empty, 0, 2)],
            enumerationComplete: false);
        AssertEqual(matchConflictingSameIndexIncomplete[0].Kind, AmdAdlWhitePoint.BackupMatchKind.Unknown,
            "Conflicting same-index backup stays Unknown on incomplete enumeration");

        var matchConflictingSameIndexUnreliable = AmdAdlWhitePoint.MatchBackupDisplays(
            [SavedAdl("A", 0, 1)],
            [CurrentAdl("B", 0, 1), CurrentAdl(string.Empty, 0, 2)],
            enumerationComplete: true);
        AssertEqual(matchConflictingSameIndexUnreliable[0].Kind, AmdAdlWhitePoint.BackupMatchKind.Unknown,
            "Conflicting same-index backup stays Unknown when another current identity is missing");

        var savedLookup = new Dictionary<(int AdapterIndex, int DisplayIndex), AmdAdlWhitePoint.SavedDisplay>
        {
            [(0, 1)] = SavedAdl("A", 0, 1),
            [(0, 4)] = SavedAdl("B", 0, 4)
        };
        var displayA = new AmdAdlWhitePoint.EnumeratedDisplay(0, 1, "A", true);
        var displayBAtAIndex = new AmdAdlWhitePoint.EnumeratedDisplay(0, 1, "B", true);
        var displayEmptyAtAIndex = new AmdAdlWhitePoint.EnumeratedDisplay(0, 1, string.Empty, true);
        var displayBAtOwnIndex = new AmdAdlWhitePoint.EnumeratedDisplay(0, 4, "B", true);
        Assert(AmdAdlWhitePoint.IsSameIndexBackupCompatible(savedLookup[(0, 1)], displayA),
            "Same-index backup compatible when identities match");
        Assert(!AmdAdlWhitePoint.IsSameIndexBackupCompatible(savedLookup[(0, 1)], displayBAtAIndex),
            "Same-index backup incompatible when identities differ");
        Assert(AmdAdlWhitePoint.IsSameIndexBackupCompatible(savedLookup[(0, 1)], displayEmptyAtAIndex),
            "Same-index backup compatible when current identity is unavailable");
        AssertEqual(AmdAdlWhitePoint.FindSavedKeyForDisplay(savedLookup, displayA), ((int, int)?)(0, 1),
            "Matching same-index backup key found");
        Assert(AmdAdlWhitePoint.FindSavedKeyForDisplay(savedLookup, displayBAtAIndex) is null,
            "Incompatible same-index backup key rejected even if another entry shares its identity");
        AssertEqual(AmdAdlWhitePoint.FindSavedKeyForDisplay(savedLookup, displayEmptyAtAIndex), ((int, int)?)(0, 1),
            "Index fallback finds same-index backup when current identity is unavailable");
        AssertEqual(AmdAdlWhitePoint.FindSavedKeyForDisplay(savedLookup, displayBAtOwnIndex), ((int, int)?)(0, 4),
            "Matching same-index entry with own identity found");

        // Two current duplicate-identity displays must each capture their own original.
        var duplicateCurrentKeys = new HashSet<(int AdapterIndex, int DisplayIndex)> { (0, 1), (0, 2) };
        var duplicateSaved = new Dictionary<(int AdapterIndex, int DisplayIndex), AmdAdlWhitePoint.SavedDisplay>();
        var duplicateFirst = new AmdAdlWhitePoint.EnumeratedDisplay(0, 2, "A", true);
        var duplicateSecond = new AmdAdlWhitePoint.EnumeratedDisplay(0, 1, "A", true);
        Assert(AmdAdlWhitePoint.SelectRemapKeyForDisplay(duplicateSaved, duplicateFirst, duplicateCurrentKeys) is null,
            "Fresh duplicate-identity display captures its own backup first");
        duplicateSaved[(0, 2)] = SavedAdl("A", 0, 2);
        Assert(AmdAdlWhitePoint.SelectRemapKeyForDisplay(duplicateSaved, duplicateSecond, duplicateCurrentKeys) is null,
            "Second duplicate-identity display does not steal a backup at another current display's key");
        duplicateSaved[(0, 1)] = SavedAdl("A", 0, 1);
        // CI-F04 / HB-F03: verify production key retention instead of counting test inserts.
        var keptDupKeys = AmdAdlWhitePoint.SelectSavedKeysToKeepForApply(
            duplicateSaved,
            [duplicateFirst, duplicateSecond],
            duplicateCurrentKeys);
        Assert(keptDupKeys.Contains((0, 1)) && keptDupKeys.Contains((0, 2)) && keptDupKeys.Count == 2,
            "CI-F04: duplicate-identity displays keep both own backup keys");

        var renumberedSaved = new Dictionary<(int AdapterIndex, int DisplayIndex), AmdAdlWhitePoint.SavedDisplay>
        {
            [(0, 1)] = SavedAdl("A", 0, 1),
            [(0, 2)] = SavedAdl("A", 0, 2)
        };
        var renumberedTargets = new[]
        {
            new AmdAdlWhitePoint.EnumeratedDisplay(0, 3, "A", true),
            new AmdAdlWhitePoint.EnumeratedDisplay(0, 4, "A", true)
        };
        var renumberedCurrent = new HashSet<(int AdapterIndex, int DisplayIndex)> { (0, 3), (0, 4) };
        var keptRenumbered = AmdAdlWhitePoint.SelectSavedKeysToKeepForApply(
            renumberedSaved, renumberedTargets, renumberedCurrent);
        Assert(keptRenumbered.Contains((0, 1)) && keptRenumbered.Contains((0, 2)) && keptRenumbered.Count == 2,
            "HB-F03: two renumbered duplicate-identity displays claim distinct backup keys");

        var staleKeySaved = new Dictionary<(int AdapterIndex, int DisplayIndex), AmdAdlWhitePoint.SavedDisplay>
        {
            [(0, 5)] = SavedAdl("A", 0, 5)
        };
        AssertEqual(
            AmdAdlWhitePoint.SelectRemapKeyForDisplay(staleKeySaved, duplicateSecond, duplicateCurrentKeys),
            ((int, int)?)(0, 5),
            "Unoccupied renumbered backup key can still be remapped by identity");
        var occupiedKeys = new HashSet<(int AdapterIndex, int DisplayIndex)> { (0, 1), (0, 2), (0, 5) };
        Assert(AmdAdlWhitePoint.SelectRemapKeyForDisplay(staleKeySaved, duplicateSecond, occupiedKeys) is null,
            "Backup key occupied by a current display is never remapped away");

        // Apply keeps compatible backups for target displays instead of restoring and re-capturing them.
        var applySaved = new Dictionary<(int AdapterIndex, int DisplayIndex), AmdAdlWhitePoint.SavedDisplay>
        {
            [(0, 1)] = SavedAdl("A", 0, 1),
            [(0, 2)] = SavedAdl("OLD", 0, 2),
            [(0, 5)] = SavedAdl("C", 0, 5),
            [(0, 9)] = SavedAdl("LEFTOVER", 0, 9)
        };
        var applyTargets = new List<AmdAdlWhitePoint.EnumeratedDisplay>
        {
            new(0, 1, "A", true),
            new(0, 2, "NEW", true),
            new(0, 3, "C", true)
        };
        var applyCurrentKeys = new HashSet<(int AdapterIndex, int DisplayIndex)> { (0, 1), (0, 2), (0, 3) };
        var keepForApply = AmdAdlWhitePoint.SelectSavedKeysToKeepForApply(applySaved, applyTargets, applyCurrentKeys);
        Assert(keepForApply.Contains((0, 1)), "Same-index compatible backup is reused during Apply");
        Assert(keepForApply.Contains((0, 5)), "Vacant identity-matched backup is kept for remap during Apply");
        Assert(!keepForApply.Contains((0, 2)), "Conflicting same-index backup is not kept during Apply");
        Assert(!keepForApply.Contains((0, 9)), "Leftover backup for a non-target display is restored/pruned during Apply");
    }

    private static void VerifyShouldSaveBounds()
    {
        var original = new Rectangle(120, 80, 760, 470);
        var moved = new Rectangle(240, 120, 760, 470);
        var resized = new Rectangle(120, 80, 820, 520);

        Assert(ControlPanelForm.ShouldSaveBounds(false, FormWindowState.Normal, original, null),
            "Normal floating close saves bounds");
        Assert(!ControlPanelForm.ShouldSaveBounds(true, FormWindowState.Normal, original, null),
            "Docked panel never overwrites floating bounds");
        Assert(!ControlPanelForm.ShouldSaveBounds(false, FormWindowState.Minimized, original, null),
            "Minimized floating panel skips saving bounds");
        Assert(!ControlPanelForm.ShouldSaveBounds(false, FormWindowState.Maximized, original, null),
            "Maximized floating panel skips saving bounds");
        Assert(!ControlPanelForm.ShouldSaveBounds(false, FormWindowState.Normal, original, original),
            "Unchanged floating panel after reset skips saving bounds");
        Assert(ControlPanelForm.ShouldSaveBounds(false, FormWindowState.Normal, moved, original),
            "Moved floating panel after reset saves new bounds");
        Assert(ControlPanelForm.ShouldSaveBounds(false, FormWindowState.Normal, resized, original),
            "Resized floating panel after reset saves new bounds");

        var defaultBounds = ControlPanelForm.DefaultFloatingBounds(new Rectangle(0, 0, 3120, 1972), 2.25f);
        AssertEqual(defaultBounds, new Rectangle(1383, 887, 1710, 1058),
            "Default floating bounds sit at bottom-right at 225% DPI");

        var smallBounds = ControlPanelForm.DefaultFloatingBounds(new Rectangle(0, 0, 800, 600), 1.5f);
        AssertEqual(smallBounds.Width, 800 - (int)Math.Round(Metrics.WorkAreaMargin * 1.5f),
            "Small working area clamps default floating width");

        var centeredDock = ControlPanelForm.DockBounds(
            new Rectangle(100, 0, 1920, 1032), new Size(620, 690), bottomMargin: 12, sideMargin: 0,
            ControlPanelPlacement.Docked);
        AssertEqual(centeredDock, new Rectangle(750, 330, 620, 690),
            "Centered dock bounds sit horizontally centred above the taskbar");

        var leftDock = ControlPanelForm.DockBounds(
            new Rectangle(100, 0, 1920, 1032), new Size(620, 690), bottomMargin: 12, sideMargin: 12,
            ControlPanelPlacement.DockedLeft);
        AssertEqual(leftDock, new Rectangle(112, 330, 620, 690),
            "Left dock bounds align to the working area left edge with matching bottom and side gaps");
    }

    private static void VerifySenaryMicrophoneBackends()
    {
        // Senary IPropertyStore decode mapping.
        AssertEqual(SenaryPropertyStore.DecodeScene(0, 0), MicrophoneScene.Ambient, "PID 11=0, PID 30=0 -> Ambient");
        AssertEqual(SenaryPropertyStore.DecodeScene(0, 1), MicrophoneScene.Ambient, "PID 11=0, PID 30=1 -> Ambient");
        AssertEqual(SenaryPropertyStore.DecodeScene(2, 0), MicrophoneScene.Group, "PID 11!=0, PID 30=0 -> Group");
        AssertEqual(SenaryPropertyStore.DecodeScene(1, 1), MicrophoneScene.Single, "PID 11!=0, PID 30=1 -> Single");
        Assert(SenaryPropertyStore.DecodeScene(2, 9) is null, "Unknown PID 30 value returns null");

        // 3.5 mm headset microphone degrades Group -> Single.
        AssertEqual(SenaryPropertyStore.EffectiveScene(MicrophoneScene.Group, isHeadset35mm: true),
            MicrophoneScene.Single, "3.5mm headset maps Group -> Single");
        AssertEqual(SenaryPropertyStore.EffectiveScene(MicrophoneScene.Single, isHeadset35mm: true),
            MicrophoneScene.Single, "3.5mm headset keeps Single");
        AssertEqual(SenaryPropertyStore.EffectiveScene(MicrophoneScene.Ambient, isHeadset35mm: true),
            MicrophoneScene.Ambient, "3.5mm headset keeps Ambient");
        AssertEqual(SenaryPropertyStore.EffectiveScene(MicrophoneScene.Group, isHeadset35mm: false),
            MicrophoneScene.Group, "Built-in array keeps Group");

        // Senary IPropertyStore write order and values.
        static void AssertWrites(IReadOnlyList<(int PropertyId, uint Value)> actual, (int, uint)[] expected, string label)
        {
            AssertEqual(actual.Count, expected.Length, label + " count");
            for (var i = 0; i < expected.Length; i++)
                AssertEqual(actual[i], expected[i], $"{label}[{i}]");
        }

        AssertWrites(SenaryPropertyStore.EncodeValues(MicrophoneScene.Single, false),
            [(11, 2u), (0, 1u), (10, 25u), (30, 1u)], "Single built-in");
        AssertWrites(SenaryPropertyStore.EncodeValues(MicrophoneScene.Group, false),
            [(11, 2u), (0, 1u), (10, 25u), (30, 0u)], "Group built-in");
        AssertWrites(SenaryPropertyStore.EncodeValues(MicrophoneScene.Ambient, false),
            [(11, 0u), (0, 0u), (10, 0u), (30, 0u)], "Ambient built-in");
        AssertWrites(SenaryPropertyStore.EncodeValues(MicrophoneScene.Group, true),
            [(11, 2u), (0, 1u), (10, 25u), (30, 1u)], "Group on 3.5mm headset");
        Assert(SenaryPropertyStore.IsOptionalEnableKey(0) && SenaryPropertyStore.IsOptionalEnableKey(10),
            "PID 0 and PID 10 are optional enable keys");
        Assert(!SenaryPropertyStore.IsOptionalEnableKey(11) && !SenaryPropertyStore.IsOptionalEnableKey(30),
            "PID 11 and PID 30 are required keys");

        // Elevoc JSON request builders.
        var ep = "{0.0.1.00000000}.{11111111-2222-3333-4444-555555555555}";
        AssertEqual(SenaryElevocRpc.BuildGetFunctionsRequest(ep),
            "{\"request\":\"GetFunctionsByEndpoint\",\"endpoint\":\"" + ep + "\"}", "GetFunctions JSON");
        AssertEqual(SenaryElevocRpc.BuildGetModeRequest(ep),
            "{\"request\":\"GetMode\",\"link\":\"app_uplink\",\"endpoint\":\"" + ep + "\"}", "GetMode JSON");
        AssertEqual(SenaryElevocRpc.BuildSetModeRequest(ep, MicrophoneScene.Single),
            "{\"request\":\"SetMode\",\"link\":\"uplink\",\"mode\":\"private\",\"CALLER\":\"SDK\",\"endpoint\":\"" + ep + "\"}",
            "SetMode private JSON");
        AssertEqual(SenaryElevocRpc.BuildSetModeRequest(ep, MicrophoneScene.Group),
            "{\"request\":\"SetMode\",\"link\":\"uplink\",\"mode\":\"shared\",\"CALLER\":\"SDK\",\"endpoint\":\"" + ep + "\"}",
            "SetMode shared JSON");
        AssertEqual(SenaryElevocRpc.BuildSetModeRequest(ep, MicrophoneScene.Ambient),
            "{\"request\":\"SetMode\",\"link\":\"uplink\",\"mode\":\"environmental\",\"CALLER\":\"SDK\",\"endpoint\":\"" + ep + "\"}",
            "SetMode environmental JSON");
        Assert(SenaryElevocRpc.BuildSetModeRequest(ep, (MicrophoneScene)999) is null, "Invalid scene rejected");

        // Elevoc JSON response parsing.
        Assert(SenaryElevocRpc.TryParseSupportsUplink("{\"Content\":{\"supported_functions\":[\"downlink\",\"uplink\"]}}"),
            "uplink capability detected");
        Assert(!SenaryElevocRpc.TryParseSupportsUplink("{\"Content\":{\"supported_functions\":[\"downlink\"]}}"),
            "missing uplink rejected");
        Assert(!SenaryElevocRpc.TryParseSupportsUplink("{\"Content\":{}}"), "missing array rejected");
        Assert(!SenaryElevocRpc.TryParseSupportsUplink("{bad json"), "malformed JSON rejected");

        Assert(SenaryElevocRpc.TryParseMode("{\"Content\":{\"mode\":\"private\"}}", out var m1) && m1 == MicrophoneScene.Single,
            "private -> Single");
        Assert(SenaryElevocRpc.TryParseMode("{\"Content\":{\"mode\":\"shared\"}}", out var m2) && m2 == MicrophoneScene.Group,
            "shared -> Group");
        Assert(SenaryElevocRpc.TryParseMode("{\"Content\":{\"mode\":\"environmental\"}}", out var m3) && m3 == MicrophoneScene.Ambient,
            "environmental -> Ambient");
        Assert(SenaryElevocRpc.TryParseKnownMode("{\"Content\":{\"mode\":\"voiceid\"}}", out var km1) && km1 == "voiceid",
            "voiceid recognized as known Elevoc mode");
        Assert(SenaryElevocRpc.TryParseKnownMode("{\"Content\":{\"mode\":\"special\"}}", out var km2) && km2 == "special",
            "special recognized as known Elevoc mode");
        Assert(!SenaryElevocRpc.TryParseMode("{\"Content\":{\"mode\":\"voiceid\"}}", out _),
            "voiceid does not map to UI radio button");
        Assert(!SenaryElevocRpc.TryParseMode("{\"Content\":{\"mode\":\"special\"}}", out _),
            "special does not map to UI radio button");
        Assert(!SenaryElevocRpc.TryParseKnownMode("{\"Content\":{\"mode\":\"cinema\"}}", out _), "unknown mode rejected");
        Assert(!SenaryElevocRpc.TryParseMode("{}", out _), "missing Content rejected");
        Assert(!SenaryElevocRpc.TryParseMode("{\"Content\":{\"mode\":42}}", out _), "non-string mode rejected");
        AssertEqual(SenaryElevocRpc.FormatLogSnippet("  {\"a\":1}\r\n{\"b\":2}  "), "{\"a\":1}  {\"b\":2}",
            "Log snippet collapses newlines");
        AssertEqual(SenaryElevocRpc.FormatLogSnippet(null), "(empty)", "Null log snippet");

        // NDR 2.0 FC_C_WSTRING round-trip, MaxCount == 0x5000 (20480), alignment, and malformed input checks.
        var sample = "{\"Content\":{\"mode\":\"private\",\"note\":\"单人\"}}";
        var encoded = SenaryElevocRpc.EncodeNdrConformantWString(sample);
        AssertEqual(System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(encoded.AsSpan(0, 4)),
            (uint)SenaryElevocRpc.MaxStringChars, "NDR MaxCount must equal 0x5000 (20480)");
        AssertEqual(System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(encoded.AsSpan(4, 4)),
            0u, "NDR Offset must be 0");
        AssertEqual(System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(encoded.AsSpan(8, 4)),
            (uint)(sample.Length + 1), "NDR ActualCount must match string length + NUL");
        AssertEqual(encoded.Length % 4, 0, "NDR payload padded to 4-byte boundary");
        Assert(SenaryElevocRpc.TryDecodeNdrConformantWString(encoded, out var decoded) && decoded == sample,
            "NDR FC_C_WSTRING round-trip");

        var oversizeThrown = false;
        try
        {
            _ = SenaryElevocRpc.EncodeNdrConformantWString(new string('a', SenaryElevocRpc.MaxStringChars));
        }
        catch (ArgumentOutOfRangeException)
        {
            oversizeThrown = true;
        }
        Assert(oversizeThrown, "NDR encoder rejects strings >= 20480 chars");

        var withReturnValue = encoded.Concat(new byte[] { 0, 0, 0, 0, 0, 0 }).ToArray();
        Assert(SenaryElevocRpc.TryDecodeNdrConformantWString(withReturnValue, out var decodedRet) && decodedRet == sample,
            "NDR FC_C_WSTRING tolerates trailing return value");

        Assert(!SenaryElevocRpc.TryDecodeNdrConformantWString(encoded.AsSpan(0, 8), out _), "Short header rejected");
        var unpaddedLength = 12 + (sample.Length + 1) * 2;
        Assert(!SenaryElevocRpc.TryDecodeNdrConformantWString(encoded.AsSpan(0, unpaddedLength - 2), out _),
            "Truncated payload rejected");
        var badOffset = (byte[])encoded.Clone();
        badOffset[4] = 1;
        Assert(!SenaryElevocRpc.TryDecodeNdrConformantWString(badOffset, out _), "Non-zero offset rejected");
        var zeroCount = new byte[12];
        Assert(!SenaryElevocRpc.TryDecodeNdrConformantWString(zeroCount, out _), "Zero actualCount rejected");
    }

    private static void VerifyTouchpadDiscovery()
    {
        var parsed = TouchpadVendorLink.ParseHardwareIds(
        [
            ("1006GoodixForcePad", @"HID\VID_27C6&PID_0F9A"),
            ("1007goodixforcepad_alt", @"HID\VID_35cc&PID_0104;HID\VID_27C6&PID_0F9A"),
            ("1008GoodixForcePad_pair", @"HID\VID_1234&REV_01;HID\PID_5678"),
            ("18GoodixFingerPrint", @"USB\VID_27C6&PID_6F94"),
            ("1009Touchpad", @"HID\VID_347D&PID_7853"),
            ("1010GoodixForcePad_zero", @"HID\VID_0000&PID_1234")
        ]);
        AssertEqual(parsed.Length, 2, "Only valid GoodixForcePad pairs extracted and deduplicated");
        AssertEqual(parsed[0], ((ushort)0x27C6, (ushort)0x0F9A), "First parsed VID/PID");
        AssertEqual(parsed[1], ((ushort)0x35CC, (ushort)0x0104), "Second parsed VID/PID");

        var merged = TouchpadVendorLink.MergeCandidates(
            [((ushort)0x1111, (ushort)0x2222), ((ushort)0x27C6, (ushort)0x0F9A)],
            [((ushort)0x27C6, (ushort)0x0F9A), ((ushort)0x35CC, (ushort)0x0104)]);
        AssertEqual(merged.Length, 3, "MergeCandidates preserves order and deduplicates");
        AssertEqual(merged[0], ((ushort)0x1111, (ushort)0x2222), "Registry candidate stays ahead of fallback");

        // Live ZQC-P capture of 0E F0 00 response.
        byte[] zqcpReport = [0x0E, 0xF0, 0x78, 0x80, 0x15, 0x08, 0x00, 0x00, 0x00];
        var zqcpIds = TouchpadVendorLink.DecodeSupportedGestureIds(zqcpReport);
        Assert(zqcpIds.SequenceEqual([3, 4, 5, 6, 15, 16, 18, 20, 27]), "ZQC-P 0xF0 bitmap decodes expected IDs");
        Assert(!TouchpadVendorLink.IsGestureIdSupported(zqcpReport, 1), "ZQC-P gesture 1 unsupported");
        Assert(!TouchpadVendorLink.IsGestureIdSupported(zqcpReport, 2), "ZQC-P gesture 2 unsupported");
        Assert(!TouchpadVendorLink.IsGestureIdSupported(zqcpReport, 17), "ZQC-P gesture 17 unsupported");
        Assert(!TouchpadVendorLink.IsGestureIdSupported(zqcpReport, 26), "ZQC-P gesture 26 unsupported");
        Assert(TouchpadVendorLink.IsEdgeGestureSupported(zqcpReport, TouchpadEdgeGesture.Brightness), "ZQC-P brightness supported");
        Assert(TouchpadVendorLink.IsEdgeGestureSupported(zqcpReport, TouchpadEdgeGesture.Volume), "ZQC-P volume supported");
        Assert(TouchpadVendorLink.IsEdgeGestureSupported(zqcpReport, TouchpadEdgeGesture.ControlCenter), "ZQC-P control center supported");
        Assert(TouchpadVendorLink.IsEdgeGestureSupported(zqcpReport, TouchpadEdgeGesture.WindowCorners), "ZQC-P window corners supported");

        byte[] cornersOnly = [0x0E, 0xF0, 0x00, 0x80, 0x00];
        Assert(!TouchpadVendorLink.IsEdgeGestureSupported(cornersOnly, TouchpadEdgeGesture.Brightness), "Short bitmap hides brightness");
        Assert(!TouchpadVendorLink.IsEdgeGestureSupported(cornersOnly, TouchpadEdgeGesture.Volume), "Short bitmap hides volume");
        Assert(!TouchpadVendorLink.IsEdgeGestureSupported(cornersOnly, TouchpadEdgeGesture.ControlCenter), "Short bitmap hides control center");
        Assert(TouchpadVendorLink.IsEdgeGestureSupported(cornersOnly, TouchpadEdgeGesture.WindowCorners), "Bit 15 enables window corners");
        Assert(!TouchpadVendorLink.IsGestureIdSupported(cornersOnly, 24), "Out-of-bounds gesture ID rejected by maxBits");
        Assert(!TouchpadVendorLink.IsGestureIdSupported([0x0E, 0x0E, 0xFF, 0xFF, 0xFF], 3), "Wrong subcommand 0x0E rejected");
        Assert(!TouchpadVendorLink.IsGestureIdSupported([0x0E, 0xF0], 0), "Truncated 2-byte report rejected");
        Assert(!TouchpadVendorLink.IsGestureIdSupported(zqcpReport, -1), "Negative gesture ID rejected");
        Assert(!TouchpadVendorLink.TryStoreCapabilities([0x0E, 0x0E, 0xFF]), "TryStoreCapabilities rejects non-0xF0 report");
        byte[] allZeroCapabilities = [0x0E, 0xF0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00];
        Assert(!TouchpadVendorLink.IsPlausibleCapabilityReport([0x0E, 0xF0, 0x00]), "3-byte 0xF0 echo rejected as implausible");
        Assert(!TouchpadVendorLink.TryStoreCapabilities([0x0E, 0xF0, 0x00]), "3-byte 0xF0 echo is not stored");
        Assert(TouchpadVendorLink.IsGestureSupported(TouchpadEdgeGesture.Brightness), "Rejected echo keeps gestures supported");
        Assert(!TouchpadVendorLink.IsPlausibleCapabilityReport(allZeroCapabilities), "All-zero capability bitmap rejected");
        Assert(!TouchpadVendorLink.TryStoreCapabilities(allZeroCapabilities), "All-zero capability bitmap is not stored");
        Assert(TouchpadVendorLink.IsGestureSupported(TouchpadEdgeGesture.WindowCorners), "Rejected all-zero bitmap keeps gestures supported");
        Assert(TouchpadVendorLink.IsPlausibleCapabilityReport(cornersOnly), "5-byte cornersOnly bitmap remains plausible");

        // A write that is retried with a fresh enumeration must not drop the bitmap: the
        // reader asks the firmware for it once per run, so it would stay missing until the
        // device changed and every gesture would be shown as supported in the meantime.
        Assert(TouchpadVendorLink.TryStoreCapabilities(cornersOnly), "TryStoreCapabilities accepts a 0xF0 report");
        Assert(!TouchpadVendorLink.IsGestureSupported(TouchpadEdgeGesture.Brightness), "Stored bitmap hides brightness");
        TouchpadVendorLink.InvalidateDevicePath();
        Assert(!TouchpadVendorLink.IsGestureSupported(TouchpadEdgeGesture.Brightness), "Write retry keeps the gesture capabilities");
        Assert(TouchpadVendorLink.IsGestureSupported(TouchpadEdgeGesture.WindowCorners), "Write retry keeps supported gestures visible");
        TouchpadVendorLink.InvalidateCache();
        Assert(TouchpadVendorLink.IsGestureSupported(TouchpadEdgeGesture.Brightness), "HID device change drops the gesture capabilities");

        // A reply that was read before an invalidation or reader restart must not overwrite
        // the newer capability state.
        var staleGeneration = TouchpadVendorLink.CapabilityGeneration;
        TouchpadVendorLink.InvalidateCache();
        Assert(!TouchpadVendorLink.TryStoreCapabilities(cornersOnly, staleGeneration), "Reply from before a cache invalidation is rejected");
        Assert(TouchpadVendorLink.IsGestureSupported(TouchpadEdgeGesture.Brightness), "Stale reply does not gate gestures");
        var restartedGeneration = TouchpadVendorLink.CapabilityGeneration;
        TouchpadVendorLink.AdvanceCapabilityGeneration();
        Assert(!TouchpadVendorLink.TryStoreCapabilities(cornersOnly, restartedGeneration), "Reply from before a reader restart is rejected");
        var currentGeneration = TouchpadVendorLink.CapabilityGeneration;
        Assert(TouchpadVendorLink.TryStoreCapabilities(cornersOnly, currentGeneration), "Current-generation capability reply is stored");
        Assert(!TouchpadVendorLink.IsGestureSupported(TouchpadEdgeGesture.Brightness), "Current-generation bitmap gates gestures");
        TouchpadVendorLink.InvalidateCache();
        Assert(TouchpadVendorLink.IsGestureSupported(TouchpadEdgeGesture.Brightness), "Invalidation clears the current-generation bitmap");

        // The corner close follows the official CloseWindowsOrder: tabbed browsers get
        // Ctrl+W (close the tab), the two video players get SC_CLOSE, everything else
        // WM_CLOSE.
        AssertEqual(WindowCornerActions.ClassifyCloseTarget("msedge"), CornerCloseAction.CloseTab, "Edge closes the tab");
        AssertEqual(WindowCornerActions.ClassifyCloseTarget("Chrome.EXE"), CornerCloseAction.CloseTab, "Chrome closes the tab (case/extension ignored)");
        AssertEqual(WindowCornerActions.ClassifyCloseTarget(@"C:\Program Files\GooBrowser.exe"), CornerCloseAction.CloseTab, "GooBrowser closes the tab");
        AssertEqual(WindowCornerActions.ClassifyCloseTarget("QQLive"), CornerCloseAction.SystemClose, "QQLive gets SC_CLOSE");
        AssertEqual(WindowCornerActions.ClassifyCloseTarget("QyClient.exe"), CornerCloseAction.SystemClose, "QyClient gets SC_CLOSE");
        AssertEqual(WindowCornerActions.ClassifyCloseTarget("firefox"), CornerCloseAction.CloseWindow, "Other apps close the window");
        AssertEqual(WindowCornerActions.ClassifyCloseTarget("explorer"), CornerCloseAction.CloseWindow, "Explorer closes the window");
        AssertEqual(WindowCornerActions.ClassifyCloseTarget(null), CornerCloseAction.CloseWindow, "Unknown name closes the window");

        AssertEqual(TouchpadBrightnessService.ClassifyReport(0xF0, 0x78), TouchpadBrightnessService.TouchpadReportKind.Capabilities, "0xF0 report classified as Capabilities");
        AssertEqual(TouchpadBrightnessService.ClassifyReport(0x0E, 0x08), TouchpadBrightnessService.TouchpadReportKind.TelemetryStatus, "0x0E status report classified as TelemetryStatus");
        AssertEqual(TouchpadBrightnessService.ClassifyReport(0x08, 0x00), TouchpadBrightnessService.TouchpadReportKind.TopLeftCorner, "0x08 0x00 classified as TopLeftCorner");
        AssertEqual(TouchpadBrightnessService.ClassifyReport(0x09, 0x00), TouchpadBrightnessService.TouchpadReportKind.TopRightCorner, "0x09 0x00 classified as TopRightCorner");
        AssertEqual(TouchpadBrightnessService.ClassifyReport(0x0A, 0x03), TouchpadBrightnessService.TouchpadReportKind.ControlCenter, "0x0A 0x03 classified as ControlCenter");
        AssertEqual(TouchpadBrightnessService.ClassifyReport(0x03, 0x01), TouchpadBrightnessService.TouchpadReportKind.BrightnessUp, "0x03 0x01 classified as BrightnessUp");
        AssertEqual(TouchpadBrightnessService.ClassifyReport(0x03, 0x02), TouchpadBrightnessService.TouchpadReportKind.BrightnessDown, "0x03 0x02 classified as BrightnessDown");
        AssertEqual(TouchpadBrightnessService.ClassifyReport(0x04, 0x01), TouchpadBrightnessService.TouchpadReportKind.VolumeUp, "0x04 0x01 classified as VolumeUp");
        AssertEqual(TouchpadBrightnessService.ClassifyReport(0x04, 0x02), TouchpadBrightnessService.TouchpadReportKind.VolumeDown, "0x04 0x02 classified as VolumeDown");
        AssertEqual(TouchpadBrightnessService.ClassifyReport(0x04, 0x00), TouchpadBrightnessService.TouchpadReportKind.Unknown, "0x04 0x00 stays Unknown");
        AssertEqual(TouchpadBrightnessService.ClassifyReport(0x0A, 0x01), TouchpadBrightnessService.TouchpadReportKind.Unknown, "0x0A 0x01 stays Unknown");

        // Repeat suppression is tracked per report type, so an interleaved volume or
        // Control Center report cannot let a duplicate brightness report through.
        var repeatState = new Dictionary<byte, (byte Direction, long Time)>();
        Assert(!TouchpadBrightnessService.IsRepeatReport(repeatState, 0x03, 0x01, 1_000, 150), "First brightness report accepted");
        Assert(TouchpadBrightnessService.IsRepeatReport(repeatState, 0x03, 0x01, 1_100, 150), "Repeated brightness within 150 ms suppressed");
        Assert(!TouchpadBrightnessService.IsRepeatReport(repeatState, 0x04, 0x01, 1_110, 150), "Interleaved volume report accepted");
        Assert(TouchpadBrightnessService.IsRepeatReport(repeatState, 0x03, 0x01, 1_120, 150), "Brightness repeat stays suppressed after interleaved volume report");
        Assert(!TouchpadBrightnessService.IsRepeatReport(repeatState, 0x03, 0x02, 1_130, 150), "Opposite brightness direction accepted");
        Assert(!TouchpadBrightnessService.IsRepeatReport(repeatState, 0x0A, 0x03, 1_140, 150), "First Control Center report accepted");
        Assert(!TouchpadBrightnessService.IsRepeatReport(repeatState, 0x03, 0x01, 1_150, 150), "Interleaved brightness direction accepted");
        Assert(TouchpadBrightnessService.IsRepeatReport(repeatState, 0x0A, 0x03, 1_160, 150), "Control Center repeat stays suppressed after interleaved brightness");
        Assert(TouchpadBrightnessService.IsRepeatReport(repeatState, 0x03, 0x01, 1_290, 150), "Brightness repeat within window stays suppressed");
        Assert(!TouchpadBrightnessService.IsRepeatReport(repeatState, 0x03, 0x01, 1_301, 150), "Brightness after suppression window accepted");

        // Runtime handlers require both the stored switch and the capability bitmap.
        Assert(!TouchpadGesturesController.ShouldHandleGesture(false, true), "Disabled gesture is inactive even when supported");
        Assert(!TouchpadGesturesController.ShouldHandleGesture(true, false), "Unsupported gesture is inactive even when enabled");
        Assert(TouchpadGesturesController.ShouldHandleGesture(true, true), "Enabled supported gesture is active");
        Assert(!TouchpadGesturesController.ShouldHandleGesture(false, false), "Disabled unsupported gesture is inactive");

        var plainCtrlW = WindowCornerActions.BuildCtrlWInputs(false, false, false, false, false, false, false, false);
        AssertEqual(plainCtrlW.Length, 4, "Plain Ctrl+W sends 4 events");
        AssertEqual(plainCtrlW[0].Union.Ki.WVk, NativeMethods.VkControl, "Ctrl down first");
        AssertEqual(plainCtrlW[0].Union.Ki.DwFlags, 0u, "Ctrl pressed");
        AssertEqual(plainCtrlW[1].Union.Ki.WVk, NativeMethods.VkW, "W down second");
        AssertEqual(plainCtrlW[2].Union.Ki.DwFlags, NativeMethods.KeyEventFKeyUp, "W released third");
        AssertEqual(plainCtrlW[3].Union.Ki.DwFlags, NativeMethods.KeyEventFKeyUp, "Ctrl released fourth");

        var modCtrlW = WindowCornerActions.BuildCtrlWInputs(true, false, false, true, false, false, false, false);
        AssertEqual(modCtrlW.Length, 6, "Held LShift and RAlt emit 2 leading key-up events");
        AssertEqual(modCtrlW[0].Union.Ki.WVk, NativeMethods.VkLShift, "LShift released first");
        AssertEqual(modCtrlW[0].Union.Ki.DwFlags, NativeMethods.KeyEventFKeyUp, "LShift is key-up");
        AssertEqual(modCtrlW[1].Union.Ki.WVk, NativeMethods.VkRMenu, "RAlt released second");
        AssertEqual(modCtrlW[1].Union.Ki.DwFlags, NativeMethods.KeyEventFKeyUp, "RAlt is key-up");
        AssertEqual(modCtrlW[2].Union.Ki.WVk, NativeMethods.VkControl, "Ctrl down follows modifier releases");
        AssertEqual(modCtrlW[5].Union.Ki.WVk, NativeMethods.VkControl, "No trailing modifier re-press after Ctrl up");

        var heldCtrlW = WindowCornerActions.BuildCtrlWInputs(false, false, false, false, true, false, false, false);
        AssertEqual(heldCtrlW.Length, 2, "Held left Ctrl injects only W down/up");
        AssertEqual(heldCtrlW[0].Union.Ki.WVk, NativeMethods.VkW, "W down first when Ctrl held");
        AssertEqual(heldCtrlW[0].Union.Ki.DwFlags, 0u, "W pressed when Ctrl held");
        AssertEqual(heldCtrlW[1].Union.Ki.WVk, NativeMethods.VkW, "W up second when Ctrl held");
        AssertEqual(heldCtrlW[1].Union.Ki.DwFlags, NativeMethods.KeyEventFKeyUp, "W released when Ctrl held");
        var heldRightCtrlW = WindowCornerActions.BuildCtrlWInputs(false, false, false, false, false, true, false, false);
        AssertEqual(heldRightCtrlW.Length, 2, "Held right Ctrl also omits Ctrl injection");
        var heldCtrlShiftW = WindowCornerActions.BuildCtrlWInputs(true, false, false, false, true, false, false, false);
        AssertEqual(heldCtrlShiftW.Length, 3, "Held Ctrl still releases held Shift before W down/up");
        AssertEqual(heldCtrlShiftW[0].Union.Ki.WVk, NativeMethods.VkLShift, "Shift released first when Ctrl held");
        AssertEqual(heldCtrlShiftW[1].Union.Ki.WVk, NativeMethods.VkW, "W down after Shift release");
        AssertEqual(heldCtrlShiftW[2].Union.Ki.DwFlags, NativeMethods.KeyEventFKeyUp, "W released after Shift release");
        var heldWinW = WindowCornerActions.BuildCtrlWInputs(false, false, false, false, false, false, true, false);
        AssertEqual(heldWinW.Length, 0, "Held left Win skips Ctrl+W");
        var heldWinRightW = WindowCornerActions.BuildCtrlWInputs(true, false, false, false, true, false, false, true);
        AssertEqual(heldWinRightW.Length, 0, "Held right Win skips Ctrl+W even with other modifiers");

        // Storing a bitmap raises the change event the control panel listens to; a rejected
        // report must not.
        var capabilityNotifications = 0;
        Action capabilityHandler = () => capabilityNotifications++;
        TouchpadVendorLink.CapabilitiesChanged += capabilityHandler;
        try
        {
            Assert(!TouchpadVendorLink.TryStoreCapabilities([0x0E, 0x0E, 0xFF]), "Non-0xF0 report still rejected");
            AssertEqual(capabilityNotifications, 0, "Rejected report does not raise CapabilitiesChanged");
            Assert(TouchpadVendorLink.TryStoreCapabilities(zqcpReport), "0xF0 report stored");
            AssertEqual(capabilityNotifications, 1, "Stored bitmap raises CapabilitiesChanged");
            TouchpadVendorLink.InvalidateCache();
            AssertEqual(capabilityNotifications, 2, "Clearing a stored bitmap raises CapabilitiesChanged");
            Assert(TouchpadVendorLink.IsGestureSupported(TouchpadEdgeGesture.Brightness), "InvalidateCache drops the stored bitmap");
            TouchpadVendorLink.InvalidateCache();
            AssertEqual(capabilityNotifications, 2, "InvalidateCache without a stored bitmap does not raise CapabilitiesChanged");
        }
        finally
        {
            TouchpadVendorLink.CapabilitiesChanged -= capabilityHandler;
            TouchpadVendorLink.InvalidateCache();
        }
    }

    private static void VerifyForteMediaMicrophoneBackend()
    {
        AssertEqual(LocalRpcClient.RpcOptCallTimeout, 12u, "RPC_C_OPT_CALL_TIMEOUT must equal 12");

        // Truth table across all 8 (beamforming, noiseReduction, bypass) combinations.
        Assert(MicrophoneSceneController.ShouldAllowBackgroundProbeRetry(1_000, 16_000, 0),
            "Stalled background probe allows retry after threshold");
        Assert(!MicrophoneSceneController.ShouldAllowBackgroundProbeRetry(1_000, 15_999, 0),
            "Background probe does not retry before threshold");
        Assert(!MicrophoneSceneController.ShouldAllowBackgroundProbeRetry(0, 20_000, 0),
            "Zero start tick does not trigger retry");
        Assert(!MicrophoneSceneController.ShouldAllowBackgroundProbeRetry(1_000, 50_000, MicrophoneSceneController.MaxStuckBackgroundProbes),
            "Background probe stops retrying after max stuck cap");
        AssertEqual(ForteMediaRpc.DecodeScene(false, false, true), MicrophoneScene.Ambient, "bypass -> Ambient");
        AssertEqual(ForteMediaRpc.DecodeScene(true, false, true), MicrophoneScene.Ambient, "bypass wins over bf");
        AssertEqual(ForteMediaRpc.DecodeScene(false, true, true), MicrophoneScene.Ambient, "bypass wins over nr");
        AssertEqual(ForteMediaRpc.DecodeScene(true, true, true), MicrophoneScene.Ambient, "bypass wins over bf+nr");
        AssertEqual(ForteMediaRpc.DecodeScene(true, true, false), MicrophoneScene.Single, "bf+nr -> Single");
        AssertEqual(ForteMediaRpc.DecodeScene(false, true, false), MicrophoneScene.Group, "!bf+nr -> Group");
        Assert(ForteMediaRpc.DecodeScene(true, false, false) is null, "bf without nr -> null");
        Assert(ForteMediaRpc.DecodeScene(false, false, false) is null, "all off -> null");

        // Ordered write sequences.
        var singleCalls = ForteMediaRpc.EncodeSetCalls(MicrophoneScene.Single);
        AssertEqual(singleCalls.Count, 3, "Single writes 3 flags");
        AssertEqual(singleCalls[0], (ForteMediaRpc.FuncByPass, 0u), "Single clears bypass first");
        AssertEqual(singleCalls[1], (ForteMediaRpc.FuncBeamforming, 1u), "Single enables beamforming");
        AssertEqual(singleCalls[2], (ForteMediaRpc.FuncNoiseReduction, 1u), "Single enables NR");

        var groupCalls = ForteMediaRpc.EncodeSetCalls(MicrophoneScene.Group);
        AssertEqual(groupCalls.Count, 3, "Group writes 3 flags");
        AssertEqual(groupCalls[1], (ForteMediaRpc.FuncBeamforming, 0u), "Group disables beamforming");

        var ambientCalls = ForteMediaRpc.EncodeSetCalls(MicrophoneScene.Ambient);
        AssertEqual(ambientCalls.Count, 1, "Ambient writes bypass only");
        AssertEqual(ambientCalls[0], (ForteMediaRpc.FuncByPass, 1u), "Ambient enables bypass");

        // Context handle validation.
        Assert(!ForteMediaRpc.IsValidContextHandle(new byte[19]), "Short context handle rejected");
        Assert(!ForteMediaRpc.IsValidContextHandle(new byte[20]), "All-zero context handle rejected");
        var ctx = Enumerable.Range(1, 20).Select(i => (byte)i).ToArray();
        Assert(ForteMediaRpc.IsValidContextHandle(ctx), "Non-zero 20-byte context handle accepted");

        // NDR 2.0 alignment for both odd-length and even-length device GUID strings.
        var oddGuid = "{123}"; // length=5 -> actualCount=6 -> 12+12=24 (already 4-byte aligned)
        var evenGuid = "{1234}"; // length=6 -> actualCount=7 -> 12+14=26 -> padded to 28
        var setOdd = ForteMediaRpc.EncodeSetStatusRequest(ctx, oddGuid, 6, 1);
        AssertEqual(setOdd.Length, 20 + 24 + 8, "Odd-length Proc 5 size");
        AssertEqual(System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(setOdd.AsSpan(20, 4)), 6u, "Standard MaxCount == actualCount");
        AssertEqual(System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(setOdd.AsSpan(setOdd.Length - 8, 4)), 6u, "Proc 5 funcId");
        AssertEqual(System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(setOdd.AsSpan(setOdd.Length - 4, 4)), 1u, "Proc 5 enable");

        var getEven = ForteMediaRpc.EncodeGetStatusRequest(ctx, evenGuid, 1);
        AssertEqual(getEven.Length, 20 + 28 + 4, "Even-length Proc 6 padded to 4-byte boundary");
        AssertEqual(System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(getEven.AsSpan(20, 4)), 7u, "Even MaxCount == actualCount");
        AssertEqual(System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(getEven.AsSpan(getEven.Length - 4, 4)), 1u, "Proc 6 funcId");

        // Response decoding and truncation guards.
        Assert(!ForteMediaRpc.TryDecodeSetStatusResponse(new byte[3], out _), "Short Proc 5 response rejected");
        Assert(ForteMediaRpc.TryDecodeSetStatusResponse(new byte[] { 1, 0, 0, 0 }, out var setRet) && setRet == 1, "Proc 5 response decoded");
        Assert(!ForteMediaRpc.TryDecodeGetStatusResponse(new byte[7], out _, out _), "Short Proc 6 response rejected");
        Assert(ForteMediaRpc.TryDecodeGetStatusResponse(new byte[] { 1, 0, 0, 0, 1, 0, 0, 0 }, out var flag, out var getRet)
            && flag && getRet == 1, "Proc 6 response decoded");

        // Built-in capture endpoint filtering prevents USB/Bluetooth/3.5mm headset hijacking.
        Assert(ForteMediaRpc.IsBuiltInCaptureEndpoint(false, 4, "INTELAUDIO"), "Built-in Intel audio mic allowed");
        Assert(ForteMediaRpc.IsBuiltInCaptureEndpoint(false, null, "HDAUDIO"), "Built-in HDAudio mic allowed");
        Assert(ForteMediaRpc.IsBuiltInCaptureEndpoint(false, 4, null), "Unknown enumerator non-headset allowed");
        Assert(!ForteMediaRpc.IsBuiltInCaptureEndpoint(true, 4, "HDAUDIO"), "3.5mm headset mic excluded");
        Assert(!ForteMediaRpc.IsBuiltInCaptureEndpoint(false, 5, "INTELAUDIO"), "Headset form factor excluded");
        Assert(!ForteMediaRpc.IsBuiltInCaptureEndpoint(false, 4, "USB"), "USB mic excluded");
        Assert(!ForteMediaRpc.IsBuiltInCaptureEndpoint(false, 4, "BTHENUM"), "Bluetooth mic excluded");
        Assert(!ForteMediaRpc.IsBuiltInCaptureEndpoint(false, 4, "BTHHFENUM"), "Bluetooth HFP mic excluded");
    }

    private static void VerifySpeakerEffectBackends()
    {
        AssertEqual(SpeakerEffectController.ResolveBackendKind(true, true, true), SpeakerBackendKind.Nahimic, "Nahimic priority 1");
        AssertEqual(SpeakerEffectController.ResolveBackendKind(false, true, true), SpeakerBackendKind.HonorHisten, "Histen priority 2");
        AssertEqual(SpeakerEffectController.ResolveBackendKind(false, false, true), SpeakerBackendKind.Awinic, "Awinic priority 3");
        AssertEqual(SpeakerEffectController.ResolveBackendKind(false, false, false), SpeakerBackendKind.None, "None when all absent");

        AssertEqual(SpeakerEffectController.HistenValueFor(AudioProfile.Music), 1, "Music -> 1");
        AssertEqual(SpeakerEffectController.HistenValueFor(AudioProfile.Game), 2, "Game -> 2");
        AssertEqual(SpeakerEffectController.HistenValueFor(AudioProfile.Movie), 3, "Movie -> 3");
        AssertEqual(SpeakerEffectController.HistenValueFor(AudioProfile.Call), 4, "Call -> 4");
        AssertEqual(SpeakerEffectController.HistenValueFor(AudioProfile.Smart), 5, "Smart/Standard -> 5");

        foreach (var profile in SpeakerEffectController.Profiles)
            AssertEqual(SpeakerEffectController.ProfileFromHistenValue(SpeakerEffectController.HistenValueFor(profile)), profile, $"Histen round-trip {profile}");
        Assert(SpeakerEffectController.ProfileFromHistenValue(8) is null, "OS Turbo mode 8 is not a preset");
        Assert(SpeakerEffectController.ProfileFromHistenValue(11) is null, "Spatial audio 11 is not a preset");
        AssertEqual(SpeakerEffectController.ClassifyHistenSpeakerMode(1), HistenModeKind.Preset, "Histen 1 is preset");
        AssertEqual(SpeakerEffectController.ClassifyHistenSpeakerMode(5), HistenModeKind.Preset, "Histen 5 is preset");
        AssertEqual(SpeakerEffectController.ClassifyHistenSpeakerMode(8), HistenModeKind.Stereo, "Histen 8 is dual-mode stereo");
        AssertEqual(SpeakerEffectController.ClassifyHistenSpeakerMode(11), HistenModeKind.Spatial, "Histen 11 is spatial audio");
        AssertEqual(SpeakerEffectController.ClassifyHistenSpeakerMode(19), HistenModeKind.Unknown, "Histen 19 is unknown");
        Assert(SpeakerEffectController.IsValidHistenHeadphoneMode(0) && SpeakerEffectController.IsValidHistenHeadphoneMode(14), "HonorHpAPO valid bounds");
        Assert(!SpeakerEffectController.IsValidHistenHeadphoneMode(-1) && !SpeakerEffectController.IsValidHistenHeadphoneMode(15), "HonorHpAPO out-of-range rejected");
        AssertEqual(SpeakerEffectController.RemapHistenHeadphoneMode(10), 1, "HonorHpAPO 10 -> 1");
        AssertEqual(SpeakerEffectController.RemapHistenHeadphoneMode(11), 2, "HonorHpAPO 11 -> 2");
        AssertEqual(SpeakerEffectController.RemapHistenHeadphoneMode(12), 3, "HonorHpAPO 12 -> 3");
        AssertEqual(SpeakerEffectController.RemapHistenHeadphoneMode(13), 4, "HonorHpAPO 13 -> 4");
        AssertEqual(SpeakerEffectController.RemapHistenHeadphoneMode(5), 5, "HonorHpAPO 5 passes through");
        AssertEqual(SpeakerEffectController.RemapHistenHeadphoneMode(15), -1, "HonorHpAPO 15 returns -1");
        Assert(SpeakerEffectController.IsHistenHeadphoneSpatial(5), "HonorHpAPO 5 is spatial");
        Assert(!SpeakerEffectController.IsHistenHeadphoneSpatial(4), "HonorHpAPO 4 is not spatial");

        AssertEqual(SpeakerEffectController.ResolveBackendKind(false, false, false, true), SpeakerBackendKind.DtsXUltra, "DTS priority 4");
        AssertEqual(SpeakerEffectController.ResolveBackendKind(false, false, true, true), SpeakerBackendKind.Awinic, "Awinic beats DTS");
        AssertEqual(DtsAudioRpc.ModeFor(AudioProfile.Music), (ushort)0, "DTS Music -> 0");
        AssertEqual(DtsAudioRpc.ModeFor(AudioProfile.Movie), (ushort)1, "DTS Movie -> 1");
        AssertEqual(DtsAudioRpc.ModeFor(AudioProfile.Call), (ushort)2, "DTS Call -> 2");
        AssertEqual(DtsAudioRpc.ModeFor(AudioProfile.Game), (ushort)5, "DTS Game -> 5");
        AssertEqual(DtsAudioRpc.ModeFor(AudioProfile.Smart), (ushort)8, "DTS Smart/Auto -> 8");
        AssertEqual(DtsAudioRpc.ProfileFromMode(3), AudioProfile.Game, "DTS Game1 -> Game");
        AssertEqual(DtsAudioRpc.ProfileFromMode(4), AudioProfile.Game, "DTS Game2 -> Game");
        AssertEqual(DtsAudioRpc.ProfileFromMode(5), AudioProfile.Game, "DTS Game3 -> Game");
        Assert(DtsAudioRpc.ProfileFromMode(7) is null, "DTS Off -> null");
        Assert(DtsAudioRpc.ProfileFromMode(9) is null, "DTS Unlicensed -> null");
        var dtsCtx = Enumerable.Range(1, 20).Select(i => (byte)i).ToArray();
        var dtsReq = DtsAudioRpc.EncodeSetModeRequest(dtsCtx, 5);
        AssertEqual(dtsReq.Length, 22, "DTS SetOperatingMode request length");
        AssertEqual(dtsReq[20], (byte)5, "DTS mode low byte");
        AssertEqual(dtsReq[21], (byte)0, "DTS mode high byte");
        Assert(DtsAudioRpc.TryDecodeSetModeResponse([1], out var dtsSetOk) && dtsSetOk, "DTS set success decoded");
        Assert(DtsAudioRpc.TryDecodeSetModeResponse([0], out dtsSetOk) && !dtsSetOk, "DTS set failure decoded");
        Assert(!DtsAudioRpc.TryDecodeSetModeResponse([], out _), "DTS empty set response rejected");
        Assert(DtsAudioRpc.TryDecodeGetModeResponse([0x05, 0x00, 0x01], out var dtsMode, out var dtsGetOk)
            && dtsMode == 5 && dtsGetOk, "DTS get response decoded");
        Assert(!DtsAudioRpc.TryDecodeGetModeResponse([0x05, 0x00], out _, out _), "DTS short get response rejected");
        Assert(DtsAudioRpc.IsValidContextHandle(dtsCtx), "Non-zero DTS context handle accepted");
        Assert(!DtsAudioRpc.IsValidContextHandle(new byte[20]), "Zero DTS context handle rejected");
        Assert(!DtsAudioRpc.ShouldRetryProbeAfterFailure(serviceAbsent: true, 0, 100_000), "Absent DTS service never retries");
        Assert(DtsAudioRpc.ShouldRetryProbeAfterFailure(serviceAbsent: false, 0, 1_000), "Unprobed DTS service retries");
        Assert(!DtsAudioRpc.ShouldRetryProbeAfterFailure(serviceAbsent: false, 1_000, 30_000), "Transient DTS failure respects cooldown");
        Assert(!DtsAudioRpc.ShouldRetryProbeAfterFailure(serviceAbsent: false, 1_000, 60_000), "DTS transient cooldown still blocks at 59 seconds");
        Assert(DtsAudioRpc.ShouldRetryProbeAfterFailure(serviceAbsent: false, 1_000, 61_000), "Transient DTS failure retries after cooldown");
        Assert(!DtsAudioRpc.ShouldAllowBackgroundProbeRetry(1_000, 5_000, 0), "Active DTS probe does not retry early");
        Assert(DtsAudioRpc.ShouldAllowBackgroundProbeRetry(1_000, 20_000, 0), "Stalled DTS probe allows bounded retry");
        Assert(!DtsAudioRpc.ShouldAllowBackgroundProbeRetry(1_000, 20_000, DtsAudioRpc.MaxStuckBackgroundProbes), "Stalled DTS probe stops at retry cap");

        // Operating mode boundary: PC Manager accepts 0..8 and treats 9+ as not ready.
        Assert(DtsAudioRpc.IsSupportedMode(0) && DtsAudioRpc.IsSupportedMode(8), "DTS modes 0 and 8 are supported");
        Assert(!DtsAudioRpc.IsSupportedMode(9) && !DtsAudioRpc.IsSupportedMode(10), "DTS modes above 8 are not ready");
        Assert(!DtsAudioRpc.IsSupportedMode(-1), "Negative DTS mode is rejected");

        // Probe generations: stale background results are ignored, while direct observations win.
        Assert(DtsAudioRpc.IsActiveProbeResult(3, 3), "Matching probe generation is accepted");
        Assert(!DtsAudioRpc.IsActiveProbeResult(2, 3), "Older probe generation is ignored");
        Assert(DtsAudioRpc.ShouldStoreCachedProfile(4, 4), "Profile generation match allows cached read");
        Assert(!DtsAudioRpc.ShouldStoreCachedProfile(3, 4), "Stale profile generation is rejected");
        Assert(DtsAudioRpc.ShouldFallbackToCachedProfile(LocalRpcClient.RpcAccessDenied),
            "Access-denied DTS read falls back to cached profile");
        Assert(!DtsAudioRpc.ShouldFallbackToCachedProfile(LocalRpcClient.RpcSuccess),
            "Other DTS read failures do not use cached profile");

        // Availability transitions.
        var initialProbe = DtsAvailabilityState.Initial;
        Assert(!initialProbe.Available && !initialProbe.ServiceAbsent, "Initial DTS availability is unknown");
        var readyProbe = DtsAudioRpc.ApplyProbeOutcome(initialProbe, DtsProbeOutcome.Ready, "ready", AudioProfile.Game, 1_000);
        Assert(readyProbe.Available && readyProbe.Ready && !readyProbe.NeedsElevation
            && readyProbe.Profile == AudioProfile.Game && readyProbe.LastFalseProbeTick == 0,
            "Ready probe becomes available with profile");
        var needsElevationProbe = DtsAudioRpc.ApplyProbeOutcome(readyProbe, DtsProbeOutcome.NeedsElevation, "access denied", null, 2_000);
        Assert(needsElevationProbe.Available && needsElevationProbe.NeedsElevation && !needsElevationProbe.Ready
            && needsElevationProbe.Profile == AudioProfile.Game,
            "Access denied probe becomes available needing elevation");
        var stoppedProbe = DtsAudioRpc.ApplyProbeOutcome(readyProbe, DtsProbeOutcome.ServiceStopped, "service=Stopped", null, 2_000);
        Assert(!stoppedProbe.Available && !stoppedProbe.ServiceAbsent && stoppedProbe.Profile is null
            && stoppedProbe.LastFalseProbeTick == 2_000,
            "Stopped service clears availability and profile");
        var transientAfterReady = DtsAudioRpc.ApplyProbeOutcome(readyProbe, DtsProbeOutcome.TransientFailure, "connect failed", null, 2_000);
        Assert(transientAfterReady.Available && transientAfterReady.Ready
            && transientAfterReady.Profile == AudioProfile.Game && transientAfterReady.LastFalseProbeTick == 0,
            "Transient failure preserves a confirmed ready backend");
        var transientAfterStopped = DtsAudioRpc.ApplyProbeOutcome(stoppedProbe, DtsProbeOutcome.TransientFailure, "connect failed", null, 3_000);
        Assert(!transientAfterStopped.Available && transientAfterStopped.Profile is null
            && transientAfterStopped.LastFalseProbeTick == 3_000,
            "Transient failure after loss stays unavailable with cooldown");
        var notReadyProbe = DtsAudioRpc.ApplyProbeOutcome(readyProbe, DtsProbeOutcome.NotReady, "not ready (raw=9)", null, 2_000);
        Assert(!notReadyProbe.Available && notReadyProbe.Profile is null && notReadyProbe.LastFalseProbeTick == 2_000,
            "Mode above 8 clears availability and profile");
        var absentProbe = DtsAudioRpc.ApplyProbeOutcome(readyProbe, DtsProbeOutcome.ServiceAbsent, "service=absent", null, 2_000);
        Assert(!absentProbe.Available && absentProbe.ServiceAbsent && absentProbe.Profile is null && absentProbe.LastFalseProbeTick == 0,
            "Absent service becomes permanently unavailable");
        var absentTransient = DtsAudioRpc.ApplyProbeOutcome(absentProbe, DtsProbeOutcome.TransientFailure, "query error", null, 3_000);
        Assert(absentTransient.ServiceAbsent && !absentTransient.Available, "Transient failure keeps absent permanent");

        // Registry backend short-circuits the lazy DTS probe.
        var dtsProbeCalls = 0;
        AssertEqual(
            SpeakerEffectController.ResolveBackendKind(false, false, false, () => { dtsProbeCalls++; return true; }),
            SpeakerBackendKind.DtsXUltra,
            "DTS backend evaluated only when no registry backend exists");
        AssertEqual(dtsProbeCalls, 1, "DTS probe invoked for registry-less machine");
        dtsProbeCalls = 0;
        AssertEqual(
            SpeakerEffectController.ResolveBackendKind(true, false, false, () => { dtsProbeCalls++; return true; }),
            SpeakerBackendKind.Nahimic,
            "Registry backend takes precedence over DTS");
        AssertEqual(dtsProbeCalls, 0, "DTS probe skipped when registry backend exists");

        // Confirmed privileged write updates the cached DTS profile even if user-mode Read fails.
        DtsAudioRpc.RecordConfirmedProfile(AudioProfile.Movie);
        AssertEqual(DtsAudioRpc.CachedProfile, AudioProfile.Movie, "Confirmed DTS write updates cached profile");

        // DTS direct writes are single-flight so a timed-out native call cannot pile up threads.
        Assert(AudioController.TryBeginDtsWrite(), "First DTS write acquires the single-flight guard");
        Assert(!AudioController.TryBeginDtsWrite(), "Second overlapping DTS write is rejected");
        AudioController.EndDtsWrite();
        Assert(AudioController.TryBeginDtsWrite(), "DTS write guard can be re-acquired after completion");
        AudioController.EndDtsWrite();

        Assert(SpeakerEffectController.IsValidHistenMode(0) && SpeakerEffectController.IsValidHistenMode(18), "Histen bounds 0..18");
        Assert(!SpeakerEffectController.IsValidHistenMode(-1) && !SpeakerEffectController.IsValidHistenMode(19), "Histen out-of-range rejected");
        Assert(SpeakerEffectController.IsValidAwinicMode(0) && SpeakerEffectController.IsValidAwinicMode(15), "Awinic bounds 0..15");
        Assert(!SpeakerEffectController.IsValidAwinicMode(-1) && !SpeakerEffectController.IsValidAwinicMode(16), "Awinic out-of-range rejected");

        // NahimicAudio.WriteCore prefers NSControl COM and falls back only on failure or readback mismatch.
        var fallbackCalls = 0;
        Guid seenGuid = Guid.Empty;
        NahimicAudio.WriteCore(
            AudioProfile.Movie,
            guid => { seenGuid = guid; return true; },
            _ => fallbackCalls++,
            () => NahimicAudio.ProfileId(AudioProfile.Movie).ToLowerInvariant(),
            _ => { });
        AssertEqual(seenGuid, Guid.Parse(NahimicAudio.ProfileId(AudioProfile.Movie)), "COM path receives target profile GUID");
        AssertEqual(fallbackCalls, 0, "Matching COM readback skips registry fallback");

        fallbackCalls = 0;
        NahimicAudio.WriteCore(
            AudioProfile.Call,
            _ => false,
            _ => fallbackCalls++,
            () => NahimicAudio.ProfileId(AudioProfile.Smart),
            _ => { });
        AssertEqual(fallbackCalls, 1, "COM failure falls back to registry write");

        fallbackCalls = 0;
        NahimicAudio.WriteCore(
            AudioProfile.Game,
            _ => true,
            _ => fallbackCalls++,
            () => NahimicAudio.ProfileId(AudioProfile.Smart),
            _ => { });
        AssertEqual(fallbackCalls, 1, "COM readback mismatch falls back to registry write");

        var comCalls = 0;
        fallbackCalls = 0;
        var invalidThrew = false;
        try
        {
            NahimicAudio.WriteCore(
                (AudioProfile)99,
                _ => { comCalls++; return true; },
                _ => fallbackCalls++,
                () => null,
                _ => { });
        }
        catch (ArgumentOutOfRangeException)
        {
            invalidThrew = true;
        }
        Assert(invalidThrew && comCalls == 0 && fallbackCalls == 0, "Undefined AudioProfile rejected before COM or fallback");
    }

    private static void VerifyBiosColorCalibration()
    {
        // Request encoding matches OemWMIfunEx 4128-byte layout.
        var req0 = BiosColorCalibration.BuildReadBlockRequest(0);
        AssertEqual(req0.Length, BiosColorCalibration.BufferSize, "Request buffer is 4128 bytes");
        AssertEqual(req0[0], (byte)0x06, "Cmd byte 0");
        AssertEqual(req0[1], (byte)0x23, "Cmd byte 1");
        AssertEqual(req0[2], (byte)0xAA, "Cmd byte 2");
        AssertEqual(req0[3], (byte)0xBB, "Cmd byte 3");
        AssertEqual(req0[4], (byte)0, "Block index 0");

        var req97 = BiosColorCalibration.BuildReadBlockRequest(97);
        AssertEqual(req97[4], (byte)97, "Block index 97");

        var req127 = BiosColorCalibration.BuildReadBlockRequest(127);
        AssertEqual(req127[4], (byte)127, "Block index 127 allowed");

        var threw = false;
        try { _ = BiosColorCalibration.BuildReadBlockRequest(128); }
        catch (ArgumentOutOfRangeException) { threw = true; }
        Assert(threw, "Out-of-range block index rejected");

        // Block 0 header parsing (matches live ZQC-P capture: 00 CC DD 61 03 D5).
        Assert(BiosColorCalibration.TryParseBlock0Header(new byte[] { 0x00, 0xCC, 0xDD, 0x61, 0x03, 0xD5 }, out var blocks, out var lastBytes)
            && blocks == 97 && lastBytes == 981, "ZQC-P block 0 header parsed");
        Assert(BiosColorCalibration.TryParseBlock0Header(new byte[] { 0x00, 0xCC, 0xDD, 0x7F, 0x03, 0xD5 }, out blocks, out lastBytes)
            && blocks == 127 && lastBytes == 981, "dataBlocks == 127 (0x7F) accepted");
        Assert(BiosColorCalibration.TryParseBlock0Header(new byte[] { 0x00, 0xCC, 0xDD, 0x01, 0x00, 0x00 }, out blocks, out lastBytes)
            && blocks == 1 && lastBytes == 0, "Zero lastBlockBytes accepted as full block");
        Assert(!BiosColorCalibration.TryParseBlock0Header(new byte[] { 0x00, 0xCC, 0xDD, 0x01, 0x00 }, out _, out _), "Short header rejected");
        Assert(!BiosColorCalibration.TryParseBlock0Header(new byte[] { 0x01, 0xCC, 0xDD, 0x61, 0x03, 0xD5 }, out _, out _), "Non-zero status rejected");
        Assert(!BiosColorCalibration.TryParseBlock0Header(new byte[] { 0x00, 0xAA, 0xDD, 0x61, 0x03, 0xD5 }, out _, out _), "Bad magic rejected");
        Assert(!BiosColorCalibration.TryParseBlock0Header(new byte[] { 0x00, 0xCC, 0xDD, 0x00, 0x03, 0xD5 }, out _, out _), "Zero dataBlocks rejected");
        Assert(!BiosColorCalibration.TryParseBlock0Header(new byte[] { 0x00, 0xCC, 0xDD, 0x80, 0x03, 0xD5 }, out _, out _), "dataBlocks > 127 rejected");
        Assert(!BiosColorCalibration.TryParseBlock0Header(new byte[] { 0x00, 0xCC, 0xDD, 0x02, 0x10, 0x01 }, out _, out _), "lastBlockBytes > 4096 rejected");

        AssertEqual(BiosColorCalibration.PayloadLengthForBlock(1, 97, 981), 4096, "Non-last block is full 4096B");
        AssertEqual(BiosColorCalibration.PayloadLengthForBlock(97, 97, 981), 981, "Last block uses BE16 length");
        AssertEqual(BiosColorCalibration.PayloadLengthForBlock(97, 97, 0), 4096, "Last block 0 means full 4096B");

        // Entry basename sanitization blocks traversal and rooted paths.
        AssertEqual(BiosColorCalibration.EntryBaseName(@"xml\icc.zip"), "icc.zip", "Backslash basename");
        AssertEqual(BiosColorCalibration.EntryBaseName("xml/sub/HonorNative.icc"), "HonorNative.icc", "Slash basename");
        Assert(BiosColorCalibration.EntryBaseName(@"..\icc.zip") is null, "Parent traversal rejected");
        Assert(BiosColorCalibration.EntryBaseName("xml/../icc.zip") is null, "Embedded traversal rejected");
        Assert(BiosColorCalibration.EntryBaseName(@"C:\icc.zip") is null, "Drive path rejected");
        Assert(BiosColorCalibration.EntryBaseName("/icc.zip") is null, "Rooted path rejected");

        // Build synthetic valid ICC with acsp signature + rXYZ/gXYZ/bXYZ tags.
        static byte[] BuildSyntheticIcc(bool withAcsp, bool withPrimaries)
        {
            var tagCount = withPrimaries ? 3 : 0;
            var dataOffset = 132 + tagCount * 12;
            var buf = new byte[Math.Max(132, dataOffset + tagCount * 20)];
            if (withAcsp)
            {
                buf[36] = (byte)'a'; buf[37] = (byte)'c'; buf[38] = (byte)'s'; buf[39] = (byte)'p';
            }
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(128, 4), (uint)tagCount);
            if (withPrimaries)
            {
                var sigs = new[] { "rXYZ", "gXYZ", "bXYZ" };
                var vals = new[] { (0.436, 0.222, 0.014), (0.385, 0.717, 0.097), (0.143, 0.061, 0.714) };
                for (var i = 0; i < 3; i++)
                {
                    var entry = 132 + i * 12;
                    var offset = dataOffset + i * 20;
                    System.Text.Encoding.ASCII.GetBytes(sigs[i], buf.AsSpan(entry, 4));
                    System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(entry + 4, 4), (uint)offset);
                    System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(entry + 8, 4), 20u);
                    System.Text.Encoding.ASCII.GetBytes("XYZ ", buf.AsSpan(offset, 4));
                    System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(buf.AsSpan(offset + 8, 4), (int)Math.Round(vals[i].Item1 * 65536.0));
                    System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(buf.AsSpan(offset + 12, 4), (int)Math.Round(vals[i].Item2 * 65536.0));
                    System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(buf.AsSpan(offset + 16, 4), (int)Math.Round(vals[i].Item3 * 65536.0));
                }
            }
            return buf;
        }

        static byte[] BuildNestedZip(string innerEntryName, byte[] innerPayload, string? outerEntryName = @"xml\icc.zip")
        {
            using var innerMs = new System.IO.MemoryStream();
            using (var innerZip = new System.IO.Compression.ZipArchive(innerMs, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
            {
                var entry = innerZip.CreateEntry(innerEntryName);
                using var s = entry.Open();
                s.Write(innerPayload, 0, innerPayload.Length);
            }
            var innerBytes = innerMs.ToArray();

            using var outerMs = new System.IO.MemoryStream();
            using (var outerZip = new System.IO.Compression.ZipArchive(outerMs, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
            {
                if (outerEntryName is not null)
                {
                    var entry = outerZip.CreateEntry(outerEntryName);
                    using var s = entry.Open();
                    s.Write(innerBytes, 0, innerBytes.Length);
                }
            }
            return outerMs.ToArray();
        }

        var validIcc = BuildSyntheticIcc(true, true);
        Assert(BiosColorCalibration.HasAcspSignature(validIcc), "Valid acsp signature");
        Assert(DisplayColorProfile.ReadPrimaries(validIcc) is not null, "Synthetic ICC primaries parsed");

        var validOuter = BuildNestedZip("HonorNative.icc", validIcc);
        Assert(BiosColorCalibration.TryExtractNativeIcc(validOuter, out var extracted, out var err) && err is null,
            $"Valid nested zip extracted: {err}");
        Assert(extracted.SequenceEqual(validIcc), "Extracted ICC matches input byte-for-byte");

        var traversalOuter = BuildNestedZip(@"..\HonorNative.icc", validIcc);
        Assert(!BiosColorCalibration.TryExtractNativeIcc(traversalOuter, out _, out _), "Traversal ICC entry rejected");

        var missingAcsp = BuildNestedZip("HonorNative.icc", BuildSyntheticIcc(false, true));
        Assert(!BiosColorCalibration.TryExtractNativeIcc(missingAcsp, out _, out _), "ICC missing acsp rejected");

        var missingPrimaries = BuildNestedZip("HonorNative.icc", BuildSyntheticIcc(true, false));
        Assert(!BiosColorCalibration.TryExtractNativeIcc(missingPrimaries, out _, out _), "ICC missing primaries rejected");

        var missingInnerZip = BuildNestedZip("HonorNative.icc", validIcc, outerEntryName: "other.zip");
        Assert(!BiosColorCalibration.TryExtractNativeIcc(missingInnerZip, out _, out _), "Missing icc.zip rejected");

        var oversizedIcc = new byte[512 * 1024 + 16];
        oversizedIcc[36] = (byte)'a'; oversizedIcc[37] = (byte)'c'; oversizedIcc[38] = (byte)'s'; oversizedIcc[39] = (byte)'p';
        var oversizedOuter = BuildNestedZip("HonorNative.icc", oversizedIcc);
        Assert(!BiosColorCalibration.TryExtractNativeIcc(oversizedOuter, out _, out _), "Oversized ICC rejected");

        Assert(!BiosColorCalibration.TryExtractNativeIcc(new byte[] { 1, 2, 3, 4 }, out _, out _), "Corrupt zip rejected");
        Assert(!BiosColorCalibration.TryExtractNativeIcc(Array.Empty<byte>(), out _, out _), "Empty zip rejected");

        // Atomic install, rollback on read/checksum failure, and backup retention when restore fails.
        var ioDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "HonorBiosIccTest_" + Guid.NewGuid().ToString("N"));
        try
        {
            System.IO.Directory.CreateDirectory(ioDir);
            var target = System.IO.Path.Combine(ioDir, BiosColorCalibration.NativeIccName);
            var original = new byte[] { 1, 2, 3, 4 };
            var replacement = new byte[] { 5, 6, 7, 8, 9 };

            // 1. Success removes backup.
            System.IO.File.WriteAllBytes(target, original);
            _ = BiosColorCalibration.WriteAtomicallyWithVerify(target, replacement);
            Assert(System.IO.File.ReadAllBytes(target).SequenceEqual(replacement), "Atomic write installed replacement");
            Assert(System.IO.Directory.GetFiles(ioDir, "*.bak").Length == 0, "Backup removed after verified install");

            // 2. Readback exception rolls back original and removes backup.
            System.IO.File.WriteAllBytes(target, original);
            var readExThrew = false;
            try
            {
                _ = BiosColorCalibration.WriteAtomicallyWithVerify(
                    target,
                    replacement,
                    readBack: _ => throw new System.IO.IOException("simulated read failure"));
            }
            catch (PrivilegedCommandException) { readExThrew = true; }
            Assert(readExThrew, "Readback exception surfaced as PrivilegedCommandException");
            Assert(System.IO.File.ReadAllBytes(target).SequenceEqual(original), "Original restored after readback exception");
            Assert(System.IO.Directory.GetFiles(ioDir, "*.bak").Length == 0, "Backup removed after successful rollback");

            // 3. Checksum mismatch rolls back original and removes backup.
            System.IO.File.WriteAllBytes(target, original);
            var mismatchThrew = false;
            try
            {
                _ = BiosColorCalibration.WriteAtomicallyWithVerify(
                    target,
                    replacement,
                    readBack: _ => new byte[] { 9, 9, 9 });
            }
            catch (PrivilegedCommandException) { mismatchThrew = true; }
            Assert(mismatchThrew, "Checksum mismatch surfaced as PrivilegedCommandException");
            Assert(System.IO.File.ReadAllBytes(target).SequenceEqual(original), "Original restored after checksum mismatch");
            Assert(System.IO.Directory.GetFiles(ioDir, "*.bak").Length == 0, "Backup removed after mismatch rollback");

            // 4. Failed restore keeps .bak on disk for manual recovery.
            System.IO.File.WriteAllBytes(target, original);
            var restoreFailThrew = false;
            try
            {
                _ = BiosColorCalibration.WriteAtomicallyWithVerify(
                    target,
                    replacement,
                    readBack: _ => new byte[] { 9, 9, 9 },
                    restoreBackup: (_, _) => throw new System.IO.IOException("simulated restore failure"));
            }
            catch (PrivilegedCommandException) { restoreFailThrew = true; }
            Assert(restoreFailThrew, "Restore failure surfaced as PrivilegedCommandException");
            var remainingBaks = System.IO.Directory.GetFiles(ioDir, "*.bak");
            Assert(remainingBaks.Length == 1 && System.IO.File.ReadAllBytes(remainingBaks[0]).SequenceEqual(original),
                "Backup preserved with original bytes when rollback fails");
            System.IO.File.Delete(remainingBaks[0]);

            // 5. Newly created target removed when verification fails (no prior file).
            var freshTarget = System.IO.Path.Combine(ioDir, "FreshHonorNative.icc");
            var freshFailThrew = false;
            try
            {
                _ = BiosColorCalibration.WriteAtomicallyWithVerify(
                    freshTarget,
                    replacement,
                    readBack: _ => new byte[] { 9, 9, 9 });
            }
            catch (PrivilegedCommandException) { freshFailThrew = true; }
            Assert(freshFailThrew, "New-file checksum mismatch surfaced as PrivilegedCommandException");
            Assert(!System.IO.File.Exists(freshTarget), "Unverified newly created target removed on failure");
            Assert(System.IO.Directory.GetFiles(ioDir, "*.bak").Length == 0, "No stray backup for new target");

            // 6. Newly created target removed when readback throws.
            var freshReadFailThrew = false;
            try
            {
                _ = BiosColorCalibration.WriteAtomicallyWithVerify(
                    freshTarget,
                    replacement,
                    readBack: _ => throw new System.IO.IOException("simulated read failure"));
            }
            catch (PrivilegedCommandException) { freshReadFailThrew = true; }
            Assert(freshReadFailThrew, "New-file readback failure surfaced as PrivilegedCommandException");
            Assert(!System.IO.File.Exists(freshTarget), "Newly created target removed after readback exception");

            // 7. Partial File.Replace failure after original moved to .bak rolls back target.
            // CI-F05: leave source intact when throwing so production finally truly cleans up .tmp.
            System.IO.File.WriteAllBytes(target, original);
            var partialReplaceThrew = false;
            var sourceExistedOnThrow = false;
            try
            {
                _ = BiosColorCalibration.WriteAtomicallyWithVerify(
                    target,
                    replacement,
                    replaceFile: (source, destination, backup) =>
                    {
                        System.IO.File.Move(destination, backup);
                        sourceExistedOnThrow = System.IO.File.Exists(source);
                        throw new System.IO.IOException("simulated partial replace failure");
                    });
            }
            catch (PrivilegedCommandException) { partialReplaceThrew = true; }
            Assert(partialReplaceThrew, "Partial File.Replace failure surfaced as PrivilegedCommandException");
            Assert(sourceExistedOnThrow, "CI-F05: temp source still existed when fake threw");
            Assert(System.IO.File.ReadAllBytes(target).SequenceEqual(original),
                "Original restored after partial File.Replace failure");
            Assert(System.IO.Directory.GetFiles(ioDir, "*.bak").Length == 0,
                "Backup removed after partial replace rollback");
            Assert(System.IO.Directory.GetFiles(ioDir, "*.tmp").Length == 0,
                "Temporary file cleaned after partial replace failure");
        }
        finally
        {
            try { System.IO.Directory.Delete(ioDir, recursive: true); } catch { }
        }

        DisplayColorProfile.InvalidateCache();
    }

    private static void VerifyBatch1AuditFixes()
    {
        // CI-F01: untracked media_work scripts must never be compiled into the app or verify assembly.
        Assert(typeof(Program).Assembly.GetType("DshRec") is null, "media_work DshRec type must not be compiled");

        // PH-01: BatteryReport accepts only the canonical output path.
        var allowed = BatteryReport.OutputPath;
        Assert(BatteryReport.IsAllowedOutputPath(allowed), "Exact BatteryReport.OutputPath allowed");
        Assert(BatteryReport.IsAllowedOutputPath(allowed.ToUpperInvariant()), "Case-insensitive canonical path allowed");
        Assert(!BatteryReport.IsAllowedOutputPath(null), "Null report path rejected");
        Assert(!BatteryReport.IsAllowedOutputPath(""), "Empty report path rejected");
        Assert(!BatteryReport.IsAllowedOutputPath("battery-report.html"), "Relative report path rejected");
        Assert(!BatteryReport.IsAllowedOutputPath(@"C:\Windows\Temp\evil.html"), "Foreign report path rejected");
        Assert(!BatteryReport.IsAllowedOutputPath(@"\\?\" + allowed), "Extended-length device path rejected");
        Assert(!BatteryReport.IsAllowedOutputPath(@"\\.\pipe\test"), "Device pipe path rejected");
        var badPathThrew = false;
        try { BatteryReport.Write(@"C:\Windows\Temp\evil-honor-report.html"); }
        catch (InvalidOperationException) { badPathThrew = true; }
        Assert(badPathThrew, "BatteryReport.Write rejects foreign path before touching filesystem");

        // PH-05 / RS-F7: Enum parsing rejects undefined numbers and comma-separated combinations.
        Assert(PrivilegedHardware.TryParseDefined<AudioProfile>("Smart", out var parsedSmart) && parsedSmart == AudioProfile.Smart,
            "Defined enum name accepted");
        Assert(PrivilegedHardware.TryParseDefined<AudioProfile>("4", out var parsedCall) && parsedCall == AudioProfile.Call,
            "Defined enum number accepted");
        foreach (var bad in new string?[] { null, "", "5", "99", "-1", "1,2", "Smart,Movie" })
            Assert(!PrivilegedHardware.TryParseDefined<AudioProfile>(bad, out _), $"Undefined audio profile '{bad}' rejected");
        Assert(!PrivilegedHardware.TryParseDefined<BatteryProtectionMode>("99", out _), "Undefined battery mode rejected");
        Assert(!PrivilegedHardware.TryParseDefined<KeyboardBacklightLevel>("1,2", out _), "Combined backlight enum rejected");
        Assert(PrivilegedHardware.SnapshotPatchFor("--apply-battery-mode", "99") is null,
            "SnapshotPatchFor rejects undefined battery mode");
        var nahimicBadThrew = false;
        try { _ = NahimicAudio.ProfileId((AudioProfile)99); }
        catch (ArgumentOutOfRangeException) { nahimicBadThrew = true; }
        Assert(nahimicBadThrew, "NahimicAudio.ProfileId rejects undefined enum");
        var histenBadThrew = false;
        try { _ = SpeakerEffectController.HistenValueFor((AudioProfile)99); }
        catch (ArgumentOutOfRangeException) { histenBadThrew = true; }
        Assert(histenBadThrew, "SpeakerEffectController.HistenValueFor rejects undefined enum");

        // KA-05: monotonic expiration helpers are immune to wall-clock adjustments.
        Assert(!KeepAwakeService.IsExpiredAt(999, 1_000), "Before monotonic deadline is not expired");
        Assert(KeepAwakeService.IsExpiredAt(1_000, 1_000), "Exact monotonic deadline is expired");
        Assert(KeepAwakeService.IsExpiredAt(1_500, 1_000), "After monotonic deadline is expired");
        AssertEqual(KeepAwakeService.RemainingAt(true, 61_000, 1_000), TimeSpan.FromSeconds(60), "Remaining matches monotonic delta");
        AssertEqual(KeepAwakeService.RemainingAt(true, 1_000, 2_000), TimeSpan.Zero, "Overdue remaining clamps to zero");
        AssertEqual(KeepAwakeService.RemainingAt(true, null, 2_000), (TimeSpan?)null, "Indefinite remaining is null");
        AssertEqual(KeepAwakeService.RemainingAt(false, 61_000, 1_000), (TimeSpan?)null, "Inactive remaining is null");

        // MPI-01 / MPI-02: OverviewPage freshness uses the same 30s window and preserves non-firmware settings.
        var now = new DateTime(2026, 12, 27, 9, 0, 0, DateTimeKind.Utc);
        Assert(HardwareSensorSnapshot.IsFreshAt(now.AddSeconds(-29.9), now), "29.9s snapshot is fresh");
        Assert(!HardwareSensorSnapshot.IsFreshAt(now.AddSeconds(-30), now), "30s snapshot is stale");
        Assert(!HardwareSensorSnapshot.IsFreshAt(now.AddSeconds(1), now), "Future snapshot is stale");
        Assert(OverviewPage.HasFreshSnapshot(true, now.AddSeconds(-10), now), "HasFreshSnapshot true inside window");
        Assert(!OverviewPage.HasFreshSnapshot(true, now.AddSeconds(-31), now), "HasFreshSnapshot false after 30s");
        Assert(!OverviewPage.HasFreshSnapshot(false, now, now), "HasFreshSnapshot false when flag unset");

        var freshState = new DeviceState(
            HasHardwareState: true,
            SampledAt: now.AddSeconds(-31),
            Backlight: KeyboardBacklightLevel.Low,
            BatteryMode: BatteryProtectionMode.Office,
            ChargeStart: 70,
            ChargeEnd: 90,
            PerformanceModeActive: true,
            HunterModeActive: false,
            CpuTemperature: 62,
            BatteryTemperature: 35,
            Fan1Rpm: 2400,
            Fan2Rpm: 2100,
            Fan1TargetRpm: 2500,
            Fan2TargetRpm: 2200,
            FnLock: FnLockMode.FunctionKeys);
        var expiredState = OverviewPage.ExpireIfStale(freshState, now);
        Assert(!expiredState.HasHardwareState, "Expired state clears HasHardwareState");
        AssertEqual(expiredState.SampledAt, (DateTime?)null, "Expired state clears SampledAt");
        AssertEqual(expiredState.CpuTemperature, (int?)null, "Expired state clears CPU temperature");
        AssertEqual(expiredState.BatteryTemperature, (int?)null, "Expired state clears battery temperature");
        AssertEqual(expiredState.Fan1Rpm, (int?)null, "Expired state clears fan 1 RPM");
        AssertEqual(expiredState.Fan2Rpm, (int?)null, "Expired state clears fan 2 RPM");
        AssertEqual(expiredState.Backlight, (KeyboardBacklightLevel?)KeyboardBacklightLevel.Low, "Expired state preserves backlight");
        AssertEqual(expiredState.BatteryMode, (BatteryProtectionMode?)BatteryProtectionMode.Office, "Expired state preserves battery mode");
        Assert(expiredState.PerformanceModeActive, "Expired state preserves performance mode");

        // Still fresh state is returned unchanged.
        var stillFresh = freshState with { SampledAt = now.AddSeconds(-5) };
        AssertEqual(OverviewPage.ExpireIfStale(stillFresh, now).CpuTemperature, (int?)62, "Fresh state keeps firmware readings");
    }

    private static void VerifyBatch2AuditFixes()
    {
        // IN-K01: cross-mode Down/Repeat/Up sequences must keep OS Down and Up paired.
        var filter = new WinKeyHookFilter();
        var nDown = filter.ProcessKey(WinKeyLockMode.Normal, true, WinKeyHookFilter.VkLWin, true, false, false, 0, false, false, false, false);
        Assert(!nDown.Suppress, "IN-K01: Normal LWin down passes through");
        var bRepeat = filter.ProcessKey(WinKeyLockMode.BlockAll, true, WinKeyHookFilter.VkLWin, true, false, false, 0, false, false, false, true);
        Assert(bRepeat.Suppress, "IN-K01: BlockAll repeat after Normal down may be swallowed");
        var bUpAfterN = filter.ProcessKey(WinKeyLockMode.BlockAll, true, WinKeyHookFilter.VkLWin, false, true, false, 0, false, false, false, true);
        Assert(!bUpAfterN.Suppress, "IN-K01: KeyUp after Normal down must pass through under BlockAll");

        filter.Reset();
        var bDown = filter.ProcessKey(WinKeyLockMode.BlockAll, true, WinKeyHookFilter.VkRWin, true, false, false, 0, false, false, false, false);
        Assert(bDown.Suppress, "IN-K01: BlockAll RWin down suppressed");
        var nRepeat = filter.ProcessKey(WinKeyLockMode.Normal, true, WinKeyHookFilter.VkRWin, true, false, false, 0, false, false, false, true);
        Assert(nRepeat.Suppress, "IN-K01: Normal repeat after BlockAll down stays suppressed");
        var nUpAfterB = filter.ProcessKey(WinKeyLockMode.Normal, true, WinKeyHookFilter.VkRWin, false, true, false, 0, false, false, false, true);
        Assert(nUpAfterB.Suppress, "IN-K01: KeyUp after BlockAll down stays suppressed under Normal");

        // IN-K01: Ctrl+Win held in Normal, Ctrl lifted toggles to BlockAll, Win Up still releases + masks.
        filter.Reset();
        _ = filter.ProcessKey(WinKeyLockMode.Normal, true, WinKeyHookFilter.VkLWin, true, false, false, 0, true, false, false, false);
        var ctrlToggle = filter.ProcessKey(WinKeyLockMode.Normal, true, WinKeyHookFilter.VkLControl, false, true, false, 0, false, false, false, false);
        Assert(ctrlToggle.ToggleLockMode, "IN-K01: Ctrl release triggers toggle");
        var winUpAfterToggle = filter.ProcessKey(WinKeyLockMode.BlockAll, true, WinKeyHookFilter.VkLWin, false, true, false, 0, false, false, false, true);
        Assert(!winUpAfterToggle.Suppress && winUpAfterToggle.EmitMaskKeyBeforePassThrough,
            "IN-K01: Win Up after Ctrl+Win toggle to BlockAll releases and masks");

        // IN-M01: absent ASvidDMFT rejects writes loudly.
        CameraMuteController.EnsureSupported(true);
        var camUnsupportedThrew = false;
        try { CameraMuteController.EnsureSupported(false); }
        catch (PrivilegedCommandException) { camUnsupportedThrew = true; }
        Assert(camUnsupportedThrew, "IN-M01: unsupported camera throws PrivilegedCommandException");

        // IN-T01: cold-plug I2C touchpad path is accepted and remembered when present in live enumeration.
        var learned = new List<string>();
        var i2cPath = @"\\?\HID#TOPS010&COL07#5&12345678&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}";
        var foreignPath = @"\\?\HID#OTHERDEV&COL01#5&12345678&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}";
        var matched = TouchpadBrightnessService.IsSupportedDevicePath(
            i2cPath,
            [(0x27C6, 0x0F9A)],
            Array.Empty<string>(),
            () => [i2cPath],
            paths => learned.AddRange(paths));
        Assert(matched && learned.Count == 1, "IN-T01: cold-plug I2C touchpad matched and remembered");
        var foreignMatched = TouchpadBrightnessService.IsSupportedDevicePath(
            foreignPath,
            [(0x27C6, 0x0F9A)],
            Array.Empty<string>(),
            () => [i2cPath]);
        Assert(!foreignMatched, "IN-T01: foreign I2C device remains rejected");

        // HWT-F01: initial WMI subscribe failure schedules reconnect only when throwOnError is false.
        Assert(ResilientWmiWatcher.ShouldScheduleInitialReconnect(throwOnError: false, maxAttempts: 5),
            "HWT-F01: non-throwing initial subscribe schedules reconnect");
        Assert(!ResilientWmiWatcher.ShouldScheduleInitialReconnect(throwOnError: true, maxAttempts: 5),
            "HWT-F01: throwing initial subscribe delegates retry to caller");
        Assert(!ResilientWmiWatcher.ShouldScheduleInitialReconnect(throwOnError: false, maxAttempts: 0),
            "HWT-F01: zero retry budget does not schedule");

        // CU-05: stale DDC/CI probe must not overwrite optimistic or pending monitor brightness.
        var cur = new[]
        {
            new ExternalMonitorBrightness.MonitorSnapshot("mon-1", "Ext 1", @"\\.\DISPLAY2", 0, true, 0, 100, 80, null),
            new ExternalMonitorBrightness.MonitorSnapshot("mon-2", "Ext 2", @"\\.\DISPLAY3", 0, true, 0, 100, 50, null)
        };
        var probed = new[]
        {
            new ExternalMonitorBrightness.MonitorSnapshot("mon-1", "Ext 1", @"\\.\DISPLAY2", 0, true, 0, 100, 30, null),
            new ExternalMonitorBrightness.MonitorSnapshot("mon-2", "Ext 2", @"\\.\DISPLAY3", 0, true, 0, 100, 60, null),
            new ExternalMonitorBrightness.MonitorSnapshot("mon-3", "Ext 3", @"\\.\DISPLAY4", 0, true, 0, 100, 45, null)
        };
        var mergedGen = ExternalBrightnessService.MergeProbeResults(cur, probed, preserveCurrentPercents: true, Array.Empty<string>());
        AssertEqual(mergedGen[0].Percent, 80, "CU-05: write generation preserves mon-1 optimistic value");
        AssertEqual(mergedGen[1].Percent, 50, "CU-05: write generation preserves mon-2 current value");
        AssertEqual(mergedGen[2].Percent, 45, "CU-05: newly attached mon-3 keeps probed value");

        var mergedPending = ExternalBrightnessService.MergeProbeResults(cur, probed, preserveCurrentPercents: false, ["mon-1"]);
        AssertEqual(mergedPending[0].Percent, 80, "CU-05: pending key preserves mon-1 value");
        AssertEqual(mergedPending[1].Percent, 60, "CU-05: non-pending mon-2 adopts probed value");
    }

    private static void VerifyBatch3AuditFixes()
    {
        // CT-F01: RangeBar 95-100% and narrow edge ranges never overlap across panel widths.
        foreach (var width in new[] { 487, 609, 730, 974, 1096 })
        {
            var startX = (int)Math.Round((width - 1) * 0.95);
            var endX = width - 1;
            var (startRect, endRect) = RangeBar.ResolveLabelLayout(width, startX, endX, 29, 35, 16, 6);
            Assert(!startRect.IntersectsWith(endRect), $"CT-F01: 95-100% labels must not overlap at width {width}");
            Assert(startRect.Left >= 0 && endRect.Right <= width, $"CT-F01: 95-100% labels stay inside width {width}");
        }
        var (zeroS, zeroE) = RangeBar.ResolveLabelLayout(487, 0, 24, 22, 22, 16, 6);
        Assert(!zeroS.IntersectsWith(zeroE) && zeroS.Left >= 0 && zeroE.Right <= 487, "CT-F01: 0-5% separated");
        var (fullS, fullE) = RangeBar.ResolveLabelLayout(487, 0, 486, 22, 35, 16, 6);
        Assert(!fullS.IntersectsWith(fullE), "CT-F01: 0-100% separated");

        // CT-F02: FlatSwitch enabled-off knob/border maintain >= 3:1 contrast in dark and light themes.
        var darkOff = FlatSwitch.ResolveColors(
            enabled: true, position: 0f, hovered: false, isDark: true,
            card: Color.FromArgb(38, 38, 38), surface: Color.FromArgb(48, 48, 48),
            background: Color.FromArgb(32, 32, 32), separator: Color.FromArgb(52, 52, 52),
            muted: Color.FromArgb(160, 160, 160), accent: Color.FromArgb(96, 205, 255));
        Assert(StatusLine.ContrastRatio(darkOff.Knob, darkOff.TrackFill) >= 3.0, "CT-F02: dark off knob >= 3:1");
        Assert(StatusLine.ContrastRatio(darkOff.TrackBorder, Color.FromArgb(38, 38, 38)) >= 3.0, "CT-F02: dark off border >= 3:1");

        var lightOff = FlatSwitch.ResolveColors(
            enabled: true, position: 0f, hovered: false, isDark: false,
            card: Color.White, surface: Color.FromArgb(232, 232, 232),
            background: Color.FromArgb(243, 243, 243), separator: Color.FromArgb(224, 224, 224),
            muted: Color.FromArgb(96, 96, 96), accent: Color.FromArgb(0, 95, 184));
        Assert(StatusLine.ContrastRatio(lightOff.Knob, lightOff.TrackFill) >= 3.0, "CT-F02: light off knob >= 3:1");
        Assert(StatusLine.ContrastRatio(lightOff.TrackBorder, Color.White) >= 3.0, "CT-F02: light off border >= 3:1");

        // CT-F03: StatusLine badge inner mark chooses the higher-contrast polarity.
        var darkCyan = Color.FromArgb(96, 205, 255);
        var markOnCyan = StatusLine.BadgeMarkColor(darkCyan, Color.FromArgb(32, 32, 32), Color.White);
        AssertEqual(markOnCyan, Color.FromArgb(32, 32, 32), "CT-F03: dark mark on bright cyan accent");
        Assert(StatusLine.ContrastRatio(darkCyan, markOnCyan) >= 3.0, "CT-F03: dark cyan badge mark >= 3:1");
        var markOnBlue = StatusLine.BadgeMarkColor(Color.FromArgb(0, 95, 184), Color.FromArgb(32, 32, 32), Color.White);
        AssertEqual(markOnBlue, Color.White, "CT-F03: white mark on light-theme blue accent");

        // CT-F08: InfoRow exposes Text, AccessibleName, and StaticText role.
        using var infoRow = new InfoRow();
        infoRow.SetText("Battery limited to 80%");
        AssertEqual(infoRow.Text, "Battery limited to 80%", "CT-F08: InfoRow.Text updated");
        AssertEqual(infoRow.AccessibleName, "Battery limited to 80%", "CT-F08: InfoRow.AccessibleName updated");
        AssertEqual(infoRow.AccessibleRole, AccessibleRole.StaticText, "CT-F08: InfoRow role is StaticText");

        // OV-F02: DecodeDwmAccent preserves negative REG_DWORD without OverflowException.
        var negDwm = unchecked((int)0xFFD06B10);
        AssertEqual(NotificationOverlay.DecodeDwmAccent(negDwm), (int?)negDwm, "OV-F02: negative DWORD preserved");
        AssertEqual(NotificationOverlay.DecodeDwmAccent(0xFFD06B10u), (int?)negDwm, "OV-F02: uint DWORD preserved");
        AssertEqual(NotificationOverlay.DecodeDwmAccent(null), (int?)null, "OV-F02: null returns null");
        AssertEqual(NotificationOverlay.DecodeDwmAccent("bad"), (int?)null, "OV-F02: non-numeric returns null");

        // OV-F04: menu pixel font size scales proportionally.
        Assert(Math.Abs(NativePopupMenu.FontPixelSize(9.5F, 1.5F) - NativePopupMenu.FontPixelSize(9.5F, 1.0F) * 1.5F) < 0.01F,
            "OV-F04: menu font scales linearly with DPI");

        // OV-F05: browse tile layout clamps caption inside height even on mixed DPI.
        var (_, captionRect) = WallpaperPickerPopup.LayoutBrowseTile(width: 80, height: 45, iconSize: 20, gap: 4, captionHeight: 32);
        Assert(captionRect.Top >= 0 && captionRect.Bottom <= 45, "OV-F05: caption rect clamped within tile height");

        // MPI-03: ClampBoundsToWorkingArea raises to MinimumSize and re-clamps location inside screen.
        var raised = ControlPanelForm.ClampBoundsToWorkingArea(
            desired: new Rectangle(1800, 1000, 500, 350),
            minimumSize: new Size(900, 645),
            workingArea: new Rectangle(0, 0, 1920, 1040));
        AssertEqual(raised.Width, 900, "MPI-03: raised to min width");
        AssertEqual(raised.Height, 645, "MPI-03: raised to min height");
        Assert(raised.Right <= 1920 && raised.Bottom <= 1040, "MPI-03: pulled back inside working area");

        // MPI-07: failed rotation rolls back .rotating to active log and preserves existing history.
        var logDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "HonorLogRotate_" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(logDir);
        try
        {
            var logFile = System.IO.Path.Combine(logDir, "app.log");
            var log1 = logFile + ".1";
            var log2 = logFile + ".2";
            System.IO.File.WriteAllText(logFile, new string('A', 64));
            System.IO.File.WriteAllText(log1, "hist1");
            System.IO.File.WriteAllText(log2, "hist2");
            using (var lockStream = new System.IO.FileStream(log2, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.None))
            {
                AppLog.TryRotateLog(logFile, 32);
            }
            Assert(System.IO.File.Exists(logFile) && System.IO.File.ReadAllText(logFile).Length == 64,
                "MPI-07: active log restored after mid-rotation failure");
            Assert(!System.IO.File.Exists(logFile + ".rotating"),
                "MPI-07: no leftover .rotating after rollback");
            AssertEqual(System.IO.File.ReadAllText(log1), "hist1", "MPI-07: .1 preserved");

            // Once unlocked, rotation succeeds cleanly.
            AppLog.TryRotateLog(logFile, 32);
            AssertEqual(System.IO.File.ReadAllText(log1).Length, 64, "MPI-07: rotated active log becomes .1");
            AssertEqual(System.IO.File.ReadAllText(log2), "hist1", "MPI-07: old .1 becomes .2");
        }
        finally
        {
            try { System.IO.Directory.Delete(logDir, recursive: true); } catch { }
        }

        // MPI-08: WM_SETTINGCHANGE returning 0 without ERROR_TIMEOUT is not a failure.
        Assert(!SystemTheme.IsBroadcastTimeout(IntPtr.Zero, 0), "MPI-08: zero result without timeout is not error");
        Assert(SystemTheme.IsBroadcastTimeout(IntPtr.Zero, 1460), "MPI-08: zero result with ERROR_TIMEOUT is timeout");
        Assert(!SystemTheme.IsBroadcastTimeout((IntPtr)1, 1460), "MPI-08: non-zero result is success");

        // RS-F6: large sampling gap triggers baseline reset.
        Assert(!SystemStateReader.ShouldResetForGap(1_000), "RS-F6: 1s gap keeps baseline");
        Assert(SystemStateReader.ShouldResetForGap(600_000), "RS-F6: 10m gap resets baseline");
    }

    private static void VerifyBatch4AuditFixes()
    {
        // CSB-01: DriverArchive rejects symlink/reparse attributes and refuses overwriting existing files.
        Assert(DriverArchive.IsUnsafeEntryAttributes(unchecked((int)0xA1FF0000)), "CSB-01: Unix symlink rejected");
        Assert(DriverArchive.IsUnsafeEntryAttributes((int)System.IO.FileAttributes.ReparsePoint), "CSB-01: Windows reparse point rejected");
        Assert(!DriverArchive.IsUnsafeEntryAttributes(unchecked((int)0x81A40000)), "CSB-01: regular Unix file allowed");
        Assert(!DriverArchive.IsUnsafeEntryAttributes((int)System.IO.FileAttributes.Archive), "CSB-01: regular Windows file allowed");

        var csbDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "HonorCsb01_" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(csbDir);
        try
        {
            var zipPath = System.IO.Path.Combine(csbDir, "sample.zip");
            using (var zip = System.IO.Compression.ZipFile.Open(zipPath, System.IO.Compression.ZipArchiveMode.Create))
            {
                var entry = zip.CreateEntry("driver.inf");
                using var s = entry.Open();
                s.Write(System.Text.Encoding.UTF8.GetBytes("data"));
            }
            var destDir = System.IO.Path.Combine(csbDir, "out");
            System.IO.Directory.CreateDirectory(destDir);
            System.IO.File.WriteAllText(System.IO.Path.Combine(destDir, "driver.inf"), "existing");
            var overwriteThrew = false;
            try { DriverArchive.Extract(zipPath, destDir); }
            catch (System.IO.IOException) { overwriteThrew = true; }
            Assert(overwriteThrew, "CSB-01: CreateNew refuses to overwrite existing file");
            AssertEqual(System.IO.File.ReadAllText(System.IO.Path.Combine(destDir, "driver.inf")), "existing",
                "CSB-01: pre-existing file untouched");

            // Symlink entry is rejected before creating output file.
            var symZip = System.IO.Path.Combine(csbDir, "sym.zip");
            using (var zip = System.IO.Compression.ZipFile.Open(symZip, System.IO.Compression.ZipArchiveMode.Create))
            {
                var entry = zip.CreateEntry("link");
                entry.ExternalAttributes = unchecked((int)0xA1FF0000);
                using var s = entry.Open();
                s.Write(System.Text.Encoding.UTF8.GetBytes("target"));
            }
            var symDest = System.IO.Path.Combine(csbDir, "symout");
            System.IO.Directory.CreateDirectory(symDest);
            var symThrew = false;
            try { DriverArchive.Extract(symZip, symDest); }
            catch (System.IO.InvalidDataException) { symThrew = true; }
            Assert(symThrew, "CSB-01: symlink zip entry rejected");
            Assert(!System.IO.File.Exists(System.IO.Path.Combine(symDest, "link")), "CSB-01: symlink entry not extracted");

            // DR-F06: shared ExtractionBudget fails across multiple nested zips whose sum exceeds the budget.
            var nestedRoot = System.IO.Path.Combine(csbDir, "nested");
            System.IO.Directory.CreateDirectory(nestedRoot);
            for (var i = 0; i < 2; i++)
            {
                var innerZip = System.IO.Path.Combine(nestedRoot, $"part{i}.zip");
                using var zip = System.IO.Compression.ZipFile.Open(innerZip, System.IO.Compression.ZipArchiveMode.Create);
                var entry = zip.CreateEntry("blob.bin");
                using var s = entry.Open();
                s.Write(new byte[60]);
            }
            var sharedBudget = new DriverArchive.ExtractionBudget(maxTotalBytes: 100);
            var budgetThrew = false;
            try { DriverUpdateService.ExtractNestedArchivesSafely(nestedRoot, sharedBudget); }
            catch (System.IO.InvalidDataException) { budgetThrew = true; }
            Assert(budgetThrew, "DR-F06: combined nested zip bytes exceeding shared budget throws");
            Assert(sharedBudget.TotalBytes > 100, "DR-F06: budget tracked combined bytes across zips");
        }
        finally
        {
            try { System.IO.Directory.Delete(csbDir, recursive: true); } catch { }
        }

        // DR-F11: transfer lock liveness rejects dead and recycled PIDs.
        var baseTime = new DateTime(2026, 12, 27, 10, 0, 0, DateTimeKind.Utc);
        Assert(DriverTransferService.IsTransferLockActive(42, baseTime, _ => baseTime.AddSeconds(1)),
            "DR-F11: matching live PID start time is active");
        Assert(!DriverTransferService.IsTransferLockActive(42, baseTime, _ => null),
            "DR-F11: dead PID is inactive");
        Assert(!DriverTransferService.IsTransferLockActive(42, baseTime, _ => baseTime.AddMinutes(10)),
            "DR-F11: recycled PID with distant start time is inactive");
        Assert(!DriverTransferService.IsTransferLockActive(0, baseTime, _ => baseTime),
            "DR-F11: zero PID is inactive");

        // DR-F12: trusted owner SIDs and authoritative exit-code check.
        var adminSid = new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.BuiltinAdministratorsSid, null);
        var sysSid = new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.LocalSystemSid, null);
        var usersSid = new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.BuiltinUsersSid, null);
        Assert(DriverTransferService.IsTrustedOwnerSid(adminSid), "DR-F12: Administrators trusted");
        Assert(DriverTransferService.IsTrustedOwnerSid(sysSid), "DR-F12: SYSTEM trusted");
        Assert(!DriverTransferService.IsTrustedOwnerSid(usersSid), "DR-F12: Users untrusted");
        Assert(!DriverTransferService.IsTrustedOwnerSid(null), "DR-F12: null owner untrusted");

        var startUtc = new DateTime(2026, 12, 27, 10, 0, 0, DateTimeKind.Utc);
        var forgedSuccess = new DriverTransferResult(true, 10, false, null, startUtc.AddSeconds(1));
        Assert(!DriverTransferService.ShouldAcceptResult(forgedSuccess, processExitCode: 1, startUtc),
            "DR-F12: success JSON rejected when exit code is non-zero");
        Assert(DriverTransferService.ShouldAcceptResult(forgedSuccess, processExitCode: 0, startUtc),
            "DR-F12: success JSON accepted when exit code is zero");
        Assert(!DriverTransferService.ShouldAcceptResult(forgedSuccess with { WrittenAtUtc = startUtc.AddSeconds(-1) }, 0, startUtc),
            "DR-F12: stale JSON rejected");
        Assert(DriverTransferService.ShouldAcceptResult(new DriverTransferResult(false, 0, false, "err", startUtc.AddSeconds(1)), 1, startUtc),
            "DR-F12: failure JSON accepted with failing exit code");

        // SV-F01 / SV-F03 / SV-F04: uninstall cleanup refuses when any in-flight work is active.
        Assert(!UninstallService.HasInFlightWork(false, false, false), "SV: idle allows uninstall");
        Assert(UninstallService.HasInFlightWork(true, false, false), "SV-F03: pending command blocks uninstall");
        Assert(UninstallService.HasInFlightWork(false, true, false), "SV-F01: applying update blocks uninstall");
        Assert(UninstallService.HasInFlightWork(false, false, true), "SV-F04: active transfer blocks uninstall");

        // DR-F01: restore candidate discovery runs before deleting backups.
        var target = @"C:\Apps\Honor.exe";
        var defOld = @"C:\Apps\Honor.exe.3.1.0.old";
        var uniqOld = @"C:\Apps\Honor.exe.3.1.0-abc.old";
        AssertEqual(ApplicationUpdateService.FindRestoreCandidate(target, defOld, p => p == target || p == defOld, _ => [defOld]),
            (string?)null, "DR-F01: existing target needs no restore");
        AssertEqual(ApplicationUpdateService.FindRestoreCandidate(target, defOld, p => p == defOld, _ => [uniqOld]),
            defOld, "DR-F01: missing target prefers default .old");
        AssertEqual(ApplicationUpdateService.FindRestoreCandidate(target, defOld, p => p == uniqOld, _ => [uniqOld]),
            uniqOld, "DR-F01: missing target falls back to unique .old");

        var deletedPaths = new List<string>();
        var keptOnMissing = ApplicationUpdateService.SelectBackupPath(
            target, "3.1.0", "ff", targetExists: false,
            tryDelete: p => { deletedPaths.Add(p); return true; },
            exists: p => p == defOld);
        AssertEqual(deletedPaths.Count, 0, "DR-F01: missing target must never delete default backup");
        AssertEqual(keptOnMissing, @"C:\Apps\Honor.exe.3.1.0-ff.old", "DR-F01: missing target picks unique backup name");

        var chosenNormal = ApplicationUpdateService.SelectBackupPath(
            target, "3.1.0", "ff", targetExists: true,
            tryDelete: p => { deletedPaths.Add(p); return true; },
            exists: _ => false);
        AssertEqual(deletedPaths.Count, 1, "DR-F01: existing target cleans old default backup");
        AssertEqual(chosenNormal, defOld, "DR-F01: existing target reuses default backup name");

        var chosenLocked = ApplicationUpdateService.SelectBackupPath(
            target, "3.1.0", "ff", targetExists: true,
            tryDelete: _ => false,
            exists: p => p == defOld);
        AssertEqual(chosenLocked, @"C:\Apps\Honor.exe.3.1.0-ff.old", "DR-F01: locked default backup picks unique name");

        // DR-F10: SystemProxyRoute evaluates bypass rules per redirect hop.
        var route = new SystemProxyRoute(new Uri("http://127.0.0.1:7890"), "github.com");
        Assert(route.IsBypassed(new Uri("https://github.com/releases")), "DR-F10: first hop bypassed");
        Assert(!route.IsBypassed(new Uri("https://release-assets.githubusercontent.com/asset")), "DR-F10: redirected asset hop NOT bypassed");
        AssertEqual(route.GetProxy(new Uri("https://release-assets.githubusercontent.com/asset")),
            new Uri("http://127.0.0.1:7890"), "DR-F10: redirected hop gets proxy");

        // DR-F03: TryParsePlatformResponse distinguishes valid empty response from rejections/malformed JSON.
        using (var okDoc = System.Text.Json.JsonDocument.Parse("{\"status\":\"0\",\"components\":[]}"))
            Assert(DriverUpdateService.TryParsePlatformResponse(okDoc.RootElement, out _, out _), "DR-F03: valid empty accepted");
        foreach (var badJson in new[]
        {
            "[]",
            "{\"components\":[]}",
            "{\"status\":\"1\",\"components\":[]}",
            "{\"status\":0,\"components\":[]}",
            "{\"status\":null,\"components\":[]}",
            "{\"status\":\"0\"}",
            "{\"status\":\"0\",\"components\":null}",
            "{\"status\":\"0\",\"components\":{}}"
        })
        {
            using var doc = System.Text.Json.JsonDocument.Parse(badJson);
            Assert(!DriverUpdateService.TryParsePlatformResponse(doc.RootElement, out _, out var reason) && !string.IsNullOrEmpty(reason),
                $"DR-F03: rejected malformed JSON {badJson}");
        }

        // DR-F02: partial coverage does not mark unanswered components as fully checked/updated.
        var reqComps = new[]
        {
            new DriverComponent(23, "bios", "BIOS", "1.0", "BIOS"),
            new DriverComponent(10, "gpu", "GPU", "2.0", "DRV")
        };
        var answeredPartial = DriverUpdateService.CollectAnsweredComponentIds([10]);
        Assert(!DriverUpdateService.AreAllComponentsAnswered(reqComps, answeredPartial), "DR-F02: missing BIOS is not fully answered");
        Assert(DriverUpdateService.AreAllComponentsAnswered(reqComps, DriverUpdateService.CollectAnsweredComponentIds([10, 23])),
            "DR-F02: all requested components answered");
        Assert(!DriverUpdateService.ShouldPaintRowAsUpdated(locallyReadable: true, updateAvailable: false, componentAnswered: false, fullyChecked: false),
            "DR-F02: unanswered row must not paint green");
        Assert(DriverUpdateService.ShouldPaintRowAsUpdated(locallyReadable: true, updateAvailable: false, componentAnswered: true, fullyChecked: false),
            "DR-F02: answered row paints green even on partial check");
        Assert(!DriverUpdateService.ShouldPaintRowAsUpdated(locallyReadable: false, updateAvailable: false, componentAnswered: true, fullyChecked: true),
            "DR-F02: unreadable local version never paints green");
        Assert(!DriverUpdateService.ShouldPaintRowAsUpdated(locallyReadable: true, updateAvailable: true, componentAnswered: true, fullyChecked: true),
            "DR-F02: row with update never paints green");

        // DR-F04: CopyFileAtomically leaves existing destination untouched on copy/replace failure and cleans temp files.
        var atomDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "HonorAtom_" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(atomDir);
        try
        {
            var src = System.IO.Path.Combine(atomDir, "src.bin");
            var dst = System.IO.Path.Combine(atomDir, "dst.bin");
            var newDst = System.IO.Path.Combine(atomDir, "new.bin");
            System.IO.File.WriteAllText(src, "NEW_CONTENT");
            System.IO.File.WriteAllText(dst, "OLD_CONTENT");

            var copyFailThrew = false;
            try
            {
                DriverUpdateService.CopyFileAtomically(src, dst,
                    copyAction: (_, tmp) => { System.IO.File.WriteAllText(tmp, "HALF"); throw new System.IO.IOException("disk"); });
            }
            catch (System.IO.IOException) { copyFailThrew = true; }
            Assert(copyFailThrew && System.IO.File.ReadAllText(dst) == "OLD_CONTENT", "DR-F04: copy failure keeps original");
            AssertEqual(System.IO.Directory.GetFiles(atomDir, "*.tmp").Length, 0, "DR-F04: temp deleted after copy failure");

            var replaceFailThrew = false;
            try
            {
                DriverUpdateService.CopyFileAtomically(src, dst,
                    replaceAction: (_, _) => throw new System.IO.IOException("replace failed"));
            }
            catch (System.IO.IOException) { replaceFailThrew = true; }
            Assert(replaceFailThrew && System.IO.File.ReadAllText(dst) == "OLD_CONTENT", "DR-F04: replace failure keeps original");
            AssertEqual(System.IO.Directory.GetFiles(atomDir, "*.tmp").Length, 0, "DR-F04: temp deleted after replace failure");

            var newFailThrew = false;
            try
            {
                DriverUpdateService.CopyFileAtomically(src, newDst,
                    copyAction: (_, tmp) => { System.IO.File.WriteAllText(tmp, "HALF"); throw new System.IO.IOException("disk"); });
            }
            catch (System.IO.IOException) { newFailThrew = true; }
            Assert(newFailThrew && !System.IO.File.Exists(newDst), "DR-F04: new target failure leaves no half file");
            AssertEqual(System.IO.Directory.GetFiles(atomDir, "*.tmp").Length, 0, "DR-F04: temp deleted after new target failure");

            using var cts = new CancellationTokenSource();
            cts.Cancel();
            var cancelThrew = false;
            try { DriverUpdateService.CopyFileAtomically(src, dst, cancellationToken: cts.Token); }
            catch (OperationCanceledException) { cancelThrew = true; }
            Assert(cancelThrew && System.IO.File.ReadAllText(dst) == "OLD_CONTENT", "DR-F04: cancel keeps original");
            AssertEqual(System.IO.Directory.GetFiles(atomDir, "*.tmp").Length, 0, "DR-F04: temp deleted after cancel");

            DriverUpdateService.CopyFileAtomically(src, dst);
            AssertEqual(System.IO.File.ReadAllText(dst), "NEW_CONTENT", "DR-F04: atomic replace updates target");
            AssertEqual(System.IO.Directory.GetFiles(atomDir, "*.tmp").Length, 0, "DR-F04: temp deleted after success");
        }
        finally
        {
            try { System.IO.Directory.Delete(atomDir, recursive: true); } catch { }
        }
    }

    private static void VerifyBatch5AuditFixes()
    {
        // BP-03: auto power mode commit guard rejects stale generation, disabled switch, or changed target.
        Assert(WindowsPowerModeService.ShouldCommitAutoSwitch(1, 1, true, WindowsPowerMode.BestPerformance, WindowsPowerMode.BestPerformance),
            "BP-03: unchanged auto-switch state commits");
        Assert(!WindowsPowerModeService.ShouldCommitAutoSwitch(1, 2, true, WindowsPowerMode.BestPerformance, WindowsPowerMode.BestPerformance),
            "BP-03: rule edit during await aborts commit");
        Assert(!WindowsPowerModeService.ShouldCommitAutoSwitch(1, 1, false, WindowsPowerMode.BestPerformance, WindowsPowerMode.BestPerformance),
            "BP-03: disabling auto-switch during await aborts commit");
        Assert(!WindowsPowerModeService.ShouldCommitAutoSwitch(1, 1, true, WindowsPowerMode.BestPerformance, WindowsPowerMode.Balanced),
            "BP-03: target change during await aborts commit");

        // BC-PROT-01: one-time full charge restore guard rejects changed generation or cleared/replaced mode.
        Assert(BatteryProtectionService.ShouldCommitOneTimeRestore(5, 5, BatteryProtectionMode.Office, BatteryProtectionMode.Office),
            "BC-PROT-01: matching one-time restore commits");
        Assert(!BatteryProtectionService.ShouldCommitOneTimeRestore(5, 6, BatteryProtectionMode.Office, BatteryProtectionMode.Office),
            "BC-PROT-01: preference change during await aborts restore");
        Assert(!BatteryProtectionService.ShouldCommitOneTimeRestore(5, 5, BatteryProtectionMode.Office, null),
            "BC-PROT-01: cleared one-time flag aborts restore");
        Assert(!BatteryProtectionService.ShouldCommitOneTimeRestore(5, 5, BatteryProtectionMode.Office, BatteryProtectionMode.Home),
            "BC-PROT-01: replaced restore target aborts restore");

        // RS-F1: mode refresh readback effects are gated by FunctionHotkeysEnabled.
        Assert(HelperApplicationContext.ShouldApplyModeRefreshEffects(true), "RS-F1: hotkeys on applies mode effects");
        Assert(!HelperApplicationContext.ShouldApplyModeRefreshEffects(false), "RS-F1: hotkeys off skips mode effects");

        // RS-F3: snapshot reconciliation preserves newer event-driven performance/backlight state.
        var staleSnap = new HardwareSensorSnapshot(
            DateTime.UtcNow, 2000, 1800, 50, 34,
            KeyboardBacklightMode: 0x02, ChargeStart: 70, ChargeEnd: 90,
            Fan1TargetRpm: 2100, Fan2TargetRpm: 1900, PerformanceMode: 0x00, FnLockMode: 1, LidOpenPowerOn: 1);
        var reconciled = HardwareSensorController.ReconcileSnapshotWithRegistry(
            staleSnap, hunterActive: false, performanceActive: true, backlight: KeyboardBacklightLevel.High);
        AssertEqual(reconciled.PerformanceMode, (int?)0x01, "RS-F3: preserves newer PerformanceMode");
        AssertEqual(reconciled.KeyboardBacklightMode, (int?)0x04, "RS-F3: preserves newer backlight High");
        AssertEqual(reconciled.CpuTemperature, (int?)50, "RS-F3: keeps unrelated temperature reading");

        // IN-K03: all-day schedule (on == off) uses DateTime.MaxValue instead of next day's same hour.
        var sampleNow = new DateTime(2026, 12, 27, 10, 0, 0);
        AssertEqual(BacklightScheduleService.ComputeManualOverrideUntil(true, 18, 18, sampleNow),
            (DateTime?)DateTime.MaxValue, "IN-K03: all-day schedule keeps manual override indefinitely");
        AssertEqual(BacklightScheduleService.ComputeManualOverrideUntil(true, 18, 6, sampleNow),
            (DateTime?)new DateTime(2026, 12, 27, 18, 0, 0), "IN-K03: normal schedule expires at next boundary");
        AssertEqual(BacklightScheduleService.ComputeManualOverrideUntil(false, 18, 6, sampleNow),
            (DateTime?)null, "IN-K03: disabled schedule returns null");

        // IN-M02: Toggle keeps success when live endpoint still matches target after delayed notification.
        Assert(MicMuteService.ShouldKeepToggleAfterSupersede(true, true), "IN-M02: stale notification keeps true toggle");
        Assert(!MicMuteService.ShouldKeepToggleAfterSupersede(false, true), "IN-M02: real external flip cancels toggle");
        Assert(!MicMuteService.ShouldKeepToggleAfterSupersede(null, true), "IN-M02: unreadable endpoint cancels toggle");

        // IN-T02: CM_Get_DevNode_Status error maps to unknown (null) rather than enabled (false).
        AssertEqual(TouchscreenController.MapDevNodeDisabledState(1, 0, 0), (bool?)null, "IN-T02: non-zero CONFIGRET is null");
        AssertEqual(TouchscreenController.MapDevNodeDisabledState(0, NativeMethods.DnHasProblem, NativeMethods.CmProbDisabled),
            (bool?)true, "IN-T02: CM_PROB_DISABLED is disabled");
        AssertEqual(TouchscreenController.MapDevNodeDisabledState(0, 0, 0), (bool?)false, "IN-T02: healthy node is enabled");

        // BC-CAP-01: 0xFFFFFFFF (-1) rate and BATTERY_CAPACITY_RELATIVE flag rejected.
        var negOneBuf = new byte[16];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(negOneBuf.AsSpan(12, 4), -1);
        AssertEqual(BatteryCapacityReader.ParseBatteryStatusRate(negOneBuf), (double?)null, "BC-CAP-01: 0xFFFFFFFF rejected");
        Assert(BatteryCapacityReader.IsRelativeCapacity(0x40000000u), "BC-CAP-01: relative flag detected");
        Assert(!BatteryCapacityReader.IsRelativeCapacity(0x80000000u), "BC-CAP-01: system battery flag is not relative");

        // KA-04: expiry effects run only when generation still matches and keep-awake remains inactive.
        Assert(KeepAwakeService.ShouldEmitExpiryEffects(3, 3, false), "KA-04: current inactive expiry emits effects");
        Assert(!KeepAwakeService.ShouldEmitExpiryEffects(3, 4, false), "KA-04: superseded generation skips effects");
        Assert(!KeepAwakeService.ShouldEmitExpiryEffects(3, 4, true), "KA-04: restarted session skips effects");
    }

    private static void VerifyBatch6AuditFixes()
    {
        // HWD-01 / HWD-04 / HWD-10: GammaRamp outcome classification distinguishes write failure from HDR mismatch.
        AssertEqual(GammaRamp.ClassifyApplyResult(0, 0, 0), GammaRampOutcome.NoDisplay, "HWD-04: 0 screens is NoDisplay");
        AssertEqual(GammaRamp.ClassifyApplyResult(2, 1, 1), GammaRampOutcome.WriteFailed, "HWD-04: 1 DC/Set failure is WriteFailed");
        AssertEqual(GammaRamp.ClassifyApplyResult(2, 0, 1), GammaRampOutcome.Unsupported, "HWD-01: readback mismatch is Unsupported");
        AssertEqual(GammaRamp.ClassifyApplyResult(2, 0, 2), GammaRampOutcome.Applied, "HWD-04: all verified is Applied");
        Assert(!string.Equals(
            EyeCareService.DescribeGammaFailure(GammaRampOutcome.WriteFailed),
            EyeCareService.DescribeGammaFailure(GammaRampOutcome.Unsupported),
            StringComparison.Ordinal), "HWD-10: write failure does not reuse HDR/ACM message");

        // DI-D7: NormalizeRates keeps 24 Hz and 25 Hz distinct while folding NTSC twins.
        var keptVideoRates = RefreshRateController.NormalizeRates([24u, 25u, 30u, 59u, 60u, 119u, 120u, 239u, 240u]);
        Assert(keptVideoRates.SequenceEqual([24u, 25u, 30u, 60u, 120u, 240u]),
            "DI-D7: 24/25 kept while NTSC twins folded");

        // DI-D5: batch DDC aggregation preserves failure when a later display succeeds.
        var (aggFail, aggErr) = ExternalBrightnessService.AggregateBatchWriteResult(anyFailure: true, firstError: "timeout");
        AssertEqual(aggFail, 0, "DI-D5: any failure yields failed aggregate");
        AssertEqual(aggErr, "timeout", "DI-D5: first failure message preserved");
        var (aggOk, okErr) = ExternalBrightnessService.AggregateBatchWriteResult(anyFailure: false, firstError: null);
        AssertEqual(aggOk, 1, "DI-D5: all success yields success aggregate");
        AssertEqual(okErr, (string?)null, "DI-D5: success has no error");

        // HWD-07: coarse 0..10 DDC range accepts nearest representable raw step (45% -> raw 4 -> 40%).
        Assert(ExternalMonitorBrightness.IsReadbackAccepted(45, 4, 0, 10), "HWD-07: coarse 0..10 accepts nearest raw step");
        Assert(!ExternalMonitorBrightness.IsReadbackAccepted(45, 2, 0, 10), "HWD-07: coarse 0..10 rejects distant step");
        Assert(ExternalMonitorBrightness.IsReadbackAccepted(50, 50, 0, 100), "HWD-07: 0..100 exact match accepted");
        Assert(!ExternalMonitorBrightness.IsReadbackAccepted(50, 45, 0, 100), "HWD-07: 0..100 5% error rejected");
    }

    private static void VerifyBatch7AuditFixes()
    {
        // CC2-03: tray schedule outcome formatting distinguishes Busy, Declined, and Failed.
        var busyText = BacklightScheduleService.FormatMenuOutcome(HardwareApplyOutcome.Busy, null);
        var declinedText = BacklightScheduleService.FormatMenuOutcome(HardwareApplyOutcome.Declined, null);
        var failedText = BacklightScheduleService.FormatMenuOutcome(HardwareApplyOutcome.Failed, "exit 1");
        Assert(!string.IsNullOrWhiteSpace(busyText) && !string.IsNullOrWhiteSpace(declinedText) && failedText.Contains("exit 1"),
            "CC2-03: schedule menu outcomes produce distinct non-empty text");
        Assert(!string.Equals(busyText, declinedText, StringComparison.Ordinal)
            && !string.Equals(busyText, failedText, StringComparison.Ordinal),
            "CC2-03: Busy text differs from Declined and Failed");

        // CC2-02 & DI-A1: timeouts map to Busy (unconfirmed), not deterministic rejection, and microphone single-flight rejects re-entry.
        var (dtsTimeoutOutcome, dtsTimeoutError) = AudioController.MapDtsWriteException(new TimeoutException());
        AssertEqual(dtsTimeoutOutcome, HardwareApplyOutcome.Busy, "CC2-02: DTS timeout maps to Busy");
        Assert(dtsTimeoutError is not null && !dtsTimeoutError.Contains("did not accept", StringComparison.OrdinalIgnoreCase)
            && !dtsTimeoutError.Contains("没有接受", StringComparison.Ordinal),
            "CC2-02: DTS timeout wording does not claim rejection");
        var (dtsFailOutcome, _) = AudioController.MapDtsWriteException(new InvalidOperationException("boom"));
        AssertEqual(dtsFailOutcome, HardwareApplyOutcome.Failed, "CC2-02: DTS non-timeout exception maps to Failed");

        var (micTimeoutOutcome, _) = AudioController.MapMicrophoneWriteException(new TimeoutException());
        AssertEqual(micTimeoutOutcome, HardwareApplyOutcome.Busy, "DI-A1: mic timeout maps to Busy");
        var (micFailOutcome, _) = AudioController.MapMicrophoneWriteException(new InvalidOperationException("boom"));
        AssertEqual(micFailOutcome, HardwareApplyOutcome.Failed, "DI-A1: mic non-timeout maps to Failed");

        Assert(AudioController.TryBeginMicrophoneWrite(), "DI-A1: first mic write acquires single-flight");
        try
        {
            Assert(!AudioController.TryBeginMicrophoneWrite(), "DI-A1: concurrent mic write rejected while active");
        }
        finally
        {
            AudioController.EndMicrophoneWrite();
        }
        Assert(AudioController.TryBeginMicrophoneWrite(), "DI-A1: mic single-flight released after end");
        AudioController.EndMicrophoneWrite();

        // HB-F09: stale background probe results dropped when active probe ID has advanced.
        Assert(MicrophoneSceneController.ShouldAcceptProbeResult(2, 2, MicrophoneBackendKind.None),
            "HB-F09: active probe accepted when cache empty");
        Assert(!MicrophoneSceneController.ShouldAcceptProbeResult(1, 2, MicrophoneBackendKind.None),
            "HB-F09: stale probe rejected");
        Assert(MicrophoneSceneController.ShouldAcceptProbeResult(0, 2, MicrophoneBackendKind.None),
            "HB-F09: direct probe (0) accepted when cache empty");
        Assert(!MicrophoneSceneController.ShouldAcceptProbeResult(2, 2, MicrophoneBackendKind.RealtekCom),
            "HB-F09: probe rejected when cache already populated");

        // HB-F10: Elevoc non-radio states do not parse to a scene.
        Assert(!SenaryElevocRpc.TryParseMode("{\"Content\":{\"mode\":\"special\"}}", out _),
            "HB-F10: Elevoc special mode is not a radio scene");
        Assert(!SenaryElevocRpc.TryParseMode("{\"Content\":{\"mode\":\"voiceid\"}}", out _),
            "HB-F10: Elevoc voiceid mode is not a radio scene");

        // HB-F11: self-test backend reconciliation keeps cache consistent with Read/Write.
        AssertEqual(MicrophoneSceneController.ReconcileSelfTestBackend(
                MicrophoneBackendKind.ForteMediaRpc, MicrophoneBackendKind.None, out var keepFlag),
            MicrophoneBackendKind.ForteMediaRpc, "HB-F11: failed re-probe keeps cached backend");
        Assert(!keepFlag, "HB-F11: failed re-probe does not replace cache");
        AssertEqual(MicrophoneSceneController.ReconcileSelfTestBackend(
                MicrophoneBackendKind.ForteMediaRpc, MicrophoneBackendKind.RealtekCom, out var replaceFlag),
            MicrophoneBackendKind.RealtekCom, "HB-F11: new backend replaces cached backend");
        Assert(replaceFlag, "HB-F11: new backend marks cache replacement");
        AssertEqual(MicrophoneSceneController.ReconcileSelfTestBackend(
                MicrophoneBackendKind.RealtekCom, MicrophoneBackendKind.RealtekCom, out var sameFlag),
            MicrophoneBackendKind.RealtekCom, "HB-F11: matching backend stays same");
        Assert(!sameFlag, "HB-F11: matching backend does not churn cache");

        // HB-F14: Histen + Awinic write rolls back Histen when Awinic fails, or logs partial commit.
        var histenWrites = new List<int>();
        var awinicWrites = new List<int>();
        var logs = new List<string>();
        var rollbackThrew = false;
        try
        {
            SpeakerEffectController.WriteHistenWithAwinic(
                previousHisten: 1, value: 3, syncAwinic: true,
                writeHisten: histenWrites.Add,
                writeAwinic: _ => throw new InvalidOperationException("awinic fail"),
                logError: logs.Add);
        }
        catch (PrivilegedCommandException) { rollbackThrew = true; }
        Assert(rollbackThrew, "HB-F14: Awinic failure throws PrivilegedCommandException");
        Assert(histenWrites.SequenceEqual([3, 1]), "HB-F14: Histen rolled back to previous value 1");
        Assert(logs.Any(l => l.Contains("rolled back", StringComparison.OrdinalIgnoreCase)),
            "HB-F14: rollback logged");

        histenWrites.Clear();
        logs.Clear();
        var partialThrew = false;
        try
        {
            SpeakerEffectController.WriteHistenWithAwinic(
                previousHisten: null, value: 3, syncAwinic: true,
                writeHisten: histenWrites.Add,
                writeAwinic: _ => throw new InvalidOperationException("awinic fail"),
                logError: logs.Add);
        }
        catch (PrivilegedCommandException) { partialThrew = true; }
        Assert(partialThrew && histenWrites.SequenceEqual([3]), "HB-F14: no previous value skips rollback");
        Assert(logs.Any(l => l.Contains("partial commit", StringComparison.OrdinalIgnoreCase)),
            "HB-F14: partial commit logged");

        histenWrites.Clear();
        awinicWrites.Clear();
        SpeakerEffectController.WriteHistenWithAwinic(
            previousHisten: 1, value: 2, syncAwinic: true,
            writeHisten: histenWrites.Add,
            writeAwinic: awinicWrites.Add,
            logError: logs.Add);
        Assert(histenWrites.SequenceEqual([2]) && awinicWrites.SequenceEqual([2]),
            "HB-F14: success writes both keys once");

        // HB-F15: RecordConfirmedProfile restores availability after NotReady/Stopped.
        var stateField = typeof(DtsAudioRpc).GetField("_state", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        var previousDtsState = stateField.GetValue(null);
        var eventCount = 0;
        Action dtsHandler = () => eventCount++;
        DtsAudioRpc.BackendResolved += dtsHandler;
        try
        {
            var notReady = DtsAudioRpc.ApplyProbeOutcome(
                new DtsAvailabilityState(false, true, false, AudioProfile.Music, "ready", 0),
                DtsProbeOutcome.NotReady, "not ready", null, 1000);
            Assert(!notReady.Available, "HB-F15: NotReady clears Available");
            stateField.SetValue(null, notReady);
            DtsAudioRpc.RecordConfirmedProfile(AudioProfile.Movie);
            Assert(DtsAudioRpc.IsConfirmedAvailable, "HB-F15: RecordConfirmedProfile restores Available");
            AssertEqual(DtsAudioRpc.CachedProfile, (AudioProfile?)AudioProfile.Movie,
                "HB-F15: RecordConfirmedProfile stores new profile");
            AssertEqual(eventCount, 1, "HB-F15: NotReady -> confirmed transition raises BackendResolved once");
            DtsAudioRpc.RecordConfirmedProfile(AudioProfile.Game);
            AssertEqual(eventCount, 1, "HB-F15: already-available update does not re-raise BackendResolved");
        }
        finally
        {
            DtsAudioRpc.BackendResolved -= dtsHandler;
            stateField.SetValue(null, previousDtsState);
        }

        // SV-F05: associated ICC name on success branch passes OEM whitelist.
        AssertEqual(HardwareSelfTestService.FormatAssociatedIccForReport(null), "none", "SV-F05: null ICC -> none");
        AssertEqual(HardwareSelfTestService.FormatAssociatedIccForReport("HonorNative.icc"), "HonorNative.icc",
            "SV-F05: OEM ICC allowed");
        AssertEqual(HardwareSelfTestService.FormatAssociatedIccForReport(@"C:\Windows\System32\spool\drivers\color\John_Doe_SN123456.icc"),
            "custom (name redacted)", "SV-F05: personal ICC redacted");

        // SV-F06: hung probe times out cleanly without throwing.
        using var hangGate = new ManualResetEventSlim(false);
        try
        {
            var _ = HardwareSelfTestService.SafeCallWithTimeout(() =>
            {
                hangGate.Wait(TimeSpan.FromSeconds(2));
                return 42;
            }, TimeSpan.FromMilliseconds(100), out var timedOut, out var probeErr);
            Assert(timedOut && probeErr == "probe timed out", "SV-F06: hung probe reports timeout");
        }
        finally
        {
            hangGate.Set();
        }

        // SV-F07: atomic report write leaves no temp file (generation 0 skips when active generation != 0).
        var stDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "HonorSelfTest_" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(stDir);
        try
        {
            var stPath = System.IO.Path.Combine(stDir, "report.txt");
            HardwareSelfTestService.WriteReportAtomically(stPath, "stale", generation: -1);
            Assert(!System.IO.File.Exists(stPath), "SV-F07: stale generation does not overwrite report");
            HardwareSelfTestService.WriteReportAtomically(stPath, "current", generation: 0);
            AssertEqual(System.IO.File.ReadAllText(stPath), "current", "SV-F07: current generation writes report");
            AssertEqual(System.IO.Directory.GetFiles(stDir, "*.tmp").Length, 0, "SV-F07: temp file cleaned up");
        }
        finally
        {
            try { System.IO.Directory.Delete(stDir, recursive: true); } catch { }
        }

        // SV-F02: only confirmed absent (queryOk=true, null) or Stopped counts as settled stopped.
        Assert(HonorServicesController.IsServiceSettledStopped(queryOk: true, null), "SV-F02: absent service is settled stopped");
        Assert(HonorServicesController.IsServiceSettledStopped(queryOk: true, System.ServiceProcess.ServiceControllerStatus.Stopped),
            "SV-F02: Stopped is settled stopped");
        Assert(!HonorServicesController.IsServiceSettledStopped(queryOk: false, null),
            "SV-F02: SCM query error is not settled stopped");
        Assert(!HonorServicesController.IsServiceSettledStopped(queryOk: true, System.ServiceProcess.ServiceControllerStatus.StopPending),
            "SV-F02: StopPending is not settled stopped");
        Assert(!HonorServicesController.IsServiceSettledStopped(queryOk: true, System.ServiceProcess.ServiceControllerStatus.Running),
            "SV-F02: Running is not settled stopped");

        // SV-F08: WallpaperSync respects requireEnabled gate inside lock.
        Assert(!WallpaperSync.ShouldApplyWallpaper(requireEnabled: true, syncEnabled: false),
            "SV-F08: disabled sync skips required apply");
        Assert(WallpaperSync.ShouldApplyWallpaper(requireEnabled: true, syncEnabled: true),
            "SV-F08: enabled sync permits apply");
        Assert(WallpaperSync.ShouldApplyWallpaper(requireEnabled: false, syncEnabled: false),
            "SV-F08: explicit unchecked call still permitted");

        // SV-F10: fallback PID matching rejects recycled PIDs.
        var t0 = new DateTime(2026, 12, 27, 10, 0, 0, DateTimeKind.Utc);
        var pidMap = new Dictionary<int, DateTime?> { [100] = t0, [200] = null };
        var roots = new[] { @"C:\Program Files\HONOR\QAX" };
        var names = new[] { "QaxEngManager" };
        Assert(HonorServicesController.IsFallbackPidMatch(100, t0, "other", null, pidMap, names, roots),
            "SV-F10: exact PID + start time matches");
        Assert(!HonorServicesController.IsFallbackPidMatch(100, t0.AddSeconds(5), "QaxEngManager", null, pidMap, names, roots),
            "SV-F10: mismatched start time rejects recycled PID even with same name");
        Assert(!HonorServicesController.IsFallbackPidMatch(200, t0, "notepad", @"C:\Windows\notepad.exe", pidMap, names, roots),
            "SV-F10: unreadable captured start time rejects unrelated process");
        Assert(HonorServicesController.IsFallbackPidMatch(200, null, "QaxEngManager", null, pidMap, names, roots),
            "SV-F10: unreadable start time matches known QiAnXin name");
        Assert(HonorServicesController.IsFallbackPidMatch(200, null, "engine", @"C:\Program Files\HONOR\QAX\engine.exe", pidMap, names, roots),
            "SV-F10: unreadable start time matches path under root");
        Assert(!HonorServicesController.IsFallbackPidMatch(999, t0, "QaxEngManager", null, pidMap, names, roots),
            "SV-F10: unknown PID rejected");
    }

    private static void VerifyBatch8AuditFixes()
    {
        // CC2-01: distinct messages for cancelled (not picked up) vs genuinely unconfirmed commands.
        Assert(!string.Equals(
                PrivilegedHardware.NotPickedUpCommandMessage(),
                PrivilegedHardware.UnconfirmedCommandMessage(),
                StringComparison.Ordinal),
            "CC2-01: not-picked-up wording differs from unconfirmed wording");

        // PH-03: EvaluateTaskReadiness rejects disabled, non-elevated, wrong logon type, and cross-account tasks.
        AssertEqual(PrivilegedHardware.EvaluateTaskReadiness(true, true, true, 3, 1, "S-1-5-21-1-1000", "S-1-5-21-1-1000", @"PC\User"),
            PrivilegedTaskState.Ready, "PH-03: matching SID/elevated/interactive/enabled is Ready");
        AssertEqual(PrivilegedHardware.EvaluateTaskReadiness(true, true, false, 3, 1, "S-1-5-21-1-1000", "S-1-5-21-1-1000", @"PC\User"),
            PrivilegedTaskState.Disabled, "PH-03: disabled task rejected");
        AssertEqual(PrivilegedHardware.EvaluateTaskReadiness(true, true, true, 3, 0, "S-1-5-21-1-1000", "S-1-5-21-1-1000", @"PC\User"),
            PrivilegedTaskState.NotElevated, "PH-03: non-highest RunLevel rejected");
        AssertEqual(PrivilegedHardware.EvaluateTaskReadiness(true, true, true, 2, 1, "S-1-5-21-1-1000", "S-1-5-21-1-1000", @"PC\User"),
            PrivilegedTaskState.PrincipalMismatch, "PH-03: non-interactive LogonType rejected");
        AssertEqual(PrivilegedHardware.EvaluateTaskReadiness(true, true, true, 3, 1, "S-1-5-21-1-2000", "S-1-5-21-1-1000", @"PC\User"),
            PrivilegedTaskState.PrincipalMismatch, "PH-03: different SID rejected");
        AssertEqual(PrivilegedHardware.EvaluateTaskReadiness(true, true, true, 3, 1, @"OTHER\Admin", "S-1-5-21-1-1000", @"PC\User"),
            PrivilegedTaskState.PrincipalMismatch, "PH-03: different domain\\user rejected");
        AssertEqual(PrivilegedHardware.EvaluateTaskReadiness(true, true, true, 3, 1, "User", "S-1-5-21-1-1000", @"PC\User"),
            PrivilegedTaskState.PrincipalMismatch, "PH-03: unresolved bare username rejected instead of leaf-name match");
        Assert(PrivilegedHardware.IsSamePrincipal("User", "S-1-5-21-1-1000", @"PC\User", _ => "S-1-5-21-1-1000"),
            "PH-03: bare username matching current SID via resolver accepted");
        Assert(!PrivilegedHardware.IsSamePrincipal("Administrator", "S-1-5-21-1-1000", @"CORP\Administrator", _ => "S-1-5-21-1-500"),
            "PH-03: bare username resolving to different SID rejected");

        // PH-07: RunAppliedCallbackSafely isolates callback exceptions without rethrowing.
        Exception? logged = null;
        HardwareCommand.RunAppliedCallbackSafely(
            () => throw new InvalidOperationException("post-apply boom"),
            ex => logged = ex);
        Assert(logged is InvalidOperationException, "PH-07: callback exception logged and contained");

        // CSB-04 / HWT-F07: ShouldRevokeRecordedAce only deletes the exact recorded SID.
        Assert(HonorAcpiDirect.ShouldRevokeRecordedAce("S-1-5-21-1-1000", "S-1-5-21-1-1000"),
            "CSB-04/HWT-F07: recorded SID matches for cross-account revoke");
        Assert(!HonorAcpiDirect.ShouldRevokeRecordedAce(null, "S-1-5-21-1-1000"),
            "HWT-F07: missing recorded SID preserves pre-existing ACE");
        Assert(!HonorAcpiDirect.ShouldRevokeRecordedAce("S-1-5-21-1-1000", "S-1-5-21-1-2000"),
            "CSB-04: other account SID is never removed");

        // CSB-05: service restore StartType whitelist allows only Auto (2) and Demand (3).
        Assert(HonorServicesController.IsAllowedRestoreStartType(2), "CSB-05: Auto (2) allowed");
        Assert(HonorServicesController.IsAllowedRestoreStartType(3), "CSB-05: Demand (3) allowed");
        Assert(!HonorServicesController.IsAllowedRestoreStartType(0), "CSB-05: Boot (0) rejected");
        Assert(!HonorServicesController.IsAllowedRestoreStartType(1), "CSB-05: System (1) rejected");
        Assert(!HonorServicesController.IsAllowedRestoreStartType(4), "CSB-05: Disabled (4) rejected");
        AssertEqual(HonorServicesController.RestoredStartType(true, 1, 4, true), (uint?)null,
            "CSB-05: tampered saved StartType rejected for helper-owned service");
    }

    private static void VerifyPostAuditReviewFixes()
    {
        // AreAllComponentsAnswered ignores catalog-only placeholders (CurrentVersion == "0" or empty).
        var catalogMix = new[]
        {
            new DriverComponent(23, "bios", "BIOS", "1.0", "BIOS"),
            new DriverComponent(10, "gpu", "GPU", "2.0", "DRV"),
            new DriverComponent(30, "npu", "NPU", "0", "DRV"),
            new DriverComponent(31, "nfc", "NFC", "", "DRV")
        };
        Assert(DriverUpdateService.AreAllComponentsAnswered(
                catalogMix, DriverUpdateService.CollectAnsweredComponentIds([10, 23])),
            "Post-audit: absent catalog placeholders do not mark check incomplete");
        Assert(!DriverUpdateService.AreAllComponentsAnswered(
                catalogMix, DriverUpdateService.CollectAnsweredComponentIds([10])),
            "Post-audit: missing installed component still marks check incomplete");

        // ReconcileSelfTestBackend does not downgrade a higher-priority cached backend.
        AssertEqual(MicrophoneSceneController.ReconcileSelfTestBackend(
                MicrophoneBackendKind.RealtekCom, MicrophoneBackendKind.ForteMediaRpc, out var downgradeFlag),
            MicrophoneBackendKind.RealtekCom, "Post-audit: cached RealtekCom is not downgraded to ForteMediaRpc");
        Assert(!downgradeFlag, "Post-audit: rejected downgrade does not churn cache");

        // DriverArchive.EnsureNoReparsePoints accepts legitimate filenames starting with "..".
        var tempRoot = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "HonorArchiveDotDot_" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(tempRoot);
        try
        {
            DriverArchive.EnsureNoReparsePoints(tempRoot, System.IO.Path.Combine(tempRoot, "..notes.txt"));
        }
        finally
        {
            if (System.IO.Directory.Exists(tempRoot))
                System.IO.Directory.Delete(tempRoot, recursive: true);
        }

        // HardwareSelfTestService.WriteReportAtomically cleans up .tmp when target is a directory (move failure).
        var reportTempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "HonorReportTmp_" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(reportTempDir);
        try
        {
            var targetIsDir = System.IO.Path.Combine(reportTempDir, "hardware-self-test.txt");
            System.IO.Directory.CreateDirectory(targetIsDir);
            var activeGenField = typeof(HardwareSelfTestService).GetField("_activeGeneration",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
            var currentGen = (int)activeGenField.GetValue(null)!;
            var threw = false;
            try { HardwareSelfTestService.WriteReportAtomically(targetIsDir, "hello", currentGen); }
            catch (Exception) { threw = true; }
            Assert(threw, "Post-audit: WriteReportAtomically throws when move fails");
            AssertEqual(System.IO.Directory.GetFiles(reportTempDir, "*.tmp").Length, 0,
                "Post-audit: WriteReportAtomically cleans up .tmp on failure");
        }
        finally
        {
            if (System.IO.Directory.Exists(reportTempDir))
                System.IO.Directory.Delete(reportTempDir, recursive: true);
        }
    }

    private static void VerifyCallNoiseReductionBackends()
    {
        // Request builders match SenaryInterface.dll wire schema.
        var checkReq = CallNoiseReductionController.BuildCheckDeviceSupportRequest("{ep-1}");
        Assert(checkReq.Contains("\"request\":\"CheckDeviceSupport\"", StringComparison.Ordinal)
               && checkReq.Contains("\"endpoint\":\"{ep-1}\"", StringComparison.Ordinal),
            "CheckDeviceSupport request shape");

        var globalReq = CallNoiseReductionController.BuildGetGlobalFunctionsRequest();
        Assert(globalReq.Contains("\"request\":\"GetFunctions\"", StringComparison.Ordinal),
            "GetFunctions request shape");

        var typeReq = CallNoiseReductionController.BuildGetDeviceTypeRequest("{ep-1}");
        Assert(typeReq.Contains("\"request\":\"GetDeviceType\"", StringComparison.Ordinal)
               && typeReq.Contains("\"endpoint\":\"{ep-1}\"", StringComparison.Ordinal),
            "GetDeviceType request shape");

        var getReq = CallNoiseReductionController.BuildGetDownlinkModeRequest("{ep-1}");
        Assert(getReq.Contains("\"request\":\"GetMode\"", StringComparison.Ordinal)
               && getReq.Contains("\"link\":\"app_downlink\"", StringComparison.Ordinal)
               && getReq.Contains("\"endpoint\":\"{ep-1}\"", StringComparison.Ordinal),
            "GetMode app_downlink request shape");

        var setOnReq = CallNoiseReductionController.BuildSetDownlinkModeRequest("{ep-1}", true);
        Assert(setOnReq.Contains("\"request\":\"SetMode\"", StringComparison.Ordinal)
               && setOnReq.Contains("\"link\":\"downlink\"", StringComparison.Ordinal)
               && setOnReq.Contains("\"mode\":\"enable\"", StringComparison.Ordinal)
               && setOnReq.Contains("\"CALLER\":\"SDK\"", StringComparison.Ordinal)
               && setOnReq.Contains("\"endpoint\":\"{ep-1}\"", StringComparison.Ordinal),
            "SetMode downlink enable request shape");

        var setOffReq = CallNoiseReductionController.BuildSetDownlinkModeRequest("{ep-1}", false);
        Assert(setOffReq.Contains("\"mode\":\"disable\"", StringComparison.Ordinal),
            "SetMode downlink disable request shape");

        // CheckDeviceSupport strictly requires JSON boolean Content.is_supported.
        Assert(CallNoiseReductionController.TryParseDeviceSupported("{\"Content\":{\"is_supported\":true}}", out var supTrue) && supTrue,
            "is_supported=true parses true");
        Assert(CallNoiseReductionController.TryParseDeviceSupported("{\"Content\":{\"is_supported\":false}}", out var supFalse) && !supFalse,
            "is_supported=false parses false");
        Assert(!CallNoiseReductionController.TryParseDeviceSupported("{\"Content\":{\"is_supported\":1}}", out _),
            "numeric is_supported rejected (matches nlohmann boolean check)");
        Assert(!CallNoiseReductionController.TryParseDeviceSupported("{\"Content\":{\"is_supported\":\"true\"}}", out _),
            "string is_supported rejected");
        Assert(!CallNoiseReductionController.TryParseDeviceSupported("{\"Content\":{}}", out _),
            "missing is_supported rejected");
        Assert(!CallNoiseReductionController.TryParseDeviceSupported("not-json", out _),
            "malformed CheckDeviceSupport JSON rejected");

        // Downlink function list distinguishes explicit absence from missing/empty fallback cases.
        AssertEqual(
            CallNoiseReductionController.ParseSupportsDownlink("{\"Content\":{\"supported_functions\":[\"uplink\",\"downlink\"]}}"),
            DownlinkSupportQuery.ContainsDownlink, "supported_functions containing downlink");
        AssertEqual(
            CallNoiseReductionController.ParseSupportsDownlink("{\"Content\":{\"supported_functions\":[\"DOWNLINK\"]}}"),
            DownlinkSupportQuery.ContainsDownlink, "supported_functions downlink case-insensitive");
        AssertEqual(
            CallNoiseReductionController.ParseSupportsDownlink("{\"Content\":{\"supported_functions\":[\"uplink\"]}}"),
            DownlinkSupportQuery.ExplicitlyAbsent, "non-empty supported_functions without downlink is explicitly absent");
        AssertEqual(
            CallNoiseReductionController.ParseSupportsDownlink("{\"Content\":{\"supported_functions\":[]}}"),
            DownlinkSupportQuery.MissingOrEmpty, "empty supported_functions allows conditional fallback");
        AssertEqual(
            CallNoiseReductionController.ParseSupportsDownlink("{\"Content\":{}}"),
            DownlinkSupportQuery.MissingOrEmpty, "missing supported_functions allows conditional fallback");
        AssertEqual(
            CallNoiseReductionController.ParseSupportsDownlink("bad"),
            DownlinkSupportQuery.MissingOrEmpty, "invalid JSON yields MissingOrEmpty");
        Assert(!CallNoiseReductionController.TryParseSupportsDownlink("bad", out _),
            "TryParseSupportsDownlink rejects malformed JSON");
        Assert(!CallNoiseReductionController.TryParseSupportsDownlink("   ", out _),
            "TryParseSupportsDownlink rejects blank payload");
        Assert(CallNoiseReductionController.TryParseSupportsDownlink("{\"Content\":{\"supported_functions\":[]}}", out var emptyDl)
               && emptyDl == DownlinkSupportQuery.MissingOrEmpty,
            "TryParseSupportsDownlink accepts valid empty list");
        Assert(CallNoiseReductionController.TryParseSupportsDownlink("{\"Content\":{}}", out var missingDl)
               && missingDl == DownlinkSupportQuery.MissingOrEmpty,
            "TryParseSupportsDownlink accepts valid missing supported_functions");

        // Connection type parsing and conditional global fallback guard.
        AssertEqual(
            CallNoiseReductionController.TryParseConnectionType("{\"Content\":{\"connection_type\":\"3.5mm\"}}"),
            "3.5mm", "connection_type 3.5mm parsed");
        Assert(CallNoiseReductionController.TryParseConnectionType("{\"Content\":{\"connection_type\":2}}") is null,
            "non-string connection_type rejected");
        Assert(CallNoiseReductionController.TryParseConnectionTypePayload("{\"Content\":{}}", out var absentType) && absentType is null,
            "missing connection_type parses as valid null");
        Assert(CallNoiseReductionController.TryParseConnectionTypePayload("{\"Content\":{\"connection_type\":null}}", out var nullFieldType) && nullFieldType is null,
            "explicit null connection_type parses as valid null");
        Assert(!CallNoiseReductionController.TryParseConnectionTypePayload("{\"Content\":{\"connection_type\":2}}", out _),
            "non-string connection_type payload rejected");
        Assert(!CallNoiseReductionController.TryParseConnectionTypePayload("{\"Content\":[]}", out _),
            "non-object Content rejected for connection_type");

        // Non-object valid JSON roots (null, [], 42, "str") must return false instead of throwing InvalidOperationException.
        foreach (var nonObjectJson in new[] { "null", "[]", "42", "\"text\"", "true" })
        {
            Assert(!CallNoiseReductionController.TryParseDeviceSupported(nonObjectJson, out _),
                $"CheckDeviceSupport rejects non-object JSON root {nonObjectJson}");
            Assert(!CallNoiseReductionController.TryParseSupportsDownlink(nonObjectJson, out _),
                $"TryParseSupportsDownlink rejects non-object JSON root {nonObjectJson}");
            Assert(!CallNoiseReductionController.TryParseConnectionTypePayload(nonObjectJson, out _),
                $"TryParseConnectionTypePayload rejects non-object JSON root {nonObjectJson}");
            Assert(CallNoiseReductionController.TryParseConnectionType(nonObjectJson) is null,
                $"TryParseConnectionType returns null for non-object JSON root {nonObjectJson}");
            Assert(!CallNoiseReductionController.TryParseDownlinkEnabled(nonObjectJson, out _),
                $"TryParseDownlinkEnabled rejects non-object JSON root {nonObjectJson}");
        }
        Assert(CallNoiseReductionController.ShouldFallbackToGlobalFunctions(DownlinkSupportQuery.MissingOrEmpty, null),
            "fallback allowed when empty and type absent");
        Assert(CallNoiseReductionController.ShouldFallbackToGlobalFunctions(DownlinkSupportQuery.MissingOrEmpty, "unknown"),
            "fallback allowed when empty and type unknown");
        Assert(CallNoiseReductionController.ShouldFallbackToGlobalFunctions(DownlinkSupportQuery.MissingOrEmpty, "3.5mm"),
            "fallback allowed when empty and type 3.5mm");
        Assert(!CallNoiseReductionController.ShouldFallbackToGlobalFunctions(DownlinkSupportQuery.MissingOrEmpty, "bluetooth"),
            "fallback blocked for bluetooth endpoint");
        Assert(!CallNoiseReductionController.ShouldFallbackToGlobalFunctions(DownlinkSupportQuery.MissingOrEmpty, "usb"),
            "fallback blocked for usb endpoint");
        Assert(!CallNoiseReductionController.ShouldFallbackToGlobalFunctions(DownlinkSupportQuery.ExplicitlyAbsent, "3.5mm"),
            "fallback blocked when endpoint explicitly omits downlink");
        Assert(!CallNoiseReductionController.ShouldFallbackToGlobalFunctions(DownlinkSupportQuery.ContainsDownlink, null),
            "fallback unnecessary when downlink already present");

        // ResolveSenaryDownlinkSupport handles legacy GetFunctionsByEndpoint RPC failures
        // identically to empty endpoint lists without exposing USB/Bluetooth to global fallback.
        var typeCalls = 0;
        var globalCalls = 0;
        Assert(CallNoiseReductionController.ResolveSenaryDownlinkSupport(
                false, null, () => { typeCalls++; return "3.5mm"; },
                () => { globalCalls++; return DownlinkSupportQuery.ContainsDownlink; }, out var failEpRes)
               && failEpRes == DownlinkSupportQuery.MissingOrEmpty
               && typeCalls == 1 && globalCalls == 1,
            "failed GetFunctionsByEndpoint falls back on 3.5mm");

        typeCalls = 0; globalCalls = 0;
        Assert(CallNoiseReductionController.ResolveSenaryDownlinkSupport(
                false, null, () => { typeCalls++; return null; },
                () => { globalCalls++; return DownlinkSupportQuery.ContainsDownlink; }, out _)
               && typeCalls == 1 && globalCalls == 1,
            "failed GetFunctionsByEndpoint and failed GetDeviceType still falls back");

        typeCalls = 0; globalCalls = 0;
        Assert(!CallNoiseReductionController.ResolveSenaryDownlinkSupport(
                false, null, () => { typeCalls++; return "unknown"; },
                () => { globalCalls++; return DownlinkSupportQuery.ExplicitlyAbsent; }, out _)
               && typeCalls == 1 && globalCalls == 1,
            "failed GetFunctionsByEndpoint returns false when global lacks downlink");

        typeCalls = 0; globalCalls = 0;
        Assert(!CallNoiseReductionController.ResolveSenaryDownlinkSupport(
                false, null, () => { typeCalls++; return "usb"; },
                () => { globalCalls++; return DownlinkSupportQuery.ContainsDownlink; }, out _)
               && typeCalls == 1 && globalCalls == 0,
            "failed GetFunctionsByEndpoint still blocks global fallback for usb");

        typeCalls = 0; globalCalls = 0;
        Assert(!CallNoiseReductionController.ResolveSenaryDownlinkSupport(
                false, null, () => { typeCalls++; return "bluetooth"; },
                () => { globalCalls++; return DownlinkSupportQuery.ContainsDownlink; }, out _)
               && typeCalls == 1 && globalCalls == 0,
            "failed GetFunctionsByEndpoint still blocks global fallback for bluetooth");

        typeCalls = 0; globalCalls = 0;
        Assert(!CallNoiseReductionController.ResolveSenaryDownlinkSupport(
                true, "{\"Content\":{\"supported_functions\":[\"uplink\"]}}",
                () => { typeCalls++; return "3.5mm"; },
                () => { globalCalls++; return DownlinkSupportQuery.ContainsDownlink; }, out var absRes)
               && absRes == DownlinkSupportQuery.ExplicitlyAbsent
               && typeCalls == 0 && globalCalls == 0,
            "explicit endpoint absence skips GetDeviceType and global fallback");

        typeCalls = 0; globalCalls = 0;
        Assert(CallNoiseReductionController.ResolveSenaryDownlinkSupport(
                true, "{\"Content\":{\"supported_functions\":[\"uplink\",\"downlink\"]}}",
                () => { typeCalls++; return "usb"; },
                () => { globalCalls++; return DownlinkSupportQuery.ExplicitlyAbsent; }, out var hitRes)
               && hitRes == DownlinkSupportQuery.ContainsDownlink
               && typeCalls == 0 && globalCalls == 0,
            "explicit endpoint downlink skips extra RPC calls");

        typeCalls = 0; globalCalls = 0;
        Assert(CallNoiseReductionController.ResolveSenaryDownlinkSupport(
                true, "{\"Content\":{\"supported_functions\":[]}}",
                () => { typeCalls++; return "3.5mm"; },
                () => { globalCalls++; return DownlinkSupportQuery.ContainsDownlink; }, out _)
               && typeCalls == 1 && globalCalls == 1,
            "empty endpoint list falls back on 3.5mm");

        // Downlink mode parser accepts enable plus known disabled/unset legacy driver values,
        // while rejecting uplink mode names and unexpected error strings.
        Assert(CallNoiseReductionController.TryParseDownlinkEnabled("{\"Content\":{\"mode\":\"enable\"}}", out var dlOn) && dlOn,
            "downlink enable parsed true");
        Assert(CallNoiseReductionController.TryParseDownlinkEnabled("{\"Content\":{\"mode\":\"ENABLE\"}}", out var dlOnUpper) && dlOnUpper,
            "downlink ENABLE parsed true");
        Assert(CallNoiseReductionController.TryParseDownlinkEnabled("{\"Content\":{\"mode\":\"disable\"}}", out var dlOff) && !dlOff,
            "downlink disable parsed false");
        Assert(CallNoiseReductionController.TryParseDownlinkEnabled("{\"Content\":{\"mode\":\"Disable\"}}", out var dlOffMix) && !dlOffMix,
            "downlink Disable parsed false");
        Assert(CallNoiseReductionController.TryParseDownlinkEnabled("{\"Content\":{\"mode\":\"\"}}", out var dlEmpty) && !dlEmpty,
            "empty downlink mode parsed false");
        Assert(CallNoiseReductionController.TryParseDownlinkEnabled("{\"Content\":{\"mode\":\"   \"}}", out var dlSpace) && !dlSpace,
            "whitespace downlink mode parsed false");
        Assert(CallNoiseReductionController.TryParseDownlinkEnabled("{\"Content\":{\"mode\":\"off\"}}", out var dlWordOff) && !dlWordOff,
            "off downlink mode parsed false");
        Assert(CallNoiseReductionController.TryParseDownlinkEnabled("{\"Content\":{\"mode\":\"default\"}}", out var dlDefault) && !dlDefault,
            "default downlink mode parsed false");
        Assert(CallNoiseReductionController.TryParseDownlinkEnabled("{\"Content\":{\"mode\":\"none\"}}", out var dlNone) && !dlNone,
            "none downlink mode parsed false");
        Assert(CallNoiseReductionController.TryParseDownlinkEnabled("{\"Content\":{\"mode\":\"close\"}}", out var dlClose) && !dlClose,
            "close downlink mode parsed false");
        Assert(!CallNoiseReductionController.TryParseDownlinkEnabled("{\"Content\":{\"mode\":\"private\"}}", out _),
            "uplink mode name rejected for downlink");
        Assert(!CallNoiseReductionController.TryParseDownlinkEnabled("{\"Content\":{\"mode\":\"error\"}}", out _),
            "error string rejected for downlink");
        Assert(!CallNoiseReductionController.TryParseDownlinkEnabled("{\"Content\":{}}", out _),
            "missing mode rejected");
        Assert(!CallNoiseReductionController.TryParseDownlinkEnabled("bad", out _),
            "malformed mode JSON rejected");

        // Multi-endpoint write policies match PC Manager: Realtek fails fast if default fails
        // and treats secondary failures as warnings; Senary succeeds if at least one applied.
        AssertEqual(
            CallNoiseReductionController.EvaluateRealtekWriteOutcome(defaultFailed: true, appliedCount: 1, failedCount: 1),
            CallNoiseReductionWriteStatus.Failed, "Realtek default failure fails call");
        AssertEqual(
            CallNoiseReductionController.EvaluateRealtekWriteOutcome(defaultFailed: false, appliedCount: 1, failedCount: 1),
            CallNoiseReductionWriteStatus.Applied, "Realtek secondary failure still returns Applied");
        AssertEqual(
            CallNoiseReductionController.EvaluateRealtekWriteOutcome(defaultFailed: false, appliedCount: 0, failedCount: 1),
            CallNoiseReductionWriteStatus.Failed, "Realtek all secondary failed returns Failed");
        AssertEqual(
            CallNoiseReductionController.EvaluateRealtekWriteOutcome(defaultFailed: false, appliedCount: 0, failedCount: 0),
            CallNoiseReductionWriteStatus.Unsupported, "Realtek no supported endpoints returns Unsupported");
        AssertEqual(
            CallNoiseReductionController.EvaluateSenaryWriteOutcome(appliedCount: 1, failedCount: 1),
            CallNoiseReductionWriteStatus.Applied, "Senary partial success returns Applied");
        AssertEqual(
            CallNoiseReductionController.EvaluateSenaryWriteOutcome(appliedCount: 0, failedCount: 2),
            CallNoiseReductionWriteStatus.Failed, "Senary all failed returns Failed");
        AssertEqual(
            CallNoiseReductionController.EvaluateSenaryWriteOutcome(appliedCount: 0, failedCount: 0),
            CallNoiseReductionWriteStatus.Unsupported, "Senary no supported endpoints returns Unsupported");

        // PC Manager registry mirror only runs for Applied writes when the key already exists.
        Assert(CallNoiseReductionController.ShouldMirrorPcManagerCallNoiseStatus(true, CallNoiseReductionWriteStatus.Applied),
            "mirror allowed when PC Manager key exists and write applied");
        Assert(!CallNoiseReductionController.ShouldMirrorPcManagerCallNoiseStatus(false, CallNoiseReductionWriteStatus.Applied),
            "mirror skipped when PC Manager key absent");
        Assert(!CallNoiseReductionController.ShouldMirrorPcManagerCallNoiseStatus(true, CallNoiseReductionWriteStatus.Failed),
            "mirror skipped when write failed");
        Assert(!CallNoiseReductionController.ShouldMirrorPcManagerCallNoiseStatus(true, CallNoiseReductionWriteStatus.Unsupported),
            "mirror skipped when write unsupported");

        // Device-change hot-plug triggers on active render endpoints and multimedia or
        // communications render default switches.
        Assert(CallNoiseSyncService.ShouldTriggerForStateChange("{0.0.0.00000000}.{11111111-1111-1111-1111-111111111111}", CoreAudio.DeviceStateActive),
            "active render endpoint triggers call noise sync");
        Assert(!CallNoiseSyncService.ShouldTriggerForStateChange("{0.0.1.00000000}.{11111111-1111-1111-1111-111111111111}", CoreAudio.DeviceStateActive),
            "capture endpoint does not trigger call noise sync");
        Assert(!CallNoiseSyncService.ShouldTriggerForStateChange("{0.0.0.00000000}.{11111111-1111-1111-1111-111111111111}", 2),
            "disabled render endpoint does not trigger call noise sync");
        Assert(CallNoiseSyncService.ShouldTriggerForDefaultChange(CoreAudio.DataFlowRender, CoreAudio.RoleMultimedia, "{ep-1}"),
            "default multimedia render switch triggers sync");
        Assert(CallNoiseSyncService.ShouldTriggerForDefaultChange(CoreAudio.DataFlowRender, CoreAudio.RoleCommunications, "{ep-1}"),
            "default communications render switch triggers sync");
        Assert(!CallNoiseSyncService.ShouldTriggerForDefaultChange(CoreAudio.DataFlowCapture, CoreAudio.RoleMultimedia, "{ep-1}"),
            "default capture switch does not trigger sync");
        Assert(!CallNoiseSyncService.ShouldTriggerForDefaultChange(CoreAudio.DataFlowCapture, CoreAudio.RoleCommunications, "{ep-1}"),
            "default capture communications switch does not trigger sync");
        Assert(!CallNoiseSyncService.ShouldTriggerForDefaultChange(CoreAudio.DataFlowRender, CoreAudio.RoleConsole, "{ep-1}"),
            "console-only role switch does not trigger sync");
        Assert(!CallNoiseSyncService.ShouldTriggerForDefaultChange(CoreAudio.DataFlowRender, CoreAudio.RoleMultimedia, ""),
            "empty default endpoint id does not trigger sync");

        // CheckDeviceSupport distinguishes explicit false from RPC or JSON parse failures.
        AssertEqual(
            CallNoiseReductionController.ClassifyCheckDeviceSupport(false, null, 1722, out var checkRpcErr),
            SenaryEndpointSupportStatus.Failed, "CheckDeviceSupport RPC error classifies Failed");
        AssertEqual(checkRpcErr, 1722, "CheckDeviceSupport preserves RPC error status");
        AssertEqual(
            CallNoiseReductionController.ClassifyCheckDeviceSupport(true, "not-json", LocalRpcClient.RpcSuccess, out var checkParseErr),
            SenaryEndpointSupportStatus.Failed, "CheckDeviceSupport malformed JSON classifies Failed");
        AssertEqual(checkParseErr, LocalRpcClient.RpcSuccess, "CheckDeviceSupport parse failure keeps RpcSuccess");
        AssertEqual(
            CallNoiseReductionController.ClassifyCheckDeviceSupport(true, "{\"Content\":{\"is_supported\":1}}", LocalRpcClient.RpcSuccess, out _),
            SenaryEndpointSupportStatus.Failed, "CheckDeviceSupport non-boolean field classifies Failed");
        AssertEqual(
            CallNoiseReductionController.ClassifyCheckDeviceSupport(true, "{\"Content\":{\"is_supported\":false}}", LocalRpcClient.RpcSuccess, out _),
            SenaryEndpointSupportStatus.Unsupported, "CheckDeviceSupport false classifies Unsupported");
        AssertEqual(
            CallNoiseReductionController.ClassifyCheckDeviceSupport(true, "{\"Content\":{\"is_supported\":true}}", LocalRpcClient.RpcSuccess, out _),
            SenaryEndpointSupportStatus.Supported, "CheckDeviceSupport true classifies Supported");

        // ClassifySenaryDownlinkSupport keeps legacy USB/Bluetooth blocks Unsupported and reports
        // global GetFunctions RPC failures as Failed without conflating them.
        AssertEqual(
            CallNoiseReductionController.ClassifySenaryDownlinkSupport(
                false, null,
                () => (true, "usb", LocalRpcClient.RpcSuccess),
                () => throw new InvalidOperationException("global must not be called for usb"),
                out _, out var usbStatus),
            SenaryEndpointSupportStatus.Unsupported,
            "failed GetFunctionsByEndpoint with USB stays Unsupported");
        AssertEqual(usbStatus, LocalRpcClient.RpcSuccess, "USB block does not leak endpoint RPC error");
        AssertEqual(
            CallNoiseReductionController.ClassifySenaryDownlinkSupport(
                false, null,
                () => (true, "bluetooth", LocalRpcClient.RpcSuccess),
                () => throw new InvalidOperationException("global must not be called for bluetooth"),
                out _, out var btStatus),
            SenaryEndpointSupportStatus.Unsupported,
            "failed GetFunctionsByEndpoint with Bluetooth stays Unsupported");
        AssertEqual(btStatus, LocalRpcClient.RpcSuccess, "Bluetooth block does not leak endpoint RPC error");
        AssertEqual(
            CallNoiseReductionController.ClassifySenaryDownlinkSupport(
                false, null,
                () => (false, null, 1726),
                () => throw new InvalidOperationException("global must not be called when GetDeviceType fails"),
                out _, out var typeFailStatus),
            SenaryEndpointSupportStatus.Failed,
            "failed GetDeviceType classifies Failed without falling back to global");
        AssertEqual(typeFailStatus, 1726, "GetDeviceType failure preserves RPC status");
        AssertEqual(
            CallNoiseReductionController.ClassifySenaryDownlinkSupport(
                false, null,
                () => (true, "3.5mm", LocalRpcClient.RpcSuccess),
                () => (false, DownlinkSupportQuery.MissingOrEmpty, 1722),
                out _, out var globalFailStatus),
            SenaryEndpointSupportStatus.Failed,
            "failed global GetFunctions classifies Failed");
        AssertEqual(globalFailStatus, 1722, "global GetFunctions failure preserves RPC status");
        AssertEqual(
            CallNoiseReductionController.ClassifySenaryDownlinkSupport(
                true, "{\"Content\":{\"supported_functions\":[]}}",
                () => (true, "3.5mm", LocalRpcClient.RpcSuccess),
                () => (true, DownlinkSupportQuery.ContainsDownlink, LocalRpcClient.RpcSuccess),
                out _, out _),
            SenaryEndpointSupportStatus.Supported,
            "empty endpoint list with 3.5mm and global downlink classifies Supported");

        // SingleFlightBoolReader shares an in-flight read with tray menu clicks instead of
        // returning null prematurely, while ReadOrCached stays non-blocking during ReadSharedAsync.
        var reader = new CallNoiseReductionController.SingleFlightBoolReader();
        var started = new System.Threading.ManualResetEventSlim(false);
        var release = new System.Threading.ManualResetEventSlim(false);
        var readCalls = 0;
        var bgRead = System.Threading.Tasks.Task.Run(() => reader.ReadOrCached(() =>
        {
            System.Threading.Interlocked.Increment(ref readCalls);
            started.Set();
            Assert(release.Wait(TimeSpan.FromSeconds(5)), "single-flight release timed out");
            return true;
        }, () => null));
        Assert(started.Wait(TimeSpan.FromSeconds(5)), "first read did not start");
        var sharedTask = reader.ReadSharedAsync(() =>
        {
            System.Threading.Interlocked.Increment(ref readCalls);
            return false;
        });
        release.Set();
        AssertEqual(bgRead.GetAwaiter().GetResult(), (bool?)true, "owner read returns live state");
        AssertEqual(sharedTask.GetAwaiter().GetResult(), (bool?)true, "shared read awaits owner live state");
        AssertEqual(readCalls, 1, "shared read does not invoke duplicate backend read");

        started.Reset();
        release.Reset();
        var sharedSecond = reader.ReadSharedAsync(() =>
        {
            System.Threading.Interlocked.Increment(ref readCalls);
            started.Set();
            Assert(release.Wait(TimeSpan.FromSeconds(5)), "second release timed out");
            return false;
        });
        Assert(started.Wait(TimeSpan.FromSeconds(5)), "shared owner read did not start");
        AssertEqual(reader.ReadOrCached(() => true, () => null), (bool?)null,
            "ReadOrCached returns fallback while shared read is in flight");
        release.Set();
        AssertEqual(sharedSecond.GetAwaiter().GetResult(), (bool?)false, "second shared read completes cleanly");
        AssertEqual(readCalls, 2, "ReadOrCached does not run duplicate read while shared read active");

        // CallNoiseStateCache generation guard + SingleFlightBoolReader.Invalidate prevent stale reads
        // from overwriting newer writes or being returned by subsequent ReadSharedAsync calls.
        var stateCache = new CallNoiseReductionController.CallNoiseStateCache();
        var genBeforeWrite = stateCache.CaptureGeneration();
        Assert(stateCache.TryCommitRead(genBeforeWrite, false), "initial read commits before write");
        AssertEqual(stateCache.CachedValue, (bool?)false, "cache holds initial false");
        var staleReadGen = stateCache.CaptureGeneration();
        var writeGen = stateCache.BeginWrite();
        var midWriteReadGen = stateCache.CaptureGeneration();
        AssertEqual(midWriteReadGen, writeGen, "mid-write read captures BeginWrite generation");
        stateCache.CommitWrite(true);
        Assert(!stateCache.TryCommitRead(staleReadGen, false), "pre-write stale read cannot overwrite write");
        Assert(!stateCache.TryCommitRead(midWriteReadGen, false), "mid-write stale read cannot overwrite committed write");
        AssertEqual(stateCache.CachedValue, (bool?)true, "cache preserves committed true");
        var freshReadGen = stateCache.CaptureGeneration();
        Assert(stateCache.TryCommitRead(freshReadGen, false), "fresh post-write read commits");
        AssertEqual(stateCache.CachedValue, (bool?)false, "cache updates on fresh post-write read");
        var genBeforeFailedWrite = stateCache.CaptureGeneration();
        _ = stateCache.BeginWrite();
        Assert(!stateCache.TryCommitRead(genBeforeFailedWrite, true), "pre-write read rejected even when write fails");
        AssertEqual(stateCache.CachedValue, (bool?)false, "failed write keeps last confirmed value");
        stateCache.CommitWrite(null);
        AssertEqual(stateCache.CachedValue, (bool?)null, "Unsupported write clears cache");

        started.Reset();
        release.Reset();
        var nativeStarts = 0;
        var invalidatedFirst = reader.ReadSharedAsync(() =>
        {
            System.Threading.Interlocked.Increment(ref nativeStarts);
            started.Set();
            Assert(release.Wait(TimeSpan.FromSeconds(5)), "invalidated read release timed out");
            return false;
        });
        try
        {
            Assert(started.Wait(TimeSpan.FromSeconds(5)), "invalidated read did not start");
            reader.Invalidate();
            AssertEqual(invalidatedFirst.GetAwaiter().GetResult(), (bool?)null, "invalidated waiters receive unknown");
            for (var i = 0; i < 5; i++)
            {
                var pending = reader.ReadSharedAsync(() =>
                {
                    System.Threading.Interlocked.Increment(ref nativeStarts);
                    return false;
                });
                Assert(!pending.IsCompleted, "a replacement read waits for the native call to exit");
                reader.Invalidate();
                AssertEqual(pending.GetAwaiter().GetResult(), (bool?)null, "another invalidation discards the queued read");
            }

            var fresh = reader.ReadSharedAsync(() =>
            {
                System.Threading.Interlocked.Increment(ref nativeStarts);
                return true;
            });
            Assert(ReferenceEquals(fresh, reader.ReadSharedAsync(() => throw new Exception("duplicate read"))),
                "fresh callers share the queued read");
            AssertEqual(reader.ReadOrCached(() => throw new Exception("duplicate synchronous read"), () => false),
                (bool?)false, "nonblocking callers can use the cache while the native slot is occupied");
            AssertEqual(nativeStarts, 1, "repeated invalidation cannot accumulate native reads");
            release.Set();
            AssertEqual(fresh.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult(), (bool?)true,
                "only the latest read runs after the obsolete call exits");
            AssertEqual(nativeStarts, 2, "one active read and one follow-up ran");
        }
        finally
        {
            release.Set();
        }

        // Multi-step in-memory persistence & sync matrix:
        // fresh install -> explicit Applied on -> failed off -> simulated reboot (None -> resolved)
        // -> explicit Applied off -> external overwrite (2 / null) -> explicit clear.
        int? rawPref = null;
        var backendKind = CallNoiseReductionBackendKind.None;
        var writeInFlight = false;
        var probeCount = 0;
        var syncedValues = new List<bool>();
        var completedEvents = new List<(bool Target, CallNoiseReductionWriteStatus Status)>();
        var syncErrors = new List<string>();
        CallNoiseSyncOutcome RunMatrixSync(string reason)
            => AudioController.SyncCallNoiseForDeviceChangeCore(
                reason,
                () => backendKind,
                () => HardwareSettings.DecodeCallNoiseReductionPreferred(rawPref),
                () =>
                {
                    probeCount++;
                    return (CallNoiseProbeScheduleStatus.Started, 0);
                },
                () =>
                {
                    if (writeInFlight)
                        return false;
                    writeInFlight = true;
                    return true;
                },
                _ => { },
                target =>
                {
                    syncedValues.Add(target);
                    return CallNoiseReductionWriteStatus.Applied;
                },
                () => writeInFlight = false,
                (target, status) => completedEvents.Add((target, status)),
                _ => { },
                (msg, _) => syncErrors.Add(msg));

        // Fresh install: never probes, never writes.
        AssertEqual(RunMatrixSync("fresh").Result, CallNoiseSyncAttemptResult.SkippedNoPreference,
            "fresh install skips device-change sync");
        AssertEqual(probeCount, 0, "fresh install does not trigger background probe");
        AssertEqual(syncedValues.Count, 0, "fresh install does not sync hardware");

        // User enables -> Applied persists 1; subsequent failed disable leaves 1 intact.
        rawPref = HardwareSettings.EncodeCallNoiseReductionPreferred(true);
        AssertEqual(rawPref, (int?)1, "preferred true encodes to 1");
        // Simulated reboot where boot probe returned None -> device change requests probe & defers.
        var noBackendOutcome = RunMatrixSync("after-reboot-none");
        AssertEqual(noBackendOutcome.Result, CallNoiseSyncAttemptResult.DeferredNoBackend,
            "missing backend with saved preference defers and requests probe");
        AssertEqual(noBackendOutcome.ProbeStatus, CallNoiseProbeScheduleStatus.Started,
            "missing backend reports Started probe status");
        AssertEqual(probeCount, 1, "missing backend with saved preference triggers probe");
        // Backend resolves -> busy write defers cleanly.
        backendKind = CallNoiseReductionBackendKind.RealtekCom;
        writeInFlight = true;
        AssertEqual(RunMatrixSync("while-busy").Result, CallNoiseSyncAttemptResult.DeferredBusy,
            "in-flight write defers device-change sync");
        AssertEqual(syncedValues.Count, 0, "busy write prevents overlapping sync");
        // Write exits -> replay applies true and emits completion event.
        writeInFlight = false;
        AssertEqual(RunMatrixSync("retry-after-busy").Result, CallNoiseSyncAttemptResult.Completed,
            "retry after write finishes completes sync");
        AssertEqual(syncedValues.Count, 1, "replayed sync writes once");
        Assert(syncedValues[0], "replayed sync applies saved true preference");
        AssertEqual(completedEvents.Count, 1, "replayed sync notifies listeners");

        // Explicit disable applied -> encodes 0; replay switches to false.
        rawPref = HardwareSettings.EncodeCallNoiseReductionPreferred(false);
        AssertEqual(rawPref, (int?)0, "preferred false encodes to 0");
        AssertEqual(RunMatrixSync("after-off").Result, CallNoiseSyncAttemptResult.Completed,
            "sync after disable completes");
        Assert(!syncedValues[1], "replayed sync applies saved false preference");

        // External overwrite to non-zero 2 decodes as true; external deletion (null) stops sync.
        rawPref = 2;
        AssertEqual(HardwareSettings.DecodeCallNoiseReductionPreferred(rawPref), (bool?)true,
            "non-zero external registry value decodes as true");
        rawPref = HardwareSettings.EncodeCallNoiseReductionPreferred(null);
        AssertEqual(rawPref, (int?)null, "clearing preference writes null");
        AssertEqual(RunMatrixSync("after-clear").Result, CallNoiseSyncAttemptResult.SkippedNoPreference,
            "deleted preference stops device-change sync");

        // Preference read exception returns DeferredReadError for bounded retry instead of dropping.
        var throwResult = AudioController.SyncCallNoiseForDeviceChangeCore(
            "reg-error",
            () => CallNoiseReductionBackendKind.RealtekCom,
            () => throw new InvalidOperationException("registry denied"),
            () => (CallNoiseProbeScheduleStatus.Started, 0),
            () => true,
            _ => { },
            _ => CallNoiseReductionWriteStatus.Applied,
            () => { },
            (_, _) => { },
            _ => { },
            (msg, _) => syncErrors.Add(msg));
        AssertEqual(throwResult.Result, CallNoiseSyncAttemptResult.DeferredReadError,
            "preference read error returns DeferredReadError");
        AssertEqual(syncErrors.Count, 1, "preference read error is logged");

        // Ordering & concurrency: SyncCallNoiseForDeviceChangeCore must acquire the write lock
        // before reading preference (prevents stale replay AND catches fresh-install first write).
        var callOrder = new List<string>();
        bool? racedPref = false;
        var racedLockAcquired = false;
        var racedLockReleased = 0;
        var racedWritten = new List<bool>();
        var staleReplayResult = AudioController.SyncCallNoiseForDeviceChangeCore(
            "race-stale",
            () => CallNoiseReductionBackendKind.RealtekCom,
            () =>
            {
                callOrder.Add("read");
                Assert(racedLockAcquired, "preference must be read while holding write lock");
                return racedPref;
            },
            () => (CallNoiseProbeScheduleStatus.Started, 0),
            () =>
            {
                callOrder.Add("lock");
                // Simulate an interactive write completing right before sync acquires the lock.
                racedPref = true;
                racedLockAcquired = true;
                return true;
            },
            _ => { },
            target =>
            {
                callOrder.Add("sync");
                racedWritten.Add(target);
                return CallNoiseReductionWriteStatus.Applied;
            },
            () =>
            {
                callOrder.Add("unlock");
                racedLockAcquired = false;
                racedLockReleased++;
            },
            (_, _) => { },
            _ => { },
            (_, _) => { });
        AssertEqual(staleReplayResult.Result, CallNoiseSyncAttemptResult.Completed, "stale-race sync completes");
        Assert(callOrder.SequenceEqual(new[] { "lock", "read", "sync", "unlock" }),
            "sync acquires lock before reading preference and releases after sync");
        AssertEqual(racedWritten.Count, 1, "stale-race sync writes once");
        Assert(racedWritten[0], "stale-race sync applies latest true preference instead of stale false");
        AssertEqual(racedLockReleased, 1, "stale-race sync releases write lock exactly once");

        // Fresh install while first interactive write is in flight: defers as DeferredBusy,
        // then replays once the write saves preference and releases the lock.
        bool? firstWritePref = null;
        var firstWriteInFlight = true;
        var firstWriteSynced = new List<bool>();
        var firstWriteDefer = AudioController.SyncCallNoiseForDeviceChangeCore(
            "fresh-in-flight",
            () => CallNoiseReductionBackendKind.None,
            () => firstWritePref,
            () => throw new InvalidOperationException("must not probe while write is in flight"),
            () => !firstWriteInFlight,
            _ => { },
            target =>
            {
                firstWriteSynced.Add(target);
                return CallNoiseReductionWriteStatus.Applied;
            },
            () => { },
            (_, _) => { },
            _ => { },
            (_, _) => { });
        AssertEqual(firstWriteDefer.Result, CallNoiseSyncAttemptResult.DeferredBusy,
            "fresh-install device change during in-flight write returns DeferredBusy");
        firstWritePref = true;
        firstWriteInFlight = false;
        var firstWriteReplay = AudioController.SyncCallNoiseForDeviceChangeCore(
            "fresh-replay",
            () => CallNoiseReductionBackendKind.RealtekCom,
            () => firstWritePref,
            () => (CallNoiseProbeScheduleStatus.Started, 0),
            () => true,
            _ => { },
            target =>
            {
                firstWriteSynced.Add(target);
                return CallNoiseReductionWriteStatus.Applied;
            },
            () => { },
            (_, _) => { },
            _ => { },
            (_, _) => { });
        AssertEqual(firstWriteReplay.Result, CallNoiseSyncAttemptResult.Completed,
            "fresh-install replay after first write completes");
        AssertEqual(firstWriteSynced.Count, 1, "fresh-install replay writes once");
        Assert(firstWriteSynced[0], "fresh-install replay applies newly saved true preference");

        // DeferredNoBackend must release the write lock exactly once before starting the probe.
        var noBackendUnlocks = 0;
        var probeSawLockHeld = false;
        var noBackendLockHeld = false;
        var noBackendRes = AudioController.SyncCallNoiseForDeviceChangeCore(
            "no-backend-unlock",
            () => CallNoiseReductionBackendKind.None,
            () => true,
            () =>
            {
                probeSawLockHeld = noBackendLockHeld;
                return (CallNoiseProbeScheduleStatus.Started, 0);
            },
            () => { noBackendLockHeld = true; return true; },
            _ => { },
            _ => CallNoiseReductionWriteStatus.Applied,
            () => { noBackendLockHeld = false; noBackendUnlocks++; },
            (_, _) => { },
            _ => { },
            (_, _) => { });
        AssertEqual(noBackendRes.Result, CallNoiseSyncAttemptResult.DeferredNoBackend,
            "no-backend path returns DeferredNoBackend");
        Assert(!probeSawLockHeld, "write lock is released before scheduling background probe");
        AssertEqual(noBackendUnlocks, 1, "no-backend path releases write lock exactly once");

        // Probe retry, generation guard, and backend priority reconciliation.
        Assert(!CallNoiseReductionController.ShouldAllowBackgroundProbeRetry(0, 20_000, 0),
            "unstarted probe does not retry");
        Assert(!CallNoiseReductionController.ShouldAllowBackgroundProbeRetry(1_000, 10_000, 0),
            "probe below stuck threshold does not retry");
        Assert(CallNoiseReductionController.ShouldAllowBackgroundProbeRetry(1_000, 16_000, 0),
            "stalled probe retries under cap");
        Assert(!CallNoiseReductionController.ShouldAllowBackgroundProbeRetry(1_000, 40_000, CallNoiseReductionController.MaxStuckBackgroundProbes),
            "stalled probe stops after max retries");
        Assert(CallNoiseReductionController.ShouldAcceptProbeResult(2, 2, CallNoiseReductionBackendKind.None),
            "matching active probe accepted");
        Assert(!CallNoiseReductionController.ShouldAcceptProbeResult(1, 2, CallNoiseReductionBackendKind.None),
            "stale superseded probe rejected");
        Assert(!CallNoiseReductionController.ShouldAcceptProbeResult(2, 2, CallNoiseReductionBackendKind.RealtekCom),
            "resolved backend is not overwritten");
        AssertEqual(
            CallNoiseReductionController.ReconcileSelfTestBackend(
                CallNoiseReductionBackendKind.RealtekCom, CallNoiseReductionBackendKind.SenaryElevocRpc, out var downgrade),
            CallNoiseReductionBackendKind.RealtekCom,
            "self-test does not downgrade RealtekCom to SenaryElevocRpc");
        Assert(!downgrade, "rejected downgrade does not replace cache");
        AssertEqual(
            CallNoiseReductionController.ReconcileSelfTestBackend(
                CallNoiseReductionBackendKind.SenaryElevocRpc, CallNoiseReductionBackendKind.RealtekCom, out var upgrade),
            CallNoiseReductionBackendKind.RealtekCom,
            "self-test upgrades SenaryElevocRpc to RealtekCom");
        Assert(upgrade, "accepted upgrade replaces cache");

        // Timeout maps to Busy (unconfirmed), other exceptions map to Failed.
        var timeoutMapped = AudioController.MapCallNoiseWriteException(new TimeoutException());
        AssertEqual(timeoutMapped.Outcome, HardwareApplyOutcome.Busy, "CallNoise timeout maps to Busy");
        var failedMapped = AudioController.MapCallNoiseWriteException(new InvalidOperationException("boom"));
        AssertEqual(failedMapped.Outcome, HardwareApplyOutcome.Failed, "CallNoise error maps to Failed");
    }

    private static void VerifyOverviewTileLayout()
    {
        VerifyOverviewTilePersistence();
        VerifyOverviewTileCatalog();
        VerifyOverviewTileMoves();
        VerifyOverviewTileCycles();
    }

    private static void AssertIds(IReadOnlyList<OverviewTileKind> expected, IReadOnlyList<OverviewTileKind> actual, string message)
    {
        AssertEqual(actual.Count, expected.Count, message);
        AssertEqual(actual.SequenceEqual(expected), true, message);
    }

    private static void VerifyOverviewTilePersistence()
    {
        var defaultList = OverviewTileLayout.ResolveConfigured(null);
        AssertIds(OverviewTileLayout.DefaultIds, defaultList, "null registry value resolves to default six tiles");
        AssertEqual(OverviewTileLayout.DefaultIds.Count, 6, "DefaultIds has six items");
        var secondDefault = OverviewTileLayout.ResolveConfigured(null);
        AssertEqual(!ReferenceEquals(defaultList, secondDefault), true, "ResolveConfigured returns fresh list instances");
        var defaultCopy = new List<OverviewTileKind>(defaultList);
        defaultCopy.RemoveAt(0);
        AssertIds(OverviewTileLayout.DefaultIds, defaultList, "mutating returned list does not affect DefaultIds");

        AssertEqual(OverviewTileLayout.ResolveConfigured("").Count, 0, "empty string stays empty (user removed all)");
        AssertEqual(OverviewTileLayout.ResolveConfigured("   ").Count, 0, "whitespace string parses to empty");
        AssertEqual(OverviewTileLayout.Parse(null).Count, 0, "Parse(null) returns empty list");

        AssertIds(
            new[] { OverviewTileKind.Battery, OverviewTileKind.Backlight, OverviewTileKind.RefreshRate },
            OverviewTileLayout.ResolveConfigured(" Battery, backLIGHT ,999,-1,unknown_kind, battery ,refresh_rate "),
            "parse trims, ignores case, skips numeric/unknown tokens, and deduplicates first occurrence");
        // IDs are matched case-insensitively: "Battery" is a case variant of id "battery", not a distinct enum-name form.
        AssertIds(
            new[] { OverviewTileKind.Battery },
            OverviewTileLayout.Parse("Battery,Button,True"),
            "only battery matches; non-ID tokens Button and True are filtered");
        AssertEqual(
            OverviewTileLayout.Parse("RefreshRate,KeepAwake,FnLock,TouchpadPressure,SpeakerProfile").Count,
            0,
            "PascalCase enum names that are not mere case variants of IDs are rejected");

        // MaxTiles cap applies when loading tampered/oversized registry values, while still skipping
        // unknown and duplicate tokens before reaching the cap.
        var oversizedRaw = "unknown,battery,battery,backlight,refresh_rate,performance,keep_awake,eye_care,win_key_lock,fn_lock,lid_open_power_on,touchscreen";
        var capped = OverviewTileLayout.ResolveConfigured(oversizedRaw);
        AssertIds(
            new[]
            {
                OverviewTileKind.Battery, OverviewTileKind.Backlight, OverviewTileKind.RefreshRate,
                OverviewTileKind.Performance, OverviewTileKind.KeepAwake, OverviewTileKind.EyeCare,
                OverviewTileKind.WinKeyLock, OverviewTileKind.FnLock
            },
            capped,
            "ResolveConfigured caps loaded tiles at MaxTiles (8) after skipping unknowns and duplicates");
        AssertEqual(OverviewTileLayout.Parse(oversizedRaw).Count, OverviewTileLayout.MaxTiles,
            "Parse enforces MaxTiles cap");

        var serializedDefault = OverviewTileLayout.Serialize(OverviewTileLayout.DefaultIds);
        AssertEqual(serializedDefault, "battery,performance,refresh_rate,eye_care,backlight,windows_theme", "default IDs serialize without spaces");
        AssertIds(OverviewTileLayout.DefaultIds, OverviewTileLayout.ResolveConfigured(serializedDefault), "default Serialize/ResolveConfigured roundtrip");
        AssertIds(OverviewTileLayout.DefaultIds, OverviewTileLayout.Parse(serializedDefault), "default Serialize/Parse roundtrip");
        AssertEqual(OverviewTileLayout.Serialize(Array.Empty<OverviewTileKind>()), "", "empty list serializes to empty string");

        // Multi-step in-memory store loop (no real registry access).
        string? store = null;
        var current = OverviewTileLayout.ResolveConfigured(store);
        AssertIds(OverviewTileLayout.DefaultIds, current, "fresh install starts with defaults");

        var expected = new List<OverviewTileKind>(current);
        void Step(IReadOnlyList<OverviewTileKind> next, string label)
        {
            expected.Clear();
            expected.AddRange(next);
            store = OverviewTileLayout.Serialize(next);
            current = OverviewTileLayout.ResolveConfigured(store);
            AssertIds(expected, current, label);
        }

        Step(OverviewTileLayout.Add(current, OverviewTileKind.ExternalBrightness), "add ExternalBrightness");
        Step(OverviewTileLayout.Add(current, OverviewTileKind.KeepAwake), "add KeepAwake");
        Step(OverviewTileLayout.ReplaceAt(current, 1, OverviewTileKind.FnLock), "replace index 1 with FnLock");
        Func<OverviewTileKind, bool> visibleWithoutExternal = k => k != OverviewTileKind.ExternalBrightness;
        Step(OverviewTileLayout.MoveVisible(current, 7, -1, visibleWithoutExternal), "move last visible earlier across hidden item");
        // Hidden item ExternalBrightness keeps its slot while visible neighbors swap.
        AssertEqual(current[6], OverviewTileKind.ExternalBrightness, "hidden item keeps raw index after MoveVisible roundtrip");
        Step(OverviewTileLayout.MoveVisible(current, 6, 1, visibleWithoutExternal), "moving hidden item itself is a no-op");

        while (current.Count > 0)
            Step(OverviewTileLayout.RemoveAt(current, current.Count - 1), "remove items one by one down to empty");
        AssertEqual(store, "", "removing every tile stores empty string");
        AssertEqual(OverviewTileLayout.ResolveConfigured(store).Count, 0, "reloading empty string does not resurrect defaults");

        Step(OverviewTileLayout.ResetToDefault(), "explicit reset restores defaults and persists non-null IDs");
        AssertEqual(store, serializedDefault, "reset persists serialized default IDs");
    }

    private static void VerifyOverviewTileCatalog()
    {
        var values = Enum.GetValues<OverviewTileKind>();
        AssertEqual(values.Length, 36, "OverviewTileKind has 36 members (30 active + 6 retired for legacy configs)");
        AssertEqual(values.Select(v => (int)v).OrderBy(n => n).SequenceEqual(Enumerable.Range(0, 36)), true, "enum values are contiguous 0..35");
        AssertEqual(OverviewTileLayout.Ids.Count, 36, "Ids dictionary has 36 entries");

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var kind in values)
        {
            var id = OverviewTileLayout.ToId(kind);
            AssertEqual(!string.IsNullOrEmpty(id), true, "ToId returns non-empty string");
            AssertEqual(System.Text.RegularExpressions.Regex.IsMatch(id, "^[a-z0-9_]+$"), true, "ToId is lowercase id format");
            AssertEqual(OverviewTileLayout.Ids[id], kind, "Ids[ToId(kind)] roundtrips");
            AssertEqual(ids.Add(id), true, "ToId values are unique");
            var page = OverviewTileLayout.GetJumpPage(kind);
            if (kind is OverviewTileKind.MicMute or OverviewTileKind.CameraMute)
                AssertEqual(page.HasValue, false, "MicMute and CameraMute have no jump page");
            else
                AssertEqual(page.HasValue && Enum.IsDefined(typeof(PanelPageKind), page.Value), true, "GetJumpPage returns a valid PanelPageKind");
        }

        var expectedIds = new HashSet<string>(new[]
        {
            "battery", "backlight", "refresh_rate", "performance", "keep_awake", "eye_care",
            "win_key_lock", "backlight_schedule", "fn_lock", "lid_open_power_on", "call_noise_reduction",
            "external_brightness", "color_mode", "touchscreen", "eye_care_mode", "natural_light",
            "refresh_rate_auto", "function_hotkeys", "low_charger_alert", "low_battery_alert", "notifications",
            "gesture_brightness", "gesture_volume", "gesture_control_center", "gesture_corners",
            "touchpad_pressure", "touchpad_haptics", "auto_start", "window_topmost", "speaker_profile", "mic_scene",
            "windows_theme", "mic_mute", "camera_mute", "windows_power_mode", "one_time_full_charge"
        }, StringComparer.Ordinal);
        AssertEqual(ids.SetEquals(expectedIds), true, "ToId set matches exact 36 literal stable IDs");

        var threwOutOfRange = false;
        try
        {
            _ = OverviewTileLayout.ToId((OverviewTileKind)999);
        }
        catch (ArgumentOutOfRangeException)
        {
            threwOutOfRange = true;
        }
        AssertEqual(threwOutOfRange, true, "ToId(999) throws ArgumentOutOfRangeException");

        var retiredKinds = new[]
        {
            OverviewTileKind.FunctionHotkeys, OverviewTileKind.LowChargerAlert, OverviewTileKind.LowBatteryAlert,
            OverviewTileKind.Notifications, OverviewTileKind.AutoStart, OverviewTileKind.WindowTopMost
        };
        var activeExpected = values.Except(retiredKinds).ToHashSet();

        var groups = OverviewTileLayout.CandidatesGrouped(Array.Empty<OverviewTileKind>(), _ => true);
        AssertEqual(groups.Count, 5, "CandidatesGrouped returns five groups when nothing excluded");
        var expectedCounts = new[] { 6, 7, 4, 7, 6 };
        for (int i = 0; i < groups.Count; i++)
        {
            AssertEqual((int)groups[i].Group, i, "groups are ordered 0..4");
            AssertEqual(groups[i].Kinds.Count, expectedCounts[i], "group candidate count matches fixed table");
        }
        var flatKinds = groups.SelectMany(g => g.Kinds).ToList();
        AssertEqual(flatKinds.Count, 30, "group union has 30 active candidates");
        AssertEqual(flatKinds.Distinct().Count(), 30, "group union has no duplicate candidates");
        AssertEqual(new HashSet<OverviewTileKind>(flatKinds).SetEquals(activeExpected), true, "group union equals the 30 active enum values");
        foreach (var retired in retiredKinds)
            AssertEqual(flatKinds.Contains(retired), false, "retired low-frequency tile is omitted from candidates");

        var legacyParsed = OverviewTileLayout.Parse("window_topmost,auto_start,notifications,low_battery_alert,low_charger_alert,function_hotkeys");
        AssertEqual(legacyParsed.Count, 6, "retired tile IDs still parse for existing registry configs");

        var excludedConfigured = new[] { OverviewTileKind.Battery, OverviewTileKind.Touchscreen, OverviewTileKind.MicScene };
        var filtered = OverviewTileLayout.CandidatesGrouped(
            excludedConfigured,
            k => k != OverviewTileKind.ColorMode && k != OverviewTileKind.TouchpadHaptics);
        var filteredFlat = filtered.SelectMany(g => g.Kinds).ToList();
        AssertEqual(filteredFlat.Count, 25, "five filtered candidates are removed from groups");
        foreach (var banned in excludedConfigured.Concat(new[] { OverviewTileKind.ColorMode, OverviewTileKind.TouchpadHaptics }))
            AssertEqual(filteredFlat.Contains(banned), false, "filtered candidate is absent");

        var audioSystemExcluded = new[]
        {
            OverviewTileKind.WindowsTheme, OverviewTileKind.MicMute, OverviewTileKind.CameraMute,
            OverviewTileKind.SpeakerProfile, OverviewTileKind.MicScene, OverviewTileKind.CallNoiseReduction
        };
        var withoutAudioSystem = OverviewTileLayout.CandidatesGrouped(audioSystemExcluded, _ => true);
        AssertEqual(withoutAudioSystem.Any(g => g.Group == OverviewTileGroup.AudioAndSystem), false, "empty group is omitted");
        AssertEqual(withoutAudioSystem.Select(g => (int)g.Group).SequenceEqual(new[] { 0, 1, 2, 3 }), true, "remaining group order preserved");
        AssertEqual(withoutAudioSystem.Select(g => g.Kinds.Count).SequenceEqual(new[] { 6, 7, 4, 7 }), true, "remaining group sizes preserved");

        AssertEqual(OverviewTileLayout.NextWindowsPowerMode(WindowsPowerMode.BestPowerEfficiency, true), WindowsPowerMode.Balanced, "power mode efficiency -> balanced");
        AssertEqual(OverviewTileLayout.NextWindowsPowerMode(WindowsPowerMode.Balanced, true), WindowsPowerMode.BestPerformance, "power mode balanced -> best performance when allowed");
        AssertEqual(OverviewTileLayout.NextWindowsPowerMode(WindowsPowerMode.BestPerformance, true), WindowsPowerMode.BestPowerEfficiency, "power mode best performance -> efficiency");
        AssertEqual(OverviewTileLayout.NextWindowsPowerMode(WindowsPowerMode.Balanced, false), WindowsPowerMode.BestPowerEfficiency, "power mode balanced -> efficiency when best performance disallowed");
        AssertEqual(OverviewTileLayout.NextWindowsPowerMode(null, true), WindowsPowerMode.Balanced, "power mode null -> balanced");

        AssertEqual(OverviewTileLayout.CanToggleOneTimeFullCharge(BatteryProtectionMode.Home, null), true, "one-time full charge enabled in Home mode");
        AssertEqual(OverviewTileLayout.CanToggleOneTimeFullCharge(BatteryProtectionMode.Office, null), true, "one-time full charge enabled in Office mode");
        AssertEqual(OverviewTileLayout.CanToggleOneTimeFullCharge(BatteryProtectionMode.Travel, null), true, "one-time full charge enabled in Travel mode");
        AssertEqual(OverviewTileLayout.CanToggleOneTimeFullCharge(BatteryProtectionMode.Disabled, null), false, "one-time full charge disabled when limit is off");
        AssertEqual(OverviewTileLayout.CanToggleOneTimeFullCharge(null, null), false, "one-time full charge disabled when limit is unknown");
        AssertEqual(OverviewTileLayout.CanToggleOneTimeFullCharge(BatteryProtectionMode.Disabled, BatteryProtectionMode.Office), true, "canceling active one-time full charge is allowed even while limit reads Disabled");
    }

    private static void VerifyOverviewTileMoves()
    {
        var configured = new[]
        {
            OverviewTileKind.Battery, OverviewTileKind.ExternalBrightness, OverviewTileKind.Backlight,
            OverviewTileKind.FnLock, OverviewTileKind.EyeCare
        };
        Func<OverviewTileKind, bool> isVisible = k => k != OverviewTileKind.ExternalBrightness && k != OverviewTileKind.FnLock;

        var moved = OverviewTileLayout.MoveVisible(configured, 2, -1, isVisible);
        AssertIds(
            new[] { OverviewTileKind.Backlight, OverviewTileKind.ExternalBrightness, OverviewTileKind.Battery, OverviewTileKind.FnLock, OverviewTileKind.EyeCare },
            moved,
            "MoveVisible swaps visible slots only");
        AssertEqual(moved[1], OverviewTileKind.ExternalBrightness, "hidden index 1 unchanged");
        AssertEqual(moved[3], OverviewTileKind.FnLock, "hidden index 3 unchanged");
        AssertIds(moved, OverviewTileLayout.Parse(OverviewTileLayout.Serialize(moved)), "moved list serializes and parses back");

        AssertIds(configured, OverviewTileLayout.MoveVisible(configured, 0, -1, isVisible), "first visible cannot move earlier");
        AssertIds(configured, OverviewTileLayout.MoveVisible(configured, 4, 1, isVisible), "last visible cannot move later");
        AssertIds(configured, OverviewTileLayout.MoveVisible(configured, 1, -1, isVisible), "hidden item cannot move earlier");
        AssertIds(configured, OverviewTileLayout.MoveVisible(configured, 1, 1, isVisible), "hidden item cannot move later");
        AssertIds(configured, OverviewTileLayout.MoveVisible(configured, -1, 1, isVisible), "negative rawIndex is a no-op");
        AssertIds(configured, OverviewTileLayout.MoveVisible(configured, 99, 1, isVisible), "out-of-range rawIndex is a no-op");
        AssertIds(configured, OverviewTileLayout.MoveVisible(configured, 2, 0, isVisible), "delta zero is a no-op");

        var entries = OverviewTileLayout.VisibleEntries(configured, isVisible);
        AssertEqual(entries.Count, 3, "VisibleEntries returns only visible entries");
        AssertEqual(entries[0].Kind, OverviewTileKind.Battery, "entry 0 kind");
        AssertEqual(entries[0].RawIndex, 0, "entry 0 RawIndex");
        AssertEqual(entries[1].Kind, OverviewTileKind.Backlight, "entry 1 kind");
        AssertEqual(entries[1].RawIndex, 2, "entry 1 RawIndex");
        AssertEqual(entries[2].Kind, OverviewTileKind.EyeCare, "entry 2 kind");
        AssertEqual(entries[2].RawIndex, 4, "entry 2 RawIndex");

        AssertIds(
            new[] { OverviewTileKind.Battery, OverviewTileKind.ExternalBrightness, OverviewTileKind.Backlight, OverviewTileKind.EyeCare },
            OverviewTileLayout.RemoveAt(configured, 3),
            "RemoveAt removes raw index and shifts later items");

        AssertIds(configured, OverviewTileLayout.ReplaceAt(configured, -1, OverviewTileKind.KeepAwake), "ReplaceAt negative index no-op");
        AssertIds(configured, OverviewTileLayout.ReplaceAt(configured, 99, OverviewTileKind.KeepAwake), "ReplaceAt out-of-range no-op");
        AssertIds(configured, OverviewTileLayout.ReplaceAt(configured, 0, OverviewTileKind.Backlight), "ReplaceAt existing target no-op");
        AssertIds(configured, OverviewTileLayout.ReplaceAt(configured, 0, OverviewTileKind.EyeCare), "ReplaceAt existing EyeCare no-op");
        AssertIds(
            new[] { OverviewTileKind.KeepAwake, OverviewTileKind.ExternalBrightness, OverviewTileKind.Backlight, OverviewTileKind.FnLock, OverviewTileKind.EyeCare },
            OverviewTileLayout.ReplaceAt(configured, 0, OverviewTileKind.KeepAwake),
            "ReplaceAt new target replaces in place without changing length");

        var eight = new List<OverviewTileKind>
        {
            OverviewTileKind.Battery, OverviewTileKind.Backlight, OverviewTileKind.RefreshRate, OverviewTileKind.Performance,
            OverviewTileKind.KeepAwake, OverviewTileKind.EyeCare, OverviewTileKind.WinKeyLock, OverviewTileKind.FnLock
        };
        AssertIds(eight, OverviewTileLayout.Add(eight, OverviewTileKind.LidOpenPowerOn), "Add 9th item rejected at MaxTiles");
        AssertIds(eight.Take(5).ToList(), OverviewTileLayout.Add(eight.Take(5).ToList(), OverviewTileKind.Battery), "Add duplicate rejected below MaxTiles");
        var replacedFull = OverviewTileLayout.ReplaceAt(eight, 0, OverviewTileKind.LidOpenPowerOn);
        AssertEqual(replacedFull.Count, 8, "ReplaceAt on full list keeps count 8");
        AssertEqual(replacedFull[0], OverviewTileKind.LidOpenPowerOn, "ReplaceAt on full list replaces in place");
        AssertIds(
            new[] { OverviewTileKind.Backlight, OverviewTileKind.Battery, OverviewTileKind.RefreshRate, OverviewTileKind.Performance,
                    OverviewTileKind.KeepAwake, OverviewTileKind.EyeCare, OverviewTileKind.WinKeyLock, OverviewTileKind.FnLock },
            OverviewTileLayout.MoveVisible(eight, 1, -1, _ => true),
            "MoveVisible works on full 8-item list");
        AssertEqual(OverviewTileLayout.RemoveAt(eight, 0).Count, 7, "RemoveAt works on full 8-item list");
        AssertIds(OverviewTileLayout.DefaultIds, OverviewTileLayout.ResetToDefault(), "ResetToDefault returns fresh default list");
        AssertEqual(!ReferenceEquals(OverviewTileLayout.ResetToDefault(), OverviewTileLayout.ResetToDefault()), true, "ResetToDefault returns new list each call");

        // Drag-and-drop reorder helper (MoveVisibleTo) shifts visible items across hidden slots without moving hidden entries.
        var shiftedForward = OverviewTileLayout.MoveVisibleTo(configured, 0, 4, isVisible);
        AssertIds(
            new[] { OverviewTileKind.Backlight, OverviewTileKind.ExternalBrightness, OverviewTileKind.EyeCare, OverviewTileKind.FnLock, OverviewTileKind.Battery },
            shiftedForward,
            "MoveVisibleTo shifts first visible to last visible while keeping hidden indices");
        AssertEqual(shiftedForward[1], OverviewTileKind.ExternalBrightness, "MoveVisibleTo preserves hidden slot 1");
        AssertEqual(shiftedForward[3], OverviewTileKind.FnLock, "MoveVisibleTo preserves hidden slot 3");
        var shiftedBackward = OverviewTileLayout.MoveVisibleTo(shiftedForward, 4, 0, isVisible);
        AssertIds(configured, shiftedBackward, "MoveVisibleTo roundtrips last visible back to first visible");
        AssertIds(configured, OverviewTileLayout.MoveVisibleTo(configured, 1, 2, isVisible), "MoveVisibleTo from hidden slot is a no-op");
        AssertIds(configured, OverviewTileLayout.MoveVisibleTo(configured, 0, 3, isVisible), "MoveVisibleTo to hidden slot is a no-op");
        AssertIds(configured, OverviewTileLayout.MoveVisibleTo(configured, 0, 0, isVisible), "MoveVisibleTo same slot is a no-op");
        AssertIds(configured, OverviewTileLayout.MoveVisibleTo(configured, -1, 2, isVisible), "MoveVisibleTo negative index is a no-op");
        AssertIds(configured, OverviewTileLayout.MoveVisibleTo(configured, 0, 99, isVisible), "MoveVisibleTo out-of-range index is a no-op");

        // Support gating parity rules.
        AssertEqual(OverviewTileLayout.IsGestureTileSupported(false, true), false, "gesture tile hidden when touchpad hardware absent even if capability is unknown");
        AssertEqual(OverviewTileLayout.IsGestureTileSupported(true, false), false, "gesture tile hidden when firmware capability reports unsupported");
        AssertEqual(OverviewTileLayout.IsGestureTileSupported(true, true), true, "gesture tile shown only when both touchpad and capability are true");
        AssertEqual(OverviewTileLayout.IsEyeCareColorModeSupported(false), false, "screen modes tile hidden without PixelTransformation");
        AssertEqual(OverviewTileLayout.IsEyeCareColorModeSupported(true), true, "screen modes tile shown with PixelTransformation");
        AssertEqual(OverviewTileLayout.IsColorModeSupported(true, true), true, "colour mode tile follows DisplayPage gating without requiring HonorNative.icc");
        AssertEqual(OverviewTileLayout.IsColorModeSupported(true, false), false, "colour mode tile hidden without any available colour space");
        AssertEqual(OverviewTileLayout.IsColorModeSupported(false, true), false, "colour mode tile hidden when ColorModeController unsupported");
        AssertEqual(OverviewTileLayout.IsAutoRefreshRateSupported(0), false, "auto refresh rate unsupported with 0 rates");
        AssertEqual(OverviewTileLayout.IsAutoRefreshRateSupported(1), false, "auto refresh rate unsupported with single rate");
        AssertEqual(OverviewTileLayout.IsAutoRefreshRateSupported(2), true, "auto refresh rate supported with 2+ rates");
    }

    private static void VerifyOverviewTileCycles()
    {
        var battery = OverviewTileLayout.NextBatteryMode(BatteryProtectionMode.Office);
        AssertEqual(battery, BatteryProtectionMode.Home, "Battery Office -> Home");
        battery = OverviewTileLayout.NextBatteryMode(battery);
        AssertEqual(battery, BatteryProtectionMode.Travel, "Battery Home -> Travel");
        battery = OverviewTileLayout.NextBatteryMode(battery);
        AssertEqual(battery, BatteryProtectionMode.Office, "Battery Travel -> Office");
        AssertEqual(OverviewTileLayout.NextBatteryMode(null), BatteryProtectionMode.Office, "Battery null -> Office");
        AssertEqual(OverviewTileLayout.NextBatteryMode(BatteryProtectionMode.Disabled), BatteryProtectionMode.Office, "Battery Disabled -> Office");
        AssertEqual(OverviewTileLayout.NextBatteryMode((BatteryProtectionMode)999), BatteryProtectionMode.Office, "Battery unknown -> Office");
        var loopBattery = BatteryProtectionMode.Office;
        for (int i = 0; i < 20; i++)
        {
            loopBattery = OverviewTileLayout.NextBatteryMode(loopBattery);
            AssertEqual(loopBattery != BatteryProtectionMode.Disabled, true, "Battery cycle never enters Disabled");
        }

        AssertEqual(OverviewTileLayout.NextBacklightLevel(KeyboardBacklightLevel.Off), KeyboardBacklightLevel.Low, "Backlight Off -> Low");
        AssertEqual(OverviewTileLayout.NextBacklightLevel(KeyboardBacklightLevel.Low), KeyboardBacklightLevel.High, "Backlight Low -> High");
        AssertEqual(OverviewTileLayout.NextBacklightLevel(KeyboardBacklightLevel.High), KeyboardBacklightLevel.Off, "Backlight High -> Off");
        AssertEqual(OverviewTileLayout.NextBacklightLevel(null), KeyboardBacklightLevel.Off, "Backlight null -> Off");

        // Tile clicks must reject an unread state before cycling into the compatibility fallback.
        Assert(!OverviewTileLayout.CanCycleBatteryMode(null), "Battery null cannot cycle");
        Assert(OverviewTileLayout.CanCycleBatteryMode(BatteryProtectionMode.Home), "Battery known can cycle");
        Assert(!OverviewTileLayout.CanCycleBacklight(null), "Backlight null cannot cycle");
        Assert(OverviewTileLayout.CanCycleBacklight(KeyboardBacklightLevel.Low), "Backlight known can cycle");
        Assert(!OverviewTileLayout.CanCycleFnLock(null), "FnLock null cannot cycle");
        Assert(OverviewTileLayout.CanCycleFnLock(FnLockMode.FunctionKeys), "FnLock known can cycle");

        AssertEqual(OverviewTileLayout.NextWinKeyLockMode(WinKeyLockMode.Normal), WinKeyLockMode.BlockStandalone, "WinKey Normal -> BlockStandalone");
        AssertEqual(OverviewTileLayout.NextWinKeyLockMode(WinKeyLockMode.BlockStandalone), WinKeyLockMode.Normal, "WinKey BlockStandalone -> Normal");
        AssertEqual(OverviewTileLayout.NextWinKeyLockMode(WinKeyLockMode.BlockAll), WinKeyLockMode.Normal, "WinKey BlockAll -> Normal");
        AssertEqual(OverviewTileLayout.NextWinKeyLockMode((WinKeyLockMode)99), WinKeyLockMode.Normal, "WinKey unknown -> Normal");
        foreach (var mode in new[] { WinKeyLockMode.Normal, WinKeyLockMode.BlockStandalone, WinKeyLockMode.BlockAll })
            AssertEqual(OverviewTileLayout.NextWinKeyLockMode(mode) != WinKeyLockMode.BlockAll, true, "NextWinKeyLockMode never returns BlockAll");

        AssertEqual(OverviewTileLayout.NextFnLockMode(FnLockMode.Multimedia), FnLockMode.FunctionKeys, "FnLock Multimedia -> FunctionKeys");
        AssertEqual(OverviewTileLayout.NextFnLockMode(FnLockMode.FunctionKeys), FnLockMode.Multimedia, "FnLock FunctionKeys -> Multimedia");
        AssertEqual(OverviewTileLayout.NextFnLockMode(null), FnLockMode.Multimedia, "FnLock null -> Multimedia");

        AssertEqual(OverviewTileLayout.NextEyeCareColorMode(EyeCareColorMode.Off), EyeCareColorMode.Ebook, "EyeCareColorMode Off -> Ebook");
        AssertEqual(OverviewTileLayout.NextEyeCareColorMode(EyeCareColorMode.Ebook), EyeCareColorMode.Comfort, "EyeCareColorMode Ebook -> Comfort");
        AssertEqual(OverviewTileLayout.NextEyeCareColorMode(EyeCareColorMode.Comfort), EyeCareColorMode.Off, "EyeCareColorMode Comfort -> Off");
        AssertEqual(OverviewTileLayout.NextEyeCareColorMode((EyeCareColorMode)99), EyeCareColorMode.Off, "EyeCareColorMode unknown -> Off");

        var spaces = new[] { EyeCareColorSpace.Native, EyeCareColorSpace.Srgb, EyeCareColorSpace.P3 };
        AssertEqual(OverviewTileLayout.NextColorSpace(EyeCareColorSpace.Native, spaces), EyeCareColorSpace.Srgb, "ColorSpace Native -> Srgb");
        AssertEqual(OverviewTileLayout.NextColorSpace(EyeCareColorSpace.Srgb, spaces), EyeCareColorSpace.P3, "ColorSpace Srgb -> P3");
        AssertEqual(OverviewTileLayout.NextColorSpace(EyeCareColorSpace.P3, spaces), EyeCareColorSpace.Native, "ColorSpace P3 -> Native");
        AssertEqual(OverviewTileLayout.NextColorSpace((EyeCareColorSpace)999, spaces), EyeCareColorSpace.Native, "ColorSpace unknown -> first available");
        AssertEqual(
            OverviewTileLayout.NextColorSpace(EyeCareColorSpace.Srgb, Array.Empty<EyeCareColorSpace>()),
            EyeCareColorSpace.Srgb,
            "ColorSpace empty available returns current unchanged");
        var allSpaces = new[]
        {
            EyeCareColorSpace.Native, EyeCareColorSpace.Srgb, EyeCareColorSpace.P3, EyeCareColorSpace.CinemaD65,
            EyeCareColorSpace.CinemaDci, EyeCareColorSpace.Hdtv, EyeCareColorSpace.Sdtv, EyeCareColorSpace.Sdtv9300,
            EyeCareColorSpace.SdtvPal, EyeCareColorSpace.GraphicDesign, EyeCareColorSpace.PhotographyPrinting,
            EyeCareColorSpace.GamePro, EyeCareColorSpace.MagicP3, EyeCareColorSpace.MagicVivid
        };
        AssertEqual(allSpaces.Length, 14, "full color space list has 14 entries");
        var csLoop = EyeCareColorSpace.Native;
        for (int i = 0; i < 14; i++)
        {
            csLoop = OverviewTileLayout.NextColorSpace(csLoop, allSpaces);
            AssertEqual(allSpaces.Contains(csLoop), true, "ColorSpace cycle stays within available list");
        }
        AssertEqual(csLoop, EyeCareColorSpace.Native, "ColorSpace 14-step cycle returns to start");

        AssertEqual(OverviewTileLayout.NextTouchpadPressure(TouchpadPressureSensitivity.Low), TouchpadPressureSensitivity.High, "Pressure Low -> High");
        AssertEqual(OverviewTileLayout.NextTouchpadPressure(TouchpadPressureSensitivity.High), TouchpadPressureSensitivity.Low, "Pressure High -> Low");
        AssertEqual(OverviewTileLayout.NextTouchpadPressure(null), TouchpadPressureSensitivity.Low, "Pressure null -> Low");
        AssertEqual(OverviewTileLayout.NextTouchpadPressure((TouchpadPressureSensitivity)99), TouchpadPressureSensitivity.Low, "Pressure unknown -> Low");

        AssertEqual(OverviewTileLayout.NextTouchpadHaptics(TouchpadHapticsLevel.Low), TouchpadHapticsLevel.Medium, "Haptics Low -> Medium");
        AssertEqual(OverviewTileLayout.NextTouchpadHaptics(TouchpadHapticsLevel.Medium), TouchpadHapticsLevel.High, "Haptics Medium -> High");
        AssertEqual(OverviewTileLayout.NextTouchpadHaptics(TouchpadHapticsLevel.High), TouchpadHapticsLevel.Low, "Haptics High -> Low");
        AssertEqual(OverviewTileLayout.NextTouchpadHaptics(null), TouchpadHapticsLevel.Low, "Haptics null -> Low");
        AssertEqual(OverviewTileLayout.NextTouchpadHaptics((TouchpadHapticsLevel)99), TouchpadHapticsLevel.Low, "Haptics unknown -> Low");

        AssertEqual(OverviewTileLayout.NextMicrophoneScene(MicrophoneScene.Single), MicrophoneScene.Group, "Mic Single -> Group");
        AssertEqual(OverviewTileLayout.NextMicrophoneScene(MicrophoneScene.Group), MicrophoneScene.Ambient, "Mic Group -> Ambient");
        AssertEqual(OverviewTileLayout.NextMicrophoneScene(MicrophoneScene.Ambient), MicrophoneScene.Single, "Mic Ambient -> Single");
        AssertEqual((int)OverviewTileLayout.NextMicrophoneScene(MicrophoneScene.Group), 19, "Mic underlying value 3 -> 19");
        AssertEqual((int)OverviewTileLayout.NextMicrophoneScene(MicrophoneScene.Single), 3, "Mic underlying value 2 -> 3");
        AssertEqual((int)OverviewTileLayout.NextMicrophoneScene(MicrophoneScene.Ambient), 2, "Mic underlying value 19 -> 2");
        AssertEqual(OverviewTileLayout.NextMicrophoneScene(null), MicrophoneScene.Single, "Mic null -> Single");
        AssertEqual(OverviewTileLayout.NextMicrophoneScene((MicrophoneScene)7), MicrophoneScene.Single, "Mic unknown -> Single");

        var pair = new[] { AudioProfile.Movie, AudioProfile.Game };
        AssertEqual(OverviewTileLayout.NextSpeakerProfile(AudioProfile.Movie, pair), AudioProfile.Game, "Speaker Movie -> Game");
        AssertEqual(OverviewTileLayout.NextSpeakerProfile(AudioProfile.Game, pair), AudioProfile.Movie, "Speaker Game -> Movie");
        AssertEqual(OverviewTileLayout.NextSpeakerProfile(null, pair), AudioProfile.Movie, "Speaker null -> first profile");
        AssertEqual(OverviewTileLayout.NextSpeakerProfile(AudioProfile.Game, new[] { AudioProfile.Movie }), AudioProfile.Movie, "Speaker current not in list -> first");
        AssertEqual(OverviewTileLayout.NextSpeakerProfile(AudioProfile.Movie, Array.Empty<AudioProfile>()).HasValue, false, "Speaker empty list -> null");
        AssertEqual(OverviewTileLayout.NextSpeakerProfile(AudioProfile.Movie, null).HasValue, false, "Speaker null list -> null");
    }

    private static void VerifyNavPillMotion()
    {
        var startDown = Motion.ComputeNavPillSpan(10F, 30F, 90F, 110F, 0d);
        AssertEqual(startDown.Top, 10F, "downward pill starts at exact fromTop");
        AssertEqual(startDown.Bottom, 30F, "downward pill starts at exact fromBottom");

        var midDown = Motion.ComputeNavPillSpan(10F, 30F, 90F, 110F, 0.25d);
        AssertEqual(midDown.Bottom - midDown.Top > 20F, true, "downward pill stretches in flight");
        AssertEqual(midDown.Top >= 10F && midDown.Bottom <= 110F, true, "downward pill stays inside travel bounds");

        var endDown = Motion.ComputeNavPillSpan(10F, 30F, 90F, 110F, 1d);
        AssertEqual(endDown.Top, 90F, "downward pill ends at exact toTop");
        AssertEqual(endDown.Bottom, 110F, "downward pill ends at exact toBottom");

        var midUp = Motion.ComputeNavPillSpan(90F, 110F, 10F, 30F, 0.25d);
        AssertEqual(midUp.Bottom - midUp.Top > 20F, true, "upward pill stretches in flight");
        AssertEqual(midUp.Top >= 10F && midUp.Bottom <= 110F, true, "upward pill stays inside travel bounds");

        var endUp = Motion.ComputeNavPillSpan(90F, 110F, 10F, 30F, 1d);
        AssertEqual(endUp.Top, 10F, "upward pill ends at exact toTop");
        AssertEqual(endUp.Bottom, 30F, "upward pill ends at exact toBottom");

        var same = Motion.ComputeNavPillSpan(50F, 70F, 50F, 70F, 0.5d);
        AssertEqual(same.Top, 50F, "stationary pill keeps top");
        AssertEqual(same.Bottom, 70F, "stationary pill keeps bottom");

        // A nine-item rail at 225% used to grow a 46 px pill to nearly 600 px.
        var span = new Motion.NavPillSpan(62, 108);
        foreach (var to in new[] { 897F, 62F, 458F, 897F, 62F })
        {
            for (int ms = 0; ms <= Motion.NavIndicatorMilliseconds; ms++)
            {
                var sample = Motion.ComputeNavPillSpan(span.Top, span.Bottom, to, to + 46,
                    (double)ms / Motion.NavIndicatorMilliseconds);
                AssertEqual(sample.Bottom - sample.Top is >= 45.999F and <= 71.301F, true,
                    "long jumps and mid-flight reversals keep the pill compact");
                AssertEqual(sample.Top >= Math.Min(span.Top, to) && sample.Top <= Math.Max(span.Top, to)
                    && sample.Bottom >= Math.Min(span.Bottom, to + 46) && sample.Bottom <= Math.Max(span.Bottom, to + 46),
                    true, "neither edge overshoots on a reversal");
            }
            span = Motion.ComputeNavPillSpan(span.Top, span.Bottom, to, to + 46, 0.32d);
        }

        var clock = new Motion.NavClock();
        AssertEqual(clock.Advance(90), 0L, "a delayed first paint starts at the source");
        AssertEqual(clock.Advance(98), 8L, "the next frame advances normally");
        AssertEqual(clock.Advance(150), 8L + Motion.LateFrameMilliseconds, "late frames are bounded");
        AssertEqual(clock.Advance(90 + Motion.LimitMilliseconds), (long)Motion.NavIndicatorMilliseconds,
            "a stalled transition settles");
        clock = default;
        AssertEqual(clock.Advance(0), 0L, "a new run resets the clock");
        AssertEqual(clock.Advance(60), (long)Motion.LateFrameMilliseconds, "zero is a valid first timestamp");

        var cStart = Color.FromArgb(255, 20, 40, 60);
        var cEnd = Color.FromArgb(255, 120, 140, 160);
        AssertEqual(Motion.LerpColor(cStart, cEnd, -0.5d), cStart, "LerpColor clamps below 0");
        AssertEqual(Motion.LerpColor(cStart, cEnd, 1.5d), cEnd, "LerpColor clamps above 1");
        AssertEqual(Motion.LerpColor(cStart, cEnd, 0.5d), Color.FromArgb(255, 70, 90, 110), "LerpColor interpolates midpoint");
    }

    private static void VerifyNavSelectionFade()
    {
        using var button = new NavItem("Test", PanelIcon.Overview, iconOnly: true);
        button.Size = new Size(Metrics.Scale(button, Metrics.NavItemWidth), Metrics.Scale(button, Metrics.NavItemHeight));
        using var image = new Bitmap(button.Width, button.Height);
        int Background()
        {
            button.DrawToBitmap(image, button.ClientRectangle);
            return image.GetPixel(button.Width * 7 / 8, button.Height / 2).ToArgb();
        }

        button.Checked = true;
        AssertEqual(Background(), AppTheme.Sidebar.ToArgb(), "native check cannot reveal the next selection");
        button.BeginSelectionFade();
        button.SetSelectionProgress(true, 0.5);
        var half = Background();
        AssertEqual(half, Motion.LerpColor(AppTheme.Sidebar, AppTheme.Surface, 0.5).ToArgb(), "mid-fade fill");
        button.Checked = false;
        button.BeginSelectionFade();
        button.SetSelectionProgress(false, 0);
        AssertEqual(Background(), half, "redirect starts from the live fill");
        button.SetSelectionProgress(false, 0.5);
        AssertEqual(Background(), Motion.LerpColor(AppTheme.Sidebar, AppTheme.Surface, 0.25).ToArgb(),
            "a third selection fades earlier items out");
        button.SetSelectionProgress(false, 1);
        AssertEqual(Background(), AppTheme.Sidebar.ToArgb(), "idle endpoint");
        button.SetSelectionProgress(true, 1);
        AssertEqual(Background(), AppTheme.Surface.ToArgb(), "selected endpoint survives early native uncheck");
    }

    private static void VerifyPanelDensity()
    {
        AssertEqual(Metrics.ResolvePanelDensity(470), PanelDensity.Compact, "default floating height is compact");
        AssertEqual(Metrics.ResolvePanelDensity(690), PanelDensity.Standard, "default docked height is standard");
        AssertEqual(Metrics.ResolvePanelDensity(539), PanelDensity.Compact, "below compact threshold is compact");
        AssertEqual(Metrics.ResolvePanelDensity(564), PanelDensity.Standard, "at standard threshold is standard");
        AssertEqual(Metrics.ResolvePanelDensity(550, PanelDensity.Compact), PanelDensity.Compact,
            "hysteresis keeps compact inside deadband");
        AssertEqual(Metrics.ResolvePanelDensity(550, PanelDensity.Standard), PanelDensity.Standard,
            "hysteresis keeps standard inside deadband");
        AssertEqual(Metrics.ResolvePanelDensity(564, PanelDensity.Compact), PanelDensity.Standard,
            "crossing upper threshold switches to standard");
        AssertEqual(Metrics.ResolvePanelDensity(539, PanelDensity.Standard), PanelDensity.Compact,
            "crossing lower threshold switches to compact");
        AssertEqual(Metrics.ResolvePanelDensity(551), PanelDensity.Compact, "initial midpoint below half is compact");
        AssertEqual(Metrics.ResolvePanelDensity(552), PanelDensity.Standard, "initial midpoint at half is standard");
    }

    private static void VerifyAdaptiveTileGrid()
    {
        AssertEqual(OverviewTileLayout.ResolveColumnCount(0, 800), 1, "zero tiles use 1 column");
        AssertEqual(OverviewTileLayout.ResolveColumnCount(1, 800), 1, "single tile uses 1 column");
        AssertEqual(OverviewTileLayout.ResolveColumnCount(2, 626), 2, "two tiles on wide float use 2 columns");
        AssertEqual(OverviewTileLayout.ResolveColumnCount(4, 626), 2, "four tiles stay balanced in 2 columns");
        AssertEqual(OverviewTileLayout.ResolveColumnCount(6, 486), 2, "six tiles on 620pt docked panel stay 2 columns");
        AssertEqual(OverviewTileLayout.ResolveColumnCount(6, 626), 3, "six tiles on 760pt floating panel use 3x2");
        AssertEqual(OverviewTileLayout.ResolveColumnCount(7, 626), 3, "seven tiles on wide float use 3 columns");
        AssertEqual(OverviewTileLayout.ResolveColumnCount(8, 626), 3, "eight tiles on 760pt float cap at 3 columns");
        AssertEqual(OverviewTileLayout.ResolveColumnCount(8, 820), 4, "eight tiles on ultra-wide float use 4 columns");
        AssertEqual(OverviewTileLayout.ResolveColumnCount(6, 320), 1, "narrow width falls back to 1 column");

        // 3-column focus movement on 5 tiles: [0,1,2 / 3,4]
        AssertEqual(OverviewTileLayout.MoveFocusIndex(0, 5, 3, 0, -1), (int?)null, "left edge stops");
        AssertEqual(OverviewTileLayout.MoveFocusIndex(0, 5, 3, 0, 1), (int?)1, "right moves inside row");
        AssertEqual(OverviewTileLayout.MoveFocusIndex(2, 5, 3, 0, 1), (int?)null, "right edge of 3-col stops");
        AssertEqual(OverviewTileLayout.MoveFocusIndex(3, 5, 3, 0, -1), (int?)null, "row-2 left edge stops");
        AssertEqual(OverviewTileLayout.MoveFocusIndex(4, 5, 3, 0, 1), (int?)null, "last partial-row tile stops right");
        AssertEqual(OverviewTileLayout.MoveFocusIndex(1, 5, 3, 1, 0), (int?)4, "down moves by column count");
        AssertEqual(OverviewTileLayout.MoveFocusIndex(2, 5, 3, 1, 0), (int?)null, "down into empty slot stops");
        AssertEqual(OverviewTileLayout.MoveFocusIndex(4, 5, 3, -1, 0), (int?)1, "up moves by column count");

        // Insert edge destination rules
        AssertEqual(OverviewTileLayout.ComputeInsertDestination(1, 1, false), 1, "same tile left is no-op");
        AssertEqual(OverviewTileLayout.ComputeInsertDestination(1, 0, true), 1, "after previous tile is no-op");
        AssertEqual(OverviewTileLayout.ComputeInsertDestination(1, 2, false), 1, "before next tile is no-op");
        AssertEqual(OverviewTileLayout.ComputeInsertDestination(0, 2, false), 1, "drag 0 before 2 lands at 1");
        AssertEqual(OverviewTileLayout.ComputeInsertDestination(0, 2, true), 2, "drag 0 after 2 lands at 2");
        AssertEqual(OverviewTileLayout.ComputeInsertDestination(3, 1, false), 1, "drag 3 before 1 lands at 1");
        AssertEqual(OverviewTileLayout.ComputeInsertDestination(3, 1, true), 2, "drag 3 after 1 lands at 2");
    }

    private static void VerifyOverviewReadAndScheduleRecovery()
    {
        VerifyCallNoiseToggleRead();
        VerifyMicMuteReadBurst();
        VerifyBacklightScheduleRecovery();
    }

    private static void VerifyCallNoiseToggleRead()
    {
        var reader = new CallNoiseReductionController.SingleFlightBoolReader();
        using var release = new System.Threading.ManualResetEventSlim();
        var live = reader.ReadSharedAsync(() =>
        {
            Assert(release.Wait(TimeSpan.FromSeconds(5)), "live call noise read was not released");
            return null;
        });
        var targets = new List<bool>();
        Task<(HardwareApplyOutcome, string?)> Apply(bool target)
        {
            targets.Add(target);
            AudioController.EndCallNoiseWrite();
            return Task.FromResult<(HardwareApplyOutcome, string?)>((HardwareApplyOutcome.Applied, null));
        }

        Task<bool?> Read(TimeSpan timeout) => AudioController.ReadCallNoiseReductionAsync(
            () => reader.ReadSharedAsync(() => throw new Exception("duplicate live read")), timeout);

        try
        {
            AssertEqual(reader.ReadOrCached(() => false, () => true), (bool?)true, "nonblocking read sees a stale display value");
            var refresh = Read(TimeSpan.FromSeconds(5));
            Assert(!refresh.IsCompleted, "background refresh waits for the live value");

            var timedOut = AudioController.ToggleCallNoiseReductionCoreAsync(
                () => Read(TimeSpan.Zero), () => true, Apply).GetAwaiter().GetResult();
            AssertEqual(timedOut.Outcome, HardwareApplyOutcome.Failed, "reading timeout returns a failure");
            Assert(!AudioController.IsCallNoiseWriteInFlight && !live.IsCompleted && targets.Count == 0,
                "reading timeout frees the write slot without terminating the shared read or issuing a write");

            var retried = AudioController.ToggleCallNoiseReductionCoreAsync(
                () => Read(TimeSpan.FromSeconds(5)), () => true, Apply);
            Assert(AudioController.IsCallNoiseWriteInFlight && !retried.IsCompleted, "retry holds the write slot while joining the same read");
            Assert(!AudioController.TryBeginCallNoiseWrite(), "device-change replay cannot intervene during target selection");
            release.Set();
            AssertEqual(refresh.GetAwaiter().GetResult(), (bool?)null, "refresh discards the stale display value");
            AssertEqual(retried.GetAwaiter().GetResult().Outcome, HardwareApplyOutcome.Failed, "an unknown live state cannot choose a target");
            Assert(targets.Count == 0 && !AudioController.IsCallNoiseWriteInFlight, "late and unknown reads issue no write");

            var removed = AudioController.ToggleCallNoiseReductionCoreAsync(
                () => Task.FromResult<bool?>(true), () => false, Apply).GetAwaiter().GetResult();
            Assert(removed.Target is null && targets.Count == 0 && !AudioController.IsCallNoiseWriteInFlight,
                "a removed tile cannot apply a target resolved by its old read");

            var recovered = AudioController.ToggleCallNoiseReductionCoreAsync(
                () => Task.FromResult<bool?>(false), () => true, Apply).GetAwaiter().GetResult();
            AssertEqual(recovered.Outcome, HardwareApplyOutcome.Applied, "a successful read recovers the toggle");
            Assert(targets.SequenceEqual(new[] { true }), "only the inverse of the current live value is written");
        }
        finally
        {
            release.Set();
            live.GetAwaiter().GetResult();
        }
    }

    private static void VerifyMicMuteReadBurst()
    {
        var reads = new MicMuteService.MuteStateReads();
        using var release = new System.Threading.ManualResetEventSlim();
        var count = 0;
        bool? Read()
        {
            if (System.Threading.Interlocked.Increment(ref count) == 1)
            {
                Assert(release.Wait(TimeSpan.FromSeconds(5)), "microphone read was not released");
                throw new InvalidOperationException("simulated capture error");
            }
            return true;
        }

        var first = reads.ReadAsync(Read);
        var followUp = reads.ReadAsync(Read);
        try
        {
            for (var i = 0; i < 20; i++)
                Assert(ReferenceEquals(followUp, reads.ReadAsync(Read)), "a burst shares a single pending microphone read");
            Assert(!first.IsCompleted && !followUp.IsCompleted, "no follow-up can finish while the first native read is stalled");
        }
        finally
        {
            release.Set();
        }

        try
        {
            first.GetAwaiter().GetResult();
            throw new Exception("the first microphone read should fail");
        }
        catch (InvalidOperationException exception) when (exception.Message == "simulated capture error")
        {
        }
        AssertEqual(followUp.GetAwaiter().GetResult(), (bool?)true, "the queued read runs after a fault");
        AssertEqual(count, 2, "only the initial microphone read and one follow-up run");
    }

    private static void VerifyBacklightScheduleRecovery()
    {
        bool? persisted = null;
        var timerArmed = false;
        var rearmed = 0;
        HardwareApplyOutcome Change(
            bool? target, Func<Task<(HardwareApplyOutcome, string?)>> apply, Action? reconcile = null)
            => BacklightScheduleService.ApplyScheduleChangeWithTimerAsync(
                target, () => persisted == true, value => persisted = value, apply, reconcile ?? (() =>
                {
                    timerArmed = persisted == true;
                    rearmed++;
                })).GetAwaiter().GetResult().Outcome;

        static Task<(HardwareApplyOutcome, string?)> Result(HardwareApplyOutcome outcome)
            => Task.FromResult<(HardwareApplyOutcome, string?)>((outcome, null));

        AssertEqual(Change(true, () => Result(HardwareApplyOutcome.Applied)), HardwareApplyOutcome.Applied, "fresh install enables scheduling");
        Assert(persisted == true && timerArmed, "enabling persists the switch and arms the timer");

        // Model a previously saved enabled schedule after restart.
        timerArmed = false;
        try
        {
            Change(false, () => Task.FromException<(HardwareApplyOutcome, string?)>(new InvalidOperationException("simulated apply error")));
            throw new Exception("the schedule error should propagate");
        }
        catch (InvalidOperationException exception) when (exception.Message == "simulated apply error")
        {
        }
        Assert(persisted == true && timerArmed && rearmed == 2, "an exception restores the stored switch and timer");

        AssertEqual(Change(false, () => Result(HardwareApplyOutcome.Applied)), HardwareApplyOutcome.Applied, "disabling after rollback succeeds");
        Assert(persisted == false && !timerArmed, "disabling stops the timer");
        AssertEqual(Change(true, () => Result(HardwareApplyOutcome.Declined)), HardwareApplyOutcome.Declined, "declining re-enable preserves the outcome");
        Assert(persisted == false && !timerArmed, "a refused re-enable leaves the timer off");
        AssertEqual(Change(true, () => Result(HardwareApplyOutcome.Applied),
            () => throw new InvalidOperationException("simulated timer error")), HardwareApplyOutcome.Applied,
            "a timer error does not turn a confirmed write into a failed write");
        Assert(persisted == true, "a confirmed change is retained");

        persisted = false;
        AssertEqual(Change(null, () => Result(HardwareApplyOutcome.Applied)), HardwareApplyOutcome.Applied, "a parameter refresh keeps an external switch change");
        Assert(persisted == false && !timerArmed, "the timer follows the effective setting after an outside change");
        AssertEqual(Change(true, () => Result(HardwareApplyOutcome.Applied)), HardwareApplyOutcome.Applied, "a later retry can restore scheduling");
        Assert(persisted == true && timerArmed, "the timer can be re-armed after recovery");
    }

    private static void VerifyCallNoiseSyncScheduling()
    {
        var clock = new ManualTimerProvider();
        var completed = new CallNoiseSyncOutcome(CallNoiseSyncAttemptResult.Completed);
        Func<CallNoiseSyncOutcome> runSync = () => completed;
        var calls = 0;
        var errors = 0;
        var subscriptions = 0;
        var unsubscriptions = 0;
        var failSubscribe = true;
        var backendAvailable = false;
        var probeInFlight = false;
        var writeInFlight = false;
        Action? backendResolved = null;
        Action? probeFailed = null;
        Action<bool, CallNoiseReductionWriteStatus>? writeCompleted = null;

        using var service = new CallNoiseSyncService(
            _ => { calls++; return runSync(); },
            () => backendAvailable,
            () => probeInFlight,
            () => 60,
            () => writeInFlight,
            (_, _) => errors++,
            (onResolved, onFailed, onCompleted) =>
            {
                if (failSubscribe)
                {
                    failSubscribe = false;
                    throw new InvalidOperationException("simulated subscription failure");
                }

                subscriptions++;
                backendResolved = onResolved;
                probeFailed = onFailed;
                writeCompleted = onCompleted;
            },
            (_, _, _) => unsubscriptions++,
            () => true,
            debounceMilliseconds: 20,
            busyRetryMilliseconds: 25,
            probeCooldownRetryMilliseconds: 25,
            readErrorRetryMilliseconds: 25,
            maxBusyRetries: 2,
            maxProbeCooldownRetries: 1,
            maxReadErrorRetries: 2,
            timeProvider: clock);

        void ScheduleAndRun(string reason)
        {
            calls = 0;
            service.ScheduleSync(reason);
            clock.Advance(19);
            AssertEqual(calls, 0, "sync cannot run before debounce expires");
            clock.Advance(1);
            AssertEqual(calls, 1, "sync runs at the scheduled debounce boundary");
        }

        service.Start();
        AssertEqual(subscriptions, 0, "failed start leaves no active subscription");
        AssertEqual(unsubscriptions, 1, "failed start unsubscribes");
        service.ScheduleSync("failed-start");
        clock.Advance(100);
        AssertEqual(calls, 0, "failed start cannot schedule replay");
        service.Start();
        service.Start();
        AssertEqual(subscriptions, 1, "start can recover and subscribes only once");

        runSync = () => throw new InvalidOperationException("simulated timer failure");
        ScheduleAndRun("throw-on-tick");
        AssertEqual(errors, 2, "one subscription error and one timer error were logged");
        runSync = () => completed;
        ScheduleAndRun("after-error");

        // Probe launched by this event waits for its own result.
        runSync = () => backendAvailable ? completed : new(
            CallNoiseSyncAttemptResult.DeferredNoBackend, CallNoiseProbeScheduleStatus.Started);
        probeInFlight = true;
        ScheduleAndRun("starts-probe");
        clock.Advance(200);
        AssertEqual(calls, 1, "a running probe does not schedule a blind retry");
        probeInFlight = false;
        probeFailed!.Invoke();
        clock.Advance(200);
        AssertEqual(calls, 1, "failure of the event's own probe ends replay");

        probeInFlight = true;
        ScheduleAndRun("starts-successful-probe");
        backendAvailable = true;
        probeInFlight = false;
        backendResolved!.Invoke();
        clock.Advance(20);
        AssertEqual(calls, 2, "backend resolution replays once");

        // Failure of an earlier probe allows one retry after its remaining cooldown.
        backendAvailable = false;
        probeInFlight = true;
        runSync = () => new(CallNoiseSyncAttemptResult.DeferredNoBackend,
            calls == 1 ? CallNoiseProbeScheduleStatus.InFlight : CallNoiseProbeScheduleStatus.Started);
        ScheduleAndRun("existing-probe");
        probeInFlight = false;
        probeFailed!.Invoke();
        clock.Advance(59);
        AssertEqual(calls, 1, "an existing probe's retry waits for the remaining cooldown");
        probeInFlight = true;
        clock.Advance(1);
        AssertEqual(calls, 2, "the delayed retry fires at the cooldown boundary");
        probeInFlight = false;
        probeFailed!.Invoke();
        clock.Advance(200);
        AssertEqual(calls, 2, "failure of the retried probe does not schedule another retry");

        writeInFlight = true;
        runSync = () => writeInFlight ? new(CallNoiseSyncAttemptResult.DeferredBusy) : completed;
        ScheduleAndRun("write-in-flight");
        writeInFlight = false;
        writeCompleted!.Invoke(true, CallNoiseReductionWriteStatus.Applied);
        clock.Advance(20);
        AssertEqual(calls, 2, "write completion replays at the debounce boundary");
        clock.Advance(200);
        AssertEqual(calls, 2, "write completion replaces the pending busy retry");

        writeInFlight = true;
        ScheduleAndRun("stuck-busy");
        clock.Advance(24);
        AssertEqual(calls, 1, "busy replay waits for the retry delay");
        clock.Advance(1);
        AssertEqual(calls, 2, "first busy retry fires");
        clock.Advance(25);
        AssertEqual(calls, 3, "second busy retry fires");
        clock.Advance(200);
        AssertEqual(calls, 3, "busy replay stops at its retry limit");
        writeInFlight = false;

        runSync = () => new(CallNoiseSyncAttemptResult.DeferredNoBackend, CallNoiseProbeScheduleStatus.Cooldown, 60);
        ScheduleAndRun("stay-cooldown");
        clock.Advance(59);
        AssertEqual(calls, 1, "the reported cooldown takes precedence over the default");
        clock.Advance(1);
        AssertEqual(calls, 2, "backend cooldown retries once");
        clock.Advance(200);
        AssertEqual(calls, 2, "backend cooldown respects its retry limit");

        runSync = () => new(CallNoiseSyncAttemptResult.DeferredReadError);
        ScheduleAndRun("read-error");
        clock.Advance(25);
        AssertEqual(calls, 2, "first read-error retry fires");
        clock.Advance(25);
        AssertEqual(calls, 3, "second read-error retry fires");
        clock.Advance(200);
        AssertEqual(calls, 3, "read-error replay stops at its retry limit");

        service.ScheduleSync("pending-at-dispose");
        service.Dispose();
        service.Dispose();
        AssertEqual(unsubscriptions, 2, "successful start is unsubscribed exactly once");
        backendResolved!.Invoke();
        probeFailed!.Invoke();
        writeCompleted!.Invoke(true, CallNoiseReductionWriteStatus.Applied);
        service.ScheduleSync("after-dispose");
        clock.Advance(200);
        AssertEqual(calls, 3, "dispose cancels pending replay and drops late callbacks");
    }

    private static void VerifyCallNoiseSyncSystemTimer()
    {
        var tick = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var service = new CallNoiseSyncService(
            reason =>
            {
                tick.TrySetResult(reason);
                return new CallNoiseSyncOutcome(CallNoiseSyncAttemptResult.Completed);
            },
            () => true, () => false, () => 0, () => false,
            (message, exception) => tick.TrySetException(new InvalidOperationException(message, exception)),
            (_, _, _) => { }, (_, _, _) => { }, () => true,
            debounceMilliseconds: 20,
            busyRetryMilliseconds: 25,
            probeCooldownRetryMilliseconds: 25,
            readErrorRetryMilliseconds: 25,
            maxBusyRetries: 0,
            maxProbeCooldownRetries: 0,
            maxReadErrorRetries: 0);

        service.Start();
        service.ScheduleSync("system-timer");
        AssertEqual(tick.Task.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult(), "system-timer",
            "the real system timer invokes the production debounce callback");
    }

    private sealed class ManualTimerProvider : TimeProvider
    {
        private TimeSpan _now;
        private ManualTimer? _timer;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Assert(_timer is null || _timer.IsDisposed, "there is only one active debounce timer");
            _timer = new ManualTimer(this, callback, state);
            _timer.Change(dueTime, period);
            return _timer;
        }

        internal void Advance(int milliseconds)
        {
            var target = _now + TimeSpan.FromMilliseconds(milliseconds);
            var ticks = 0;
            while (_timer is { Due: { } due } timer && due <= target)
            {
                Assert(++ticks <= 100, "the debounce callback must not loop at the same time");
                _now = due;
                timer.Fire();
            }
            _now = target;
        }

        private sealed class ManualTimer(ManualTimerProvider clock, TimerCallback callback, object? state) : ITimer
        {
            internal bool IsDisposed { get; private set; }
            internal TimeSpan? Due { get; private set; }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                if (IsDisposed)
                    return false;

                AssertEqual(period, Timeout.InfiniteTimeSpan, "debounce uses a one-shot timer");
                Due = dueTime == Timeout.InfiniteTimeSpan ? null : clock._now + dueTime;
                return true;
            }

            internal void Fire()
            {
                Due = null;
                callback(state);
            }

            public void Dispose()
            {
                Due = null;
                IsDisposed = true;
            }

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }

    private static async Task VerifyTouchscreenTileReplacement()
    {
        var originalWrite = new TaskCompletionSource<(HardwareApplyOutcome, string?)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var read = Task.FromResult<bool?>(true);
        var writes = new List<bool>();
        var starts = 0;
        var tile = new TouchscreenShortcut(() => read, off =>
        {
            writes.Add(off);
            return writes.Count == 1 ? originalWrite.Task : Task.FromResult<(HardwareApplyOutcome, string?)>((HardwareApplyOutcome.Applied, null));
        });
        Action beginWrite = () => starts++;

        tile.SetPresent(true);
        Assert(await tile.RefreshAsync(), "the original tile receives its live reading");
        var oldToggle = tile.ToggleAsync(beginWrite);
        Assert(!oldToggle.IsCompleted && writes.SequenceEqual(new[] { true }), "the original tile issued one disable request");
        tile.SetPresent(false);
        tile.SetPresent(true);
        Assert(!await tile.RefreshAsync(), "a re-added tile cannot read during the old write");
        Assert(await tile.ToggleAsync(beginWrite) is null, "a re-added tile cannot start a write while the old write is running");

        originalWrite.SetResult((HardwareApplyOutcome.Applied, null));
        Assert(await oldToggle is null, "old completion does not report an applied result to the new tile");
        Assert(tile.Enabled is null, "old completion does not populate the new tile");

        var pendingRead = new TaskCompletionSource<bool?>(TaskCreationOptions.RunContinuationsAsynchronously);
        read = pendingRead.Task;
        var refresh = tile.RefreshAsync();
        Assert(await tile.ToggleAsync(beginWrite) is null, "clicking before a fresh read issues no second write");
        AssertEqual(writes.Count, 1, "no extra device command was sent");
        pendingRead.SetResult(false);
        Assert(await refresh && tile.Enabled == false, "the new tile receives the fresh disabled state");
        var applied = await tile.ToggleAsync(beginWrite);
        Assert(applied is { Outcome: HardwareApplyOutcome.Applied } && tile.Enabled == true,
            "the replacement tile can toggle once it knows the device state");
        Assert(writes.SequenceEqual(new[] { true, false }) && starts == 2, "only the original disable and confirmed re-enable were sent");

        var removedRead = new TaskCompletionSource<bool?>(TaskCreationOptions.RunContinuationsAsynchronously);
        read = removedRead.Task;
        var obsoleteRefresh = tile.RefreshAsync();
        tile.SetPresent(false);
        tile.SetPresent(true);
        read = Task.FromResult<bool?>(true);
        Assert(await tile.RefreshAsync(), "the current tile accepts its own reading");
        removedRead.SetResult(false);
        Assert(!await obsoleteRefresh && tile.Enabled == true, "a delayed read cannot update a re-added tile");
    }

    private static void VerifyPowerUnlockCommand()
    {
        var elevated = PrivilegedHardware.ResolveElevationArgument(PrivilegedHardware.PowerUnlockTaskArgument);
        AssertEqual(elevated, PrivilegedHardware.PowerUnlockElevationArgument, "performance fallback uses the hardware-only entry");
        AssertEqual(PrivilegedHardware.ResolveElevationArgument("--apply-battery-mode"), "--set-battery-mode",
            "the fallback convention for other commands is preserved");

        bool? firmwareActive = null;
        bool? manualPreference = null;
        var hardwareWrites = 0;
        var preferenceWrites = 0;
        var registrations = 0;
        var operations = new Program.PowerUnlockOperations(
            enabled => { firmwareActive = enabled; hardwareWrites++; },
            enabled => { manualPreference = enabled; preferenceWrites++; },
            () => registrations++);

        AssertEqual(Program.RunCommand([elevated, "true"], operations), 0, "automatic elevation succeeds");
        Assert(firmwareActive == true && manualPreference is null && hardwareWrites == 1
            && preferenceWrites == 0 && registrations == 1, "elevation applies hardware and registers without creating a preference");

        AssertEqual(Program.RunCommand(["--set-power-unlock", "false"], operations), 0, "the explicit CLI command succeeds");
        Assert(firmwareActive == false && manualPreference == false && preferenceWrites == 1 && registrations == 2,
            "the manual command stores its preference and registers");

        AssertEqual(Program.RunCommand([elevated, "true"], operations), 0, "elevation succeeds with an existing manual preference");
        Assert(firmwareActive == true && manualPreference == false && preferenceWrites == 1 && registrations == 3,
            "elevation does not overwrite the existing manual preference");

        manualPreference = true; // Simulate a preference loaded from another process.
        AssertEqual(Program.RunCommand([PrivilegedHardware.PowerUnlockTaskArgument, "false"], operations), 0, "the task command succeeds");
        Assert(firmwareActive == false && manualPreference == true && preferenceWrites == 1 && registrations == 3,
            "the task changes hardware without persisting a preference or registering again");
        AssertEqual(Program.RunCommand([elevated, "invalid"], operations), 2, "invalid elevated values retain the argument error code");
        Assert(hardwareWrites == 4 && preferenceWrites == 1 && registrations == 4,
            "invalid input does not write hardware or preferences and still attempts registration");
    }

    private static void VerifyPerformanceRejection()
    {
        const string argument = PrivilegedHardware.PowerUnlockTaskArgument;
        const string elevated = PrivilegedHardware.PowerUnlockElevationArgument;
        var writes = 0;
        var registrations = 0;
        var operations = new Program.PowerUnlockOperations(
            _ => { writes++; throw new PerformanceRejectedException("firmware refused"); },
            _ => throw new Exception("refusal must not persist manual preferences"), () => registrations++);
        var code = Program.RunCommand([elevated, "true"], operations);
        Assert(code == PerformanceRejectedException.ExitCode && writes == 1 && registrations == 1,
            "UAC returns a dedicated refusal and still registers once");

        bool Decode(Elevation elevation) =>
            PrivilegedHardware.DecodeCommandResult(argument, ["id", code.ToString(), "refused"], elevation);

        foreach (var uac in new[] { false, true })
        {
            var tasks = 0;
            var prompts = 0;
            var (outcome, error) = HardwareCommand.ApplyInlineAsync(() =>
            {
                tasks++;
                return Task.FromResult(!uac && Decode(Elevation.Interactive));
            }, () =>
            {
                prompts++;
                PrivilegedHardware.CheckElevatedPerformanceResult(elevated, code);
                return Task.FromResult(code == 0);
            }).GetAwaiter().GetResult();
            Assert(tasks == 1 && prompts == (uac ? 1 : 0)
                && outcome == HardwareApplyOutcome.PerformanceRejected && !string.IsNullOrEmpty(error),
                $"firmware refusal must survive the {(uac ? "UAC" : "task")} path without another write");
            foreach (var target in new WindowsPowerMode?[] { null, WindowsPowerMode.BestPerformance, WindowsPowerMode.Balanced })
            foreach (var current in new[] { true, false })
            foreach (var hunter in new[] { true, false })
            foreach (var allowed in new[] { true, false })
            foreach (var success in new[] { true, false })
            {
                var overlays = 0;
                var notifications = 0;
                var result = PerformanceApplyService.ResolveAfterBiosFailure(outcome, error, target,
                    () => current, () => hunter, () => allowed,
                    m => { Assert(m == target, "original overlay target"); overlays++; return success; },
                    () => notifications++);
                var attempt = current && target.HasValue && (target != WindowsPowerMode.BestPerformance || (!hunter && allowed));
                Assert(overlays == (attempt ? 1 : 0) && notifications == (attempt && success ? 1 : 0)
                    && result.Kind == (attempt && success ? PerformanceApplyKind.WindowsOnly : PerformanceApplyKind.Rejected)
                    && result.Outcome == HardwareApplyOutcome.PerformanceRejected,
                    "only an allowed, current Windows request can fall back and BIOS remains rejected");
            }
        }

        foreach (var failure in new[] { HardwareApplyOutcome.Busy, HardwareApplyOutcome.Failed, HardwareApplyOutcome.Declined })
        {
            var result = PerformanceApplyService.ResolveAfterBiosFailure(failure, null, WindowsPowerMode.BestPerformance,
                () => true, () => false, () => true, _ => throw new Exception("unexpected overlay"),
                () => throw new Exception("unexpected notification"));
            Assert(result.Kind == PerformanceApplyKind.Rejected && result.Outcome == failure,
                "busy, unconfirmed, cancelled and generic failures cannot impersonate a refusal");
        }

        foreach (var current in new[] { true, false })
        {
            var overlays = 0;
            var attempts = 0;
            PerformanceModePolicy.ExecuteAutoBestPerformanceAsync(
                () => false, () => true, () => PowerLineStatus.Online, () => false, () => WindowsPowerMode.Balanced,
                _ => { }, _ => overlays++, () => throw new Exception("unexpected sync"), false,
                () => Task.FromResult(PerformanceReadiness.Ready), () => attempts == 0 || current,
                () => PerformanceModePolicy.TryAutomaticBiosChangeAsync(() =>
                {
                    attempts++;
                    return Task.FromResult(Decode(Elevation.AutomaticPower));
                })).GetAwaiter().GetResult();
            Assert(attempts == 1 && overlays == (current ? 1 : 0),
                "auto refusal rechecks the generation before setting Windows mode");
        }

        foreach (var failure in new Exception[] { new HardwareCommandBusyException("busy"),
            new HardwareCommandUnconfirmedException("unknown"), new PrivilegedCommandException("generic") })
        {
            try
            {
                PerformanceModePolicy.TryAutomaticBiosChangeAsync(() => Task.FromException<bool>(failure))
                    .GetAwaiter().GetResult();
                throw new Exception("unexpected automatic fallback");
            }
            catch (Exception exception) when (ReferenceEquals(exception, failure)) { }
        }
    }

    private static void VerifyWakeCommandResults()
    {
        Assert(!PrivilegedHardware.ResolveMissingResult(Elevation.Recovery, withdrawn: true),
            "atomically withdrawn wake command can retry");
        Assert(!PrivilegedHardware.ResolveMissingResult(Elevation.Never, withdrawn: false),
            "ordinary silent reads retain their best-effort contract");
        foreach (var elevation in new[] { Elevation.Recovery, Elevation.AutomaticPower, Elevation.Interactive })
        foreach (var result in new string[]?[] { null, ["id"], ["id", "unexpected"] })
        {
            try
            {
                if (elevation == Elevation.Recovery)
                {
                    PrivilegedHardware.TryRunResumeStateTaskSilentlyAsync(KeyboardBacklightLevel.Low, 60, null,
                        execute: (policy, command, payload, timeout) =>
                        {
                            Assert(command == "--apply-resume-state" && payload == "Low,60,none" && timeout >= 30_000,
                                "wake command preserves payload and timeout");
                            return PrivilegedHardware.DecodeCommandResult(command, result, policy);
                        }).GetAwaiter().GetResult();
                }
                else
                {
                    PrivilegedHardware.DecodeCommandResult("other", result, elevation);
                }
                throw new Exception($"unknown {elevation} command result must not be retryable");
            }
            catch (HardwareCommandUnconfirmedException)
            {
                var outcome = WakeAttemptOutcome.Unconfirmed;
                var timers = 0;
                var recovery = WakeRecoveryPolicy.FinishBacklightAsync(outcome, () => timers++,
                    () => throw new Exception("unconfirmed write repeated")).GetAwaiter().GetResult();
                Assert(!WakeRecoveryPolicy.ShouldContinueAttempts(0, 3, outcome, true, false)
                    && recovery == WakePowerRecovery.WindowsOnly && timers == 1,
                    "missing result after pickup stops retries and allows only timer and overlay");
            }
        }
        Assert(PrivilegedHardware.DecodeCommandResult("wake", ["id", "0"], Elevation.Recovery),
            "confirmed wake result is still successful");
    }

    private static void VerifyPerformanceRollback()
    {
        var active = true;
        WindowsPowerMode? snapshot = WindowsPowerMode.BestPowerEfficiency;
        var readbacks = 0;
        var windowsRestores = 0;
        var windowsRestoreSucceeds = true;

        PerformanceApplyResult Rollback(Func<Task<bool>> disable)
            => PerformanceApplyService.RollbackInvalidEnableAsync(
                disable,
                value => active = value,
                () =>
                {
                    windowsRestores++;
                    if (windowsRestoreSucceeds)
                        snapshot = null;
                    return windowsRestoreSucceeds;
                },
                () => readbacks++).GetAwaiter().GetResult();

        var unavailable = Rollback(() => Task.FromResult(false));
        AssertEqual(unavailable.Outcome, HardwareApplyOutcome.Busy, "an unavailable rollback stays unconfirmed");
        Assert(active && snapshot == WindowsPowerMode.BestPowerEfficiency && readbacks == 1 && windowsRestores == 0,
            "failed rollback preserves the last confirmed state and restore snapshot");

        snapshot = WindowsPowerMode.Balanced; // Model a newer externally supplied restore snapshot.
        var unconfirmed = Rollback(() => Task.FromException<bool>(new HardwareCommandUnconfirmedException("simulated timeout")));
        AssertEqual(unconfirmed.Outcome, HardwareApplyOutcome.Busy, "a timed-out rollback stays unconfirmed");
        Assert(active && snapshot == WindowsPowerMode.Balanced && readbacks == 2 && windowsRestores == 0,
            "an unconfirmed result retains the newer snapshot and requests readback");

        windowsRestoreSucceeds = false;
        var overlayFailed = Rollback(() => Task.FromResult(true));
        AssertEqual(overlayFailed.Kind, PerformanceApplyKind.PowerModeSyncFailed, "a failed Windows overlay restore stays visible");
        Assert(!active && snapshot == WindowsPowerMode.Balanced, "confirmed firmware disable keeps the snapshot if Windows restore fails");

        windowsRestoreSucceeds = true;
        var recovered = Rollback(() => Task.FromResult(true));
        AssertEqual(recovered.Kind, PerformanceApplyKind.ConditionsChanged, "confirmed rollback can report that conditions changed");
        Assert(!active && snapshot is null && readbacks == 2 && windowsRestores == 2,
            "the snapshot is cleared only after confirmed firmware disable and Windows restore");
    }

    private static void VerifyReviewFixes()
    {
        // #3: a failed schedule toggle must drop any queued parameter/toggle pass instead of
        // reporting a green Applied result from the rolled-back state.
        Assert(!BacklightScheduleService.ShouldDiscardPendingApply(HardwareApplyOutcome.Applied),
            "applied schedule change keeps its pending continuation");
        foreach (var outcome in new[]
                 {
                     HardwareApplyOutcome.Busy,
                     HardwareApplyOutcome.Failed,
                     HardwareApplyOutcome.Declined
                 })
        {
            Assert(BacklightScheduleService.ShouldDiscardPendingApply(outcome),
                $"schedule outcome {outcome} discards queued work");
        }

        // #6: reads started before a write cannot overwrite the committed scene, and an elevated
        // write updates the parent process cache/version.
        Assert(MicrophoneSceneController.CanCommitRead(7, 7), "same scene version commits a read");
        Assert(!MicrophoneSceneController.CanCommitRead(7, 8), "scene version changed drops the read");
        MicrophoneSceneController.CommitAppliedWrite(MicrophoneScene.Group);
        AssertEqual(MicrophoneSceneController.CachedScene, (MicrophoneScene?)MicrophoneScene.Group,
            "elevated write commits the parent scene cache");

        // #4: title line height follows the target monitor scale instead of the static font DPI.
        var baseTitleHeight = ControlPanelForm.ResolveTitleLineHeight(AppTheme.TitleFont, 1f);
        var scaledTitleHeight = ControlPanelForm.ResolveTitleLineHeight(AppTheme.TitleFont, 2.25f);
        Assert(baseTitleHeight > 0, "base title line height is positive");
        Assert(scaledTitleHeight >= baseTitleHeight * 2, "title line height scales with target DPI");
        AssertEqual(ControlPanelForm.ResolveTitleLineHeight(AppTheme.TitleFont, 0.5f), baseTitleHeight,
            "title line height clamps scale below 1");

        // Low #4: tile animation timer schedules one expiry tick instead of a 16 ms loop when no
        // visible spinner can animate.
        AssertEqual(
            OverviewPage.ComputeTileAnimDelayMilliseconds(true, true, 1000, Array.Empty<long>(), 1000),
            16,
            "visible busy spinner uses the 16 ms frame interval");
        AssertEqual(
            OverviewPage.ComputeTileAnimDelayMilliseconds(true, false, 1000, new long[] { long.MaxValue }, 1000),
            0,
            "busy feedback without animations stops the frame timer");
        AssertEqual(
            OverviewPage.ComputeTileAnimDelayMilliseconds(true, false, 1000, new long[] { 2500 }, 1000),
            1500,
            "busy plus transient schedules the transient expiry");
        AssertEqual(
            OverviewPage.ComputeTileAnimDelayMilliseconds(false, true, 1000, new long[] { 1500 }, 1000),
            500,
            "transient feedback schedules one expiry tick");
        AssertEqual(
            OverviewPage.ComputeTileAnimDelayMilliseconds(false, true, 1000, new long[] { 1500, 1200 }, 1000),
            200,
            "nearest future expiry wins");
        AssertEqual(
            OverviewPage.ComputeTileAnimDelayMilliseconds(false, false, 1000, new long[] { 900, 1000, long.MaxValue }, 1000),
            0,
            "past and sentinel expiries do not keep the timer alive");
    }

    private static void VerifyBrnH56CatalogAndOutcomes()
    {
        // Stage 1: platform business rejection vs transport failure vs catalog outcomes.
        using (var rejectedDoc = System.Text.Json.JsonDocument.Parse("""{"status":"1"}"""))
        {
            Assert(!DriverUpdateService.TryParsePlatformResponse(
                    rejectedDoc.RootElement, out _, out var reason, out var businessRejection),
                "status=1 fails platform parse");
            Assert(businessRejection, "status=1 is classified as a business rejection");
            Assert(reason.Contains("1", StringComparison.Ordinal), "rejection reason preserves status code");
        }
        using (var malformedDoc = System.Text.Json.JsonDocument.Parse("""{"status":1}"""))
        {
            Assert(!DriverUpdateService.TryParsePlatformResponse(
                    malformedDoc.RootElement, out _, out _, out var businessRejection),
                "non-string status fails platform parse");
            Assert(!businessRejection, "malformed status is not classified as a clean business rejection");
        }

        AssertEqual(DriverUpdateService.ClassifySupportOutcome(hadFailure: false, hadAmbiguous: false),
            DriverSupportStatus.NoCatalogMatch, "clean empty catalog reports NoCatalogMatch");
        AssertEqual(DriverUpdateService.ClassifySupportOutcome(hadFailure: true, hadAmbiguous: false),
            DriverSupportStatus.Failed, "transport error reports Failed");
        AssertEqual(DriverUpdateService.ClassifySupportOutcome(hadFailure: false, hadAmbiguous: true),
            DriverSupportStatus.AmbiguousMatch, "ambiguity reports AmbiguousMatch");
        AssertEqual(DriverUpdateService.ClassifySupportOutcome(hadFailure: true, hadAmbiguous: true),
            DriverSupportStatus.AmbiguousMatch, "ambiguity wins over partial failure");

        var emptyComponents = Array.Empty<DriverComponent>();
        var emptyUpdates = Array.Empty<DriverUpdate>();
        var emptyVersions = new Dictionary<int, string>();
        AssertEqual(DriverUpdateService.ClassifyUiStatus(
                new DriverCheckResult(emptyComponents, emptyUpdates, emptyVersions,
                    IsComplete: false, PlatformSucceeded: false,
                    PlatformStatus: DriverPlatformStatus.Rejected,
                    SupportStatus: DriverSupportStatus.NoCatalogMatch),
                allAnswered: false),
            DriverCheckUiStatus.ModelNotMatched, "rejected + NoCatalogMatch shows ModelNotMatched");
        AssertEqual(DriverUpdateService.ClassifyUiStatus(
                new DriverCheckResult(emptyComponents, emptyUpdates, emptyVersions,
                    IsComplete: false, PlatformSucceeded: false,
                    PlatformStatus: DriverPlatformStatus.Rejected,
                    SupportStatus: DriverSupportStatus.Failed),
                allAnswered: false),
            DriverCheckUiStatus.ServerNoResponse, "rejected + support timeout stays ServerNoResponse");
        AssertEqual(DriverUpdateService.ClassifyUiStatus(
                new DriverCheckResult(emptyComponents, emptyUpdates, emptyVersions,
                    IsComplete: false, PlatformSucceeded: false,
                    PlatformStatus: DriverPlatformStatus.Failed,
                    SupportStatus: DriverSupportStatus.NoCatalogMatch),
                allAnswered: false),
            DriverCheckUiStatus.ServerNoResponse, "platform timeout + NoCatalogMatch stays ServerNoResponse");
        AssertEqual(DriverUpdateService.ClassifyUiStatus(
                new DriverCheckResult(emptyComponents, emptyUpdates, emptyVersions,
                    IsComplete: false, PlatformSucceeded: false,
                    PlatformStatus: DriverPlatformStatus.Rejected,
                    SupportStatus: DriverSupportStatus.AmbiguousMatch),
                allAnswered: false),
            DriverCheckUiStatus.ModelAmbiguous, "ambiguous support result shows ModelAmbiguous");
        AssertEqual(DriverUpdateService.ClassifyUiStatus(
                new DriverCheckResult(emptyComponents, emptyUpdates, emptyVersions,
                    IsComplete: false, PlatformSucceeded: false,
                    PlatformStatus: DriverPlatformStatus.Failed,
                    SupportStatus: DriverSupportStatus.AmbiguousMatch),
                allAnswered: false),
            DriverCheckUiStatus.ServerNoResponse, "platform failure + ambiguous support stays ServerNoResponse");
        AssertEqual(DriverUpdateService.ClassifyUiStatus(
                new DriverCheckResult(emptyComponents, emptyUpdates, emptyVersions,
                    IsComplete: true, PlatformSucceeded: true,
                    PlatformStatus: DriverPlatformStatus.Succeeded,
                    SupportStatus: DriverSupportStatus.Matched),
                allAnswered: true),
            DriverCheckUiStatus.FullyChecked, "both healthy reports FullyChecked");
        AssertEqual(DriverUpdateService.ClassifyUiStatus(
                new DriverCheckResult(emptyComponents, emptyUpdates, emptyVersions,
                    IsComplete: false, PlatformSucceeded: true,
                    PlatformStatus: DriverPlatformStatus.Succeeded,
                    SupportStatus: DriverSupportStatus.Incomplete),
                allAnswered: false),
            DriverCheckUiStatus.PartiallyChecked, "partial answer reports PartiallyChecked");
        AssertEqual(DriverUpdateService.ClassifyUiStatus(
                new DriverCheckResult(emptyComponents, emptyUpdates, emptyVersions,
                    IsComplete: false, PlatformSucceeded: true,
                    PlatformStatus: DriverPlatformStatus.Succeeded,
                    SupportStatus: DriverSupportStatus.NoCatalogMatch),
                allAnswered: false),
            DriverCheckUiStatus.ModelNotMatched, "empty platform success + NoCatalogMatch shows ModelNotMatched");
        AssertEqual(DriverUpdateService.ClassifyUiStatus(
                new DriverCheckResult(emptyComponents, emptyUpdates, emptyVersions,
                    IsComplete: false, PlatformSucceeded: true,
                    PlatformStatus: DriverPlatformStatus.Succeeded,
                    SupportStatus: DriverSupportStatus.AmbiguousMatch),
                allAnswered: false),
            DriverCheckUiStatus.ModelAmbiguous, "empty platform success + AmbiguousMatch shows ModelAmbiguous");
        var sampleUpdate = new DriverUpdate(
            new DriverComponent(15, "WiFi", "Wi-Fi", "1.0.0.0", ""),
            "2.0.0.0", "v1", "https://consumer.honor.com/wifi.zip", 0, null, "2026-01-01", true);
        AssertEqual(DriverUpdateService.ClassifyUiStatus(
                new DriverCheckResult(emptyComponents, [sampleUpdate], emptyVersions,
                    IsComplete: false, PlatformSucceeded: true,
                    PlatformStatus: DriverPlatformStatus.Succeeded,
                    SupportStatus: DriverSupportStatus.NoCatalogMatch),
                allAnswered: false),
            DriverCheckUiStatus.PartialCatalogUnmatched, "platform updates + NoCatalogMatch keeps updates with unmatched status");
        AssertEqual(DriverUpdateService.ClassifyUiStatus(
                new DriverCheckResult(emptyComponents, [sampleUpdate], emptyVersions,
                    IsComplete: false, PlatformSucceeded: true,
                    PlatformStatus: DriverPlatformStatus.Succeeded,
                    SupportStatus: DriverSupportStatus.AmbiguousMatch),
                allAnswered: false),
            DriverCheckUiStatus.PartialCatalogAmbiguous, "platform updates + AmbiguousMatch keeps updates with ambiguous status");
        AssertEqual(DriverUpdateService.ClassifyUiStatus(
                new DriverCheckResult(emptyComponents, [sampleUpdate], emptyVersions,
                    IsComplete: false, PlatformSucceeded: true,
                    PlatformStatus: DriverPlatformStatus.Succeeded,
                    SupportStatus: DriverSupportStatus.Failed),
                allAnswered: false),
            DriverCheckUiStatus.PartiallyChecked, "platform updates + support failure stays PartiallyChecked");

        // Stage 2: BRN-H56 / OFFE00325659 package classification & AMD/Intel separation.
        AssertEqual(DriverUpdateService.SupportComponentId("PCManager 17.2.0.63", "630"), 0, "category 630 ignored");
        AssertEqual(DriverUpdateService.SupportComponentId("SafeErase 1.0", "630"), 0, "SafeErase ignored");
        AssertEqual(DriverUpdateService.SupportComponentId("IntelChipset 10.1.56.27_Firmware", "631"), 1, "Intel chipset stays id=1");
        AssertEqual(DriverUpdateService.SupportComponentId("IntelPPM 1.0.0.200_Firmware", "6314"), 55, "Intel PPM stays id=55");
        AssertEqual(DriverUpdateService.SupportComponentId("AMDI2C 1.2.0.121_FirmwareACAJ", "631"), DriverUpdateService.AmdI2cComponentId, "AMDI2C split");
        AssertEqual(DriverUpdateService.SupportComponentId("AMDPEP 1.0.40.1_FirmwareACAK", "631"), DriverUpdateService.AmdPepComponentId, "AMDPEP split");
        AssertEqual(DriverUpdateService.SupportComponentId("AMDPPM 8.0.0.20_FirmwareACAM", "631"), DriverUpdateService.AmdPpmComponentId, "AMDPPM split");
        AssertEqual(DriverUpdateService.SupportComponentId("AMDPSP 5.23.0.0_FirmwareACAN", "631"), DriverUpdateService.AmdPspComponentId, "AMDPSP split");
        AssertEqual(DriverUpdateService.SupportComponentId("AMDSMBus 2.0.0.9_FirmwareACAP", "631"), DriverUpdateService.AmdSmbusComponentId, "AMDSMBus split");
        AssertEqual(DriverUpdateService.SupportComponentId("AMDGPIO 2.2.0.130_FirmwareACAG", "631"), DriverUpdateService.AmdGpioComponentId, "AMDGPIO split");
        AssertEqual(DriverUpdateService.SupportComponentId("AMDPMF 23.2.3.0_Firmware", "631"), DriverUpdateService.AmdPmfComponentId, "AMDPMF split");
        AssertEqual(DriverUpdateService.SupportComponentId("AMDUnknown 9.9.9.9_Firmware", "631"), 0, "unknown AMD 631 package never merges into id=1");
        AssertEqual(DriverUpdateService.SupportComponentId("HonorCamera 1.0.0.5_FirmwareAEJY", "6314"), DriverUpdateService.HonorCameraComponentId, "HonorCamera split from generic Camera");
        AssertEqual(DriverUpdateService.SupportComponentId("Honor Camera 1.0.0.5_FirmwareAEJY", "6314"), DriverUpdateService.HonorCameraComponentId, "spaced Honor Camera matches 108");
        AssertEqual(DriverUpdateService.SupportComponentId("ASvid Camera 1.0.0.5_Firmware", "6314"), DriverUpdateService.HonorCameraComponentId, "ASvid camera matches 108");
        AssertEqual(DriverUpdateService.SupportComponentId("Camera 1.0.0.38_ Firmware", "6314"), DriverUpdateService.CameraComponentId, "Camera keeps id=76");
        AssertEqual(DriverUpdateService.SupportComponentId("Retime 1.0.6.0_FirmwareACAV", "6314"), DriverUpdateService.RetimeComponentId, "Retime gets dedicated id");
        AssertEqual(DriverUpdateService.SupportComponentId("OSD 11.0.4.50 _Firmware", "638"), DriverUpdateService.HotkeyOsdComponentId, "OSD gets hotkey id");
        AssertEqual(DriverUpdateService.NormalizeSupportVersion("1.15(Service)"), "1.15", "BIOS (Service) suffix stripped");
        AssertEqual(DriverUpdateService.NormalizeSupportVersion("Fermi-Born-H5651-Monitor 20.6.8.11"), "20.6.8.11", "Monitor dotted version extracted");

        // Camera branch + release-date selection: 2026 1.0.0.38 beats 2023 1.5.5279.389 for 1.0.x or unknown,
        // same-branch VersionParts beats a re-stamped older release, and 1.5.x stays on 1.5.x.
        var camNewInstalled = new DriverComponent(DriverUpdateService.CameraComponentId, "LuxvisionsCameraDrv", "Camera", "1.0.0.38", "");
        var camOldInstalled = new DriverComponent(DriverUpdateService.CameraComponentId, "LuxvisionsCameraDrv", "Camera", "1.5.5279.300", "");
        var camNewPkg = new DriverUpdate(camNewInstalled, "1.0.0.38", "", "https://consumer.honor.com/a.zip", 0, null, "2026-01-12", false);
        var camOldPkg = new DriverUpdate(camNewInstalled, "1.5.5279.389", "", "https://consumer.honor.com/b.zip", 0, null, "2023-11-13", true);
        AssertEqual(DriverUpdateService.SelectPreferredUpdate([camOldPkg, camNewPkg]).Version, "1.0.0.38",
            "1.0.0.38 camera does not get shadowed by older 1.5.5279.389");
        var camRestampedOlder = new DriverUpdate(
            camNewInstalled with { CurrentVersion = "1.0.0.10" }, "1.0.0.20", "",
            "https://consumer.honor.com/old.zip", 0, null, "2026-02-01", true);
        var camActualNewer = new DriverUpdate(
            camNewInstalled with { CurrentVersion = "1.0.0.10" }, "1.0.0.38", "",
            "https://consumer.honor.com/new.zip", 0, null, "2026-01-12", true);
        AssertEqual(DriverUpdateService.SelectPreferredUpdate([camRestampedOlder, camActualNewer]).Version, "1.0.0.38",
            "same camera branch picks higher version even if older package has newer date");
        var camUnknownInstalled = camNewInstalled with { CurrentVersion = "0" };
        AssertEqual(DriverUpdateService.SelectPreferredUpdate([
                camOldPkg with { Component = camUnknownInstalled, IsUpdate = false },
                camNewPkg with { Component = camUnknownInstalled, IsUpdate = false }]).Version,
            "1.0.0.38", "unknown camera selects newest release date");
        AssertEqual(DriverUpdateService.SelectPreferredUpdate([
                camOldPkg with { Component = camUnknownInstalled, IsUpdate = false },
                camRestampedOlder with { Component = camUnknownInstalled, IsUpdate = false },
                camActualNewer with { Component = camUnknownInstalled, IsUpdate = false }]).Version,
            "1.0.0.38", "unknown camera picks newest branch then highest version within that branch");
        AssertEqual(DriverUpdateService.SelectPreferredUpdate([
                camOldPkg with { Component = camOldInstalled, IsUpdate = true },
                camNewPkg with { Component = camOldInstalled, IsUpdate = false }]).Version,
            "1.5.5279.389", "1.5.x camera stays on the 1.5.x branch");
        var zqcCamInstalled = camNewInstalled with { CurrentVersion = "20260317" };
        AssertEqual(DriverUpdateService.SelectPreferredUpdate([
                new DriverUpdate(zqcCamInstalled, "20260317", "", "https://consumer.honor.com/c.zip", 0, null, "2026-04-21", false),
                new DriverUpdate(zqcCamInstalled, "20260619", "", "https://consumer.honor.com/d.zip", 0, null, "2026-06-24", true)]).Version,
            "20260619", "date-coded ZQC-P cameras pick newest build");

        // Local PnP component classification keeps AMD chipset drivers separate from Intel id=1 / id=55.
        var amdDrivers = new DriverUpdateService.PnpDriver[]
        {
            new("AMD SMBus", @"PCI\VEN_1022&DEV_790B\3&11583659&0&A0", "2.0.0.9", "AMD", "System"),
            new("AMD PPM Provisioning File", @"ACPI\AMDI0052\0", "8.0.0.20", "AMD", "System"),
            new("AMD I2C Controller", @"ACPI\AMDI0010\0", "1.2.0.121", "AMD", "System"),
            new("AMD GPIO Controller", @"ACPI\AMDI0030\0", "2.2.0.130", "AMD", "System"),
            new("AMD PSP 11.0 Device", @"PCI\VEN_1022&DEV_15C7\4&1234", "5.23.0.0", "AMD", "SecurityDevices"),
            new("AMD PMF", @"ACPI\AMDI0102\0", "23.2.3.0", "AMD", "System"),
            new("Honor Camera DMFT", @"USB\VID_3277&PID_0045&MI_00\6&1234", "1.0.0.5", "HONOR", "Camera"),
            new("Integrated Camera", @"USB\VID_3277&PID_0045&MI_00\6&1235", "1.0.0.38", "SunplusIT", "Camera")
        };
        var amdInstalled = DriverUpdateService.BuildInstalledComponents(amdDrivers, [], "1.15", "BRN-HXXB");
        Assert(!amdInstalled.Any(c => c.Id == 1), "AMD SMBus does not populate generic Intel Chipset id=1");
        Assert(!amdInstalled.Any(c => c.Id == 55), "AMD PPM does not populate Intel PPM id=55");
        AssertEqual(amdInstalled.First(c => c.Id == DriverUpdateService.AmdSmbusComponentId).CurrentVersion, "2.0.0.9", "AMD SMBus mapped to 105");
        AssertEqual(amdInstalled.First(c => c.Id == DriverUpdateService.AmdPpmComponentId).CurrentVersion, "8.0.0.20", "AMD PPM mapped to 103");
        AssertEqual(amdInstalled.First(c => c.Id == DriverUpdateService.AmdI2cComponentId).CurrentVersion, "1.2.0.121", "AMD I2C mapped to 101");
        AssertEqual(amdInstalled.First(c => c.Id == DriverUpdateService.AmdGpioComponentId).CurrentVersion, "2.2.0.130", "AMD GPIO mapped to 106");
        AssertEqual(amdInstalled.First(c => c.Id == DriverUpdateService.AmdPspComponentId).CurrentVersion, "5.23.0.0", "AMD PSP mapped to 104");
        AssertEqual(amdInstalled.First(c => c.Id == DriverUpdateService.AmdPmfComponentId).CurrentVersion, "23.2.3.0", "AMD PMF mapped to 107");
        AssertEqual(amdInstalled.First(c => c.Id == DriverUpdateService.HonorCameraComponentId).CurrentVersion, "1.0.0.5", "Honor Camera mapped to 108");
        AssertEqual(amdInstalled.First(c => c.Id == DriverUpdateService.CameraComponentId).CurrentVersion, "1.0.0.38", "Integrated Camera mapped to 76");

        var intelDrivers = new DriverUpdateService.PnpDriver[]
        {
            new("Intel(R) SMBus - 7722", @"PCI\VEN_8086&DEV_7722\3&11583659&0&FC", "10.1.56.27", "INTEL", "System"),
            new("Intel(R) PPM Provisioning File", @"ACPI\INTC1040\0", "1.0.0.200", "INTEL", "System")
        };
        var intelInstalled = DriverUpdateService.BuildInstalledComponents(intelDrivers, [], "1.12", "ZQC-P");
        AssertEqual(intelInstalled.First(c => c.Id == 1).CurrentVersion, "10.1.56.27", "Intel SMBus stays on id=1");
        AssertEqual(intelInstalled.First(c => c.Id == 55).CurrentVersion, "1.0.0.200", "Intel PPM stays on id=55");

        // Synthetic IDs (>= 100) must stay in the support catalog installedById map so updates are detected.
        var amdById = amdInstalled.ToDictionary(c => c.Id);
        var mappedSupport = DriverUpdateService.MapSupportPackages(
            [
                new("AMDSMBus 2.0.0.10_FirmwareACAP", "2.0.0.10", "https://consumer.honor.com/smbus.zip", "2026-01-01", "631", "Chipset"),
                new("AMDI2C 1.2.0.121_FirmwareACAJ", "1.2.0.121", "https://consumer.honor.com/i2c.zip", "2026-01-01", "631", "Chipset"),
                new("Honor Camera 1.0.0.6_FirmwareAEJY", "1.0.0.6", "https://consumer.honor.com/hcam.zip", "2026-01-02", "6314", "Camera")
            ],
            amdById);
        AssertEqual(mappedSupport.Discovered.Count, 0, "installed synthetic components are not recreated as version 0");
        Assert(mappedSupport.Updates.Single(u => u.Component.Id == DriverUpdateService.AmdSmbusComponentId).IsUpdate,
            "newer synthetic AMDSMBus package flags IsUpdate=true");
        AssertEqual(mappedSupport.Updates.Single(u => u.Component.Id == DriverUpdateService.AmdSmbusComponentId).Component.CurrentVersion,
            "2.0.0.9", "synthetic AMDSMBus keeps installed version");
        Assert(!mappedSupport.Updates.Single(u => u.Component.Id == DriverUpdateService.AmdI2cComponentId).IsUpdate,
            "equal synthetic AMDI2C package stays IsUpdate=false");
        Assert(mappedSupport.Updates.Single(u => u.Component.Id == DriverUpdateService.HonorCameraComponentId).IsUpdate,
            "newer spaced Honor Camera package flags IsUpdate=true");

        // Stage 3: template model matching (BRN-HXXB + CPU tier) with duplicate lv3 entries and negative guards.
        AssertEqual(DriverUpdateService.ExtractTemplateModelPrefix("BRN-HXXB"), ("BRN", "H"), "BRN-HXXB template prefix");
        Assert(DriverUpdateService.ExtractTemplateModelPrefix("BRN-HXXB-PCB") is null, "PCB suffix ignored");
        Assert(DriverUpdateService.ExtractTemplateModelPrefix("ZQC-P") is null, "exact model is not a template");
        Assert(DriverUpdateService.ExtractProcessorTiers("AMD Ryzen 5 7640HS w/ Radeon 760M Graphics").SetEquals(["R5"]), "Ryzen 5 -> R5");
        Assert(DriverUpdateService.ExtractProcessorTiers("荣耀笔记本 X16 锐龙版 2024R5集显 16GB+512GB (BRN-H56) Born-H5651").SetEquals(["R5"]), "Chinese adjacent R5 parsed");
        Assert(DriverUpdateService.ExtractProcessorTiers("荣耀MagicBook X 16 Pro 锐龙版 2023 集显 R7 16GB+512GB (BRN-H76)").SetEquals(["R7"]), "R7 parsed");
        AssertEqual(DriverUpdateService.ExtractProcessorTiers("Model R56").Count, 0, "R56 is not R5");
        AssertEqual(DriverUpdateService.ExtractProcessorTiers("16GB DDR5 1R5").Count, 0, "DDR5 and 1R5 are not R5");

        var catalog = new DriverUpdateService.SupportProduct[]
        {
            new("OFFE00325659", "荣耀笔记本 X16 锐龙版 2024 R5 集显 16GB+512GB (BRN-H56) Born-H5651"),
            new("OFFE00325659", "荣耀笔记本 X16 锐龙版 2024 R5 集显 16GB+512GB (BRN-H56) Born-H5651"),
            new("OFFE00325665", "荣耀MagicBook X 16 Pro 锐龙版 2023 集显 R7 16GB+512GB (BRN-H76) Born-H7651"),
            new("OFFE00325671", "荣耀笔记本 X14 锐龙版 2024 R5 集显 16GB+512GB (FRI-H56) Fermi-H5651"),
            new("OFFE00349901", "荣耀笔记本 X16 集显 I5 16GB+512GB (BRN-G56) Born-G5651A"),
            new("OFFE00354523", "荣耀笔记本 X16 Plus 2024 R7 集显 16GB+512GB (BRI-76) BornI-7651"),
            new("OFFE00461151", "荣耀MagicBook Pro 14 2026 Ultra X7-358H (ZQC-P) ZhuqueC")
        };

        var brnR5 = DriverUpdateService.MatchSupportOfferings(catalog,
            new DriverUpdateService.MachineIdentity("BornHB", "C233", "AMD Ryzen 5 7640HS w/ Radeon 760M Graphics", 16,
                ["BornHB", "C233", "BRN-HXXB", "BRN-HXXB-PCB"]));
        Assert(!brnR5.Ambiguous && brnR5.Offerings.SequenceEqual(["OFFE00325659"]),
            "BRN-HXXB + Ryzen 5 uniquely matches deduplicated OFFE00325659");

        var brnR7 = DriverUpdateService.MatchSupportOfferings(catalog,
            new DriverUpdateService.MachineIdentity("BornHB", "C233", "AMD Ryzen 7 7840HS w/ Radeon 780M Graphics", 16,
                ["BornHB", "C233", "BRN-HXXB", "BRN-HXXB-PCB"]));
        Assert(!brnR7.Ambiguous && brnR7.Offerings.SequenceEqual(["OFFE00325665"]),
            "BRN-HXXB + Ryzen 7 uniquely matches OFFE00325665");

        var brnUnknownCpu = DriverUpdateService.MatchSupportOfferings(catalog,
            new DriverUpdateService.MachineIdentity("BornHB", "C233", "", 16,
                ["BornHB", "C233", "BRN-HXXB", "BRN-HXXB-PCB"]));
        Assert(!brnUnknownCpu.Ambiguous && brnUnknownCpu.Offerings.Count == 0,
            "BRN-HXXB without CPU tier never guesses a sibling SKU");

        var brnR9 = DriverUpdateService.MatchSupportOfferings(catalog,
            new DriverUpdateService.MachineIdentity("BornHB", "C233", "AMD Ryzen 9 7940HS", 16,
                ["BornHB", "C233", "BRN-HXXB"]));
        Assert(!brnR9.Ambiguous && brnR9.Offerings.Count == 0,
            "BRN-HXXB + Ryzen 9 never falls back to R5 or R7");

        var zqcExact = DriverUpdateService.MatchSupportOfferings(catalog,
            new DriverUpdateService.MachineIdentity("ZQC-P", "C233", "Intel Core Ultra X7 358H", 32,
                ["ZQC-P", "C233"]));
        Assert(!zqcExact.Ambiguous && zqcExact.Offerings.SequenceEqual(["OFFE00461151"]),
            "exact ZQC-P match remains unchanged");

        var dupExact = DriverUpdateService.MatchSupportOfferings(
            [
                new("OFFE00349901", "荣耀笔记本 X16 集显 I5 16GB+512GB (BRN-G56) Born-G5651A"),
                new("OFFE00349901", "荣耀笔记本 X16 集显 I5 16GB+512GB (BRN-G56) Born-G5651A")
            ],
            new DriverUpdateService.MachineIdentity("BRN-G56", "C233", "Intel Core i5-13420H", 16, ["BRN-G56"]));
        Assert(!dupExact.Ambiguous && dupExact.Offerings.SequenceEqual(["OFFE00349901"]),
            "duplicate lv3 entries for the same offering code are not treated as ambiguous");

        var tiedDiffBoards = DriverUpdateService.MatchTemplateOfferings(
            [
                new("OFFE_H56", "荣耀笔记本 X16 锐龙版 2024 R5 16GB+512GB (BRN-H56)"),
                new("OFFE_H58", "荣耀笔记本 X16 锐龙版 2024 R5 16GB+512GB (BRN-H58)")
            ],
            new DriverUpdateService.MachineIdentity("BornHB", "C233", "AMD Ryzen 5 7640HS", 16, ["BRN-HXXB"]));
        Assert(tiedDiffBoards.Ambiguous && tiedDiffBoards.Offerings.Count == 0,
            "tied template candidates with different board codes are rejected as ambiguous");

        var tiedSameBoard = DriverUpdateService.MatchTemplateOfferings(
            [
                new("OFFE_512", "荣耀笔记本 X16 锐龙版 2024 R5 16GB+512GB (BRN-H56)"),
                new("OFFE_1TB", "荣耀笔记本 X16 锐龙版 2024 R5 16GB+1TB (BRN-H56)")
            ],
            new DriverUpdateService.MachineIdentity("BornHB", "C233", "AMD Ryzen 5 7640HS", 16, ["BRN-HXXB"]));
        Assert(!tiedSameBoard.Ambiguous && tiedSameBoard.Offerings.Count == 2,
            "tied template candidates sharing one board code defer to strict version equality check");

        var ambiguousExactFallsBack = DriverUpdateService.MatchSupportOfferings(
            [
                new("OFFE00325659", "荣耀笔记本 X16 锐龙版 2024 R5 16GB+512GB (BRN-H56) BornHB"),
                new("OFFE00325665", "荣耀笔记本 X16 锐龙版 2023 R7 16GB+512GB (BRN-H76) BornHB")
            ],
            new DriverUpdateService.MachineIdentity("BornHB", "C233", "AMD Ryzen 5 7640HS", 16, ["BornHB", "BRN-HXXB"]));
        Assert(!ambiguousExactFallsBack.Ambiguous && ambiguousExactFallsBack.Offerings.SequenceEqual(["OFFE00325659"]),
            "ambiguous low-score exact matches fall back to CPU-tier template resolution");

        // Stage 4: sanitized CPU summary for self-test reports.
        AssertEqual(HardwareSelfTestService.FormatCpuSummary("AMD Ryzen 5 7640HS w/ Radeon 760M Graphics"),
            "AMD Ryzen 5 7640HS (tier=R5)", "CPU summary strips iGPU suffix and adds tier");
        AssertEqual(HardwareSelfTestService.FormatCpuSummary("  "), "unknown", "blank CPU summary is unknown");
    }

    private static void VerifyDriverTransferProgressAndState()
    {
        // Language-independent published/original INF line parsing (EN / ZH / RU / edge cases).
        Assert(DriverTransferService.TryParseOemInfLine(
            "Exporting driver package:   oem12.inf (igdlh64.inf)", out var enOem, out var enOrig),
            "EN export line parsed");
        AssertEqual(enOem, "oem12.inf", "EN oem name");
        AssertEqual(enOrig, "igdlh64.inf", "EN original name");

        Assert(DriverTransferService.TryParseOemInfLine(
            "正在导出驱动程序包:   OEM7.INF (rtkvhd64.inf)", out var zhOem, out var zhOrig),
            "ZH export line parsed");
        AssertEqual(zhOem, "oem7.inf", "ZH oem name normalized to lowercase");
        AssertEqual(zhOrig, "rtkvhd64.inf", "ZH original name");

        Assert(DriverTransferService.TryParseOemInfLine(
            "Экспорт пакета драйвера:   oem103.inf (heci.inf)", out var ruOem, out var ruOrig),
            "RU export line parsed");
        AssertEqual(ruOem, "oem103.inf", "RU oem name");
        AssertEqual(ruOrig, "heci.inf", "RU original name");

        Assert(DriverTransferService.TryParseOemInfLine(
            "Published Name:     oem5.inf", out var bareOem, out var bareOrig),
            "line without original INF parsed");
        AssertEqual(bareOem, "oem5.inf", "bare oem name");
        AssertEqual(bareOrig, (string?)null, "bare line has null original name");

        Assert(!DriverTransferService.TryParseOemInfLine("Original Name: igdlh64.inf", out _, out _),
            "original-only line rejected");
        Assert(!DriverTransferService.TryParseOemInfLine("myoem12.inf (foo.inf)", out _, out _),
            "prefixed non-oem token rejected");
        Assert(!DriverTransferService.TryParseOemInfLine("oem12.inf.bak", out _, out _),
            "backup suffix token rejected");
        Assert(!DriverTransferService.TryParseOemInfLine("oemabc.inf", out _, out _),
            "non-numeric oem token rejected");
        Assert(!DriverTransferService.TryParseOemInfLine("   ", out _, out _),
            "blank line rejected");

        // Deduplicated count across /enum-drivers output.
        var enumOutput = string.Join('\n',
        [
            "Microsoft PnP Utility",
            "Published Name:     oem1.inf",
            "Original Name:      chipset.inf",
            "发布名称:           oem2.inf",
            "原始名称:           igdlh64.inf",
            "Опубликованное имя: OEM1.INF",
            "Исходное имя:       chipset.inf",
            "Exporting driver package: oem10.inf (audio.inf)"
        ]);
        AssertEqual(DriverTransferService.CountUniqueOemInfs(enumOutput), 3, "unique oem count");
        AssertEqual(DriverTransferService.CountUniqueOemInfs(""), 0, "empty enum output yields 0");

        // Percent mapping reserves 90..100 for archive packing.
        AssertEqual(DriverTransferService.ComputeBackupPercent(DriverTransferPhase.Preparing, 0, 10), (int?)null,
            "preparing percent is indeterminate");
        AssertEqual(DriverTransferService.ComputeBackupPercent(DriverTransferPhase.Exporting, 0, 10), (int?)null,
            "exporting 0 processed is indeterminate");
        AssertEqual(DriverTransferService.ComputeBackupPercent(DriverTransferPhase.Exporting, 5, 0), (int?)null,
            "exporting unknown total is indeterminate");
        AssertEqual(DriverTransferService.ComputeBackupPercent(DriverTransferPhase.Exporting, 1, 1000), (int?)1,
            "exporting positive progress clamps floor to 1");
        AssertEqual(DriverTransferService.ComputeBackupPercent(DriverTransferPhase.Exporting, 5, 10), (int?)45,
            "exporting half maps to 45");
        AssertEqual(DriverTransferService.ComputeBackupPercent(DriverTransferPhase.Exporting, 15, 10), (int?)90,
            "exporting overflow caps at 90");
        AssertEqual(DriverTransferService.ComputeBackupPercent(DriverTransferPhase.Packing, 0, 10), (int?)90,
            "packing 0/N starts at 90 without regressing");
        AssertEqual(DriverTransferService.ComputeBackupPercent(DriverTransferPhase.Packing, 0, 0), (int?)95,
            "packing with unknown total falls back to 95");
        AssertEqual(DriverTransferService.ComputeBackupPercent(DriverTransferPhase.Packing, 5, 10), (int?)95,
            "packing half maps to 95");
        AssertEqual(DriverTransferService.ComputeBackupPercent(DriverTransferPhase.Packing, 10, 10), (int?)99,
            "packing completion maps to 99");
        AssertEqual(DriverTransferService.ComputeBackupPercent(DriverTransferPhase.Saving, 1, 100), (int?)90,
            "saving start maps to 90");
        AssertEqual(DriverTransferService.ComputeBackupPercent(DriverTransferPhase.Saving, 100, 100), (int?)99,
            "saving completion maps to 99");
        AssertEqual(DriverTransferService.ComputeBackupPercent(DriverTransferPhase.Installing, 1, 2), (int?)null,
            "installing stays indeterminate");

        Assert(DriverTransferService.IsZipArchiveTarget(@"C:\drivers.zip"), "zip extension detected");
        Assert(DriverTransferService.IsZipArchiveTarget(@"C:\DRIVERS.ZIP"), "ZIP extension case-insensitive");
        Assert(!DriverTransferService.IsZipArchiveTarget(@"C:\drivers-backup"), "folder path is not zip");
        Assert(DriverTransferService.ValidateExportFolderTarget(@"C:\") is not null, "drive root rejected");
        Assert(DriverTransferService.ValidateExportFolderTarget(@"C:\backup-new-nonexistent") is null,
            "new non-root folder accepted");
        var existingPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            @"D:\Backup\ZQC-P-drivers-2026-12-30",
            @"D:\Backup\ZQC-P-drivers-2026-12-30-2"
        };
        AssertEqual(
            DriverTransferDialogs.ResolveUniqueBackupFolder(
                @"D:\Backup", "ZQC-P-drivers-2026-12-30", existingPaths.Contains),
            @"D:\Backup\ZQC-P-drivers-2026-12-30-3",
            "unique backup folder skips existing suffixes");

        // Progress payload validation.
        var started = new DateTime(2026, 12, 30, 10, 0, 0, DateTimeKind.Utc);
        Assert(DriverTransferService.ShouldAcceptProgress(
            new DriverTransferProgress(DriverTransferPhase.Exporting, 2, 10, "a.inf", started), started),
            "progress written at start accepted");
        Assert(!DriverTransferService.ShouldAcceptProgress(
            new DriverTransferProgress(DriverTransferPhase.Exporting, 2, 10, "a.inf", started.AddMilliseconds(-1)), started),
            "stale progress rejected");
        Assert(!DriverTransferService.ShouldAcceptProgress(
            new DriverTransferProgress(DriverTransferPhase.Exporting, -1, 10, "a.inf", started), started),
            "negative processed rejected");
        Assert(!DriverTransferService.ShouldAcceptProgress(
            new DriverTransferProgress(DriverTransferPhase.Exporting, 1, -2, "a.inf", started), started),
            "negative total rejected");
        Assert(!DriverTransferService.ShouldAcceptProgress(
            new DriverTransferProgress((DriverTransferPhase)999, 1, 2, "a.inf", started), started),
            "unknown phase rejected");
        Assert(!DriverTransferService.ShouldAcceptProgress(null, started), "null progress rejected");

        // Multi-step lifecycle state machine: idle -> preparing -> exporting -> packing -> complete,
        // overlap rejection, stale-run rejection, failure, and cancel.
        var tracker = new DriverTransferService.TransferStateTracker();
        Assert(!tracker.Snapshot.IsActive && tracker.Snapshot.Phase == DriverTransferPhase.Idle, "initial idle");

        Assert(tracker.TryBegin("run1", DriverTransferOperation.Backup, @"C:\backup.zip", out var snap),
            "begin run1 succeeds");
        Assert(snap.IsActive && snap.Phase == DriverTransferPhase.Preparing && snap.Percent is null,
            "begin enters preparing");
        Assert(!tracker.TryBegin("run2", DriverTransferOperation.Restore, @"C:\other.zip", out _),
            "overlapping start rejected");
        Assert(!tracker.TryUpdateProgress("run2",
            new DriverTransferProgress(DriverTransferPhase.Exporting, 3, 10, "wrong.inf", started), out _),
            "stale run progress ignored");

        Assert(tracker.TryUpdateProgress("run1",
            new DriverTransferProgress(DriverTransferPhase.Exporting, 4, 10, "igdlh64.inf", started), out snap),
            "exporting progress accepted");
        AssertEqual(snap.Percent, (int?)36, "4/10 exporting percent");
        AssertEqual(snap.CurrentPackage, "igdlh64.inf", "current package captured");

        // Out-of-order lower processed count does not regress bar or count.
        tracker.TryUpdateProgress("run1",
            new DriverTransferProgress(DriverTransferPhase.Exporting, 2, 10, "older.inf", started), out _);
        AssertEqual(tracker.Snapshot.ProcessedCount, 4, "processed count monotonic");
        AssertEqual(tracker.Snapshot.Percent, (int?)36, "percent monotonic");

        Assert(tracker.TryUpdateProgress("run1",
            new DriverTransferProgress(DriverTransferPhase.Packing, 100, 200, "ignored.inf", started), out snap),
            "packing update accepted");
        AssertEqual(snap.ProcessedCount, 100, "phase transition resets processed count for file loop");
        AssertEqual(snap.TotalCount, 200, "phase transition updates total count for file loop");
        AssertEqual(snap.Percent, (int?)95, "packing half percent");
        AssertEqual(snap.CurrentPackage, (string?)null, "packing clears package name");

        Assert(!tracker.TryComplete("run2", new DriverTransferResult(true, 10, false, null), started, out _),
            "wrong runId completion rejected");
        Assert(tracker.TryComplete("run1", new DriverTransferResult(true, 10, false, null), started, out snap),
            "run1 completes");
        Assert(!snap.IsActive && snap.Percent == 100 && snap.LastResult?.PackageCount == 10,
            "completed backup snapshot");
        Assert(!tracker.TryUpdateProgress("run1",
            new DriverTransferProgress(DriverTransferPhase.Exporting, 5, 10, "late.inf", started), out _),
            "late progress after complete ignored");

        // Failure then cancel transitions.
        Assert(tracker.TryBegin("run3", DriverTransferOperation.Restore, @"C:\drv", out _),
            "begin restore after completion succeeds");
        Assert(tracker.TryUpdateProgress("run3",
            new DriverTransferProgress(DriverTransferPhase.Installing, 0, 5, null, started), out snap),
            "restore installing update accepted");
        AssertEqual(snap.Percent, (int?)null, "restore stays indeterminate");
        Assert(tracker.TryComplete("run3", new DriverTransferResult(false, 0, false, "boom"), started, out snap),
            "restore failure completes");
        Assert(!snap.IsActive && snap.LastResult is { Succeeded: false, Error: "boom" } && !snap.LastCancelled,
            "failed snapshot recorded");

        Assert(tracker.TryBegin("run4", DriverTransferOperation.Backup, @"C:\cancel.zip", out _),
            "begin run4 succeeds");
        Assert(tracker.TryCancel("run4", started, out snap), "run4 cancels");
        Assert(!snap.IsActive && snap.LastCancelled && snap.LastResult is null && snap.Percent is null,
            "cancelled snapshot recorded");

        // Soft timeout keeps tracking the live child until final exit.
        var timeoutResult = new DriverTransferResult(false, 0, false, "still running");
        Assert(tracker.TryBegin("run5", DriverTransferOperation.Backup, @"C:\slow.zip", out _),
            "begin run5 succeeds");
        Assert(tracker.TryMarkTimedOut("run5", timeoutResult, out snap), "run5 enters background tracking");
        Assert(!snap.IsActive && snap.StillRunningInBackground && snap.Percent is null,
            "timed-out snapshot marks background tracking");
        Assert(!tracker.TryBegin("run6", DriverTransferOperation.Restore, @"C:\other", out _),
            "new transfer rejected while background run active");
        Assert(tracker.TryUpdateProgress("run5",
            new DriverTransferProgress(DriverTransferPhase.Saving, 5, 10, null, started), out snap),
            "background run still accepts live progress");
        AssertEqual(snap.ProcessedCount, 5, "background progress count updated");
        Assert(tracker.TryComplete("run5", new DriverTransferResult(true, 12, false, null), started, out snap),
            "background run finalizes on real exit");
        Assert(!snap.IsActive && !snap.StillRunningInBackground && snap.Percent == 100 && snap.LastResult?.Succeeded == true,
            "finalized background snapshot reflects success");
        Assert(tracker.TryBegin("run6", DriverTransferOperation.Restore, @"C:\other", out _),
            "new transfer allowed after background run finalizes");

        // Cache reuse is invalidated when restore generation advances.
        Assert(DriverManagerForm.ShouldReuseUpdateCheckCache(
            force: false, taskCompletedSuccessfully: true, cachedRestoreVersion: 2, currentRestoreVersion: 2),
            "cache reused when restore version matches");
        Assert(!DriverManagerForm.ShouldReuseUpdateCheckCache(
            force: false, taskCompletedSuccessfully: true, cachedRestoreVersion: 2, currentRestoreVersion: 3),
            "cache invalidated after restore succeeds");
        Assert(!DriverManagerForm.ShouldReuseUpdateCheckCache(
            force: true, taskCompletedSuccessfully: true, cachedRestoreVersion: 2, currentRestoreVersion: 2),
            "forced scan bypasses cache");

        // A busy window may not observe any intermediate transfer notifications.
        var beforeRestore = tracker.Snapshot.RestoreVersion;
        var restored = new DriverTransferResult(true, 12, true, null);
        Assert(tracker.TryComplete("run6", restored, started, out var restoredSnap), "first restore succeeds");
        var firstRead = restoredSnap.RestoreVersion;
        AssertEqual(firstRead, beforeRestore + 1, "one generation per successful restore");
        Assert(tracker.TryBegin("backup", DriverTransferOperation.Backup, "backup.zip", out snap),
            "backup follows restore");
        Assert(!DriverManagerForm.CanApplyInventory(firstRead, snap), "busy inventory is deferred");
        Assert(DriverManagerForm.CanShowInitialInventory(firstRead, snap) &&
            !DriverManagerForm.CanShowInitialInventory(beforeRestore, snap),
            "backup allows current read-only rows but not stale initial rows");
        Assert(tracker.TryComplete("backup", new DriverTransferResult(true, 4, false, null), started, out snap),
            "backup replaces the visible result");
        Assert(snap.RestoreVersion == firstRead && snap.RestartPending &&
            !DriverManagerForm.CanApplyInventory(beforeRestore, snap), "backup preserves pending refresh and restart");
        Assert(tracker.TryBegin("cancel", DriverTransferOperation.Restore, "drv", out _) &&
            tracker.TryCancel("cancel", started, out snap), "cancel a later restore");
        Assert(tracker.TryBegin("failed", DriverTransferOperation.Restore, "drv", out _) &&
            tracker.TryComplete("failed", new DriverTransferResult(false, 0, false, "failed"), started, out snap),
            "failed restore follows cancellation");
        Assert(snap.RestoreVersion == firstRead && snap.RestartPending, "cancel and failure retain last success");
        Assert(tracker.TryBegin("again", DriverTransferOperation.Restore, "drv", out _) &&
            tracker.TryMarkTimedOut("again", timeoutResult, out snap), "second restore continues in background");
        Assert(!DriverManagerForm.CanApplyInventory(firstRead, snap) &&
            !DriverManagerForm.CanShowInitialInventory(firstRead, snap), "background restore blocks inventory");
        Assert(tracker.TryComplete("again", restored with { RebootRequired = false }, started, out snap),
            "second restore completes");
        Assert(snap.RestoreVersion == firstRead + 1 && snap.RestartPending,
            "later restore preserves earlier restart request");
        Assert(DriverManagerForm.CanApplyInventory(snap.RestoreVersion, snap) &&
            !DriverManagerForm.CanApplyInventory(firstRead, snap) &&
            !DriverManagerForm.CanApplyInventory(beforeRestore, snap),
            "late first refresh and initial list cannot replace second restore inventory");
        Assert(!DriverManagerForm.ShouldShowScanStatus(true, false) &&
            !DriverManagerForm.ShouldShowScanStatus(false, true) &&
            DriverManagerForm.ShouldShowScanStatus(false, false),
            "automatic scan preserves transfer result and progress until user refresh");

        // Restore completion copy avoids claiming every source INF was newly installed (without touching HKCU language).
        var zhStatus = DriverTransferService.FormatStatus(restoredSnap, static (_, _, zh) => zh);
        Assert(zhStatus.Contains("恢复处理", StringComparison.Ordinal) && !zhStatus.Contains("已安装", StringComparison.Ordinal),
            $"ZH restore copy reflects processed count: {zhStatus}");

        var enStatus = DriverTransferService.FormatStatus(restoredSnap, static (_, en, _) => en);
        Assert(enStatus.Contains("Processed 12", StringComparison.Ordinal) && !enStatus.Contains("Installed 12", StringComparison.Ordinal),
            $"EN restore copy reflects processed count: {enStatus}");

        var ruStatus = DriverTransferService.FormatStatus(restoredSnap, static (ru, _, _) => ru);
        Assert(ruStatus.Contains("Обработано пакетов драйверов: 12", StringComparison.Ordinal)
            && !ruStatus.Contains("Установлено", StringComparison.Ordinal),
            $"RU restore copy reflects processed count: {ruStatus}");
    }

    private static void VerifyDriverZipLimitsAndRoundTrip()
    {
        // Export limits match DriverArchive restore limits exactly.
        Assert(DriverTransferService.ValidateZipExportLimits(
            DriverArchive.DefaultMaxEntries, DriverArchive.DefaultMaxTotalBytes, DriverArchive.DefaultMaxEntryBytes) is null,
            "exact restore limits allowed");
        Assert(DriverTransferService.ValidateZipExportLimits(
            DriverArchive.DefaultMaxEntries + 1, 1024, 1024) is not null,
            "excess entry count rejected");
        Assert(DriverTransferService.ValidateZipExportLimits(
            1, DriverArchive.DefaultMaxEntryBytes + 1, DriverArchive.DefaultMaxEntryBytes + 1) is not null,
            "oversized single file rejected");
        Assert(DriverTransferService.ValidateZipExportLimits(
            10, DriverArchive.DefaultMaxTotalBytes + 1, 1024) is not null,
            "oversized total archive rejected");

        // GUI zip picker rejects non-.zip custom extensions instead of silently creating a folder backup.
        Assert(DriverTransferDialogs.IsAllowedZipArchiveSelection(@"C:\backup\drivers.zip"), "lowercase .zip allowed");
        Assert(DriverTransferDialogs.IsAllowedZipArchiveSelection(@"C:\backup\drivers.ZIP"), "uppercase .ZIP allowed");
        Assert(!DriverTransferDialogs.IsAllowedZipArchiveSelection(@"C:\backup\drivers.bak"), ".bak rejected");
        Assert(!DriverTransferDialogs.IsAllowedZipArchiveSelection(@"C:\backup\drivers"), "extensionless rejected");
        Assert(!DriverTransferDialogs.IsAllowedZipArchiveSelection("   "), "blank path rejected");

        // Real Fastest zip -> DriverArchive.Extract round-trip.
        var root = Path.Combine(Path.GetTempPath(), $"HmbZipRoundTrip_{Guid.NewGuid():N}");
        var src = Path.Combine(root, "src");
        var sub = Path.Combine(src, "pkg.inf_amd64_1");
        var dst = Path.Combine(root, "dst");
        var zipPath = Path.Combine(root, "backup.zip");
        try
        {
            Directory.CreateDirectory(sub);
            var infPath = Path.Combine(sub, "test.inf");
            var binPath = Path.Combine(sub, "firmware.bin");
            var infText = "[Version]\r\nSignature=\"$WINDOWS NT$\"\r\n";
            var binBytes = new byte[4096];
            new Random(42).NextBytes(binBytes);
            File.WriteAllText(infPath, infText);
            File.WriteAllBytes(binPath, binBytes);

            var files = Directory.GetFiles(src, "*", SearchOption.AllDirectories);
            DriverTransferService.CreateFastZipFromDirectory(src, files, zipPath);
            DriverArchive.Extract(zipPath, dst);

            var restoredInf = Path.Combine(dst, "pkg.inf_amd64_1", "test.inf");
            var restoredBin = Path.Combine(dst, "pkg.inf_amd64_1", "firmware.bin");
            AssertEqual(File.ReadAllText(restoredInf), infText, "INF content round-trips");
            Assert(File.ReadAllBytes(restoredBin).SequenceEqual(binBytes), "binary content round-trips");
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    private static void VerifyHardwareCapabilities()
    {
        var zqcIdentity = new HardwareIdentityInfo("HONOR", "ZQC-P", "1.12", "ZhuqueC", "C233");
        var zqcBiosNext = new HardwareIdentityInfo("HONOR", "ZQC-P", "1.13", "ZhuqueC", "C233");
        var mraIdentity = new HardwareIdentityInfo("HONOR", "MRA-XXX", "3.05", "MRA-XXX", "C233");
        var dirtyIdentity = new HardwareIdentityInfo("Honor|Co", "MRA~W5651", "Default string", " ", "C233\nX");

        Assert(!dirtyIdentity.Fingerprint.Contains('|'), "fingerprint strips pipe delimiter");
        Assert(dirtyIdentity.Fingerprint.Contains("UNKNOWN", StringComparison.Ordinal), "placeholder BIOS normalizes to UNKNOWN");

        // 1. Fresh install (no cached record, no legacy flags).
        var freshMra = HardwareCapabilitiesReader.Evaluate(
            mraIdentity, null, snapshotFresh: false, sampledAtUtc: null,
            legacyFnLockSupported: null, legacyLidOpenSupported: null, hunterModeActive: false);
        AssertEqual(freshMra.Get(HardwareFeature.BatteryThresholds).Read, HardwareCapabilityState.Unknown,
            "fresh install battery read starts Unknown");
        Assert(freshMra.ShouldExpose(HardwareFeature.BatteryThresholds),
            "existing core feature stays visible when Unknown");
        Assert(!freshMra.ShouldExpose(HardwareFeature.FnLock), "FnLock hidden until probed");
        Assert(!freshMra.ShouldExpose(HardwareFeature.KeyboardBacklightAuto), "Auto backlight hidden when Unverified");
        Assert(!freshMra.ShouldExpose(HardwareFeature.MagneticCamera), "Magnetic camera hidden when Unknown");
        Assert(freshMra.ShouldExpose(HardwareFeature.PerformanceMode),
            "performance mode is exposed by default across HONOR models");
        Assert(freshMra.CanAuthorizeWrite(HardwareFeature.PerformanceMode, requireFresh: false),
            "interactive performance mode write is allowed by default across HONOR models");
        Assert(!freshMra.CanAuthorizeWrite(HardwareFeature.PerformanceMode, requireFresh: true),
            "automatic performance mode write still requires a fresh capability snapshot");

        // 2. Legacy v3.2.5 upgrade (null capability cache, legacy FnLock/LidOpen flags present).
        var upgradedZqc = HardwareCapabilitiesReader.Evaluate(
            zqcIdentity, null, snapshotFresh: false, sampledAtUtc: null,
            legacyFnLockSupported: true, legacyLidOpenSupported: false, hunterModeActive: false);
        AssertEqual(upgradedZqc.Get(HardwareFeature.FnLock).Read, HardwareCapabilityState.Supported,
            "legacy FnLockSupported=true preserved on upgrade");
        Assert(upgradedZqc.ShouldExpose(HardwareFeature.FnLock), "legacy FnLock remains visible");
        AssertEqual(upgradedZqc.Get(HardwareFeature.LidOpenPowerOn).Read, HardwareCapabilityState.Unsupported,
            "legacy LidOpenPowerOnSupported=false preserved on upgrade");
        Assert(!upgradedZqc.ShouldExpose(HardwareFeature.LidOpenPowerOn), "legacy unsupported LidOpen remains hidden");
        Assert(upgradedZqc.ShouldExpose(HardwareFeature.PerformanceMode), "ZQC-P performance mode remains visible on upgrade");

        // 3. Upgrade from model-whitelisted build: PerformanceWriteEvidence.None on MRA still enables 0x0F04.
        var t0 = new DateTime(2026, 12, 30, 8, 0, 0, DateTimeKind.Utc);
        var mraReadOnly = HardwareCapabilityRecord.Create(
            mraIdentity.Fingerprint, t0,
            HardwareProbeOutcome.Supported,
            HardwareProbeOutcome.Supported,
            HardwareProbeOutcome.Supported,
            HardwareProbeOutcome.Supported,
            PerformanceWriteEvidence.None,
            HardwareProbeOutcome.Supported,
            HardwareProbeOutcome.Unsupported,
            hunterModeObserved: false);
        var mraEvaluated = HardwareCapabilitiesReader.Evaluate(
            mraIdentity, mraReadOnly, snapshotFresh: true, sampledAtUtc: t0,
            legacyFnLockSupported: null, legacyLidOpenSupported: null, hunterModeActive: false, utcNow: t0);
        AssertEqual(mraEvaluated.Get(HardwareFeature.PerformanceMode).Read, HardwareCapabilityState.Supported,
            "MRA 0x0E04 read reports Supported");
        AssertEqual(mraEvaluated.Get(HardwareFeature.PerformanceMode).Write, HardwareCapabilityState.Supported,
            "MRA 0x0F04 write is enabled across HONOR models");
        Assert(mraEvaluated.ShouldExpose(HardwareFeature.PerformanceMode), "MRA performance toggle is shown");
        Assert(mraEvaluated.CanAuthorizeWrite(HardwareFeature.PerformanceMode, requireFresh: true),
            "fresh matching MRA snapshot authorizes performance write");
        Assert(mraEvaluated.CanAuthorizeWrite(HardwareFeature.BatteryThresholds, requireFresh: true),
            "fresh supported core battery read allows existing write path");

        // 4. Transient failure (Unavailable) -> retryable, blocks new write authorization, then recovers.
        var zqcUnavailableRecord = HardwareCapabilityRecord.Create(
            zqcIdentity.Fingerprint, t0,
            HardwareProbeOutcome.Unavailable,
            HardwareProbeOutcome.Unavailable,
            HardwareProbeOutcome.Unavailable,
            HardwareProbeOutcome.Unavailable,
            PerformanceWriteEvidence.ConfirmedWrite,
            HardwareProbeOutcome.Unavailable,
            HardwareProbeOutcome.Unavailable,
            hunterModeObserved: false);
        var zqcUnavailable = HardwareCapabilitiesReader.Evaluate(
            zqcIdentity, zqcUnavailableRecord, snapshotFresh: true, sampledAtUtc: t0,
            legacyFnLockSupported: true, legacyLidOpenSupported: true, hunterModeActive: false, utcNow: t0);
        AssertEqual(zqcUnavailable.Get(HardwareFeature.BatteryThresholds).Read, HardwareCapabilityState.Unavailable,
            "transient battery failure maps to Unavailable");
        Assert(zqcUnavailable.ShouldExpose(HardwareFeature.BatteryThresholds),
            "single transient failure does not permanently hide battery protection");
        Assert(zqcUnavailable.ShouldExpose(HardwareFeature.PerformanceMode),
            "transient failure keeps performance entry visible for retry");
        Assert(!zqcUnavailable.CanAuthorizeWrite(HardwareFeature.PerformanceMode, requireFresh: true),
            "Unavailable blocks performance write authorization");
        Assert(!zqcUnavailable.CanAuthorizeWrite(HardwareFeature.BatteryThresholds, requireFresh: true),
            "Unavailable blocks battery write authorization");
        AssertEqual(zqcUnavailable.Get(HardwareFeature.FnLock).Read, HardwareCapabilityState.Unavailable,
            "fresh Unavailable probe overrides legacy FnLock flag");

        var zqcRecoveredRecord = zqcUnavailableRecord with
        {
            SampledAtUtc = t0.AddSeconds(10),
            BatteryThresholdsRead = HardwareProbeOutcome.Supported,
            BacklightFixedRead = HardwareProbeOutcome.Supported,
            PerformanceModeRead = HardwareProbeOutcome.Supported,
            FnLockRead = HardwareProbeOutcome.Supported
        };
        var zqcRecovered = HardwareCapabilitiesReader.Evaluate(
            zqcIdentity, zqcRecoveredRecord, snapshotFresh: true, sampledAtUtc: t0.AddSeconds(10),
            legacyFnLockSupported: true, legacyLidOpenSupported: true, hunterModeActive: false, utcNow: t0.AddSeconds(11));
        Assert(zqcRecovered.CanAuthorizeWrite(HardwareFeature.PerformanceMode, requireFresh: true),
            "recovery after transient failure restores write authorization");
        AssertEqual(zqcRecovered.Get(HardwareFeature.FnLock).Read, HardwareCapabilityState.Supported,
            "recovery restores FnLock read");

        // 5. Stale snapshot must not authorize fresh-required writes.
        var zqcStale = HardwareCapabilitiesReader.Evaluate(
            zqcIdentity, zqcRecoveredRecord, snapshotFresh: false, sampledAtUtc: t0,
            legacyFnLockSupported: true, legacyLidOpenSupported: true, hunterModeActive: false);
        Assert(!zqcStale.IsFresh, "stale snapshot clears IsFresh");
        Assert(!zqcStale.CanAuthorizeWrite(HardwareFeature.PerformanceMode, requireFresh: true),
            "stale snapshot cannot authorize fresh-required write");
        Assert(zqcStale.CanAuthorizeWrite(HardwareFeature.PerformanceMode, requireFresh: false),
            "performance mode remains interactively actionable when poll is merely aged");

        // 6. Explicit rejection hides entry until BIOS update invalidates record.
        var rejectedRecord = zqcRecoveredRecord with { PerformanceModeWrite = PerformanceWriteEvidence.ExplicitlyRejected };
        var zqcRejected = HardwareCapabilitiesReader.Evaluate(
            zqcIdentity, rejectedRecord, snapshotFresh: true, sampledAtUtc: t0,
            legacyFnLockSupported: true, legacyLidOpenSupported: true, hunterModeActive: false, utcNow: t0);
        AssertEqual(zqcRejected.Get(HardwareFeature.PerformanceMode).Write, HardwareCapabilityState.Unsupported,
            "explicit BIOS rejection disables performance write");
        Assert(!zqcRejected.ShouldExpose(HardwareFeature.PerformanceMode), "rejected performance write hides entry");

        var afterBiosUpdate = HardwareCapabilitiesReader.Evaluate(
            zqcBiosNext, rejectedRecord, snapshotFresh: true, sampledAtUtc: t0,
            legacyFnLockSupported: null, legacyLidOpenSupported: null, hunterModeActive: false, utcNow: t0);
        AssertEqual(afterBiosUpdate.Get(HardwareFeature.PerformanceMode).Read, HardwareCapabilityState.Unknown,
            "BIOS version change invalidates cached probe results");
        AssertEqual(afterBiosUpdate.Get(HardwareFeature.PerformanceMode).Write, HardwareCapabilityState.Supported,
            "BIOS version change clears stale rejection and restores default support");
        Assert(!afterBiosUpdate.IsFresh, "mismatched fingerprint cannot produce a fresh capability view");

        // 7. Serialization round-trip (including legacy VerifiedModel token) + corrupt/mixed overwrite matrix.
        var serialized = mraReadOnly.Serialize();
        Assert(HardwareCapabilityRecord.TryParse(serialized, out var parsed), "valid capability record parses");
        AssertEqual(parsed, mraReadOnly, "capability record round-trips exactly");
        var legacyVerifiedRaw = (mraReadOnly with { PerformanceModeWrite = PerformanceWriteEvidence.VerifiedModel }).Serialize();
        Assert(HardwareCapabilityRecord.TryParse(legacyVerifiedRaw, out var legacyParsed)
            && legacyParsed.PerformanceModeWrite == PerformanceWriteEvidence.VerifiedModel,
            "legacy VerifiedModel token still parses cleanly");
        Assert(!HardwareCapabilityRecord.TryParse(null, out _), "null rejected");
        Assert(!HardwareCapabilityRecord.TryParse("99|" + serialized[2..], out _), "unknown schema rejected");
        Assert(!HardwareCapabilityRecord.TryParse("1||1|Supported|Supported|Supported|Supported|None|Supported|Supported|0", out _),
            "empty fingerprint rejected");
        Assert(!HardwareCapabilityRecord.TryParse("1|FP|999999999999999999999|Supported|Supported|Supported|Supported|None|Supported|Supported|0", out _),
            "out-of-range ticks rejected");
        Assert(!HardwareCapabilityRecord.TryParse("1|FP|1|Bogus|Supported|Supported|Supported|None|Supported|Supported|0", out _),
            "invalid enum rejected");
        AssertEqual(HardwareCapabilityPolicy.MergeProbeOutcome(HardwareProbeOutcome.Supported, HardwareProbeOutcome.Unknown),
            HardwareProbeOutcome.Supported, "Unknown does not overwrite prior probe outcome");
        AssertEqual(HardwareCapabilityPolicy.MergeProbeOutcome(HardwareProbeOutcome.Supported, HardwareProbeOutcome.Unavailable),
            HardwareProbeOutcome.Unavailable, "Unavailable replaces stale success until retry succeeds");
        Assert(mraEvaluated.FormatSummaryLines().Count == 10, "summary formats all 10 hardware features");
    }

    private static void VerifyMraCatalogAndBoundaries()
    {
        var catalog = new DriverUpdateService.SupportProduct[]
        {
            new("OFFE_MRA_U5_24", "HONOR MagicBook Art 14 2024 MRA-W5651 Intel Core Ultra 5 125H 16GB"),
            new("OFFE_MRA_U7_24", "HONOR MagicBook Art 14 2024 MRA-W7651 Intel Core Ultra 7 155H 32GB"),
            new("OFFE_MRA_U5_25", "HONOR MagicBook Art 14 2025 MRA-W5651 Intel Core Ultra 5 225H 16GB"),
            new("OFFE_MRA_QCOM", "HONOR MagicBook Art 14 2024 MRA-W5651 Snapdragon X Elite X1E-80-100 16GB"),
            new("OFFE_MRA_LONG", "HONOR MagicBook Art 14 2024 MRA-W56510 Intel Core Ultra 5 125H 16GB"),
            new("OFFE_BRN_H56", "HONOR MagicBook X14 BRN-H56 AMD Ryzen 5 7640HS 16GB"),
            new("OFFE_BRN_H76", "HONOR MagicBook X14 BRN-H76 AMD Ryzen 7 7840HS 16GB")
        };

        // 1. MRA-XXX stays unmatched (no MRA prefix relaxation), even with a single concrete match or MRA-X56.
        AssertEqual(DriverUpdateService.ExtractTemplateModelPrefix("MRA-XXX"), null,
            "MRA-XXX is never parsed as a verified series template");
        AssertEqual(DriverUpdateService.ExtractTemplateModelPrefix("BRN-HXXB"), ("BRN", "H"),
            "BRN-HXXB remains a valid series template");
        var mraPlaceholder = new DriverUpdateService.MachineIdentity(
            "MRA-XXX", "C233", "Intel Core Ultra 5 125H", 16, ["MRA-XXX", "C233"]);
        var singleCatalog = new DriverUpdateService.SupportProduct[]
        {
            catalog[0],
            new("OFFE_MRA_X56", "HONOR MagicBook Art 14 2024 MRA-X56 Intel Core Ultra 5 125H 16GB")
        };
        var placeholderDiag = DriverUpdateService.EvaluateSupportMatch(singleCatalog, mraPlaceholder);
        AssertEqual(placeholderDiag.Offerings.Count, 0, "MRA-XXX never relaxes to MRA-W5651");
        Assert(!placeholderDiag.Ambiguous, "MRA-XXX reports unmatched rather than ambiguous");
        AssertEqual(placeholderDiag.Basis, "UnverifiedPlaceholder", "MRA-XXX diagnosis names placeholder");
        Assert(DriverUpdateService.DescribeMachineCatalogHint("MRA-XXX", "MRA-XXX", "C233", "Intel Core Ultra 5 125H")
            .Contains("UnverifiedPlaceholder", StringComparison.Ordinal),
            "catalog hint reports unverified placeholder");

        var mixed = new DriverUpdateService.MachineIdentity("MRA-XXX", "C233", "Intel Core Ultra 5 125H",
            16, ["MRA-XXX", "C233", "HONOR MagicBook Art 14 2024"]);
        AssertEqual(DriverUpdateService.EvaluateSupportMatch([catalog[0]], mixed).Basis, "UnverifiedPlaceholder",
            "marketing name and CPU cannot turn MRA-XXX into a board match");
        var embedded = mixed with { DeviceName = "HONOR MRA-XXX", Identifiers = ["HONOR MagicBook Art 14 2024"] };
        AssertEqual(DriverUpdateService.EvaluateSupportMatch([catalog[0]], embedded).Basis, "UnverifiedPlaceholder",
            "placeholder embedded in device name remains unverified");

        // 2. Concrete MRA-W5651 matches exact model + Intel platform + 2024 year + CPU token, excluding 2025/Snapdragon/MRA-W56510.
        var mraConcrete24 = new DriverUpdateService.MachineIdentity(
            "MRA-W5651", "C233", "Intel(R) Core(TM) Ultra 5 125H", 16, ["MRA-W5651", "HONOR MagicBook Art 14 2024"]);
        var concreteMatch = DriverUpdateService.EvaluateSupportMatch(catalog, mraConcrete24);
        AssertEqual(concreteMatch.Offerings.Count, 1, "MRA-W5651 resolves uniquely");
        AssertEqual(concreteMatch.Offerings[0], "OFFE_MRA_U5_24", "Intel 2024 MRA-W5651 picks exact offering");
        Assert(!concreteMatch.Ambiguous, "unique exact match is not ambiguous");

        foreach (var cpu in new[] { "Ultra 7 155H", "Ultra 5 225H" })
        {
            var conflict = new DriverUpdateService.SupportProduct("conflict",
                $"HONOR MagicBook Art 14 2024 MRA-W5651 Intel Core {cpu} 16GB");
            AssertEqual(DriverUpdateService.EvaluateSupportMatch([conflict], mraConcrete24).Offerings.Count, 0,
                "a single conflicting CPU is not a fallback");
        }
        var concreteAndPlaceholder = new DriverUpdateService.MachineIdentity("MRA-XXX", "C233",
            "Intel Core Ultra 5 125H", 16, ["MRA-XXX", "MRA-W5651", "HONOR MagicBook Art 14 2024"]);
        AssertEqual(DriverUpdateService.EvaluateSupportMatch([catalog[0]], concreteAndPlaceholder).Basis,
            "ExactHardwareCode", "a separately verified concrete board still matches");

        // 3. Hardware code boundary prevents MRA-W5651 from matching MRA-W56510.
        var boundaryDiag = DriverUpdateService.EvaluateSupportMatch([catalog[4]], mraConcrete24);
        AssertEqual(boundaryDiag.Offerings.Count, 0, "MRA-W5651 does not substring-match MRA-W56510");

        foreach (var spec in new[] { "RTX-4060", "gtx-1650", "RTX-4070Ti", "FHD-120", "PCI-4" })
        {
            var boards = DriverUpdateService.ExtractConcreteBoardCodes($"MRA-W5651 {spec}");
            Assert(boards.SetEquals(["MRA-W5651"]), "component spec excluded from board identity");
            var withGpu = mraConcrete24 with { Identifiers = ["MRA-W5651", "HONOR MagicBook Art 14 2024", spec] };
            var sibling = catalog[4] with { Description = catalog[4].Description + " " + spec };
            AssertEqual(DriverUpdateService.EvaluateSupportMatch([sibling], withGpu).Offerings.Count, 0,
                "shared component cannot mask conflicting boards");
            var specOnly = withGpu with { Identifiers = [spec], DeviceName = spec };
            AssertEqual(DriverUpdateService.EvaluateSupportMatch([sibling], specOnly).Offerings.Count, 0,
                "component alone cannot earn an exact hardware score");
            var marketingOnly = catalog[0] with { Description = catalog[0].Description.Replace("MRA-W5651", spec) };
            AssertEqual(DriverUpdateService.EvaluateSupportMatch([marketingOnly], mraConcrete24).Offerings.Count, 1,
                "component spec does not veto matching marketing name and CPU");
        }
        Assert(DriverUpdateService.ExtractConcreteBoardCodes("RTX-W5651").Contains("RTX-W5651"),
            "non-spec suffix keeps possible board identity");

        // 4. Duplicate catalog entries sharing one offeringCode deduplicate cleanly.
        var duplicated = new DriverUpdateService.SupportProduct[] { catalog[0], catalog[0] };
        var dupMatch = DriverUpdateService.EvaluateSupportMatch(duplicated, mraConcrete24);
        AssertEqual(dupMatch.Offerings.Count, 1, "duplicate catalog entry deduplicates to one offering");

        // 5. Intel vs Snapdragon cross-platform isolation.
        var snapdragon = new DriverUpdateService.MachineIdentity(
            "MRA-W5651", "C233", "Qualcomm Snapdragon X Elite X1E-80-100", 16, ["MRA-W5651", "2024"]);
        var qcomMatch = DriverUpdateService.EvaluateSupportMatch(catalog, snapdragon);
        AssertEqual(qcomMatch.Offerings.Count, 1, "Snapdragon resolves uniquely");
        AssertEqual(qcomMatch.Offerings[0], "OFFE_MRA_QCOM", "Snapdragon never matches Intel catalog entry");
        AssertEqual(DriverUpdateService.EvaluateSupportMatch([catalog[0]], snapdragon).Offerings.Count, 0,
            "Intel-only catalog returns empty for Snapdragon");
        Assert(DriverUpdateService.ExtractModelYears("Windows 11 2024H2").Count == 0,
            "2024H2 OS token is not mistaken for a model year");

        // 6. Conflicting platforms, years, or CPU tiers without discriminator report Ambiguous.
        var noCpu = new DriverUpdateService.MachineIdentity(
            "MRA-W5651", "", "", 16, ["MRA-W5651"]);
        var ambiguousYears = DriverUpdateService.EvaluateSupportMatch([catalog[0], catalog[2]], noCpu);
        Assert(ambiguousYears.Ambiguous && ambiguousYears.Offerings.Count == 0,
            "conflicting 2024 vs 2025 tied entries report Ambiguous");
        Assert(ambiguousYears.Reason?.Contains("years", StringComparison.OrdinalIgnoreCase) == true,
            "year conflict reason is recorded");
        var ambiguousPlatform = DriverUpdateService.EvaluateSupportMatch([catalog[0], catalog[3]], noCpu);
        Assert(ambiguousPlatform.Ambiguous && ambiguousPlatform.Offerings.Count == 0,
            "conflicting Intel vs Snapdragon tied entries report Ambiguous");
        Assert(ambiguousPlatform.Reason?.Contains("platforms", StringComparison.OrdinalIgnoreCase) == true,
            "platform conflict reason is recorded");

        // 7. Missing SKU and missing CPU tier refuse template fallback.
        var brnNoCpu = new DriverUpdateService.MachineIdentity("BRN-HXXB", "", "", 16, ["BRN-HXXB"]);
        var brnNoCpuDiag = DriverUpdateService.EvaluateSupportMatch(catalog, brnNoCpu);
        AssertEqual(brnNoCpuDiag.Offerings.Count, 0, "missing CPU tier refuses BRN template match");
        AssertEqual(brnNoCpuDiag.Basis, "MissingCpuTier", "missing CPU tier basis reported");

        // 8. BRN-H56 and BRN-H76 regression preserved.
        var brnR5 = new DriverUpdateService.MachineIdentity("BRN-HXXB", "C233", "AMD Ryzen 5 7640HS", 16, ["BRN-HXXB"]);
        var brnR7 = new DriverUpdateService.MachineIdentity("BRN-HXXB", "C233", "AMD Ryzen 7 7840HS", 16, ["BRN-HXXB"]);
        AssertEqual(DriverUpdateService.MatchSupportOfferings(catalog, brnR5).Offerings[0], "OFFE_BRN_H56",
            "BRN-HXXB Ryzen 5 keeps matching BRN-H56");
        AssertEqual(DriverUpdateService.MatchSupportOfferings(catalog, brnR7).Offerings[0], "OFFE_BRN_H76",
            "BRN-HXXB Ryzen 7 keeps matching BRN-H76");
        Assert(DriverUpdateService.HasConflictingTiedOfferings([
                new Dictionary<int, string> { [23] = "1.10" },
                new Dictionary<int, string> { [23] = "1.12" }
            ]),
            "tied offerings disagreeing on BIOS (id 23) are strictly rejected");
    }

    private static void VerifyPerformanceCapabilityGating()
    {
        var t0 = new DateTime(2026, 12, 30, 9, 0, 0, DateTimeKind.Utc);
        var mra = new HardwareIdentityInfo("HONOR", "MRA-XXX", "3.05", "MRA-XXX", "C233");
        var brn = new HardwareIdentityInfo("HONOR", "BRN-H56", "1.08", "BRN-H56", "C233");

        // Non-ZQC-P models (e.g. MRA-XXX and BRN-H56) enable BIOS 0x0F04 by default without model whitelisting.
        var mraRecord = HardwareCapabilityRecord.Create(
            mra.Fingerprint, t0,
            HardwareProbeOutcome.Supported, HardwareProbeOutcome.Supported, HardwareProbeOutcome.Supported,
            HardwareProbeOutcome.Supported, PerformanceWriteEvidence.None,
            HardwareProbeOutcome.Supported, HardwareProbeOutcome.Unsupported, hunterModeObserved: false);
        var mraCaps = HardwareCapabilitiesReader.Evaluate(mra, mraRecord, true, t0, true, false, false, t0);
        Assert(PowerUnlockController.ShouldShowEntry(mraCaps), "MRA performance toggle is shown by default");
        Assert(PowerUnlockController.CanWrite(mraCaps), "MRA performance write is allowed by default");
        Assert(PowerUnlockController.CanAutoSwitchBios(mraCaps), "fresh matching MRA snapshot allows auto BIOS sync");
        Assert(PerformanceModePolicy.ShouldSyncBiosWithWindowsPowerMode(
            PowerUnlockController.CanWrite(mraCaps), hunterModeActive: false),
            "MRA syncs BIOS with Windows power mode when allowed");

        var brnFresh = HardwareCapabilitiesReader.Evaluate(
            brn, null, snapshotFresh: false, sampledAtUtc: null,
            legacyFnLockSupported: null, legacyLidOpenSupported: null, hunterModeActive: false, t0);
        Assert(PowerUnlockController.ShouldShowEntry(brnFresh), "BRN fresh install exposes performance toggle");
        Assert(PowerUnlockController.CanWrite(brnFresh), "BRN fresh install allows interactive performance write");
        Assert(!PowerUnlockController.CanAutoSwitchBios(brnFresh), "BRN fresh install waits for fresh snapshot before auto sync");

        // Legacy VerifiedModel token stays compatible and fresh timestamp checks still apply across all models.
        var legacyVerifiedRecord = mraRecord with
        {
            Fingerprint = brn.Fingerprint,
            PerformanceModeWrite = PerformanceWriteEvidence.VerifiedModel
        };
        var legacyVerifiedFresh = HardwareCapabilitiesReader.Evaluate(brn, legacyVerifiedRecord, true, t0, true, true, false, t0);
        foreach (var (sensorTime, now) in new[] { (t0.AddTicks(1), t0.AddSeconds(1)), (t0, t0.AddSeconds(30)), (t0, t0.AddTicks(-1)) })
        {
            var stale = HardwareCapabilitiesReader.Evaluate(brn, legacyVerifiedRecord, true, sensorTime, true, true, false, now);
            Assert(!stale.IsFresh && !PowerUnlockController.CanAutoSwitchBios(stale),
                "mismatched, expired or future capability samples never authorize automatic writes");
        }
        Assert(PowerUnlockController.ShouldShowEntry(legacyVerifiedFresh), "legacy VerifiedModel toggle shown");
        Assert(PowerUnlockController.CanWrite(legacyVerifiedFresh), "legacy VerifiedModel write allowed");
        Assert(PowerUnlockController.CanAutoSwitchBios(legacyVerifiedFresh), "legacy VerifiedModel fresh snapshot allows auto BIOS sync");
        Assert(!PerformanceModePolicy.ShouldSyncBiosWithWindowsPowerMode(
            PowerUnlockController.CanWrite(legacyVerifiedFresh), hunterModeActive: true),
            "HUNTER mode prevents BIOS sync override");

        // Stale snapshot blocks auto-switch enable while keeping UI/disable reachable.
        var mraStale = HardwareCapabilitiesReader.Evaluate(mra, mraRecord, false, t0, true, true, false, t0);
        Assert(!PowerUnlockController.CanAutoSwitchBios(mraStale), "stale snapshot blocks auto BIOS enable");
        Assert(PowerUnlockController.CanWrite(mraStale), "stale snapshot keeps interactive toggle/exit reachable");

        // Transient Unavailable probe blocks writes while keeping entry visible for retry.
        var mraDown = HardwareCapabilitiesReader.Evaluate(
            mra, mraRecord with { PerformanceModeRead = HardwareProbeOutcome.Unavailable },
            true, t0, true, true, false, t0);
        Assert(PowerUnlockController.ShouldShowEntry(mraDown), "transient failure does not hide performance entry");
        Assert(!PowerUnlockController.CanWrite(mraDown), "transient failure blocks write until retry succeeds");
        Assert(!PowerUnlockController.CanAutoSwitchBios(mraDown), "transient failure blocks auto write");
        Assert(!PerformanceModePolicy.ShouldSyncBiosWithWindowsPowerMode(
            PowerUnlockController.CanWrite(mraDown), hunterModeActive: false),
            "Windows power mode runs independently when BIOS probe is unavailable");
        Assert(PowerUnlockController.WriteUnavailableError(mraDown)
                .Contains("temporarily unavailable", StringComparison.OrdinalIgnoreCase)
                || PowerUnlockController.WriteUnavailableError(mraDown).Contains("暂不可用", StringComparison.Ordinal)
                || PowerUnlockController.WriteUnavailableError(mraDown).Contains("временно недоступно", StringComparison.OrdinalIgnoreCase),
            "transient unavailable reports retryable error");

        // Explicit 0x0E04 or 0x0F04 rejection hides entry and disables writes completely.
        var mraReadRejected = HardwareCapabilitiesReader.Evaluate(
            mra, mraRecord with { PerformanceModeRead = HardwareProbeOutcome.Unsupported },
            true, t0, true, true, false, t0);
        Assert(!PowerUnlockController.ShouldShowEntry(mraReadRejected), "explicit 0x0E04 rejection hides entry");
        Assert(!PowerUnlockController.CanWrite(mraReadRejected), "explicit 0x0E04 rejection disables write");

        var mraRejected = HardwareCapabilitiesReader.Evaluate(
            mra, mraRecord with { PerformanceModeWrite = PerformanceWriteEvidence.ExplicitlyRejected },
            true, t0, true, true, false, t0);
        Assert(!PowerUnlockController.ShouldShowEntry(mraRejected), "explicit 0x0F04 rejection hides entry");
        Assert(!PowerUnlockController.CanWrite(mraRejected), "explicit 0x0F04 rejection disables write");
        Assert(PowerUnlockController.WriteUnavailableError(mraRejected) != PowerUnlockController.WriteUnavailableError(mraDown),
            "explicit rejection uses distinct message from transient unavailable");

        var probes = new PerformanceProbeQueue();
        var schedules = 0;
        Assert(!probes.Start(), "existing poll has no performance request");
        var firstProbe = probes.Request(() => schedules++);
        var secondProbe = probes.Request(() => schedules++);
        Assert(firstProbe == secondProbe && schedules == 1 && !firstProbe.IsCompleted,
            "concurrent consumers wait for the same follow-up, not the previous poll");
        Assert(probes.Start() && !probes.Start(), "one sampler owns the request");
        probes.Finish(true);
        Assert(firstProbe.Result && secondProbe.Result, "both consumers observe successful follow-up");
        var cancelledProbe = probes.Request(() => schedules++);
        probes.Finish(false);
        Assert(!cancelledProbe.Result && !probes.Start(), "shutdown releases queued waiters");

        var reads = 0;
        var current = true;
        HardwareCapabilities? cache = null;
        PerformanceReadiness Prepare(bool automatic, params HardwareCapabilities?[] results)
        {
            reads = 0;
            return PerformanceProbePolicy.PrepareAsync(automatic ? PerformanceProbeIntent.AutomaticEnable : PerformanceProbeIntent.Interactive, () => cache, () => current,
                () =>
                {
                    cache = results[reads++];
                    return Task.FromResult(cache is not null);
                }, automatic ? () => Task.CompletedTask : null).GetAwaiter().GetResult();
        }
        PerformanceReadiness Exit(HardwareCapabilities data, bool tasks) =>
            PerformanceProbePolicy.PrepareAsync(PerformanceProbeIntent.AutomaticExit, () => data, () => true,
                () => throw new Exception("unexpected refresh"), null, () => tasks).GetAwaiter().GetResult();
        Assert(Exit(mraStale, true) == PerformanceReadiness.Ready,
            "an automatic exit need not wait for a stale snapshot refresh");
        Assert(Exit(mraRejected, true) == PerformanceReadiness.Unsupported,
            "an urgent exit cannot bypass explicit refusal");
        Assert(Exit(mraDown, false) == PerformanceReadiness.Unavailable,
            "a missing task cannot turn an unavailable automatic exit into interactive repair");
        foreach (var initial in new HardwareCapabilities?[] { null, brnFresh, mraStale, legacyVerifiedFresh with { IsFresh = false } })
        {
            cache = initial;
            Assert(Prepare(true, mraCaps) == PerformanceReadiness.Ready && reads == 1, "auto refresh repairs missing or stale cache");
            Assert(Prepare(true) == PerformanceReadiness.Ready && reads == 0, "reuse current evidence");
            cache = mraDown;
            Assert(Prepare(false, mraDown) == PerformanceReadiness.Unavailable && reads == 1, "manual failure stays retryable");
            Assert(Prepare(false, mraCaps) == PerformanceReadiness.Ready && reads == 1, "manual retry recovers");
            cache = mraDown;
            Assert(Prepare(true, null, mraCaps) == PerformanceReadiness.Ready && reads == 2, "transient failure can recover");
            cache = mraStale;
            Assert(Prepare(true, mraDown, mraDown) == PerformanceReadiness.Unavailable && reads == 2, "bounded failure");
            Assert(Prepare(true, mraRejected) == PerformanceReadiness.Unsupported && reads == 1, "stop on explicit rejection");
            Assert(Prepare(false) == PerformanceReadiness.Unsupported && reads == 0, "never probe a rejected write");
        }
        cache = mraDown;
        var changed = PerformanceProbePolicy.PrepareAsync(PerformanceProbeIntent.Interactive, () => cache, () => current,
            () => { current = false; cache = mraCaps; return Task.FromResult(true); }, null).GetAwaiter().GetResult();
        Assert(changed == PerformanceReadiness.Superseded, "power, preference, HUNTER or wake change cancels pending write");

        // No-task / moved-exe matrix: interactive Unavailable reaches UAC fallback; auto & Unsupported never do.
        var noTaskRefreshes = 0;
        var noTaskDelays = 0;
        var tasksReady = false;
        PerformanceReadiness PrepareNoTask(bool requireFresh, HardwareCapabilities? initial)
        {
            noTaskRefreshes = 0;
            noTaskDelays = 0;
            cache = initial;
            return PerformanceProbePolicy.PrepareAsync(requireFresh ? PerformanceProbeIntent.AutomaticEnable : PerformanceProbeIntent.Interactive, () => cache, () => true,
                () => { noTaskRefreshes++; return Task.FromResult(false); },
                () => { noTaskDelays++; return Task.CompletedTask; },
                () => tasksReady).GetAwaiter().GetResult();
        }
        Assert(PrepareNoTask(false, mraDown) == PerformanceReadiness.Ready && noTaskRefreshes == 0 && noTaskDelays == 0,
            "interactive Unavailable without tasks proceeds to UAC fallback");
        Assert(PrepareNoTask(false, null) == PerformanceReadiness.Ready && noTaskRefreshes == 0,
            "interactive null cache without tasks proceeds to UAC fallback");
        Assert(PrepareNoTask(false, mraRejected) == PerformanceReadiness.Unsupported && noTaskRefreshes == 0,
            "explicit Unsupported never falls back to UAC even without tasks");
        Assert(PrepareNoTask(true, mraDown) == PerformanceReadiness.Unavailable && noTaskRefreshes == 0 && noTaskDelays == 0,
            "automatic Unavailable without tasks stays silent without waiting");

        // Tasks disappearing mid-flight skip retryDelay and stop cleanly.
        tasksReady = true;
        noTaskRefreshes = 0;
        noTaskDelays = 0;
        cache = mraDown;
        var droppedBeforeDelay = PerformanceProbePolicy.PrepareAsync(PerformanceProbeIntent.AutomaticEnable, () => cache, () => true,
            () => { noTaskRefreshes++; tasksReady = false; return Task.FromResult(false); },
            () => { noTaskDelays++; return Task.CompletedTask; },
            () => tasksReady).GetAwaiter().GetResult();
        Assert(droppedBeforeDelay == PerformanceReadiness.Unavailable && noTaskRefreshes == 1 && noTaskDelays == 0,
            "losing tasks after failed probe skips retry delay");

        tasksReady = true;
        noTaskRefreshes = 0;
        noTaskDelays = 0;
        var droppedDuringDelay = PerformanceProbePolicy.PrepareAsync(PerformanceProbeIntent.AutomaticEnable, () => cache, () => true,
            () => { noTaskRefreshes++; return Task.FromResult(false); },
            () => { noTaskDelays++; tasksReady = false; return Task.CompletedTask; },
            () => tasksReady).GetAwaiter().GetResult();
        Assert(droppedDuringDelay == PerformanceReadiness.Unavailable && noTaskRefreshes == 1 && noTaskDelays == 1,
            "losing tasks during retry delay skips second probe");

        // Elevated re-probe gate after UAC fallback.
        HardwareProbeOutcome? recordedRead = null;
        var elevatedProbes = 0;
        Assert(!PowerUnlockController.TryAuthorizeElevatedWrite(
                mraRejected, () => { elevatedProbes++; return HardwareProbeOutcome.Supported; },
                o => recordedRead = o, out var rejState)
            && rejState == HardwareCapabilityState.Unsupported && elevatedProbes == 0,
            "elevated gate never probes explicit rejection");
        Assert(PowerUnlockController.TryAuthorizeElevatedWrite(
                mraDown, () => { elevatedProbes++; return HardwareProbeOutcome.Supported; },
                o => recordedRead = o, out var okState)
            && okState == HardwareCapabilityState.Supported && recordedRead == HardwareProbeOutcome.Supported,
            "elevated gate re-probes Unavailable and authorizes when 0x0E04 succeeds");
        Assert(!PowerUnlockController.TryAuthorizeElevatedWrite(
                mraDown, () => HardwareProbeOutcome.Unsupported,
                o => recordedRead = o, out var unSupState)
            && unSupState == HardwareCapabilityState.Unsupported && recordedRead == HardwareProbeOutcome.Unsupported,
            "elevated gate maps rejected 0x0E04 to Unsupported");
        Assert(!PowerUnlockController.TryAuthorizeElevatedWrite(
                mraDown, () => HardwareProbeOutcome.Unavailable,
                o => recordedRead = o, out var unAvailState)
            && unAvailState == HardwareCapabilityState.Unavailable && recordedRead == HardwareProbeOutcome.Unavailable,
            "elevated gate keeps transient failure Unavailable");
        Assert(PowerUnlockController.TryAuthorizeElevatedWrite(
                null, () => { throw new InvalidOperationException("should not probe"); }, null, out var nullState)
            && nullState == HardwareCapabilityState.Supported,
            "elevated gate allows null cache by default");

        // Combined call-chain matrix for ExecuteAutoBestPerformanceAsync.
        void RunAutoChain(
            bool hunter, bool canEnable, PowerLineStatus line, bool perfActive, WindowsPowerMode? currentOverlay,
            bool overlayOnly, PerformanceReadiness probeResult, Action? duringProbe, bool biosEnableResult,
            bool stillValid, out bool? pendingSet, out WindowsPowerMode? appliedOverlay, out int probesRun,
            out int biosWrites, out int syncCalls)
        {
            var h = hunter;
            var ce = canEnable;
            var l = line;
            var pa = perfActive;
            var ov = currentOverlay;
            bool? p = null;
            WindowsPowerMode? ao = null;
            var pr = 0;
            var bw = 0;
            var sc = 0;
            PerformanceModePolicy.ExecuteAutoBestPerformanceAsync(
                () => h, () => ce, () => l, () => pa, () => ov,
                v => p = v, m => ao = m, () => sc++, overlayOnly,
                () =>
                {
                    pr++;
                    duringProbe?.Invoke();
                    return Task.FromResult(probeResult);
                },
                () => stillValid,
                () => { bw++; return Task.FromResult(biosEnableResult); }).GetAwaiter().GetResult();
            pendingSet = p; appliedOverlay = ao; probesRun = pr; biosWrites = bw; syncCalls = sc;
        }

        // Case 1: HUNTER blocks overlayOnly, normal, and low-battery paths without probing.
        foreach (var ovOnly in new[] { false, true })
        {
            RunAutoChain(true, false, PowerLineStatus.Online, false, WindowsPowerMode.BestPowerEfficiency,
                ovOnly, PerformanceReadiness.Ready, null, true, true,
                out var p, out var ao, out var pr, out var bw, out var sc);
            Assert(p is null && ao is null && pr == 0 && bw == 0 && sc == 0,
                "HUNTER ignores auto BestPerformance regardless of overlayOnly or battery");
        }

        // Case 2: Low battery (<20%) on AC blocks BestPerformance even with overlayOnly=true, arms pending, steps saver->balanced.
        foreach (var ovOnly in new[] { false, true })
        {
            RunAutoChain(false, false, PowerLineStatus.Online, false, WindowsPowerMode.BestPowerEfficiency,
                ovOnly, PerformanceReadiness.Unavailable, null, true, true,
                out var p, out var ao, out var pr, out var bw, out var sc);
            Assert(p == true && ao == WindowsPowerMode.Balanced && pr == 0 && bw == 0 && sc == 0,
                "low battery on AC waits without probing BIOS or setting BestPerformance");
        }

        // Case 3: Low battery on AC with PerformanceModeActive=true leaves overlay untouched and arms pending.
        RunAutoChain(false, false, PowerLineStatus.Online, true, WindowsPowerMode.Balanced,
            true, PerformanceReadiness.Unavailable, null, true, true,
            out var pActiveWait, out var aoActiveWait, out var prActiveWait, out var bwActiveWait, out _);
        Assert(pActiveWait == true && aoActiveWait is null && prActiveWait == 0 && bwActiveWait == 0,
            "low battery exitAttempted keeps pending armed without BestPerformance overlay");

        // Case 4: Eligible AC + overlayOnly=true applies only Windows BestPerformance without probing BIOS.
        RunAutoChain(false, true, PowerLineStatus.Online, false, WindowsPowerMode.Balanced,
            true, PerformanceReadiness.Ready, null, true, true,
            out var pOv, out var aoOv, out var prOv, out var bwOv, out var scOv);
        Assert(pOv == false && aoOv == WindowsPowerMode.BestPerformance && prOv == 0 && bwOv == 0 && scOv == 0,
            "overlayOnly when eligible sets Windows BestPerformance without probing BIOS");

        // Case 5: Eligible AC + Unavailable probe falls back to Windows BestPerformance only.
        RunAutoChain(false, true, PowerLineStatus.Online, false, WindowsPowerMode.Balanced,
            false, PerformanceReadiness.Unavailable, null, true, true,
            out var pUnavail, out var aoUnavail, out var prUnavail, out var bwUnavail, out var scUnavail);
        Assert(pUnavail == false && aoUnavail == WindowsPowerMode.BestPerformance && prUnavail == 1 && bwUnavail == 0 && scUnavail == 0,
            "Unavailable BIOS probe falls back to Windows BestPerformance");

        // Case 6: Battery drops below 20% or HUNTER turns on during probe -> re-checked before writing.
        {
            var canEn = true;
            bool? p = null; WindowsPowerMode? ao = null; var bw = 0;
            PerformanceModePolicy.ExecuteAutoBestPerformanceAsync(
                () => false, () => canEn, () => PowerLineStatus.Online, () => false, () => WindowsPowerMode.BestPowerEfficiency,
                v => p = v, m => ao = m, () => { }, false,
                () => { canEn = false; return Task.FromResult(PerformanceReadiness.Ready); },
                () => true, () => { bw++; return Task.FromResult(true); }).GetAwaiter().GetResult();
            Assert(p == true && ao == WindowsPowerMode.Balanced && bw == 0,
                "battery drop during probe arms pending and skips BIOS/BestPerformance");
        }
        {
            var hunterOn = false;
            bool? p = null; WindowsPowerMode? ao = null; var bw = 0;
            PerformanceModePolicy.ExecuteAutoBestPerformanceAsync(
                () => hunterOn, () => true, () => PowerLineStatus.Online, () => false, () => WindowsPowerMode.Balanced,
                v => p = v, m => ao = m, () => { }, false,
                () => { hunterOn = true; return Task.FromResult(PerformanceReadiness.Ready); },
                () => true, () => { bw++; return Task.FromResult(true); }).GetAwaiter().GetResult();
            Assert(p is null && ao is null && bw == 0,
                "HUNTER activation during probe aborts auto switch cleanly");
        }

        // Case 7: Superseded during probe leaves pending untouched.
        RunAutoChain(false, true, PowerLineStatus.Online, false, WindowsPowerMode.Balanced,
            false, PerformanceReadiness.Superseded, null, true, true,
            out var pSup, out var aoSup, out _, out var bwSup, out _);
        Assert(pSup is null && aoSup is null && bwSup == 0,
            "Superseded probe leaves pending AC flag untouched");

        // Case 8: BIOS enable failure falls back to overlay only when conditions remain valid.
        RunAutoChain(false, true, PowerLineStatus.Online, false, WindowsPowerMode.Balanced,
            false, PerformanceReadiness.Ready, null, false, true,
            out var pFail, out var aoFail, out _, out var bwFail, out _);
        Assert(pFail == false && aoFail == WindowsPowerMode.BestPerformance && bwFail == 1,
            "failed BIOS enable falls back to Windows BestPerformance");
        {
            var canEn = true; WindowsPowerMode? ao = null;
            PerformanceModePolicy.ExecuteAutoBestPerformanceAsync(
                () => false, () => canEn, () => PowerLineStatus.Online, () => false, () => WindowsPowerMode.Balanced,
                _ => { }, m => ao = m, () => { }, false,
                () => Task.FromResult(PerformanceReadiness.Ready),
                () => true, () => { canEn = false; return Task.FromResult(false); }).GetAwaiter().GetResult();
            Assert(ao is null, "failed BIOS enable skips BestPerformance overlay once battery drops");
        }

        // Case 9: Already active BIOS performance syncs overlay without redundant enable write.
        RunAutoChain(false, true, PowerLineStatus.Online, true, WindowsPowerMode.Balanced,
            false, PerformanceReadiness.Ready, null, true, true,
            out var pAlready, out var aoAlready, out var prAlready, out var bwAlready, out var scAlready);
        Assert(pAlready == false && aoAlready is null && prAlready == 1 && bwAlready == 0 && scAlready == 1,
            "already-active BIOS performance skips redundant enable and syncs overlay");

        // Preflight call-chain matrix for manual/auto Windows power mode binding (ResolveBeforeBiosWriteAsync).
        WindowsPowerMode? pfOverlay = null;
        var pfNotified = 0;
        var pfRes = PerformanceApplyService.ResolveBeforeBiosWriteAsync(
            enablePerformance: true, WindowsPowerMode.BestPerformance, manual: true,
            _ => Task.FromResult(PerformanceReadiness.Unavailable), () => true,
            () => mraDown, () => false, () => (true, string.Empty),
            m => { pfOverlay = m; return true; }, () => pfNotified++).GetAwaiter().GetResult();
        Assert(pfRes is { Kind: PerformanceApplyKind.WindowsOnly }
            && pfOverlay == WindowsPowerMode.BestPerformance && pfNotified == 1,
            "manual Windows BestPerformance still applies overlay when BIOS retry stays Unavailable");

        pfOverlay = null; pfNotified = 0;
        var pfLowBat = PerformanceApplyService.ResolveBeforeBiosWriteAsync(
            enablePerformance: true, WindowsPowerMode.BestPerformance, manual: true,
            _ => Task.FromResult(PerformanceReadiness.Unavailable), () => true,
            () => mraDown, () => false, () => (false, "low battery"),
            m => { pfOverlay = m; return true; }, () => pfNotified++).GetAwaiter().GetResult();
        Assert(pfLowBat is { Kind: PerformanceApplyKind.Rejected } && pfOverlay is null && pfNotified == 0,
            "manual BestPerformance fallback skips overlay when battery dropped below 20%");

        pfOverlay = null; pfNotified = 0;
        var pfBalHunter = PerformanceApplyService.ResolveBeforeBiosWriteAsync(
            enablePerformance: false, WindowsPowerMode.Balanced, manual: true,
            _ => Task.FromResult(PerformanceReadiness.Unavailable), () => true,
            () => mraDown, () => true, () => (false, "offline"),
            m => { pfOverlay = m; return true; }, () => pfNotified++).GetAwaiter().GetResult();
        Assert(pfBalHunter is { Kind: PerformanceApplyKind.WindowsOnly }
            && pfOverlay == WindowsPowerMode.Balanced && pfNotified == 1,
            "Balanced overlay fallback still applies during HUNTER or offline");

        pfOverlay = null; pfNotified = 0;
        var pfNoTask = PerformanceApplyService.ResolveBeforeBiosWriteAsync(
            enablePerformance: true, WindowsPowerMode.BestPerformance, manual: true,
            intent => PerformanceProbePolicy.PrepareAsync(intent, () => mraDown, () => true,
                () => Task.FromResult(false), null, () => false),
            () => true, () => mraDown, () => false, () => (true, string.Empty),
            m => { pfOverlay = m; return true; }, () => pfNotified++).GetAwaiter().GetResult();
        Assert(pfNoTask is null && pfOverlay is null,
            "manual Unavailable without tasks clears preflight so UAC fallback can run");

        var autoExit = PerformanceApplyService.ResolveBeforeBiosWriteAsync(
            enablePerformance: false, WindowsPowerMode.Balanced, manual: false,
            intent => PerformanceProbePolicy.PrepareAsync(intent, () => mraDown, () => true,
                () => throw new Exception("missing task"), null, () => false),
            () => true, () => mraDown, () => false, () => (false, string.Empty),
            m => { pfOverlay = m; return true; }, () => pfNotified++).GetAwaiter().GetResult();
        Assert(autoExit is { Kind: PerformanceApplyKind.WindowsOnly } && pfOverlay == WindowsPowerMode.Balanced
            && pfNotified == 1, "panel automatic exit without a task stays independent of UAC repair");
        pfOverlay = null; pfNotified = 0;

        var pfDead = PerformanceApplyService.ResolveBeforeBiosWriteAsync(
            enablePerformance: true, WindowsPowerMode.BestPerformance, manual: true,
            _ => Task.FromResult(PerformanceReadiness.Ready), () => false,
            () => mraCaps, () => false, () => (true, string.Empty),
            m => { pfOverlay = m; return true; }, () => pfNotified++).GetAwaiter().GetResult();
        Assert(pfDead is { Kind: PerformanceApplyKind.ConditionsChanged } && pfOverlay is null,
            "disposed page aborts before overlay or BIOS write");

        pfOverlay = null; pfNotified = 0;
        var pfRej = PerformanceApplyService.ResolveBeforeBiosWriteAsync(
            enablePerformance: true, WindowsPowerMode.BestPerformance, manual: true,
            _ => Task.FromResult(PerformanceReadiness.Unsupported), () => true,
            () => mraRejected, () => false, () => (true, string.Empty),
            m => { pfOverlay = m; return true; }, () => pfNotified++).GetAwaiter().GetResult();
        Assert(pfRej is { Kind: PerformanceApplyKind.WindowsOnly }
            && pfOverlay == WindowsPowerMode.BestPerformance && pfNotified == 1,
            "explicit BIOS rejection keeps manual Windows power mode working independently");

        // HUNTER stays read-only across all models.
        Assert(mraCaps.Get(HardwareFeature.SpecialPerformance).Write == HardwareCapabilityState.Unsupported,
            "special performance extension (HUNTER) is always read-only");
        var hunterCaps = HardwareCapabilitiesReader.Evaluate(mra, mraRecord, true, t0, true, false, hunterModeActive: true, t0);
        AssertEqual(hunterCaps.Get(HardwareFeature.SpecialPerformance).Read, HardwareCapabilityState.Supported,
            "active HUNTER is observable independently");
        Assert(hunterCaps.ShouldExpose(HardwareFeature.SpecialPerformance), "read-only HUNTER indicator can display");
    }

    private static void VerifyEnhancedSelfTest()
    {
        // 1. Summary vs detail line counting across all 6 statuses.
        var sampleReport = string.Join(Environment.NewLine,
            "# Header",
            "Summary: Supported=2, Unsupported=1, NotPresent=1, Unavailable=1, Unverified=1, Attention=1",
            "- [OK] A: ok",
            "- [OK] B: ok",
            "- [--] C: no",
            "- [NP] D: absent",
            "- [UA] E: denied",
            "- [UV] F: pending",
            "- [!] G: warn",
            "- note: ignored");
        AssertEqual(
            HardwareSelfTestService.CountLineStatuses(sampleReport),
            new SelfTestCounts(Supported: 2, Unsupported: 1, NotPresent: 1, Unavailable: 1, Unverified: 1, Attention: 1),
            "6-status counter matches detail tags exactly");

        // 2. Synthetic 128-byte EDID with sRGB chromaticity + binary serial + 0xFF ASCII serial + 0xFC name.
        var edid = new byte[128];
        new byte[] { 0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x00 }.CopyTo(edid, 0);
        // Manufacturer "BOE" (B=2, O=15, E=5) -> (2<<10)|(15<<5)|5 = 0x09E5
        edid[8] = 0x09; edid[9] = 0xE5;
        // Product code 0x0A12 LE
        edid[10] = 0x12; edid[11] = 0x0A;
        // Binary serial number (must never appear in summary)
        edid[12] = 0xDE; edid[13] = 0xAD; edid[14] = 0xBE; edid[15] = 0xEF;
        // sRGB primaries (approximate 10-bit): R(0.640,0.330) G(0.300,0.600) B(0.150,0.060) W(0.313,0.329)
        static int Q(double v) => (int)Math.Round(v * 1024.0);
        int rx = Q(0.640), ry = Q(0.330), gx = Q(0.300), gy = Q(0.600),
            bx = Q(0.150), by = Q(0.060), wx = Q(0.313), wy = Q(0.329);
        edid[25] = (byte)(((rx & 3) << 6) | ((ry & 3) << 4) | ((gx & 3) << 2) | (gy & 3));
        edid[26] = (byte)(((bx & 3) << 6) | ((by & 3) << 4) | ((wx & 3) << 2) | (wy & 3));
        edid[27] = (byte)(rx >> 2); edid[28] = (byte)(ry >> 2);
        edid[29] = (byte)(gx >> 2); edid[30] = (byte)(gy >> 2);
        edid[31] = (byte)(bx >> 2); edid[32] = (byte)(by >> 2);
        edid[33] = (byte)(wx >> 2); edid[34] = (byte)(wy >> 2);
        // Descriptor 0xFF: ASCII serial (must be skipped)
        edid[54 + 3] = 0xFF;
        System.Text.Encoding.ASCII.GetBytes("SN99887766\n").CopyTo(edid, 54 + 5);
        // Descriptor 0xFC: monitor name (kept)
        edid[72 + 3] = 0xFC;
        System.Text.Encoding.ASCII.GetBytes("NE140QDM-NX1\n").CopyTo(edid, 72 + 5);

        SetEdidChecksum(edid);
        var parsedEdid = HardwareSelfTestService.ParseEdidSummary(edid);
        Assert(parsedEdid is not null, "valid EDID parses");
        AssertEqual(parsedEdid!.Value.ManufacturerId, "BOE", "EDID manufacturer decoded");
        AssertEqual(parsedEdid.Value.ProductCode, (ushort)0x0A12, "EDID product code decoded");
        AssertEqual(parsedEdid.Value.DisplayName, "NE140QDM-NX1", "EDID display name extracted");
        Assert(parsedEdid.Value.HasValidChromaticity, "sRGB EDID chromaticity passes validation");
        Assert(!parsedEdid.Value.ChromaticitySummary.Contains("SN99887766", StringComparison.Ordinal)
            && !(parsedEdid.Value.DisplayName?.Contains("SN99887766", StringComparison.Ordinal) ?? false),
            "EDID serial descriptor never leaks");

        // Invalid/degenerate chromaticity and malformed header.
        var degenerate = (byte[])edid.Clone();
        Array.Clear(degenerate, 25, 10);
        SetEdidChecksum(degenerate);
        Assert(HardwareSelfTestService.ParseEdidSummary(degenerate)?.HasValidChromaticity == false,
            "zeroed EDID chromaticity rejected");
        Assert(HardwareSelfTestService.ParseEdidSummary(new byte[64]) is null, "short EDID rejected");

        // 3. ALS token redaction & audio component detection.
        var alsTokens = HardwareSelfTestService.ExtractAlsHardwareTokens(
            @"ACPI\ACPI0008\2&DABA3FF&0_SERIAL", "Ambient Light Sensor");
        AssertEqual(alsTokens.Count, 1, "ALS keeps only ACPI0008 token");
        AssertEqual(alsTokens[0], "ACPI0008", "ALS strips instance suffix");
        AssertEqual(HardwareSelfTestService.ExtractAlsHardwareTokens(
            @"HID\VID_8086&PID_1234\6&11223344", "HID Keyboard").Count, 0,
            "non-ALS sensor excluded");

        var audioComponents = HardwareSelfTestService.DetectAudioComponentNames(
            ["Histen APO", "Awinic SmartAmp", "widths test", "DTS Audio Effects", "Elevoc Mic"]);
        Assert(audioComponents.Contains("Histen") && audioComponents.Contains("Awinic")
            && audioComponents.Contains("DTS") && audioComponents.Contains("Elevoc")
            && audioComponents.Count == 4,
            "audio component detection catches real names without substring false positive on DTS");

        // 4. CPU summary preserves existing tier format while catalog hint exposes platform; redaction strips personal strings.
        var cpuSummary = HardwareSelfTestService.FormatCpuSummary("Intel(R) Core(TM) Ultra 5 125H");
        Assert(cpuSummary.Contains("(tier=U5)", StringComparison.Ordinal),
            "CPU summary keeps tier=U5 format");
        var qcomSummary = HardwareSelfTestService.FormatCpuSummary("Snapdragon X Elite X1E-80-100");
        Assert(qcomSummary.Contains("(tier=XE)", StringComparison.Ordinal),
            "Snapdragon summary exposes tier=XE");
        var intelHint = DriverUpdateService.DescribeMachineCatalogHint("MRA-XXX", "MRA-XXX", "C233", "Intel(R) Core(TM) Ultra 5 125H");
        var qcomHint = DriverUpdateService.DescribeMachineCatalogHint("MRA-XXX", "MRA-XXX", "C233", "Snapdragon X Elite X1E-80-100");
        Assert(intelHint.Contains("platform=Intel", StringComparison.Ordinal)
            && qcomHint.Contains("platform=Snapdragon", StringComparison.Ordinal),
            "driver catalog hint exposes platform");
        var redacted = HardwareSelfTestService.SanitizeText(
            @"C:\Users\Alice\report.txt on ALICE-LAPTOP by Alice",
            @"C:\Users\Alice", "Alice", "ALICE-LAPTOP");
        Assert(!redacted.Contains("Alice", StringComparison.OrdinalIgnoreCase)
            && !redacted.Contains("ALICE-LAPTOP", StringComparison.OrdinalIgnoreCase),
            "sanitizer removes profile path, username, and hostname");
    }

    private static void VerifyMagneticCameraPolicy()
    {
        Assert(MagneticCameraPolicy.IsCameraDevicePath(@"\\?\USB#VID_04F2&PID_B75C#{e5323777-f976-4f5b-9b55-b94699c46e44}\global"),
            "matches KSCATEGORY_VIDEO_CAMERA interface path");
        Assert(!MagneticCameraPolicy.IsCameraDevicePath(@"\\?\HID#VID_27C6&PID_0F9A#{4d1e55b2-f16f-11cf-88cb-001111000030}"),
            "ignores non-camera HID path");

        // 1. Non-magnetic machine: USB camera events stay silent without prior WMI magnetic events.
        var s = MagneticCameraState.Initial;
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.DeviceConnected, 1000, privacyOff: false, out var n, "camera-A");
        AssertEqual(n, MagneticCameraNotificationKind.None, "non-magnetic webcam attach stays silent");
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.DeviceDisconnected, 2000, privacyOff: false, out n, "camera-A");
        AssertEqual(n, MagneticCameraNotificationKind.None, "disconnect stays silent");
        AssertEqual(s.Slot, MagneticCameraSlotState.Unknown, "USB disappearance never infers stored");

        // 2. Normal pull -> orient -> connect -> duplicate rotate -> flip -> brief disconnect/reconnect -> store.
        s = MagneticCameraState.Initial;
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.SlotRemoved, 1000, false, out n);
        AssertEqual(n, MagneticCameraNotificationKind.None, "slot removed waits for USB connection");
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.OrientationFacingUser, 1100, false, out n);
        AssertEqual(n, MagneticCameraNotificationKind.None, "orientation before USB waits for connection");
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.DeviceConnected, 1400, false, out n, "camera-A");
        AssertEqual(n, MagneticCameraNotificationKind.ConnectedFacingUser, "connect reports facing user");
        // Duplicate orientation inside debounce window suppressed.
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.OrientationFacingUser, 1600, false, out n);
        AssertEqual(n, MagneticCameraNotificationKind.None, "duplicate facing-user event suppressed");
        // Actual orientation flip notifies once.
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.OrientationFacingAway, 2000, false, out n);
        AssertEqual(n, MagneticCameraNotificationKind.OrientationFacingAway, "orientation change notifies once");
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.OrientationFacingAway, 2200, false, out n);
        AssertEqual(n, MagneticCameraNotificationKind.None, "repeated facing-away suppressed");
        // Brief USB bounce must not infer stored or spam Connected again.
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.DeviceDisconnected, 3000, false, out n, "camera-A");
        AssertEqual(n, MagneticCameraNotificationKind.None, "brief disconnect emits nothing");
        AssertEqual(s.Slot, MagneticCameraSlotState.Removed, "brief disconnect keeps slot removed");
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.DeviceConnected, 3500, false, out n, "camera-A");
        AssertEqual(n, MagneticCameraNotificationKind.None, "short reconnect suppressed");
        var paired = s;
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.DeviceConnected, 3600, false, out n, "camera-B");
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.DeviceDisconnected, 3700, false, out n, "camera-B");
        AssertEqual(s, paired, "a different camera cannot disconnect or replace a paired device");
        // F8 privacy off while connected warns without unmuting.
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.PrivacyChanged, 4000, true, out n);
        AssertEqual(n, MagneticCameraNotificationKind.PrivacyOff, "privacy off reminds user");
        Assert(s.IsPrivacyOff, "privacy flag stays preserved");
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.PrivacyChanged, 4100, true, out n);
        AssertEqual(n, MagneticCameraNotificationKind.None, "duplicate privacy-off suppressed");
        // Confirmed storage notifies once.
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.SlotStored, 5000, true, out n);
        AssertEqual(n, MagneticCameraNotificationKind.Stored, "confirmed storage notifies");
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.SlotStored, 5200, true, out n);
        AssertEqual(n, MagneticCameraNotificationKind.None, "duplicate storage suppressed");

        var stored = s;
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.DeviceConnected, 5300, true, out n, "camera-B");
        Assert(n == MagneticCameraNotificationKind.None && s == stored, "external USB does not open a stored slot");
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.SlotRemoved, 6000, false, out n);
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.DeviceConnected, 12000, false, out n, "camera-B");
        Assert(n == MagneticCameraNotificationKind.None && s.Connection != MagneticCameraConnectionState.Connected,
            "old magnetic event cannot authorize a later USB arrival");
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.OrientationFacingUser, 16000, false, out n);
        Assert(n == MagneticCameraNotificationKind.None && s.DevicePath is null, "unpaired USB evidence expires");

        s = MagneticCameraPolicy.Transition(MagneticCameraState.Initial, MagneticCameraEventKind.DeviceConnected,
            1000, false, out n, "camera-A");
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.DeviceConnected, 1100, false, out n, "camera-B");
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.SlotRemoved, 1200, false, out n);
        Assert(n == MagneticCameraNotificationKind.None && s.DevicePath is null, "ambiguous arrivals stay unpaired");

        // 3. Out-of-order: USB arrives before SlotRemoved while privacy is off.
        s = MagneticCameraState.Initial;
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.DeviceConnected, 1000, true, out n, "camera-A");
        AssertEqual(n, MagneticCameraNotificationKind.None, "no notification until magnetic clue observed");
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.SlotRemoved, 1200, true, out n);
        AssertEqual(n, MagneticCameraNotificationKind.ConnectedPrivacyOff, "out-of-order attach reports connected with privacy off");
        Assert(MagneticCameraPolicy.NotificationText(n) is not null, "all emitted notifications have localized text");
    }

    private static void VerifyWakeRecoveryPolicy()
    {
        Assert(WakeRecoveryPolicy.ShouldSkipBacklightWrite(0x03, 60, KeyboardBacklightLevel.Low, 60),
            "matching mode and timeout skips redundant wake write");
        Assert(WakeRecoveryPolicy.ShouldSkipBacklightWrite(0x04, 300, KeyboardBacklightLevel.High, 999),
            "timeout comparison clamps write target to MaxTimeoutSeconds");
        Assert(!WakeRecoveryPolicy.ShouldSkipBacklightWrite(0x02, 60, KeyboardBacklightLevel.Low, 60),
            "drifted mode forces write");
        Assert(!WakeRecoveryPolicy.ShouldSkipBacklightWrite(0x03, 30, KeyboardBacklightLevel.Low, 60),
            "drifted timeout forces write");
        Assert(!WakeRecoveryPolicy.ShouldSkipBacklightWrite(null, 60, KeyboardBacklightLevel.Low, 60),
            "unreadable mode does not skip restore");

        Assert(WakeRecoveryPolicy.ResolveDelayMilliseconds(0) == 2_500, "attempt 0 delay");
        Assert(WakeRecoveryPolicy.ResolveDelayMilliseconds(1) > WakeRecoveryPolicy.ResolveDelayMilliseconds(0),
            "attempt 1 backs off");
        Assert(WakeRecoveryPolicy.ResolveDelayMilliseconds(2) >= WakeRecoveryPolicy.ResolveDelayMilliseconds(1),
            "attempt 2 backs off");
        Assert(WakeRecoveryPolicy.ResolveDelayMilliseconds(99) == 6_000, "delay clamps safely");

        var timers = 0;
        var finalizers = 0;
        WakePowerRecovery Finish(WakeAttemptOutcome outcome) => WakeRecoveryPolicy.FinishBacklightAsync(
            outcome, () => timers++, () => { finalizers++; return Task.CompletedTask; }).GetAwaiter().GetResult();
        Assert(Finish(WakeAttemptOutcome.Unconfirmed) == WakePowerRecovery.WindowsOnly && timers == 1 && finalizers == 0,
            "unknown result rearms timer and permits only the Windows overlay");
        Assert(Finish(WakeAttemptOutcome.Completed) == WakePowerRecovery.WindowsAndBios && timers == 1 && finalizers == 1,
            "confirmed completion runs the schedule finalizer once");
        Assert(!WakeRecoveryPolicy.ShouldContinueAttempts(0, 3, WakeAttemptOutcome.Unconfirmed, true, false),
            "unconfirmed command NEVER retries");
        Assert(!WakeRecoveryPolicy.ShouldContinueAttempts(0, 3, WakeAttemptOutcome.Completed, false, false),
            "stale wake generation stops immediately");
        Assert(!WakeRecoveryPolicy.ShouldContinueAttempts(0, 3, WakeAttemptOutcome.Completed, true, true),
            "disposed context stops immediately");
        Assert(WakeRecoveryPolicy.ShouldContinueAttempts(0, 3, WakeAttemptOutcome.BusyOrNotReady, true, false),
            "busy slot retries on next bounded attempt");
        Assert(WakeRecoveryPolicy.ShouldContinueAttempts(1, 3, WakeAttemptOutcome.TransientFailure, true, false),
            "transient WMI failure retries within bound");
        Assert(!WakeRecoveryPolicy.ShouldContinueAttempts(2, 3, WakeAttemptOutcome.TransientFailure, true, false),
            "stops after bounded max attempts");
    }

    private static void SetEdidChecksum(byte[] edid)
        => edid[127] = unchecked((byte)-edid.Take(127).Sum(b => (int)b));

    private static void VerifyEdidFallbackAndPriority()
    {
        // Priority: FactoryTable > FactoryIcc > EdidApproximate > None.
        AssertEqual(DisplayColorProfile.ResolveSourcePriority(true, true, true), PanelColorSource.FactoryTable,
            "factory table wins over ICC and EDID");
        AssertEqual(DisplayColorProfile.ResolveSourcePriority(false, true, true), PanelColorSource.FactoryIcc,
            "factory ICC wins over EDID");
        AssertEqual(DisplayColorProfile.ResolveSourcePriority(false, false, true), PanelColorSource.EdidApproximate,
            "EDID fills in when factory table and ICC are absent");
        AssertEqual(DisplayColorProfile.ResolveSourcePriority(false, false, false), PanelColorSource.None,
            "missing valid data stays None");

        // Internal MonitorDevicePath registry key extraction.
        AssertEqual(
            DisplayColorProfile.ExtractDisplayRegistryKey(@"\\?\DISPLAY#BOE0A12#4&1234abcd&0&UID8388688#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}"),
            ("BOE0A12", "4&1234abcd&0&UID8388688"),
            "extracts internal display model and instance subkeys");
        Assert(DisplayColorProfile.ExtractDisplayRegistryKey(@"\\?\ROOT#BASICDISPLAY#0000#{1234}") is null,
            "rejects non-DISPLAY paths");

        // Valid sRGB EDID builds finite RGB-to-XYZ matrix; zeroed/collinear/bad-header return null.
        var edid = new byte[128];
        new byte[] { 0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x00 }.CopyTo(edid, 0);
        static int Q(double v) => (int)Math.Round(v * 1024.0);
        int rx = Q(0.640), ry = Q(0.330), gx = Q(0.300), gy = Q(0.600),
            bx = Q(0.150), by = Q(0.060), wx = Q(0.3127), wy = Q(0.3290);
        edid[25] = (byte)(((rx & 3) << 6) | ((ry & 3) << 4) | ((gx & 3) << 2) | (gy & 3));
        edid[26] = (byte)(((bx & 3) << 6) | ((by & 3) << 4) | ((wx & 3) << 2) | (wy & 3));
        edid[27] = (byte)(rx >> 2); edid[28] = (byte)(ry >> 2);
        edid[29] = (byte)(gx >> 2); edid[30] = (byte)(gy >> 2);
        edid[31] = (byte)(bx >> 2); edid[32] = (byte)(by >> 2);
        edid[33] = (byte)(wx >> 2); edid[34] = (byte)(wy >> 2);
        SetEdidChecksum(edid);
        var matrix = DisplayColorProfile.ParseEdidPrimaries(edid);
        Assert(matrix is not null, "valid sRGB EDID yields RGB-to-XYZ matrix");
        Assert(Math.Abs((matrix![1, 0] + matrix[1, 1] + matrix[1, 2]) - 1.0) < 0.01,
            "matrix luminance row sums to ~1 for white");

        var zeroed = (byte[])edid.Clone();
        Array.Clear(zeroed, 25, 10);
        SetEdidChecksum(zeroed);
        var corrupted = (byte[])edid.Clone();
        corrupted[12] ^= 1;
        Assert(DisplayColorProfile.ParseEdidPrimaries(corrupted) is null &&
            HardwareSelfTestService.ParseEdidSummary(corrupted)?.HasValidChromaticity == false,
            "checksum failure blocks both diagnostics and fallback");
        var invalid = (byte[])edid.Clone();
        invalid[27] = 200;
        SetEdidChecksum(invalid);
        Assert(DisplayColorProfile.ParseEdidPrimaries(invalid) is null, "x+y above physical range rejected");
        Assert(DisplayColorProfile.ParseEdidPrimaries(zeroed) is null, "zeroed EDID chromaticity rejected");
        Assert(DisplayColorProfile.ParseEdidPrimaries(new byte[128]) is null, "bad EDID header rejected");
    }

    private static void VerifyAudioDiagnostics()
    {
        AssertEqual(AudioDiagnostics.StackNames.Length, 7, "all seven audio stacks are covered");
        foreach (var backend in new[] { SpeakerBackendKind.Awinic, SpeakerBackendKind.HonorHisten, SpeakerBackendKind.Nahimic })
        {
            var probe = new SpeakerSelfTestProbe(backend, AudioProfile.Music, "", RegistryValueValid: true);
            AudioStackDiagnosis Check(bool component, bool valid) => AudioDiagnostics.ClassifyRegistrySpeaker(
                probe with { RegistryValueValid = valid }, backend, backend.ToString(), false, component, true, false);
            AssertEqual(Check(false, true).Status, AudioStackStatus.ComponentMissing, "registry backend alone cannot prove support");
            AssertEqual(Check(true, false).Status, AudioStackStatus.InterfaceUnsupported, "invalid value does not confirm control");
            var confirmed = Check(true, true);
            Assert(confirmed.Status == AudioStackStatus.Supported && confirmed.Detail.Contains("registry control"),
                "registry plus component is distinct from live RPC");
        }

        AssertEqual(
            AudioDiagnostics.Classify(new AudioStackEvidence("Nahimic", true, false, false, false, false, false, false, false)).Status,
            AudioStackStatus.HardwareMissing, "absent evidence reports HardwareMissing");
        AssertEqual(
            AudioDiagnostics.Classify(new AudioStackEvidence("Nahimic", true, false, false, true, false, false, false, false)).Status,
            AudioStackStatus.ComponentMissing, "single orphan registry key never reports Supported");
        AssertEqual(
            AudioDiagnostics.Classify(new AudioStackEvidence("Senary", true, true, false, false, false, false, false, false)).Status,
            AudioStackStatus.ComponentMissing, "hardware without APO/service reports ComponentMissing");
        AssertEqual(
            AudioDiagnostics.Classify(new AudioStackEvidence("DTS", true, true, true, false, true, false, false, false)).Status,
            AudioStackStatus.ServiceUnavailable, "stopped service reports ServiceUnavailable");
        AssertEqual(
            AudioDiagnostics.Classify(new AudioStackEvidence("ForteMedia", true, false, true, true, true, true, false, true)).Status,
            AudioStackStatus.ServiceUnavailable, "timed-out probe reports ServiceUnavailable");
        AssertEqual(
            AudioDiagnostics.Classify(new AudioStackEvidence("Elevoc", true, false, true, false, false, false, false, false)).Status,
            AudioStackStatus.InterfaceUnsupported, "present component without working interface reports InterfaceUnsupported");
        AssertEqual(
            AudioDiagnostics.Classify(new AudioStackEvidence("Awinic", false, true, true, false, false, false, false, false)).Status,
            AudioStackStatus.Unadapted, "Awinic reports Unadapted even when installed");
        AssertEqual(
            AudioDiagnostics.Classify(new AudioStackEvidence("Histen", false, false, true, true, false, false, false, false)).Status,
            AudioStackStatus.Unadapted, "Histen reports Unadapted even when installed");
        AssertEqual(
            AudioDiagnostics.Classify(new AudioStackEvidence("DTS", true, true, true, false, true, true, true, false)).Status,
            AudioStackStatus.Supported, "verified live interface reports Supported");
    }
}
'@

    Set-Content -Path (Join-Path $tempDir 'Verify.csproj') -Value $csproj -Encoding utf8
    Set-Content -Path (Join-Path $tempDir 'VerifyMain.cs') -Value $programCs -Encoding utf8

    dotnet run --project (Join-Path $tempDir 'Verify.csproj') --nologo
    if ($LASTEXITCODE -ne 0) {
        throw "Verification failed with exit code $LASTEXITCODE"
    }
}
finally {
    if ($tempDirCreated -and (Test-Path -LiteralPath $tempDir)) {
        $resolvedDir = (Resolve-Path -LiteralPath $tempDir).Path
        $tempItem = Get-Item -LiteralPath $resolvedDir
        if ($resolvedDir -ne $tempDir -or !$tempItem.PSIsContainer -or ($tempItem.Attributes -band [System.IO.FileAttributes]::ReparsePoint)) {
            throw "Unexpected verification directory: $resolvedDir"
        }
        Remove-Item -LiteralPath $resolvedDir -Recurse -Force
    }
}
