namespace HonorPCHelper;

/// <summary>
/// Состояние устройства, приведённое к одному виду для подсказки трея и панели
/// управления. Раньше чтение, перевод в текст и сборка строки жили в одном
/// методе подсказки; окно нуждалось в первых двух шагах без третьего, и копия
/// логики рано или поздно разошлась бы с оригиналом (например, в вопросе,
/// когда показывать «?» вместо значения).
///
/// Правила ровно те же, что были у подсказки:
/// 1. снимок датчиков свежий (не старше 30 секунд) - берём то, что в железе;
/// 2. снимок отсутствует или устарел - падаем на значения из реестра;
/// 3. нет ни того, ни другого - null, и вызывающий сам решает, что показать.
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
    int? Fan2TargetRpm)
{
    internal static DeviceState Read()
    {
        var settings = HardwareSettings.ReadTooltipState();
        var fresh = HardwareSensorSnapshot.TryParse(settings.SensorSnapshot, out var hardware)
            && hardware.IsFresh;

        var mode = fresh && hardware.ChargeStart.HasValue && hardware.ChargeEnd.HasValue
            ? BatteryProtectionController.FromThresholds(hardware.ChargeStart, hardware.ChargeEnd)
                ?? settings.BatteryProtection
            : settings.BatteryProtection;

        var backlight = fresh
            ? hardware.KeyboardBacklightMode switch
            {
                0x02 => KeyboardBacklightLevel.Off,
                0x03 => KeyboardBacklightLevel.Low,
                0x04 => KeyboardBacklightLevel.High,
                _ => settings.KeyboardBacklight
            }
            : settings.KeyboardBacklight;

        return new DeviceState(
            fresh,
            fresh ? hardware.SampledAt : null,
            backlight,
            mode,
            fresh ? hardware.ChargeStart : null,
            fresh ? hardware.ChargeEnd : null,
            settings.PerformanceModeActive,
            settings.HunterModeActive,
            fresh ? hardware.CpuTemperature : null,
            fresh ? hardware.BatteryTemperature : null,
            fresh ? hardware.Fan1Rpm : null,
            fresh ? hardware.Fan2Rpm : null,
            // MagicBook Pro 14 цель не сообщает: нули под неё и при вращении.
            fresh && hardware.Fan1TargetRpm is > 0 ? hardware.Fan1TargetRpm : null,
            fresh && hardware.Fan2TargetRpm is > 0 ? hardware.Fan2TargetRpm : null);
    }

    /// <summary>Пороги, которые пишет режим; null для неизвестного режима.</summary>
    internal static (int Start, int End)? NominalRange(BatteryProtectionMode? mode) => mode switch
    {
        BatteryProtectionMode.Home => (40, 70),
        BatteryProtectionMode.Office => (70, 90),
        BatteryProtectionMode.Travel => (95, 100),
        BatteryProtectionMode.Disabled => (0, 100),
        _ => null
    };
}
