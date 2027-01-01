namespace HonorMagicBookHelper;

internal readonly record struct HardwareSensorSnapshot(
    DateTime SampledAt,
    int? Fan1Rpm,
    int? Fan2Rpm,
    int? CpuTemperature,
    int? BatteryTemperature,
    int? KeyboardBacklightMode,
    int? ChargeStart,
    int? ChargeEnd,
    int? Fan1TargetRpm,
    int? Fan2TargetRpm,
    int? PerformanceMode,
    int? FnLockMode = null,
    int? LidOpenPowerOn = null,
    // Retained for backwards-compatible parsing of older 15-field snapshots; ReadAndStore no longer polls charger wattage.
    int? ChargerWatts = null,
    int? KeyboardBacklightTimeout = null)
{
    internal static bool IsFreshAt(DateTime sampledAt, DateTime utcNow)
    {
        var age = utcNow - sampledAt;
        return age >= TimeSpan.Zero && age < TimeSpan.FromSeconds(30);
    }

    internal bool IsFresh => IsFreshAt(SampledAt, DateTime.UtcNow);

    internal string Serialize(string requestId)
        => string.Join('|', requestId, SampledAt.Ticks, Fan1Rpm, Fan2Rpm, CpuTemperature,
            BatteryTemperature, KeyboardBacklightMode, ChargeStart, ChargeEnd,
            Fan1TargetRpm, Fan2TargetRpm, PerformanceMode, FnLockMode, LidOpenPowerOn, ChargerWatts,
            KeyboardBacklightTimeout);

    internal static bool TryParse(string? value, out HardwareSensorSnapshot snapshot)
    {
        snapshot = default;
        var parts = value?.Split('|');
        // Previous versions write 9, 12, 13, 14 or 15 fields: the background task may still point at an old file.
        if (parts is not { Length: 9 or 12 or 13 or 14 or 15 or 16 }
            || !long.TryParse(parts[1], out var ticks)
            // long.TryParse accepts values a DateTime cannot hold: without this range
            // check the constructor below throws out of a method whose contract is to
            // return false, and the exception reaches the tooltip path, which has no
            // handler for it.
            || ticks < DateTime.MinValue.Ticks
            || ticks > DateTime.MaxValue.Ticks)
            return false;

        var extended = parts.Length >= 12;
        snapshot = new HardwareSensorSnapshot(
            new DateTime(ticks, DateTimeKind.Utc),
            ParseNullable(parts[2]), ParseNullable(parts[3]), ParseNullable(parts[4]),
            ParseNullable(parts[5]), ParseNullable(parts[6]), ParseNullable(parts[7]),
            ParseNullable(parts[8]),
            extended ? ParseNullable(parts[9]) : null,
            extended ? ParseNullable(parts[10]) : null,
            extended ? ParseNullable(parts[11]) : null,
            parts.Length >= 13 ? ParseNullable(parts[12]) : null,
            parts.Length >= 14 ? ParseNullable(parts[13]) : null,
            parts.Length >= 15 ? ParseNullable(parts[14]) : null,
            parts.Length >= 16 ? ParseNullable(parts[15]) : null);
        return true;
    }

    private static int? ParseNullable(string value)
        => int.TryParse(value, out var result) ? result : null;
}

internal static class HardwareSensorController
{
    private const ulong FanSpeedGetCommand = 0x00000802;
    private const ulong TemperatureGetCommand = 0x00000202;
    // GCVA (02 09): bytes 2-3 carry the negotiated charger contract (0x00/0x01 = mV,
    // 0x10/0x11 = mA). HardwareSdk.dll also defines 0x00001902 for port 1 voltage, and
    // GameManager / PowerPolicyPlugin check 0x3C06 first for 200 W gaming adapters.
    private const ulong ChargerContractGetCommand = 0x00000902;
    private const ulong ChargerContractPort1VoltageAltCommand = 0x00001902;
    private const ulong Charger200WFlagGetCommand = 0x00003C06;
    private const ulong KeyboardBacklightModeGetCommand = 0x00001306;
    private const ulong KeyboardBacklightTimeoutGetCommand = 0x00001206;
    private const ulong BatteryThresholdsGetCommand = 0x00001103;
    private const ulong PerformanceModeGetCommand = 0x00000E04;

