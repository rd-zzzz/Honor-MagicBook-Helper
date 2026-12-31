namespace HonorMagicBookHelper;

// Keep the native session open until every target has been verified.
internal sealed class AudioWriteRollback : IDisposable
{
    private readonly Stack<Func<bool>> _undo = new();

    internal void Record(Func<bool> restore) => _undo.Push(restore);
    internal void Complete() => _undo.Clear();

    public void Dispose()
    {
        while (_undo.TryPop(out var restore))
        {
            try
            {
                if (!restore())
                    AppLog.Error("Could not restore a microphone property after a failed write");
            }
            catch (Exception error)
            {
                AppLog.Error("Microphone rollback failed", error);
            }
        }
    }
}
