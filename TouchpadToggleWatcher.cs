using System.Runtime.InteropServices;

namespace HonorPCHelper;

/// <summary>
/// Клавиша F3. Тачпад выключает и включает сама прошивка: событие
/// OemWMIEvent на неё не приходит, флаг в реестре не меняется, - единственный
/// наблюдаемый след нажатия это расширенный скан-код 0x78 без виртуальной
/// клавиши. Windows такую клавишу не транслирует, поэтому она ловится
/// низкоуровневым хуком, а приложение только показывает уведомление.
/// </summary>
internal sealed class TouchpadToggleWatcher : IDisposable
{
    private const int WhKeyboardLl = 13;
    private const int WmKeyDown = 0x0100;
    private const int WmSysKeyDown = 0x0104;
    private const uint TouchpadScancode = 0x78;
    private const uint LlkhfExtended = 0x01;
    // Прошивка присылает одно нажатие за раз, но автоповтор удержания и
    // дребезг контроллера дали бы пару событий подряд.
    private const int DebounceMilliseconds = 300;

    private readonly Action _onToggle;
    private readonly HookProc _hookProc;
    private readonly IntPtr _hook;
    private long _lastToggle = -DebounceMilliseconds;
    private bool _disposed;

    internal TouchpadToggleWatcher(Action onToggle)
    {
        _onToggle = onToggle;
        // Делегат хранится в поле: сборщик мусора не должен забрать его,
        // пока хук установлен.
        _hookProc = OnKeyboardMessage;
        _hook = SetWindowsHookEx(WhKeyboardLl, _hookProc, GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero)
            AppLog.Error($"Touchpad key hook failed: {Marshal.GetLastWin32Error()}");
    }

    /// <summary>Хук установлен и клавиша будет замечена.</summary>
    internal bool IsActive => _hook != IntPtr.Zero;

    private IntPtr OnKeyboardMessage(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0 && !_disposed && (wParam == WmKeyDown || wParam == WmSysKeyDown))
        {
            var info = Marshal.PtrToStructure<KbdLlHookStruct>(lParam);
            if (info.ScanCode == TouchpadScancode &&
                (info.Flags & LlkhfExtended) != 0 &&
                info.VirtualKey == 0xFF)
            {
                var now = Environment.TickCount64;
                if (now - _lastToggle >= DebounceMilliseconds)
                {
                    _lastToggle = now;
                    // Хук только наблюдает: тачпад переключает прошивка,
                    // поэтому событие уходит и дальше по цепочке.
                    _ = Task.Run(_onToggle);
                }
            }
        }

        return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        if (_hook != IntPtr.Zero)
            UnhookWindowsHookEx(_hook);
    }

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct KbdLlHookStruct
    {
        public uint VirtualKey;
        public uint ScanCode;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc hookProc, IntPtr module, uint threadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetModuleHandle(string? moduleName);
}
