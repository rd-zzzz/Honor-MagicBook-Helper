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

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr window, string? subAppName, string? subIdList);

    /// <summary>Dark title bar and dark scroll bars of the form itself.</summary>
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

        ApplyScrollBars(form);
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
