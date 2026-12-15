using System.Runtime.InteropServices;

namespace HonorMagicBookHelper;

/// <summary>
/// Non-client areas that WinForms does not theme on its own: the title bar and the
/// scroll bars. Without this the panel content is dark while the frame around it
/// stays light, which is the first thing that makes a dark window look unfinished.
///
/// Both calls are best effort: on a system that does not know the attribute the
/// call simply fails and the window keeps the system appearance.
/// </summary>
internal static class WindowChrome
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwcpRound = 2;
    private const uint WmSetIcon = 0x0080;
    private const int IconBig = 1;
    private const int SmCxIcon = 11;

    private static readonly Lazy<IntPtr> TaskbarIconHandle = new(LoadTaskbarIcon);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr window, string? subAppName, string? subIdList);

    /// <summary>Dark title bar, taskbar icon, and dark scroll bars of the form itself.</summary>
    internal static void Apply(Form form)
    {
        if (form.IsDisposed)
            return;

        var dark = AppTheme.IsDark ? 1 : 0;
        if (form.IsHandleCreated)
            DwmSetWindowAttribute(form.Handle, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int));
        else
            form.HandleCreated += (_, _) =>
                DwmSetWindowAttribute(form.Handle, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int));

        // Forms that set ShowIcon = false keep the caption bare by clearing both Win32
        // window icons in Form.OnHandleCreated, forcing Windows to read the taskbar icon
        // from Explorer's per-path cache instead of the current executable. Assigning
        // only ICON_BIG after load keeps the caption clean and updates the taskbar icon
        // immediately after an in-place exe replacement.
        if (form.ShowInTaskbar)
        {
            if (form.IsHandleCreated && form.Visible)
                ApplyTaskbarIcon(form);
            else
                form.Load += (_, _) => ApplyTaskbarIcon(form);
        }

        ApplyScrollBars(form);
    }

    /// <summary>
    /// Requests Windows 11 native rounded corners and DWM shadow for a frameless panel.
    /// Silently ignored on older Windows versions that do not support the attribute.
    /// </summary>
    internal static void ApplyRoundedCorners(Form form)
    {
        if (form.IsDisposed)
            return;

        var preference = DwmwcpRound;
        if (form.IsHandleCreated)
            DwmSetWindowAttribute(form.Handle, DwmwaWindowCornerPreference, ref preference, sizeof(int));
        else
            form.HandleCreated += (_, _) =>
                DwmSetWindowAttribute(form.Handle, DwmwaWindowCornerPreference, ref preference, sizeof(int));
    }

    private static void ApplyTaskbarIcon(Form form)
    {
        if (form.IsDisposed || !form.IsHandleCreated)
            return;

        var icon = TaskbarIconHandle.Value;
        if (icon != IntPtr.Zero)
            NativeMethods.SendMessage(form.Handle, WmSetIcon, new IntPtr(IconBig), icon);
    }

    private static IntPtr LoadTaskbarIcon()
    {
        var path = Environment.ProcessPath;
        if (string.IsNullOrEmpty(path))
            return IntPtr.Zero;

        var size = Math.Clamp(NativeMethods.GetSystemMetrics(SmCxIcon), 48, 128);
        var count = NativeMethods.PrivateExtractIcons(path, 0, size, size, out var icon, out _, 1, 0);
        return count > 0 ? icon : IntPtr.Zero;
    }

    /// <summary>
    /// Scroll bars of a scrollable control. The theme is a property of the window
    /// that owns the scroll bar, so it is applied to the control itself.
    /// </summary>
    internal static void ApplyScrollBars(Control control)
    {
        if (control.IsDisposed)
            return;

        var theme = AppTheme.IsDark ? "DarkMode_Explorer" : "Explorer";
        if (control.IsHandleCreated)
            SetWindowTheme(control.Handle, theme, null);
        else
            control.HandleCreated += (_, _) => SetWindowTheme(control.Handle, theme, null);
    }
}
