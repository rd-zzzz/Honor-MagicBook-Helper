using Microsoft.Win32;

namespace HonorMagicBookHelper;

/// <summary>The result of a change the person asked for, for the page and menu status lines.</summary>
internal readonly record struct EyeCareOutcome(bool Applied, string? Error);

/// <summary>
/// Keeps the screen in line with the stored settings: the warm gamma curve, the backlight
/// rhythm and the colour pipeline (colour space, e-book, comfort), at startup, on every change,
/// inside the schedule window, and again after a display change or wake, because the driver
/// drops both the curve and the LUT on a mode change.
///
/// Nothing here needs the privileged task - the gamma ramp and the 3D LUT are user-mode driver
/// settings - so every call completes synchronously and the page shows the real result.
/// </summary>
internal sealed class EyeCareService : IDisposable
{
    // The schedule is evaluated on a one-minute grid (hours are whole), so a half-minute tick
    // is enough to land on the boundary and costs nothing while the mode is off.
    /// <summary>
    /// The shortest gap the schedule timer will arm for. A change that lands exactly on the
    /// boundary would otherwise leave a sub-millisecond delay and fire in a tight loop.
    /// </summary>
    private const int MinimumTimerDelayMilliseconds = 1_000;

    private readonly System.Threading.Timer _timer;
    private readonly BrightnessRhythm _rhythm = new();
    private readonly Lock _gate = new();
    private bool _disposed;
    private volatile bool _applied;
    private bool _gammaApplied;
    private bool _adlApplied;
    private EyeCareTemperature _adlTemperature;
    private bool _oneDLutActive;
    private bool _oneDLutEyeCare;
    private EyeCareTemperature _oneDLutTemperature;
    private bool _oneDLutComfort;

    // What the 3D LUT block currently holds: colour space plus the cross-channel mode matrix
    // (e-book paper matrix or comfort display's 0.88 desaturation). Eye comfort and comfort
    // display's gamma/gains share Intel's 3-channel 1D LUT B.
    private bool _lutActive;
    private EyeCareColorSpace _lutSpace;
    private EyeCareColorMode _lutMode;
    private int _lutHourBlock = -1;
    private bool _profileCaptured;
    private string? _previousProfile;
    private string? _gammaError;
    private string? _lutError;
    private long _toneTicket;
    private long _lutTicket;
    private int _temperatureDirty;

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
        get { lock (_gate) return _gammaError ?? _lutError; }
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
            // SyncLutLocked owns crash recovery and retries it on later display changes.
            if (!WantsEffect(DateTime.Now)
                && HardwareSettings.EyeCareColorMode != EyeCareColorMode.Comfort
                && ColorPipelineBackup.HasOneDLutBackup)
            {
                if (PixelTransformation.RestoreOneDLutNative())
                    ColorPipelineBackup.ClearOneDLutActive();
            }

            // A crash may have left an AMD white point applied; put the original back before
            // reading settings so an idle start does not keep the tint and a new apply starts clean.
            _ = AmdAdlWhitePoint.Restore();

            SyncLocked("startup");
            SyncLutLocked("startup");
            if (HardwareSettings.EyeCareNaturalLight)
            {
                _rhythm.Start();
                if (!_rhythm.IsActive)
                    AppLog.Info("Brightness rhythm did not start at startup; will retry on resume or display change");
            }

