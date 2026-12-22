namespace HonorMagicBookHelper;

/// <summary>
/// Default behaviour of the top-row F1–F12 keys without holding Fn.
/// Values match the firmware parameter of WMI sub-functions 04 06 (GFRS) and 04 07 (SFRS).
/// </summary>
internal enum FnLockMode
{
    Multimedia = 1,
    FunctionKeys = 2
}

/// <summary>
/// Reads and switches Fn Lock (EC INVR flag) via HONOR BIOS WMI (04 06 / 04 07).
/// Availability is probed during privileged sensor reads so unsupported models never
/// expose the control or fail only after a click.
/// </summary>
internal sealed class FnLockController
{
    internal const ulong GetCommand = 0x00000604;
    private const ulong SetCommand = 0x00000704;

    internal static bool IsSupported() => HardwareSettings.FnLockSupported == true;

    internal static FnLockMode? FromRaw(int? raw) => raw switch
    {
        1 => FnLockMode.Multimedia,
        2 => FnLockMode.FunctionKeys,
        _ => null
    };

    internal static byte ToRaw(FnLockMode mode) => mode switch
    {
        FnLockMode.Multimedia => 1,
        FnLockMode.FunctionKeys => 2,
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };

    internal static bool ShouldRestoreAtStartup(bool supported, FnLockMode? preferred, int? snapshotRaw)
        => supported && preferred is { } target && FromRaw(snapshotRaw) != target;

    internal void SetMode(FnLockMode mode)
    {
        HonorWmi.Call(SetCommand | ((ulong)ToRaw(mode) << 16));
        HardwareSettings.FnLockSupported = true;
        HardwareSensorController.NoteWrittenFnLock(mode);
    }

    internal static string NotificationText(FnLockMode mode) => mode switch
    {
        FnLockMode.Multimedia => L.T(
            "Клавиши F1–F12: быстрые действия",
            "F1–F12 mode: Press F1–F12",
            "快捷键模式：F1–F12 直接触发"),
        FnLockMode.FunctionKeys => L.T(
            "Клавиши F1–F12: Fn + F1–F12",
            "F1–F12 mode: Fn + F1–F12",
            "快捷键模式：Fn + F1–F12 触发"),
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };
}
