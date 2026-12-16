namespace HonorMagicBookHelper;

/// <summary>
/// Reclaims cold startup/window allocations once UI surfaces are closed so an idle tray
/// session does not hold onto temporary WinForms, WMI, and Gen2 buffers indefinitely.
/// Never runs on a periodic timer: callers trigger it once at startup settle or after a
/// window closes, coalesced by generation.
/// </summary>
internal static class ProcessMemory
{
    private const int DefaultDelayMilliseconds = 2_000;
    private static int _generation;

    internal static void ScheduleIdleTrim(
        int delayMilliseconds = DefaultDelayMilliseconds,
        Func<bool>? isIdle = null)
    {
        var generation = Interlocked.Increment(ref _generation);
        _ = Task.Run(async () =>
        {
            await Task.Delay(delayMilliseconds).ConfigureAwait(false);
            if (Volatile.Read(ref _generation) != generation)
                return;

            if (isIdle is not null)
            {
                bool idle;
                try
                {
                    idle = isIdle();
                }
                catch
                {
                    return;
                }

                if (!idle || Volatile.Read(ref _generation) != generation)
                    return;
            }

            TrimNow();
        });
    }

    internal static void TrimNow()
    {
        try
        {
            GC.Collect(2, GCCollectionMode.Optimized, blocking: true, compacting: true);
            NativeMethods.SetProcessWorkingSetSizeEx(
                NativeMethods.GetCurrentProcess(),
                new IntPtr(-1),
                new IntPtr(-1),
                0);
        }
        catch
        {
        }
    }
}
