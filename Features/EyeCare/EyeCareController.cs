namespace HonorMagicBookHelper;

/// <summary>
/// The colour temperature presets of the eye-care mode. The numbers are the same direction
/// PC Manager's own dial moves: its warm end is (1, 0.95, 0.86) and its default (1, 1, 0.91).
/// </summary>
internal enum EyeCareTemperature
{
    Cool = 0,
    Standard = 1,
    Warm = 2
}

internal static class EyeCareController
{
    internal static (double Red, double Green, double Blue) Gains(EyeCareTemperature temperature) => temperature switch
    {
        // The cool end only takes a little blue off: a curve that boosts red instead of
        // dimming blue clips highlights on a wide-gamut panel.
        EyeCareTemperature.Cool => (1.00, 0.99, 0.96),
        EyeCareTemperature.Warm => (1.00, 0.96, 0.86),
        _ => (1.00, 1.00, 0.91)
    };

    internal static GammaRampResult Apply(EyeCareTemperature temperature)
    {
        var (red, green, blue) = Gains(temperature);
        return GammaRamp.Apply(GammaRamp.BuildCurve(red, green, blue));
    }

    /// <summary>
    /// A display is all this needs: the curve goes to the driver, not to the firmware, so
    /// there is no per-model check to make. Without a display the page is not built at all.
    /// </summary>
    internal static bool IsSupported() => Screen.AllScreens.Length > 0;
}
