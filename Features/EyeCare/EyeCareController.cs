namespace HonorMagicBookHelper;

/// <summary>
/// The colour temperature presets of the eye-care mode. Gains are calibrated directly against
/// HONOR PC Manager's measured IGCL 1D LUT B outputs on ZQC-P: default cuts blue to 0.92598,
/// warm cuts blue to 0.8645 while keeping red and green at unity, and cool trims all three
/// channels slightly with blue relatively highest.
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
        EyeCareTemperature.Cool => (0.92019, 0.92026, 0.92598),
        EyeCareTemperature.Warm => (1.00, 1.00, 0.8645),
        _ => (1.00, 1.00, 0.92598)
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
