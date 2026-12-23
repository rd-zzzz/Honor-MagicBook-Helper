using System.Runtime.InteropServices;

namespace HonorMagicBookHelper;

internal enum KeepAwakeDuration
{
    Indefinite = 0,
    Minutes30 = 30,
    Minutes60 = 60,
    Minutes120 = 120
}

/// <summary>
/// Keeps the display on and the machine awake on demand without changing Windows power
/// timeouts. Uses <c>SetThreadExecutionState</c> strictly on the long-lived tray UI thread:
/// continuous execution state is bound to the calling thread, so calling it from a thread
/// pool worker would lose the hold as soon as that worker exits.
/// </summary>
internal sealed class KeepAwakeService : IDisposable
{
    private const uint EsContinuous = 0x80000000;
    private const uint EsSystemRequired = 0x00000001;
    private const uint EsDisplayRequired = 0x00000002;

    private readonly Action<Action> _runOnUiThread;
    private readonly Action<string> _notify;
    private readonly Lock _gate = new();
    private readonly System.Threading.Timer _timer;
    private bool _active;
    private int _stateGeneration;
    private KeepAwakeDuration _duration = KeepAwakeDuration.Indefinite;
    private DateTime? _expiresAtUtc;
    private bool _disposed;

    internal KeepAwakeService(Action<Action> runOnUiThread, Action<string> notify)
    {
        _runOnUiThread = runOnUiThread;
        _notify = notify;
        _timer = new System.Threading.Timer(OnTimerExpired, null, Timeout.Infinite, Timeout.Infinite);
    }

    internal event Action? Changed;

    internal bool IsActive
    {
        get { lock (_gate) return _active; }
    }

    internal KeepAwakeDuration ActiveDuration
    {
        get { lock (_gate) return _duration; }
    }

    internal TimeSpan? Remaining
    {
        get
        {
            lock (_gate)
            {
                if (!_active || _expiresAtUtc is not { } end)
                    return null;
                var left = end - DateTime.UtcNow;
                return left > TimeSpan.Zero ? left : TimeSpan.Zero;
            }
        }
    }

    internal void Start(KeepAwakeDuration duration)
    {
        int generation;
        lock (_gate)
        {
            if (_disposed)
                return;

            _active = true;
            generation = ++_stateGeneration;
            _duration = duration;
            if (duration == KeepAwakeDuration.Indefinite)
            {
                _expiresAtUtc = null;
                _timer.Change(Timeout.Infinite, Timeout.Infinite);
            }
            else
            {
                var span = TimeSpan.FromMinutes((int)duration);
                _expiresAtUtc = DateTime.UtcNow + span;
                _timer.Change(span, Timeout.InfiniteTimeSpan);
            }
        }

        ApplyExecutionState(generation);
        AppLog.Info($"Keep awake started ({duration})");
        Changed?.Invoke();
    }

    internal void Stop(string reason = "manual")
    {
        bool wasActive;
        int generation;
        lock (_gate)
        {
            wasActive = _active;
            _active = false;
            generation = ++_stateGeneration;
            _expiresAtUtc = null;
            if (!_disposed)
                _timer.Change(Timeout.Infinite, Timeout.Infinite);
        }

        if (!wasActive)
            return;

        ApplyExecutionState(generation);
        AppLog.Info($"Keep awake stopped ({reason})");
        Changed?.Invoke();
    }

    internal bool Toggle()
    {
        if (IsActive)
        {
            Stop("toggle");
            return false;
        }

        Start(HardwareSettings.KeepAwakeDuration);
        return true;
    }

    internal void OnPowerStatusChanged()
    {
        if (!HardwareSettings.KeepAwakeStopOnUnplug || !IsActive)
            return;

        if (SystemInformation.PowerStatus.PowerLineStatus != PowerLineStatus.Offline)
            return;

        Stop("unplugged");
        _notify(L.T(
            "Питание отключено: режим «Не усыплять» выключен",
            "Unplugged: keep awake turned off",
            "已拔掉电源，保持亮屏已关闭"));
    }

    internal string FormatStatus()
    {
        if (!IsActive)
            return string.Empty;

        if (Remaining is not { } remaining)
            return L.T("Включён", "On", "已开启");

        var minutes = Math.Max(1, (int)Math.Ceiling(remaining.TotalMinutes));
        return string.Format(
            L.T("Осталось {0} мин", "{0} min left", "剩余 {0} 分钟"),
            minutes);
    }

    public void Dispose()
    {
        bool wasActive;
        int generation;
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            wasActive = _active;
            _active = false;
            generation = ++_stateGeneration;
            _expiresAtUtc = null;
            _timer.Dispose();
        }

        if (wasActive)
            ApplyExecutionState(generation, allowDisposed: true);
    }

    private void OnTimerExpired(object? state)
    {
        bool wasActive;
        int generation;
        lock (_gate)
        {
            if (_disposed
                || !_active
                || _expiresAtUtc is not { } expiry
                || expiry > DateTime.UtcNow)
                return;
            wasActive = _active;
            _active = false;
            generation = ++_stateGeneration;
            _expiresAtUtc = null;
        }

        if (!wasActive)
            return;

        ApplyExecutionState(generation);
        AppLog.Info("Keep awake timer expired");
        Changed?.Invoke();
        _notify(L.T(
            "Таймер истёк: режим «Не усыплять» выключен",
            "Keep awake timer ended",
            "定时结束，保持亮屏已关闭"));
    }

    private void ApplyExecutionState(int generation, bool allowDisposed = false)
    {
        _runOnUiThread(() =>
        {
            bool active;
            lock (_gate)
            {
                if ((!allowDisposed && _disposed) || generation != _stateGeneration)
                    return;
                active = _active;
            }

            var flags = active
                ? EsContinuous | EsSystemRequired | EsDisplayRequired
                : EsContinuous;
            if (SetThreadExecutionState(flags) == 0)
                AppLog.Error($"SetThreadExecutionState(0x{flags:X8}) failed");
        });
    }

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint esFlags);
}
