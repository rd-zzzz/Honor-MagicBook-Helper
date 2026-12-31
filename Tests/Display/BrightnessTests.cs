namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static void VerifyBrightnessRhythm()
    {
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
                // CI-F03: drive the real production target calculation rather than a copied formula.
                var target = BrightnessRhythm.ComputeTarget(70, now / 1000.0);
                visitedSteps.Add(target - 70);
            }
        }
        for (var s = 0; s <= 5; s++)
            Assert(visitedSteps.Contains(s), $"Rhythm visited step {s}");
        AssertEqual(BrightnessRhythm.ComputeTarget(70, 0), 70, "CI-F03: plateau start is baseline 70");
        AssertEqual(BrightnessRhythm.ComputeTarget(70, 40), 75, "CI-F03: peak at 40s is baseline+5");
        AssertEqual(BrightnessRhythm.ComputeTarget(70, 60), 70, "CI-F03: cycle end returns to baseline 70");
    }
}
