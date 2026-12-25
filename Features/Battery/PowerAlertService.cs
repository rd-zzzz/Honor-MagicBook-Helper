namespace HonorMagicBookHelper;

internal enum ChargerEventKind
{
    WeakCharger,
    UsbCPowerError,
    ThunderboltPowerError
}

/// <summary>
/// Event-driven battery and charger alerts driven by Windows power-status notifications.
/// Runs no periodic timer: it evaluates on startup and whenever Windows reports a power
/// line or percentage change.
/// </summary>
internal sealed class PowerAlertService
{
    private const int HysteresisPercent = 5;
    private const long SustainedDrainMilliseconds = 30_000;
    private const double MildDrainWatts = -1.0;
    private const double StrongDrainWatts = -2.0;
    private const int PlugInNegotiationDelayMilliseconds = 2_000;
    // Standard USB-PD tiers jump from 45 W to 60/65 W; warn below 60 W so 65 W travel
    // adapters do not trigger false alarms while phone/tablet chargers are caught immediately.
    internal const int LowPowerChargerThresholdWatts = 60;

    private readonly Action<string> _notify;
    private readonly Lock _gate = new();
    private bool _lowBatteryNotified;
    private bool _wasOnline;
    private int? _acBaselinePercent;
    private long _firstDrainTick;
    private bool _lowChargerNotified;
    private bool _lowChargerNotifiedByEvent;
    private bool _usbCPowerErrorNotified;
    private bool _thunderboltPowerErrorNotified;
    private int _chargerCheckGeneration;

    internal static bool IsLowPowerCharger(int? chargerWatts)
        => chargerWatts is > 0 and < LowPowerChargerThresholdWatts;

    internal static bool ShouldCheckChargerOnPowerChange(PowerLineStatus previous, PowerLineStatus current)
        => previous == PowerLineStatus.Offline && current == PowerLineStatus.Online;

    internal void CancelPendingChargerCheck()
        => Interlocked.Increment(ref _chargerCheckGeneration);

    internal void SchedulePlugInChargerCheck(Func<bool> isDisposed)
    {
        if (!HardwareSettings.LowPowerChargerAlertEnabled)
            return;

        var generation = Interlocked.Increment(ref _chargerCheckGeneration);
        _ = CheckChargerContractCoreAsync("plug-in", generation, PlugInNegotiationDelayMilliseconds, isDisposed);
    }

    internal Task CheckChargerOnStartupAsync(Func<bool> isDisposed)
    {
        if (!HardwareSettings.LowPowerChargerAlertEnabled
            || SystemInformation.PowerStatus.PowerLineStatus != PowerLineStatus.Online)
            return Task.CompletedTask;

        var generation = Interlocked.Increment(ref _chargerCheckGeneration);
        return CheckChargerContractCoreAsync("startup", generation, delayMilliseconds: 0, isDisposed);
    }

    private async Task CheckChargerContractCoreAsync(
        string trigger, int generation, int delayMilliseconds, Func<bool> isDisposed)
    {
        try
        {
            if (delayMilliseconds > 0)
                await Task.Delay(delayMilliseconds);

            if (isDisposed()
                || generation != Volatile.Read(ref _chargerCheckGeneration)
                || !HardwareSettings.LowPowerChargerAlertEnabled
                || SystemInformation.PowerStatus.PowerLineStatus != PowerLineStatus.Online)
                return;

            var watts = await PrivilegedHardware.TryReadChargerWattsSilentlyAsync();
            if (isDisposed()
                || generation != Volatile.Read(ref _chargerCheckGeneration)
                || SystemInformation.PowerStatus.PowerLineStatus != PowerLineStatus.Online)
                return;

            AppLog.Info($"One-shot charger check ({trigger}): {watts?.ToString() ?? "n/a"} W");
            if (!IsLowPowerCharger(watts))
                return;

            var shouldNotify = false;
            lock (_gate)
            {
                if (!_lowChargerNotified)
                {
                    _lowChargerNotified = true;
                    shouldNotify = true;
                }
            }

            if (shouldNotify)
            {
                _notify(string.Format(
                    L.T("Мощность зарядного устройства всего {0} Вт.",
                        "Charger is only {0} W, power is low.",
                        "当前充电器仅 {0} 瓦，功率偏低。"),
                    watts!.Value));
            }
        }
        catch (Exception exception)
        {
            AppLog.Error($"One-shot charger check ({trigger}) failed", exception);
        }
    }

    internal PowerAlertService(Action<string> notify) => _notify = notify;

    internal void Observe()
    {
        var power = SystemInformation.PowerStatus;
        if (DeviceState.BatteryPercent(power) is not { } percent)
            return;

        var online = power.PowerLineStatus == PowerLineStatus.Online;
        var offline = power.PowerLineStatus == PowerLineStatus.Offline;

        CheckLowBattery(percent, online, offline);
        if (HardwareSettings.LowPowerChargerAlertEnabled)
            _ = Task.Run(() => CheckLowPowerCharger(percent, online));
        else if (!online)
            ResetChargerState();
    }

