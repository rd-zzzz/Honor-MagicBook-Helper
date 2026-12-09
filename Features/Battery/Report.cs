using System.Globalization;
using System.Management;
using System.Net;
using System.Text;
using Microsoft.Win32;

namespace HonorMagicBookHelper;

/// <summary>
/// The battery health report: one self-contained HTML file next to the log, written from
/// the same firmware classes the condition card reads. <c>powercfg /batteryreport</c> would
/// produce a longer document but needs administrator rights, and a report that costs a UAC
/// prompt is a report nobody asks for twice.
///
/// The file is overwritten on every export: it is a snapshot of the moment, not a history,
/// and keeping dozens of copies of the same numbers in the application folder helps nobody.
/// </summary>
internal static class BatteryReport
{
    private const string FileName = "BatteryReport.html";

    /// <summary>Reads the battery, writes the report and returns its path.</summary>
    internal static string Write()
    {
        var capacity = BatteryCapacityReader.Read();
        var status = ReadStatus();
        var cycles = ReadCycleCount();
        var state = DeviceState.Read();

        var path = Path.Combine(Path.GetDirectoryName(AppLog.FilePath)!, FileName);
        File.WriteAllText(path, Build(capacity, status, cycles, state), new UTF8Encoding(false));
        return path;
    }

