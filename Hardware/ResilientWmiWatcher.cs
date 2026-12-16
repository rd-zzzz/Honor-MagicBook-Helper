using System.Management;

namespace HonorMagicBookHelper;

/// <summary>
/// Wraps a WMI <see cref="ManagementEventWatcher"/> with leak-free startup cleanup and bounded
/// backoff recovery when the WMI provider stops or restarts unexpectedly.
/// </summary>
internal sealed class ResilientWmiWatcher : IDisposable
{
    private static readonly int[] ReconnectDelaysMilliseconds = [2_000, 5_000, 15_000, 30_000, 30_000];
    private const long HealthyRunMilliseconds = 60_000;

    private readonly string _scopePath;
    private readonly string _query;
    private readonly string _displayName;
    private readonly EventArrivedEventHandler _onEventArrived;
    private readonly Func<bool>? _shouldSubscribe;
    private readonly Action? _beforeStart;
    private readonly Lock _lock = new();
    private readonly CancellationTokenSource _disposeCts = new();

    private ManagementEventWatcher? _watcher;
    private int _generation;
    private int _nextReconnectAttempt;
    private long _startedAt;
    private volatile bool _disposed;

    internal ResilientWmiWatcher(
        string scopePath,
        string query,
        string displayName,
        EventArrivedEventHandler onEventArrived,
        Func<bool>? shouldSubscribe = null,
        Action? beforeStart = null)
    {
        _scopePath = scopePath;
        _query = query;
        _displayName = displayName;
        _onEventArrived = onEventArrived;
        _shouldSubscribe = shouldSubscribe;
        _beforeStart = beforeStart;
    }

    internal static int ComputeNextReconnectAttempt(long startedAt, long stoppedAt, int currentAttempt)
        => stoppedAt - startedAt >= HealthyRunMilliseconds ? 0 : Math.Max(0, currentAttempt);

    internal void Sync(bool shouldRun, bool throwOnError = false)
    {
        lock (_lock)
        {
            if (_disposed)
                return;

            if (!shouldRun)
            {
                _generation++;
                _nextReconnectAttempt = 0;
                StopLocked();
                return;
            }

            if (_watcher is not null)
                return;

            _generation++;
            _nextReconnectAttempt = 0;
            StartLocked(throwOnError);
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
                return;

            _disposed = true;
            _generation++;
            _disposeCts.Cancel();
            StopLocked();
        }
    }

    private void StartLocked(bool throwOnError)
    {
        var watcher = new ManagementEventWatcher(new ManagementScope(_scopePath), new WqlEventQuery(_query));
        watcher.EventArrived += _onEventArrived;
        watcher.Stopped += OnWatcherStopped;

        try
        {
            _beforeStart?.Invoke();
            watcher.Scope.Connect();
            watcher.Start();
            _watcher = watcher;
            _startedAt = Environment.TickCount64;
        }
        catch (Exception exception)
        {
            DisposeWatcher(watcher);
            if (throwOnError)
                throw;

            AppLog.Error($"Could not subscribe to {_displayName}", exception);
        }
    }

    private void StopLocked()
    {
        var watcher = Interlocked.Exchange(ref _watcher, null);
        if (watcher is not null)
            DisposeWatcher(watcher);
    }

    private void DisposeWatcher(ManagementEventWatcher watcher)
    {
        watcher.EventArrived -= _onEventArrived;
        watcher.Stopped -= OnWatcherStopped;
        try
        {
            watcher.Stop();
        }
        catch (ManagementException)
        {
        }
        catch (System.Runtime.InteropServices.COMException)
        {
        }
        finally
        {
            watcher.Dispose();
        }
    }

    private void OnWatcherStopped(object sender, StoppedEventArgs eventArgs)
    {
        int generation;
        int attempt;
        lock (_lock)
        {
            if (_disposed || !ReferenceEquals(sender, _watcher))
                return;

            StopLocked();
            if (_shouldSubscribe is not null && !_shouldSubscribe())
            {
                _nextReconnectAttempt = 0;
                return;
            }

            attempt = ComputeNextReconnectAttempt(_startedAt, Environment.TickCount64, _nextReconnectAttempt);
            _nextReconnectAttempt = attempt + 1;
            generation = ++_generation;
        }

        if (attempt >= ReconnectDelaysMilliseconds.Length)
        {
            AppLog.Error($"{_displayName} monitoring stopped ({eventArgs.Status}) and could not be restored after retries");
            return;
        }

        AppLog.Error($"{_displayName} watcher stopped ({eventArgs.Status}); scheduling reconnect");
        ScheduleReconnect(attempt, generation);
    }

    private void ScheduleReconnect(int attempt, int generation)
    {
        if (_disposed || attempt >= ReconnectDelaysMilliseconds.Length)
            return;

        var token = _disposeCts.Token;
        var delay = ReconnectDelaysMilliseconds[attempt];
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delay, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (_disposed)
                return;

            Exception? failure = null;
            var restored = false;
            lock (_lock)
            {
                if (_disposed || generation != _generation)
                    return;

                if (_shouldSubscribe is not null && !_shouldSubscribe())
                {
                    _nextReconnectAttempt = 0;
                    return;
                }

                if (_watcher is not null)
                    return;

                try
                {
                    StartLocked(throwOnError: true);
                    _nextReconnectAttempt = attempt + 1;
                    restored = true;
                }
                catch (Exception exception)
                {
                    failure = exception;
                }
            }

            if (restored)
            {
                AppLog.Info($"{_displayName} monitoring restored");
                return;
            }

            if (failure is null)
                return;

            if (attempt + 1 < ReconnectDelaysMilliseconds.Length)
            {
                AppLog.Error($"{_displayName} reconnect attempt {attempt + 1} failed", failure);
                ScheduleReconnect(attempt + 1, generation);
            }
            else
            {
                AppLog.Error($"{_displayName} monitoring could not be restored after retries", failure);
            }
        });
    }
}
