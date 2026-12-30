namespace HonorMagicBookHelper;

internal enum WakePowerRecovery { WindowsOnly, WindowsAndBios }

internal enum WakeAttemptOutcome
{
    Completed,
    BusyOrNotReady,
    Unconfirmed,
    TransientFailure
}

/// <summary>
/// Pure retry, backoff, and no-op suppression rules for post-wake hardware recovery.
/// Unconfirmed commands are never re-sent; stale wake generations exit immediately.
/// </summary>
internal static class WakeRecoveryPolicy
{
    internal const int MaxAttempts = 3;
    private static readonly int[] AttemptDelaysMilliseconds = [2_500, 4_000, 6_000];

    internal static int ResolveDelayMilliseconds(int attempt)
    {
        if (attempt <= 0)
            return AttemptDelaysMilliseconds[0];
        return attempt >= AttemptDelaysMilliseconds.Length
            ? AttemptDelaysMilliseconds[^1]
            : AttemptDelaysMilliseconds[attempt];
    }

    internal static bool ShouldSkipBacklightWrite(
        int? currentModeRaw,
        int? currentTimeoutRaw,
        KeyboardBacklightLevel targetLevel,
        ushort targetTimeout)
    {
        if (!currentModeRaw.HasValue || !currentTimeoutRaw.HasValue)
            return false;

        var expectedMode = targetLevel switch
        {
            KeyboardBacklightLevel.Off => 0x02,
            KeyboardBacklightLevel.Low => 0x03,
            KeyboardBacklightLevel.High => 0x04,
            _ => -1
        };
        var expectedTimeout = KeyboardBacklightController.ClampTimeout(targetTimeout);
        return currentModeRaw.Value == expectedMode && currentTimeoutRaw.Value == expectedTimeout;
    }

    // The normal schedule finalizer may immediately submit a second hardware write.
    // An unknown result still permits the independent Windows overlay.
    internal static async Task<WakePowerRecovery> FinishBacklightAsync(
        WakeAttemptOutcome outcome, Action rearmTimer, Func<Task> finishSchedule)
    {
        if (outcome == WakeAttemptOutcome.Unconfirmed)
        {
            rearmTimer();
            return WakePowerRecovery.WindowsOnly;
        }

        await finishSchedule();
        return WakePowerRecovery.WindowsAndBios;
    }

    internal static bool ShouldContinueAttempts(
        int attempt,
        int maxAttempts,
        WakeAttemptOutcome outcome,
        bool generationMatches,
        bool disposed)
    {
        if (disposed || !generationMatches || outcome == WakeAttemptOutcome.Unconfirmed)
            return false;

        return attempt + 1 < maxAttempts;
    }
}
