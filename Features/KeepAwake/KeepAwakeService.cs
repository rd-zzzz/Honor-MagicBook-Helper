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
    private long? _expiresAtTick;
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

    internal static bool IsExpiredAt(long nowTick, long expiresAtTick) => nowTick >= expiresAtTick;

    internal static TimeSpan? RemainingAt(bool active, long? expiresAtTick, long nowTick)
    {
        if (!active || expiresAtTick is not { } end)
            return null;
        var leftMs = end - nowTick;
        return leftMs > 0 ? TimeSpan.FromMilliseconds(leftMs) : TimeSpan.Zero;
    }

    internal TimeSpan? Remaining
    {
        get
        {
            lock (_gate)
                return RemainingAt(_active, _expiresAtTick, Environment.TickCount64);
        }
    }

    internal void Start(KeepAwakeDuration duration) => _runOnUiThread(() => StartOnUi(duration));

    private void StartOnUi(KeepAwakeDuration duration)
    {
        lock (_gate)
        {
            if (_disposed)
                return;

            if (!TryApplyExecutionState(true))
                return;
            _active = true;
            _stateGeneration++;
            _duration = duration;
            if (duration == KeepAwakeDuration.Indefinite)
            {
                _expiresAtTick = null;
                _timer.Change(Timeout.Infinite, Timeout.Infinite);
            }
            else
            {
                var span = TimeSpan.FromMinutes((int)duration);
                _expiresAtTick = Environment.TickCount64 + (long)span.TotalMilliseconds;
                _timer.Change(span, Timeout.InfiniteTimeSpan);
            }
        }

        AppLog.Info($"Keep awake started ({duration})");
        Changed?.Invoke();
    }

    internal void Stop(string reason = "manual") => _runOnUiThread(() => StopOnUi(reason));

    private void StopOnUi(string reason)
    {
        lock (_gate)
        {
            // KA-01: do not advance _stateGeneration on a redundant stop, otherwise it
            // cancels an already-queued ES_CONTINUOUS clear from an earlier transition.
            if (!_active || !TryApplyExecutionState(false))
                return;

            _active = false;
            _stateGeneration++;
            _expiresAtTick = null;
            if (!_disposed)
                _timer.Change(Timeout.Infinite, Timeout.Infinite);
        }

        AppLog.Info($"Keep awake stopped ({reason})");
        Changed?.Invoke();
    }

    internal bool Toggle()
    {
        if (IsActive)
        {
            Stop("toggle");
            return IsActive;
        }

        Start(HardwareSettings.KeepAwakeDuration);
        return IsActive;
    }

    internal void OnPowerStatusChanged() => _runOnUiThread(OnPowerStatusChangedOnUi);

    private void OnPowerStatusChangedOnUi()
    {
        if (!HardwareSettings.KeepAwakeStopOnUnplug || !IsActive)
            return;

        if (SystemInformation.PowerStatus.PowerLineStatus != PowerLineStatus.Offline)
            return;

        StopOnUi("unplugged");
        if (IsActive)
            return;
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
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            wasActive = _active;
            _active = false;
            _stateGeneration++;
            _expiresAtTick = null;
            _timer.Dispose();
        }

        if (wasActive)
            _runOnUiThread(() => TryApplyExecutionState(false));
    }

    internal static bool ShouldEmitExpiryEffects(int capturedGeneration, int currentGeneration, bool isActive)
        => capturedGeneration == currentGeneration && !isActive;

    private void OnTimerExpired(object? state) => _runOnUiThread(ExpireOnUi);

    private void ExpireOnUi()
    {
        bool wasActive;
        int generation;
        lock (_gate)
        {
            if (_disposed || !_active || _expiresAtTick is not { } expiry)
                return;

            var now = Environment.TickCount64;
            if (!IsExpiredAt(now, expiry))
            {
                // Re-arm on an early wake so a one-shot timer can never leave keep-awake stuck on.
                _timer.Change(expiry - now, Timeout.Infinite);
                return;
            }

            if (!TryApplyExecutionState(false))
            {
                _timer.Change(5000, Timeout.Infinite);
                return;
            }
            wasActive = _active;
            _active = false;
            generation = ++_stateGeneration;
            _expiresAtTick = null;
        }

        if (!wasActive)
            return;

        // KA-04: skip stale log/Changed/notification if a new Start took over after unlocking.
        bool stillExpired;
        lock (_gate)
            stillExpired = ShouldEmitExpiryEffects(generation, _stateGeneration, _active);
        if (!stillExpired)
            return;

        AppLog.Info("Keep awake timer expired");
        Changed?.Invoke();
        _notify(L.T(
            "Таймер истёк: режим «Не усыплять» выключен",
            "Keep awake timer ended",
            "定时结束，保持亮屏已关闭"));
    }

    private static bool TryApplyExecutionState(bool active)
    {
        var flags = active ? EsContinuous | EsSystemRequired | EsDisplayRequired : EsContinuous;
        if (SetThreadExecutionState(flags) != 0)
            return true;
        AppLog.Error($"SetThreadExecutionState(0x{flags:X8}) failed");
        return false;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint SetThreadExecutionState(uint esFlags);
}