    private static string Build(
        BatteryCapacity? capacity,
        BatteryStatusData status,
        int? cycles,
        DeviceState state)
    {
        var percent = SystemInformation.PowerStatus.BatteryLifePercent >= 0
            ? (int)Math.Round(SystemInformation.PowerStatus.BatteryLifePercent * 100)
            : (int?)null;
        var health = capacity?.HealthPercent;

        var rows = new List<(string Label, string Value)>();
        void Row(string label, string value) => rows.Add((label, value));

        if (capacity is { } known)
        {
            Row(
                L.T("Полная ёмкость", "Full charge capacity", "满充容量"),
                WattHours(known.FullChargeMilliwattHours));
            Row(
                L.T("Проектная ёмкость", "Design capacity", "设计容量"),
                WattHours(known.DesignMilliwattHours));
        }

        if (percent is { } charge)
            Row(L.T("Заряд", "Charge", "当前电量"), $"{charge}%");
        if (status.RemainingMilliwattHours is { } remaining)
            Row(L.T("Остаток ёмкости", "Remaining capacity", "剩余容量"), WattHours(remaining));
        if (status.VoltageMillivolts is { } voltage)
            Row(L.T("Напряжение", "Voltage", "电压"), $"{voltage / 1000d:0.00} V");
        Row(L.T("Состояние", "State", "状态"), PowerText(status));
        if (status.ChargeRateMilliwatt is > 0)
            Row(L.T("Мощность заряда", "Charge power", "充电功率"), Watts(status.ChargeRateMilliwatt.Value));
        if (status.DischargeRateMilliwatt is > 0)
            Row(L.T("Мощность разряда", "Discharge power", "放电功率"), Watts(status.DischargeRateMilliwatt.Value));
        Row(L.T("Пороги заряда", "Charge range", "充电范围"), ThresholdText(state));
        Row(
            L.T("Циклы", "Cycles", "循环次数"),
            cycles?.ToString(CultureInfo.CurrentCulture)
                ?? L.T("не сообщаются", "not reported", "固件未提供"));
        if (!string.IsNullOrWhiteSpace(capacity?.DeviceName))
            Row(L.T("Батарея", "Battery", "电池型号"), capacity.Value.DeviceName!);
        if (!string.IsNullOrWhiteSpace(capacity?.Manufacturer))
            Row(L.T("Производитель", "Manufacturer", "厂商"), capacity.Value.Manufacturer!);

        var table = new StringBuilder();
        foreach (var (label, value) in rows)
        {
            table.Append("    <tr><th>")
                .Append(Encoded(label))
                .Append("</th><td>")
                .Append(Encoded(value))
                .Append("</td></tr>\n");
        }

        var title = L.T(
            "Honor MagicBook Helper — отчёт о состоянии батареи",
            "Honor MagicBook Helper — battery health report",
            "Honor MagicBook Helper — 电池健康报告");
        var generated = L.T("Создан", "Generated", "生成时间");
        var version = L.T("Версия", "Version", "程序版本");
        var battery = L.T("Аккумулятор ноутбука", "Laptop battery", "笔记本电池");
        var note = L.T(
            "Данные получены из классов root\\WMI (BatteryStaticData, BatteryFullChargedCapacity, "
                + "BatteryStatus, BatteryCycleCount) и доступны обычному пользователю. Полный отчёт "
                + "powercfg /batteryreport требует прав администратора.",
            "The values come from the root\\WMI classes (BatteryStaticData, BatteryFullChargedCapacity, "
                + "BatteryStatus, BatteryCycleCount) and are readable without administrator rights. "
                + "A full powercfg /batteryreport needs them.",
            "数据来自 root\\WMI 的电池类（BatteryStaticData / BatteryFullChargedCapacity / BatteryStatus / "
                + "BatteryCycleCount），普通用户权限即可读取；powercfg /batteryreport 的完整报告需要管理员权限。");

        var model = ReadModel();
        var details = string.Join(
            " · ",
            new[] { $"{generated}: {DateTime.Now:yyyy-MM-dd HH:mm}", model, $"{version}: {Application.ProductVersion.Split('+')[0]}" }
                .Where(part => !string.IsNullOrWhiteSpace(part)));

        // Simple locals for the template: the raw string holes below are only identifiers,
        // so no expression in the template has to carry braces of its own.
        var language = L.Language == AppLanguage.Chinese ? "zh"
            : L.Language == AppLanguage.Russian ? "ru" : "en";
        var healthText = health is { } healthValue ? $"{healthValue}%" : "—";
        var healthBar = health ?? 0;
        var caption = battery
            + (capacity is { } capacityValue
                ? $" · {WattHours(capacityValue.FullChargeMilliwattHours)} / {WattHours(capacityValue.DesignMilliwattHours)}"
                : string.Empty);
        var titleHtml = Encoded(title);
        var detailsHtml = Encoded(details);
        var noteHtml = Encoded(note);
        var captionHtml = Encoded(caption);
        var tableHtml = table.ToString();

        return $$"""
            <!DOCTYPE html>
            <html lang="{{language}}">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <title>{{titleHtml}}</title>
            <style>
              body { font-family: "Segoe UI", "Microsoft YaHei", system-ui, sans-serif; margin: 40px auto; max-width: 720px; padding: 0 24px; color: #1c1c1c; background: #fff; }
              h1 { font-size: 20px; font-weight: 600; margin: 0 0 6px; }
              .muted { color: #6b6b6b; font-size: 12px; margin: 4px 0; }
              .health { font-size: 48px; font-weight: 600; margin: 32px 0 10px; }
              .bar { height: 6px; background: #e6e6e6; border-radius: 3px; overflow: hidden; }
              .bar span { display: block; height: 100%; background: #2f9d7f; }
              .caption { margin: 8px 0 0; }
              table { border-collapse: collapse; width: 100%; margin-top: 32px; font-size: 13px; }
              th, td { text-align: left; padding: 9px 0; border-bottom: 1px solid #ececec; vertical-align: top; }
              th { width: 40%; font-weight: 400; color: #6b6b6b; }
              footer { margin-top: 32px; font-size: 11px; color: #8a8a8a; line-height: 1.7; }
              @media print { body { margin: 0; } }
            </style>
            </head>
            <body>
            <h1>{{titleHtml}}</h1>
            <p class="muted">{{detailsHtml}}</p>
            <p class="health">{{healthText}}</p>
            <div class="bar"><span style="width:{{healthBar}}%"></span></div>
            <p class="muted caption">{{captionHtml}}</p>
            <table>
            {{tableHtml}}</table>
            <footer>{{noteHtml}}</footer>
            </body>
            </html>
            """;
    }

