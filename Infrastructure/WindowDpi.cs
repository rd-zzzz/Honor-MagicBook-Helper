using System.Runtime.InteropServices;

namespace HonorMagicBookHelper;

/// <summary>
/// The scale of a monitor, read from the monitor itself.
///
/// The windows here size themselves instead of letting WinForms scale their controls, so each
/// of them needs the factor of the screen it is about to appear on. Asking a window for its
/// dots per inch is not the same thing: creating the handle lets Windows decide where the
/// window sits, and the monitor it lands on is not necessarily the one the window is moved to
/// a moment later.
/// </summary>
internal static class WindowDpi
{
    private const int MonitorDefaultToNearest = 2;
    private const int MdtEffectiveDpi = 0;

    /// <summary>
    /// The scale of the monitor, or null when the system refuses to answer and the caller has
    /// to fall back to its own window.
    /// </summary>
    internal static float? ScaleOf(Screen screen)
    {
        var bounds = screen.Bounds;
        var monitor = MonitorFromPoint(
            new MonitorPoint(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2),
            MonitorDefaultToNearest);
        if (monitor == IntPtr.Zero)
            return null;

        if (GetDpiForMonitor(monitor, MdtEffectiveDpi, out var dpiX, out _) != 0 || dpiX == 0)
            return null;

        return Math.Max(1F, dpiX / 96F);
    }

    /// <summary>The scale of the monitor a live window is on, for the paths without a screen.</summary>
    internal static float ScaleOf(Control control)
    {
        using var graphics = control.CreateGraphics();
        return Math.Max(1F, graphics.DpiX / 96F);
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct MonitorPoint(int x, int y)
    {
        internal int X { get; } = x;
        internal int Y { get; } = y;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr MonitorFromPoint(MonitorPoint point, int flags);

    [DllImport("shcore.dll", ExactSpelling = true)]
    private static extern int GetDpiForMonitor(IntPtr monitor, int dpiType, out uint dpiX, out uint dpiY);
}
