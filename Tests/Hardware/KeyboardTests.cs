namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static void VerifyWinKeyHookFilter()
    {
        var filter = new WinKeyHookFilter();

        // Normal mode: LWin passes through without masking; Ctrl+Win toggles once on release.
        var downNormal = filter.ProcessKey(WinKeyLockMode.Normal, true, WinKeyHookFilter.VkLWin, true, false, false, 0, false, false, false, false);
        Assert(!downNormal.Suppress && !downNormal.EmitMaskKeyBeforePassThrough, "Normal LWin down");
        var upNormal = filter.ProcessKey(WinKeyLockMode.Normal, true, WinKeyHookFilter.VkLWin, false, true, false, 0, false, false, false, false);
        Assert(!upNormal.Suppress && !upNormal.ToggleLockMode, "Normal LWin up");

        // BlockAll: LWin down/up suppressed, own injected mask passes through.
        filter.Reset();
        var mask = filter.ProcessKey(WinKeyLockMode.BlockAll, true, WinKeyHookFilter.VkMask, true, false, true, WinKeyHookFilter.OwnExtraInfo, false, false, false, false);
        Assert(!mask.Suppress, "Own injected mask key must pass through");
        var blockDown = filter.ProcessKey(WinKeyLockMode.BlockAll, true, WinKeyHookFilter.VkLWin, true, false, false, 0, false, false, false, false);
        Assert(blockDown.Suppress, "BlockAll suppresses LWin down");
        var blockUp = filter.ProcessKey(WinKeyLockMode.BlockAll, true, WinKeyHookFilter.VkLWin, false, true, false, 0, false, false, false, false);
        Assert(blockUp.Suppress, "BlockAll suppresses matching LWin up");

        // BlockStandalone: Win+E leaves mask off; standalone Win emits mask before Win up.
        filter.Reset();
        _ = filter.ProcessKey(WinKeyLockMode.BlockStandalone, false, WinKeyHookFilter.VkLWin, true, false, false, 0, false, false, false, false);
        var aloneUp = filter.ProcessKey(WinKeyLockMode.BlockStandalone, false, WinKeyHookFilter.VkLWin, false, true, false, 0, false, false, false, false);
        Assert(!aloneUp.Suppress && aloneUp.EmitMaskKeyBeforePassThrough, "Standalone LWin up emits mask key");

        _ = filter.ProcessKey(WinKeyLockMode.BlockStandalone, false, WinKeyHookFilter.VkLWin, true, false, false, 0, false, false, false, false);
        _ = filter.ProcessKey(WinKeyLockMode.BlockStandalone, false, 'E', true, false, false, 0, false, false, false, false);
        var comboUp = filter.ProcessKey(WinKeyLockMode.BlockStandalone, false, WinKeyHookFilter.VkLWin, false, true, false, 0, false, false, false, false);
        Assert(!comboUp.Suppress && !comboUp.EmitMaskKeyBeforePassThrough, "Win+E up must not mask");

        // Ctrl+Win shortcut triggers toggle; Ctrl+Win+Right does not.
        filter.Reset();
        _ = filter.ProcessKey(WinKeyLockMode.Normal, true, WinKeyHookFilter.VkLWin, true, false, false, 0, true, true, false, false);
        var ctrlWinUp = filter.ProcessKey(WinKeyLockMode.Normal, true, WinKeyHookFilter.VkLWin, false, true, false, 0, true, true, false, false);
        Assert(ctrlWinUp.ToggleLockMode, "Ctrl+Win toggles lock mode");

        filter.Reset();
        _ = filter.ProcessKey(WinKeyLockMode.Normal, true, WinKeyHookFilter.VkLWin, true, false, false, 0, true, true, false, false);
        _ = filter.ProcessKey(WinKeyLockMode.Normal, true, (int)Keys.Right, true, false, false, 0, true, true, false, false);
        var ctrlWinRightUp = filter.ProcessKey(WinKeyLockMode.Normal, true, WinKeyHookFilter.VkLWin, false, true, false, 0, true, true, false, false);
        Assert(!ctrlWinRightUp.ToggleLockMode, "Ctrl+Win+Right must not toggle");
    }

    private static void VerifyBacklightFallback()
    {
        AssertEqual(KeyboardBacklightController.FallbackForError(KeyboardBacklightLevel.Off, 1), ((byte)0x10, (byte)0), "Off fallback");
        AssertEqual(KeyboardBacklightController.FallbackForError(KeyboardBacklightLevel.Low, 1), ((byte)0x10, (byte)50), "Low fallback");
        AssertEqual(KeyboardBacklightController.FallbackForError(KeyboardBacklightLevel.High, 1), ((byte)0x10, (byte)100), "High fallback");
        Assert(KeyboardBacklightController.FallbackForError(KeyboardBacklightLevel.High, 2) is null, "Non-1 error code does not fallback");
        Assert(KeyboardBacklightController.FallbackForError(KeyboardBacklightLevel.Low, 0) is null, "Zero error code does not fallback");
    }

    private static void VerifyBacklightScheduleRecovery()
    {
        bool? persisted = null;
        var timerArmed = false;
        var rearmed = 0;
        HardwareApplyOutcome Change(
            bool? target, Func<Task<(HardwareApplyOutcome, string?)>> apply, Action? reconcile = null)
            => BacklightScheduleService.ApplyScheduleChangeWithTimerAsync(
                target, () => persisted == true, value => persisted = value, apply, reconcile ?? (() =>
                {
                    timerArmed = persisted == true;
                    rearmed++;
                })).GetAwaiter().GetResult().Outcome;

        static Task<(HardwareApplyOutcome, string?)> Result(HardwareApplyOutcome outcome)
            => Task.FromResult<(HardwareApplyOutcome, string?)>((outcome, null));

        AssertEqual(Change(true, () => Result(HardwareApplyOutcome.Applied)), HardwareApplyOutcome.Applied, "fresh install enables scheduling");
        Assert(persisted == true && timerArmed, "enabling persists the switch and arms the timer");

        // Model a previously saved enabled schedule after restart.
        timerArmed = false;
        try
        {
            Change(false, () => Task.FromException<(HardwareApplyOutcome, string?)>(new InvalidOperationException("simulated apply error")));
            throw new Exception("the schedule error should propagate");
        }
        catch (InvalidOperationException exception) when (exception.Message == "simulated apply error")
        {
        }
        Assert(persisted == true && timerArmed && rearmed == 2, "an exception restores the stored switch and timer");

        AssertEqual(Change(false, () => Result(HardwareApplyOutcome.Applied)), HardwareApplyOutcome.Applied, "disabling after rollback succeeds");
        Assert(persisted == false && !timerArmed, "disabling stops the timer");
        AssertEqual(Change(true, () => Result(HardwareApplyOutcome.Declined)), HardwareApplyOutcome.Declined, "declining re-enable preserves the outcome");
        Assert(persisted == false && !timerArmed, "a refused re-enable leaves the timer off");
        AssertEqual(Change(true, () => Result(HardwareApplyOutcome.Applied),
            () => throw new InvalidOperationException("simulated timer error")), HardwareApplyOutcome.Applied,
            "a timer error does not turn a confirmed write into a failed write");
        Assert(persisted == true, "a confirmed change is retained");

        persisted = false;
        AssertEqual(Change(null, () => Result(HardwareApplyOutcome.Applied)), HardwareApplyOutcome.Applied, "a parameter refresh keeps an external switch change");
        Assert(persisted == false && !timerArmed, "the timer follows the effective setting after an outside change");
        AssertEqual(Change(true, () => Result(HardwareApplyOutcome.Applied)), HardwareApplyOutcome.Applied, "a later retry can restore scheduling");
        Assert(persisted == true && timerArmed, "the timer can be re-armed after recovery");
    }
}
