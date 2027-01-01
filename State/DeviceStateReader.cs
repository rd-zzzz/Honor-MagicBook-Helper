namespace HonorMagicBookHelper;

/// <summary>
/// Device state normalized to a single form for the tray tooltip and the control
/// panel. Previously reading, converting to text and assembling the line lived in one
/// tooltip method; the window needed the first two steps without the third, and a copy
/// of the logic would sooner or later diverge from the original (for example, in the
/// question of when to show "?" instead of a value).
///
/// The rules are exactly the same as the tooltip had:
/// 1. the sensor snapshot is fresh (no older than 30 seconds) - take hardware readings from
///    the snapshot (performance and HUNTER flags always come from the registry);
/// 2. the snapshot is missing or stale - fall back to the values from the registry;
/// 3. neither is available - null, and the caller decides what to show.
/// </summary>
internal readonly record struct DeviceState(
    bool HasHardwareState,
    DateTime? SampledAt,
    KeyboardBacklightLevel? Backlight,
    BatteryProtectionMode? BatteryMode,
    int? ChargeStart,
    int? ChargeEnd,
    bool PerformanceModeActive,
    bool HunterModeActive,
    int? CpuTemperature,
    int? BatteryTemperature,
    int? Fan1Rpm,
    int? Fan2Rpm,
    int? Fan1TargetRpm,
    int? Fan2TargetRpm,
    FnLockMode? FnLock,
    bool? LidOpenPowerOn = null,
    ushort? KeyboardBacklightTimeout = null,
    HardwareCapabilities? Capabilities = null,
    CoreControlVisibility Controls = default)
{
    private static readonly CoreControlCache ControlCache = new();

    internal static DeviceState Read()
    {
        var settings = HardwareSettings.ReadTooltipState();
        var fresh = HardwareSensorSnapshot.TryParse(settings.SensorSnapshot, out var hardware)
            && hardware.IsFresh;

        // (0,0) is the transient pair written while turning the limit off, not a reading:
        // neither the mode nor the thresholds are reported for it, so the overview meter and
        // the tray tooltip fall back the same way the battery page does.
        var transitional = BatteryProtectionController.IsTransitional(hardware.ChargeStart, hardware.ChargeEnd);
        var mode = ResolveBatteryMode(fresh, hardware.ChargeStart, hardware.ChargeEnd,
            settings.BatteryProtection);

        var backlight = fresh
            ? hardware.KeyboardBacklightMode switch
            {
                0x02 => KeyboardBacklightLevel.Off,
                0x03 => KeyboardBacklightLevel.Low,
                0x04 => KeyboardBacklightLevel.High,
                _ => settings.KeyboardBacklight
            }
            : settings.KeyboardBacklight;

        var backlightTimeout = fresh
            && hardware.KeyboardBacklightTimeout is >= 0 and <= ushort.MaxValue
            ? (ushort)hardware.KeyboardBacklightTimeout.Value
            : HardwareSettings.KeyboardBacklightTimeout;

        var fnLock = fresh
            ? FnLockController.FromRaw(hardware.FnLockMode) ?? HardwareSettings.FnLock
            : HardwareSettings.FnLock;

        var lidOpenPowerOn = fresh
            ? LidOpenPowerOnController.FromRaw(hardware.LidOpenPowerOn) ?? HardwareSettings.LidOpenPowerOn
            : HardwareSettings.LidOpenPowerOn;

        var capabilities = HardwareCapabilitiesReader.ReadCurrent(
            fresh,
            fresh ? hardware.SampledAt : null,
            settings.HunterModeActive);

        // Keep recovery paths accessible even if a later read is rejected.
        bool Rejected(HardwareFeature feature) => capabilities.Get(feature).Read == HardwareCapabilityState.Unsupported;
        var controls = ControlCache.Evaluate(capabilities, DateTime.UtcNow,
            mode.HasValue || (fresh && hardware.ChargeEnd > 0)
                || (Rejected(HardwareFeature.BatteryThresholds)
                    && (HardwareSettings.OneTimeFullChargeRestoreMode.HasValue || HardwareSettings.PreferredBatteryProtection.HasValue)),
            backlight.HasValue || (Rejected(HardwareFeature.KeyboardBacklightFixed)
                && (HardwareSettings.BacklightScheduleEnabled || HardwareSettings.PreferredKeyboardBacklight.HasValue)),
            (fresh && hardware.KeyboardBacklightTimeout.HasValue)
                || (Rejected(HardwareFeature.KeyboardBacklightTimeout) && HardwareSettings.HasStoredKeyboardBacklightTimeout));

        return new DeviceState(
            fresh,
            fresh ? hardware.SampledAt : null,
            backlight,
            mode,
            fresh && !transitional ? hardware.ChargeStart : null,
            fresh && !transitional ? hardware.ChargeEnd : null,
            settings.PerformanceModeActive,
            settings.HunterModeActive,
            fresh ? hardware.CpuTemperature : null,
            fresh ? hardware.BatteryTemperature : null,
            fresh ? hardware.Fan1Rpm : null,
            fresh ? hardware.Fan2Rpm : null,
            // MagicBook Pro 14 does not report the target: it returns zeros even while spinning.
            fresh && hardware.Fan1TargetRpm is > 0 ? hardware.Fan1TargetRpm : null,
            fresh && hardware.Fan2TargetRpm is > 0 ? hardware.Fan2TargetRpm : null,
            fnLock,
            lidOpenPowerOn,
            backlightTimeout,
            capabilities, controls);
    }

    /// <summary>
    /// Resolves the reported battery mode from fresh thresholds when available, keeping
    /// the transient <c>(0,0)</c> pair unknown instead of falling back to the stored mode.
    /// </summary>
    internal static BatteryProtectionMode? ResolveBatteryMode(
        bool fresh, int? chargeStart, int? chargeEnd, BatteryProtectionMode? stored)
    {
        if (!fresh || !chargeStart.HasValue || !chargeEnd.HasValue)
            return stored;
        return BatteryProtectionController.FromThresholds(chargeStart, chargeEnd)
            ?? (BatteryProtectionController.IsTransitional(chargeStart, chargeEnd) ? null : stored);
    }

    /// <summary>The thresholds the mode writes; null for an unknown mode.</summary>
    internal static (int Start, int End)? NominalRange(BatteryProtectionMode? mode) => mode switch
    {
        BatteryProtectionMode.Home => (40, 70),
        BatteryProtectionMode.Office => (70, 90),
        BatteryProtectionMode.Travel => (95, 100),
        BatteryProtectionMode.Disabled => (0, 100),
        _ => null
    };

    /// <summary>
    /// Reads the reported battery percentage when Windows actually knows it.
    /// <see cref="BatteryChargeStatus.Unknown"/> is <c>0xFF</c> (all bits set), so masking
    /// it with bitwise AND rejects every normal flag including <c>Charging</c> and <c>High</c>;
    /// it must be compared for equality, while <c>NoSystemBattery</c> (<c>0x80</c>) is a real flag.
    /// </summary>
    internal static int? BatteryPercent(PowerStatus status)
        => BatteryPercent(status.BatteryChargeStatus, status.BatteryLifePercent);

    internal static int? BatteryPercent(BatteryChargeStatus status, float lifePercent)
        => status != BatteryChargeStatus.Unknown
            && (status & BatteryChargeStatus.NoSystemBattery) == 0
            && lifePercent is >= 0 and <= 1f
            ? (int)Math.Round(lifePercent * 100)
            : null;
}
