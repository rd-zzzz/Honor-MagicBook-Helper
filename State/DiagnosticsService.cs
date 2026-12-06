using System.Management;

namespace HonorMagicBookHelper;

internal static class DiagnosticsService
{
    // NotifyIcon.Text cannot be longer than 127 characters.
    private const int MaxTooltipLength = 127;

    private const int PowerCacheMilliseconds = 2000;

    /// <summary>Power sample together with the measurement time: read and written as a whole.</summary>
    private sealed record PowerSample(double? Watts, long Ticks);

    private static PowerSample? _power;

    // The tooltip is rebuilt on every hover over the icon, so the strings
    // are accumulated in a buffer, and only literals are localized: interpolating
    // both language variants at once would double the allocations.
    [ThreadStatic] private static System.Text.StringBuilder? _buffer;

    internal static string BuildCompactToolTip()
    {
        // Reading and normalization are shared with the control panel window; here
        // only packing into 127 characters remains.
        var state = DeviceState.Read();
        var mode = state.HunterModeActive
            ? "HUNTER"
            : state.PerformanceModeActive
                ? L.T("производительный", "performance", "高性能")
                : L.T("умный", "smart", "智能");
        var backlight = state.Backlight switch
        {
            KeyboardBacklightLevel.Off => L.T("выкл.", "off", "关"),
            KeyboardBacklightLevel.Low => L.T("слабая", "weak", "弱"),
            KeyboardBacklightLevel.High => L.T("сильная", "strong", "强"),
            _ => "?"
        };
        var protection = state.HasHardwareState && state.ChargeStart.HasValue && state.ChargeEnd.HasValue
            ? $"{state.ChargeStart}–{state.ChargeEnd}%"
            : state.BatteryMode switch
            {
                BatteryProtectionMode.Home => "40–70%",
                BatteryProtectionMode.Office => "70–90%",
                BatteryProtectionMode.Travel => "95–100%",
                BatteryProtectionMode.Disabled => L.T("выкл.", "off", "关"),
                _ => "?"
            };
        var text = _buffer ??= new System.Text.StringBuilder(MaxTooltipLength + 32);
        text.Clear();
        // Lines are separated by a single \n: the tooltip is limited to 127 characters,
        // and the \r\n pairs would take another five away from it.
        text.Append(L.T("Режим: ", "Mode: ", "模式：")).Append(mode);
        text.Append('\n').Append(L.T("Подсветка: ", "Backlight: ", "背光：")).Append(backlight);
        text.Append('\n').Append(L.T("Заряд: ", "Charge limit: ", "充电限制：")).Append(protection);

        var power = ReadBatteryPowerWatts();
        if (power.HasValue)
        {
            // This is the battery charge/discharge rate, not the laptop's power consumption.
            text.Append('\n').Append(L.T("Батарея: ", "Battery: ", "电池功率："));
            AppendPower(text, power.Value);
        }

        if (state.HasHardwareState)
        {
            if (state.CpuTemperature.HasValue || state.BatteryTemperature.HasValue)
            {
                text.Append('\n').Append("CPU: ");
                AppendTemperature(text, state.CpuTemperature);
                text.Append(L.T("; батарея: ", "; battery: ", "；电池："));
                AppendTemperature(text, state.BatteryTemperature);
            }
            if (state.Fan1Rpm.HasValue || state.Fan2Rpm.HasValue)
                AppendFans(text, state);
        }

        if (text.Length > MaxTooltipLength)
            text.Length = MaxTooltipLength;
        return text.ToString();
    }

    private static void AppendTemperature(System.Text.StringBuilder text, int? value)
    {
        if (value.HasValue)
            text.Append(value.Value).Append("°C");
        else
            text.Append('?');
    }

    /// <summary>
    /// Fan speeds together with the target speeds the firmware drives them to.
    /// If the string with targets does not fit into the tooltip, only the actual ones
    /// remain: truncating in the middle of a number would show wrong speeds.
    /// </summary>
    private static void AppendFans(System.Text.StringBuilder text, DeviceState state)
    {
        var start = text.Length;
        text.Append('\n').Append(L.T("Вент.: ", "Fans: ", "风扇："));
        var valuesStart = text.Length;
        if (state.Fan1TargetRpm.HasValue || state.Fan2TargetRpm.HasValue)
        {
            AppendFan(text, state.Fan1Rpm, state.Fan1TargetRpm);
            text.Append(" / ");
            AppendFan(text, state.Fan2Rpm, state.Fan2TargetRpm);
            if (text.Length <= MaxTooltipLength)
                return;
            text.Length = valuesStart;
        }

        AppendFan(text, state.Fan1Rpm, null);
        text.Append('/');
        AppendFan(text, state.Fan2Rpm, null);
        text.Append(L.T(" об/мин", " RPM", " 转/分"));
        if (text.Length > MaxTooltipLength)
            text.Length = start;
    }

    private static void AppendFan(System.Text.StringBuilder text, int? value, int? target)
    {
        if (value.HasValue)
            text.Append(value.Value);
        else
            text.Append('?');
        if (target.HasValue)
            text.Append('→').Append(target.Value);
    }

    private static void AppendPower(System.Text.StringBuilder text, double watts)
    {
        if (Math.Abs(watts) < 0.05)
        {
            // The charge limit keeps the battery within a range, and no current flows through it.
            // A bare "0 W" was read as a broken sensor (issue #14). The Russian
            // variant is without "0 W": otherwise in performance mode the fan
            // line stops fitting into 127 characters.
            text.Append(L.T("без тока", "0 W, idle", "0 瓦（未充放电）"));
            return;
        }

        if (watts > 0)
            text.Append('+');
        text.Append(watts.ToString("0.0")).Append(L.T(" Вт", " W", " 瓦"));
    }

    // Charge/discharge power in watts: positive while charging, negative while
    // discharging. Read from the standard root\wmi BatteryStatus class, which is
    // available without administrator rights, and cached briefly so repeated
    // tooltip refreshes during a hover don't re-query WMI each time.
    internal static double? ReadBatteryPowerWatts()
    {
        // The absence of a value is cached too: otherwise on a machine without a battery WMI
        // would be queried on every tooltip repaint.
        var cached = Volatile.Read(ref _power);
        if (cached is not null && Environment.TickCount64 - cached.Ticks < PowerCacheMilliseconds)
            return cached.Watts;

        double? result = null;
        try
        {
            var scope = new ManagementScope(@"\\.\root\wmi");
            scope.Connect();
            using var searcher = new ManagementObjectSearcher(
                scope, new ObjectQuery("SELECT ChargeRate, DischargeRate FROM BatteryStatus"));
            using var items = searcher.Get();
            foreach (ManagementBaseObject item in items)
            {
                using (item)
                {
                    var charge = Convert.ToInt64(item["ChargeRate"] ?? 0L);
                    var discharge = Convert.ToInt64(item["DischargeRate"] ?? 0L);
                    result = (charge - discharge) / 1000.0;
                }
                break;
            }
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not read battery power", exception);
        }

        Volatile.Write(ref _power, new PowerSample(result, Environment.TickCount64));
        return result;
    }
}
