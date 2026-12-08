namespace HonorMagicBookHelper;

/// <summary>Which corner was pressed; the firmware reports the two corners as separate events.</summary>
internal enum TouchpadWindowCorner
{
    /// <summary>A press in the top-left corner: minimize the window in the foreground.</summary>
    TopLeft,

    /// <summary>A press in the top-right corner: close the window in the foreground.</summary>
    TopRight
}

/// <summary>
/// The action behind the corner press gesture: minimize or close the window that is
/// currently in the foreground.
///
/// The firmware only reports the press. HONOR PC Manager performs the window operation
/// itself, in user mode: MagicTouchPadPlugin.dll (ULOpermpl.cpp) calls GetForegroundWindow,
/// checks IsMainWindow / IsMinimizeChildWindows against MINIMIZE_WINDOWS_ORDER and
/// CLOSE_WINDOWS_ORDER, then ShowWindow / PostMessageW. Version 2.10.0 of this helper
/// only enabled the firmware flag and expected the firmware to do the same, so with the
/// PC Manager services disabled - the state this helper recommends - nothing acted on
/// the event at all.
///
/// The window checks repeat that plugin's idea of a main window: a visible top-level
/// window without an owner (an owner would make it a dialog) and with a minimize box
/// (without one it is a gadget or a tool window). A window that fails those checks is
/// left alone, which is also why the helper's own panel is never touched: it has no
/// minimize box.
/// </summary>
internal static class WindowCornerActions
{
    internal static void Apply(TouchpadWindowCorner corner)
    {
        var window = NativeMethods.GetForegroundWindow();
        if (!IsMainWindow(window))
        {
            // Not an error: the press happened over a dialog, the desktop or a tool
            // window. Logged because the absence of the action is otherwise unexplainable.
            AppLog.Info($"Touchpad corner {corner} ignored: the foreground window is not a main window");
            return;
        }

        if (corner == TouchpadWindowCorner.TopLeft && NativeMethods.IsIconic(window))
            return;

        // Posted rather than sent: the target window lives on another thread, and a busy
        // window must not stall the HID reader.
        var (message, command) = corner switch
        {
            TouchpadWindowCorner.TopLeft => (NativeMethods.WmSysCommand, NativeMethods.ScMinimize),
            _ => (NativeMethods.WmClose, 0)
        };

        if (!NativeMethods.PostMessage(window, message, new IntPtr(command), IntPtr.Zero))
            AppLog.Error($"Touchpad corner press: could not post message 0x{message:X} to the foreground window");
    }

    private static bool IsMainWindow(IntPtr window)
    {
        if (window == IntPtr.Zero || !NativeMethods.IsWindowVisible(window))
            return false;

        if (NativeMethods.GetWindow(window, NativeMethods.GwOwner) != IntPtr.Zero)
            return false;

        var style = unchecked((uint)NativeMethods.GetWindowLongPtr(window, NativeMethods.GwlStyle).ToInt64());
        return (style & NativeMethods.WsChild) == 0
            && (style & NativeMethods.WsMinimizeBox) != 0;
    }
}
