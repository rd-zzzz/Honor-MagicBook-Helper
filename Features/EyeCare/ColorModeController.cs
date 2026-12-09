namespace HonorMagicBookHelper;

/// <summary>Which colour space the panel is asked to reproduce.</summary>
internal enum EyeCareColorSpace
{
    Native = 0,
    Srgb = 1,
    P3 = 2
}

internal enum EyeCareColorMode
{
    Off = 0,
    Ebook = 1,
    Comfort = 2
}

/// <summary>
/// Builds the 3D LUT from two things that share it: the colour space (the panel's gamut,
/// clamped to sRGB or P3) and the reading mode on top of it (e-book, comfort display).
///
/// The gamut part is a real colorimetric mapping - decode the sRGB framebuffer, multiply by
/// the panel-to-target matrix, re-encode - using the panel primaries measured into the OEM
/// ICC profile. The e-book and comfort numbers are PC Manager's own, and stay in the encoded
/// domain exactly as it applies them.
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

    internal static bool IsSupported() => PixelTransformation.IsAvailable();

    internal static bool IsColorSpaceAvailable() => DisplayColorProfile.IsAvailable();

    internal static double[] Build(EyeCareColorSpace space, EyeCareColorMode mode, int localHour)
    {
        var mapping = Mapping(space);
        var matrix = mode == EyeCareColorMode.Ebook
            ? EbookMatrices[Math.Clamp(localHour, 0, 23) / 6]
            : null;

        var samples = PixelTransformation.SampleCount;
        var stride = samples - 1.0;
        var values = new double[PixelTransformation.ValueCount];
        for (var index = 0; index < values.Length; index += 3)
        {
            var cube = index / 3;
            var r = cube / (samples * samples) / stride;
            var g = cube / samples % samples / stride;
            var b = cube % samples / stride;

            if (mapping is not null)
                (r, g, b) = ApplyMapping(mapping, r, g, b);

            if (matrix is not null)
            {
                values[index] = Clamp(matrix[0] * r + matrix[1] * g + matrix[2] * b);
                values[index + 1] = Clamp(matrix[3] * r + matrix[4] * g + matrix[5] * b);
                values[index + 2] = Clamp(matrix[6] * r + matrix[7] * g + matrix[8] * b);
                continue;
            }

            if (mode == EyeCareColorMode.Comfort)
            {
                var gray = 0.2126 * r + 0.7152 * g + 0.0722 * b;
                var exponent = ComfortGamma / PanelGamma;
                values[index] = Clamp(Math.Pow(gray + (r - gray) * ComfortSaturation, exponent) * ComfortGains[0]);
                values[index + 1] = Clamp(Math.Pow(gray + (g - gray) * ComfortSaturation, exponent) * ComfortGains[1]);
                values[index + 2] = Clamp(Math.Pow(gray + (b - gray) * ComfortSaturation, exponent) * ComfortGains[2]);
                continue;
            }

            values[index] = r;
            values[index + 1] = g;
            values[index + 2] = b;
        }

        return values;
    }

    /// <summary>
    /// Panel^-1 x target: the panel values that make the screen reproduce the target space.
    /// Null for the native space (pass-through) and when the panel measurement is missing.
    /// </summary>
    private static double[,]? Mapping(EyeCareColorSpace space)
    {
        if (space == EyeCareColorSpace.Native)
            return null;

        var panel = DisplayColorProfile.Primaries();
        if (panel is null)
            return null;

        var target = space == EyeCareColorSpace.Srgb
            ? FromChromaticities(
                (0.640, 0.330), (0.300, 0.600), (0.150, 0.060), (0.3127, 0.3290))
            : FromChromaticities(
                (0.680, 0.320), (0.265, 0.690), (0.150, 0.060), (0.3127, 0.3290));

        return Multiply(Invert(panel), target);
    }

    private static (double R, double G, double B) ApplyMapping(double[,] mapping, double r, double g, double b)
    {
        var lr = ToLinear(r);
        var lg = ToLinear(g);
        var lb = ToLinear(b);
        var x = mapping[0, 0] * lr + mapping[0, 1] * lg + mapping[0, 2] * lb;
        var y = mapping[1, 0] * lr + mapping[1, 1] * lg + mapping[1, 2] * lb;
        var z = mapping[2, 0] * lr + mapping[2, 1] * lg + mapping[2, 2] * lb;
        // A target wider than the panel produces values above one; the driver rejects the
        // table outright, and on screen it would be clipping anyway.
        return (ToEncoded(Math.Clamp(x, 0, 1)), ToEncoded(Math.Clamp(y, 0, 1)), ToEncoded(Math.Clamp(z, 0, 1)));
    }

    private static double ToLinear(double value) =>
        value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);

    private static double ToEncoded(double value) =>
        value <= 0.0031308 ? value * 12.92 : 1.055 * Math.Pow(value, 1 / 2.4) - 0.055;

    /// <summary>The RGB-to-XYZ matrix of a set of primaries, normalised to the given white.</summary>
    private static double[,] FromChromaticities(
        (double X, double Y) red, (double X, double Y) green, (double X, double Y) blue,
        (double X, double Y) white)
    {
        var matrix = new[,]
        {
            { red.X / red.Y, green.X / green.Y, blue.X / blue.Y },
            { 1.0, 1.0, 1.0 },
            { (1 - red.X - red.Y) / red.Y, (1 - green.X - green.Y) / green.Y, (1 - blue.X - blue.Y) / blue.Y }
        };

        var whiteXyz = new[,]
        {
            { white.X / white.Y },
            { 1.0 },
            { (1 - white.X - white.Y) / white.Y }
        };

        var scale = Multiply(Invert(matrix), whiteXyz);
        for (var column = 0; column < 3; column++)
        for (var row = 0; row < 3; row++)
            matrix[row, column] *= scale[column, 0];

        return matrix;
    }

    private static double[,] Multiply(double[,] left, double[,] right)
    {
        var result = new double[left.GetLength(0), right.GetLength(1)];
        for (var row = 0; row < left.GetLength(0); row++)
        for (var column = 0; column < right.GetLength(1); column++)
        {
            var sum = 0.0;
            for (var inner = 0; inner < left.GetLength(1); inner++)
                sum += left[row, inner] * right[inner, column];
            result[row, column] = sum;
        }

        return result;
    }

    private static double[,] Invert(double[,] source)
    {
        var matrix = (double[,])source.Clone();
        var inverse = new double[3, 3];
        for (var index = 0; index < 3; index++)
            inverse[index, index] = 1;

        for (var column = 0; column < 3; column++)
        {
            var pivot = column;
            for (var row = column + 1; row < 3; row++)
            {
                if (Math.Abs(matrix[row, column]) > Math.Abs(matrix[pivot, column]))
                    pivot = row;
            }

            if (Math.Abs(matrix[pivot, column]) < 1e-12)
                return inverse;

            if (pivot != column)
            {
                for (var index = 0; index < 3; index++)
                {
                    (matrix[column, index], matrix[pivot, index]) = (matrix[pivot, index], matrix[column, index]);
                    (inverse[column, index], inverse[pivot, index]) = (inverse[pivot, index], inverse[column, index]);
                }
            }

            var divisor = matrix[column, column];
            for (var index = 0; index < 3; index++)
            {
                matrix[column, index] /= divisor;
                inverse[column, index] /= divisor;
            }

            for (var row = 0; row < 3; row++)
            {
                if (row == column)
                    continue;

                var factor = matrix[row, column];
                if (factor == 0)
                    continue;

                for (var index = 0; index < 3; index++)
                {
                    matrix[row, index] -= factor * matrix[column, index];
                    inverse[row, index] -= factor * inverse[column, index];
                }
            }
        }

        return inverse;
    }

    private static double Clamp(double value) => Math.Min(1, Math.Max(0, value));
}
