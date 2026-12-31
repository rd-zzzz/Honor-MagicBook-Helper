using System;
using System.Threading.Tasks;

namespace HonorMagicBookHelper;

/// <summary>
/// Shared keyboard backlight and Fn lock apply cores for the keyboard page and overview tiles.
/// </summary>
internal static class KeyboardApplyService
{
    internal static async Task<(HardwareApplyOutcome Outcome, string? Error)> ApplyBacklightLevelAsync(
        KeyboardBacklightLevel level, BacklightScheduleService schedule)
        => await schedule.RunManualAsync(() => ApplyManualLevelAsync(level, schedule));

    private static async Task<(HardwareApplyOutcome Outcome, string? Error)> ApplyManualLevelAsync(
        KeyboardBacklightLevel level, BacklightScheduleService schedule)
    {
        try
        {
            var (outcome, error) = await HardwareCommand.ApplyInlineAsync(
                () => PrivilegedHardware.TryRunBacklightTaskAsync(level),
                "--set-keyboard-backlight",
                level.ToString());
            if (outcome == HardwareApplyOutcome.Applied)
            {
                // Otherwise the schedule would overwrite the person's choice at the next boundary.
                RunAppliedCallbackSafely(
                    () => schedule.CommitManualBacklight(level),
                    "Recording the manual backlight choice");
            }
            return (outcome, error);
        }
        catch (Exception ex)
        {
            AppLog.Error("Keyboard backlight apply failed", ex);
            return (HardwareApplyOutcome.Failed, ex.Message);
        }
    }

    internal static async Task<(HardwareApplyOutcome Outcome, string? Error)> ApplyFnLockAsync(
        FnLockMode mode, Action<FnLockMode> notifyApplied)
    {
        try
        {
            var (outcome, error) = await HardwareCommand.ApplyInlineAsync(
                () => PrivilegedHardware.TryRunFnLockTaskAsync(mode),
                "--set-fn-lock",
                mode.ToString());
            if (outcome == HardwareApplyOutcome.Applied)
            {
                RunAppliedCallbackSafely(
                    () =>
                    {
                        HardwareSettings.FnLock = mode;
                        HardwareSettings.PreferredFnLock = mode;
                    },
                    "Saving the Fn lock preference");
                RunAppliedCallbackSafely(() => notifyApplied(mode), "Showing the Fn lock result");
            }
            return (outcome, error);
        }
        catch (Exception ex)
        {
            AppLog.Error("Fn lock apply failed", ex);
            return (HardwareApplyOutcome.Failed, ex.Message);
        }
    }

    // The hardware already accepted the write; a registry or notification failure afterwards
    // must not turn the reported outcome into a failure and roll the UI back.
    private static void RunAppliedCallbackSafely(Action action, string description)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            AppLog.Error($"{description} failed after the hardware apply", ex);
        }
    }
}
