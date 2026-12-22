namespace HonorMagicBookHelper;

/// <summary>Which colour space the panel is asked to reproduce.</summary>
internal enum EyeCareColorSpace
{
    Native = 0,
    Srgb = 1,
    P3 = 2,
    CinemaD65 = 3,
    CinemaDci = 4,
    GraphicDesign = 5,
    Hdtv = 6,
    Sdtv = 7,
    Sdtv9300 = 8,
    SdtvPal = 9,
    PhotographyPrinting = 10,
    GamePro = 11,
    MagicP3 = 12,
    MagicVivid = 13
}

/// <summary>
/// One of the colour modes PC Manager offers, with the numbers it is defined by: the target
/// primaries, the white point and the gamma, all taken from its own BasicDisplay.xml. The ICC
/// name is the profile it associates with that mode, which is also the file that is already
/// installed in the Windows colour directory.
/// </summary>
internal readonly record struct ColorSpaceMode(
    EyeCareColorSpace Space,
    string Icc,
    double RedX, double RedY,
    double GreenX, double GreenY,
    double BlueX, double BlueY,
    double WhiteX, double WhiteY,
    double Gamma);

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

    // ComfortDisplay measured directly from HONOR PC Manager 20.0.0.60 on ZQC-P:
    // - 1D LUT B: x^(2.02/2.2) with gains (1.0, 0.97990, 0.96993) (exact match to HwConfig.ini 1,0.99,0.985,2.02)
    // - HwSetCSC: Rec.709 desaturation matrix (saturation 0.88), applied here via the 3D LUT so it
    //   composes cleanly on top of any calibrated colour space without touching the 1D LUT B curve.
    private const double ComfortGamma = 2.02;
    private const double PanelGamma = 2.2;

    private static readonly double[] ComfortGains = [1.0, 0.97990, 0.96993];

    private static readonly double[] ComfortMatrix =
    [
        0.905512, 0.0857587, 0.00872926,
        0.0255248, 0.965821, 0.0086543,
        0.0254665, 0.0858695, 0.888664
    ];

    // The thirteen calibrated modes PC Manager ships, in its own order. Native is the
    // panel's own gamut and is not in the table: it maps to the identity.
    internal static readonly ColorSpaceMode[] Modes =
    [
        new(EyeCareColorSpace.Srgb, "Internet_and_Web.icc",
            0.640, 0.330, 0.300, 0.600, 0.150, 0.060, 0.3127, 0.3290, 2.2),
        new(EyeCareColorSpace.P3, "Photography.icc",
            0.680, 0.320, 0.265, 0.690, 0.150, 0.060, 0.3127, 0.3290, 2.2),
        new(EyeCareColorSpace.CinemaD65, "Digital_Cinema_P3-D65.icc",
            0.680, 0.320, 0.265, 0.690, 0.150, 0.060, 0.3127, 0.3290, 2.6),
        new(EyeCareColorSpace.CinemaDci, "Digital_Cinema_P3-DCI.icc",
            0.680, 0.320, 0.265, 0.690, 0.150, 0.060, 0.3140, 0.3510, 2.6),
        new(EyeCareColorSpace.GraphicDesign, "Graphic_Design.icc",
            0.680, 0.320, 0.265, 0.690, 0.150, 0.060, 0.3456, 0.3585, 2.2),
        new(EyeCareColorSpace.Hdtv, "HDTV.icc",
            0.640, 0.330, 0.300, 0.600, 0.150, 0.060, 0.3127, 0.3290, 2.4),
        new(EyeCareColorSpace.Sdtv, "SDTV_NTSC_Video.icc",
            0.630, 0.340, 0.310, 0.595, 0.155, 0.070, 0.3127, 0.3290, 2.2),
        new(EyeCareColorSpace.Sdtv9300, "SDTV_NTSC_Video(9300K).icc",
            0.630, 0.340, 0.310, 0.595, 0.155, 0.070, 0.2831, 0.2971, 2.2),
        new(EyeCareColorSpace.SdtvPal, "SDTV_PAL_Video.icc",
            0.640, 0.330, 0.290, 0.600, 0.150, 0.060, 0.3127, 0.3290, 2.2),
        new(EyeCareColorSpace.PhotographyPrinting, "Photography_and_Printing.icc",
            0.640, 0.330, 0.210, 0.710, 0.150, 0.060, 0.3127, 0.3290, 2.2),
        new(EyeCareColorSpace.GamePro, "Game_Pro.icc",
            0.680, 0.320, 0.265, 0.690, 0.150, 0.060, 0.3127, 0.3290, 1.8),
        new(EyeCareColorSpace.MagicP3, "MagicP3.icc",
            0.6790, 0.3179, 0.2735, 0.6914, 0.1492, 0.0597, 0.3123, 0.3267, 2.2),
        new(EyeCareColorSpace.MagicVivid, "MagicVivid.icc",
            0.6766, 0.3217, 0.2603, 0.7021, 0.1417, 0.0553, 0.3080, 0.3277, 2.2)
    ];

    internal static ColorSpaceMode? Find(EyeCareColorSpace space) =>
        Modes.FirstOrDefault(mode => mode.Space == space) is { Icc: not null } found ? found : null;

    internal static string ProfileName(EyeCareColorSpace space) =>
        space == EyeCareColorSpace.Native ? "HonorNative.icc" : Find(space)?.Icc ?? "HonorNative.icc";

    internal static string ModeName(EyeCareColorSpace space) => space switch
    {
        EyeCareColorSpace.Native => L.T("Родной", "Native", "原生"),
        EyeCareColorSpace.Srgb => L.T("Веб и офис", "Web & office", "网页与办公"),
        EyeCareColorSpace.P3 => L.T("Фотография", "Photography", "摄影"),
        EyeCareColorSpace.CinemaD65 => L.T("Кино D65", "Cinema D65", "影院 D65"),
        EyeCareColorSpace.CinemaDci => L.T("Кино DCI", "Cinema DCI", "影院 DCI"),
        EyeCareColorSpace.GraphicDesign => L.T("Дизайн", "Graphic design", "平面设计"),
        EyeCareColorSpace.Hdtv => L.T("HDTV", "HDTV", "HDTV"),
        EyeCareColorSpace.Sdtv => L.T("SDTV NTSC", "SDTV NTSC", "SDTV NTSC"),
        EyeCareColorSpace.Sdtv9300 => L.T("SDTV 9300K", "SDTV 9300K", "SDTV 9300K"),
        EyeCareColorSpace.SdtvPal => L.T("SDTV PAL", "SDTV PAL", "SDTV PAL"),
        EyeCareColorSpace.PhotographyPrinting => L.T("Печать", "Printing", "摄影印刷"),
        EyeCareColorSpace.GamePro => L.T("Игра", "Game", "游戏"),
        EyeCareColorSpace.MagicP3 => L.T("MagicP3", "MagicP3", "MagicP3"),
        _ => L.T("Яркий", "Vivid", "鲜艳")
    };

    internal static bool IsSupported() => PixelTransformation.IsAvailable();

    /// <summary>
    /// True when at least one mode besides native can change the picture. Asking only for
    /// mode 0 hid the choice on a panel whose tables start elsewhere, and offered it on one
    /// with a single table.
    /// </summary>
    internal static bool IsColorSpaceAvailable() => Modes.Any(mode => IsModeAvailable(mode.Space));

    /// <summary>
    /// Whether choosing this mode changes anything: it needs its own factory table, or the
    /// panel primaries from the ICC profile to compute an approximate one. Without either the
    /// table it builds is the identity, so a button for it would look like it did nothing.
    /// </summary>
    internal static bool IsModeAvailable(EyeCareColorSpace space)
    {
        if (space == EyeCareColorSpace.Native)
            return true;

        var index = ModeIndex(space);
        return (index >= 0 && FactoryCalibration.For(index) is not null)
            || (Find(space) is not null && DisplayColorProfile.IsAvailable());
    }

    /// <summary>
    /// Evaluates the 1D LUT B curve combining eye comfort and comfort display. Both live in the
    /// same 1D LUT B block in PC Manager so they compose cleanly with any 3D-LUT colour space.
    /// </summary>
    internal static (double Red, double Green, double Blue) EvaluateOneDLut(
        double x, bool eyeCare, EyeCareTemperature temperature, bool comfort)
    {
        var baseLevel = comfort ? Math.Pow(Math.Clamp(x, 0.0, 1.0), ComfortGamma / PanelGamma) : x;
        var r = baseLevel;
        var g = baseLevel;
        var b = baseLevel;

        if (comfort)
        {
            r *= ComfortGains[0];
            g *= ComfortGains[1];
            b *= ComfortGains[2];
        }

        if (eyeCare)
        {
            var (er, eg, eb) = EyeCareController.Gains(temperature);
            r *= er;
            g *= eg;
            b *= eb;
        }

        return (Clamp(r), Clamp(g), Clamp(b));
    }

    internal static double[] Build(EyeCareColorSpace space, EyeCareColorMode mode, int localHour)
    {
        var baseline = Baseline(space);
        var matrix = mode switch
        {
            EyeCareColorMode.Ebook => EbookMatrices[Math.Clamp(localHour, 0, 23) / 6],
            EyeCareColorMode.Comfort => ComfortMatrix,
            _ => null
        };

        if (matrix is null)
            return baseline;

        var values = new double[PixelTransformation.ValueCount];
        for (var index = 0; index < values.Length; index += 3)
        {
            var r = baseline[index];
            var g = baseline[index + 1];
            var b = baseline[index + 2];

            values[index] = Clamp(matrix[0] * r + matrix[1] * g + matrix[2] * b);
            values[index + 1] = Clamp(matrix[3] * r + matrix[4] * g + matrix[5] * b);
            values[index + 2] = Clamp(matrix[6] * r + matrix[7] * g + matrix[8] * b);
        }

        return values;
    }

    /// <summary>The index PC Manager uses for a mode: 0 for sRGB through 12 for Vivid.</summary>
    internal static int ModeIndex(EyeCareColorSpace space) => (int)space - 1;

    /// <summary>
    /// The panel's table for the mode: the OEM file when the panel shipped one, the analytic
    /// mapping otherwise. Native is the identity, so the driver keeps its own table.
    /// </summary>
    private static double[] Baseline(EyeCareColorSpace space)
    {
        if (space == EyeCareColorSpace.Native)
            return Identity();

        var index = ModeIndex(space);
        if (index >= 0 && FactoryCalibration.For(index) is { } factory)
            return factory;

        return Analytic(space);
    }

    private static double[] Identity()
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

    /// <summary>
    /// The fallback used only where no factory table exists: a colorimetric mapping from the
    /// measured primaries. It gets the hue right and cannot know the panel's black level or
    /// white balance, which is exactly what the OEM table carries.
    /// </summary>
    private static double[] Analytic(EyeCareColorSpace space)
    {
        var mapping = Mapping(space);
        var baseline = Identity();
        if (mapping is not { } map)
            return baseline;

        var values = new double[baseline.Length];
        for (var index = 0; index < values.Length; index += 3)
        {
            var (r, g, b) = ApplyMapping(map.Matrix, baseline[index], baseline[index + 1], baseline[index + 2], map.Gamma);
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
    private static (double[,] Matrix, double Gamma)? Mapping(EyeCareColorSpace space)
    {
        if (space == EyeCareColorSpace.Native)
            return null;

        var panel = DisplayColorProfile.Primaries();
        if (panel is null || Find(space) is not { } target)
            return null;

        var primaries = FromChromaticities(
            (target.RedX, target.RedY),
            (target.GreenX, target.GreenY),
            (target.BlueX, target.BlueY),
            (target.WhiteX, target.WhiteY));

        return (Multiply(Invert(panel), primaries), target.Gamma);
    }

    private static (double R, double G, double B) ApplyMapping(
        double[,] mapping, double r, double g, double b, double gamma)
    {
        var lr = ToLinear(r);
        var lg = ToLinear(g);
        var lb = ToLinear(b);
        var x = mapping[0, 0] * lr + mapping[0, 1] * lg + mapping[0, 2] * lb;
        var y = mapping[1, 0] * lr + mapping[1, 1] * lg + mapping[1, 2] * lb;
        var z = mapping[2, 0] * lr + mapping[2, 1] * lg + mapping[2, 2] * lb;

        // A target wider than the panel produces values above one; the driver rejects the
        // table outright, and on screen it would be clipping anyway.
        var exponent = gamma / PanelGamma;
        return (Adjust(ToEncoded(Math.Clamp(x, 0, 1)), exponent),
                Adjust(ToEncoded(Math.Clamp(y, 0, 1)), exponent),
                Adjust(ToEncoded(Math.Clamp(z, 0, 1)), exponent));
    }

    /// <summary>
    /// The target gamma is a property of the mode, not of the panel: a 1.8 game mode should
    /// lift the shadows and a 2.6 cinema mode should deepen them, so the encoded value is
    /// scaled by gamma/2.2. That reading is ours - the configuration only states the number.
    /// </summary>
    private static double Adjust(double encoded, double exponent) =>
        Math.Abs(exponent - 1) < 1e-9 ? encoded : Math.Pow(encoded, exponent);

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
