namespace HonorMagicBookHelper;

/// <summary>
/// How the Windows keys (VK_LWIN / VK_RWIN) behave while the hook is active.
/// </summary>
internal enum WinKeyLockMode
{
    Normal,
    BlockStandalone,
    BlockAll
}

/// <summary>
/// Outcome of one low-level keyboard event evaluated by <see cref="WinKeyHookFilter"/>.
/// </summary>
internal readonly record struct WinKeyHookDecision(
    bool Suppress,
    bool EmitMaskKeyBeforePassThrough,
    bool ToggleLockMode);

/// <summary>
/// Pure key-sequence state machine for blocking the Windows key (completely or on standalone
/// press only) and recognizing the Ctrl + Win toggle shortcut without interfering with
/// Ctrl + Win + Left/Right/D virtual desktop shortcuts or leaving stuck modifier state.
/// </summary>
internal sealed class WinKeyHookFilter
{
    internal const int VkLWin = 0x5B;
    internal const int VkRWin = 0x5C;
    internal const int VkLControl = 0xA2;
    internal const int VkRControl = 0xA3;
    internal const int VkLShift = 0xA0;
    internal const int VkRShift = 0xA1;
    internal const int VkLMenu = 0xA4;
    internal const int VkRMenu = 0xA5;
    internal const ushort VkMask = 0xE8;
    internal const ulong OwnExtraInfo = 0x484D4257UL; // "HMBW"

    private bool _suppressedLWin;
    private bool _suppressedRWin;
    private bool _unsuppressedLWin;
    private bool _unsuppressedRWin;
    private bool _sawOtherKeyDuringWin;
    private bool _maskStartMenuOnNextLWinUp;
    private bool _maskStartMenuOnNextRWinUp;
    private bool _ctrlWinPending;
    private bool _ctrlWinThirdKey;
    private int _ctrlWinKey;

    internal bool HasActiveState =>
        _suppressedLWin
        || _suppressedRWin
        || _unsuppressedLWin
        || _unsuppressedRWin
        || _maskStartMenuOnNextLWinUp
        || _maskStartMenuOnNextRWinUp
        || _ctrlWinPending;

    internal bool IsCtrlWinPending => _ctrlWinPending;

    internal void Reset()
    {
        _suppressedLWin = false;
        _suppressedRWin = false;
        _unsuppressedLWin = false;
        _unsuppressedRWin = false;
        _sawOtherKeyDuringWin = false;
        _maskStartMenuOnNextLWinUp = false;
        _maskStartMenuOnNextRWinUp = false;
        _ctrlWinPending = false;
        _ctrlWinThirdKey = false;
        _ctrlWinKey = 0;
    }

    internal static bool IsWinKey(int vkCode) => vkCode is VkLWin or VkRWin;

    internal static bool IsCtrlKey(int vkCode) => vkCode is VkLControl or VkRControl;

