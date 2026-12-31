namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static void VerifyWakeCommandResults()
    {
        Assert(!PrivilegedHardware.ResolveMissingResult(Elevation.Recovery, withdrawn: true),
            "atomically withdrawn wake command can retry");
        Assert(!PrivilegedHardware.ResolveMissingResult(Elevation.Never, withdrawn: false),
            "ordinary silent reads retain their best-effort contract");
        foreach (var withdrawn in new[] { false, true })
        {
            try
            {
                PrivilegedHardware.ResolveMissingResult(Elevation.Interactive, withdrawn);
                Assert(false, "An ambiguous launch must stop interactive fallback");
            }
            catch (HardwareCommandUnconfirmedException error)
            {
                AssertEqual(error.Message, withdrawn ? PrivilegedHardware.NotPickedUpCommandMessage()
                    : PrivilegedHardware.UnconfirmedCommandMessage(), "Launch failure reflects slot ownership");
            }
        }
        foreach (var elevation in new[] { Elevation.Recovery, Elevation.AutomaticPower, Elevation.Interactive })
        foreach (var result in new string[]?[] { null, ["id"], ["id", "unexpected"] })
        {
            try
            {
                if (elevation == Elevation.Recovery)
                {
                    PrivilegedHardware.TryRunResumeStateTaskSilentlyAsync(KeyboardBacklightLevel.Low, 60, null,
                        execute: (policy, command, payload, timeout) =>
                        {
                            Assert(command == "--apply-resume-state" && payload == "Low,60,none" && timeout >= 30_000,
                                "wake command preserves payload and timeout");
                            return PrivilegedHardware.DecodeCommandResult(command, result, policy);
                        }).GetAwaiter().GetResult();
                }
                else
                {
                    PrivilegedHardware.DecodeCommandResult("other", result, elevation);
                }
                throw new Exception($"unknown {elevation} command result must not be retryable");
            }
            catch (HardwareCommandUnconfirmedException)
            {
                var outcome = WakeAttemptOutcome.Unconfirmed;
                var timers = 0;
                var recovery = WakeRecoveryPolicy.FinishBacklightAsync(outcome, () => timers++,
                    () => throw new Exception("unconfirmed write repeated")).GetAwaiter().GetResult();
                Assert(!WakeRecoveryPolicy.ShouldContinueAttempts(0, 3, outcome, true, false)
                    && recovery == WakePowerRecovery.WindowsOnly && timers == 1,
                    "missing result after pickup stops retries and allows only timer and overlay");
            }
        }
        Assert(PrivilegedHardware.DecodeCommandResult("wake", ["id", "0"], Elevation.Recovery),
            "confirmed wake result is still successful");
    }

    private static void VerifyWakeRecoveryPolicy()
    {
        Assert(WakeRecoveryPolicy.ShouldSkipBacklightWrite(0x03, 60, KeyboardBacklightLevel.Low, 60),
            "matching mode and timeout skips redundant wake write");
        Assert(WakeRecoveryPolicy.ShouldSkipBacklightWrite(0x04, 300, KeyboardBacklightLevel.High, 999),
            "timeout comparison clamps write target to MaxTimeoutSeconds");
        Assert(!WakeRecoveryPolicy.ShouldSkipBacklightWrite(0x02, 60, KeyboardBacklightLevel.Low, 60),
            "drifted mode forces write");
        Assert(!WakeRecoveryPolicy.ShouldSkipBacklightWrite(0x03, 30, KeyboardBacklightLevel.Low, 60),
            "drifted timeout forces write");
        Assert(!WakeRecoveryPolicy.ShouldSkipBacklightWrite(null, 60, KeyboardBacklightLevel.Low, 60),
            "unreadable mode does not skip restore");

        Assert(WakeRecoveryPolicy.ResolveDelayMilliseconds(0) == 2_500, "attempt 0 delay");
        Assert(WakeRecoveryPolicy.ResolveDelayMilliseconds(1) > WakeRecoveryPolicy.ResolveDelayMilliseconds(0),
            "attempt 1 backs off");
        Assert(WakeRecoveryPolicy.ResolveDelayMilliseconds(2) >= WakeRecoveryPolicy.ResolveDelayMilliseconds(1),
            "attempt 2 backs off");
        Assert(WakeRecoveryPolicy.ResolveDelayMilliseconds(99) == 6_000, "delay clamps safely");

        var timers = 0;
        var finalizers = 0;
        WakePowerRecovery Finish(WakeAttemptOutcome outcome) => WakeRecoveryPolicy.FinishBacklightAsync(
            outcome, () => timers++, () => { finalizers++; return Task.CompletedTask; }).GetAwaiter().GetResult();
        Assert(Finish(WakeAttemptOutcome.Unconfirmed) == WakePowerRecovery.WindowsOnly && timers == 1 && finalizers == 0,
            "unknown result rearms timer and permits only the Windows overlay");
        Assert(Finish(WakeAttemptOutcome.Completed) == WakePowerRecovery.WindowsAndBios && timers == 1 && finalizers == 1,
            "confirmed completion runs the schedule finalizer once");
        Assert(!WakeRecoveryPolicy.ShouldContinueAttempts(0, 3, WakeAttemptOutcome.Unconfirmed, true, false),
            "unconfirmed command NEVER retries");
        Assert(!WakeRecoveryPolicy.ShouldContinueAttempts(0, 3, WakeAttemptOutcome.Completed, false, false),
            "stale wake generation stops immediately");
        Assert(!WakeRecoveryPolicy.ShouldContinueAttempts(0, 3, WakeAttemptOutcome.Completed, true, true),
            "disposed context stops immediately");
        Assert(WakeRecoveryPolicy.ShouldContinueAttempts(0, 3, WakeAttemptOutcome.BusyOrNotReady, true, false),
            "busy slot retries on next bounded attempt");
        Assert(WakeRecoveryPolicy.ShouldContinueAttempts(1, 3, WakeAttemptOutcome.TransientFailure, true, false),
            "transient WMI failure retries within bound");
        Assert(!WakeRecoveryPolicy.ShouldContinueAttempts(2, 3, WakeAttemptOutcome.TransientFailure, true, false),
            "stops after bounded max attempts");
    }
}
