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
    internal static void Publish(ApplicationUpdate? update)
    {
        lock (Gate)
        {
            if (_available?.Version == update?.Version)
                return;
            _available = update;
        }
        Changed?.Invoke();
    }

    private readonly ApplicationUpdateService _service = new();
    private readonly CancellationTokenSource _cancellation = new();

    internal void Start() => _ = RunAsync(_cancellation.Token);

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        var delay = FirstDelay;
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(delay, cancellationToken);
                // Null - GitHub did not answer substantively: the previous state of the dot remains.
                var check = await _service.CheckAsync(cancellationToken);
                if (check is not null)
                    Publish(check.Update);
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
        _cancellation.Cancel();
        _cancellation.Dispose();
    }
}
