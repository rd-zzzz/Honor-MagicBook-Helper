namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static void VerifyPerformanceCapabilityGating()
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

        var probes = new PerformanceProbeQueue();
        var schedules = 0;
        Assert(!probes.Start(), "existing poll has no performance request");
        var firstProbe = probes.Request(() => schedules++);
        var secondProbe = probes.Request(() => schedules++);
        Assert(firstProbe == secondProbe && schedules == 1 && !firstProbe.IsCompleted,
            "concurrent consumers wait for the same follow-up, not the previous poll");
        Assert(probes.Start() && !probes.Start(), "one sampler owns the request");
        probes.Finish(true);
        Assert(firstProbe.Result && secondProbe.Result, "both consumers observe successful follow-up");
        var cancelledProbe = probes.Request(() => schedules++);
        probes.Finish(false);
        Assert(!cancelledProbe.Result && !probes.Start(), "shutdown releases queued waiters");

        var reads = 0;
        var current = true;
        HardwareCapabilities? cache = null;
        PerformanceReadiness Prepare(bool automatic, params HardwareCapabilities?[] results)
        {
            reads = 0;
            return PerformanceProbePolicy.PrepareAsync(automatic ? PerformanceProbeIntent.AutomaticEnable : PerformanceProbeIntent.Interactive, () => cache, () => current,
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
            cache = mraDown;
            Assert(Prepare(false, mraDown) == PerformanceReadiness.Unavailable && reads == 1, "manual failure stays retryable");
            Assert(Prepare(false, mraCaps) == PerformanceReadiness.Ready && reads == 1, "manual retry recovers");
            cache = mraDown;
            Assert(Prepare(true, null, mraCaps) == PerformanceReadiness.Ready && reads == 2, "transient failure can recover");
            cache = mraStale;
            Assert(Prepare(true, mraDown, mraDown) == PerformanceReadiness.Unavailable && reads == 2, "bounded failure");
            Assert(Prepare(true, mraRejected) == PerformanceReadiness.Unsupported && reads == 1, "stop on explicit rejection");
            Assert(Prepare(false) == PerformanceReadiness.Unsupported && reads == 0, "never probe a rejected write");
        }
        cache = mraDown;
        var changed = PerformanceProbePolicy.PrepareAsync(PerformanceProbeIntent.Interactive, () => cache, () => current,
            () => { current = false; cache = mraCaps; return Task.FromResult(true); }, null).GetAwaiter().GetResult();
        Assert(changed == PerformanceReadiness.Superseded, "power, preference, HUNTER or wake change cancels pending write");

        // No-task / moved-exe matrix: interactive Unavailable reaches UAC fallback; auto & Unsupported never do.
        var noTaskRefreshes = 0;
        var noTaskDelays = 0;
        var tasksReady = false;
        PerformanceReadiness PrepareNoTask(bool requireFresh, HardwareCapabilities? initial)
        {
            noTaskRefreshes = 0;
            noTaskDelays = 0;
            cache = initial;
            return PerformanceProbePolicy.PrepareAsync(requireFresh ? PerformanceProbeIntent.AutomaticEnable : PerformanceProbeIntent.Interactive, () => cache, () => true,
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

        // Combined call-chain matrix for ExecuteAutoBestPerformanceAsync.
        void RunAutoChain(
            bool hunter, bool canEnable, PowerLineStatus line, bool perfActive, WindowsPowerMode? currentOverlay,
            bool overlayOnly, PerformanceReadiness probeResult, Action? duringProbe, bool biosEnableResult,
            bool stillValid, out bool? pendingSet, out WindowsPowerMode? appliedOverlay, out int probesRun,
            out int biosWrites, out int syncCalls)
        {
            var h = hunter;
            var ce = canEnable;
            var l = line;
            var pa = perfActive;
            var ov = currentOverlay;
            bool? p = null;
            WindowsPowerMode? ao = null;
            var pr = 0;
            var bw = 0;
            var sc = 0;
            PerformanceModePolicy.ExecuteAutoBestPerformanceAsync(
                () => h, () => ce, () => l, () => pa, () => ov,
                v => p = v, m => ao = m, () => sc++, overlayOnly,
                () =>
                {
                    pr++;
                    duringProbe?.Invoke();
                    return Task.FromResult(probeResult);
                },
                () => stillValid,
                () => { bw++; return Task.FromResult(biosEnableResult); }).GetAwaiter().GetResult();
            pendingSet = p; appliedOverlay = ao; probesRun = pr; biosWrites = bw; syncCalls = sc;
        }

        // Case 1: HUNTER blocks overlayOnly, normal, and low-battery paths without probing.
        foreach (var ovOnly in new[] { false, true })
        {
            RunAutoChain(true, false, PowerLineStatus.Online, false, WindowsPowerMode.BestPowerEfficiency,
                ovOnly, PerformanceReadiness.Ready, null, true, true,
                out var p, out var ao, out var pr, out var bw, out var sc);
            Assert(p is null && ao is null && pr == 0 && bw == 0 && sc == 0,
                "HUNTER ignores auto BestPerformance regardless of overlayOnly or battery");
        }

        // Case 2: Low battery (<20%) on AC blocks BestPerformance even with overlayOnly=true, arms pending, steps saver->balanced.
        foreach (var ovOnly in new[] { false, true })
        {
            RunAutoChain(false, false, PowerLineStatus.Online, false, WindowsPowerMode.BestPowerEfficiency,
                ovOnly, PerformanceReadiness.Unavailable, null, true, true,
                out var p, out var ao, out var pr, out var bw, out var sc);
            Assert(p == true && ao == WindowsPowerMode.Balanced && pr == 0 && bw == 0 && sc == 0,
                "low battery on AC waits without probing BIOS or setting BestPerformance");
        }

        // Case 3: Low battery on AC with PerformanceModeActive=true leaves overlay untouched and arms pending.
        RunAutoChain(false, false, PowerLineStatus.Online, true, WindowsPowerMode.Balanced,
            true, PerformanceReadiness.Unavailable, null, true, true,
            out var pActiveWait, out var aoActiveWait, out var prActiveWait, out var bwActiveWait, out _);
        Assert(pActiveWait == true && aoActiveWait is null && prActiveWait == 0 && bwActiveWait == 0,
            "low battery exitAttempted keeps pending armed without BestPerformance overlay");

        // Case 4: Eligible AC + overlayOnly=true applies only Windows BestPerformance without probing BIOS.
        RunAutoChain(false, true, PowerLineStatus.Online, false, WindowsPowerMode.Balanced,
            true, PerformanceReadiness.Ready, null, true, true,
            out var pOv, out var aoOv, out var prOv, out var bwOv, out var scOv);
        Assert(pOv == false && aoOv == WindowsPowerMode.BestPerformance && prOv == 0 && bwOv == 0 && scOv == 0,
            "overlayOnly when eligible sets Windows BestPerformance without probing BIOS");

        // Case 5: Eligible AC + Unavailable probe falls back to Windows BestPerformance only.
        RunAutoChain(false, true, PowerLineStatus.Online, false, WindowsPowerMode.Balanced,
            false, PerformanceReadiness.Unavailable, null, true, true,
            out var pUnavail, out var aoUnavail, out var prUnavail, out var bwUnavail, out var scUnavail);
        Assert(pUnavail == false && aoUnavail == WindowsPowerMode.BestPerformance && prUnavail == 1 && bwUnavail == 0 && scUnavail == 0,
            "Unavailable BIOS probe falls back to Windows BestPerformance");

        // Case 6: Battery drops below 20% or HUNTER turns on during probe -> re-checked before writing.
        {
            var canEn = true;
            bool? p = null; WindowsPowerMode? ao = null; var bw = 0;
            PerformanceModePolicy.ExecuteAutoBestPerformanceAsync(
                () => false, () => canEn, () => PowerLineStatus.Online, () => false, () => WindowsPowerMode.BestPowerEfficiency,
                v => p = v, m => ao = m, () => { }, false,
                () => { canEn = false; return Task.FromResult(PerformanceReadiness.Ready); },
                () => true, () => { bw++; return Task.FromResult(true); }).GetAwaiter().GetResult();
            Assert(p == true && ao == WindowsPowerMode.Balanced && bw == 0,
                "battery drop during probe arms pending and skips BIOS/BestPerformance");
        }
        {
            var hunterOn = false;
            bool? p = null; WindowsPowerMode? ao = null; var bw = 0;
            PerformanceModePolicy.ExecuteAutoBestPerformanceAsync(
                () => hunterOn, () => true, () => PowerLineStatus.Online, () => false, () => WindowsPowerMode.Balanced,
                v => p = v, m => ao = m, () => { }, false,
                () => { hunterOn = true; return Task.FromResult(PerformanceReadiness.Ready); },
                () => true, () => { bw++; return Task.FromResult(true); }).GetAwaiter().GetResult();
            Assert(p is null && ao is null && bw == 0,
                "HUNTER activation during probe aborts auto switch cleanly");
        }

        // Case 7: Superseded during probe leaves pending untouched.
        RunAutoChain(false, true, PowerLineStatus.Online, false, WindowsPowerMode.Balanced,
            false, PerformanceReadiness.Superseded, null, true, true,
            out var pSup, out var aoSup, out _, out var bwSup, out _);
        Assert(pSup is null && aoSup is null && bwSup == 0,
            "Superseded probe leaves pending AC flag untouched");

        // Case 8: BIOS enable failure falls back to overlay only when conditions remain valid.
        RunAutoChain(false, true, PowerLineStatus.Online, false, WindowsPowerMode.Balanced,
            false, PerformanceReadiness.Ready, null, false, true,
            out var pFail, out var aoFail, out _, out var bwFail, out _);
        Assert(pFail == false && aoFail == WindowsPowerMode.BestPerformance && bwFail == 1,
            "failed BIOS enable falls back to Windows BestPerformance");
        {
            var canEn = true; WindowsPowerMode? ao = null;
            PerformanceModePolicy.ExecuteAutoBestPerformanceAsync(
                () => false, () => canEn, () => PowerLineStatus.Online, () => false, () => WindowsPowerMode.Balanced,
                _ => { }, m => ao = m, () => { }, false,
                () => Task.FromResult(PerformanceReadiness.Ready),
                () => true, () => { canEn = false; return Task.FromResult(false); }).GetAwaiter().GetResult();
            Assert(ao is null, "failed BIOS enable skips BestPerformance overlay once battery drops");
        }

        // Case 9: Already active BIOS performance syncs overlay without redundant enable write.
        RunAutoChain(false, true, PowerLineStatus.Online, true, WindowsPowerMode.Balanced,
            false, PerformanceReadiness.Ready, null, true, true,
            out var pAlready, out var aoAlready, out var prAlready, out var bwAlready, out var scAlready);
        Assert(pAlready == false && aoAlready is null && prAlready == 1 && bwAlready == 0 && scAlready == 1,
            "already-active BIOS performance skips redundant enable and syncs overlay");

        // Preflight call-chain matrix for manual/auto Windows power mode binding (ResolveBeforeBiosWriteAsync).
        WindowsPowerMode? pfOverlay = null;
        var pfNotified = 0;
        var pfRes = PerformanceApplyService.ResolveBeforeBiosWriteAsync(
            enablePerformance: true, WindowsPowerMode.BestPerformance, manual: true,
            _ => Task.FromResult(PerformanceReadiness.Unavailable), () => true,
            () => mraDown, () => false, () => (true, string.Empty),
            m => { pfOverlay = m; return true; }, () => pfNotified++).GetAwaiter().GetResult();
        Assert(pfRes is { Kind: PerformanceApplyKind.WindowsOnly }
            && pfOverlay == WindowsPowerMode.BestPerformance && pfNotified == 1,
            "manual Windows BestPerformance still applies overlay when BIOS retry stays Unavailable");

        pfOverlay = null; pfNotified = 0;
        var pfLowBat = PerformanceApplyService.ResolveBeforeBiosWriteAsync(
            enablePerformance: true, WindowsPowerMode.BestPerformance, manual: true,
            _ => Task.FromResult(PerformanceReadiness.Unavailable), () => true,
            () => mraDown, () => false, () => (false, "low battery"),
            m => { pfOverlay = m; return true; }, () => pfNotified++).GetAwaiter().GetResult();
        Assert(pfLowBat is { Kind: PerformanceApplyKind.Rejected } && pfOverlay is null && pfNotified == 0,
            "manual BestPerformance fallback skips overlay when battery dropped below 20%");

        pfOverlay = null; pfNotified = 0;
        var pfBalHunter = PerformanceApplyService.ResolveBeforeBiosWriteAsync(
            enablePerformance: false, WindowsPowerMode.Balanced, manual: true,
            _ => Task.FromResult(PerformanceReadiness.Unavailable), () => true,
            () => mraDown, () => true, () => (false, "offline"),
            m => { pfOverlay = m; return true; }, () => pfNotified++).GetAwaiter().GetResult();
        Assert(pfBalHunter is { Kind: PerformanceApplyKind.WindowsOnly }
            && pfOverlay == WindowsPowerMode.Balanced && pfNotified == 1,
            "Balanced overlay fallback still applies during HUNTER or offline");

        pfOverlay = null; pfNotified = 0;
        var pfNoTask = PerformanceApplyService.ResolveBeforeBiosWriteAsync(
            enablePerformance: true, WindowsPowerMode.BestPerformance, manual: true,
            intent => PerformanceProbePolicy.PrepareAsync(intent, () => mraDown, () => true,
                () => Task.FromResult(false), null, () => false),
            () => true, () => mraDown, () => false, () => (true, string.Empty),
            m => { pfOverlay = m; return true; }, () => pfNotified++).GetAwaiter().GetResult();
        Assert(pfNoTask is null && pfOverlay is null,
            "manual Unavailable without tasks clears preflight so UAC fallback can run");

        var autoExit = PerformanceApplyService.ResolveBeforeBiosWriteAsync(
            enablePerformance: false, WindowsPowerMode.Balanced, manual: false,
            intent => PerformanceProbePolicy.PrepareAsync(intent, () => mraDown, () => true,
                () => throw new Exception("missing task"), null, () => false),
            () => true, () => mraDown, () => false, () => (false, string.Empty),
            m => { pfOverlay = m; return true; }, () => pfNotified++).GetAwaiter().GetResult();
        Assert(autoExit is { Kind: PerformanceApplyKind.WindowsOnly } && pfOverlay == WindowsPowerMode.Balanced
            && pfNotified == 1, "panel automatic exit without a task stays independent of UAC repair");
        pfOverlay = null; pfNotified = 0;

        var pfDead = PerformanceApplyService.ResolveBeforeBiosWriteAsync(
            enablePerformance: true, WindowsPowerMode.BestPerformance, manual: true,
            _ => Task.FromResult(PerformanceReadiness.Ready), () => false,
            () => mraCaps, () => false, () => (true, string.Empty),
            m => { pfOverlay = m; return true; }, () => pfNotified++).GetAwaiter().GetResult();
        Assert(pfDead is { Kind: PerformanceApplyKind.ConditionsChanged } && pfOverlay is null,
            "disposed page aborts before overlay or BIOS write");

        pfOverlay = null; pfNotified = 0;
        var pfRej = PerformanceApplyService.ResolveBeforeBiosWriteAsync(
            enablePerformance: true, WindowsPowerMode.BestPerformance, manual: true,
            _ => Task.FromResult(PerformanceReadiness.Unsupported), () => true,
            () => mraRejected, () => false, () => (true, string.Empty),
            m => { pfOverlay = m; return true; }, () => pfNotified++).GetAwaiter().GetResult();
        Assert(pfRej is { Kind: PerformanceApplyKind.WindowsOnly }
            && pfOverlay == WindowsPowerMode.BestPerformance && pfNotified == 1,
            "explicit BIOS rejection keeps manual Windows power mode working independently");

        // HUNTER stays read-only across all models.
        Assert(mraCaps.Get(HardwareFeature.SpecialPerformance).Write == HardwareCapabilityState.Unsupported,
            "special performance extension (HUNTER) is always read-only");
        var hunterCaps = HardwareCapabilitiesReader.Evaluate(mra, mraRecord, true, t0, true, false, hunterModeActive: true, t0);
        AssertEqual(hunterCaps.Get(HardwareFeature.SpecialPerformance).Read, HardwareCapabilityState.Supported,
            "active HUNTER is observable independently");
        Assert(hunterCaps.ShouldExpose(HardwareFeature.SpecialPerformance), "read-only HUNTER indicator can display");
    }
}
