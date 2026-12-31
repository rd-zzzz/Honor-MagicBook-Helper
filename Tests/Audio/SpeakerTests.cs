namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static void VerifySpeakerProtocols()
    {
        AssertEqual(SpeakerEffectController.ResolveBackendKind(true, true, true), SpeakerBackendKind.Nahimic, "Nahimic priority 1");
        AssertEqual(SpeakerEffectController.ResolveBackendKind(false, true, true), SpeakerBackendKind.HonorHisten, "Histen priority 2");
        AssertEqual(SpeakerEffectController.ResolveBackendKind(false, false, true), SpeakerBackendKind.Awinic, "Awinic priority 3");
        AssertEqual(SpeakerEffectController.ResolveBackendKind(false, false, false), SpeakerBackendKind.None, "None when all absent");

        AssertEqual(SpeakerEffectController.HistenValueFor(AudioProfile.Music), 1, "Music -> 1");
        AssertEqual(SpeakerEffectController.HistenValueFor(AudioProfile.Game), 2, "Game -> 2");
        AssertEqual(SpeakerEffectController.HistenValueFor(AudioProfile.Movie), 3, "Movie -> 3");
        AssertEqual(SpeakerEffectController.HistenValueFor(AudioProfile.Call), 4, "Call -> 4");
        AssertEqual(SpeakerEffectController.HistenValueFor(AudioProfile.Smart), 5, "Smart/Standard -> 5");

        foreach (var profile in SpeakerEffectController.Profiles)
            AssertEqual(SpeakerEffectController.ProfileFromHistenValue(SpeakerEffectController.HistenValueFor(profile)), profile, $"Histen round-trip {profile}");
        Assert(SpeakerEffectController.ProfileFromHistenValue(8) is null, "OS Turbo mode 8 is not a preset");
        Assert(SpeakerEffectController.ProfileFromHistenValue(11) is null, "Spatial audio 11 is not a preset");
        AssertEqual(SpeakerEffectController.ClassifyHistenSpeakerMode(1), HistenModeKind.Preset, "Histen 1 is preset");
        AssertEqual(SpeakerEffectController.ClassifyHistenSpeakerMode(5), HistenModeKind.Preset, "Histen 5 is preset");
        AssertEqual(SpeakerEffectController.ClassifyHistenSpeakerMode(8), HistenModeKind.Stereo, "Histen 8 is dual-mode stereo");
        AssertEqual(SpeakerEffectController.ClassifyHistenSpeakerMode(11), HistenModeKind.Spatial, "Histen 11 is spatial audio");
        AssertEqual(SpeakerEffectController.ClassifyHistenSpeakerMode(19), HistenModeKind.Unknown, "Histen 19 is unknown");
        Assert(SpeakerEffectController.IsValidHistenHeadphoneMode(0) && SpeakerEffectController.IsValidHistenHeadphoneMode(14), "HonorHpAPO valid bounds");
        Assert(!SpeakerEffectController.IsValidHistenHeadphoneMode(-1) && !SpeakerEffectController.IsValidHistenHeadphoneMode(15), "HonorHpAPO out-of-range rejected");
        AssertEqual(SpeakerEffectController.RemapHistenHeadphoneMode(10), 1, "HonorHpAPO 10 -> 1");
        AssertEqual(SpeakerEffectController.RemapHistenHeadphoneMode(11), 2, "HonorHpAPO 11 -> 2");
        AssertEqual(SpeakerEffectController.RemapHistenHeadphoneMode(12), 3, "HonorHpAPO 12 -> 3");
        AssertEqual(SpeakerEffectController.RemapHistenHeadphoneMode(13), 4, "HonorHpAPO 13 -> 4");
        AssertEqual(SpeakerEffectController.RemapHistenHeadphoneMode(5), 5, "HonorHpAPO 5 passes through");
        AssertEqual(SpeakerEffectController.RemapHistenHeadphoneMode(15), -1, "HonorHpAPO 15 returns -1");
        Assert(SpeakerEffectController.IsHistenHeadphoneSpatial(5), "HonorHpAPO 5 is spatial");
        Assert(!SpeakerEffectController.IsHistenHeadphoneSpatial(4), "HonorHpAPO 4 is not spatial");

        AssertEqual(SpeakerEffectController.ResolveBackendKind(false, false, false, true), SpeakerBackendKind.DtsXUltra, "DTS priority 4");
        AssertEqual(SpeakerEffectController.ResolveBackendKind(false, false, true, true), SpeakerBackendKind.Awinic, "Awinic beats DTS");
        AssertEqual(DtsAudioRpc.ModeFor(AudioProfile.Music), (ushort)0, "DTS Music -> 0");
        AssertEqual(DtsAudioRpc.ModeFor(AudioProfile.Movie), (ushort)1, "DTS Movie -> 1");
        AssertEqual(DtsAudioRpc.ModeFor(AudioProfile.Call), (ushort)2, "DTS Call -> 2");
        AssertEqual(DtsAudioRpc.ModeFor(AudioProfile.Game), (ushort)5, "DTS Game -> 5");
        AssertEqual(DtsAudioRpc.ModeFor(AudioProfile.Smart), (ushort)8, "DTS Smart/Auto -> 8");
        AssertEqual(DtsAudioRpc.ProfileFromMode(3), AudioProfile.Game, "DTS Game1 -> Game");
        AssertEqual(DtsAudioRpc.ProfileFromMode(4), AudioProfile.Game, "DTS Game2 -> Game");
        AssertEqual(DtsAudioRpc.ProfileFromMode(5), AudioProfile.Game, "DTS Game3 -> Game");
        Assert(DtsAudioRpc.ProfileFromMode(7) is null, "DTS Off -> null");
        Assert(DtsAudioRpc.ProfileFromMode(9) is null, "DTS Unlicensed -> null");
        var dtsCtx = Enumerable.Range(1, 20).Select(i => (byte)i).ToArray();
        var dtsReq = DtsAudioRpc.EncodeSetModeRequest(dtsCtx, 5);
        AssertEqual(dtsReq.Length, 22, "DTS SetOperatingMode request length");
        AssertEqual(dtsReq[20], (byte)5, "DTS mode low byte");
        AssertEqual(dtsReq[21], (byte)0, "DTS mode high byte");
        Assert(DtsAudioRpc.TryDecodeSetModeResponse([1], out var dtsSetOk) && dtsSetOk, "DTS set success decoded");
        Assert(DtsAudioRpc.TryDecodeSetModeResponse([0], out dtsSetOk) && !dtsSetOk, "DTS set failure decoded");
        Assert(!DtsAudioRpc.TryDecodeSetModeResponse([], out _), "DTS empty set response rejected");
        Assert(DtsAudioRpc.TryDecodeGetModeResponse([0x05, 0x00, 0x01], out var dtsMode, out var dtsGetOk)
            && dtsMode == 5 && dtsGetOk, "DTS get response decoded");
        Assert(!DtsAudioRpc.TryDecodeGetModeResponse([0x05, 0x00], out _, out _), "DTS short get response rejected");
        Assert(DtsAudioRpc.IsValidContextHandle(dtsCtx), "Non-zero DTS context handle accepted");
        Assert(!DtsAudioRpc.IsValidContextHandle(new byte[20]), "Zero DTS context handle rejected");
        Assert(!DtsAudioRpc.ShouldRetryProbeAfterFailure(serviceAbsent: true, 0, 100_000), "Absent DTS service never retries");
        Assert(DtsAudioRpc.ShouldRetryProbeAfterFailure(serviceAbsent: false, 0, 1_000), "Unprobed DTS service retries");
        Assert(!DtsAudioRpc.ShouldRetryProbeAfterFailure(serviceAbsent: false, 1_000, 30_000), "Transient DTS failure respects cooldown");
        Assert(!DtsAudioRpc.ShouldRetryProbeAfterFailure(serviceAbsent: false, 1_000, 60_000), "DTS transient cooldown still blocks at 59 seconds");
        Assert(DtsAudioRpc.ShouldRetryProbeAfterFailure(serviceAbsent: false, 1_000, 61_000), "Transient DTS failure retries after cooldown");
        Assert(!DtsAudioRpc.ShouldAllowBackgroundProbeRetry(1_000, 5_000, 0), "Active DTS probe does not retry early");
        Assert(DtsAudioRpc.ShouldAllowBackgroundProbeRetry(1_000, 20_000, 0), "Stalled DTS probe allows bounded retry");
        Assert(!DtsAudioRpc.ShouldAllowBackgroundProbeRetry(1_000, 20_000, DtsAudioRpc.MaxStuckBackgroundProbes), "Stalled DTS probe stops at retry cap");
    }

    private static void VerifyBackendSelection()
    {
        // Operating mode boundary: PC Manager accepts 0..8 and treats 9+ as not ready.
        Assert(DtsAudioRpc.IsSupportedMode(0) && DtsAudioRpc.IsSupportedMode(8), "DTS modes 0 and 8 are supported");
        Assert(!DtsAudioRpc.IsSupportedMode(9) && !DtsAudioRpc.IsSupportedMode(10), "DTS modes above 8 are not ready");
        Assert(!DtsAudioRpc.IsSupportedMode(-1), "Negative DTS mode is rejected");

        // Probe generations: stale background results are ignored, while direct observations win.
        Assert(DtsAudioRpc.IsActiveProbeResult(3, 3), "Matching probe generation is accepted");
        Assert(!DtsAudioRpc.IsActiveProbeResult(2, 3), "Older probe generation is ignored");
        Assert(DtsAudioRpc.ShouldStoreCachedProfile(4, 4), "Profile generation match allows cached read");
        Assert(!DtsAudioRpc.ShouldStoreCachedProfile(3, 4), "Stale profile generation is rejected");
        Assert(DtsAudioRpc.ShouldFallbackToCachedProfile(LocalRpcClient.RpcAccessDenied),
            "Access-denied DTS read falls back to cached profile");
        Assert(!DtsAudioRpc.ShouldFallbackToCachedProfile(LocalRpcClient.RpcSuccess),
            "Other DTS read failures do not use cached profile");

        // Availability transitions.
        var initialProbe = DtsAvailabilityState.Initial;
        Assert(!initialProbe.Available && !initialProbe.ServiceAbsent, "Initial DTS availability is unknown");
        var readyProbe = DtsAudioRpc.ApplyProbeOutcome(initialProbe, DtsProbeOutcome.Ready, "ready", AudioProfile.Game, 1_000);
        Assert(readyProbe.Available && readyProbe.Ready && !readyProbe.NeedsElevation
            && readyProbe.Profile == AudioProfile.Game && readyProbe.LastFalseProbeTick == 0,
            "Ready probe becomes available with profile");
        var needsElevationProbe = DtsAudioRpc.ApplyProbeOutcome(readyProbe, DtsProbeOutcome.NeedsElevation, "access denied", null, 2_000);
        Assert(needsElevationProbe.Available && needsElevationProbe.NeedsElevation && !needsElevationProbe.Ready
            && needsElevationProbe.Profile == AudioProfile.Game,
            "Access denied probe becomes available needing elevation");
        var stoppedProbe = DtsAudioRpc.ApplyProbeOutcome(readyProbe, DtsProbeOutcome.ServiceStopped, "service=Stopped", null, 2_000);
        Assert(!stoppedProbe.Available && !stoppedProbe.ServiceAbsent && stoppedProbe.Profile is null
            && stoppedProbe.LastFalseProbeTick == 2_000,
            "Stopped service clears availability and profile");
        var transientAfterReady = DtsAudioRpc.ApplyProbeOutcome(readyProbe, DtsProbeOutcome.TransientFailure, "connect failed", null, 2_000);
        Assert(transientAfterReady.Available && transientAfterReady.Ready
            && transientAfterReady.Profile == AudioProfile.Game && transientAfterReady.LastFalseProbeTick == 0,
            "Transient failure preserves a confirmed ready backend");
        var transientAfterStopped = DtsAudioRpc.ApplyProbeOutcome(stoppedProbe, DtsProbeOutcome.TransientFailure, "connect failed", null, 3_000);
        Assert(!transientAfterStopped.Available && transientAfterStopped.Profile is null
            && transientAfterStopped.LastFalseProbeTick == 3_000,
            "Transient failure after loss stays unavailable with cooldown");
        var notReadyProbe = DtsAudioRpc.ApplyProbeOutcome(readyProbe, DtsProbeOutcome.NotReady, "not ready (raw=9)", null, 2_000);
        Assert(!notReadyProbe.Available && notReadyProbe.Profile is null && notReadyProbe.LastFalseProbeTick == 2_000,
            "Mode above 8 clears availability and profile");
        var absentProbe = DtsAudioRpc.ApplyProbeOutcome(readyProbe, DtsProbeOutcome.ServiceAbsent, "service=absent", null, 2_000);
        Assert(!absentProbe.Available && absentProbe.ServiceAbsent && absentProbe.Profile is null && absentProbe.LastFalseProbeTick == 0,
            "Absent service becomes permanently unavailable");
        var absentTransient = DtsAudioRpc.ApplyProbeOutcome(absentProbe, DtsProbeOutcome.TransientFailure, "query error", null, 3_000);
        Assert(absentTransient.ServiceAbsent && !absentTransient.Available, "Transient failure keeps absent permanent");

        // Registry backend short-circuits the lazy DTS probe.
        var dtsProbeCalls = 0;
        AssertEqual(
            SpeakerEffectController.ResolveBackendKind(false, false, false, () => { dtsProbeCalls++; return true; }),
            SpeakerBackendKind.DtsXUltra,
            "DTS backend evaluated only when no registry backend exists");
        AssertEqual(dtsProbeCalls, 1, "DTS probe invoked for registry-less machine");
        dtsProbeCalls = 0;
        AssertEqual(
            SpeakerEffectController.ResolveBackendKind(true, false, false, () => { dtsProbeCalls++; return true; }),
            SpeakerBackendKind.Nahimic,
            "Registry backend takes precedence over DTS");
        AssertEqual(dtsProbeCalls, 0, "DTS probe skipped when registry backend exists");

        // Confirmed privileged write updates the cached DTS profile even if user-mode Read fails.
        DtsAudioRpc.RecordConfirmedProfile(AudioProfile.Movie);
        AssertEqual(DtsAudioRpc.CachedProfile, AudioProfile.Movie, "Confirmed DTS write updates cached profile");

        // DTS direct writes are single-flight so a timed-out native call cannot pile up threads.
        Assert(AudioController.TryBeginDtsWrite(), "First DTS write acquires the single-flight guard");
        Assert(!AudioController.TryBeginDtsWrite(), "Second overlapping DTS write is rejected");
        AudioController.EndDtsWrite();
        Assert(AudioController.TryBeginDtsWrite(), "DTS write guard can be re-acquired after completion");
        AudioController.EndDtsWrite();

        Assert(SpeakerEffectController.IsValidHistenMode(0) && SpeakerEffectController.IsValidHistenMode(18), "Histen bounds 0..18");
        Assert(!SpeakerEffectController.IsValidHistenMode(-1) && !SpeakerEffectController.IsValidHistenMode(19), "Histen out-of-range rejected");
        Assert(SpeakerEffectController.IsValidAwinicMode(0) && SpeakerEffectController.IsValidAwinicMode(15), "Awinic bounds 0..15");
        Assert(!SpeakerEffectController.IsValidAwinicMode(-1) && !SpeakerEffectController.IsValidAwinicMode(16), "Awinic out-of-range rejected");
    }

    private static void VerifyNahimicWrites()
    {
        // NahimicAudio.WriteCore prefers NSControl COM and falls back only on failure or readback mismatch.
        var fallbackCalls = 0;
        Guid seenGuid = Guid.Empty;
        NahimicAudio.WriteCore(
            AudioProfile.Movie,
            guid => { seenGuid = guid; return true; },
            _ => fallbackCalls++,
            () => NahimicAudio.ProfileId(AudioProfile.Movie).ToLowerInvariant(),
            _ => { });
        AssertEqual(seenGuid, Guid.Parse(NahimicAudio.ProfileId(AudioProfile.Movie)), "COM path receives target profile GUID");
        AssertEqual(fallbackCalls, 0, "Matching COM readback skips registry fallback");

        fallbackCalls = 0;
        NahimicAudio.WriteCore(
            AudioProfile.Call,
            _ => false,
            _ => fallbackCalls++,
            () => NahimicAudio.ProfileId(AudioProfile.Smart),
            _ => { });
        AssertEqual(fallbackCalls, 1, "COM failure falls back to registry write");

        fallbackCalls = 0;
        NahimicAudio.WriteCore(
            AudioProfile.Game,
            _ => true,
            _ => fallbackCalls++,
            () => NahimicAudio.ProfileId(AudioProfile.Smart),
            _ => { });
        AssertEqual(fallbackCalls, 1, "COM readback mismatch falls back to registry write");

        var comCalls = 0;
        fallbackCalls = 0;
        var invalidThrew = false;
        try
        {
            NahimicAudio.WriteCore(
                (AudioProfile)99,
                _ => { comCalls++; return true; },
                _ => fallbackCalls++,
                () => null,
                _ => { });
        }
        catch (ArgumentOutOfRangeException)
        {
            invalidThrew = true;
        }
        Assert(invalidThrew && comCalls == 0 && fallbackCalls == 0, "Undefined AudioProfile rejected before COM or fallback");
    }

    private static void VerifyProfileRollback()
    {
        // Histen + Awinic write rolls back Histen when Awinic fails, or logs partial commit.
        var histenWrites = new List<int>();
        var awinicWrites = new List<int>();
        var logs = new List<string>();
        var rollbackThrew = false;
        try
        {
            SpeakerEffectController.WriteHistenWithAwinic(
                previousHisten: 1, value: 3, syncAwinic: true,
                writeHisten: histenWrites.Add,
                writeAwinic: _ => throw new InvalidOperationException("awinic fail"),
                logError: logs.Add);
        }
        catch (PrivilegedCommandException) { rollbackThrew = true; }
        Assert(rollbackThrew, "Awinic failure throws PrivilegedCommandException");
        Assert(histenWrites.SequenceEqual([3, 1]), "Histen rolled back to previous value 1");
        Assert(logs.Any(l => l.Contains("rolled back", StringComparison.OrdinalIgnoreCase)), "rollback logged");

        histenWrites.Clear();
        logs.Clear();
        var partialThrew = false;
        try
        {
            SpeakerEffectController.WriteHistenWithAwinic(
                previousHisten: null, value: 3, syncAwinic: true,
                writeHisten: histenWrites.Add,
                writeAwinic: _ => throw new InvalidOperationException("awinic fail"),
                logError: logs.Add);
        }
        catch (PrivilegedCommandException) { partialThrew = true; }
        Assert(partialThrew && histenWrites.SequenceEqual([3]), "no previous value skips rollback");
        Assert(logs.Any(l => l.Contains("partial commit", StringComparison.OrdinalIgnoreCase)),
            "partial commit logged");

        histenWrites.Clear();
        awinicWrites.Clear();
        SpeakerEffectController.WriteHistenWithAwinic(
            previousHisten: 1, value: 2, syncAwinic: true,
            writeHisten: histenWrites.Add,
            writeAwinic: awinicWrites.Add,
            logError: logs.Add);
        Assert(histenWrites.SequenceEqual([2]) && awinicWrites.SequenceEqual([2]), "success writes both keys once");
    }

    private static void VerifyDtsRecovery()
    {
        // RecordConfirmedProfile restores availability after NotReady/Stopped.
        var stateField = typeof(DtsAudioRpc).GetField("_state", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        var previousDtsState = stateField.GetValue(null);
        var eventCount = 0;
        Action dtsHandler = () => eventCount++;
        DtsAudioRpc.BackendResolved += dtsHandler;
        try
        {
            var notReady = DtsAudioRpc.ApplyProbeOutcome(
                new DtsAvailabilityState(false, true, false, AudioProfile.Music, "ready", 0),
                DtsProbeOutcome.NotReady, "not ready", null, 1000);
            Assert(!notReady.Available, "NotReady clears Available");
            stateField.SetValue(null, notReady);
            DtsAudioRpc.RecordConfirmedProfile(AudioProfile.Movie);
            Assert(DtsAudioRpc.IsConfirmedAvailable, "RecordConfirmedProfile restores Available");
            AssertEqual(DtsAudioRpc.CachedProfile, (AudioProfile?)AudioProfile.Movie,
                "RecordConfirmedProfile stores new profile");
            AssertEqual(eventCount, 1, "NotReady -> confirmed transition raises BackendResolved once");
            DtsAudioRpc.RecordConfirmedProfile(AudioProfile.Game);
            AssertEqual(eventCount, 1, "already-available update does not re-raise BackendResolved");
        }
        finally
        {
            DtsAudioRpc.BackendResolved -= dtsHandler;
            stateField.SetValue(null, previousDtsState);
        }
    }
}
