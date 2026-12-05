namespace HonorPCHelper;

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

    /// <summary>Пороги начала и конца зарядки, которые режим пишет в EC.</summary>
    internal static (int Start, int End) Thresholds(BatteryProtectionMode mode) => mode switch
    {
        BatteryProtectionMode.Home => (40, 70),
        BatteryProtectionMode.Office => (70, 90),
        BatteryProtectionMode.Travel => (95, 100),
        BatteryProtectionMode.Disabled => (0, 100),
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };

    /// <summary>
    /// Режим по порогам, прочитанным из EC; null - пара порогов не наша.
    /// Верхний порог выше предела режима - удержание текущего уровня
    /// (см. BatteryProtectionService), режим при этом тот же.
    /// </summary>
    internal static BatteryProtectionMode? FromThresholds(int? start, int? end) => (start, end) switch
    {
        (40, 70) => BatteryProtectionMode.Home,
        (70, 90) => BatteryProtectionMode.Office,
        (95, 100) => BatteryProtectionMode.Travel,
        (0, 100) => BatteryProtectionMode.Disabled,
        (40, > 70 and <= 100) => BatteryProtectionMode.Home,
        (70, > 90 and <= 100) => BatteryProtectionMode.Office,
        _ => null
    };

    /// <summary>
    /// В EC пороги удержания: верхний поднят до текущего уровня, см.
    /// BatteryProtectionService.
    /// </summary>
    internal static bool IsHold(BatteryProtectionMode? mode, int? start, int? end)
        => mode is { } known
           && start == Thresholds(known).Start
           && end > Thresholds(known).End;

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
    }

    /// <summary>
    /// Записывает только пороги. Отличается от <see cref="SetMode"/> тем, что
    /// годится для любой пары, а не только для четырёх режимов.
    /// </summary>
    internal void SetThresholds(int start, int end)
    {
        using var session = new HonorWmiSession();
        SetThresholds(session, start, end);
    }

    /// <summary>Значение аргумента командной строки вида "40,80".</summary>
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
