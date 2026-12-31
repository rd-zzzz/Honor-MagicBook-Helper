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
    private readonly Dictionary<string, int> _pendingWrites = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _writeSignal = new(0);
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly ResilientWmiWatcher _wmiWatcher;

    private IReadOnlyList<ExternalMonitorBrightness.MonitorSnapshot> _monitors = [];
    private int? _lastInternalBrightness;
    private long _lastManualStepTick = -ManualEchoSuppressMilliseconds;
    private long _writeGeneration;
    private int _probing;
    private int _refreshRequested;
    private int _displayChangeGeneration;
    private int _writeWorkerStarted;
    private int? _syncWriteResult; // null = idle, 1 = applied, 0 = failed
    private string? _lastWriteError;
    private volatile bool _disposed;

    internal ExternalBrightnessService()
    {
        _wmiWatcher = new ResilientWmiWatcher(
            @"root\WMI",
            "SELECT * FROM WmiMonitorBrightnessEvent",
            "WmiMonitorBrightnessEvent",
            OnInternalBrightnessEvent,
            shouldSubscribe: ShouldSubscribeInternalSync,
            beforeStart: () => _lastInternalBrightness = BrightnessController.Read());
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    private readonly HashSet<string> _writing = new(StringComparer.Ordinal);
    internal event Action? TopologyChanged;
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

    /// <summary>
    /// Merges a background DDC/CI probe with the current snapshot without clobbering optimistic
    /// or newly written brightness values when writes occurred during or remain pending after the probe.
    /// </summary>
    internal static IReadOnlyList<ExternalMonitorBrightness.MonitorSnapshot> MergeProbeResults(
        IReadOnlyList<ExternalMonitorBrightness.MonitorSnapshot> current,
        IReadOnlyList<ExternalMonitorBrightness.MonitorSnapshot> probed,
        bool preserveCurrentPercents,
        IReadOnlyCollection<string> pendingKeys)
    {
        if ((!preserveCurrentPercents && pendingKeys.Count == 0) || current.Count == 0 || probed.Count == 0)
            return probed;

        var currentByKey = new Dictionary<string, int>(current.Count, StringComparer.Ordinal);
        foreach (var monitor in current)
            currentByKey[monitor.Key] = monitor.Percent;

        var pending = pendingKeys.Count > 0
            ? new HashSet<string>(pendingKeys, StringComparer.Ordinal)
            : null;
        var merged = new ExternalMonitorBrightness.MonitorSnapshot[probed.Count];
        for (var index = 0; index < probed.Count; index++)
        {
            var item = probed[index];
            var shouldKeep = preserveCurrentPercents || (pending?.Contains(item.Key) == true);
            merged[index] = shouldKeep && currentByKey.TryGetValue(item.Key, out var existingPercent)
                ? item with { Percent = existingPercent }
                : item;
        }

        return merged;
    }

    internal Task RefreshAsync()
    {
        if (_disposed)
            return Task.CompletedTask;

        Interlocked.Exchange(ref _refreshRequested, 1);
        if (Interlocked.Exchange(ref _probing, 1) != 0)
            return Task.CompletedTask;

        return Task.Run(() =>
        {
            try
            {
                while (!_disposed && Interlocked.Exchange(ref _refreshRequested, 0) != 0)
                {
                    long startWriteGeneration;
                    lock (_stateLock)
                        startWriteGeneration = _writeGeneration;

                    var probed = ExternalMonitorBrightness.ProbeAll();
                    var changed = false;
                    lock (_stateLock)
                    {
                        var merged = MergeProbeResults(
                            _monitors,
                            probed,
                            preserveCurrentPercents: startWriteGeneration != _writeGeneration,
                            _pendingWrites.Keys.Concat(_writing).ToArray());
                        if (!_monitors.SequenceEqual(merged))
                        {
                            _monitors = merged;
                            changed = true;
                        }
                    }

                    UpdateInternalSyncSubscription();
                    if (changed)
                        RaiseChanged();
                }
            }
            catch (Exception exception)
            {
                AppLog.Error("External monitor DDC/CI probe failed", exception);
            }
            finally
            {
                Interlocked.Exchange(ref _probing, 0);
                // Handle a request that landed between the while-condition check and clearing _probing.
                if (!_disposed && Volatile.Read(ref _refreshRequested) != 0)
                    _ = RefreshAsync();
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
            _writeGeneration++;
            _pendingWrites[monitorKey] = clamped;
            if (_disposed)
                return;
            SignalWriteWorkerLocked();
        }
    }

    internal void UpdateSyncSetting(bool enabled)
    {
        HardwareSettings.ExternalBrightnessSync = enabled;
        // WMI scope connect/start/stop and initial brightness read can block if the WMI
        // provider is restarting; run off the UI thread so the toggle never stalls input.
        _ = Task.Run(UpdateInternalSyncSubscription);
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
                _syncWriteResult = null;
                _lastWriteError = null;
                _writeGeneration++;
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
        {
            var token = _disposeCts.Token;
            _ = Task.Run(() => WriteWorkerLoopAsync(token));
        }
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
            if (!_disposed && generation == Volatile.Read(ref _displayChangeGeneration))
                TopologyChanged?.Invoke();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            AppLog.Error("Debounced external monitor refresh failed", exception);
        }
    }

    private bool ShouldSubscribeInternalSync()
        => !_disposed
            && HardwareSettings.ExternalBrightnessSync
            && Monitors.Any(monitor => monitor.SupportsBrightness);

    private void UpdateInternalSyncSubscription()
        => _wmiWatcher.Sync(ShouldSubscribeInternalSync());

    private void OnInternalBrightnessEvent(object sender, EventArrivedEventArgs eventArgs)
    {
        if (_disposed || !HardwareSettings.ExternalBrightnessSync)
            return;

        try
        {
            using var newEvent = eventArgs.NewEvent;
            var value = Convert.ToInt32(newEvent["Brightness"]);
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

    internal void NoteManualStepStarting()
        => Interlocked.Exchange(ref _lastManualStepTick, Environment.TickCount64);

    internal static (int SyncResult, string? LastError) AggregateBatchWriteResult(
        bool anyFailure,
        string? firstError)
        => anyFailure ? (0, firstError) : (1, null);

    private async Task WriteWorkerLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested && !_disposed)
        {
            try
            {
                await _writeSignal.WaitAsync(token);
                await Task.Delay(CoalesceDelayMilliseconds, token);
                while (_writeSignal.CurrentCount > 0)
                    await _writeSignal.WaitAsync(token);
            }
            catch (OperationCanceledException)
            {
                return;
            }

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

                _writing.UnionWith(batch.Select(item => item.Key));
                _pendingWrites.Clear();
            }

            if (batch.Count == 0)
                continue;

            var anyChanged = false;
            var anyFailure = false;
            string? firstError = null;
            foreach (var item in batch)
            {
                if (token.IsCancellationRequested)
                    return;

                var (success, applied, error) = ExternalMonitorBrightness.TrySetBrightness(
                    item.DeviceName, item.PhysicalIndex, item.Percent);
                lock (_stateLock)
                {
                    _writing.Remove(item.Key);
                    _writeGeneration++;
                    if (_pendingWrites.ContainsKey(item.Key))
                        continue;
                    // DI-D4: write back the actual applied/readback percent so rejected or
                    // clamped writes never leave sliders stuck on the optimistic target.
                    var list = _monitors.ToArray();
                    for (var index = 0; index < list.Length; index++)
                    {
                        if (string.Equals(list[index].Key, item.Key, StringComparison.Ordinal))
                        {
                            list[index] = list[index] with { Percent = Math.Clamp(applied, 0, 100) };
                            _monitors = list;
                            break;
                        }
                    }

                    if (!success)
                    {
                        anyFailure = true;
                        firstError ??= error;
                        AppLog.Info($"External DDC/CI brightness set failed for {item.DeviceName}#{item.PhysicalIndex}: {error}");
                    }
                }
                anyChanged = true;
            }

            // DI-D5: aggregate batch outcomes so a later success cannot mask an earlier failure.
            lock (_stateLock)
            {
                var (syncResult, aggregatedError) = AggregateBatchWriteResult(anyFailure, firstError);
                _syncWriteResult = syncResult;
                _lastWriteError = aggregatedError;
            }

            if (anyChanged)
                RaiseChanged();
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
            // Cancel without disposing _disposeCts or _writeSignal so queued background workers
            // cleanly exit via OperationCanceledException; neither accesses kernel WaitHandles.
            _disposeCts.Cancel();
        }

        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _wmiWatcher.Dispose();
    }
}
