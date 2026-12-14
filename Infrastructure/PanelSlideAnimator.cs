namespace HonorMagicBookHelper;

using System.Diagnostics;
using System.Runtime.InteropServices;

/// <summary>
/// Delivers one callback per screen frame to the thread that owns the window.
///
/// A WinForms timer fires on the system tick - 15.6 ms - while this screen refreshes every
/// 8.3 ms, so a window moved by one can only update on every second or third refresh, and
/// the gaps wander with whatever else the message queue is doing. The compositor knows when
/// the next frame is shown: a background thread waits for it with <c>DwmFlush</c> and posts
/// the elapsed time, and the window derives its position from that clock rather than from a
/// count of ticks.
///
/// The thread is created with the animator and parked between runs. Creating it per slide cost
/// the first frame of the movement tens of milliseconds: the thread's own start-up, the first
/// call into the compositor and the just-in-time compilation of the loop all happened while
/// the panel was already supposed to be moving.
///
/// Frames are coalesced: if the UI thread is busy, the newest elapsed time replaces the ones
/// it has not read yet instead of queueing a backlog that would then be replayed in a burst.
/// </summary>
internal sealed class PanelSlideAnimator : IDisposable
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmFlush();

    private readonly Control _window;
    private readonly Action<long> _onFrame;
    private readonly ManualResetEventSlim _wake = new(false);
    private readonly Thread _thread;

    // Stopwatch timestamp of the run in progress; the handler may move it, so it is read
    // through Volatile.
    private long _origin;

    // The elapsed time of the newest frame and whether a callback is already on its way.
    private long _pending;
    private int _posted;
    private int _generation;

    private volatile bool _running;
    private volatile bool _disposed;

    internal PanelSlideAnimator(Control window, Action<long> onFrame)
    {
        _window = window;
        _onFrame = onFrame;
        _thread = new Thread(Loop)
        {
            IsBackground = true,
            Name = "panel slide frames"
        };
        _thread.Start();
    }

    /// <summary>Starts a run from now. A run that was stopped ends on its next frame.</summary>
    internal void Start()
    {
        if (_disposed)
            return;

        Interlocked.Increment(ref _generation);
        Volatile.Write(ref _origin, Stopwatch.GetTimestamp());
        _running = true;
        _wake.Set();
    }

    internal void Stop()
    {
        _running = false;
        Interlocked.Increment(ref _generation);
    }

    public void Dispose()
    {
        _disposed = true;
        _running = false;
        _wake.Set();
        if (_thread.Join(300))
            _wake.Dispose();
    }

    private void Loop()
    {
        // Warm-up before the first run: binds the compositor call and compiles the loop on
        // this thread while the window is still being built, not on the first frame.
        DwmFlush();

        while (true)
        {
            _wake.Wait();
            _wake.Reset();
            if (_disposed)
                return;

            while (_running && !_disposed)
            {
                // Blocks until the compositor shows the next frame. A session with composition
                // switched off keeps a 60 Hz cadence of its own instead of spinning.
                if (DwmFlush() != 0)
                    Thread.Sleep(8);

                if (!_running || _disposed)
                    break;

                var generation = Volatile.Read(ref _generation);
                Post((Stopwatch.GetTimestamp() - Volatile.Read(ref _origin)) * 1000 / Stopwatch.Frequency, generation);
            }
        }
    }

    private void Post(long elapsed, int generation)
    {
        Volatile.Write(ref _pending, elapsed);
        if (Interlocked.Exchange(ref _posted, 1) != 0)
            return;

        try
        {
            if (!_window.IsHandleCreated)
            {
                Interlocked.Exchange(ref _posted, 0);
                return;
            }

            _window.BeginInvoke(() =>
            {
                Interlocked.Exchange(ref _posted, 0);
                if (_disposed || !_window.IsHandleCreated || generation != Volatile.Read(ref _generation))
                    return;
                _onFrame(Volatile.Read(ref _pending));
            });
        }
        catch (InvalidOperationException)
        {
            // The window went away between the two calls: the run is over either way.
            Interlocked.Exchange(ref _posted, 0);
        }
    }
}
