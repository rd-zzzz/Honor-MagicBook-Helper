using System.Management;
using Microsoft.Win32;

namespace HonorMagicBookHelper;

/// <summary>
/// Manages external monitor hardware brightness over DDC/CI: caches connected external
/// displays asynchronously, serializes and debounces slider writes off the UI thread so I2C
/// never stalls painting, and optionally syncs external monitors when internal brightness
/// changes via function keys, touchpad edge gestures, or native F1/F2.
/// </summary>
internal sealed class ExternalBrightnessService : IDisposable
{
    private const int CoalesceDelayMilliseconds = 80;
    private const int DisplayChangeDebounceMilliseconds = 400;
    private const int ManualEchoSuppressMilliseconds = 500;

    private readonly Lock _stateLock = new();
    private readonly Lock _watcherLock = new();
    private readonly Dictionary<string, int> _pendingWrites = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _writeSignal = new(0);
    private readonly CancellationTokenSource _disposeCts = new();

    private IReadOnlyList<ExternalMonitorBrightness.MonitorSnapshot> _monitors = [];
    private int? _lastInternalBrightness;
    private long _lastManualStepTick = -ManualEchoSuppressMilliseconds;
    private int _probing;
    private int _displayChangeGeneration;
    private int _writeWorkerStarted;
    private int _wmiReconnectGeneration;
    private int? _syncWriteResult; // null = idle, 1 = applied, 0 = failed
    private string? _lastWriteError;
    private ManagementEventWatcher? _wmiWatcher;
    private volatile bool _disposed;

