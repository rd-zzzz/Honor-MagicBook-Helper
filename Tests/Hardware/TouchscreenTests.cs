namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static void VerifyDeviceStatus()
    {
        // CM_Get_DevNode_Status error maps to unknown (null) rather than enabled (false).
        AssertEqual(TouchscreenController.MapDevNodeDisabledState(1, 0, 0), (bool?)null, "non-zero CONFIGRET is null");
        AssertEqual(TouchscreenController.MapDevNodeDisabledState(0, NativeMethods.DnHasProblem, NativeMethods.CmProbDisabled),
            (bool?)true, "CM_PROB_DISABLED is disabled");
        AssertEqual(TouchscreenController.MapDevNodeDisabledState(0, 0, 0), (bool?)false, "healthy node is enabled");
    }
}
