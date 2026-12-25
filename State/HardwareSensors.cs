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
    int? ChargerWatts = null)
{
    internal bool IsFresh
    {
        get
        {
            var age = DateTime.UtcNow - SampledAt;
            return age >= TimeSpan.Zero && age < TimeSpan.FromSeconds(30);
        }
    }

    internal string Serialize(string requestId)
        => string.Join('|', requestId, SampledAt.Ticks, Fan1Rpm, Fan2Rpm, CpuTemperature,
            BatteryTemperature, KeyboardBacklightMode, ChargeStart, ChargeEnd,
            Fan1TargetRpm, Fan2TargetRpm, PerformanceMode, FnLockMode, LidOpenPowerOn, ChargerWatts);

    internal static bool TryParse(string? value, out HardwareSensorSnapshot snapshot)
    {
        snapshot = default;
        var parts = value?.Split('|');
        // Previous versions write 9, 12, 13 or 14 fields: the background task may still point at an old file.
        if (parts is not { Length: 9 or 12 or 13 or 14 or 15 }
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
            parts.Length >= 15 ? ParseNullable(parts[14]) : null);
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
    // 0x10/0x11 = mA). Zero on battery; e.g. 20000 mV x 5000 mA on a 100 W charger on ZQC-P.
    private const ulong ChargerContractGetCommand = 0x00000902;
    private const ulong KeyboardBacklightModeGetCommand = 0x00001306;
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
        using var session = new HonorWmiSession();
        var backlightMode = ReadValue(session, KeyboardBacklightModeGetCommand, 1, "keyboard backlight mode");
        var (chargeStart, chargeEnd) = ReadBatteryThresholds(session);
        var (fan1, fan1Target) = ReadFan(session, 0);
        var (fan2, fan2Target) = ReadFan(session, 1);
        var performanceMode = ReadPerformanceMode(session);
        var fnLockMode = ReadFnLockMode(session, out var fnLockKnown);
        if (fnLockKnown)
            HardwareSettings.FnLockSupported = fnLockMode.HasValue;
        var lidOpenPowerOn = ReadLidOpenPowerOn(session, out var lidOpenKnown);
        if (lidOpenKnown)
            HardwareSettings.LidOpenPowerOnSupported = lidOpenPowerOn.HasValue;

        var snapshot = new HardwareSensorSnapshot(
            DateTime.UtcNow, fan1, fan2,
            ReadCpuTemperature(session), ReadTemperature(session, 0x0E),
            backlightMode, chargeStart, chargeEnd,
            fan1Target, fan2Target, performanceMode, fnLockMode, lidOpenPowerOn);

        if (keep is { } cached)
        {
            snapshot = snapshot with
            {
                KeyboardBacklightMode = cached.KeyboardBacklightMode,
                ChargeStart = cached.ChargeStart,
                ChargeEnd = cached.ChargeEnd,
                PerformanceMode = cached.PerformanceMode,
                FnLockMode = cached.FnLockMode,
                LidOpenPowerOn = cached.LidOpenPowerOn
            };
        }

        if (patch is not null)
            snapshot = patch(snapshot);

        HardwareSettings.SensorSnapshot = snapshot.Serialize(requestId);
        if (!updateFallbacks || keep is not null)
            return;

        // The mode could have changed outside the application: from PC Manager or before it started.
        // The application does not switch to HUNTER, so performance mode
        // is considered off in that mode - otherwise going to sleep would clear HUNTER.
        if (performanceMode is SmartMode or PerformanceMode or HunterMode)
        {
            HardwareSettings.HunterModeActive = performanceMode == HunterMode;
            HardwareSettings.PerformanceModeActive = performanceMode == PerformanceMode;
        }

        HardwareSettings.KeyboardBacklight = backlightMode switch
        {
            0x02 => KeyboardBacklightLevel.Off,
            0x03 => KeyboardBacklightLevel.Low,
            0x04 => KeyboardBacklightLevel.High,
            _ => HardwareSettings.KeyboardBacklight
        };
        HardwareSettings.BatteryProtection =
            BatteryProtectionController.FromThresholds(chargeStart, chargeEnd)
            ?? HardwareSettings.BatteryProtection;
        if (FnLockController.FromRaw(fnLockMode) is { } fnLock)
            HardwareSettings.FnLock = fnLock;
        if (LidOpenPowerOnController.FromRaw(lidOpenPowerOn) is { } lidOpen)
            HardwareSettings.LidOpenPowerOn = lidOpen;
    }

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

    // Response 02 08: bytes 1-2 are the actual speed, 3-4 the target the firmware is driving toward.
    private static (int? Actual, int? Target) ReadFan(HonorWmiSession session, byte index)
    {
        try
        {
            var output = session.Call(FanSpeedGetCommand | ((ulong)index << 16), logFailure: false);
            int? actual = output.Length >= 3 ? output[1] | (output[2] << 8) : null;
            return (NormalizeFanRpm(actual),
                output.Length >= 5 ? output[3] | (output[4] << 8) : null);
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

    private static int? ReadPerformanceMode(HonorWmiSession session)
    {
        try
        {
            var output = session.Call(PerformanceModeGetCommand, logFailure: false);
            return output.Length > 1 ? output[1] : null;
        }
        catch (HonorWmiCommandException)
        {
            // A model without this command: the failure would repeat on every sensor poll.
            return null;
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not read performance mode", exception);
            return null;
        }
    }

    private static int? ReadFnLockMode(HonorWmiSession session, out bool known)
    {
        try
        {
            var output = session.Call(FnLockController.GetCommand, logFailure: false);
            var parsed = output.Length > 1 ? FnLockController.FromRaw(output[1]) : null;
            known = parsed.HasValue;
            return parsed is { } mode ? FnLockController.ToRaw(mode) : null;
        }
        catch (HonorWmiCommandException)
        {
            known = true;
            return null;
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not read Fn Lock state", exception);
            known = false;
            return null;
        }
    }

    private static int? ReadLidOpenPowerOn(HonorWmiSession session, out bool known)
    {
        try
        {
            var output = session.Call(LidOpenPowerOnController.GetCommand, logFailure: false);
            var parsed = output.Length > 1 ? LidOpenPowerOnController.FromRaw(output[1]) : null;
            known = parsed.HasValue;
            return parsed is { } enabled ? LidOpenPowerOnController.ToRaw(enabled) : null;
        }
        catch (HonorWmiCommandException)
        {
            known = true;
            return null;
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not read lid-open power-on state", exception);
            known = false;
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
        var best = 0L;
        foreach (byte port in new byte[] { 0x00, 0x01 })
        {
            try
            {
                var millivolts = ReadWord(session, ChargerContractGetCommand | ((ulong)port << 16));
                var milliamps = ReadWord(session, ChargerContractGetCommand | ((ulong)(port | 0x10) << 16));
                best = Math.Max(best, (long)millivolts * milliamps);
            }
            catch (HonorWmiCommandException)
            {
                // Unsupported port/command on this model: probe silently.
            }
            catch (Exception exception)
            {
                AppLog.Error($"Could not read charger contract for port {port}", exception);
            }
        }

        return ComputeChargerWatts(best);
    }

    private static int ReadWord(HonorWmiSession session, ulong command)
    {
        var output = session.Call(command, logFailure: false);
        return output.Length >= 4 ? output[2] | (output[3] << 8) : 0;
    }

    private static int? ReadTemperature(HonorWmiSession session, byte zone)
    {
        try
        {
            var output = session.Call(TemperatureGetCommand | ((ulong)zone << 16), logFailure: false);
            return output.Length >= 3 ? output[2] : null;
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
        return ReadBatteryThresholds(session);
    }

    internal static FnLockMode? ReadFnLockMode()
    {
        using var session = new HonorWmiSession();
        return FnLockController.FromRaw(ReadFnLockMode(session, out _));
    }

    // Both charge thresholds come back in a single response, so read them together.
    private static (int? Start, int? End) ReadBatteryThresholds(HonorWmiSession session)
    {
        try
        {
            var output = session.Call(BatteryThresholdsGetCommand, logFailure: false);
            var start = output.Length > 1 ? (int?)output[1] : null;
            var end = output.Length > 2 ? (int?)output[2] : null;
            return (start, end);
        }
        catch (HonorWmiCommandException)
        {
            return (null, null);
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not read battery charge thresholds", exception);
            return (null, null);
        }
    }

    private static int? ReadValue(HonorWmiSession session, ulong command, int offset, string name)
    {
        try
        {
            var output = session.Call(command, logFailure: false);
            return output.Length > offset ? output[offset] : null;
        }
        catch (HonorWmiCommandException)
        {
            return null;
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not read {name}", exception);
            return null;
        }
    }
}
