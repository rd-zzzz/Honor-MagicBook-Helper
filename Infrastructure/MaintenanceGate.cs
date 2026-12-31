namespace HonorMagicBookHelper;

// Hold ownership across awaits and window rebuilds. A completed uninstall stays exclusive
// until the message loop exits and the last settings writes have drained.
internal sealed class MaintenanceGate : IDisposable
{
    private static MaintenanceGate? _owner;
    private readonly bool _cleanup;

    private MaintenanceGate(bool cleanup) => _cleanup = cleanup;

    internal static bool CleaningUp => Volatile.Read(ref _owner)?._cleanup == true;
    internal static bool Busy => Volatile.Read(ref _owner) is not null;

    internal static MaintenanceGate? TryEnter(bool cleanup = false)
    {
        var lease = new MaintenanceGate(cleanup);
        return Interlocked.CompareExchange(ref _owner, lease, null) is null ? lease : null;
    }

    internal static string BusyMessage => L.T(
        "Дождитесь завершения текущей операции.",
        "Wait for the current operation to finish.",
        "请等待当前操作完成。");

    public void Dispose() => Interlocked.CompareExchange(ref _owner, null, this);
}
