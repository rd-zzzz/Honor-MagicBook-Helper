namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static void VerifyStartupApproval()
    {
        // Task Manager StartupApproved\Run decoding.
        Assert(StartupManager.IsStartupApprovedEnabled(null), "Null StartupApproved means enabled");
        Assert(StartupManager.IsStartupApprovedEnabled([0x02, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]), "Even 0x02 means enabled");
        Assert(!StartupManager.IsStartupApprovedEnabled([0x03, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]), "Odd 0x03 means disabled");
        Assert(!StartupManager.IsStartupApprovedEnabled([0x07, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]), "Odd 0x07 means disabled");

        Assert(StartupManager.ShouldEnableByDefault(defaultApplied: false, hasExistingRunEntry: false), "Fresh launch enables autostart");
        Assert(!StartupManager.ShouldEnableByDefault(defaultApplied: true, hasExistingRunEntry: false), "Manual opt-out is preserved");
        Assert(!StartupManager.ShouldEnableByDefault(defaultApplied: false, hasExistingRunEntry: true), "Existing Run entry is left alone");
        Assert(!StartupManager.ShouldEnableByDefault(defaultApplied: true, hasExistingRunEntry: true), "Already initialized Run entry stays untouched");
    }

    private static void VerifySettingsBroadcast()
    {
        // WM_SETTINGCHANGE returning 0 without ERROR_TIMEOUT is not a failure.
        Assert(!SystemTheme.IsBroadcastTimeout(IntPtr.Zero, 0), "zero result without timeout is not error");
        Assert(SystemTheme.IsBroadcastTimeout(IntPtr.Zero, 1460), "zero result with ERROR_TIMEOUT is timeout");
        Assert(!SystemTheme.IsBroadcastTimeout((IntPtr)1, 1460), "non-zero result is success");
    }
}