    internal WinKeyHookDecision ProcessKey(
        WinKeyLockMode mode,
        bool toggleShortcutEnabled,
        int vkCode,
        bool isKeyDown,
        bool isKeyUp,
        bool isInjected,
        ulong extraInfo,
        bool isAnyCtrlDown,
        bool isOtherCtrlDown,
        bool isShiftOrAltDown,
        bool isTargetKeyAlreadyDown)
    {
        // Never intercept our own injected mask key events.
        if (isInjected && extraInfo == OwnExtraInfo)
            return default;

        var isLWin = vkCode == VkLWin;
        var isRWin = vkCode == VkRWin;
        if (!isLWin && !isRWin)
            return ProcessNonWinKey(mode, vkCode, isKeyDown, isKeyUp, isOtherCtrlDown);

        var toggle = false;

        if (isKeyDown)
        {
            var wasSuppressed = isLWin ? _suppressedLWin : _suppressedRWin;
            var wasAlreadyHeld = wasSuppressed || isTargetKeyAlreadyDown;

            if (toggleShortcutEnabled && isAnyCtrlDown && !isShiftOrAltDown && !wasAlreadyHeld)
            {
                _ctrlWinPending = true;
                _ctrlWinThirdKey = false;
                _ctrlWinKey = vkCode;
            }

            if (mode == WinKeyLockMode.BlockAll)
            {
                if (isLWin)
                    _suppressedLWin = true;
                else
                    _suppressedRWin = true;

                // Keep BlockStandalone tracking clear when fully blocked.
                if (isLWin)
                    _unsuppressedLWin = false;
                else
                    _unsuppressedRWin = false;

                return new WinKeyHookDecision(Suppress: true, EmitMaskKeyBeforePassThrough: false, ToggleLockMode: false);
            }

            if (!wasAlreadyHeld)
            {
                if (isLWin)
                    _unsuppressedLWin = true;
                else
                    _unsuppressedRWin = true;
                _sawOtherKeyDuringWin = false;
            }

            return default;
        }

        if (isKeyUp)
        {
            if (_ctrlWinPending && vkCode == _ctrlWinKey)
            {
                toggle = !_ctrlWinThirdKey;
                ClearCtrlWinPending();
            }

            // If KeyDown of this Win key was swallowed by BlockAll, KeyUp must also be
            // swallowed even if mode just flipped back to Normal on Ctrl release.
            var wasSuppressed = isLWin ? _suppressedLWin : _suppressedRWin;
            if (wasSuppressed)
            {
                if (isLWin)
                {
                    _suppressedLWin = false;
                    _maskStartMenuOnNextLWinUp = false;
                }
                else
                {
                    _suppressedRWin = false;
                    _maskStartMenuOnNextRWinUp = false;
                }

                return new WinKeyHookDecision(Suppress: true, EmitMaskKeyBeforePassThrough: false, ToggleLockMode: toggle);
            }

            var wasUnsuppressed = isLWin ? _unsuppressedLWin : _unsuppressedRWin;
            var forceMask = isLWin ? _maskStartMenuOnNextLWinUp : _maskStartMenuOnNextRWinUp;
            if (isLWin)
            {
                _unsuppressedLWin = false;
                _maskStartMenuOnNextLWinUp = false;
            }
            else
            {
                _unsuppressedRWin = false;
                _maskStartMenuOnNextRWinUp = false;
            }

            var standaloneNeedsMask = mode == WinKeyLockMode.BlockStandalone
                && wasUnsuppressed
                && !_sawOtherKeyDuringWin
                && !isAnyCtrlDown;

            var emitMask = forceMask || standaloneNeedsMask;
            if (!_unsuppressedLWin && !_unsuppressedRWin)
                _sawOtherKeyDuringWin = false;

            return new WinKeyHookDecision(
                Suppress: false,
                EmitMaskKeyBeforePassThrough: emitMask,
                ToggleLockMode: toggle);
        }

        return default;
    }

    private WinKeyHookDecision ProcessNonWinKey(
        WinKeyLockMode mode,
        int vkCode,
        bool isKeyDown,
        bool isKeyUp,
        bool isOtherCtrlDown)
    {
        if (_unsuppressedLWin || _unsuppressedRWin)
            _sawOtherKeyDuringWin = true;

        if (!_ctrlWinPending)
            return default;

        if (IsCtrlKey(vkCode))
        {
            if (isKeyUp && !isOtherCtrlDown)
            {
                var toggle = !_ctrlWinThirdKey;
                // Ctrl was lifted slightly before Win; if Win KeyDown was passed through, mask the
                // imminent Win KeyUp so releasing Win alone does not pop open the Start menu.
                if (toggle)
                {
                    if (_ctrlWinKey == VkLWin && _unsuppressedLWin)
                        _maskStartMenuOnNextLWinUp = true;
                    else if (_ctrlWinKey == VkRWin && _unsuppressedRWin)
                        _maskStartMenuOnNextRWinUp = true;
                }

                ClearCtrlWinPending();
                return new WinKeyHookDecision(Suppress: false, EmitMaskKeyBeforePassThrough: false, ToggleLockMode: toggle);
            }

            return default;
        }

        // Any third key pressed (e.g. Left/Right/D for Ctrl+Win+Arrow/D) disarms the toggle.
        if (isKeyDown)
            _ctrlWinThirdKey = true;

        return default;
    }

    private void ClearCtrlWinPending()
    {
        _ctrlWinPending = false;
        _ctrlWinThirdKey = false;
        _ctrlWinKey = 0;
    }
}
