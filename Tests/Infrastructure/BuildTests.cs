namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static void VerifySourceExclusions()
    {
        // untracked media_work scripts must never be compiled into the app or verify assembly.
        Assert(typeof(Program).Assembly.GetType("DshRec") is null, "media_work DshRec type must not be compiled");
    }
}
