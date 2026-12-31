namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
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
}
