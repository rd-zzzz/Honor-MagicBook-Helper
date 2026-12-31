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

    private static void VerifyModeTransitions()
    {
        // cross-mode Down/Repeat/Up sequences must keep OS Down and Up paired.
        var filter = new WinKeyHookFilter();
        var nDown = filter.ProcessKey(WinKeyLockMode.Normal, true, WinKeyHookFilter.VkLWin, true, false, false, 0, false, false, false, false);
        Assert(!nDown.Suppress, "Normal LWin down passes through");
        var bRepeat = filter.ProcessKey(WinKeyLockMode.BlockAll, true, WinKeyHookFilter.VkLWin, true, false, false, 0, false, false, false, true);
        Assert(bRepeat.Suppress, "BlockAll repeat after Normal down may be swallowed");
        var bUpAfterN = filter.ProcessKey(WinKeyLockMode.BlockAll, true, WinKeyHookFilter.VkLWin, false, true, false, 0, false, false, false, true);
        Assert(!bUpAfterN.Suppress, "KeyUp after Normal down must pass through under BlockAll");

        filter.Reset();
        var bDown = filter.ProcessKey(WinKeyLockMode.BlockAll, true, WinKeyHookFilter.VkRWin, true, false, false, 0, false, false, false, false);
        Assert(bDown.Suppress, "BlockAll RWin down suppressed");
        var nRepeat = filter.ProcessKey(WinKeyLockMode.Normal, true, WinKeyHookFilter.VkRWin, true, false, false, 0, false, false, false, true);
        Assert(nRepeat.Suppress, "Normal repeat after BlockAll down stays suppressed");
        var nUpAfterB = filter.ProcessKey(WinKeyLockMode.Normal, true, WinKeyHookFilter.VkRWin, false, true, false, 0, false, false, false, true);
        Assert(nUpAfterB.Suppress, "KeyUp after BlockAll down stays suppressed under Normal");

        // Ctrl+Win held in Normal, Ctrl lifted toggles to BlockAll, Win Up still releases + masks.
        filter.Reset();
        _ = filter.ProcessKey(WinKeyLockMode.Normal, true, WinKeyHookFilter.VkLWin, true, false, false, 0, true, false, false, false);
        var ctrlToggle = filter.ProcessKey(WinKeyLockMode.Normal, true, WinKeyHookFilter.VkLControl, false, true, false, 0, false, false, false, false);
        Assert(ctrlToggle.ToggleLockMode, "Ctrl release triggers toggle");
        var winUpAfterToggle = filter.ProcessKey(WinKeyLockMode.BlockAll, true, WinKeyHookFilter.VkLWin, false, true, false, 0, false, false, false, true);
        Assert(!winUpAfterToggle.Suppress && winUpAfterToggle.EmitMaskKeyBeforePassThrough,
            "Win Up after Ctrl+Win toggle to BlockAll releases and masks");
    }

    private static void VerifyScheduleEdges()
    {
        AssertEqual(PrivilegedHardware.ResolveElevationArgument(PrivilegedHardware.ScheduledBacklightArgument),
            PrivilegedHardware.ScheduledBacklightElevation, "Scheduled elevation preserves manual preferences");
        var hour = 8;
        var armed = 0;
        foreach (var result in new[] { HardwareApplyOutcome.Busy, HardwareApplyOutcome.Applied,
                     HardwareApplyOutcome.Declined, HardwareApplyOutcome.Failed, HardwareApplyOutcome.Applied })
        {
            var previous = hour;
            BacklightScheduleService.ChangeParameterCoreAsync(() => hour, v => hour = v, hour + 1,
                () => Task.FromResult((result, (string?)null)), () => armed = hour).GetAwaiter().GetResult();
            AssertEqual(hour, result == HardwareApplyOutcome.Applied ? previous + 1 : previous, "Schedule rollback");
            AssertEqual(armed, hour, "Timer follows committed schedule");
        }
        // all-day schedule (on == off) uses DateTime.MaxValue instead of next day's same hour.
        var sampleNow = new DateTime(2026, 12, 27, 10, 0, 0);
        AssertEqual(BacklightScheduleService.ComputeManualOverrideUntil(true, 18, 18, sampleNow),
            (DateTime?)DateTime.MaxValue, "all-day schedule keeps manual override indefinitely");
        AssertEqual(BacklightScheduleService.ComputeManualOverrideUntil(true, 18, 6, sampleNow),
            (DateTime?)new DateTime(2026, 12, 27, 18, 0, 0), "normal schedule expires at next boundary");
        AssertEqual(BacklightScheduleService.ComputeManualOverrideUntil(false, 18, 6, sampleNow),
            (DateTime?)null, "disabled schedule returns null");

        // Scheduled Off level is honored during startup restore checks (raw 0x02).
        Assert(!BacklightScheduleService.ShouldRestoreBacklightAtStartup(
            KeyboardBacklightLevel.Off, snapshotBacklightMode: 0x02, hasStoredTimeout: false),
            "Off schedule skips redundant write when firmware is already Off (0x02)");
        Assert(BacklightScheduleService.ShouldRestoreBacklightAtStartup(
            KeyboardBacklightLevel.Off, snapshotBacklightMode: 0x03, hasStoredTimeout: false),
            "Off schedule restores firmware from Low (0x03) to Off");
    }

    private static void VerifyScheduleFeedback()
    {
        // tray schedule outcome formatting distinguishes Busy, Declined, and Failed.
        var busyText = BacklightScheduleService.FormatMenuOutcome(HardwareApplyOutcome.Busy, null);
        var declinedText = BacklightScheduleService.FormatMenuOutcome(HardwareApplyOutcome.Declined, null);
        var failedText = BacklightScheduleService.FormatMenuOutcome(HardwareApplyOutcome.Failed, "exit 1");
        Assert(!string.IsNullOrWhiteSpace(busyText) && !string.IsNullOrWhiteSpace(declinedText) && failedText.Contains("exit 1"),
            "schedule menu outcomes produce distinct non-empty text");
        Assert(!string.Equals(busyText, declinedText, StringComparison.Ordinal)
            && !string.Equals(busyText, failedText, StringComparison.Ordinal),
            "Busy text differs from Declined and Failed");
    }

    private static void VerifyScheduleRecovery()
    {
        // a failed schedule toggle must drop any queued parameter/toggle pass instead of
        // reporting a green Applied result from the rolled-back state.
        Assert(!BacklightScheduleService.ShouldDiscardPendingApply(HardwareApplyOutcome.Applied),
            "applied schedule change keeps its pending continuation");
        foreach (var outcome in new[]
                 {
                     HardwareApplyOutcome.Busy,
                     HardwareApplyOutcome.Failed,
                     HardwareApplyOutcome.Declined
                 })
        {
            Assert(BacklightScheduleService.ShouldDiscardPendingApply(outcome),
                $"schedule outcome {outcome} discards queued work");
        }

        // reads started before a write cannot overwrite the committed scene, and an elevated
        // write updates the parent process cache/version.
        Assert(MicrophoneSceneController.CanCommitRead(7, 7), "same scene version commits a read");
        Assert(!MicrophoneSceneController.CanCommitRead(7, 8), "scene version changed drops the read");
        MicrophoneSceneController.CommitAppliedWrite(MicrophoneScene.Group);
        AssertEqual(MicrophoneSceneController.CachedScene, (MicrophoneScene?)MicrophoneScene.Group,
            "elevated write commits the parent scene cache");
    }

    private static void VerifyMuteIndicator()
    {
        // Mic mute LED epoch guard prevents stale updates from overwriting newer mute transitions.
        Assert(MicMuteService.ShouldApplyLedUpdate(capturedEpoch: 2, currentEpoch: 2, currentLedState: 0, targetMuted: true, force: false),
            "Matching epoch with changed mute state applies LED update");
        Assert(!MicMuteService.ShouldApplyLedUpdate(capturedEpoch: 2, currentEpoch: 2, currentLedState: 1, targetMuted: true, force: false),
            "Matching epoch with unchanged LED skips duplicate write");
        Assert(MicMuteService.ShouldApplyLedUpdate(capturedEpoch: 2, currentEpoch: 2, currentLedState: 1, targetMuted: true, force: true),
            "Matching epoch with force rewrites LED");
        Assert(!MicMuteService.ShouldApplyLedUpdate(capturedEpoch: 1, currentEpoch: 2, currentLedState: -1, targetMuted: true, force: false),
            "Stale epoch update is dropped");
        Assert(!MicMuteService.ShouldApplyLedUpdate(capturedEpoch: 1, currentEpoch: 2, currentLedState: 0, targetMuted: true, force: true),
            "Stale epoch update is dropped even when force is true");
        Assert(MicMuteService.IsStableEpochSnapshot(7, 7), "Equal epoch before/after mute read is stable");
        Assert(!MicMuteService.IsStableEpochSnapshot(7, 8), "Epoch advancing during mute read is rejected");
        AssertEqual(MicMuteService.EvaluateLedUpdate(capturedEpoch: 2, currentEpoch: 2, currentLedState: 0, targetMuted: true, force: false),
            MicLedUpdateDecision.Apply, "Matching epoch and changed state applies");
        AssertEqual(MicMuteService.EvaluateLedUpdate(capturedEpoch: 2, currentEpoch: 2, currentLedState: 1, targetMuted: true, force: false),
            MicLedUpdateDecision.AlreadyCurrent, "Matching epoch and same state is already current");
        AssertEqual(MicMuteService.EvaluateLedUpdate(capturedEpoch: 1, currentEpoch: 2, currentLedState: 1, targetMuted: true, force: true),
            MicLedUpdateDecision.Superseded, "Stale epoch reports supersession");
        Assert(!MicMuteService.ShouldReportToggle(MicLedUpdateDecision.Superseded),
            "Superseded toggle suppresses stale notification");
        Assert(MicMuteService.ShouldReportToggle(MicLedUpdateDecision.Apply)
            && MicMuteService.ShouldReportToggle(MicLedUpdateDecision.AlreadyCurrent),
            "Applied and already-current toggles still notify");
    }

    private static void VerifyFirmwareEvents()
    {
        AssertEqual(HotkeyBindings.Default(HotkeyKey.F10), HotkeyAction.ControlPanel, "F10 defaults to ControlPanel");
        AssertEqual(HotkeyBindings.Default(HotkeyKey.Yoyo), HotkeyAction.ControlPanel, "YOYO defaults to ControlPanel");

        static void Check(bool enabled, PowerModeEventService.HotkeyEventAction expected, params uint[] codes)
        {
            foreach (var code in codes)
                AssertEqual(PowerModeEventService.ClassifyEvent(code, enabled), expected,
                    $"event 0x{code:X}, hotkeys enabled={enabled}");
        }

        Check(true, PowerModeEventService.HotkeyEventAction.Handle, 0x287, 0x2B2, 0x2C0);
        Check(false, PowerModeEventService.HotkeyEventAction.Ignore, 0x287, 0x28A, 0x28B, 0x2A7, 0x2A3, 0x2C0);
        Check(false, PowerModeEventService.HotkeyEventAction.SyncOnly,
            0x2B2, 0x2A5, 0x2A6, 0x2B4, 0x296, 0x293, 0x2C2, 0x2E0, 0x2E1, 0x2E2, 0x2E3, 0x2E5, 0x2E8);
        Check(true, PowerModeEventService.HotkeyEventAction.SyncOnly, 0x2A5, 0x2A6, 0x2A8, 0x2B4);

        foreach (var diagCode in new uint[]
        {
            0x297, 0x298, 0x299, 0x29A, 0x29B, 0x29C, 0x29D, 0x29E, 0x29F,
            0x2A9, 0x2AA, 0x2E9, 0x279, 0x27A, 0x27B, 0x27C
        })
        {
            Assert(!string.IsNullOrWhiteSpace(PowerModeEventService.DescribeDiagnosticEvent(diagCode)),
                $"Diagnostic event 0x{diagCode:X} has semantic label");
            AssertEqual(PowerModeEventService.ClassifyEvent(diagCode, true), PowerModeEventService.HotkeyEventAction.SyncOnly,
                $"Diagnostic event 0x{diagCode:X} stays SyncOnly when hotkeys enabled");
            AssertEqual(PowerModeEventService.ClassifyEvent(diagCode, false), PowerModeEventService.HotkeyEventAction.SyncOnly,
                $"Diagnostic event 0x{diagCode:X} stays SyncOnly when hotkeys disabled");
            Assert(PowerModeEventService.TryMapChargerEvent(diagCode) is null,
                $"Diagnostic event 0x{diagCode:X} is log-only and not mapped to charger alert");
        }
        Assert(PowerModeEventService.DescribeDiagnosticEvent(0x2FF) is null, "Unknown code 0x2FF has no diagnostic label");
        AssertEqual(PowerModeEventService.ClassifyEvent(0x2FF, false), PowerModeEventService.HotkeyEventAction.Ignore, "Unknown code 0x2FF ignored when hotkeys disabled");
        AssertEqual(PowerModeEventService.TryMapChargerEvent(0x296), ChargerEventKind.WeakCharger, "0x296 maps to WeakCharger");
        Assert(PowerModeEventService.TryMapChargerEvent(0x293) is null, "0x293 is log-only due to KEY_KBDILLUMTOGGLE/ALS collision");
        AssertEqual(PowerModeEventService.TryMapChargerEvent(0x2C2), ChargerEventKind.ThunderboltPowerError, "0x2C2 maps to ThunderboltPowerError");
        Assert(PowerModeEventService.TryMapChargerEvent(0x2A5) is null, "0x2A5 is not a charger event");
        Assert(PowerModeEventService.TryMapChargerEvent(0x2A6) is null, "0x2A6 is not a charger event");
        Assert(PowerModeEventService.TryMapChargerEvent(0x2B4) is null, "0x2B4 is not a charger event");
        Assert(PowerModeEventService.TryMapChargerEvent(0x2A7) is null, "0x2A7 is not a charger event");
    }
}
