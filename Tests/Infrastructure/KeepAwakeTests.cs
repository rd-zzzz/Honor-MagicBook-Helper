namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static void VerifyExpiration()
    {
        var saved = TouchpadApplyService.SavePreference(() => throw new IOException());
        Assert(saved.Outcome == HardwareApplyOutcome.Applied && saved.Error is not null,
            "Preference failure cannot reverse confirmed firmware success");
        // monotonic expiration helpers are immune to wall-clock adjustments.
        Assert(!KeepAwakeService.IsExpiredAt(999, 1_000), "Before monotonic deadline is not expired");
        Assert(KeepAwakeService.IsExpiredAt(1_000, 1_000), "Exact monotonic deadline is expired");
        Assert(KeepAwakeService.IsExpiredAt(1_500, 1_000), "After monotonic deadline is expired");
        AssertEqual(KeepAwakeService.RemainingAt(true, 61_000, 1_000), TimeSpan.FromSeconds(60), "Remaining matches monotonic delta");
        AssertEqual(KeepAwakeService.RemainingAt(true, 1_000, 2_000), TimeSpan.Zero, "Overdue remaining clamps to zero");
        AssertEqual(KeepAwakeService.RemainingAt(true, null, 2_000), (TimeSpan?)null, "Indefinite remaining is null");
        AssertEqual(KeepAwakeService.RemainingAt(false, 61_000, 1_000), (TimeSpan?)null, "Inactive remaining is null");

        // expiry effects run only when generation still matches and keep-awake remains inactive.
        Assert(KeepAwakeService.ShouldEmitExpiryEffects(3, 3, false), "current inactive expiry emits effects");
        Assert(!KeepAwakeService.ShouldEmitExpiryEffects(3, 4, false), "superseded generation skips effects");
        Assert(!KeepAwakeService.ShouldEmitExpiryEffects(3, 4, true), "restarted session skips effects");
    }
}
