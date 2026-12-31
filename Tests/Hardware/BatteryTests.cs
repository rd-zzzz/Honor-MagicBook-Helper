namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static void VerifyBatteryProtection()
    {
        foreach (var raw in new string?[] { null, "Home", "Home, Office", "1", "Disabled", "Home" })
        {
            var parsed = HardwareSettings.ParseEnum<BatteryProtectionMode>(raw);
            AssertEqual(parsed, raw switch
            {
                "Home" or "1" => BatteryProtectionMode.Home,
                "Disabled" => BatteryProtectionMode.Disabled,
                _ => (BatteryProtectionMode?)null
            }, "Stored battery mode must be a single defined value");
        }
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

    private static void VerifyBatteryPercent()
    {
        // Unknown is 0xFF (all bits set): bitwise AND must not treat High/Low/Critical/Charging as unknown.
        static void Check(BatteryChargeStatus flags, float charge, int? expected)
            => AssertEqual(DeviceState.BatteryPercent(flags, charge), expected, $"battery flags={flags}, charge={charge}");

        Check(BatteryChargeStatus.High | BatteryChargeStatus.Charging, 0.9f, 90);
        Check(BatteryChargeStatus.Charging, 0.5f, 50);
        Check(BatteryChargeStatus.High, 0.85f, 85);
        Check(BatteryChargeStatus.Low, 0.25f, 25);
        Check(BatteryChargeStatus.Critical, 0.04f, 4);
        Check(0, 0.55f, 55);
        Check(BatteryChargeStatus.Unknown, 1.0f, null);
        Check(BatteryChargeStatus.NoSystemBattery, 0.0f, null);
        Check(BatteryChargeStatus.High | BatteryChargeStatus.NoSystemBattery, 0.8f, null);
        Check(0, -0.01f, null);
        Check(0, 1.01f, null);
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

    private static void VerifyReportPaths()
    {
        // BatteryReport accepts only the canonical output path.
        var allowed = BatteryReport.OutputPath;
        Assert(BatteryReport.IsAllowedOutputPath(allowed), "Exact BatteryReport.OutputPath allowed");
        Assert(BatteryReport.IsAllowedOutputPath(allowed.ToUpperInvariant()), "Case-insensitive canonical path allowed");
        Assert(!BatteryReport.IsAllowedOutputPath(null), "Null report path rejected");
        Assert(!BatteryReport.IsAllowedOutputPath(""), "Empty report path rejected");
        Assert(!BatteryReport.IsAllowedOutputPath("battery-report.html"), "Relative report path rejected");
        Assert(!BatteryReport.IsAllowedOutputPath(@"C:\Windows\Temp\evil.html"), "Foreign report path rejected");
        Assert(!BatteryReport.IsAllowedOutputPath(@"\\?\" + allowed), "Extended-length device path rejected");
        Assert(!BatteryReport.IsAllowedOutputPath(@"\\.\pipe\test"), "Device pipe path rejected");
        AssertThrows<InvalidOperationException>(() => BatteryReport.Write(@"C:\Windows\Temp\evil-honor-report.html"),
            "BatteryReport.Write rejects foreign path before touching filesystem");
    }

    private static void VerifyRestoreGeneration()
    {
        // BC-PROT-01: one-time full charge restore guard rejects changed generation or cleared/replaced mode.
        Assert(BatteryProtectionService.ShouldCommitOneTimeRestore(5, 5, BatteryProtectionMode.Office, BatteryProtectionMode.Office),
            "BC-PROT-01: matching one-time restore commits");
        Assert(!BatteryProtectionService.ShouldCommitOneTimeRestore(5, 6, BatteryProtectionMode.Office, BatteryProtectionMode.Office),
            "BC-PROT-01: preference change during await aborts restore");
        Assert(!BatteryProtectionService.ShouldCommitOneTimeRestore(5, 5, BatteryProtectionMode.Office, null),
            "BC-PROT-01: cleared one-time flag aborts restore");
        Assert(!BatteryProtectionService.ShouldCommitOneTimeRestore(5, 5, BatteryProtectionMode.Office, BatteryProtectionMode.Home),
            "BC-PROT-01: replaced restore target aborts restore");
    }

    private static void VerifyRelativeCapacity()
    {
        // BC-CAP-01: 0xFFFFFFFF (-1) rate and BATTERY_CAPACITY_RELATIVE flag rejected.
        var negOneBuf = new byte[16];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(negOneBuf.AsSpan(12, 4), -1);
        AssertEqual(BatteryCapacityReader.ParseBatteryStatusRate(negOneBuf), (double?)null, "BC-CAP-01: 0xFFFFFFFF rejected");
        Assert(BatteryCapacityReader.IsRelativeCapacity(0x40000000u), "BC-CAP-01: relative flag detected");
        Assert(!BatteryCapacityReader.IsRelativeCapacity(0x80000000u), "BC-CAP-01: system battery flag is not relative");
    }

    private static void VerifyChargerPolicy()
    {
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
    }
}
