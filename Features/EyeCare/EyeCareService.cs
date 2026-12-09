using Microsoft.Win32;

namespace HonorMagicBookHelper;

/// <summary>The result of a change the person asked for, for the page and menu status lines.</summary>
internal readonly record struct EyeCareOutcome(bool Applied, string? Error);

/// <summary>
/// Keeps the display curve in line with the stored settings: at startup, on every change from
/// the page or the tray, inside the schedule window, and again after a display change or wake,
/// because the driver drops the curve on a mode change.
///
/// No privileged task is involved - the gamma ramp is a user-mode driver setting - so every
/// call here completes synchronously and the page can show the real result instead of waiting
/// for another process.
/// </summary>
internal sealed class EyeCareService : IDisposable
{
    // The schedule is evaluated on a one-minute grid (hours are whole), so a half-minute tick
    // is enough to land on the boundary and costs nothing while the mode is off.
    private static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(30);

    private readonly System.Threading.Timer _timer;
    private readonly Lock _gate = new();
    private bool _disposed;
    private bool _applied;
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
            // Apply only when the person left it on: a schedule that is currently outside its
            // window must also be honoured, which SyncLocked already does.
            SyncLocked("startup");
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

    /// <summary>Wake: the driver is back to its own curve, the person is not.</summary>
    internal void ReapplyAfterResume()
    {
        lock (_gate) SyncLocked("resume");
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;

            _disposed = true;
            // Leaving the screen tinted after the tray icon is gone would look like a bug the
            // person cannot undo without a reboot, so the curve is dropped on the way out.
            if (_applied)
            {
                GammaRamp.Restore();
                _applied = false;
            }
        }

        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _timer.Dispose();
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs eventArgs)
    {
        try
        {
            lock (_gate) SyncLocked("display change");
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

    private static bool WantsEffect(DateTime now) =>
        HardwareSettings.EyeCareEnabled
        && (!HardwareSettings.EyeCareScheduleEnabled
            || EyeCareSchedule.IsActive(now, HardwareSettings.EyeCareOnHour, HardwareSettings.EyeCareOffHour));
}
