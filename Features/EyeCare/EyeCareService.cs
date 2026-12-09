using Microsoft.Win32;

namespace HonorMagicBookHelper;

/// <summary>The result of a change the person asked for, for the page and menu status lines.</summary>
internal readonly record struct EyeCareOutcome(bool Applied, string? Error);

/// <summary>
/// Keeps the screen in line with the stored settings: the warm gamma curve, the backlight
/// rhythm and the colour pipeline (e-book / comfort), at startup, on every change from the
/// page or the tray, inside the schedule window, and again after a display change or wake,
/// because the driver drops both the curve and the LUT on a mode change.
///
/// Nothing here needs the privileged task - the gamma ramp and the 3D LUT are user-mode driver
/// settings - so every call completes synchronously and the page shows the real result.
/// </summary>
internal sealed class EyeCareService : IDisposable
{
    // The schedule is evaluated on a one-minute grid (hours are whole), so a half-minute tick
    // is enough to land on the boundary and costs nothing while the mode is off.
    private static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(30);

    private readonly System.Threading.Timer _timer;
    private readonly BrightnessRhythm _rhythm = new();
    private readonly Lock _gate = new();
    private bool _disposed;
    private bool _applied;
    private EyeCareColorMode _colorApplied = EyeCareColorMode.Off;
    private int _colorHourBlock = -1;
    private string? _error;

    internal EyeCareService()
    {
        _timer = new System.Threading.Timer(_ => Tick(), null, Timeout.Infinite, Timeout.Infinite);
    }

    internal bool IsApplied
    {
        get { lock (_gate) return _applied; }
    }

    internal string? Error
    {
        get { lock (_gate) return _error; }
    }

    /// <summary>
    /// The mode is on but the schedule window is closed, so nothing is applied yet. The page
    /// says this instead of "on", which would claim an effect the screen does not show.
    /// </summary>
    internal bool IsScheduledOff =>
        HardwareSettings.EyeCareEnabled
        && HardwareSettings.EyeCareScheduleEnabled
        && !EyeCareSchedule.IsActive(
            DateTime.Now, HardwareSettings.EyeCareOnHour, HardwareSettings.EyeCareOffHour);

    /// <summary>Applies the stored state at tray startup and starts following the schedule.</summary>
    internal void Start()
    {
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        lock (_gate)
        {
            // A LUT left by a crash is put back before anything else looks at the display: the
            // person did not ask for the colour mode to survive a crash, only a clean exit.
            if (HardwareSettings.EyeCareColorMode == EyeCareColorMode.Off)
                ColorPipelineBackup.Restore();

            SyncLocked("startup");
            SyncColorLocked("startup");
            if (HardwareSettings.EyeCareNaturalLight)
                _rhythm.Start();
        }

        _timer.Change(TickInterval, TickInterval);
    }

    internal EyeCareOutcome SetEnabled(bool enabled)
    {
        HardwareSettings.EyeCareEnabled = enabled;
        lock (_gate) return SyncLocked("toggle");
    }

    internal EyeCareOutcome SetTemperature(EyeCareTemperature temperature)
    {
        HardwareSettings.EyeCareTemperature = temperature;
        lock (_gate) return _applied ? ApplyLocked("temperature") : new EyeCareOutcome(false, _error);
    }

    /// <summary>Re-reads the schedule settings and applies whatever they mean right now.</summary>
    internal EyeCareOutcome RefreshSchedule()
    {
        lock (_gate) return SyncLocked("schedule settings");
    }

    internal EyeCareOutcome SetNaturalLight(bool enabled)
    {
        HardwareSettings.EyeCareNaturalLight = enabled;
        lock (_gate)
        {
            if (enabled)
                _rhythm.Start();
            else
                _rhythm.Stop();
            return new EyeCareOutcome(enabled, null);
        }
    }

    /// <summary>E-book and comfort share one LUT slot, so asking for one releases the other.</summary>
    internal EyeCareOutcome SetColorMode(EyeCareColorMode mode)
    {
        HardwareSettings.EyeCareColorMode = mode;
        lock (_gate) return SyncColorLocked("toggle");
    }

    /// <summary>Wake: the driver is back to its own curve, the person is not.</summary>
    internal void ReapplyAfterResume()
    {
        lock (_gate)
        {
            SyncLocked("resume");
            SyncColorLocked("resume");
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;

            _disposed = true;
            // Leaving the screen tinted or turned to paper after the tray icon is gone would
            // look like a bug the person cannot undo without a reboot.
            if (_applied)
            {
                GammaRamp.Restore();
                _applied = false;
            }

            if (_colorApplied != EyeCareColorMode.Off && !ColorPipelineBackup.Restore())
                PixelTransformation.RestoreNative();
            _colorApplied = EyeCareColorMode.Off;
        }

        _rhythm.Dispose();
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _timer.Dispose();
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs eventArgs)
    {
        try
        {
            lock (_gate)
            {
                SyncLocked("display change");
                SyncColorLocked("display change");
            }
        }
        catch (Exception exception)
        {
            AppLog.Error("Eye care could not follow a display change", exception);
        }
    }

