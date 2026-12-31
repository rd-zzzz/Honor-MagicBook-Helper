namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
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

    private static void VerifySnapshotFreshness()
    {
        // OverviewPage freshness uses the same 30s window and preserves non-firmware settings.
        var now = new DateTime(2026, 12, 27, 9, 0, 0, DateTimeKind.Utc);
        Assert(HardwareSensorSnapshot.IsFreshAt(now.AddSeconds(-29.9), now), "29.9s snapshot is fresh");
        Assert(!HardwareSensorSnapshot.IsFreshAt(now.AddSeconds(-30), now), "30s snapshot is stale");
        Assert(!HardwareSensorSnapshot.IsFreshAt(now.AddSeconds(1), now), "Future snapshot is stale");
        Assert(OverviewPage.HasFreshSnapshot(true, now.AddSeconds(-10), now), "HasFreshSnapshot true inside window");
        Assert(!OverviewPage.HasFreshSnapshot(true, now.AddSeconds(-31), now), "HasFreshSnapshot false after 30s");
        Assert(!OverviewPage.HasFreshSnapshot(false, now, now), "HasFreshSnapshot false when flag unset");

        var freshState = new DeviceState(
            HasHardwareState: true,
            SampledAt: now.AddSeconds(-31),
            Backlight: KeyboardBacklightLevel.Low,
            BatteryMode: BatteryProtectionMode.Office,
            ChargeStart: 70,
            ChargeEnd: 90,
            PerformanceModeActive: true,
            HunterModeActive: false,
            CpuTemperature: 62,
            BatteryTemperature: 35,
            Fan1Rpm: 2400,
            Fan2Rpm: 2100,
            Fan1TargetRpm: 2500,
            Fan2TargetRpm: 2200,
            FnLock: FnLockMode.FunctionKeys);
        var expiredState = OverviewPage.ExpireIfStale(freshState, now);
        Assert(!expiredState.HasHardwareState, "Expired state clears HasHardwareState");
        AssertEqual(expiredState.SampledAt, (DateTime?)null, "Expired state clears SampledAt");
        AssertEqual(expiredState.CpuTemperature, (int?)null, "Expired state clears CPU temperature");
        AssertEqual(expiredState.BatteryTemperature, (int?)null, "Expired state clears battery temperature");
        AssertEqual(expiredState.Fan1Rpm, (int?)null, "Expired state clears fan 1 RPM");
        AssertEqual(expiredState.Fan2Rpm, (int?)null, "Expired state clears fan 2 RPM");
        AssertEqual(expiredState.Backlight, (KeyboardBacklightLevel?)KeyboardBacklightLevel.Low, "Expired state preserves backlight");
        AssertEqual(expiredState.BatteryMode, (BatteryProtectionMode?)BatteryProtectionMode.Office, "Expired state preserves battery mode");
        Assert(expiredState.PerformanceModeActive, "Expired state preserves performance mode");

        // Still fresh state is returned unchanged.
        var stillFresh = freshState with { SampledAt = now.AddSeconds(-5) };
        AssertEqual(OverviewPage.ExpireIfStale(stillFresh, now).CpuTemperature, (int?)62, "Fresh state keeps firmware readings");
    }
}
