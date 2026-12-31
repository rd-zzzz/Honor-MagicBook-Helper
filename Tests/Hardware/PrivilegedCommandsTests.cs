namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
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
}
