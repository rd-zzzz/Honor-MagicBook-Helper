namespace HonorMagicBookHelper;

/// <summary>
/// Background check for a new application version. The drivers window learns about
/// an update only while it is open, but the tray icon must show the dot
/// without it too, so the found update is stored here: the icon, the menu
/// and the window all take it from one place.
/// </summary>
internal sealed class ApplicationUpdateWatcher : IDisposable
{
    // The first check is deferred: at startup the network is busy with autostart,
    // and the tray dot itself expects nothing from the first seconds of operation.
    private static readonly TimeSpan FirstDelay = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan Interval = TimeSpan.FromHours(6);

    private static readonly Lock Gate = new();
    private static ApplicationUpdate? _available;

    /// <summary>Reports that a found update has appeared or changed.</summary>
    internal static event Action? Changed;

    /// <summary>The available application update, or null if there is none.</summary>
    internal static ApplicationUpdate? Available
    {
        get { lock (Gate) return _available; }
    }

    /// <summary>
    /// Stores the check result. Called both from here and from the drivers window:
    /// the check there is fresher than the background one, so its result also clears or
    /// lights the dot on the icon.
    /// </summary>
    private static long _issued;
    private static long _accepted;

    internal static long BeginCheck() => Interlocked.Increment(ref _issued);

    internal static bool Publish(long ticket, ApplicationUpdate? update)
    {
        lock (Gate)
        {
            if (ticket < _accepted)
                return false;
            _accepted = ticket;
            if (_available == update)
                return true;
            _available = update;
        }
        Changed?.Invoke();
        return true;
    }

    private readonly ApplicationUpdateService _service = new();
    private readonly CancellationTokenSource _cancellation = new();
    private volatile bool _disposed;
    private bool _offlineLogged;

    internal void Start()
    {
        if (_disposed)
            return;
        _ = RunAsync(_cancellation.Token);
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        var delay = FirstDelay;
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(delay, cancellationToken);
                // Null - GitHub did not answer substantively: the previous state of the dot remains.
                var ticket = BeginCheck();
                var check = await _service.CheckAsync(cancellationToken);
                _offlineLogged = false;
                if (check is not null)
                    Publish(ticket, check.Update);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Application shutdown. The check's own timeout lands here too,
                // but its token is not cancelled - such an attempt is retried on schedule.
                return;
            }
            catch (OperationCanceledException)
            {
                AppLog.Info("Background application update check timed out");
            }
            catch (System.Net.Http.HttpRequestException exception)
            {
                // Avoid spamming [ERROR] every six hours while the laptop stays offline.
                if (!_offlineLogged)
                {
                    _offlineLogged = true;
                    AppLog.Info($"Background application update check skipped (network unavailable: {exception.Message})");
                }
            }
            catch (ApplicationUpdateRateLimitException)
            {
                // The dot keeps its state: an answer the next window will repeat.
                AppLog.Info("Background application update check hit the GitHub rate limit");
            }
            catch (Exception exception)
            {
                // The network is unavailable or GitHub answered with an error - by the next
                // check this will have passed on its own, so it is only logged.
                AppLog.Error("Background application update check failed", exception);
            }
            delay = Interval;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        // Cancel without disposing the CTS while RunAsync may still be draining or linking
        // cancellationToken (no WaitHandle is accessed, so no kernel handle is held).
        _cancellation.Cancel();
    }
}