    private void Tick()
    {
        if (_disposed)
            return;

        try
        {
            lock (_gate)
            {
                // The e-book matrices change every six hours, so the LUT is rebuilt when the
                // block of the day changes even though nothing was clicked.
                if (_colorApplied == EyeCareColorMode.Ebook)
                {
                    var block = DateTime.Now.Hour / 6;
                    if (block != _colorHourBlock)
                        ApplyColorLocked("hour block");
                }

                // Outside a schedule there is nothing that changes on its own, so the timer
                // does not touch the driver at all.
                if (!HardwareSettings.EyeCareEnabled || !HardwareSettings.EyeCareScheduleEnabled)
                    return;

                SyncLocked("schedule");
            }
        }
        catch (Exception exception)
        {
            AppLog.Error("Eye care schedule tick failed", exception);
        }
    }

    private EyeCareOutcome SyncLocked(string reason)
    {
        if (_disposed)
            return new EyeCareOutcome(false, null);

        var wanted = WantsEffect(DateTime.Now);
        if (wanted == _applied)
            return new EyeCareOutcome(_applied, _error);

        if (wanted)
            return ApplyLocked(reason);

        GammaRamp.Restore();
        _applied = false;
        _error = null;
        AppLog.Info($"Eye care restored ({reason})");
        return new EyeCareOutcome(false, null);
    }

    private EyeCareOutcome ApplyLocked(string reason)
    {
        var result = EyeCareController.Apply(HardwareSettings.EyeCareTemperature);
        if (result.Outcome == GammaRampOutcome.Applied)
        {
            _applied = true;
            _error = null;
            AppLog.Info($"Eye care applied ({reason}), displays: {result.Displays}");
            return new EyeCareOutcome(true, null);
        }

        _applied = false;
        _error = result.Outcome == GammaRampOutcome.NoDisplay
            ? L.T("Экран не найден.", "No display was found.", "未找到可用的显示器。")
            : L.T(
                "Драйвер не принял кривые гаммы: включён HDR или автоматическое управление цветом.",
                "The driver rejected the gamma curves: HDR or automatic colour management is on.",
                "驱动没有接受伽马曲线：HDR 或自动色彩管理已开启。");
        AppLog.Error($"Eye care was not applied ({reason}): {_error}");
        return new EyeCareOutcome(false, _error);
    }

    private EyeCareOutcome SyncColorLocked(string reason)
    {
        if (_disposed)
            return new EyeCareOutcome(false, null);

        var wanted = HardwareSettings.EyeCareColorMode;
        if (wanted == _colorApplied)
            return new EyeCareOutcome(wanted != EyeCareColorMode.Off, _error);

        if (wanted == EyeCareColorMode.Off)
        {
            var restored = ColorPipelineBackup.Restore() || PixelTransformation.RestoreNative();
            _colorApplied = EyeCareColorMode.Off;
            _colorHourBlock = -1;
            if (!restored)
            {
                _error = L.T(
                    "Не удалось вернуть исходный цветовой профиль.",
                    "The original colour profile could not be restored.",
                    "无法恢复原来的色彩配置。");
                AppLog.Error($"Colour mode could not be restored ({reason})");
                return new EyeCareOutcome(false, _error);
            }

            AppLog.Info($"Colour mode restored ({reason})");
            return new EyeCareOutcome(false, null);
        }

        return ApplyColorLocked(reason);
    }

    private EyeCareOutcome ApplyColorLocked(string reason)
    {
        var mode = HardwareSettings.EyeCareColorMode;
        ColorPipelineBackup.Capture();
        var hour = DateTime.Now.Hour;
        var result = PixelTransformation.Apply(ColorModeController.Build(mode, hour));
        if (result.Outcome == PixelTransformationOutcome.Applied)
        {
            _colorApplied = mode;
            _colorHourBlock = hour / 6;
            _error = null;
            AppLog.Info($"Colour mode {mode} applied ({reason}), error {result.Error:0.000000}");
            return new EyeCareOutcome(true, null);
        }

        _colorApplied = EyeCareColorMode.Off;
        _error = result.Outcome == PixelTransformationOutcome.Unavailable
            ? L.T(
                "Дисплей не поддерживает 3D-LUT (нужен Intel).",
                "This display has no 3D LUT (an Intel GPU is required).",
                "当前显示器不提供 3D LUT（需要 Intel 显卡）。")
            : L.T(
                "Драйвер отклонил цветовую таблицу.",
                "The driver rejected the colour table.",
                "驱动拒绝了颜色表。");
        AppLog.Error($"Colour mode {mode} was not applied ({reason}): {_error}");
        return new EyeCareOutcome(false, _error);
    }

    private static bool WantsEffect(DateTime now) =>
        HardwareSettings.EyeCareEnabled
        && (!HardwareSettings.EyeCareScheduleEnabled
            || EyeCareSchedule.IsActive(now, HardwareSettings.EyeCareOnHour, HardwareSettings.EyeCareOffHour));
}