    // The EC updates the fan speed once a second, and reading in the middle of an update yields
    // a torn value: on FMB-P we saw 12269, 26785, 53645 against ~2000
    // actual (issue #8). Such a value is shown as "?". The threshold has margin above full
    // PWM, so plausible-looking glitches like 5560 pass through.
    private const int FanPlausibleMaxRpm = 8000;

    // Values 04 0E: 0 - smart, 1 - performance, 3 - HUNTER.
    // HUNTER was captured from a MagicBook Pro 16 HUNTER 2024 (issue #7).
    private const int SmartMode = 0;
    private const int PerformanceMode = 1;
    private const int HunterMode = 3;

    /// <summary>
    /// Reads the sensors and writes the snapshot.
    ///
    /// <paramref name="keep"/> is for the caller that has just written a setting itself: the
    /// backlight level, the thresholds and the performance mode then come from that snapshot
    /// instead of the hardware, because the EC may still report the values from before the
    /// write. The stored fallbacks are left alone for the same reason.
    /// </summary>
    internal static void ReadAndStore(
        string requestId,
        HardwareSensorSnapshot? keep = null,
        Func<HardwareSensorSnapshot, HardwareSensorSnapshot>? patch = null,
        bool updateFallbacks = true)
    {
        // RS-F3: capture cross-process event revision before sampling EC so a hotkey event
        // that fires while this read is in flight is not overwritten by stale samples.
        var startRevision = HardwareSettings.CurrentStateRevision;
        using var session = new HonorWmiSession();
        var sampledAt = DateTime.UtcNow;
        var backlightMode = ReadValue(session, KeyboardBacklightModeGetCommand, 1, "keyboard backlight mode", out var backlightOutcome);
        var backlightTimeout = ReadKeyboardBacklightTimeout(session, out var timeoutOutcome);
        var (chargeStart, chargeEnd, batteryOutcome) = ReadBatteryThresholds(session);
        var (fan1, fan1Target) = ReadFan(session, 0);
        var (fan2, fan2Target) = ReadFan(session, 1);
        var performanceMode = ReadPerformanceMode(session, out var performanceOutcome);
        var fnLockMode = ReadFnLockMode(session, out var fnLockOutcome);
        if (fnLockOutcome is HardwareProbeOutcome.Supported or HardwareProbeOutcome.Unsupported)
            HardwareSettings.FnLockSupported = fnLockMode.HasValue;
        var lidOpenPowerOn = ReadLidOpenPowerOn(session, out var lidOpenOutcome);
        if (lidOpenOutcome is HardwareProbeOutcome.Supported or HardwareProbeOutcome.Unsupported)
            HardwareSettings.LidOpenPowerOnSupported = lidOpenPowerOn.HasValue;

        var snapshot = new HardwareSensorSnapshot(
            sampledAt, fan1, fan2,
            ReadCpuTemperature(session), ReadTemperature(session, 0x0E),
            backlightMode, chargeStart, chargeEnd,
            fan1Target, fan2Target, performanceMode, fnLockMode, lidOpenPowerOn,
            KeyboardBacklightTimeout: backlightTimeout);

        if (keep is { } cached)
            snapshot = KeepWrittenSettings(snapshot, cached);

        if (patch is not null)
            snapshot = patch(snapshot);

        _ = HardwareCapabilitiesReader.GetCurrentIdentity();
        using var lease = HardwareSettings.LockSnapshot();
        var revisionChanged = HardwareSettings.CurrentStateRevision != startRevision;
        if (revisionChanged)
        {
            snapshot = ReconcileSnapshotWithRegistry(
                snapshot,
                HardwareSettings.HunterModeActive,
                HardwareSettings.PerformanceModeActive,
                HardwareSettings.KeyboardBacklight);
        }

        HardwareSettings.SensorSnapshot = snapshot.Serialize(requestId);
        HardwareCapabilitiesReader.StoreProbeSnapshot(
            sampledAt,
            batteryOutcome,
            backlightOutcome,
            timeoutOutcome,
            performanceOutcome,
            fnLockOutcome,
            lidOpenOutcome,
            performanceMode == HunterMode);
        if (!updateFallbacks || keep is not null)
            return;

        // The mode could have changed outside the application: from PC Manager or before it started.
        // The application does not switch to HUNTER, so performance mode
        // is considered off in that mode - otherwise going to sleep would clear HUNTER.
        if (!revisionChanged && performanceMode is SmartMode or PerformanceMode or HunterMode)
        {
            HardwareSettings.HunterModeActive = performanceMode == HunterMode;
            HardwareSettings.PerformanceModeActive = performanceMode == PerformanceMode;
        }

        if (!revisionChanged)
        {
            HardwareSettings.KeyboardBacklight = backlightMode switch
            {
                0x02 => KeyboardBacklightLevel.Off,
                0x03 => KeyboardBacklightLevel.Low,
                0x04 => KeyboardBacklightLevel.High,
                _ => HardwareSettings.KeyboardBacklight
            };
        }
        HardwareSettings.BatteryProtection =
            BatteryProtectionController.FromThresholds(chargeStart, chargeEnd)
            ?? HardwareSettings.BatteryProtection;
        if (FnLockController.FromRaw(fnLockMode) is { } fnLock)
            HardwareSettings.FnLock = fnLock;
        if (LidOpenPowerOnController.FromRaw(lidOpenPowerOn) is { } lidOpen)
            HardwareSettings.LidOpenPowerOn = lidOpen;
    }

