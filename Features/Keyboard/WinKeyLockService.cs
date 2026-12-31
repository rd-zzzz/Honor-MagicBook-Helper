using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace HonorMagicBookHelper;

/// <summary>
/// Manages the low-level keyboard hook that blocks standalone or all Windows key presses
/// and watches for the Ctrl + Win toggle shortcut. The hook is installed on the UI thread
/// only while blocking or the shortcut is enabled, and torn down cleanly on exit.
/// </summary>
internal sealed class WinKeyLockService : IDisposable
{
    private readonly Action<Action> _postToUiThread;
    private readonly Action<string, PanelIcon?> _notify;
    private readonly WinKeyHookFilter _filter = new();
    private readonly NativeMethods.LowLevelKeyboardProc _hookProc;
    private readonly NativeMethods.WinEventProc _desktopSwitchProc;
    private readonly NativeMethods.Input[] _maskInputs;
    private readonly int _inputStructSize = Marshal.SizeOf<NativeMethods.Input>();

    private IntPtr _hookHandle;
    private IntPtr _desktopHookHandle;
    private WinKeyLockMode _mode;
    private bool _toggleShortcutEnabled;
    private bool _disposed;

    internal WinKeyLockService(Action<Action> postToUiThread, Action<string, PanelIcon?> notify)
    {
        _postToUiThread = postToUiThread;
        _notify = notify;
        _hookProc = HookCallback;
        _desktopSwitchProc = OnDesktopSwitch;
        _maskInputs = CreateMaskInputs();
        _mode = HardwareSettings.WinKeyLockMode;
        _toggleShortcutEnabled = HardwareSettings.WinKeyToggleShortcutEnabled;
    }

    internal WinKeyLockMode Mode => _mode;

    internal bool ToggleShortcutEnabled => _toggleShortcutEnabled;

    internal event Action? StateChanged;

    internal void Start()
    {
        if (_disposed)
            return;

        SystemEvents.SessionSwitch += OnSessionSwitch;
        if (!SyncHook(out var error))
        {
            AppLog.Error($"Could not install initial Windows key hook: {error}");
            if (_mode != WinKeyLockMode.Normal)
            {
                _mode = WinKeyLockMode.Normal;
            }
            // Without a hook the Ctrl+Win toggle shortcut cannot work either: the switch
            // must not claim it does until the hook can be installed again.
            if (_toggleShortcutEnabled)
            {
                _toggleShortcutEnabled = false;
            }
        }
    }

    internal bool TrySetMode(WinKeyLockMode mode, bool showNotification, out string? error)
    {
        error = null;
        if (_disposed)
            return false;

        var previous = _mode;
        _mode = mode;
        if (!SyncHook(out error))
        {
            _mode = previous;
            SyncHook(out _);
            StateChanged?.Invoke();
            return false;
        }

        HardwareSettings.WinKeyLockMode = mode;
        if (mode != WinKeyLockMode.Normal)
            HardwareSettings.WinKeyLastDisabledMode = mode;

        if (showNotification)
            _notify(NotificationText(mode), mode == WinKeyLockMode.Normal ? PanelIcon.WinKey : PanelIcon.WinKeyOff);

        StateChanged?.Invoke();
        return true;
    }

    internal bool TrySetToggleShortcutEnabled(bool enabled, out string? error)
    {
        error = null;
        if (_disposed)
            return false;

        var previous = _toggleShortcutEnabled;
        _toggleShortcutEnabled = enabled;
        if (!SyncHook(out error))
        {
            _toggleShortcutEnabled = previous;
            SyncHook(out _);
            StateChanged?.Invoke();
            return false;
        }

        HardwareSettings.WinKeyToggleShortcutEnabled = enabled;
        StateChanged?.Invoke();
        return true;
    }

    /// <summary>
    /// Toggles between Normal and the last chosen disabled mode (defaulting to BlockAll).
    /// Used by the Ctrl + Win shortcut and remappable function keys.
    /// </summary>
    internal bool TryToggle(out string? error)
    {
        var target = _mode == WinKeyLockMode.Normal
            ? HardwareSettings.WinKeyLastDisabledMode
            : WinKeyLockMode.Normal;
        return TrySetMode(target, showNotification: true, out error);
    }

