namespace HonorMagicBookHelper;

/// <summary>
/// Shared touchpad and touchscreen apply cores for the touchpad page and overview tiles.
/// </summary>
internal static class TouchpadApplyService
{
    private static readonly SemaphoreSlim _touchpadGate = new(1, 1);

    internal static (HardwareApplyOutcome Outcome, string? Error) SavePreference(Action save)
    {
        try
        {
            save();
            return (HardwareApplyOutcome.Applied, null);
        }
        catch (Exception error)
        {
            AppLog.Error("Touchpad firmware accepted the setting but persistence failed", error);
            return (HardwareApplyOutcome.Applied, L.T("Применено, но настройка не сохранена.",
                "Applied, but the setting could not be saved.", "已应用，但未能保存设置。"));
        }
    }

    internal static async Task<bool> ReplayAsync(Func<bool> current)
    {
        await _touchpadGate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                if (!current() || !TouchpadVendorLink.IsSupported())
                    return false;
                return TouchpadPressureController.Reapply() & TouchpadHapticsController.Reapply()
                    & TouchpadGesturesController.Reapply();
            }).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            AppLog.Error("Touchpad replay failed", error);
            return false;
        }
        finally { _touchpadGate.Release(); }
    }

    private static (HardwareApplyOutcome Outcome, string? Error) BusyResult()
        => (HardwareApplyOutcome.Busy, L.T(
            "Предыдущее изменение тачпада ещё применяется",
            "The previous touchpad change is still applying",
            "上一项触控设置仍在应用中"));

    internal static async Task<(HardwareApplyOutcome Outcome, string? Error)> ApplyPressureAsync(TouchpadPressureSensitivity level)
    {
        if (!await _touchpadGate.WaitAsync(0))
            return BusyResult();

        try
        {
            try
            {
                await Task.Run(() => TouchpadPressureController.SetLevel(level));
                return SavePreference(() => HardwareSettings.TouchpadPressure = level);
            }
            catch (Exception ex)
            {
                AppLog.Error("Touchpad pressure apply failed", ex);
                return (HardwareApplyOutcome.Failed, ex.Message);
            }
        }
        finally
        {
            _touchpadGate.Release();
        }
    }

    internal static async Task<(HardwareApplyOutcome Outcome, string? Error)> ApplyHapticsAsync(TouchpadHapticsLevel level)
    {
        if (!await _touchpadGate.WaitAsync(0))
            return BusyResult();

        try
        {
            try
            {
                await Task.Run(() => TouchpadHapticsController.SetLevel(level));
                return SavePreference(() => HardwareSettings.TouchpadHaptics = level);
            }
            catch (Exception ex)
            {
                AppLog.Error("Touchpad haptics apply failed", ex);
                return (HardwareApplyOutcome.Failed, ex.Message);
            }
        }
        finally
        {
            _touchpadGate.Release();
        }
    }

    internal static async Task<(HardwareApplyOutcome Outcome, string? Error)> ApplyGestureAsync(TouchpadEdgeGesture gesture, bool enabled)
    {
        if (!await _touchpadGate.WaitAsync(0))
            return BusyResult();

        try
        {
            try
            {
                await Task.Run(() => TouchpadGesturesController.SetEnabled(gesture, enabled));
                return SavePreference(() => HardwareSettings.SetTouchpadEdgeGesture(gesture, enabled));
            }
            catch (Exception ex)
            {
                AppLog.Error("Touchpad gesture apply failed", ex);
                return (HardwareApplyOutcome.Failed, ex.Message);
            }
        }
        finally
        {
            _touchpadGate.Release();
        }
    }

    internal static async Task<(HardwareApplyOutcome Outcome, string? Error)> ApplyTouchscreenOffAsync(bool off)
    {
        if (!await _touchpadGate.WaitAsync(0))
            return BusyResult();

        try
        {
            try
            {
                return await HardwareCommand.ApplyInlineAsync(
                    () => PrivilegedHardware.TryRunTouchscreenTaskAsync(off),
                    "--set-touchscreen-off",
                    off.ToString());
            }
            catch (Exception ex)
            {
                AppLog.Error("Touchscreen apply failed", ex);
                return (HardwareApplyOutcome.Failed, ex.Message);
            }
        }
        finally
        {
            _touchpadGate.Release();
        }
    }
}