    internal static HardwareSensorSnapshot WithPerformanceSetting(HardwareSensorSnapshot snapshot, bool enabled)
        => snapshot.PerformanceMode == HunterMode ? snapshot
            : snapshot with { PerformanceMode = enabled ? PerformanceMode : SmartMode };

    internal static HardwareSensorSnapshot ReconcileSnapshotWithRegistry(
        HardwareSensorSnapshot snapshot,
        bool hunterActive,
        bool performanceActive,
        KeyboardBacklightLevel? backlight)
    {
        var rawMode = hunterActive
            ? HunterMode
            : performanceActive ? PerformanceMode : SmartMode;
        int? rawBacklight = backlight switch
        {
            KeyboardBacklightLevel.Off => 0x02,
            KeyboardBacklightLevel.Low => 0x03,
            KeyboardBacklightLevel.High => 0x04,
            _ => snapshot.KeyboardBacklightMode
        };
        return snapshot with
        {
            PerformanceMode = rawMode,
            KeyboardBacklightMode = rawBacklight
        };
    }

    /// <summary>
    /// Applies the values from a snapshot taken around a write over the freshly read
    /// snapshot. A cached field that is absent (legacy snapshot or a transient read
    /// failure) must not erase a fresh reading; keep it only when the cached value exists.
    /// </summary>
    internal static HardwareSensorSnapshot KeepWrittenSettings(
        HardwareSensorSnapshot snapshot, HardwareSensorSnapshot cached)
        => snapshot with
        {
            KeyboardBacklightMode = cached.KeyboardBacklightMode ?? snapshot.KeyboardBacklightMode,
            KeyboardBacklightTimeout = cached.KeyboardBacklightTimeout ?? snapshot.KeyboardBacklightTimeout,
            ChargeStart = cached is { ChargeStart: not null, ChargeEnd: not null } ? cached.ChargeStart : snapshot.ChargeStart,
            ChargeEnd = cached is { ChargeStart: not null, ChargeEnd: not null } ? cached.ChargeEnd : snapshot.ChargeEnd,
            PerformanceMode = cached.PerformanceMode ?? snapshot.PerformanceMode,
            FnLockMode = cached.FnLockMode ?? snapshot.FnLockMode,
            LidOpenPowerOn = cached.LidOpenPowerOn ?? snapshot.LidOpenPowerOn
        };

    /// <summary>
    /// Rewrites the charge thresholds of the cached snapshot after a write that the task
    /// reported as applied.
    ///
    /// The snapshot is fresh for thirty seconds after a read, and <see cref="DeviceState"/>
    /// prefers it over the registry. Without this, a page that had just written a mode read
    /// the old thresholds straight back and moved its selection to the previous one, while
    /// the hardware was already on the new mode. The sample time is kept: the temperature
    /// and fan fields in the same snapshot are still as old as they were.
    /// </summary>
    internal static void NoteWrittenBatteryThresholds(int start, int end)
        => RewriteSnapshot(snapshot => snapshot with { ChargeStart = start, ChargeEnd = end });

    /// <summary>Rewrites the backlight level of the cached snapshot; see the thresholds overload.</summary>
    internal static void NoteWrittenBacklight(KeyboardBacklightLevel level)
    {
        var mode = level switch
        {
            KeyboardBacklightLevel.Off => 0x02,
            KeyboardBacklightLevel.Low => 0x03,
            KeyboardBacklightLevel.High => 0x04,
            _ => (int?)null
        };
        if (mode is { } value)
            RewriteSnapshot(snapshot => snapshot with { KeyboardBacklightMode = value });
    }

