using System.Management;

namespace HonorMagicBookHelper;

internal static class BrightnessController
{
    private static readonly Lock Gate = new();
    private static ManagementObject? _brightness;
    private static ManagementObject[] _methods = [];

    // Changes the brightness through WMI. Returns the new value in percent, or -1 if the monitor is unavailable.
    // WMI objects are cached: a touchpad gesture calls the method dozens of times in a row, and searching
    // through ManagementObjectSearcher on every tick is noticeably more expensive than the call itself.
    internal static int Change(int delta)
    {
        lock (Gate)
        {
            try
            {
                return ChangeCore(delta);
            }
            catch (ManagementException)
            {
                // The cache is stale (monitor change, WMI restart) - reinitialize and retry once.
                Reset();
                return ChangeCore(delta);
            }
        }
    }

    private static int ChangeCore(int delta)
    {
        if (_brightness is null || _methods.Length == 0)
            Initialize();
        if (_brightness is null)
            return -1;

        _brightness.Get(); // refresh CurrentBrightness
        var current = Convert.ToInt32(_brightness["CurrentBrightness"]);
        var target = (byte)Math.Clamp(current + delta, 0, 100);
        foreach (var monitor in _methods)
            monitor.InvokeMethod("WmiSetBrightness", new object[] { 0u, target });

        return target;
    }

    private static void Initialize()
    {
        Reset();
        using var brightnessSearcher = new ManagementObjectSearcher(
            @"root\WMI", "SELECT * FROM WmiMonitorBrightness WHERE Active=True");
        using var brightnessResults = brightnessSearcher.Get();
        _brightness = brightnessResults.Cast<ManagementObject>().FirstOrDefault();

        using var methodsSearcher = new ManagementObjectSearcher(
            @"root\WMI", "SELECT * FROM WmiMonitorBrightnessMethods WHERE Active=True");
        using var methodResults = methodsSearcher.Get();
        _methods = methodResults.Cast<ManagementObject>().ToArray();
    }

    private static void Reset()
    {
        _brightness?.Dispose();
        _brightness = null;
        foreach (var monitor in _methods)
            monitor.Dispose();
        _methods = [];
    }
}
