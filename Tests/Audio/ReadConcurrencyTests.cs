namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static void VerifyCallNoiseToggleRead()
    {
        var reader = new CallNoiseReductionController.SingleFlightBoolReader();
        using var release = new ManualResetEventSlim();
        var live = reader.ReadSharedAsync(() =>
        {
            Assert(release.Wait(TimeSpan.FromSeconds(5)), "live call noise read was not released");
            return null;
        });
        var targets = new List<bool>();
        Task<(HardwareApplyOutcome, string?)> Apply(bool target)
        {
            targets.Add(target);
            AudioController.EndCallNoiseWrite();
            return Task.FromResult<(HardwareApplyOutcome, string?)>((HardwareApplyOutcome.Applied, null));
        }

        Task<bool?> Read(TimeSpan timeout) => AudioController.ReadCallNoiseReductionAsync(
            () => reader.ReadSharedAsync(() => throw new Exception("duplicate live read")), timeout);

        try
        {
            AssertEqual(reader.ReadOrCached(() => false, () => true), (bool?)true, "nonblocking read sees a stale display value");
            var refresh = Read(TimeSpan.FromSeconds(5));
            Assert(!refresh.IsCompleted, "background refresh waits for the live value");

            var timedOut = AudioController.ToggleCallNoiseReductionCoreAsync(
                () => Read(TimeSpan.Zero), () => true, Apply).GetAwaiter().GetResult();
            AssertEqual(timedOut.Outcome, HardwareApplyOutcome.Failed, "reading timeout returns a failure");
            Assert(!AudioController.IsCallNoiseWriteInFlight && !live.IsCompleted && targets.Count == 0,
                "reading timeout frees the write slot without terminating the shared read or issuing a write");

            var retried = AudioController.ToggleCallNoiseReductionCoreAsync(
                () => Read(TimeSpan.FromSeconds(5)), () => true, Apply);
            Assert(AudioController.IsCallNoiseWriteInFlight && !retried.IsCompleted, "retry holds the write slot while joining the same read");
            Assert(!AudioController.TryBeginCallNoiseWrite(), "device-change replay cannot intervene during target selection");
            release.Set();
            AssertEqual(refresh.GetAwaiter().GetResult(), (bool?)null, "refresh discards the stale display value");
            AssertEqual(retried.GetAwaiter().GetResult().Outcome, HardwareApplyOutcome.Failed, "an unknown live state cannot choose a target");
            Assert(targets.Count == 0 && !AudioController.IsCallNoiseWriteInFlight, "late and unknown reads issue no write");

            var removed = AudioController.ToggleCallNoiseReductionCoreAsync(
                () => Task.FromResult<bool?>(true), () => false, Apply).GetAwaiter().GetResult();
            Assert(removed.Target is null && targets.Count == 0 && !AudioController.IsCallNoiseWriteInFlight,
                "a removed tile cannot apply a target resolved by its old read");

            var recovered = AudioController.ToggleCallNoiseReductionCoreAsync(
                () => Task.FromResult<bool?>(false), () => true, Apply).GetAwaiter().GetResult();
            AssertEqual(recovered.Outcome, HardwareApplyOutcome.Applied, "a successful read recovers the toggle");
            Assert(targets.SequenceEqual(new[] { true }), "only the inverse of the current live value is written");
        }
        finally
        {
            release.Set();
            live.GetAwaiter().GetResult();
        }
    }

    private static void VerifyMicMuteReadBurst()
    {
        var reads = new MicMuteService.MuteStateReads();
        using var release = new ManualResetEventSlim();
        var count = 0;
        bool? Read()
        {
            if (Interlocked.Increment(ref count) == 1)
            {
                Assert(release.Wait(TimeSpan.FromSeconds(5)), "microphone read was not released");
                throw new InvalidOperationException("simulated capture error");
            }
            return true;
        }

        var first = reads.ReadAsync(Read);
        var followUp = reads.ReadAsync(Read);
        try
        {
            for (var i = 0; i < 20; i++)
                Assert(ReferenceEquals(followUp, reads.ReadAsync(Read)), "a burst shares a single pending microphone read");
            Assert(!first.IsCompleted && !followUp.IsCompleted, "no follow-up can finish while the first native read is stalled");
        }
        finally
        {
            release.Set();
        }

        try
        {
            first.GetAwaiter().GetResult();
            throw new Exception("the first microphone read should fail");
        }
        catch (InvalidOperationException exception) when (exception.Message == "simulated capture error")
        {
        }
        AssertEqual(followUp.GetAwaiter().GetResult(), (bool?)true, "the queued read runs after a fault");
        AssertEqual(count, 2, "only the initial microphone read and one follow-up run");
    }

    private static void VerifyTimeoutAndReentry()
    {
        // timeouts map to Busy (unconfirmed), not deterministic rejection, and microphone single-flight rejects re-entry.
        var (dtsTimeoutOutcome, dtsTimeoutError) = AudioController.MapDtsWriteException(new TimeoutException());
        AssertEqual(dtsTimeoutOutcome, HardwareApplyOutcome.Busy, "DTS timeout maps to Busy");
        Assert(dtsTimeoutError is not null && !dtsTimeoutError.Contains("did not accept", StringComparison.OrdinalIgnoreCase)
            && !dtsTimeoutError.Contains("没有接受", StringComparison.Ordinal),
            "DTS timeout wording does not claim rejection");
        var (dtsFailOutcome, _) = AudioController.MapDtsWriteException(new InvalidOperationException("boom"));
        AssertEqual(dtsFailOutcome, HardwareApplyOutcome.Failed, "DTS non-timeout exception maps to Failed");

        var (micTimeoutOutcome, _) = AudioController.MapMicrophoneWriteException(new TimeoutException());
        AssertEqual(micTimeoutOutcome, HardwareApplyOutcome.Busy, "mic timeout maps to Busy");
        var (micFailOutcome, _) = AudioController.MapMicrophoneWriteException(new InvalidOperationException("boom"));
        AssertEqual(micFailOutcome, HardwareApplyOutcome.Failed, "mic non-timeout maps to Failed");

        Assert(AudioController.TryBeginMicrophoneWrite(), "first mic write acquires single-flight");
        try
        {
            Assert(!AudioController.TryBeginMicrophoneWrite(), "concurrent mic write rejected while active");
        }
        finally
        {
            AudioController.EndMicrophoneWrite();
        }
        Assert(AudioController.TryBeginMicrophoneWrite(), "mic single-flight released after end");
        AudioController.EndMicrophoneWrite();
    }
}