    /// <summary>Rewrites the backlight timeout of the cached snapshot; see the thresholds overload.</summary>
    internal static void NoteWrittenBacklightTimeout(ushort seconds)
        => RewriteSnapshot(snapshot => snapshot with
        {
            KeyboardBacklightTimeout = KeyboardBacklightController.ClampTimeout(seconds)
        });

    /// <summary>Rewrites the Fn Lock mode of the cached snapshot; see the thresholds overload.</summary>
    internal static void NoteWrittenFnLock(FnLockMode mode)
        => RewriteSnapshot(snapshot => snapshot with { FnLockMode = FnLockController.ToRaw(mode) });

    /// <summary>Rewrites the lid-open power-on flag of the cached snapshot; see the thresholds overload.</summary>
    internal static void NoteWrittenLidOpenPowerOn(bool enabled)
        => RewriteSnapshot(snapshot => snapshot with { LidOpenPowerOn = LidOpenPowerOnController.ToRaw(enabled) });

    private static void RewriteSnapshot(Func<HardwareSensorSnapshot, HardwareSensorSnapshot> change)
    {
        HardwareSettings.RewriteSensorSnapshot(raw =>
        {
            var parts = raw?.Split('|');
            // The first field is the request ID of the read that wrote this snapshot; the task
            // that produced it is matched by that ID, so it has to survive the rewrite.
            if (parts is not { Length: >= 2 } || string.IsNullOrEmpty(parts[0]))
                return null;

            if (!HardwareSensorSnapshot.TryParse(raw, out var snapshot) || !snapshot.IsFresh)
                return null;

            return change(snapshot).Serialize(parts[0]);
        });
    }

    internal static int? NormalizeFanRpm(int? rpm)
        => rpm is >= 0 and <= FanPlausibleMaxRpm ? rpm : null;

    /// <summary>
    /// Parses a <c>02 08</c> response: bytes 1-2 are the actual speed, 3-4 the target the
    /// firmware is driving toward. The target comes from the same torn EC update as the
    /// actual reading and takes the same plausibility filter.
    /// </summary>
    internal static (int? Actual, int? Target) ParseFanResponse(ReadOnlySpan<byte> output)
    {
        int? actual = output.Length >= 3 ? output[1] | (output[2] << 8) : null;
        int? target = output.Length >= 5 ? output[3] | (output[4] << 8) : null;
        return (NormalizeFanRpm(actual), NormalizeFanRpm(target));
    }

    private static (int? Actual, int? Target) ReadFan(HonorWmiSession session, byte index)
    {
        try
        {
            var output = session.Call(FanSpeedGetCommand | ((ulong)index << 16), logFailure: false);
            return ParseFanResponse(output);
        }
        catch (HonorWmiCommandException)
        {
            // A model without this fan sensor: BIOS rejection would otherwise spam on every poll.
            return (null, null);
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not read fan {index + 1} speed", exception);
            return (null, null);
        }
    }

    private static int? ReadPerformanceMode(HonorWmiSession session, out HardwareProbeOutcome outcome)
    {
        try
        {
            var output = session.Call(PerformanceModeGetCommand, logFailure: false);
            if (output.Length > 1)
            {
                outcome = HardwareProbeOutcome.Supported;
                return output[1];
            }
            outcome = HardwareProbeOutcome.Unavailable;
            return null;
        }
        catch (HonorWmiCommandException)
        {
            // A model without this command: the failure would repeat on every sensor poll.
            outcome = HardwareProbeOutcome.Unsupported;
            return null;
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not read performance mode", exception);
            outcome = HardwareProbeOutcome.Unavailable;
            return null;
        }
    }

    private static int? ReadFnLockMode(HonorWmiSession session, out HardwareProbeOutcome outcome)
    {
        try
        {
            var output = session.Call(FnLockController.GetCommand, logFailure: false);
            var parsed = output.Length > 1 ? FnLockController.FromRaw(output[1]) : null;
            outcome = parsed.HasValue ? HardwareProbeOutcome.Supported : HardwareProbeOutcome.Unavailable;
            return parsed is { } mode ? FnLockController.ToRaw(mode) : null;
        }
        catch (HonorWmiCommandException)
        {
            outcome = HardwareProbeOutcome.Unsupported;
            return null;
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not read Fn Lock state", exception);
            outcome = HardwareProbeOutcome.Unavailable;
            return null;
        }
    }

