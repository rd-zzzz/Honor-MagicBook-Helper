using System.Diagnostics;
using System.Runtime.InteropServices;

namespace HonorMagicBookHelper;

/// <summary>
/// The actions that are not features of their own: Windows already implements them, and the
/// key only has to produce the standard input or the window command.
///
/// Synthesising the key is how G-Helper implements its media actions too, and it is why its
/// action list is longer than the number of features the program actually has. Nothing here
/// touches the hardware: one half is a keyboard event, the other is a shell command.
/// </summary>
internal static partial class SystemKeys
{
    private const uint KeyEventExtended = 0x0001;
    private const uint KeyEventKeyUp = 0x0002;
    private const int WmSysCommand = 0x0112;
    private const int ScMonitorPower = 0xF170;
    private const int MonitorOff = 2;

    /// <summary>HWND_BROADCAST: the monitor command is meant for every top-level window.</summary>
    private static readonly IntPtr Broadcast = new(0xFFFF);

    /// <summary>
    /// A standard key press, as if the keyboard had produced it. Windows does the rest -
    /// the volume mixer, the media session or the touch keyboard all answer it.
    /// </summary>
    internal static void Press(Keys key)
    {
        var code = (byte)key;
        keybd_event(code, 0, KeyEventExtended, IntPtr.Zero);
        keybd_event(code, 0, KeyEventExtended | KeyEventKeyUp, IntPtr.Zero);
    }

    internal static void LockScreen() => LockWorkStation();

    /// <summary>
    /// Turns the panel off without sleeping the machine; any input turns it back on. The
    /// command is the same one the Start menu's "sleep" neighbours send.
    /// </summary>
    internal static void TurnOffScreen()
        => SendMessageW(Broadcast, WmSysCommand, new IntPtr(ScMonitorPower), new IntPtr(MonitorOff));

    internal static void OpenCalculator()
    {
        using var _ = Process.Start(new ProcessStartInfo("calc.exe") { UseShellExecute = true });
    }

    [LibraryImport("user32.dll")]
    private static partial void keybd_event(byte virtualKey, byte scanCode, uint flags, IntPtr extraInfo);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool LockWorkStation();

    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")]
    private static partial IntPtr SendMessageW(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
}
