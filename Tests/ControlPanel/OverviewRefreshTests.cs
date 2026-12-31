namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static void VerifyOverviewReadAndScheduleRecovery()
    {
        VerifyCallNoiseToggleRead();
        VerifyMicMuteReadBurst();
        VerifyBacklightScheduleRecovery();
    }

    private static async Task VerifyTouchscreenTileReplacement()
    {
        var originalWrite = new TaskCompletionSource<(HardwareApplyOutcome, string?)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var read = Task.FromResult<bool?>(true);
        var writes = new List<bool>();
        var starts = 0;
        var tile = new TouchscreenShortcut(() => read, off =>
        {
            writes.Add(off);
            return writes.Count == 1 ? originalWrite.Task : Task.FromResult<(HardwareApplyOutcome, string?)>((HardwareApplyOutcome.Applied, null));
        });
        Action beginWrite = () => starts++;

        tile.SetPresent(true);
        Assert(await tile.RefreshAsync(), "the original tile receives its live reading");
        var oldToggle = tile.ToggleAsync(beginWrite);
        Assert(!oldToggle.IsCompleted && writes.SequenceEqual(new[] { true }), "the original tile issued one disable request");
        tile.SetPresent(false);
        tile.SetPresent(true);
        Assert(!await tile.RefreshAsync(), "a re-added tile cannot read during the old write");
        Assert(await tile.ToggleAsync(beginWrite) is null, "a re-added tile cannot start a write while the old write is running");

        originalWrite.SetResult((HardwareApplyOutcome.Applied, null));
        Assert(await oldToggle is null, "old completion does not report an applied result to the new tile");
        Assert(tile.Enabled is null, "old completion does not populate the new tile");

        var pendingRead = new TaskCompletionSource<bool?>(TaskCreationOptions.RunContinuationsAsynchronously);
        read = pendingRead.Task;
        var refresh = tile.RefreshAsync();
        Assert(await tile.ToggleAsync(beginWrite) is null, "clicking before a fresh read issues no second write");
        AssertEqual(writes.Count, 1, "no extra device command was sent");
        pendingRead.SetResult(false);
        Assert(await refresh && tile.Enabled == false, "the new tile receives the fresh disabled state");
        var applied = await tile.ToggleAsync(beginWrite);
        Assert(applied is { Outcome: HardwareApplyOutcome.Applied } && tile.Enabled == true,
            "the replacement tile can toggle once it knows the device state");
        Assert(writes.SequenceEqual(new[] { true, false }) && starts == 2, "only the original disable and confirmed re-enable were sent");

        var removedRead = new TaskCompletionSource<bool?>(TaskCreationOptions.RunContinuationsAsynchronously);
        read = removedRead.Task;
        var obsoleteRefresh = tile.RefreshAsync();
        tile.SetPresent(false);
        tile.SetPresent(true);
        read = Task.FromResult<bool?>(true);
        Assert(await tile.RefreshAsync(), "the current tile accepts its own reading");
        removedRead.SetResult(false);
        Assert(!await obsoleteRefresh && tile.Enabled == true, "a delayed read cannot update a re-added tile");
    }
}