    internal ExternalBrightnessService()
    {
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    internal event Action? Changed;

    internal IReadOnlyList<ExternalMonitorBrightness.MonitorSnapshot> Monitors
    {
        get
        {
            lock (_stateLock)
                return _monitors;
        }
    }

    internal bool HasExternalMonitors
    {
        get
        {
            lock (_stateLock)
                return _monitors.Count > 0;
        }
    }

    internal bool? LastWriteSucceeded
    {
        get
        {
            lock (_stateLock)
                return _syncWriteResult switch { 1 => true, 0 => false, _ => null };
        }
    }

    internal string? LastWriteError
    {
        get
        {
            lock (_stateLock)
                return _lastWriteError;
        }
    }

    internal void Start()
    {
        if (_disposed)
            return;

        _ = RefreshAsync();
    }

    internal Task RefreshAsync()
    {
        if (_disposed || Interlocked.Exchange(ref _probing, 1) != 0)
            return Task.CompletedTask;

        return Task.Run(() =>
        {
            try
            {
                if (_disposed)
                    return;

                var probed = ExternalMonitorBrightness.ProbeAll();
                var changed = false;
                lock (_stateLock)
                {
                    if (!_monitors.SequenceEqual(probed))
                    {
                        _monitors = probed;
                        changed = true;
                    }
                }

                UpdateInternalSyncSubscription();
                if (changed)
                    RaiseChanged();
            }
            catch (Exception exception)
            {
                AppLog.Error("External monitor DDC/CI probe failed", exception);
            }
            finally
            {
                Interlocked.Exchange(ref _probing, 0);
            }
        });
    }

    internal void SetMonitorPercent(string monitorKey, int percent)
    {
        if (_disposed)
            return;

        var clamped = Math.Clamp(percent, 0, 100);
        lock (_stateLock)
        {
            var list = _monitors.ToArray();
            for (var index = 0; index < list.Length; index++)
            {
                if (string.Equals(list[index].Key, monitorKey, StringComparison.Ordinal))
                {
                    list[index] = list[index] with { Percent = clamped };
                    _monitors = list;
                    break;
                }
            }

            _syncWriteResult = null;
            _lastWriteError = null;
            _pendingWrites[monitorKey] = clamped;
            if (_disposed)
                return;
            SignalWriteWorkerLocked();
        }
    }

    internal void UpdateSyncSetting(bool enabled)
    {
        HardwareSettings.ExternalBrightnessSync = enabled;
        UpdateInternalSyncSubscription();
    }

    /// <summary>
    /// Steps every DDC/CI-capable external monitor by <paramref name="deltaPercent"/> when
    /// external brightness sync is enabled.
    /// </summary>
    internal void StepAllIfSynced(int deltaPercent, bool fromInternalEvent = false)
    {
        if (_disposed || !HardwareSettings.ExternalBrightnessSync || deltaPercent == 0)
            return;

        if (!fromInternalEvent)
            Interlocked.Exchange(ref _lastManualStepTick, Environment.TickCount64);

        var anyQueued = false;
        lock (_stateLock)
        {
            if (_monitors.Count == 0)
                return;

            var updated = _monitors.ToArray();
            for (var index = 0; index < updated.Length; index++)
            {
                if (!updated[index].SupportsBrightness)
                    continue;

                var next = Math.Clamp(updated[index].Percent + deltaPercent, 0, 100);
                if (next == updated[index].Percent && _pendingWrites.ContainsKey(updated[index].Key))
                    continue;

                updated[index] = updated[index] with { Percent = next };
                _pendingWrites[updated[index].Key] = next;
                anyQueued = true;
            }

            if (anyQueued)
            {
                _monitors = updated;
                if (!_disposed)
                    SignalWriteWorkerLocked();
            }
        }

        if (anyQueued)
            RaiseChanged();
    }

    private void SignalWriteWorkerLocked()
    {
        if (Interlocked.CompareExchange(ref _writeWorkerStarted, 1, 0) == 0)
            _ = Task.Run(WriteWorkerLoopAsync);
        _writeSignal.Release();
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs eventArgs)
    {
        if (_disposed)
            return;

        var generation = Interlocked.Increment(ref _displayChangeGeneration);
        _ = DebounceDisplayRefreshAsync(generation);
    }

    private async Task DebounceDisplayRefreshAsync(int generation)
    {
        try
        {
            await Task.Delay(DisplayChangeDebounceMilliseconds, _disposeCts.Token).ConfigureAwait(false);
            if (_disposed || Volatile.Read(ref _displayChangeGeneration) != generation)
                return;

            await RefreshAsync().ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            AppLog.Error("Debounced external monitor refresh failed", exception);
        }
    }

    private void UpdateInternalSyncSubscription()
    {
        lock (_watcherLock)
        {
            if (_disposed)
                return;

            var shouldWatch = HardwareSettings.ExternalBrightnessSync
                && Monitors.Any(monitor => monitor.SupportsBrightness);

            if (!shouldWatch)
            {
                StopWmiWatcherLocked();
                return;
            }

            if (_wmiWatcher is not null)
                return;

            try
            {
                _lastInternalBrightness = BrightnessController.Read();
                var scope = new ManagementScope(@"root\WMI");
                scope.Connect();
                var watcher = new ManagementEventWatcher(scope, new WqlEventQuery("SELECT * FROM WmiMonitorBrightnessEvent"));
                watcher.EventArrived += OnInternalBrightnessEvent;
                watcher.Stopped += OnWmiWatcherStopped;
                watcher.Start();
                _wmiWatcher = watcher;
            }
            catch (Exception exception)
            {
                AppLog.Error("Could not subscribe to WmiMonitorBrightnessEvent", exception);
                StopWmiWatcherLocked();
            }
        }
    }

    private void OnInternalBrightnessEvent(object sender, EventArrivedEventArgs eventArgs)
    {
        if (_disposed || !HardwareSettings.ExternalBrightnessSync)
            return;

        try
        {
            var value = Convert.ToInt32(eventArgs.NewEvent["Brightness"]);
            var previous = Interlocked.Exchange(ref _lastInternalBrightness, value);
            if (previous is not { } before)
                return;

            var delta = value - before;
            if (delta == 0)
                return;

            // If a software hotkey or touchpad gesture just stepped both screens explicitly,
            // do not apply the resulting internal WMI echo a second time to external monitors.
            if (Environment.TickCount64 - Interlocked.Read(ref _lastManualStepTick) < ManualEchoSuppressMilliseconds)
                return;

            StepAllIfSynced(delta, fromInternalEvent: true);
        }
        catch (Exception exception)
        {
            AppLog.Error("Processing WmiMonitorBrightnessEvent failed", exception);
        }
    }

    private async Task WriteWorkerLoopAsync()
    {
        var token = _disposeCts.Token;
        while (!token.IsCancellationRequested)
        {
            try
            {
                await _writeSignal.WaitAsync(token);
                await Task.Delay(CoalesceDelayMilliseconds, token);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            while (_writeSignal.CurrentCount > 0)
                await _writeSignal.WaitAsync(token);

            List<(string Key, string DeviceName, int PhysicalIndex, int Percent)> batch;
            lock (_stateLock)
            {
                if (_pendingWrites.Count == 0)
                    continue;

                batch = new List<(string, string, int, int)>(_pendingWrites.Count);
                foreach (var (key, percent) in _pendingWrites)
                {
                    var monitor = _monitors.FirstOrDefault(item => string.Equals(item.Key, key, StringComparison.Ordinal));
                    if (monitor is not null && monitor.SupportsBrightness)
                        batch.Add((key, monitor.DeviceName, monitor.PhysicalIndex, percent));
                }

                _pendingWrites.Clear();
            }

            if (batch.Count == 0)
                continue;

            var anyChanged = false;
            foreach (var item in batch)
            {
                if (token.IsCancellationRequested)
                    return;

                var (success, applied, error) = ExternalMonitorBrightness.TrySetBrightness(
                    item.DeviceName, item.PhysicalIndex, item.Percent);
                lock (_stateLock)
                {
                    if (success)
                    {
                        _syncWriteResult = 1;
                        _lastWriteError = null;
                    }
                    else
                    {
                        _syncWriteResult = 0;
                        _lastWriteError = error;
                        AppLog.Info($"External DDC/CI brightness set failed for {item.DeviceName}#{item.PhysicalIndex}: {error}");
                    }
                }
                anyChanged = true;
            }

            if (anyChanged)
                RaiseChanged();
        }
    }

    private void StopWmiWatcher()
    {
        lock (_watcherLock)
            StopWmiWatcherLocked();
    }

    private void StopWmiWatcherLocked()
    {
        var watcher = Interlocked.Exchange(ref _wmiWatcher, null);
        if (watcher is null)
            return;

        try
        {
            watcher.EventArrived -= OnInternalBrightnessEvent;
            watcher.Stopped -= OnWmiWatcherStopped;
            watcher.Stop();
        }
        catch (Exception)
        {
        }
        finally
        {
            watcher.Dispose();
        }
    }

    private void OnWmiWatcherStopped(object sender, StoppedEventArgs eventArgs)
    {
        int generation;
        lock (_watcherLock)
        {
            if (_disposed || !ReferenceEquals(sender, _wmiWatcher))
                return;

            StopWmiWatcherLocked();
            generation = ++_wmiReconnectGeneration;
        }

        AppLog.Error($"WmiMonitorBrightnessEvent watcher stopped ({eventArgs.Status}); scheduling reconnect");
        _ = ReconnectWmiWatcherAsync(generation);
    }

    private async Task ReconnectWmiWatcherAsync(int generation)
    {
        int[] delays = [2_000, 5_000, 15_000];
        foreach (var delay in delays)
        {
            try
            {
                await Task.Delay(delay, _disposeCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (_disposed || Volatile.Read(ref _wmiReconnectGeneration) != generation)
                return;

            UpdateInternalSyncSubscription();
            lock (_watcherLock)
            {
                if (_disposed || _wmiReconnectGeneration != generation)
                    return;

                var stillNeeded = HardwareSettings.ExternalBrightnessSync
                    && Monitors.Any(monitor => monitor.SupportsBrightness);
                if (!stillNeeded || _wmiWatcher is not null)
                {
                    if (_wmiWatcher is not null)
                        AppLog.Info("WmiMonitorBrightnessEvent monitoring restored");
                    return;
                }
            }
        }
    }

    private void RaiseChanged()
    {
        if (!_disposed)
            Changed?.Invoke();
    }

    public void Dispose()
    {
        lock (_stateLock)
        {
            if (_disposed)
                return;

            _disposed = true;
            _pendingWrites.Clear();
            _disposeCts.Cancel();
            _disposeCts.Dispose();
            _writeSignal.Dispose();
        }

        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        StopWmiWatcher();
    }
}