    private void CheckLowBattery(int percent, bool online, bool offline)
    {
        if (!HardwareSettings.LowBatteryAlertEnabled)
        {
            lock (_gate) _lowBatteryNotified = false;
            return;
        }

        var threshold = HardwareSettings.LowBatteryAlertPercent;
        var shouldNotify = false;
        lock (_gate)
        {
            if (online || percent >= threshold + HysteresisPercent)
            {
                _lowBatteryNotified = false;
                return;
            }

            if (offline && percent <= threshold && !_lowBatteryNotified)
            {
                _lowBatteryNotified = true;
                shouldNotify = true;
            }
        }

        if (shouldNotify)
        {
            AppLog.Info($"Low battery alert triggered at {percent}% (threshold {threshold}%)");
            _notify(string.Format(
                L.T("Низкий заряд батареи: {0}%. Подключите питание.",
                    "Battery is low ({0}%). Connect the charger.",
                    "电量已低于 {0}%，请及时接通电源。"),
                percent));
        }
    }

    private void CheckLowPowerCharger(int percent, bool online)
    {
        if (!online)
        {
            ResetChargerState();
            return;
        }

        // Ignore readings at or near the active charge limit where the controller intentionally
        // stops charging and minor percentage drift can happen.
        var mode = HardwareSettings.OneTimeFullChargeRestoreMode.HasValue
            ? BatteryProtectionMode.Disabled
            : HardwareSettings.BatteryProtection;
        var ceiling = DeviceState.NominalRange(mode)?.End ?? 100;
        if (percent >= Math.Max(0, ceiling - 2))
        {
            lock (_gate)
            {
                _wasOnline = true;
                _acBaselinePercent = percent;
                _firstDrainTick = 0;
            }
            return;
        }

        var watts = PowerSensors.BatteryWatts(allowBlocking: true);
        var now = Environment.TickCount64;
        var shouldNotify = false;

        lock (_gate)
        {
            if (!_wasOnline)
            {
                _wasOnline = true;
                _acBaselinePercent = percent;
                _firstDrainTick = 0;
                if (!_lowChargerNotifiedByEvent)
                    _lowChargerNotified = false;
                _lowChargerNotifiedByEvent = false;
                return;
            }

            if (_lowChargerNotified)
                return;

            // Keep raising the baseline while charging normally so a later drop is caught.
            if (_acBaselinePercent is null || percent > _acBaselinePercent.Value)
                _acBaselinePercent = percent;

            var dropped = _acBaselinePercent.Value - percent;
            var confirmedDrop = watts is { } w
                ? dropped >= 1 && w < MildDrainWatts
                : dropped >= 2;

            var sustainedNegative = false;
            if (watts is < StrongDrainWatts)
            {
                if (_firstDrainTick == 0)
                    _firstDrainTick = now;
                else if (now - _firstDrainTick >= SustainedDrainMilliseconds)
                    sustainedNegative = true;
            }
            else
            {
                _firstDrainTick = 0;
            }

            if (confirmedDrop || sustainedNegative)
            {
                _lowChargerNotified = true;
                shouldNotify = true;
            }
        }

        if (shouldNotify)
        {
            AppLog.Info($"Low-power charger alert triggered on AC (percent={percent}%, watts={watts?.ToString("0.0") ?? "n/a"})");
            _notify(L.T(
                "Мощности зарядного устройства не хватает: батарея разряжается.",
                "Charger power is too low: the battery is discharging.",
                "当前充电器功率不足，电池正在掉电。"));
        }
    }

    internal bool TryClaimChargerAlert(ChargerEventKind kind)
    {
        lock (_gate)
        {
            switch (kind)
            {
                case ChargerEventKind.WeakCharger:
                    if (_lowChargerNotified)
                        return false;
                    _lowChargerNotified = true;
                    _lowChargerNotifiedByEvent = true;
                    return true;

                case ChargerEventKind.UsbCPowerError:
                    if (_usbCPowerErrorNotified)
                        return false;
                    _usbCPowerErrorNotified = true;
                    return true;

                case ChargerEventKind.ThunderboltPowerError:
                    if (_thunderboltPowerErrorNotified)
                        return false;
                    _thunderboltPowerErrorNotified = true;
                    return true;

                default:
                    return false;
            }
        }
    }

    internal void HandleChargerEvent(ChargerEventKind kind)
    {
        if (!HardwareSettings.LowPowerChargerAlertEnabled || !TryClaimChargerAlert(kind))
            return;

        var message = kind switch
        {
            ChargerEventKind.WeakCharger => L.T(
                "Мощность зарядного устройства недостаточна.",
                "Charger power is too low.",
                "当前充电器功率偏低。"),
            ChargerEventKind.UsbCPowerError => L.T(
                "Ошибка питания USB-C. Проверьте кабель или порт.",
                "USB-C power error. Check the cable or port.",
                "USB-C 供电异常，请检查线缆或接口。"),
            ChargerEventKind.ThunderboltPowerError => L.T(
                "Ошибка питания Thunderbolt. Проверьте кабель или порт.",
                "Thunderbolt power error. Check the cable or port.",
                "雷电接口供电异常，请检查线缆或接口。"),
            _ => null
        };

        if (message is not null)
            _notify(message);
    }

    internal void ResetChargerState()
    {
        Interlocked.Increment(ref _chargerCheckGeneration);
        lock (_gate)
        {
            _wasOnline = false;
            _acBaselinePercent = null;
            _firstDrainTick = 0;
            _lowChargerNotified = false;
            _lowChargerNotifiedByEvent = false;
            _usbCPowerErrorNotified = false;
            _thunderboltPowerErrorNotified = false;
        }
    }
}
