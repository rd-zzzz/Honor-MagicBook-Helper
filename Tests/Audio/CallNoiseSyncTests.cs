namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static void VerifyCallNoiseSyncScheduling()
    {
        var clock = new ManualTimerProvider();
        var completed = new CallNoiseSyncOutcome(CallNoiseSyncAttemptResult.Completed);
        Func<CallNoiseSyncOutcome> runSync = () => completed;
        var calls = 0;
        var errors = 0;
        var subscriptions = 0;
        var unsubscriptions = 0;
        var failSubscribe = true;
        var backendAvailable = false;
        var probeInFlight = false;
        var writeInFlight = false;
        Action? backendResolved = null;
        Action? probeFailed = null;
        Action<bool, CallNoiseReductionWriteStatus>? writeCompleted = null;

        using var service = new CallNoiseSyncService(
            _ => { calls++; return runSync(); },
            () => backendAvailable,
            () => probeInFlight,
            () => 60,
            () => writeInFlight,
            (_, _) => errors++,
            (onResolved, onFailed, onCompleted) =>
            {
                if (failSubscribe)
                {
                    failSubscribe = false;
                    throw new InvalidOperationException("simulated subscription failure");
                }

                subscriptions++;
                backendResolved = onResolved;
                probeFailed = onFailed;
                writeCompleted = onCompleted;
            },
            (_, _, _) => unsubscriptions++,
            () => true,
            debounceMilliseconds: 20,
            busyRetryMilliseconds: 25,
            probeCooldownRetryMilliseconds: 25,
            readErrorRetryMilliseconds: 25,
            maxBusyRetries: 2,
            maxProbeCooldownRetries: 1,
            maxReadErrorRetries: 2,
            timeProvider: clock);

        void AdvanceAndCheck(int milliseconds, int expected, string scenario)
        {
            clock.Advance(milliseconds);
            AssertEqual(calls, expected, scenario);
        }

        void ScheduleAndRun(string reason)
        {
            calls = 0;
            service.ScheduleSync(reason);
            AdvanceAndCheck(19, 0, "sync cannot run before debounce expires");
            AdvanceAndCheck(1, 1, "sync runs at the scheduled debounce boundary");
        }

        service.Start();
        AssertEqual(subscriptions, 0, "failed start leaves no active subscription");
        AssertEqual(unsubscriptions, 1, "failed start unsubscribes");
        service.ScheduleSync("failed-start");
        AdvanceAndCheck(100, 0, "failed start cannot schedule replay");
        service.Start();
        service.Start();
        AssertEqual(subscriptions, 1, "start can recover and subscribes only once");

        runSync = () => throw new InvalidOperationException("simulated timer failure");
        ScheduleAndRun("throw-on-tick");
        AssertEqual(errors, 2, "one subscription error and one timer error were logged");
        runSync = () => completed;
        ScheduleAndRun("after-error");

        // Probe launched by this event waits for its own result.
        runSync = () => backendAvailable ? completed : new(
            CallNoiseSyncAttemptResult.DeferredNoBackend, CallNoiseProbeScheduleStatus.Started);
        probeInFlight = true;
        ScheduleAndRun("starts-probe");
        AdvanceAndCheck(200, 1, "a running probe does not schedule a blind retry");
        probeInFlight = false;
        probeFailed!.Invoke();
        AdvanceAndCheck(200, 1, "failure of the event's own probe ends replay");

        probeInFlight = true;
        ScheduleAndRun("starts-successful-probe");
        backendAvailable = true;
        probeInFlight = false;
        backendResolved!.Invoke();
        AdvanceAndCheck(20, 2, "backend resolution replays once");

        // Failure of an earlier probe allows one retry after its remaining cooldown.
        backendAvailable = false;
        probeInFlight = true;
        runSync = () => new(CallNoiseSyncAttemptResult.DeferredNoBackend,
            calls == 1 ? CallNoiseProbeScheduleStatus.InFlight : CallNoiseProbeScheduleStatus.Started);
        ScheduleAndRun("existing-probe");
        probeInFlight = false;
        probeFailed!.Invoke();
        AdvanceAndCheck(59, 1, "an existing probe's retry waits for the remaining cooldown");
        probeInFlight = true;
        AdvanceAndCheck(1, 2, "the delayed retry fires at the cooldown boundary");
        probeInFlight = false;
        probeFailed!.Invoke();
        AdvanceAndCheck(200, 2, "failure of the retried probe does not schedule another retry");

        writeInFlight = true;
        runSync = () => writeInFlight ? new(CallNoiseSyncAttemptResult.DeferredBusy) : completed;
        ScheduleAndRun("write-in-flight");
        writeInFlight = false;
        writeCompleted!.Invoke(true, CallNoiseReductionWriteStatus.Applied);
        AdvanceAndCheck(20, 2, "write completion replays at the debounce boundary");
        AdvanceAndCheck(200, 2, "write completion replaces the pending busy retry");

        writeInFlight = true;
        ScheduleAndRun("stuck-busy");
        AdvanceAndCheck(24, 1, "busy replay waits for the retry delay");
        AdvanceAndCheck(1, 2, "first busy retry fires");
        AdvanceAndCheck(25, 3, "second busy retry fires");
        AdvanceAndCheck(200, 3, "busy replay stops at its retry limit");
        writeInFlight = false;

        runSync = () => new(CallNoiseSyncAttemptResult.DeferredNoBackend, CallNoiseProbeScheduleStatus.Cooldown, 60);
        ScheduleAndRun("stay-cooldown");
        AdvanceAndCheck(59, 1, "the reported cooldown takes precedence over the default");
        AdvanceAndCheck(1, 2, "backend cooldown retries once");
        AdvanceAndCheck(200, 2, "backend cooldown respects its retry limit");

        runSync = () => new(CallNoiseSyncAttemptResult.DeferredReadError);
        ScheduleAndRun("read-error");
        AdvanceAndCheck(25, 2, "first read-error retry fires");
        AdvanceAndCheck(25, 3, "second read-error retry fires");
        AdvanceAndCheck(200, 3, "read-error replay stops at its retry limit");

        service.ScheduleSync("pending-at-dispose");
        service.Dispose();
        service.Dispose();
        AssertEqual(unsubscriptions, 2, "successful start is unsubscribed exactly once");
        backendResolved!.Invoke();
        probeFailed!.Invoke();
        writeCompleted!.Invoke(true, CallNoiseReductionWriteStatus.Applied);
        service.ScheduleSync("after-dispose");
        AdvanceAndCheck(200, 3, "dispose cancels pending replay and drops late callbacks");
    }

    private static void VerifyCallNoiseSyncSystemTimer()
    {
        var tick = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var service = new CallNoiseSyncService(
            reason =>
            {
                tick.TrySetResult(reason);
                return new CallNoiseSyncOutcome(CallNoiseSyncAttemptResult.Completed);
            },
            () => true, () => false, () => 0, () => false,
            (message, exception) => tick.TrySetException(new InvalidOperationException(message, exception)),
            (_, _, _) => { }, (_, _, _) => { }, () => true,
            debounceMilliseconds: 20,
            busyRetryMilliseconds: 25,
            probeCooldownRetryMilliseconds: 25,
            readErrorRetryMilliseconds: 25,
            maxBusyRetries: 0,
            maxProbeCooldownRetries: 0,
            maxReadErrorRetries: 0);

        service.Start();
        service.ScheduleSync("system-timer");
        AssertEqual(tick.Task.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult(), "system-timer",
            "the real system timer invokes the production debounce callback");
    }

    private sealed class ManualTimerProvider : TimeProvider
    {
        private TimeSpan _now;
        private ManualTimer? _timer;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Assert(_timer is null || _timer.IsDisposed, "there is only one active debounce timer");
            _timer = new ManualTimer(this, callback, state);
            _timer.Change(dueTime, period);
            return _timer;
        }

        internal void Advance(int milliseconds)
        {
            var target = _now + TimeSpan.FromMilliseconds(milliseconds);
            var ticks = 0;
            while (_timer is { Due: { } due } timer && due <= target)
            {
                Assert(++ticks <= 100, "the debounce callback must not loop at the same time");
                _now = due;
                timer.Fire();
            }
            _now = target;
        }

        private sealed class ManualTimer(ManualTimerProvider clock, TimerCallback callback, object? state) : ITimer
        {
            internal bool IsDisposed { get; private set; }
            internal TimeSpan? Due { get; private set; }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                if (IsDisposed)
                    return false;

                AssertEqual(period, Timeout.InfiniteTimeSpan, "debounce uses a one-shot timer");
                Due = dueTime == Timeout.InfiniteTimeSpan ? null : clock._now + dueTime;
                return true;
            }

            internal void Fire()
            {
                Due = null;
                callback(state);
            }

            public void Dispose()
            {
                Due = null;
                IsDisposed = true;
            }

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }
}
