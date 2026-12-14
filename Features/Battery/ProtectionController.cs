namespace HonorMagicBookHelper;

internal enum BatteryProtectionMode
{
    Disabled,
    Home,
    Office,
    Travel
}

internal sealed class BatteryProtectionController
{
    private const ulong SetThresholdsCommand = 0x00001003;

    /// <summary>Charge start and end thresholds that the mode writes to the EC.</summary>
    internal static (int Start, int End) Thresholds(BatteryProtectionMode mode) => mode switch
    {
        BatteryProtectionMode.Home => (40, 70),
        BatteryProtectionMode.Office => (70, 90),
        BatteryProtectionMode.Travel => (95, 100),
        BatteryProtectionMode.Disabled => (0, 100),
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };

    /// <summary>Mode for the thresholds read from the EC; null - the pair of thresholds is not ours.</summary>
    internal static BatteryProtectionMode? FromThresholds(int? start, int? end) => (start, end) switch
    {
        (40, 70) => BatteryProtectionMode.Home,
        (70, 90) => BatteryProtectionMode.Office,
        (95, 100) => BatteryProtectionMode.Travel,
        (0, 100) => BatteryProtectionMode.Disabled,
        _ => null
    };

    internal void SetMode(BatteryProtectionMode mode)
    {
        var thresholds = Thresholds(mode);

        using var session = new HonorWmiSession();
        if (mode == BatteryProtectionMode.Disabled)
        {
            SetThresholds(session, 0, 0);
            Thread.Sleep(1000);
        }

        try
        {
            SetThresholds(session, thresholds.Start, thresholds.End);
        }
        catch (Exception exception) when (mode == BatteryProtectionMode.Disabled)
        {
            // The (0,0) written above is the intermediate step of turning the limit off, not a
            // setting of its own. If the real value does not go in, the firmware is left
            // holding a pair that nothing in the application interprets - and the worst of
            // the possibilities is a battery that does not charge at all. One retry, and if
            // that fails as well the log says what the EC may still be holding.
            AppLog.Error("Turning the charge limit off failed between the two writes; the final thresholds are retried", exception);
            try
            {
                SetThresholds(session, thresholds.Start, thresholds.End);
            }
            catch (Exception retryException)
            {
                AppLog.Error($"The charge thresholds may have been left at 0,0 by the first write: {retryException.Message}");
                throw;
            }
        }

        // The cached sensor snapshot still holds the previous thresholds and is preferred
        // while fresh; without this the page that just wrote a mode reads the old one back.
        HardwareSensorController.NoteWrittenBatteryThresholds(thresholds.Start, thresholds.End);
    }

    /// <summary>
    /// Writes the thresholds only. Differs from <see cref="SetMode"/> in that it
    /// works for any pair, not just for the four modes.
    /// </summary>
    internal void SetThresholds(int start, int end)
    {
        using var session = new HonorWmiSession();
        SetThresholds(session, start, end);
        HardwareSensorController.NoteWrittenBatteryThresholds(start, end);
    }

    /// <summary>Value of a command-line argument such as "40,80".</summary>
    internal static bool TryParseThresholds(string? value, out int start, out int end)
    {
        start = end = 0;
        var parts = value?.Split(',');
        if (parts is not { Length: 2 }
            || !int.TryParse(parts[0], out start)
            || !int.TryParse(parts[1], out end))
        {
            return false;
        }

        // (0,0) is the intermediate step of turning the limit off, never a pair a person
        // chooses: written on its own it leaves the battery with no charge window at all.
        // The four modes go through SetMode, which writes the pair this one must not accept.
        if (start == 0 && end == 0)
            return false;

        return start is >= 0 and <= 100 && end is >= 0 and <= 100 && start <= end;
    }

    private static void SetThresholds(HonorWmiSession session, int start, int end)
    {
        var command = SetThresholdsCommand | ((ulong)start << 16) | ((ulong)end << 24);
        session.Call(command);
    }
}
