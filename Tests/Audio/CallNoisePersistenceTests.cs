namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static void VerifyPreferenceLifecycle()
    {
        // Multi-step in-memory persistence & sync matrix:
        // fresh install -> explicit Applied on -> failed off -> simulated reboot (None -> resolved)
        // -> explicit Applied off -> external overwrite (2 / null) -> explicit clear.
        int? rawPref = null;
        var backendKind = CallNoiseReductionBackendKind.None;
        var writeInFlight = false;
        var probeCount = 0;
        var syncedValues = new List<bool>();
        var completedEvents = new List<(bool Target, CallNoiseReductionWriteStatus Status)>();
        var syncErrors = new List<string>();
        CallNoiseSyncOutcome RunMatrixSync(string reason)
            => AudioController.SyncCallNoiseForDeviceChangeCore(
                reason,
                () => backendKind,
                () => HardwareSettings.DecodeCallNoiseReductionPreferred(rawPref),
                () =>
                {
                    probeCount++;
                    return (CallNoiseProbeScheduleStatus.Started, 0);
                },
                () =>
                {
                    if (writeInFlight)
                        return false;
                    writeInFlight = true;
                    return true;
                },
                _ => { },
                target =>
                {
                    syncedValues.Add(target);
                    return CallNoiseReductionWriteStatus.Applied;
                },
                () => writeInFlight = false,
                (target, status) => completedEvents.Add((target, status)),
                _ => { },
                (msg, _) => syncErrors.Add(msg));

        // Fresh install: never probes, never writes.
        AssertEqual(RunMatrixSync("fresh").Result, CallNoiseSyncAttemptResult.SkippedNoPreference,
            "fresh install skips device-change sync");
        AssertEqual(probeCount, 0, "fresh install does not trigger background probe");
        AssertEqual(syncedValues.Count, 0, "fresh install does not sync hardware");

        // User enables -> Applied persists 1; subsequent failed disable leaves 1 intact.
        rawPref = HardwareSettings.EncodeCallNoiseReductionPreferred(true);
        AssertEqual(rawPref, (int?)1, "preferred true encodes to 1");
        // Simulated reboot where boot probe returned None -> device change requests probe & defers.
        var noBackendOutcome = RunMatrixSync("after-reboot-none");
        AssertEqual(noBackendOutcome.Result, CallNoiseSyncAttemptResult.DeferredNoBackend,
            "missing backend with saved preference defers and requests probe");
        AssertEqual(noBackendOutcome.ProbeStatus, CallNoiseProbeScheduleStatus.Started,
            "missing backend reports Started probe status");
        AssertEqual(probeCount, 1, "missing backend with saved preference triggers probe");
        // Backend resolves -> busy write defers cleanly.
        backendKind = CallNoiseReductionBackendKind.RealtekCom;
        writeInFlight = true;
        AssertEqual(RunMatrixSync("while-busy").Result, CallNoiseSyncAttemptResult.DeferredBusy,
            "in-flight write defers device-change sync");
        AssertEqual(syncedValues.Count, 0, "busy write prevents overlapping sync");
        // Write exits -> replay applies true and emits completion event.
        writeInFlight = false;
        AssertEqual(RunMatrixSync("retry-after-busy").Result, CallNoiseSyncAttemptResult.Completed,
            "retry after write finishes completes sync");
        AssertEqual(syncedValues.Count, 1, "replayed sync writes once");
        Assert(syncedValues[0], "replayed sync applies saved true preference");
        AssertEqual(completedEvents.Count, 1, "replayed sync notifies listeners");

        foreach (var sync in new Func<bool, CallNoiseReductionWriteStatus?>[]
                 { _ => CallNoiseReductionWriteStatus.Failed, _ => throw new IOException(), _ => null })
        {
            var released = false;
            var notified = false;
            var attempt = AudioController.SyncCallNoiseForDeviceChangeCore("replay", () => backendKind,
                () => true, () => (CallNoiseProbeScheduleStatus.Started, 0L), () => true, _ => { },
                sync, () => released = true, (_, _) => notified = true, _ => { }, (_, _) => { });
            Assert(released, "Every replay releases ownership");
            AssertEqual(attempt.Result, notified ? CallNoiseSyncAttemptResult.DeferredWriteError
                : CallNoiseSyncAttemptResult.Completed, "Only failed backend writes need a bounded retry");
        }

        // Explicit disable applied -> encodes 0; replay switches to false.
        rawPref = HardwareSettings.EncodeCallNoiseReductionPreferred(false);
        AssertEqual(rawPref, (int?)0, "preferred false encodes to 0");
        AssertEqual(RunMatrixSync("after-off").Result, CallNoiseSyncAttemptResult.Completed,
            "sync after disable completes");
        Assert(!syncedValues[1], "replayed sync applies saved false preference");

        // External overwrite to non-zero 2 decodes as true; external deletion (null) stops sync.
        rawPref = 2;
        AssertEqual(HardwareSettings.DecodeCallNoiseReductionPreferred(rawPref), (bool?)true,
            "non-zero external registry value decodes as true");
        rawPref = HardwareSettings.EncodeCallNoiseReductionPreferred(null);
        AssertEqual(rawPref, (int?)null, "clearing preference writes null");
        AssertEqual(RunMatrixSync("after-clear").Result, CallNoiseSyncAttemptResult.SkippedNoPreference,
            "deleted preference stops device-change sync");

        // Preference read exception returns DeferredReadError for bounded retry instead of dropping.
        var throwResult = AudioController.SyncCallNoiseForDeviceChangeCore(
            "reg-error",
            () => CallNoiseReductionBackendKind.RealtekCom,
            () => throw new InvalidOperationException("registry denied"),
            () => (CallNoiseProbeScheduleStatus.Started, 0),
            () => true,
            _ => { },
            _ => CallNoiseReductionWriteStatus.Applied,
            () => { },
            (_, _) => { },
            _ => { },
            (msg, _) => syncErrors.Add(msg));
        AssertEqual(throwResult.Result, CallNoiseSyncAttemptResult.DeferredReadError,
            "preference read error returns DeferredReadError");
        AssertEqual(syncErrors.Count, 1, "preference read error is logged");
    }

    private static void VerifyWriteOrdering()
    {
        // Ordering & concurrency: SyncCallNoiseForDeviceChangeCore must acquire the write lock
        // before reading preference (prevents stale replay AND catches fresh-install first write).
        var callOrder = new List<string>();
        bool? racedPref = false;
        var racedLockAcquired = false;
        var racedLockReleased = 0;
        var racedWritten = new List<bool>();
        var staleReplayResult = AudioController.SyncCallNoiseForDeviceChangeCore(
            "race-stale",
            () => CallNoiseReductionBackendKind.RealtekCom,
            () =>
            {
                callOrder.Add("read");
                Assert(racedLockAcquired, "preference must be read while holding write lock");
                return racedPref;
            },
            () => (CallNoiseProbeScheduleStatus.Started, 0),
            () =>
            {
                callOrder.Add("lock");
                // Simulate an interactive write completing right before sync acquires the lock.
                racedPref = true;
                racedLockAcquired = true;
                return true;
            },
            _ => { },
            target =>
            {
                callOrder.Add("sync");
                racedWritten.Add(target);
                return CallNoiseReductionWriteStatus.Applied;
            },
            () =>
            {
                callOrder.Add("unlock");
                racedLockAcquired = false;
                racedLockReleased++;
            },
            (_, _) => { },
            _ => { },
            (_, _) => { });
        AssertEqual(staleReplayResult.Result, CallNoiseSyncAttemptResult.Completed, "stale-race sync completes");
        Assert(callOrder.SequenceEqual(new[] { "lock", "read", "sync", "unlock" }),
            "sync acquires lock before reading preference and releases after sync");
        AssertEqual(racedWritten.Count, 1, "stale-race sync writes once");
        Assert(racedWritten[0], "stale-race sync applies latest true preference instead of stale false");
        AssertEqual(racedLockReleased, 1, "stale-race sync releases write lock exactly once");
    }

    private static void VerifyDeferredReplay()
    {
        // Fresh install while first interactive write is in flight: defers as DeferredBusy,
        // then replays once the write saves preference and releases the lock.
        bool? firstWritePref = null;
        var firstWriteInFlight = true;
        var firstWriteSynced = new List<bool>();
        var firstWriteDefer = AudioController.SyncCallNoiseForDeviceChangeCore(
            "fresh-in-flight",
            () => CallNoiseReductionBackendKind.None,
            () => firstWritePref,
            () => throw new InvalidOperationException("must not probe while write is in flight"),
            () => !firstWriteInFlight,
            _ => { },
            target =>
            {
                firstWriteSynced.Add(target);
                return CallNoiseReductionWriteStatus.Applied;
            },
            () => { },
            (_, _) => { },
            _ => { },
            (_, _) => { });
        AssertEqual(firstWriteDefer.Result, CallNoiseSyncAttemptResult.DeferredBusy,
            "fresh-install device change during in-flight write returns DeferredBusy");
        firstWritePref = true;
        firstWriteInFlight = false;
        var firstWriteReplay = AudioController.SyncCallNoiseForDeviceChangeCore(
            "fresh-replay",
            () => CallNoiseReductionBackendKind.RealtekCom,
            () => firstWritePref,
            () => (CallNoiseProbeScheduleStatus.Started, 0),
            () => true,
            _ => { },
            target =>
            {
                firstWriteSynced.Add(target);
                return CallNoiseReductionWriteStatus.Applied;
            },
            () => { },
            (_, _) => { },
            _ => { },
            (_, _) => { });
        AssertEqual(firstWriteReplay.Result, CallNoiseSyncAttemptResult.Completed,
            "fresh-install replay after first write completes");
        AssertEqual(firstWriteSynced.Count, 1, "fresh-install replay writes once");
        Assert(firstWriteSynced[0], "fresh-install replay applies newly saved true preference");

        // DeferredNoBackend must release the write lock exactly once before starting the probe.
        var noBackendUnlocks = 0;
        var probeSawLockHeld = false;
        var noBackendLockHeld = false;
        var noBackendRes = AudioController.SyncCallNoiseForDeviceChangeCore(
            "no-backend-unlock",
            () => CallNoiseReductionBackendKind.None,
            () => true,
            () =>
            {
                probeSawLockHeld = noBackendLockHeld;
                return (CallNoiseProbeScheduleStatus.Started, 0);
            },
            () => { noBackendLockHeld = true; return true; },
            _ => { },
            _ => CallNoiseReductionWriteStatus.Applied,
            () => { noBackendLockHeld = false; noBackendUnlocks++; },
            (_, _) => { },
            _ => { },
            (_, _) => { });
        AssertEqual(noBackendRes.Result, CallNoiseSyncAttemptResult.DeferredNoBackend,
            "no-backend path returns DeferredNoBackend");
        Assert(!probeSawLockHeld, "write lock is released before scheduling background probe");
        AssertEqual(noBackendUnlocks, 1, "no-backend path releases write lock exactly once");
    }
}
