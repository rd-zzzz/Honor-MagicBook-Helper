using System.Globalization;
using System.Text.RegularExpressions;

namespace HonorMagicBookHelper;

/// <summary>
/// The per-panel colour tables the OEM ships next to the ICC profiles:
/// <c>*_display_factory_calibration_N.xml</c> in the Windows colour directory, one file per
/// colour mode (0-12), each a full 17x17x17 table of 12-bit values plus the measured white
/// point and primaries of this exact unit.
///
/// This is what PC Manager writes into the 3D LUT; computing a table from the primaries only
/// gets the hue roughly right and the black point and white balance wrong, which is visible.
/// So the file wins whenever it exists, and the analytic mapping is only a fallback.
/// </summary>
internal static class FactoryCalibration
{
    private const int Samples = 17;
    private const int Values = Samples * Samples * Samples * 3;
    private const int FullScale = 4095;

    private static readonly Lock Gate = new();
    private static readonly Dictionary<int, double[]?> Cache = [];

    /// <summary>The table for a mode index (0-12), or null when the panel has none.</summary>
    internal static double[]? For(int mode)
    {
        lock (Gate)
        {
            if (Cache.TryGetValue(mode, out var cached))
                return cached;

            var table = Load(mode);
            Cache[mode] = table;
            return table;
        }
    }

    private static double[]? Load(int mode)
    {
        try
        {
            var directory = DisplayColorProfile.ColorDirectoryPath;
            var suffix = $"_display_factory_calibration_{mode}.xml";
            var file = Directory.Exists(directory)
                ? Directory.GetFiles(directory, "*" + suffix).OrderBy(path => path).FirstOrDefault()
                : null;
            if (file is null)
                return null;

            return Parse(File.ReadAllText(file), mode);
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not read the factory table for mode {mode}", exception);
            return null;
        }
    }

    /// <summary>Exposed for the probe: parse the text of one calibration file.</summary>
    internal static double[]? Parse(string xml, int mode)
    {
        var declared = Regex.Match(xml, @"<Mode>\s*(\d+)\s*</Mode>");
        if (declared.Success && int.TryParse(declared.Groups[1].Value, out var declaredMode)
            && declaredMode != mode)
        {
            AppLog.Error($"Factory table says mode {declaredMode}, expected {mode}");
            return null;
        }

        var start = xml.IndexOf("<GMP_Feature>", StringComparison.Ordinal);
        var end = start < 0 ? -1 : xml.IndexOf("</GMP_Feature>", start, StringComparison.Ordinal);
        if (start < 0 || end < 0)
            return null;

        // The block is a list of comma separated integers; anything else in it is whitespace.
        var numbers = Regex.Matches(xml[(start + 13)..end], @"\d+")
            .Select(match => int.Parse(match.Value, CultureInfo.InvariantCulture))
            .ToArray();
        if (numbers.Length < Values)
            return null;

        var table = new double[Values];
        for (var index = 0; index < Values; index++)
        {
            var value = numbers[index];
            if (value is < 0 or > FullScale)
                return null;
            table[index] = value / (double)FullScale;
        }

        return table;
    }
}