    private static int? ReadLidOpenPowerOn(HonorWmiSession session, out HardwareProbeOutcome outcome)
    {
        try
        {
            var output = session.Call(LidOpenPowerOnController.GetCommand, logFailure: false);
            var parsed = output.Length > 1 ? LidOpenPowerOnController.FromRaw(output[1]) : null;
            outcome = parsed.HasValue ? HardwareProbeOutcome.Supported : HardwareProbeOutcome.Unavailable;
            return parsed is { } enabled ? LidOpenPowerOnController.ToRaw(enabled) : null;
        }
        catch (HonorWmiCommandException)
        {
            outcome = HardwareProbeOutcome.Unsupported;
            return null;
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not read lid-open power-on state", exception);
            outcome = HardwareProbeOutcome.Unavailable;
            return null;
        }
    }

    // A running CPU never reports 0 °C genuinely, so treat 0 as unknown.
    internal static int? NormalizeCpuTemperature(int? value) => value is > 0 ? value : null;

    internal static int? ComputeChargerWatts(long microwatts)
    {
        var watts = (int)Math.Round(microwatts / 1_000_000.0);
        return watts is > 0 and <= 400 ? watts : null;
    }

    internal static int? ParseCharger200WFlag(ReadOnlySpan<byte> output)
        => output.Length >= 2 && output[0] == 0x00 && output[1] != 0x00 ? 200 : null;

    internal static int? ParseSignedTemperature(ReadOnlySpan<byte> output)
        => output.Length >= 3 ? (output[1] == 1 ? -output[2] : output[2]) : null;

    private static int? ReadCpuTemperature(HonorWmiSession session)
        => NormalizeCpuTemperature(ReadTemperature(session, 0x00));

    /// <summary>
    /// Reads the negotiated USB-PD charger contract once on demand (boot on AC or plug-in),
    /// never on routine sensor polls.
    /// </summary>
    internal static int? ReadChargerWatts()
    {
        using var session = new HonorWmiSession();
        return ReadChargerWatts(session);
    }

    private static int? ReadChargerWatts(HonorWmiSession session)
    {
        try
        {
            var flag = session.Call(Charger200WFlagGetCommand, logFailure: false);
            if (ParseCharger200WFlag(flag) is { } fixedWatts)
                return fixedWatts;
        }
        catch (HonorWmiCommandException)
        {
            // Unsupported on models without the 200 W flag: fall back to USB-PD contract reads.
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not read 200 W charger flag", exception);
        }

        var best = 0L;
        foreach (byte port in new byte[] { 0x00, 0x01 })
        {
            try
            {
                var millivolts = TryReadWord(session, ChargerContractGetCommand | ((ulong)port << 16));
                if (millivolts == 0 && port == 0x01)
                    millivolts = TryReadWord(session, ChargerContractPort1VoltageAltCommand);
                var milliamps = TryReadWord(session, ChargerContractGetCommand | ((ulong)(port | 0x10) << 16));
                if (millivolts > 0 && milliamps > 0)
                    best = Math.Max(best, (long)millivolts * milliamps);
            }
            catch (Exception exception)
            {
                AppLog.Error($"Could not read charger contract for port {port}", exception);
            }
        }

        return ComputeChargerWatts(best);
    }

    // Matches HardwareSdk.dll!HotInterface::GetVoltageUSB*/GetCurrentUSB*: bytes 2-3 hold
    // the uint16 magnitude and byte 1 == 1 marks a negative reading.
    internal static int ParseSignedWord(ReadOnlySpan<byte> output)
    {
        if (output.Length < 4 || output[0] != 0x00)
            return 0;

        var magnitude = output[2] | (output[3] << 8);
        return output[1] == 1 ? -magnitude : magnitude;
    }

    private static int ReadWord(HonorWmiSession session, ulong command)
        => ParseSignedWord(session.Call(command, logFailure: false));

    private static int TryReadWord(HonorWmiSession session, ulong command)
    {
        try
        {
            return ReadWord(session, command);
        }
        catch (HonorWmiCommandException)
        {
            return 0;
        }
    }

