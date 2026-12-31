namespace HonorMagicBookHelper;

internal enum PerformanceReadiness { Ready, Unavailable, Unsupported, Superseded }

// An automatic exit may use stale evidence but must never request an interactive repair.
internal enum PerformanceProbeIntent { Interactive, AutomaticEnable, AutomaticExit }

internal static class PerformanceProbePolicy
{
    internal static PerformanceReadiness Evaluate(HardwareCapabilities? capabilities, bool requireFresh)
    {
        if (capabilities is null)
            return PerformanceReadiness.Unavailable;
        if (!PowerUnlockController.ShouldShowEntry(capabilities))
            return PerformanceReadiness.Unsupported;
        return PerformanceModePolicy.CanWriteBiosPerformance(capabilities, requireFresh)
            ? PerformanceReadiness.Ready
            : PerformanceReadiness.Unavailable;
    }

    // A failed probe cannot authorize a write from an older, otherwise usable cache.
    // When no background task exists for an interactive request,
    // a transient Unavailable state proceeds to HardwareCommand so UAC can repair the task
    // and re-probe 0x0E04 inside the elevated process; explicit Unsupported never bypasses.
    internal static async Task<PerformanceReadiness> PrepareAsync(
        PerformanceProbeIntent intent,
        Func<HardwareCapabilities?> read,
        Func<bool> stillCurrent,
        Func<Task<bool>> refresh,
        Func<Task>? retryDelay,
        Func<bool>? canRefresh = null)
    {
        if (!stillCurrent())
            return PerformanceReadiness.Superseded;
        var state = Evaluate(read(), requireFresh: intent == PerformanceProbeIntent.AutomaticEnable);
        if (state != PerformanceReadiness.Unavailable)
            return state;

        if (canRefresh is not null && !canRefresh())
            return intent == PerformanceProbeIntent.Interactive ? PerformanceReadiness.Ready : PerformanceReadiness.Unavailable;

        while (true)
        {
            var succeeded = await refresh();
            if (!stillCurrent())
                return PerformanceReadiness.Superseded;
            state = Evaluate(read(), requireFresh: true);
            if (state == PerformanceReadiness.Unsupported || (succeeded && state == PerformanceReadiness.Ready))
                return state;
            if (retryDelay is null || (canRefresh is not null && !canRefresh()))
                return PerformanceReadiness.Unavailable;

            await retryDelay();
            retryDelay = null;
            if (!stillCurrent())
                return PerformanceReadiness.Superseded;
            if (Evaluate(read(), requireFresh: true) == PerformanceReadiness.Unsupported)
                return PerformanceReadiness.Unsupported;
            if (canRefresh is not null && !canRefresh())
                return PerformanceReadiness.Unavailable;
        }
    }
}

// All calls are serialized by the tray sensor lock. A poll that started before
// the request cannot complete the ticket for the next sample.
internal sealed class PerformanceProbeQueue
{
    private TaskCompletionSource<bool>? _pending;
    private TaskCompletionSource<bool>? _running;

    internal Task<bool> Request(Action schedule)
    {
        if (_pending is not null)
            return _pending.Task;
        var ticket = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending = ticket;
        schedule();
        return ticket.Task;
    }

    internal bool Start()
    {
        if (_pending is null || _running is not null)
            return false;
        _running = _pending;
        _pending = null;
        return true;
    }

    internal void Finish(bool succeeded)
    {
        if (_running is not null)
        {
            _running.TrySetResult(succeeded);
            _running = null;
        }
        else
            CancelAll();
    }

    internal void CancelAll()
    {
        _running?.TrySetResult(false);
        _pending?.TrySetResult(false);
        _running = _pending = null;
    }
}
