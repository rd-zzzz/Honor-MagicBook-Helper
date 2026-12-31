namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static void VerifyAutoSwitch()
    {
        const WindowsPowerMode balanced = WindowsPowerMode.Balanced;
        const WindowsPowerMode saver = WindowsPowerMode.BestPowerEfficiency;
        const WindowsPowerMode best = WindowsPowerMode.BestPerformance;

        static void Check(string scenario, (bool? Pending, WindowsPowerMode? Overlay, int Probes, int Writes, int Syncs) expected,
            bool hunter = false, bool eligible = true, bool active = false, bool overlayOnly = false,
            WindowsPowerMode current = balanced, PerformanceReadiness probe = PerformanceReadiness.Ready,
            bool hunterDuringProbe = false, bool lowDuringProbe = false, bool writeSucceeds = true, bool lowDuringWrite = false)
        {
            bool? pending = null;
            WindowsPowerMode? applied = null;
            int probes = 0, writes = 0, syncs = 0;
            PerformanceModePolicy.ExecuteAutoBestPerformanceAsync(
                () => hunter, () => eligible, () => PowerLineStatus.Online, () => active, () => current,
                value => pending = value, mode => applied = mode, () => syncs++, overlayOnly,
                () =>
                {
                    probes++;
                    if (hunterDuringProbe) hunter = true;
                    if (lowDuringProbe) eligible = false;
                    return Task.FromResult(probe);
                },
                () => true,
                () =>
                {
                    writes++;
                    if (lowDuringWrite) eligible = false;
                    return Task.FromResult(writeSucceeds);
                }).GetAwaiter().GetResult();
            AssertEqual((pending, applied, probes, writes, syncs), expected, scenario);
        }

        foreach (var overlayOnly in new[] { false, true })
        {
            Check($"HUNTER blocks changes, overlayOnly={overlayOnly}", (null, null, 0, 0, 0),
                hunter: true, eligible: false, overlayOnly: overlayOnly, current: saver);
            Check($"low battery steps saver to balanced, overlayOnly={overlayOnly}", (true, balanced, 0, 0, 0),
                eligible: false, overlayOnly: overlayOnly, current: saver, probe: PerformanceReadiness.Unavailable);
        }

        Check("defer while performance remains active", (true, null, 0, 0, 0),
            eligible: false, active: true, overlayOnly: true, probe: PerformanceReadiness.Unavailable);
        Check("restore Windows mode only", (false, best, 0, 0, 0), overlayOnly: true);
        Check("probe unavailable", (false, best, 1, 0, 0), probe: PerformanceReadiness.Unavailable);
        Check("charge drops during probe", (true, balanced, 1, 0, 0), current: saver, lowDuringProbe: true);
        Check("HUNTER starts during probe", (null, null, 1, 0, 0), hunterDuringProbe: true);
        Check("probe superseded", (null, null, 1, 0, 0), probe: PerformanceReadiness.Superseded);
        Check("enable failed", (false, best, 1, 1, 0), writeSucceeds: false);
        Check("charge drops during failed enable", (false, null, 1, 1, 0), writeSucceeds: false, lowDuringWrite: true);
        Check("already active", (false, null, 1, 0, 1), active: true);
        Check("successful enable owns Windows sync", (false, null, 1, 1, 0));
    }
}