    internal static string ModeName(WinKeyLockMode mode) => mode switch
    {
        WinKeyLockMode.BlockStandalone => L.T("Только одиночное", "Single press only", "仅禁单按"),
        WinKeyLockMode.BlockAll => L.T("Отключена полностью", "Completely off", "完全禁用"),
        _ => L.T("Обычный режим", "Enabled", "正常启用")
    };

    internal static string NotificationText(WinKeyLockMode mode) => mode switch
    {
        WinKeyLockMode.BlockStandalone => L.T(
            "Одиночное нажатие Windows отключено",
            "Single Windows press disabled",
            "Windows 键仅禁单按"),
        WinKeyLockMode.BlockAll => L.T(
            "Клавиша Windows отключена",
            "Windows key disabled",
            "Windows 键已完全禁用"),
        _ => L.T(
            "Клавиша Windows включена",
            "Windows key enabled",
            "Windows 键已启用")
    };

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        UninstallHook();
    }

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.SessionUnlock
            or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect)
        {
            _postToUiThread(() =>
            {
                if (!_disposed)
                    _filter.Reset();
            });
        }
    }

    private bool SyncHook(out string? error)
    {
        error = null;
        var shouldBeHooked = _mode != WinKeyLockMode.Normal || _toggleShortcutEnabled;
        if (!shouldBeHooked)
        {
            UninstallHook();
            return true;
        }

        if (_hookHandle == IntPtr.Zero)
        {
            var module = NativeMethods.GetModuleHandle(null);
            _hookHandle = NativeMethods.SetWindowsHookExW(NativeMethods.WhKeyboardLl, _hookProc, module, 0);
            if (_hookHandle == IntPtr.Zero)
            {
                var code = Marshal.GetLastWin32Error();
                error = new Win32Exception(code).Message;
                AppLog.Error($"SetWindowsHookExW(WH_KEYBOARD_LL) failed (Win32 error {code}): {error}");
                return false;
            }
        }

        if (_desktopHookHandle == IntPtr.Zero)
        {
            _desktopHookHandle = NativeMethods.SetWinEventHook(
                NativeMethods.EventSystemDesktopSwitch,
                NativeMethods.EventSystemDesktopSwitch,
                IntPtr.Zero,
                _desktopSwitchProc,
                0,
                0,
                NativeMethods.WinEventOutOfContext);
            if (_desktopHookHandle == IntPtr.Zero)
            {
                // SetWinEventHook does not reliably set the Win32 last-error code.
                AppLog.Error("SetWinEventHook(EVENT_SYSTEM_DESKTOPSWITCH) failed");
            }
        }
        return true;
    }

    private void UninstallHook()
    {
        if (_desktopHookHandle != IntPtr.Zero)
        {
            NativeMethods.UnhookWinEvent(_desktopHookHandle);
            _desktopHookHandle = IntPtr.Zero;
        }
        if (_hookHandle != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_hookHandle);
            _hookHandle = IntPtr.Zero;
        }
        _filter.Reset();
    }

    private void OnDesktopSwitch(
        IntPtr winEventHook, uint eventType, IntPtr window, int objectId, int childId, uint eventThread, uint eventTime)
    {
        // UAC / Ctrl+Alt+Del Secure Desktop switches do not raise SessionSwitch, so a held Win
        // key released there would otherwise stay marked suppressed until the next Win release.
        if (!_disposed)
            _filter.Reset();
    }

    private IntPtr HookCallback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code < 0 || _disposed)
            return NativeMethods.CallNextHookEx(_hookHandle, code, wParam, lParam);

        var msg = wParam.ToInt32();
        var isKeyDown = msg is NativeMethods.WmKeyDown or NativeMethods.WmSysKeyDown;
        var isKeyUp = msg is NativeMethods.WmKeyUp or NativeMethods.WmSysKeyUp;
        if (!isKeyDown && !isKeyUp)
            return NativeMethods.CallNextHookEx(_hookHandle, code, wParam, lParam);

        var info = Marshal.PtrToStructure<NativeMethods.KbdLlHookStruct>(lParam);
        var isInjected = (info.Flags & NativeMethods.LlkfInjected) != 0;
        var extraInfo = info.DwExtraInfo.ToUInt64();
        if (isInjected && extraInfo == WinKeyHookFilter.OwnExtraInfo)
            return NativeMethods.CallNextHookEx(_hookHandle, code, wParam, lParam);

        var vk = unchecked((int)info.VkCode);
        var isWinKey = WinKeyHookFilter.IsWinKey(vk);
        // Fast path for normal typing: skip all GetAsyncKeyState P/Invokes when neither a Win key
        // nor any in-flight Win/Ctrl+Win sequence is active.
        if (!isWinKey && !_filter.HasActiveState)
            return NativeMethods.CallNextHookEx(_hookHandle, code, wParam, lParam);

        var isAnyCtrlDown = false;
        var isOtherCtrlDown = false;
        var isShiftOrAltDown = false;
        var isTargetAlreadyDown = false;

        if (isWinKey)
        {
            var isLControlDown = IsKeyAsyncDown(WinKeyHookFilter.VkLControl);
            var isRControlDown = IsKeyAsyncDown(WinKeyHookFilter.VkRControl);
            isAnyCtrlDown = isLControlDown || isRControlDown;
            isOtherCtrlDown = isAnyCtrlDown;
            isShiftOrAltDown = IsKeyAsyncDown(WinKeyHookFilter.VkLShift)
                || IsKeyAsyncDown(WinKeyHookFilter.VkRShift)
                || IsKeyAsyncDown(WinKeyHookFilter.VkLMenu)
                || IsKeyAsyncDown(WinKeyHookFilter.VkRMenu);
            isTargetAlreadyDown = isKeyDown && IsKeyAsyncDown(vk);
        }
        else if (_filter.IsCtrlWinPending && WinKeyHookFilter.IsCtrlKey(vk))
        {
            var otherCtrl = vk == WinKeyHookFilter.VkLControl
                ? WinKeyHookFilter.VkRControl
                : WinKeyHookFilter.VkLControl;
            isOtherCtrlDown = IsKeyAsyncDown(otherCtrl);
        }

        var decision = _filter.ProcessKey(
            _mode,
            _toggleShortcutEnabled,
            vk,
            isKeyDown,
            isKeyUp,
            isInjected,
            extraInfo,
            isAnyCtrlDown,
            isOtherCtrlDown,
            isShiftOrAltDown,
            isTargetAlreadyDown);

        if (decision.ToggleLockMode)
        {
            // Apply outside the low-level hook callback so registry writes and OSD display
            // never risk tripping LowLevelHooksTimeout.
            _postToUiThread(() =>
            {
                if (!_disposed)
                    TryToggle(out _);
            });
        }

        if (decision.Suppress)
            return new IntPtr(1);

        if (decision.EmitMaskKeyBeforePassThrough)
        {
            var sent = NativeMethods.SendInput((uint)_maskInputs.Length, _maskInputs, _inputStructSize);
            if (sent != _maskInputs.Length)
            {
                var error = Marshal.GetLastWin32Error();
                _postToUiThread(() => AppLog.Error(
                    $"WinKey mask SendInput sent {sent}/{_maskInputs.Length} event(s) (Win32 error {error})"));
            }
        }

        return NativeMethods.CallNextHookEx(_hookHandle, code, wParam, lParam);
    }

    private static bool IsKeyAsyncDown(int vkCode)
        => (NativeMethods.GetAsyncKeyState(vkCode) & 0x8000) != 0;

    private static NativeMethods.Input[] CreateMaskInputs()
    {
        var extra = new UIntPtr(WinKeyHookFilter.OwnExtraInfo);
        return
        [
            new NativeMethods.Input
            {
                Type = NativeMethods.InputKeyboard,
                Union = new NativeMethods.InputUnion
                {
                    Ki = new NativeMethods.KeybdInput
                    {
                        WVk = WinKeyHookFilter.VkMask,
                        WScan = 0,
                        DwFlags = 0,
                        Time = 0,
                        DwExtraInfo = extra
                    }
                }
            },
            new NativeMethods.Input
            {
                Type = NativeMethods.InputKeyboard,
                Union = new NativeMethods.InputUnion
                {
                    Ki = new NativeMethods.KeybdInput
                    {
                        WVk = WinKeyHookFilter.VkMask,
                        WScan = 0,
                        DwFlags = NativeMethods.KeyEventFKeyUp,
                        Time = 0,
                        DwExtraInfo = extra
                    }
                }
            }
        ];
    }
}
