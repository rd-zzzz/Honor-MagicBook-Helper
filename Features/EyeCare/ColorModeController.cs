namespace HonorMagicBookHelper;

internal enum EyeCareColorMode
{
    Off = 0,
    Ebook = 1,
    Comfort = 2
}

/// <summary>
/// The two colour modes that need a 3D LUT: e-book (colour to paper gray) and comfort display
/// (a softer, slightly desaturated picture). Both come from the same numbers PC Manager uses,
/// which are plain text in its own <c>HnLcdEnhancement/config/Gamut/BasicDisplay.xml</c>.
///
/// They are mutually exclusive because they program the same block: whichever is switched on
/// replaces the other, and "off" hands the block back to the driver.
/// </summary>
internal static class ColorModeController
{
    // EbookValue0006 / 0612 / 1218 / 1824, divided by 1000. The four matrices darken and
    // desaturate progressively, so a book reads like paper at night and like a page by day.
    private static readonly double[][] EbookMatrices =
    [
        [0.270, 0.631, 0.099, 0.235, 0.562, 0.086, 0.194, 0.482, 0.071],
        [0.333, 0.333, 0.189, 0.333, 0.333, 0.183, 0.333, 0.333, 0.161],
        [0.333, 0.333, 0.130, 0.333, 0.333, 0.120, 0.333, 0.333, 0.100],
        [0.310, 0.531, 0.099, 0.285, 0.462, 0.086, 0.244, 0.382, 0.071]
    ];

    // ComfortDisplay from the same file: Saturation 0.88, Gamma 2.02, OneDLut 1 / 0.99 / 0.985.
    // The gamma is applied as 2.02 against the panel's own 2.2 - writing the exponent itself
    // would darken the whole desktop instead of softening it, and the intent of a comfort mode
    // is the latter. That reading is ours, not something the file states.
    private const double ComfortSaturation = 0.88;
    private const double ComfortGamma = 2.02;
    private const double PanelGamma = 2.2;

    private static readonly double[] ComfortGains = [1.0, 0.99, 0.985];

    internal static double[] Build(EyeCareColorMode mode, int localHour) => mode switch
    {
        EyeCareColorMode.Ebook => BuildEbook(EbookMatrices[Math.Clamp(localHour, 0, 23) / 6]),
        EyeCareColorMode.Comfort => BuildComfort(),
        _ => BuildIdentity()
    };

    private static double[] BuildEbook(double[] matrix)
    {
        var samples = PixelTransformation.SampleCount;
        var stride = samples - 1.0;
        var values = new double[PixelTransformation.ValueCount];
        for (var index = 0; index < values.Length; index += 3)
        {
            var cube = index / 3;
            var r = cube / (samples * samples) / stride;
            var g = cube / samples % samples / stride;
            var b = cube % samples / stride;
            values[index] = Clamp(matrix[0] * r + matrix[1] * g + matrix[2] * b);
            values[index + 1] = Clamp(matrix[3] * r + matrix[4] * g + matrix[5] * b);
            values[index + 2] = Clamp(matrix[6] * r + matrix[7] * g + matrix[8] * b);
        }

        return values;
    }

    private static double[] BuildComfort()
    {
        var samples = PixelTransformation.SampleCount;
        var stride = samples - 1.0;
        var exponent = ComfortGamma / PanelGamma;
        var values = new double[PixelTransformation.ValueCount];
        for (var index = 0; index < values.Length; index += 3)
        {
            var cube = index / 3;
            var r = cube / (samples * samples) / stride;
            var g = cube / samples % samples / stride;
            var b = cube % samples / stride;
            var gray = 0.2126 * r + 0.7152 * g + 0.0722 * b;
            values[index] = Clamp(Math.Pow(gray + (r - gray) * ComfortSaturation, exponent) * ComfortGains[0]);
            values[index + 1] = Clamp(Math.Pow(gray + (g - gray) * ComfortSaturation, exponent) * ComfortGains[1]);
            values[index + 2] = Clamp(Math.Pow(gray + (b - gray) * ComfortSaturation, exponent) * ComfortGains[2]);
        }

        return values;
    }

    private static double[] BuildIdentity()
    {
        var samples = PixelTransformation.SampleCount;
        var stride = samples - 1.0;
        var values = new double[PixelTransformation.ValueCount];
        for (var index = 0; index < values.Length; index += 3)
        {
            var cube = index / 3;
            values[index] = cube / (samples * samples) / stride;
            values[index + 1] = cube / samples % samples / stride;
            values[index + 2] = cube % samples / stride;
        }

        return values;
    }

    private static double Clamp(double value) => Math.Min(1, Math.Max(0, value));
}
