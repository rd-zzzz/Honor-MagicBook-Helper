namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static void VerifyCapabilityGating()
    {
        var t0 = new DateTime(2026, 12, 30, 9, 0, 0, DateTimeKind.Utc);
        var mra = new HardwareIdentityInfo("HONOR", "MRA-XXX", "3.05", "MRA-XXX", "C233");
        var brn = new HardwareIdentityInfo("HONOR", "BRN-H56", "1.08", "BRN-H56", "C233");

        // Non-ZQC-P models (e.g. MRA-XXX and BRN-H56) enable BIOS 0x0F04 by default without model whitelisting.
        var mraRecord = HardwareCapabilityRecord.Create(
            mra.Fingerprint, t0,
            HardwareProbeOutcome.Supported, HardwareProbeOutcome.Supported, HardwareProbeOutcome.Supported,
            HardwareProbeOutcome.Supported, PerformanceWriteEvidence.None,
            HardwareProbeOutcome.Supported, HardwareProbeOutcome.Unsupported, hunterModeObserved: false);
        var mraCaps = HardwareCapabilitiesReader.Evaluate(mra, mraRecord, true, t0, true, false, false, t0);
        Assert(PowerUnlockController.ShouldShowEntry(mraCaps), "MRA performance toggle is shown by default");
        Assert(PowerUnlockController.CanWrite(mraCaps), "MRA performance write is allowed by default");
        Assert(PowerUnlockController.CanAutoSwitchBios(mraCaps), "fresh matching MRA snapshot allows auto BIOS sync");
        Assert(PerformanceModePolicy.ShouldSyncBiosWithWindowsPowerMode(
            PowerUnlockController.CanWrite(mraCaps), hunterModeActive: false),
            "MRA syncs BIOS with Windows power mode when allowed");

        var brnFresh = HardwareCapabilitiesReader.Evaluate(
            brn, null, snapshotFresh: false, sampledAtUtc: null,
            legacyFnLockSupported: null, legacyLidOpenSupported: null, hunterModeActive: false, t0);
        Assert(PowerUnlockController.ShouldShowEntry(brnFresh), "BRN fresh install exposes performance toggle");
        Assert(PowerUnlockController.CanWrite(brnFresh), "BRN fresh install allows interactive performance write");
        Assert(!PowerUnlockController.CanAutoSwitchBios(brnFresh), "BRN fresh install waits for fresh snapshot before auto sync");

        // Legacy VerifiedModel token stays compatible and fresh timestamp checks still apply across all models.
        var legacyVerifiedRecord = mraRecord with
        {
            Fingerprint = brn.Fingerprint,
            PerformanceModeWrite = PerformanceWriteEvidence.VerifiedModel
        };
        var legacyVerifiedFresh = HardwareCapabilitiesReader.Evaluate(brn, legacyVerifiedRecord, true, t0, true, true, false, t0);
        foreach (var (sensorTime, now) in new[] { (t0.AddTicks(1), t0.AddSeconds(1)), (t0, t0.AddSeconds(30)), (t0, t0.AddTicks(-1)) })
        {
            var stale = HardwareCapabilitiesReader.Evaluate(brn, legacyVerifiedRecord, true, sensorTime, true, true, false, now);
            Assert(!stale.IsFresh && !PowerUnlockController.CanAutoSwitchBios(stale),
                "mismatched, expired or future capability samples never authorize automatic writes");
        }
        Assert(PowerUnlockController.ShouldShowEntry(legacyVerifiedFresh), "legacy VerifiedModel toggle shown");
        Assert(PowerUnlockController.CanWrite(legacyVerifiedFresh), "legacy VerifiedModel write allowed");
        Assert(PowerUnlockController.CanAutoSwitchBios(legacyVerifiedFresh), "legacy VerifiedModel fresh snapshot allows auto BIOS sync");
        Assert(!PerformanceModePolicy.ShouldSyncBiosWithWindowsPowerMode(
            PowerUnlockController.CanWrite(legacyVerifiedFresh), hunterModeActive: true),
            "HUNTER mode prevents BIOS sync override");

        // Stale snapshot blocks auto-switch enable while keeping UI/disable reachable.
        var mraStale = HardwareCapabilitiesReader.Evaluate(mra, mraRecord, false, t0, true, true, false, t0);
        Assert(!PowerUnlockController.CanAutoSwitchBios(mraStale), "stale snapshot blocks auto BIOS enable");
        Assert(PowerUnlockController.CanWrite(mraStale), "stale snapshot keeps interactive toggle/exit reachable");

        // Transient Unavailable probe blocks writes while keeping entry visible for retry.
        var mraDown = HardwareCapabilitiesReader.Evaluate(
            mra, mraRecord with { PerformanceModeRead = HardwareProbeOutcome.Unavailable },
            true, t0, true, true, false, t0);
        Assert(PowerUnlockController.ShouldShowEntry(mraDown), "transient failure does not hide performance entry");
        Assert(!PowerUnlockController.CanWrite(mraDown), "transient failure blocks write until retry succeeds");
        Assert(!PowerUnlockController.CanAutoSwitchBios(mraDown), "transient failure blocks auto write");
        Assert(!PerformanceModePolicy.ShouldSyncBiosWithWindowsPowerMode(
            PowerUnlockController.CanWrite(mraDown), hunterModeActive: false),
            "Windows power mode runs independently when BIOS probe is unavailable");
        Assert(PowerUnlockController.WriteUnavailableError(mraDown)
                .Contains("temporarily unavailable", StringComparison.OrdinalIgnoreCase)
                || PowerUnlockController.WriteUnavailableError(mraDown).Contains("暂不可用", StringComparison.Ordinal)
                || PowerUnlockController.WriteUnavailableError(mraDown).Contains("временно недоступно", StringComparison.OrdinalIgnoreCase),
            "transient unavailable reports retryable error");

        // Explicit 0x0E04 or 0x0F04 rejection hides entry and disables writes completely.
        var mraReadRejected = HardwareCapabilitiesReader.Evaluate(
            mra, mraRecord with { PerformanceModeRead = HardwareProbeOutcome.Unsupported },
            true, t0, true, true, false, t0);
        Assert(!PowerUnlockController.ShouldShowEntry(mraReadRejected), "explicit 0x0E04 rejection hides entry");
        Assert(!PowerUnlockController.CanWrite(mraReadRejected), "explicit 0x0E04 rejection disables write");

        var mraRejected = HardwareCapabilitiesReader.Evaluate(
            mra, mraRecord with { PerformanceModeWrite = PerformanceWriteEvidence.ExplicitlyRejected },
            true, t0, true, true, false, t0);
        Assert(!PowerUnlockController.ShouldShowEntry(mraRejected), "explicit 0x0F04 rejection hides entry");
        Assert(!PowerUnlockController.CanWrite(mraRejected), "explicit 0x0F04 rejection disables write");
        Assert(PowerUnlockController.WriteUnavailableError(mraRejected) != PowerUnlockController.WriteUnavailableError(mraDown),
            "explicit rejection uses distinct message from transient unavailable");

        // HUNTER stays read-only across all models.
        Assert(mraCaps.Get(HardwareFeature.SpecialPerformance).Write == HardwareCapabilityState.Unsupported,
            "special performance extension (HUNTER) is always read-only");
        var hunterCaps = HardwareCapabilitiesReader.Evaluate(mra, mraRecord, true, t0, true, false, hunterModeActive: true, t0);
        AssertEqual(hunterCaps.Get(HardwareFeature.SpecialPerformance).Read, HardwareCapabilityState.Supported,
            "active HUNTER is observable independently");
        Assert(hunterCaps.ShouldExpose(HardwareFeature.SpecialPerformance), "read-only HUNTER indicator can display");

        CheckProbeRetries(mraStale, mraDown, mraRejected, mraCaps, brnFresh, legacyVerifiedFresh);
        CheckMissingTask(mraDown, mraRejected);
        CheckElevatedGate(mraDown, mraRejected);
        CheckPanelPreflight(mraDown, mraRejected, mraCaps);
    }

    private static void VerifyProbeQueue()
    {
        var probes = new PerformanceProbeQueue();
        var schedules = 0;
        Assert(!probes.Start(), "existing poll has no performance request");
        var firstProbe = probes.Request(() => schedules++);
        var secondProbe = probes.Request(() => schedules++);
        Assert(firstProbe == secondProbe && schedules == 1 && !firstProbe.IsCompleted,
            "concurrent consumers wait for the same follow-up, not the previous poll");
        Assert(probes.Start() && !probes.Start(), "one sampler owns the request");
        var later = probes.Request(() => schedules++);
        probes.Finish(true);
        Assert(!later.IsCompleted && schedules == 2 && probes.Start(), "Later request owns a new sample");
        probes.Finish(false);
        Assert(!later.Result, "First successful sample cannot mask later failure");
        Assert(firstProbe.IsCompletedSuccessfully && firstProbe.Result && secondProbe.Result, "both consumers observe successful follow-up");
        var cancelledProbe = probes.Request(() => schedules++);
        probes.Finish(false);
        Assert(cancelledProbe.IsCompletedSuccessfully && !cancelledProbe.Result && !probes.Start(), "shutdown releases queued waiters");
    }

    private static void CheckProbeRetries(
        HardwareCapabilities mraStale, HardwareCapabilities mraDown, HardwareCapabilities mraRejected,
        HardwareCapabilities mraCaps, HardwareCapabilities brnFresh, HardwareCapabilities legacyVerifiedFresh)
    {
        var reads = 0;
        var current = true;
        HardwareCapabilities? cache = null;
        PerformanceReadiness Prepare(bool automatic, params HardwareCapabilities?[] results)
        {
            reads = 0;
            var intent = automatic ? PerformanceProbeIntent.AutomaticEnable : PerformanceProbeIntent.Interactive;
            return PerformanceProbePolicy.PrepareAsync(intent, () => cache, () => current,
                () =>
                {
                    cache = results[reads++];
                    return Task.FromResult(cache is not null);
                }, automatic ? () => Task.CompletedTask : null).GetAwaiter().GetResult();
        }
        PerformanceReadiness Exit(HardwareCapabilities data, bool tasks) =>
            PerformanceProbePolicy.PrepareAsync(PerformanceProbeIntent.AutomaticExit, () => data, () => true,
                () => throw new Exception("unexpected refresh"), null, () => tasks).GetAwaiter().GetResult();
        Assert(Exit(mraStale, true) == PerformanceReadiness.Ready,
            "an automatic exit need not wait for a stale snapshot refresh");
        Assert(Exit(mraRejected, true) == PerformanceReadiness.Unsupported,
            "an urgent exit cannot bypass explicit refusal");
        Assert(Exit(mraDown, false) == PerformanceReadiness.Unavailable,
            "a missing task cannot turn an unavailable automatic exit into interactive repair");
        foreach (var initial in new HardwareCapabilities?[] { null, brnFresh, mraStale, legacyVerifiedFresh with { IsFresh = false } })
        {
            cache = initial;
            Assert(Prepare(true, mraCaps) == PerformanceReadiness.Ready && reads == 1, "auto refresh repairs missing or stale cache");
            Assert(Prepare(true) == PerformanceReadiness.Ready && reads == 0, "reuse current evidence");
        }

        cache = mraDown;
        Assert(Prepare(false, mraDown) == PerformanceReadiness.Unavailable && reads == 1, "manual failure stays retryable");
        Assert(Prepare(false, mraCaps) == PerformanceReadiness.Ready && reads == 1, "manual retry recovers");
        cache = mraDown;
        Assert(Prepare(true, null, mraCaps) == PerformanceReadiness.Ready && reads == 2, "transient failure can recover");
        cache = mraStale;
        Assert(Prepare(true, mraDown, mraDown) == PerformanceReadiness.Unavailable && reads == 2, "bounded failure");
        Assert(Prepare(true, mraRejected) == PerformanceReadiness.Unsupported && reads == 1, "stop on explicit rejection");
        Assert(Prepare(false) == PerformanceReadiness.Unsupported && reads == 0, "never probe a rejected write");

        cache = mraDown;
        var changed = PerformanceProbePolicy.PrepareAsync(PerformanceProbeIntent.Interactive, () => cache, () => current,
            () => { current = false; cache = mraCaps; return Task.FromResult(true); }, null).GetAwaiter().GetResult();
        Assert(changed == PerformanceReadiness.Superseded, "power, preference, HUNTER or wake change cancels pending write");
    }

    private static void CheckMissingTask(HardwareCapabilities mraDown, HardwareCapabilities mraRejected)
    {
        // No-task / moved-exe matrix: interactive Unavailable reaches UAC fallback; auto & Unsupported never do.
        HardwareCapabilities? cache;
        var noTaskRefreshes = 0;
        var noTaskDelays = 0;
        var tasksReady = false;
        PerformanceReadiness PrepareNoTask(bool requireFresh, HardwareCapabilities? initial)
        {
            noTaskRefreshes = 0;
            noTaskDelays = 0;
            cache = initial;
            var intent = requireFresh ? PerformanceProbeIntent.AutomaticEnable : PerformanceProbeIntent.Interactive;
            return PerformanceProbePolicy.PrepareAsync(intent, () => cache, () => true,
                () => { noTaskRefreshes++; return Task.FromResult(false); },
                () => { noTaskDelays++; return Task.CompletedTask; },
                () => tasksReady).GetAwaiter().GetResult();
        }
        Assert(PrepareNoTask(false, mraDown) == PerformanceReadiness.Ready && noTaskRefreshes == 0 && noTaskDelays == 0,
            "interactive Unavailable without tasks proceeds to UAC fallback");
        Assert(PrepareNoTask(false, null) == PerformanceReadiness.Ready && noTaskRefreshes == 0,
            "interactive null cache without tasks proceeds to UAC fallback");
        Assert(PrepareNoTask(false, mraRejected) == PerformanceReadiness.Unsupported && noTaskRefreshes == 0,
            "explicit Unsupported never falls back to UAC even without tasks");
        Assert(PrepareNoTask(true, mraDown) == PerformanceReadiness.Unavailable && noTaskRefreshes == 0 && noTaskDelays == 0,
            "automatic Unavailable without tasks stays silent without waiting");

        // Tasks disappearing mid-flight skip retryDelay and stop cleanly.
        tasksReady = true;
        noTaskRefreshes = 0;
        noTaskDelays = 0;
        cache = mraDown;
        var droppedBeforeDelay = PerformanceProbePolicy.PrepareAsync(PerformanceProbeIntent.AutomaticEnable, () => cache, () => true,
            () => { noTaskRefreshes++; tasksReady = false; return Task.FromResult(false); },
            () => { noTaskDelays++; return Task.CompletedTask; },
            () => tasksReady).GetAwaiter().GetResult();
        Assert(droppedBeforeDelay == PerformanceReadiness.Unavailable && noTaskRefreshes == 1 && noTaskDelays == 0,
            "losing tasks after failed probe skips retry delay");

        tasksReady = true;
        noTaskRefreshes = 0;
        noTaskDelays = 0;
        var droppedDuringDelay = PerformanceProbePolicy.PrepareAsync(PerformanceProbeIntent.AutomaticEnable, () => cache, () => true,
            () => { noTaskRefreshes++; return Task.FromResult(false); },
            () => { noTaskDelays++; tasksReady = false; return Task.CompletedTask; },
            () => tasksReady).GetAwaiter().GetResult();
        Assert(droppedDuringDelay == PerformanceReadiness.Unavailable && noTaskRefreshes == 1 && noTaskDelays == 1,
            "losing tasks during retry delay skips second probe");
    }

    private static void CheckElevatedGate(HardwareCapabilities mraDown, HardwareCapabilities mraRejected)
    {
        // Elevated re-probe gate after UAC fallback.
        HardwareProbeOutcome? recordedRead = null;
        var elevatedProbes = 0;
        Assert(!PowerUnlockController.TryAuthorizeElevatedWrite(
                mraRejected, () => { elevatedProbes++; return HardwareProbeOutcome.Supported; },
                o => recordedRead = o, out var rejState)
            && rejState == HardwareCapabilityState.Unsupported && elevatedProbes == 0,
            "elevated gate never probes explicit rejection");
        Assert(PowerUnlockController.TryAuthorizeElevatedWrite(
                mraDown, () => { elevatedProbes++; return HardwareProbeOutcome.Supported; },
                o => recordedRead = o, out var okState)
            && okState == HardwareCapabilityState.Supported && recordedRead == HardwareProbeOutcome.Supported,
            "elevated gate re-probes Unavailable and authorizes when 0x0E04 succeeds");
        Assert(!PowerUnlockController.TryAuthorizeElevatedWrite(
                mraDown, () => HardwareProbeOutcome.Unsupported,
                o => recordedRead = o, out var unSupState)
            && unSupState == HardwareCapabilityState.Unsupported && recordedRead == HardwareProbeOutcome.Unsupported,
            "elevated gate maps rejected 0x0E04 to Unsupported");
        Assert(!PowerUnlockController.TryAuthorizeElevatedWrite(
                mraDown, () => HardwareProbeOutcome.Unavailable,
                o => recordedRead = o, out var unAvailState)
            && unAvailState == HardwareCapabilityState.Unavailable && recordedRead == HardwareProbeOutcome.Unavailable,
            "elevated gate keeps transient failure Unavailable");
        Assert(PowerUnlockController.TryAuthorizeElevatedWrite(
                null, () => { throw new InvalidOperationException("should not probe"); }, null, out var nullState)
            && nullState == HardwareCapabilityState.Supported,
            "elevated gate allows null cache by default");
    }

    private static void CheckPanelPreflight(HardwareCapabilities mraDown, HardwareCapabilities mraRejected, HardwareCapabilities mraCaps)
    {
        const WindowsPowerMode best = WindowsPowerMode.BestPerformance;
        const WindowsPowerMode balanced = WindowsPowerMode.Balanced;

        static void Check(string scenario, HardwareCapabilities caps, PerformanceApplyKind? expected,
            WindowsPowerMode? expectedOverlay, WindowsPowerMode target = best, bool manual = true,
            bool alive = true, bool hunter = false, bool allowed = true,
            PerformanceReadiness? readiness = PerformanceReadiness.Unavailable)
        {
            WindowsPowerMode? overlay = null;
            int notifications = 0, writes = 0;
            var result = PerformanceApplyService.ResolveBeforeBiosWriteAsync(
                target == best, target, manual,
                intent => readiness.HasValue ? Task.FromResult(readiness.Value)
                    : PerformanceProbePolicy.PrepareAsync(intent, () => caps, () => true,
                        () => throw new Exception("missing task"), null, () => false),
                () => alive, () => caps, () => hunter, () => (allowed, allowed ? "" : "power unavailable"),
                mode => { writes++; overlay = mode; return true; }, () => notifications++).GetAwaiter().GetResult();
            var count = expectedOverlay.HasValue ? 1 : 0;
            AssertEqual((result?.Kind, overlay, writes, notifications), (expected, expectedOverlay, count, count), scenario);
        }

        Check("transient read failure", mraDown, PerformanceApplyKind.WindowsOnly, best);
        Check("charge dropped", mraDown, PerformanceApplyKind.Rejected, null, allowed: false);
        Check("balanced during HUNTER", mraDown, PerformanceApplyKind.WindowsOnly, balanced,
            target: balanced, hunter: true, allowed: false);
        Check("manual request can repair via UAC", mraDown, null, null, readiness: null);
        Check("automatic exit avoids UAC", mraDown, PerformanceApplyKind.WindowsOnly, balanced,
            target: balanced, manual: false, allowed: false, readiness: null);
        Check("disposed page", mraCaps, PerformanceApplyKind.ConditionsChanged, null,
            alive: false, readiness: PerformanceReadiness.Ready);
        Check("explicit rejection", mraRejected, PerformanceApplyKind.WindowsOnly, best,
            readiness: PerformanceReadiness.Unsupported);
    }
}
