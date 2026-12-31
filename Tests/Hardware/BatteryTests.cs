namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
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
}