    private static string PowerText(BatteryStatusData status)
    {
        if (status.Charging)
            return L.T("заряжается", "charging", "充电中");
        if (status.PowerOnline == true)
            return L.T("от сети", "on AC power", "已接通电源");
        if (status.Discharging)
            return L.T("разряжается", "discharging", "放电中");
        return L.T("неизвестно", "unknown", "未知");
    }

    /// <summary>
    /// The range the controller would accept now, or the one the mode nominally writes when
    /// the sensor snapshot is stale - the same fallback the battery card uses, marked so the
    /// report does not pass a nominal value off as a measurement.
    /// </summary>
    private static string ThresholdText(DeviceState state)
    {
        if (state.ChargeStart is { } start && state.ChargeEnd is { } end)
            return $"{start}–{end}%";
        if (DeviceState.NominalRange(state.BatteryMode) is { } nominal)
            return $"{nominal.Start}–{nominal.End}%" + L.T(" (номинал)", " (nominal)", "（标称）");
        return L.T("не прочитаны", "not read", "未读取到");
    }

    private static string WattHours(long milliwattHours)
        => (milliwattHours / 1000d).ToString("0.0", CultureInfo.CurrentCulture) + " Wh";

    private static string Watts(long milliwatt)
        => (milliwatt / 1000d).ToString("0.0", CultureInfo.CurrentCulture) + " W";

    private static string Encoded(string value) => WebUtility.HtmlEncode(value);

    private static BatteryStatusData ReadStatus()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "root\\WMI",
                "SELECT RemainingCapacity, Voltage, ChargeRate, DischargeRate, PowerOnline, Charging, Discharging FROM BatteryStatus");
            using var results = searcher.Get();
            foreach (ManagementBaseObject item in results)
            {
                using (item)
                {
                    return new BatteryStatusData(
                        ReadLong(item, "RemainingCapacity"),
                        ReadLong(item, "Voltage"),
                        ReadLong(item, "ChargeRate"),
                        ReadLong(item, "DischargeRate"),
                        ReadBool(item, "PowerOnline"),
                        ReadBool(item, "Charging") == true,
                        ReadBool(item, "Discharging") == true);
                }
            }
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not read the battery status for the report", exception);
        }

        return default;
    }

    private static int? ReadCycleCount()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("root\\WMI", "SELECT CycleCount FROM BatteryCycleCount");
            using var results = searcher.Get();
            foreach (ManagementBaseObject item in results)
            {
                using (item)
                    return (int?)ReadLong(item, "CycleCount");
            }
        }
        catch (Exception exception)
        {
            // Not every firmware implements the class: the report says so instead of failing.
            AppLog.Info($"Battery cycle count is unavailable: {exception.Message}");
        }

        return null;
    }

    private static long? ReadLong(ManagementBaseObject item, string property)
    {
        var text = Convert.ToString(item[property], CultureInfo.InvariantCulture);
        return long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;
    }

    private static bool? ReadBool(ManagementBaseObject item, string property)
    {
        var value = item[property];
        return value is null ? null : Convert.ToBoolean(value, CultureInfo.InvariantCulture);
    }

    private static string ReadModel()
    {
        try
        {
            return Convert.ToString(
                Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS", "SystemProductName", null),
                CultureInfo.InvariantCulture) ?? string.Empty;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return string.Empty;
        }
    }

    private readonly record struct BatteryStatusData(
        long? RemainingMilliwattHours,
        long? VoltageMillivolts,
        long? ChargeRateMilliwatt,
        long? DischargeRateMilliwatt,
        bool? PowerOnline,
        bool Charging,
        bool Discharging);
}
