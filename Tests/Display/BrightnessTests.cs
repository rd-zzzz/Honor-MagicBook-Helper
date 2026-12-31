namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static void VerifyBrightnessRhythm()
    {
        AssertEqual(TouchpadBrightnessService.BrightnessDelta(true, true), 10, "Firmware step");
        AssertEqual(TouchpadBrightnessService.BrightnessDelta(false, false), -3, "WMI step");
        Assert(RefreshRatePolicy.IsFullScreenState(NativeMethods.QunsBusy), "Borderless fullscreen");
        Assert(!RefreshRatePolicy.IsFullScreenState(5), "Normal desktop");
        Assert(!BrightnessRhythm.CanRestore(null, 61), "Unknown brightness cannot be overwritten");
        Assert(!BrightnessRhythm.CanRestore(63, 61), "Manual adjustment takes priority");
        Assert(BrightnessRhythm.CanRestore(61, 61), "Restore the last driven brightness");
        AssertEqual(BrightnessRhythm.ComputeNextDelayMilliseconds(0, 0, 0, 70, paused: true), 60_000, "Paused delay");
        AssertEqual(BrightnessRhythm.ComputeNextDelayMilliseconds(0, 0, 0, 70, paused: false), 15_000, "Plateau read delay");

        // Simulate 1 full minute with riseRange=5 and confirm every integer step 1..5 is visited cleanly.
        var visitedSteps = new HashSet<int>();
        long now = 0;
        long lastRead = 0;
        while (now <= 60_000)
        {
            var delay = BrightnessRhythm.ComputeNextDelayMilliseconds(now, 0, lastRead, 70, paused: false);
            now += delay;
            if (now - lastRead >= 15_000)
                lastRead = now;
            if (now >= 30_000 && now <= 60_000)
            {
                // drive the real production target calculation rather than a copied formula.
                var target = BrightnessRhythm.ComputeTarget(70, now / 1000.0);
                visitedSteps.Add(target - 70);
            }
        }
        for (var s = 0; s <= 5; s++)
            Assert(visitedSteps.Contains(s), $"Rhythm visited step {s}");
        AssertEqual(BrightnessRhythm.ComputeTarget(70, 0), 70, "plateau start is baseline 70");
        AssertEqual(BrightnessRhythm.ComputeTarget(70, 40), 75, "peak at 40s is baseline+5");
        AssertEqual(BrightnessRhythm.ComputeTarget(70, 60), 70, "cycle end returns to baseline 70");

        // Natural light start validation enforces 53-92% brightness and power prerequisites.
        AssertEqual(
            BrightnessRhythm.EvaluateStartCondition(null, powerAvailable: true, batterySaver: false, onAc: true, batteryPercent: 100),
            (NaturalLightStartFailure?)NaturalLightStartFailure.BrightnessUnavailable,
            "Unreadable brightness fails natural light start");
        AssertEqual(
            BrightnessRhythm.EvaluateStartCondition(52, powerAvailable: true, batterySaver: false, onAc: true, batteryPercent: 100),
            (NaturalLightStartFailure?)NaturalLightStartFailure.BrightnessOutOfRange,
            "52% brightness is below natural light range");
        AssertEqual(
            BrightnessRhythm.EvaluateStartCondition(53, powerAvailable: true, batterySaver: false, onAc: true, batteryPercent: 100),
            (NaturalLightStartFailure?)null,
            "53% brightness on AC satisfies natural light start");
        AssertEqual(
            BrightnessRhythm.EvaluateStartCondition(92, powerAvailable: true, batterySaver: false, onAc: false, batteryPercent: 60),
            (NaturalLightStartFailure?)null,
            "92% brightness at 60% battery satisfies natural light start");
        AssertEqual(
            BrightnessRhythm.EvaluateStartCondition(93, powerAvailable: true, batterySaver: false, onAc: true, batteryPercent: 100),
            (NaturalLightStartFailure?)NaturalLightStartFailure.BrightnessOutOfRange,
            "93% brightness is above natural light range");
        AssertEqual(
            BrightnessRhythm.EvaluateStartCondition(70, powerAvailable: false, batterySaver: false, onAc: true, batteryPercent: 100),
            (NaturalLightStartFailure?)NaturalLightStartFailure.PowerUnavailable,
            "Unavailable power status fails natural light start");
        AssertEqual(
            BrightnessRhythm.EvaluateStartCondition(70, powerAvailable: true, batterySaver: true, onAc: true, batteryPercent: 100),
            (NaturalLightStartFailure?)NaturalLightStartFailure.BatterySaver,
            "Battery saver blocks natural light start");
        AssertEqual(
            BrightnessRhythm.EvaluateStartCondition(70, powerAvailable: true, batterySaver: false, onAc: false, batteryPercent: 59),
            (NaturalLightStartFailure?)NaturalLightStartFailure.BatteryTooLow,
            "59% battery on DC blocks natural light start");
        AssertEqual(
            BrightnessRhythm.EvaluateStartCondition(70, powerAvailable: true, batterySaver: false, onAc: false, batteryPercent: 255),
            (NaturalLightStartFailure?)NaturalLightStartFailure.BatteryTooLow,
            "Unknown battery percent on DC blocks natural light start");
        AssertEqual(
            BrightnessRhythm.EvaluateStartCondition(70, powerAvailable: true, batterySaver: false, onAc: true, batteryPercent: 20),
            (NaturalLightStartFailure?)null,
            "AC power allows natural light start even at 20% battery");
        var outOfRangeText = EyeCareService.DescribeNaturalLightFailure(NaturalLightStartFailure.BrightnessOutOfRange, 40);
        Assert(outOfRangeText.Contains("40", StringComparison.Ordinal)
            && outOfRangeText.Contains("53", StringComparison.Ordinal)
            && outOfRangeText.Contains("92", StringComparison.Ordinal),
            "Out-of-range natural light message names current level and 53-92 range");
    }

    private static void VerifyProbeOrdering()
    {
        // stale DDC/CI probe must not overwrite optimistic or pending monitor brightness.
        var cur = new[]
        {
            new ExternalMonitorBrightness.MonitorSnapshot("mon-1", "Ext 1", @"\\.\DISPLAY2", 0, true, 0, 100, 80, null),
            new ExternalMonitorBrightness.MonitorSnapshot("mon-2", "Ext 2", @"\\.\DISPLAY3", 0, true, 0, 100, 50, null)
        };
        var probed = new[]
        {
            new ExternalMonitorBrightness.MonitorSnapshot("mon-1", "Ext 1", @"\\.\DISPLAY2", 0, true, 0, 100, 30, null),
            new ExternalMonitorBrightness.MonitorSnapshot("mon-2", "Ext 2", @"\\.\DISPLAY3", 0, true, 0, 100, 60, null),
            new ExternalMonitorBrightness.MonitorSnapshot("mon-3", "Ext 3", @"\\.\DISPLAY4", 0, true, 0, 100, 45, null)
        };
        var mergedGen = ExternalBrightnessService.MergeProbeResults(cur, probed, preserveCurrentPercents: true, Array.Empty<string>());
        AssertEqual(mergedGen[0].Percent, 80, "write generation preserves mon-1 optimistic value");
        AssertEqual(mergedGen[1].Percent, 50, "write generation preserves mon-2 current value");
        AssertEqual(mergedGen[2].Percent, 45, "newly attached mon-3 keeps probed value");

        var mergedPending = ExternalBrightnessService.MergeProbeResults(cur, probed, preserveCurrentPercents: false, ["mon-1"]);
        AssertEqual(mergedPending[0].Percent, 80, "pending key preserves mon-1 value");
        AssertEqual(mergedPending[1].Percent, 60, "non-pending mon-2 adopts probed value");
    }

    private static void VerifyDdcOutcomes()
    {
        // batch DDC aggregation preserves failure when a later display succeeds.
        var (aggFail, aggErr) = ExternalBrightnessService.AggregateBatchWriteResult(anyFailure: true, firstError: "timeout");
        AssertEqual(aggFail, 0, "any failure yields failed aggregate");
        AssertEqual(aggErr, "timeout", "first failure message preserved");
        var (aggOk, okErr) = ExternalBrightnessService.AggregateBatchWriteResult(anyFailure: false, firstError: null);
        AssertEqual(aggOk, 1, "all success yields success aggregate");
        AssertEqual(okErr, (string?)null, "success has no error");

        // coarse 0..10 DDC range accepts nearest representable raw step (45% -> raw 4 -> 40%).
        Assert(ExternalMonitorBrightness.IsReadbackAccepted(45, 4, 0, 10), "coarse 0..10 accepts nearest raw step");
        Assert(!ExternalMonitorBrightness.IsReadbackAccepted(45, 2, 0, 10), "coarse 0..10 rejects distant step");
        Assert(ExternalMonitorBrightness.IsReadbackAccepted(50, 50, 0, 100), "0..100 exact match accepted");
        Assert(!ExternalMonitorBrightness.IsReadbackAccepted(50, 45, 0, 100), "0..100 5% error rejected");
    }
}