    private static int? ReadTemperature(HonorWmiSession session, byte zone)
    {
        try
        {
            var output = session.Call(TemperatureGetCommand | ((ulong)zone << 16), logFailure: false);
            return ParseSignedTemperature(output);
        }
        catch (HonorWmiCommandException)
        {
            return null;
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not read temperature zone 0x{zone:X2}", exception);
            return null;
        }
    }

    internal static (int? Start, int? End) ReadBatteryThresholds()
    {
        using var session = new HonorWmiSession();
        var (start, end, _) = ReadBatteryThresholds(session);
        return (start, end);
    }

    internal static FnLockMode? ReadFnLockMode()
    {
        using var session = new HonorWmiSession();
        return FnLockController.FromRaw(ReadFnLockMode(session, out _));
    }

    internal static HardwareProbeOutcome ProbePerformanceModeOutcome()
    {
        using var session = new HonorWmiSession();
        ReadPerformanceMode(session, out var outcome);
        return outcome;
    }

    internal static (int? Mode, int? Timeout) ReadKeyboardBacklightState()
    {
        using var session = new HonorWmiSession();
        var mode = ReadValue(session, KeyboardBacklightModeGetCommand, 1, "keyboard backlight mode", out _);
        var timeout = ReadKeyboardBacklightTimeout(session, out _);
        return (mode, timeout);
    }

    // Both charge thresholds come back in a single response, so read them together.
    // HonorWmiSession also uses 255 for an empty reply. That cannot establish lack of support.
    private static (int? Start, int? End, HardwareProbeOutcome Outcome) ReadBatteryThresholds(HonorWmiSession session)
    {
        try
        {
            var output = session.Call(BatteryThresholdsGetCommand, logFailure: false);
            var start = output.Length > 1 ? (int?)output[1] : null;
            var end = output.Length > 2 ? (int?)output[2] : null;
            var outcome = start.HasValue && end.HasValue
                ? HardwareProbeOutcome.Supported
                : HardwareProbeOutcome.Unavailable;
            return outcome == HardwareProbeOutcome.Supported ? (start, end, outcome) : (null, null, outcome);
        }
        catch (HonorWmiCommandException error) when (error.ErrorCode != 255)
        {
            return (null, null, HardwareProbeOutcome.Unsupported);
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not read battery charge thresholds", exception);
            return (null, null, HardwareProbeOutcome.Unavailable);
        }
    }

    // Confirmed in PowerPolicyPlugin.dll!ReportKeyboardBacklightTime (0x03DF15..0x03DF33):
    // out[0] == 0 indicates success; out[1..2] hold the auto-off timeout in seconds (uint16 LE).
    internal static ushort? ParseKeyboardBacklightTimeout(ReadOnlySpan<byte> output)
    {
        if (output.Length < 3 || output[0] != 0x00)
            return null;

        // Return the full decoded uint16: another tool can set a timeout above the 300 s
        // value the UI offers, and ClampTimeout owns limiting on write, not reading.
        return (ushort)(output[1] | (output[2] << 8));
    }

    private static int? ReadKeyboardBacklightTimeout(HonorWmiSession session, out HardwareProbeOutcome outcome)
    {
        try
        {
            var output = session.Call(KeyboardBacklightTimeoutGetCommand, logFailure: false);
            var parsed = ParseKeyboardBacklightTimeout(output);
            outcome = parsed.HasValue ? HardwareProbeOutcome.Supported : HardwareProbeOutcome.Unavailable;
            return parsed;
        }
        catch (HonorWmiCommandException error) when (error.ErrorCode != 255)
        {
            outcome = HardwareProbeOutcome.Unsupported;
            return null;
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not read keyboard backlight timeout", exception);
            outcome = HardwareProbeOutcome.Unavailable;
            return null;
        }
    }

    private static int? ReadValue(
        HonorWmiSession session,
        ulong command,
        int offset,
        string name,
        out HardwareProbeOutcome outcome)
    {
        try
        {
            var output = session.Call(command, logFailure: false);
            if (output.Length > offset)
            {
                outcome = HardwareProbeOutcome.Supported;
                return output[offset];
            }
            outcome = HardwareProbeOutcome.Unavailable;
            return null;
        }
        catch (HonorWmiCommandException error) when (error.ErrorCode != 255)
        {
            outcome = HardwareProbeOutcome.Unsupported;
            return null;
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not read {name}", exception);
            outcome = HardwareProbeOutcome.Unavailable;
            return null;
        }
    }
}
