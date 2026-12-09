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

        SetThresholds(session, thresholds.Start, thresholds.End);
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

        return start is >= 0 and <= 100 && end is >= 0 and <= 100 && start <= end;
    }

    private static void SetThresholds(HonorWmiSession session, int start, int end)
    {
        var command = SetThresholdsCommand | ((ulong)start << 16) | ((ulong)end << 24);
        session.Call(command);
    }
}
