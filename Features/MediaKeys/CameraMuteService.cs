namespace HonorMagicBookHelper;

/// <summary>
/// The F8 key: turning the camera off.
///
/// On a press the firmware only sends the OemWMIEvent 0x288 event - it does
/// not touch the camera itself. Honor PC Manager toggled the
/// <see cref="CameraMuteController"/> value on that event; without it the key is dead.
///
/// The registry key belongs to administrators, so the first press goes
/// through the privileged task - it grants the current user write
/// access. After that the value is written straight from here, and the key responds immediately.
/// </summary>
internal sealed class CameraMuteService
{
    private readonly Lock _gate = new();
    private bool _accessRequested;

    /// <summary>
    /// Prepares the fast path in advance, at application start. Otherwise granting
    /// write access - launching the privileged task, about a second - landed on
    /// the first F8 press, and the key responded with a noticeable delay exactly
    /// once per installation.
    ///
    /// A UAC prompt is unacceptable here: launching the application is not something
    /// a person associates with the camera. So without a registered background task the preparation
    /// is silently skipped, and access is granted on the first press, as before.
    /// </summary>
    internal void Prepare()
    {
        lock (_gate)
        {
            if (_accessRequested || !CameraMuteController.IsSupported() || CameraMuteController.IsWriteAllowed())
                return;

            if (!PrivilegedHardware.AreTasksAvailable())
                return;

            // A failure at startup must not deprive the first press of its own
            // attempt: during system boot the scheduler is sometimes busy.
            try
            {
                if (!GrantAccessOnce(Elevation.Never))
                    _accessRequested = false;
            }
            catch (Exception exception)
            {
                AppLog.Error("Could not prepare camera switch access", exception);
                _accessRequested = false;
            }
        }
    }

    /// <summary>
    /// Toggles the camera and returns the new state: true - off.
    /// null - the toggle failed, the reason is already in the log.
    /// </summary>
    internal bool? Toggle()
    {
        lock (_gate)
        {
            if (!CameraMuteController.IsSupported())
            {
                AppLog.Info("Camera switch skipped: ASvidDMFT settings key is missing");
                return null;
            }

            var target = !CameraMuteController.IsCameraOff();
            if (!Apply(target))
                return null;

            AppLog.Info($"Camera {(target ? "disabled" : "enabled")} by Fn key");
            return target;
        }
    }

    private bool Apply(bool off)
    {
        if (CameraMuteController.TrySetCameraOff(off))
            return true;

        try
        {
            // Access has not been granted yet. Grant it first: launching the task costs seconds,
            // and there is no point paying that price on every press - once granted, the value
            // is written straight from here.
            if (GrantAccessOnce(Elevation.Interactive) && CameraMuteController.TrySetCameraOff(off))
                return true;

            // Granting access failed - the long path remains: the privileged task
            // itself writes the value.
            if (PrivilegedHardware.TryRunCameraTask(off))
                return true;
        }
        catch (Exception exception)
        {
            // Including a refusal of the UAC prompt - the key then simply did not work.
            AppLog.Error("Could not switch the camera", exception);
            return false;
        }

        AppLog.Error("Could not switch the camera");
        return false;
    }

    /// <summary>
    /// Asks the privileged task to grant the current user write access. A successful grant
    /// is remembered for the session; a failed attempt clears the flag so the next press retries.
    /// </summary>
    private bool GrantAccessOnce(Elevation elevation)
    {
        if (_accessRequested)
            return false;
        _accessRequested = true;

        try
        {
            if (!PrivilegedHardware.TryRunGrantCameraAccessTask(elevation))
            {
                _accessRequested = false;
                return false;
            }
        }
        catch
        {
            _accessRequested = false;
            throw;
        }

        AppLog.Info("Camera switch write access granted");
        return true;
    }
}
