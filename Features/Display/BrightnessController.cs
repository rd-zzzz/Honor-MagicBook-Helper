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
                try
                {
                    return ChangeCore(delta);
                }
                catch (ManagementException)
                {
                    Reset();
                    return -1;
                }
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
        return Set(target) ? target : -1;
    }

    /// <summary>The current level in percent, or null when the panel does not report one.</summary>
    internal static int? Read()
    {
        lock (Gate)
        {
            try
            {
                if (_brightness is null || _methods.Length == 0)
                    Initialize();
                if (_brightness is null)
                    return null;

                _brightness.Get();
                return Convert.ToInt32(_brightness["CurrentBrightness"]);
            }
            catch (ManagementException)
            {
                Reset();
                return null;
            }
        }
    }

    /// <summary>An absolute level, for the brightness rhythm. False when no panel answers.</summary>
    internal static bool Set(int level)
    {
        lock (Gate)
        {
            try
            {
                if (_brightness is null || _methods.Length == 0)
                    Initialize();
                if (_methods.Length == 0)
                    return false;

                var target = (byte)Math.Clamp(level, 0, 100);
                var anyApplied = false;
                foreach (var monitor in _methods)
                {
                    var result = monitor.InvokeMethod("WmiSetBrightness", new object[] { 0u, target });
                    // DI-D8: check WMI method return status rather than assuming void success.
                    if (result is uint status && status != 0)
                    {
                        AppLog.Error($"WmiSetBrightness({target}) returned status {status}");
                        continue;
                    }
                    anyApplied = true;
                }
                return anyApplied;
            }
            catch (ManagementException)
            {
                Reset();
                return false;
            }
        }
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
