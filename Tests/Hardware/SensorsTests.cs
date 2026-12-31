using Sensors = HonorMagicBookHelper.HardwareSensorController;

namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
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

        AssertEqual(Sensors.ParseKeyboardBacklightTimeout(new byte[] { 0x00, 0x00, 0x00 }), (ushort)0, "0x1206 never timeout");
        AssertEqual(Sensors.ParseKeyboardBacklightTimeout(new byte[] { 0x00, 0x3C, 0x00 }), (ushort)60, "0x1206 60s timeout");
        AssertEqual(Sensors.ParseKeyboardBacklightTimeout(new byte[] { 0x00, 0x2C, 0x01 }), (ushort)300, "0x1206 300s LE uint16 timeout");
        AssertEqual(Sensors.ParseKeyboardBacklightTimeout(new byte[] { 0x00, 0x58, 0x02 }), (ushort)600, "0x1206 accepts values above the UI 300s offer");
        AssertEqual(Sensors.ParseKeyboardBacklightTimeout(new byte[] { 0x00, 0xFF, 0xFF }), (ushort)65535, "0x1206 accepts the full uint16 boundary");
        AssertEqual(KeyboardBacklightController.ClampTimeout(600), (ushort)300, "Write timeout clamps values above 300s");
        AssertEqual(KeyboardBacklightController.ClampTimeout(65535), (ushort)300, "Write timeout clamps the uint16 boundary");
        AssertEqual(KeyboardBacklightController.ClampTimeout(0), (ushort)0, "Write timeout keeps never");
        Assert(Sensors.ParseKeyboardBacklightTimeout(new byte[] { 0x01, 0x3C, 0x00 }) is null, "0x1206 non-zero status rejected");
        Assert(Sensors.ParseKeyboardBacklightTimeout(new byte[] { 0x00, 0x3C }) is null, "0x1206 short response rejected");

        var cachedLegacy = new HardwareSensorSnapshot(now, 2100, 2200, 48, 32, 1, 70, 90, 2000, 2000, 0, 1, 1, 100);
        var freshlyRead = cachedLegacy with { KeyboardBacklightTimeout = 60 };
        AssertEqual(Sensors.KeepWrittenSettings(freshlyRead, cachedLegacy).KeyboardBacklightTimeout, 60,
            "Keep with a legacy snapshot without timeout preserves the fresh 0x1206 reading");
        var cachedTimeout = cachedLegacy with { KeyboardBacklightTimeout = 30 };
        AssertEqual(Sensors.KeepWrittenSettings(freshlyRead, cachedTimeout).KeyboardBacklightTimeout, 30,
            "Keep uses the cached timeout when it has one");
        AssertEqual(Sensors.KeepWrittenSettings(cachedLegacy, cachedTimeout).KeyboardBacklightTimeout, 30,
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
        var keptLegacyGated = Sensors.KeepWrittenSettings(freshGated, legacyMissingGated);
        AssertEqual(keptLegacyGated.KeyboardBacklightMode, 4, "Keep legacy snapshot preserves fresh backlight mode");
        AssertEqual(keptLegacyGated.ChargeStart, 40, "Keep legacy snapshot preserves fresh charge start");
        AssertEqual(keptLegacyGated.ChargeEnd, 70, "Keep legacy snapshot preserves fresh charge end");
        AssertEqual(keptLegacyGated.PerformanceMode, 1, "Keep legacy snapshot preserves fresh performance mode");
        AssertEqual(keptLegacyGated.FnLockMode, 2, "Keep legacy snapshot preserves fresh Fn Lock mode");
        AssertEqual(keptLegacyGated.LidOpenPowerOn, 1, "Keep legacy snapshot preserves fresh lid-open power-on");
        AssertEqual(keptLegacyGated.KeyboardBacklightTimeout, 60, "Keep legacy snapshot preserves fresh timeout");

        foreach (var partial in new[] { snap with { ChargeStart = null }, snap with { ChargeEnd = null } })
        {
            var kept = Sensors.KeepWrittenSettings(freshGated, partial);
            AssertEqual((kept.ChargeStart, kept.ChargeEnd), (freshGated.ChargeStart, freshGated.ChargeEnd),
                "Incomplete cached thresholds cannot split the fresh pair");
        }
        var enable = PrivilegedHardware.SnapshotPatchFor("--apply-power-unlock", "True")!;
        var disable = PrivilegedHardware.SnapshotPatchFor("--apply-power-unlock", "False")!;
        var enabled = enable(Sensors.KeepWrittenSettings(freshGated, snap));
        AssertEqual(enabled.PerformanceMode, 1, "Performance write overrides cached smart mode");
        AssertEqual(disable(enabled).PerformanceMode, 0, "Smart mode restored");
        AssertEqual(disable(enable(snap with { PerformanceMode = 3 })).PerformanceMode, 3, "Preserve HUNTER");
        Assert(PrivilegedHardware.SnapshotPatchFor("--apply-power-unlock", "bad") is null, "Reject invalid mode");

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

        Assert(Sensors.NormalizeCpuTemperature(0) is null, "0 C CPU temperature treated as unknown");
        Assert(Sensors.NormalizeCpuTemperature(-1) is null, "Negative CPU temperature treated as unknown");
        AssertEqual(Sensors.NormalizeCpuTemperature(52), 52, "Positive CPU temperature kept");

        AssertEqual(Sensors.ComputeChargerWatts(20000L * 5000L), 100, "20V x 5A = 100 W");
        Assert(Sensors.ComputeChargerWatts(0) is null, "0 uW returns null");
        Assert(Sensors.ComputeChargerWatts(500_000_000L) is null, ">400 W rejected");

        AssertEqual(Sensors.ParseCharger200WFlag(new byte[] { 0x00, 0x01 }), 200, "0x3C06 [00 01] returns 200 W");
        Assert(Sensors.ParseCharger200WFlag(new byte[] { 0x00, 0x00 }) is null, "0x3C06 [00 00] returns null");
        Assert(Sensors.ParseCharger200WFlag(new byte[] { 0x01, 0x01 }) is null, "0x3C06 non-zero status rejected");
        Assert(Sensors.ParseCharger200WFlag(new byte[] { 0x00 }) is null, "0x3C06 short response rejected");

        AssertEqual(Sensors.ParseSignedTemperature(new byte[] { 0x00, 0x00, 48 }), 48, "Positive temperature");
        AssertEqual(Sensors.ParseSignedTemperature(new byte[] { 0x00, 0x00, 0 }), 0, "Zero temperature");
        AssertEqual(Sensors.ParseSignedTemperature(new byte[] { 0x00, 0x01, 5 }), -5, "Negative temperature sign byte");
        Assert(Sensors.ParseSignedTemperature(new byte[] { 0x00, 0x00 }) is null, "Short temperature response rejected");

        var future = snap with { SampledAt = DateTime.UtcNow.AddMinutes(5) };
        Assert(!future.IsFresh, "Future snapshot is not fresh");
        var stale = snap with { SampledAt = DateTime.UtcNow.AddSeconds(-35) };
        Assert(!stale.IsFresh, "35s old snapshot is not fresh");
        Assert(!HardwareSensorSnapshot.TryParse($"req|{long.MaxValue}|1|2|3|4|5|6|7|8|9|10|11|12", out _), "Out-of-range DateTime ticks fail safely");
    }

    private static void VerifyWmiBackoff()
    {
        // Immediate async failure (<60 s) keeps advancing backoff instead of spinning at 2 s forever.
        AssertEqual(ResilientWmiWatcher.ComputeNextReconnectAttempt(10_000, 10_250, 2), 2, "Short failure keeps attempt");
        // Sustained healthy session (>=60 s) resets backoff back to initial 2 s delay.
        AssertEqual(ResilientWmiWatcher.ComputeNextReconnectAttempt(10_000, 75_000, 4), 0, "Healthy run resets attempt");
    }

    private static void VerifyFanRpmFilter()
    {
        AssertEqual(Sensors.NormalizeFanRpm(0), 0, "0 RPM (fan stopped) kept");
        AssertEqual(Sensors.NormalizeFanRpm(2450), 2450, "Normal RPM kept");
        AssertEqual(Sensors.NormalizeFanRpm(8000), 8000, "Boundary 8000 RPM kept");
        Assert(Sensors.NormalizeFanRpm(8001) is null, "8001 RPM rejected");
        Assert(Sensors.NormalizeFanRpm(12269) is null, "Torn reading 12269 rejected");
        Assert(Sensors.NormalizeFanRpm(53645) is null, "Torn reading 53645 rejected");
        Assert(Sensors.NormalizeFanRpm(-1) is null, "Negative RPM rejected");

        // Response 02 08: actual speed in bytes 1-2, target in 3-4; both take the torn-read
        // filter because both come from the same EC update.
        AssertEqual(Sensors.ParseFanResponse([0x00, 0x40, 0x09, 0x50, 0x0C]),
            ((int?)0x0940, (int?)0x0C50), "Fan response parses actual and target");
        AssertEqual(Sensors.ParseFanResponse([0x00, 0x40, 0x09, 0x01, 0x39]),
            ((int?)0x0940, (int?)null), "Torn target speed is rejected");
        AssertEqual(Sensors.ParseFanResponse([0x00, 0x40, 0x09]),
            ((int?)0x0940, (int?)null), "Short fan response leaves the target unknown");

        // 0x0902/0x1902/0x100902/0x110902 signed word parsing (HotInterface::GetVoltageUSB*/GetCurrentUSB*).
        AssertEqual(Sensors.ParseSignedWord([0x00, 0x00, 0x20, 0x4E]), 20000, "Positive signed word parsed");
        AssertEqual(Sensors.ParseSignedWord([0x00, 0x01, 0xE8, 0x03]), -1000, "Negative sign byte negates magnitude");
        AssertEqual(Sensors.ParseSignedWord([0x01, 0x00, 0x20, 0x4E]), 0, "Non-zero status returns 0");
        AssertEqual(Sensors.ParseSignedWord([0x00, 0x00, 0x20]), 0, "Short buffer returns 0");
    }

    private static void VerifyWatcherRecovery()
    {
        // initial WMI subscribe failure schedules reconnect only when throwOnError is false.
        Assert(ResilientWmiWatcher.ShouldScheduleInitialReconnect(throwOnError: false, maxAttempts: 5),
            "non-throwing initial subscribe schedules reconnect");
        Assert(!ResilientWmiWatcher.ShouldScheduleInitialReconnect(throwOnError: true, maxAttempts: 5),
            "throwing initial subscribe delegates retry to caller");
        Assert(!ResilientWmiWatcher.ShouldScheduleInitialReconnect(throwOnError: false, maxAttempts: 0),
            "zero retry budget does not schedule");
    }

    private static void VerifySamplingGaps()
    {
        // large sampling gap triggers baseline reset.
        Assert(!SystemStateReader.ShouldResetForGap(1_000), "1s gap keeps baseline");
        Assert(SystemStateReader.ShouldResetForGap(600_000), "10m gap resets baseline");
    }

    private static void VerifyModeReconciliation()
    {
        // mode refresh readback effects are gated by FunctionHotkeysEnabled.
        Assert(HelperApplicationContext.ShouldApplyModeRefreshEffects(true), "hotkeys on applies mode effects");
        Assert(!HelperApplicationContext.ShouldApplyModeRefreshEffects(false), "hotkeys off skips mode effects");

        // snapshot reconciliation preserves newer event-driven performance/backlight state.
        var staleSnap = new HardwareSensorSnapshot(
            DateTime.UtcNow, 2000, 1800, 50, 34,
            KeyboardBacklightMode: 0x02, ChargeStart: 70, ChargeEnd: 90,
            Fan1TargetRpm: 2100, Fan2TargetRpm: 1900, PerformanceMode: 0x00, FnLockMode: 1, LidOpenPowerOn: 1);
        var reconciled = Sensors.ReconcileSnapshotWithRegistry(
            staleSnap, hunterActive: false, performanceActive: true, backlight: KeyboardBacklightLevel.High);
        AssertEqual(reconciled.PerformanceMode, (int?)0x01, "preserves newer PerformanceMode");
        AssertEqual(reconciled.KeyboardBacklightMode, (int?)0x04, "preserves newer backlight High");
        AssertEqual(reconciled.CpuTemperature, (int?)50, "keeps unrelated temperature reading");
    }
}
