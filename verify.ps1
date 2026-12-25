$ErrorActionPreference = 'Stop'

$root = $PSScriptRoot
$tempDir = Join-Path ([System.IO.Path]::GetTempPath()) ("HonorMagicBookHelperVerify_" + [System.Guid]::NewGuid().ToString('N'))

try {
    New-Item -ItemType Directory -Path $tempDir -Force | Out-Null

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
    <Compile Include="$root\**\*.cs" Exclude="$root\obj\**\*;$root\bin\**\*" />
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

    [STAThread]
    private static int Main()
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        WindowsFormsSynchronizationContext.AutoInstall = false;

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
        Run("BiosColorCalibration", VerifyBiosColorCalibration);

        Console.WriteLine($"ALL {_passed} VERIFICATION SUITES PASSED.");
        return 0;
    }

    private static void Run(string name, Action body)
    {
        body();
        _passed++;
        Console.WriteLine($"[PASS] {name}");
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
                var sec = (now / 1000.0) % 60.0;
                var phase = sec < 30 ? 0 : sec < 40 ? (sec - 30) / 10 : (60 - sec) / 20;
                var step = (int)Math.Round(5 * ((1 - Math.Cos(phase * Math.PI)) / 2));
                visitedSteps.Add(step);
            }
        }
        for (var s = 0; s <= 5; s++)
            Assert(visitedSteps.Contains(s), $"Rhythm visited step {s}");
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
        var snap = new HardwareSensorSnapshot(now, 2100, 2200, 48, 32, 1, 70, 90, 2000, 2000, 0, 1, 1, 100);
        var line = snap.Serialize("req-1");
        Assert(HardwareSensorSnapshot.TryParse(line, out var parsed), "15-field parse");
        AssertEqual(parsed, snap, "Snapshot roundtrip");

        var legacy14 = $"req-legacy14|{now.Ticks}|2100|2200|48|32|1|70|90|2000|2000|0|1|1";
        Assert(HardwareSensorSnapshot.TryParse(legacy14, out var parsed14) && parsed14.ChargerWatts is null,
            "14-field legacy snapshot parses with null ChargerWatts");

        var legacy13 = $"req-legacy|{now.Ticks}|2100|2200|48|32|1|70|90|2000|2000|0|1";
        Assert(HardwareSensorSnapshot.TryParse(legacy13, out var parsed13) && parsed13.LidOpenPowerOn is null && parsed13.ChargerWatts is null,
            "13-field legacy snapshot parses with null LidOpenPowerOn and ChargerWatts");

        Assert(HardwareSensorController.NormalizeCpuTemperature(0) is null, "0 C CPU temperature treated as unknown");
        Assert(HardwareSensorController.NormalizeCpuTemperature(-1) is null, "Negative CPU temperature treated as unknown");
        AssertEqual(HardwareSensorController.NormalizeCpuTemperature(52), 52, "Positive CPU temperature kept");

        AssertEqual(HardwareSensorController.ComputeChargerWatts(20000L * 5000L), 100, "20V x 5A = 100 W");
        Assert(HardwareSensorController.ComputeChargerWatts(0) is null, "0 uW returns null");
        Assert(HardwareSensorController.ComputeChargerWatts(500_000_000L) is null, ">400 W rejected");

        Assert(PowerAlertService.IsLowPowerCharger(45), "45 W charger triggers low-power alert");
        Assert(PowerAlertService.IsLowPowerCharger(20), "20 W charger triggers low-power alert");
        Assert(!PowerAlertService.IsLowPowerCharger(60), "60 W charger does not trigger alert");
        Assert(!PowerAlertService.IsLowPowerCharger(65), "65 W charger does not trigger alert");
        Assert(!PowerAlertService.IsLowPowerCharger(100), "100 W charger does not trigger alert");
        Assert(!PowerAlertService.IsLowPowerCharger(null), "Unknown wattage does not trigger alert");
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
        AssertEqual(patched.ChargeStart, 40, "Patched Home start = 40");
        AssertEqual(patched.ChargeEnd, 70, "Patched Home end = 70");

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
        Assert(BacklightScheduleService.ShouldRestoreBacklightAtStartup(KeyboardBacklightLevel.Low, 0x03, true), "Matching backlight with stored timeout still reapplies");
        Assert(BacklightScheduleService.ShouldRestoreBacklightAtStartup(null, 0x02, true), "Timeout-only preference restores");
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
    }

    private static void VerifyForteMediaMicrophoneBackend()
    {
        AssertEqual(LocalRpcClient.RpcOptCallTimeout, 12u, "RPC_C_OPT_CALL_TIMEOUT must equal 12");

        // Truth table across all 8 (beamforming, noiseReduction, bypass) combinations.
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

        Assert(SpeakerEffectController.IsValidHistenMode(0) && SpeakerEffectController.IsValidHistenMode(18), "Histen bounds 0..18");
        Assert(!SpeakerEffectController.IsValidHistenMode(-1) && !SpeakerEffectController.IsValidHistenMode(19), "Histen out-of-range rejected");
        Assert(SpeakerEffectController.IsValidAwinicMode(0) && SpeakerEffectController.IsValidAwinicMode(15), "Awinic bounds 0..15");
        Assert(!SpeakerEffectController.IsValidAwinicMode(-1) && !SpeakerEffectController.IsValidAwinicMode(16), "Awinic out-of-range rejected");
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

        var threw = false;
        try { _ = BiosColorCalibration.BuildReadBlockRequest(128); }
        catch (ArgumentOutOfRangeException) { threw = true; }
        Assert(threw, "Out-of-range block index rejected");

        // Block 0 header parsing (matches live ZQC-P capture: 00 CC DD 61 03 D5).
        Assert(BiosColorCalibration.TryParseBlock0Header(new byte[] { 0x00, 0xCC, 0xDD, 0x61, 0x03, 0xD5 }, out var blocks, out var lastBytes)
            && blocks == 97 && lastBytes == 981, "ZQC-P block 0 header parsed");
        Assert(BiosColorCalibration.TryParseBlock0Header(new byte[] { 0x00, 0xCC, 0xDD, 0x01, 0x00, 0x00 }, out blocks, out lastBytes)
            && blocks == 1 && lastBytes == 0, "Zero lastBlockBytes accepted as full block");
        Assert(!BiosColorCalibration.TryParseBlock0Header(new byte[] { 0x00, 0xCC, 0xDD, 0x01, 0x00 }, out _, out _), "Short header rejected");
        Assert(!BiosColorCalibration.TryParseBlock0Header(new byte[] { 0x01, 0xCC, 0xDD, 0x61, 0x03, 0xD5 }, out _, out _), "Non-zero status rejected");
        Assert(!BiosColorCalibration.TryParseBlock0Header(new byte[] { 0x00, 0xAA, 0xDD, 0x61, 0x03, 0xD5 }, out _, out _), "Bad magic rejected");
        Assert(!BiosColorCalibration.TryParseBlock0Header(new byte[] { 0x00, 0xCC, 0xDD, 0x00, 0x03, 0xD5 }, out _, out _), "Zero dataBlocks rejected");
        Assert(!BiosColorCalibration.TryParseBlock0Header(new byte[] { 0x00, 0xCC, 0xDD, 0x7F, 0x03, 0xD5 }, out _, out _), "dataBlocks > 126 rejected");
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

        DisplayColorProfile.InvalidateCache();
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
    Remove-Item -Path $tempDir -Recurse -Force -ErrorAction SilentlyContinue
}
