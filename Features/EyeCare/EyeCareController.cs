namespace HonorMagicBookHelper;

/// <summary>
/// The colour temperature presets of the eye-care mode. Gains are calibrated directly against
/// HONOR PC Manager 20.0.0.60's live IGCL 1D LUT B outputs on ZQC-P (ZhuqueC / EDO4179): all
/// three positions keep red and green at unity and only attenuate blue (cool 0.96850, default
/// 0.91024, warm 0.81900), matching <c>CurrentBlueProtect</c> (968 / 910 / 819).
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
        EyeCareTemperature.Cool => (1.00, 1.00, 0.96850),
        EyeCareTemperature.Warm => (1.00, 1.00, 0.81900),
        _ => (1.00, 1.00, 0.91024)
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