            // Nothing changes by itself until the next whole hour or the next six-hour block,
            // so the timer is armed for that moment instead of ticking every half minute.
            ArmLocked();
        }
    }

    internal EyeCareOutcome SetEnabled(bool enabled)
    {
        HardwareSettings.EyeCareEnabled = enabled;
        lock (_gate)
        {
            var outcome = SyncLocked("toggle");
            ArmLocked();
            return new EyeCareOutcome(WantsEffect(DateTime.Now) && outcome.Applied, outcome.Error);
        }
    }

    internal Task<EyeCareOutcome?> SetEnabledAsync(bool enabled)
    {
        HardwareSettings.EyeCareEnabled = enabled;
        var ticket = Interlocked.Increment(ref _toneTicket);
        return Task.Run<EyeCareOutcome?>(() =>
        {
            lock (_gate)
            {
                if (_disposed || ticket != Volatile.Read(ref _toneTicket))
                    return null;
                var outcome = SyncLocked("toggle");
                if (Interlocked.Exchange(ref _temperatureDirty, 0) == 1 && _applied)
                    outcome = SyncLocked("temperature", force: true);
                ArmLocked();
                return new EyeCareOutcome(WantsEffect(DateTime.Now) && outcome.Applied, outcome.Error);
            }
        });
    }

    internal EyeCareOutcome SetTemperature(EyeCareTemperature temperature)
    {
        HardwareSettings.EyeCareTemperature = temperature;
        lock (_gate)
        {
            if (!_applied)
                return new EyeCareOutcome(false, _gammaError);
            var outcome = SyncLocked("temperature", force: true);
            return new EyeCareOutcome(WantsEffect(DateTime.Now) && outcome.Applied, outcome.Error);
        }
    }

    internal event Action? ScheduleBoundaryChanged;

    internal Task<EyeCareOutcome?> SetTemperatureAsync(EyeCareTemperature temperature)
    {
        HardwareSettings.EyeCareTemperature = temperature;
        // DI-E3: do not bump _toneTicket when eye care is not yet applied, otherwise this call
        // can cancel a queued SetEnabledAsync(true) waiting on _gate. Record a dirty flag so an
        // in-flight enable re-syncs with the new temperature before completing. A failed partial
        // enable is different: pending tone state must be retried, not silently ignored.
        if (!_applied && !HasPendingToneState)
        {
            Volatile.Write(ref _temperatureDirty, 1);
            return Task.FromResult<EyeCareOutcome?>(null);
        }

        var ticket = Interlocked.Increment(ref _toneTicket);
        return Task.Run<EyeCareOutcome?>(() =>
        {
            lock (_gate)
            {
                if (_disposed || ticket != Volatile.Read(ref _toneTicket))
                    return null;
                if (!_applied && !HasPendingToneState)
                    return new EyeCareOutcome(false, _gammaError);
                var outcome = SyncLocked("temperature", force: true);
                return new EyeCareOutcome(WantsEffect(DateTime.Now) && outcome.Applied, outcome.Error);
            }
        });
    }

    /// <summary>Re-reads the schedule settings and applies whatever they mean right now.</summary>
    internal EyeCareOutcome RefreshSchedule()
    {
        lock (_gate)
        {
            var outcome = SyncLocked("schedule settings");
            // The page writes the hours before asking, so the next boundary may have moved.
            ArmLocked();
            return new EyeCareOutcome(WantsEffect(DateTime.Now) && outcome.Applied, outcome.Error);
        }
    }

    internal Task<EyeCareOutcome?> RefreshScheduleAsync()
    {
        var ticket = Interlocked.Increment(ref _toneTicket);
        return Task.Run<EyeCareOutcome?>(() =>
        {
            lock (_gate)
            {
                if (_disposed)
                    return null;
                // The hours are already persisted. A newer temperature ticket may supersede
                // the UI response but must not suppress scheduling the next boundary.
                var outcome = SyncLocked("schedule settings");
                ArmLocked();
                return ticket == Volatile.Read(ref _toneTicket)
                    ? new EyeCareOutcome(WantsEffect(DateTime.Now) && outcome.Applied, outcome.Error)
                    : null;
            }
        });
    }

    private int _naturalLightTicket;

    internal Task<EyeCareOutcome?> SetNaturalLightAsync(bool enabled)
    {
        HardwareSettings.EyeCareNaturalLight = enabled;
        var ticket = Interlocked.Increment(ref _naturalLightTicket);
        return Task.Run<EyeCareOutcome?>(() =>
        {
            lock (_gate)
            {
                if (_disposed || ticket != Volatile.Read(ref _naturalLightTicket))
                    return null;

                if (enabled)
                {
                    if (!_rhythm.Start(validateConditions: true, out var failure, out var brightness))
                    {
                        if (ticket != Volatile.Read(ref _naturalLightTicket))
                            return null;
                        HardwareSettings.EyeCareNaturalLight = false;
                        return new EyeCareOutcome(false, DescribeNaturalLightFailure(failure, brightness));
                    }
                    if (ticket != Volatile.Read(ref _naturalLightTicket))
                    {
                        _rhythm.Stop();
                        return null;
                    }
                }
                else
                {
                    _rhythm.Stop();
                }
                return new EyeCareOutcome(enabled, null);
            }
        });
    }

    internal static string DescribeNaturalLightFailure(NaturalLightStartFailure? failure, int? brightness)
        => failure switch
        {
            NaturalLightStartFailure.BrightnessOutOfRange => L.T(
                $"Природный свет работает при яркости {BrightnessRhythm.Minimum}–{BrightnessRhythm.Maximum - 1} %, сейчас {brightness} %.",
                $"Natural light runs at {BrightnessRhythm.Minimum}–{BrightnessRhythm.Maximum - 1}% brightness, currently {brightness}%.",
                $"类自然光仅在 {BrightnessRhythm.Minimum}%–{BrightnessRhythm.Maximum - 1}% 亮度下生效，当前为 {brightness}%。"),
            NaturalLightStartFailure.PowerUnavailable => L.T(
                "Не удалось прочитать состояние питания.",
                "Could not read power status.",
                "无法读取电源状态。"),
            NaturalLightStartFailure.BatterySaver => L.T(
                "Природный свет недоступен при экономии заряда.",
                "Natural light cannot run while battery saver is on.",
                "节电模式下类自然光无法开启。"),
            NaturalLightStartFailure.BatteryTooLow => L.T(
                "Природный свет работает от сети или при заряде от 60 %.",
                "Natural light needs AC power or at least 60% battery.",
                "类自然光需要接通电源或电量不低于 60%。"),
            _ => L.T(
                "Управление яркостью недоступно на этом экране.",
                "Brightness control is unavailable on this display.",
                "当前屏幕不支持亮度调节。")
        };

    /// <summary>
    /// E-book applies the time-of-day paper matrix via the 3D LUT; comfort display combines its
    /// Rec.709 0.88 desaturation matrix (3D LUT, matching PC Manager's HwSetCSC) with its
    /// x^(2.02/2.2) RGB curve (1D LUT B).
    /// </summary>
    internal Task<EyeCareOutcome?> SetColorModeAsync(EyeCareColorMode mode)
    {
        HardwareSettings.EyeCareColorMode = mode;
        var toneTicket = Interlocked.Increment(ref _toneTicket);
        var lutTicket = Interlocked.Increment(ref _lutTicket);
        return Task.Run<EyeCareOutcome?>(() =>
        {
            lock (_gate)
            {
                if (_disposed)
                    return null;
                var lutCurrent = lutTicket == Volatile.Read(ref _lutTicket);
                var toneCurrent = toneTicket == Volatile.Read(ref _toneTicket);
                if (!lutCurrent && !toneCurrent)
                    return null;

                var lutOutcome = lutCurrent ? SyncLutLocked("mode") : new EyeCareOutcome(false, null);
                var toneOutcome = toneCurrent ? SyncLocked("mode") : new EyeCareOutcome(false, null);
                ArmLocked();
                return mode switch
                {
                    EyeCareColorMode.Ebook => lutCurrent ? lutOutcome : null,
                    EyeCareColorMode.Comfort => lutCurrent && lutOutcome.Error is not null
                        ? lutOutcome
                        : toneCurrent
                            ? toneOutcome
                            : lutCurrent
                                ? lutOutcome
                                : null,
                    _ => lutOutcome.Error is not null
                        ? lutOutcome
                        : toneOutcome.Error is not null
                            ? toneOutcome
                            : new EyeCareOutcome(false, null)
                };
            }
        });
    }

    /// <summary>The gamut shares the same LUT slot for the same reason.</summary>
    internal Task<EyeCareOutcome?> SetColorSpaceAsync(EyeCareColorSpace space)
    {
        HardwareSettings.EyeCareColorSpace = space;
        var ticket = Interlocked.Increment(ref _lutTicket);
        return Task.Run<EyeCareOutcome?>(() =>
        {
            lock (_gate)
            {
                if (_disposed || ticket != Volatile.Read(ref _lutTicket))
                    return null;
                var outcome = SyncLutLocked("colour space");
                ArmLocked();
                return outcome;
            }
        });
    }

    /// <summary>Wake: the driver is back to its own curve, the person is not.</summary>
    internal void ReapplyAfterResume()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            SyncLocked("resume", force: true);
            SyncLutLocked("resume", force: true);
            if (HardwareSettings.EyeCareNaturalLight && !_rhythm.IsActive)
                _rhythm.Start();
            ArmLocked();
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
            if (_gammaApplied)
            {
                if (GammaRamp.Restore())
                    _gammaApplied = false;
                else
                    AppLog.Error("GammaRamp restore failed on exit");
            }

            if (_adlApplied || AmdAdlWhitePoint.HasPendingOriginals)
                RestoreAmdAdlLocked("exit");

            if (_oneDLutActive)
            {
                if (PixelTransformation.RestoreOneDLutNative())
                {
                    ColorPipelineBackup.ClearOneDLutActive();
                    _oneDLutActive = false;
                }
                else
                {
                    AppLog.Error("1D LUT restore failed on exit");
                }
            }

            _applied = false;

            if (_lutActive || ColorPipelineBackup.Exists)
                RestoreLutLocked();
            else if (_profileCaptured || ColorPipelineBackup.HasProfileBackup)
                RestoreProfileLocked();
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
                if (DisplayColorProfile.CurrentSource() != PanelColorSource.FactoryIcc)
                    DisplayColorProfile.InvalidateCache();
                SyncLocked("display change", force: true);
                SyncLutLocked("display change", force: true);
                // The LUT may have just been applied or dropped, which decides whether the
                // six-hour boundary is still a reason to wake.
                ArmLocked();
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

        var notifyScheduleBoundary = false;
        try
        {
            lock (_gate)
            {
                if (_disposed)
                    return;

                try
                {
                    notifyScheduleBoundary = TickLocked();
                }
                finally
                {
                    // Re-armed even when the work threw: a timer that is never re-armed would
                    // silently stop following the schedule until the next restart.
                    if (!_disposed)
                        ArmLocked();
                }
            }
            if (notifyScheduleBoundary && !_disposed)
                ScheduleBoundaryChanged?.Invoke();
        }
        catch (Exception exception)
        {
            AppLog.Error("Eye care schedule tick failed", exception);
        }
    }

    private bool TickLocked()
    {
        // The e-book matrices change every six hours, so the LUT is rebuilt when the
        // block of the day changes even though nothing was clicked.
        if (HardwareSettings.EyeCareColorMode == EyeCareColorMode.Ebook && _lutActive)
        {
            var block = DateTime.Now.Hour / 6;
            if (block != _lutHourBlock)
                ApplyLutLocked("hour block");
        }

        // Outside a schedule there is nothing that changes on its own, so the timer
        // does not touch the driver at all.
        if (!HardwareSettings.EyeCareEnabled || !HardwareSettings.EyeCareScheduleEnabled)
            return false;

        SyncLocked("schedule");
        return true;
    }

    /// <summary>
    /// Arms the timer for the next moment something changes by itself. The fixed half-minute
    /// tick woke the process 2,880 times a day to find nothing to do; the only boundaries are
    /// a whole hour for the schedule and every six hours for the e-book block.
    /// </summary>
    private void ArmLocked()
    {
        if (_disposed)
            return;

        var now = DateTime.Now;
        if (NextChangeLocked(now) is not { } next)
        {
            _timer.Change(Timeout.Infinite, Timeout.Infinite);
            return;
        }

        // Half a second past the boundary: a timer that fires on the microsecond before it
        // would take the old hour and arm for the same moment again.
        var delay = (int)Math.Max(MinimumTimerDelayMilliseconds, (next - now).TotalMilliseconds + 500);
        _timer.Change(delay, Timeout.Infinite);
    }

    private DateTime? NextChangeLocked(DateTime now)
    {
        DateTime? next = null;
        if (HardwareSettings.EyeCareColorMode == EyeCareColorMode.Ebook && _lutActive)
            next = now.Date.AddHours((now.Hour / 6 + 1) * 6);

        // Equal hours mean "all day": the schedule never flips, so it is not a reason to wake.
        if (HardwareSettings.EyeCareEnabled
            && HardwareSettings.EyeCareScheduleEnabled
            && HardwareSettings.EyeCareOnHour != HardwareSettings.EyeCareOffHour)
        {
            var hour = new DateTime(now.Year, now.Month, now.Day, now.Hour, 0, 0).AddHours(1);
            if (next is not { } candidate || hour < candidate)
                next = hour;
        }

        return next;
    }

    // ---- 1D tone pipeline (eye comfort + comfort display) ------------------

    /// <summary>
    /// Brings eye comfort and comfort display in line with the settings. On Intel GPUs with a
    /// 3-channel 1D LUT B block, both are composed into that block (matching HONOR PC Manager so
    /// 3D-LUT colour spaces remain untouched). On other GPUs, eye comfort falls back to the
    /// legacy GDI gamma ramp.
    /// </summary>
    private EyeCareOutcome SyncLocked(string reason, bool force = false)
    {
        if (_disposed)
            return new EyeCareOutcome(false, null);

        var wantEyeCare = WantsEffect(DateTime.Now);
        var wantComfort = HardwareSettings.EyeCareColorMode == EyeCareColorMode.Comfort;
        var temperature = HardwareSettings.EyeCareTemperature;

        if (PixelTransformation.IsOneDLutAvailable())
        {
            if (_gammaApplied)
            {
                if (!GammaRamp.Restore())
                {
                    _gammaError = GammaRestoreFailureMessage();
                    return new EyeCareOutcome(false, _gammaError);
                }
                _gammaApplied = false;
            }
            if (_adlApplied || AmdAdlWhitePoint.HasPendingOriginals)
            {
                if (!RestoreAmdAdlLocked("backend switch"))
                {
                    _gammaError = AmdAdlRestoreFailureMessage();
                    return new EyeCareOutcome(false, _gammaError);
                }
                _gammaError = null;
            }
            return SyncOneDLutLocked(reason, force, wantEyeCare, temperature, wantComfort);
        }

        if (_oneDLutActive)
        {
            if (!PixelTransformation.RestoreOneDLutNative())
            {
                _gammaError = OneDLutRestoreFailureMessage();
                return new EyeCareOutcome(false, _gammaError);
            }
            ColorPipelineBackup.ClearOneDLutActive();
            _oneDLutActive = false;
            _oneDLutEyeCare = false;
            _oneDLutComfort = false;
        }

        if (AmdAdlWhitePoint.IsAvailable())
        {
            if (_gammaApplied)
            {
                if (!GammaRamp.Restore())
                {
                    _gammaError = GammaRestoreFailureMessage();
                    return new EyeCareOutcome(false, _gammaError);
                }
                _gammaApplied = false;
            }
            return SyncAmdAdlLocked(reason, force, wantEyeCare, temperature);
        }

        if (_adlApplied || AmdAdlWhitePoint.HasPendingOriginals)
        {
            if (!RestoreAmdAdlLocked("backend switch"))
            {
                _gammaError = AmdAdlRestoreFailureMessage();
                return new EyeCareOutcome(false, _gammaError);
            }
            _gammaError = null;
        }

        if (!force && _gammaError is null && wantEyeCare == _gammaApplied)
            return new EyeCareOutcome(_gammaApplied, _gammaError);

        if (wantEyeCare)
            return ApplyGammaLocked(reason);

        if (!_gammaApplied)
            return new EyeCareOutcome(false, _gammaError);

        if (!GammaRamp.Restore())
        {
            _gammaError = GammaRestoreFailureMessage();
            AppLog.Error($"Eye care restore failed ({reason})");
            return new EyeCareOutcome(false, _gammaError);
        }
        _gammaApplied = false;
        _applied = false;
        _gammaError = null;
        AppLog.Info($"Eye care restored ({reason})");
        return new EyeCareOutcome(false, null);
    }

    private static string GammaRestoreFailureMessage() => L.T(
        "Не удалось вернуть исходную цветопередачу.",
        "Could not restore the original display gamma.",
        "无法恢复原来的屏幕色温。");

    private static string OneDLutRestoreFailureMessage() => L.T(
        "Не удалось вернуть исходный тон экрана.",
        "Could not restore the original display tone.",
        "无法恢复原来的屏幕色调。");

    private EyeCareOutcome SyncOneDLutLocked(
        string reason, bool force, bool wantEyeCare, EyeCareTemperature temperature, bool wantComfort)
    {
        if (!wantEyeCare && !wantComfort)
        {
            if (!_oneDLutActive)
            {
                if (ColorPipelineBackup.HasOneDLutBackup && PixelTransformation.RestoreOneDLutNative())
                    ColorPipelineBackup.ClearOneDLutActive();
                _applied = false;
                return new EyeCareOutcome(false, _gammaError);
            }

            if (!PixelTransformation.RestoreOneDLutNative())
            {
                _gammaError = OneDLutRestoreFailureMessage();
                AppLog.Error($"1D tone pipeline restore failed ({reason})");
                return new EyeCareOutcome(false, _gammaError);
            }
            ColorPipelineBackup.ClearOneDLutActive();
            _oneDLutActive = false;
            _oneDLutEyeCare = false;
            _oneDLutComfort = false;
            _applied = false;
            _gammaError = null;
            AppLog.Info($"1D tone pipeline restored ({reason})");
            return new EyeCareOutcome(false, null);
        }

        if (!force
            && _oneDLutActive
            && _gammaError is null
            && _oneDLutEyeCare == wantEyeCare
            && _oneDLutTemperature == temperature
            && _oneDLutComfort == wantComfort
            && (!wantEyeCare || _applied))
            return new EyeCareOutcome(true, null);

        ColorPipelineBackup.MarkOneDLutActive();
        var result = PixelTransformation.ApplyOneDLut(
            x => ColorModeController.EvaluateOneDLut(x, wantEyeCare, temperature, wantComfort));
        if (result.Outcome == PixelTransformationOutcome.Applied)
        {
            _oneDLutActive = true;
            _oneDLutEyeCare = wantEyeCare;
            _oneDLutTemperature = temperature;
            _oneDLutComfort = wantComfort;
            _applied = wantEyeCare;
            _gammaError = null;
            AppLog.Info(
                $"1D tone pipeline applied ({reason}): eyeCare={wantEyeCare}/{temperature}, comfort={wantComfort}, error {result.Error:0.000000}");
            return new EyeCareOutcome(true, null);
        }

        _applied = false;
        _oneDLutActive = false;
        _oneDLutEyeCare = false;
        _oneDLutComfort = false;
        _gammaError = result.Outcome switch
        {
            PixelTransformationOutcome.Unavailable => L.T(
                "Этот экран не поддерживает настройку оттенка на данной видеокарте.",
                "This display does not support screen tint adjustments on this graphics card.",
                "当前屏幕或显卡不支持此项护眼调节。"),
            PixelTransformationOutcome.Rejected => L.T(
                "Драйвер не применил настройку оттенка экрана.",
                "The driver did not apply the screen tint setting.",
                "驱动未能应用屏幕色调调节。"),
            _ => L.T(
                "Включён HDR или автоматическое управление цветом, режим временно не применяется.",
                "HDR or automatic colour management is on, so this mode cannot take effect.",
                "已开启 HDR 或自动色彩管理，护眼与舒视显示暂不生效。")
        };
        AppLog.Error($"1D tone pipeline was not applied ({reason}): {_gammaError}");
        return new EyeCareOutcome(false, _gammaError);
    }

    private bool RestoreAmdAdlLocked(string reason)
    {
        if (AmdAdlWhitePoint.Restore())
        {
            _adlApplied = false;
            _applied = false;
            AppLog.Info($"Eye care AMD ADL white point restored ({reason})");
            return true;
        }

        // Keep the applied flag set so disabling eye care or exiting retries restoration.
        _adlApplied = true;
        _applied = false;
        AppLog.Error($"Eye care AMD ADL white point restore failed ({reason}); keeping active state for retry");
        return false;
    }

    private static string AmdAdlRestoreFailureMessage() => L.T(
        "Не удалось восстановить исходную цветовую температуру экрана.",
        "Could not restore the original display white point.",
        "无法恢复原来的屏幕色温。");

    internal static bool CanReuseAmdAdlState(
        bool force,
        bool adlApplied,
        bool applied,
        string? gammaError,
        EyeCareTemperature savedTemperature,
        EyeCareTemperature temperature)
        => !force
            && adlApplied
            && applied
            && gammaError is null
            && savedTemperature == temperature;

    private EyeCareOutcome SyncAmdAdlLocked(string reason, bool force, bool wantEyeCare, EyeCareTemperature temperature)
    {
        if (!wantEyeCare)
        {
            if (!_adlApplied && !AmdAdlWhitePoint.HasPendingOriginals)
            {
                _applied = false;
                return new EyeCareOutcome(false, _gammaError);
            }

            if (RestoreAmdAdlLocked(reason))
            {
                _applied = false;
                _gammaError = null;
                return new EyeCareOutcome(false, null);
            }

            _gammaError = AmdAdlRestoreFailureMessage();
            return new EyeCareOutcome(false, _gammaError);
        }

        if (CanReuseAmdAdlState(force, _adlApplied, _applied, _gammaError, _adlTemperature, temperature))
            return new EyeCareOutcome(true, null);

        var result = AmdAdlWhitePoint.Apply(temperature);
        if (result.Outcome == AmdAdlOutcome.Applied)
        {
            _adlApplied = true;
            _adlTemperature = temperature;
            _applied = true;
            _gammaError = null;
            AppLog.Info($"Eye care AMD ADL white point applied ({reason}): {temperature}, displays: {result.Displays}");
            return new EyeCareOutcome(true, null);
        }

        var restoreFailed = false;
        if (result.Outcome == AmdAdlOutcome.HdrActive && (_adlApplied || AmdAdlWhitePoint.HasPendingOriginals))
            restoreFailed = !RestoreAmdAdlLocked("HDR active");

        // Keep the applied state when a write may still be active or backed up so disabling
        // eye care or exiting retries restoration instead of silently dropping it.
        _applied = false;
        if (AmdAdlWhitePoint.HasPendingOriginals)
            _adlApplied = true;

        if (restoreFailed)
        {
            _gammaError = AmdAdlRestoreFailureMessage();
            AppLog.Error($"Eye care AMD ADL white point restore failed while HDR active ({reason})");
            return new EyeCareOutcome(false, _gammaError);
        }

        _gammaError = result.Outcome switch
        {
            AmdAdlOutcome.HdrActive => L.T(
                "Включён HDR или автоматическое управление цветом, защита зрения не применяется.",
                "HDR or automatic colour management is on, so eye comfort has no effect.",
                "已开启 HDR 或自动色彩管理，护眼暂不生效。"),
            AmdAdlOutcome.NoDisplay => L.T(
                "Экран не найден.",
                "No display was found.",
                "未找到可用的显示器。"),
            AmdAdlOutcome.Failed => L.T(
                "Не удалось применить настройку оттенка экрана.",
                "Could not apply the screen tint adjustment.",
                "无法应用屏幕护眼调节。"),
            _ => L.T(
                "Этот экран не поддерживает настройку оттенка на данной видеокарте.",
                "This display does not support screen tint adjustments on this graphics card.",
                "当前屏幕或显卡不支持此项护眼调节。")
        };
        AppLog.Error($"Eye care AMD ADL white point was not applied ({reason}): {_gammaError}");
        return new EyeCareOutcome(false, _gammaError);
    }

    internal static string DescribeGammaFailure(GammaRampOutcome outcome) => outcome switch
    {
        GammaRampOutcome.NoDisplay => L.T(
            "Экран не найден.",
            "No display was found.",
            "未找到可用的显示器。"),
        GammaRampOutcome.WriteFailed => L.T(
            "Не удалось применить регулировку цвета экрана.",
            "Could not apply the display colour adjustment.",
            "无法应用屏幕护眼调节。"),
        _ => L.T(
            "Включён HDR или автоматическое управление цветом, защита зрения не применяется.",
            "HDR or automatic colour management is on, so eye comfort has no effect.",
            "已开启 HDR 或自动色彩管理，护眼暂不生效。")
    };

    private EyeCareOutcome ApplyGammaLocked(string reason)
    {
        var result = EyeCareController.Apply(HardwareSettings.EyeCareTemperature);
        if (result.Outcome == GammaRampOutcome.Applied)
        {
            _gammaApplied = true;
            _applied = true;
            _gammaError = null;
            AppLog.Info($"Eye care applied ({reason}), displays: {result.Displays}");
            return new EyeCareOutcome(true, null);
        }

        _gammaApplied = GammaRamp.HasPendingOriginals;
        _applied = false;
        _gammaError = DescribeGammaFailure(result.Outcome);
        AppLog.Error($"Eye care was not applied ({reason}): {_gammaError}");
        return new EyeCareOutcome(false, _gammaError);
    }

    private bool HasPendingToneState
        => _adlApplied || _gammaApplied || _oneDLutActive
            || AmdAdlWhitePoint.HasPendingOriginals || GammaRamp.HasPendingOriginals;

    private static bool WantsEffect(DateTime now) =>
        HardwareSettings.EyeCareEnabled
        && (!HardwareSettings.EyeCareScheduleEnabled
            || EyeCareSchedule.IsActive(now, HardwareSettings.EyeCareOnHour, HardwareSettings.EyeCareOffHour));

    // ---- 3D colour pipeline (colour space + e-book) ------------------------

    private static bool WantsLut =>
        HardwareSettings.EyeCareColorSpace != EyeCareColorSpace.Native
        || HardwareSettings.EyeCareColorMode != EyeCareColorMode.Off;

    /// <summary>
    /// Brings the 3D LUT block in line with the settings: writes the table for the requested gamut
    /// and display mode (e-book or comfort desaturation), restores native when neither is wanted,
    /// and does nothing when the block already holds exactly that. <paramref name="force"/> skips
    /// the last step for a resume or a display change, where the driver has dropped the block
    /// without any setting changing.
    /// </summary>
    private EyeCareOutcome SyncLutLocked(string reason, bool force = false)
    {
        if (_disposed)
            return new EyeCareOutcome(false, null);

        if (!WantsLut)
        {
            if (_lutActive || ColorPipelineBackup.Exists)
                return RestoreLutLocked();
            if (!RestoreProfileLocked())
                return ProfileRestoreErrorLocked();
            _lutError = null;
            return new EyeCareOutcome(false, null);
        }

        var wantMode = HardwareSettings.EyeCareColorMode;
        if (!force
            && _lutActive
            && _lutSpace == HardwareSettings.EyeCareColorSpace
            && _lutMode == wantMode)
        {
            _lutError = null;
            return new EyeCareOutcome(true, null);
        }

        return ApplyLutLocked(reason);
    }

    private EyeCareOutcome ApplyLutLocked(string reason)
    {
        var space = HardwareSettings.EyeCareColorSpace;
        var mode = HardwareSettings.EyeCareColorMode;
        var hour = DateTime.Now.Hour;

        if (!ColorPipelineBackup.Capture())
        {
            _lutError = L.T("Не удалось сохранить исходные цвета.",
                "Could not save the original colours.", "无法备份原始色彩。");
            return new EyeCareOutcome(false, _lutError);
        }
        var result = PixelTransformation.Apply(ColorModeController.Build(space, mode, hour));
        if (result.Outcome != PixelTransformationOutcome.Applied)
        {
            // A failed driver readback invalidates the cached mode. The disk backup
            // remains responsible for recovery even when the active state is unknown.
            _lutActive = false;
            _lutHourBlock = -1;
            _lutError = result.Outcome == PixelTransformationOutcome.Unavailable
                ? L.T(
                    "Этот экран не поддерживает цветовые режимы на данной видеокарте.",
                    "This display does not support colour modes on this graphics card.",
                    "当前屏幕或显卡不支持色彩模式。")
                : L.T(
                    "Драйвер не применил цветовой режим.",
                    "The driver did not apply the colour mode.",
                    "驱动未能应用色彩模式。");
            AppLog.Error($"Colour pipeline was not applied ({reason}): {_lutError}");
            return new EyeCareOutcome(false, _lutError);
        }

        _lutActive = true;
        _lutSpace = space;
        _lutMode = mode;
        _lutHourBlock = hour / 6;
        _lutError = null;
        ApplyProfileLocked(space);
        AppLog.Info($"Colour pipeline applied ({reason}): {space}/{mode}, error {result.Error:0.000000}");
        return new EyeCareOutcome(true, null);
    }

    private EyeCareOutcome RestoreLutLocked()
    {
        var restored = ColorPipelineBackup.Exists
            ? ColorPipelineBackup.Restore()
            : PixelTransformation.RestoreNative();
        if (!restored)
        {
            // DI-E4: retain _lutActive and the ICC backup so closing, display changes, and exit
            // retry restoring both together instead of putting native ICC over an active 3D LUT.
            _lutError = L.T(
                "Не удалось вернуть исходный цветовой профиль.",
                "The original colour profile could not be restored.",
                "无法恢复原来的色彩配置。");
            AppLog.Error("Colour pipeline could not be restored");
            return new EyeCareOutcome(false, _lutError);
        }

        _lutActive = false;
        _lutHourBlock = -1;
        if (!RestoreProfileLocked())
            return ProfileRestoreErrorLocked();
        _lutError = null;
        AppLog.Info("Colour pipeline restored");
        return new EyeCareOutcome(false, null);
    }

    /// <summary>
    /// Keeps the Windows colour profile in step with the LUT: a colour-managed application
    /// reads that association to know what the screen is doing. The original association is
    /// remembered once and put back when the pipeline goes back to native.
    /// </summary>
    private void ApplyProfileLocked(EyeCareColorSpace space)
    {
        var name = ColorModeController.ProfileName(space);
        if (!DisplayColorProfile.IsProfileInstalled(name))
        {
            // The LUT is what changes the picture; the profile only tells colour-managed
            // software what the screen is doing. Missing it downgrades, it does not fail.
            AppLog.Error($"Colour profile {name} is not installed; the screen colour stays unmanaged");
            return;
        }

        if (!_profileCaptured)
        {
            if (ColorPipelineBackup.HasProfileBackup)
            {
                if (!ColorPipelineBackup.TryReadProfileBackup(out _previousProfile))
                    return;
            }
            else
            {
                _previousProfile = DisplayColorProfile.GetAssociated();
            }
            // A missing name can also mean the query failed. Never replace an association
            // that we cannot put back, including a legacy empty backup.
            if (string.IsNullOrWhiteSpace(_previousProfile))
            {
                AppLog.Info("Skipping ICC change because the previous profile is unknown or unassigned");
                return;
            }
            if (!File.Exists(_previousProfile))
            {
                AppLog.Info("Skipping ICC change because the saved previous profile file is missing");
                return;
            }
            ColorPipelineBackup.CaptureProfile(_previousProfile);
            if (!ColorPipelineBackup.TryReadProfileBackup(out var saved)
                || !string.Equals(saved, _previousProfile, StringComparison.OrdinalIgnoreCase))
                return;
            _profileCaptured = true;
        }

        if (!DisplayColorProfile.TryAssociate(name))
            AppLog.Error($"Could not associate the colour profile {name}");
    }

    private EyeCareOutcome ProfileRestoreErrorLocked()
    {
        _lutError = L.T("Не удалось восстановить цветовой профиль Windows.",
            "Could not restore the Windows colour profile.", "无法恢复 Windows 色彩配置。");
        return new EyeCareOutcome(false, _lutError);
    }

    private bool RestoreProfileLocked()
    {
        if (!_profileCaptured && !ColorPipelineBackup.HasProfileBackup)
            return true;
        string? previous;
        if (_profileCaptured)
        {
            previous = _previousProfile;
        }
        else if (!ColorPipelineBackup.TryReadProfileBackup(out previous))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(previous))
        {
            // Legacy builds wrote an empty file when Windows had no associated ICC.
            // There is no association to restore; keep the marker so a later Apply does
            // not mistake our own mode profile for the original one.
            _profileCaptured = false;
            _previousProfile = null;
            return true;
        }
        if (!File.Exists(previous))
        {
            AppLog.Info($"Previous colour profile {previous} no longer exists; forgetting its backup");
            _profileCaptured = false;
            _previousProfile = null;
            ColorPipelineBackup.ForgetProfileBackup();
            return !ColorPipelineBackup.HasProfileBackup;
        }
        if (!DisplayColorProfile.TryAssociate(previous))
        {
            AppLog.Error($"Could not restore previous colour profile {previous}; keeping backup");
            return false;
        }
        _profileCaptured = false;
        _previousProfile = null;
        ColorPipelineBackup.ForgetProfileBackup();
        return !ColorPipelineBackup.HasProfileBackup;
    }
}
