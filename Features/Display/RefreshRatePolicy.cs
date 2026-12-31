namespace HonorMagicBookHelper;

/// <summary>
/// Which refresh rate the application should have with the current power
/// source. Separate from the service: the rule is read in one place, while switching
/// and retries stay in RefreshRateService.
/// </summary>
internal static class RefreshRatePolicy
{
    /// <summary>
    /// Full-screen application: a game or a video takes the whole screen, and a mode
    /// change would drop a frame from it. The shell reports this through the notification
    /// state, a separate window poll is not needed.
    /// </summary>
    internal static bool IsFullScreen()
        => NativeMethods.SHQueryUserNotificationState(out var state) == 0
           && IsFullScreenState(state);

    internal static bool IsFullScreenState(int state)
        => state is NativeMethods.QunsRunningD3dFullScreen or NativeMethods.QunsPresentationMode or NativeMethods.QunsBusy;

    /// <summary>
    /// The rate for the current power source, in Hz. null - there is nothing to switch:
    /// the feature is off, an external display is connected during an automatic pass,
    /// no rate is set for this source, or a full-screen application is on screen.
    /// </summary>
    internal static uint? Target(IReadOnlyList<uint> available, bool allowMultiDisplay = false)
    {
        if (!allowMultiDisplay && !HardwareSettings.RefreshRateSwitch)
            return null;

        if (!allowMultiDisplay && !RefreshRateController.IsSingleDisplay())
            return null;

        var onBattery = SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Offline;
        var target = onBattery
            ? HardwareSettings.ResolveBatteryRefreshRate(available)
            : HardwareSettings.ResolveAcRefreshRate(available);
        if (target == 0)
            return null;

        if (!allowMultiDisplay && HardwareSettings.SkipRefreshRateInFullScreen && IsFullScreen())
            return null;

        return target;
    }
}
