using System.ComponentModel;
using System.Diagnostics;

namespace HonorMagicBookHelper;

internal enum UninstallOutcome
{
    Removed,
    Declined,
    Busy,
    Failed
}

/// <summary>
/// What a person does before deleting the exe. A portable application has no uninstaller, so
/// its leftovers are removed in one elevated step and locally: a single runas invocation
/// removes the scheduled task, revokes HKLM grants, clears touchscreen machine state and
/// removes ProgramData staging; the tray process removes autostart, HKCU settings and LocalAppData.
///
/// The task and the autostart value go while the application still runs, because the card
/// reports their outcome. The settings key and the local data cannot go at that moment: the
/// panel stores its bounds while it closes, and any access through <see cref="HardwareSettings"/>
/// recreates the key. They are removed by <see cref="RemoveApplicationState"/> from
/// <see cref="Program"/>, after the message loop has ended.
/// </summary>
internal static class UninstallService
{
    private const string RemoveTaskArgument = "--remove-privileged-task";
    internal const int BusyExitCode = 3;

    // The elevated instance deletes one task and returns, so the wait only has to cover the
    // task scheduler, not a hardware write or a window of its own.
    private static readonly TimeSpan ElevationTimeout = TimeSpan.FromMinutes(2);

    // Set by the card once the person has confirmed the cleanup. Program reads it after
    // Application.Run returns, where nothing can write the settings again.
    private static volatile bool _removeState;

    internal static bool HasInFlightWork(bool commandPending, bool updateApplying, bool transferActive)
        => commandPending || updateApplying || transferActive;

    private static bool IsWorkInFlight()
        => HasInFlightWork(
            PrivilegedHardware.IsCommandPending(failClosedOnTaskQueryError: false),
            ApplicationUpdateService.IsApplying,
            DriverTransferService.HasActiveTransfer());

    internal static async Task<UninstallOutcome> RemoveRegistrationAsync()
    {
        var lease = MaintenanceGate.TryEnter(cleanup: true);
        if (lease is null)
            return UninstallOutcome.Busy;
        var removed = false;
        try
        {
            var result = await RemoveRegistrationCoreAsync();
            removed = result == UninstallOutcome.Removed;
            return result;
        }
        finally
        {
            if (!removed)
                lease.Dispose();
        }
    }

    private static async Task<UninstallOutcome> RemoveRegistrationCoreAsync()
    {
        // Deleting the task or removing state while a hardware command, self-update or
        // driver transfer is in flight would race with its backup, staging or result files.
        if (IsWorkInFlight())
            return UninstallOutcome.Busy;

        var task = await RemovePrivilegedTaskAsync();
        if (task != UninstallOutcome.Removed)
            return task;

        // Re-check after the UAC wait: a background refresh, update or transfer may have
        // started before the elevated step returned.
        if (IsWorkInFlight())
        {
            AppLog.Info("Aborting uninstall cleanup because work started during elevation");
            return UninstallOutcome.Busy;
        }

        try
        {
            // The autostart value is per user, so this needs no elevation and the card can
            // report the outcome itself.
            StartupManager.SetEnabled(false);
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not remove the autostart value for the uninstall cleanup", exception);
            return UninstallOutcome.Failed;
        }

        AppLog.Info("Scheduled task and autostart removed for the uninstall cleanup");
        return UninstallOutcome.Removed;
    }

    private static async Task<UninstallOutcome> RemovePrivilegedTaskAsync()
    {
        try
        {
            var executable = Environment.ProcessPath
                ?? throw new InvalidOperationException(L.T(
                    "Не удалось определить путь к HonorMagicBookHelper.exe.",
                    "Could not determine the path to HonorMagicBookHelper.exe.",
                    "无法确定 HonorMagicBookHelper.exe 的路径。"));
            var startInfo = new ProcessStartInfo(executable)
            {
                UseShellExecute = true,
                Verb = "runas"
            };
            startInfo.ArgumentList.Add(RemoveTaskArgument);

            using var process = Process.Start(startInfo)
                ?? throw new InvalidOperationException(L.T(
                    "Не удалось запустить очистку.",
                    "Could not start the cleanup.",
                    "无法启动清理过程。"));
            using var timeout = new CancellationTokenSource(ElevationTimeout);
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                // Requesting rights again on top of a running elevated instance would repeat
                // the same command beside it.
                AppLog.Error("The elevated uninstall cleanup did not finish in time");
                return UninstallOutcome.Failed;
            }

            return process.ExitCode switch
            {
                0 => UninstallOutcome.Removed,
                BusyExitCode => UninstallOutcome.Busy,
                _ => UninstallOutcome.Failed
            };
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode == 1223)
        {
            // The person dismissed the UAC prompt: nothing has been removed yet.
            AppLog.Info("The uninstall cleanup was not elevated");
            return UninstallOutcome.Declined;
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not remove the privileged hardware task", exception);
            return UninstallOutcome.Failed;
        }
    }

    /// <summary>
    /// Marks the settings key and the local data for removal. It is not done here: the panel
    /// still has to close, and closing it stores its bounds - a write that would recreate the
    /// key just deleted.
    /// </summary>
    internal static void RequestStateRemoval() => _removeState = true;

    /// <summary>
    /// Deletes what the application left behind. Called once the message loop has ended:
    /// until then a timer, a service or the closing panel could write the key again.
    /// </summary>
    internal static void RemoveApplicationState()
    {
        if (!_removeState)
            return;

        if (IsWorkInFlight())
        {
            AppLog.Info("Skipping application state removal because work is still active");
            _removeState = false;
            return;
        }

        _removeState = false;
        HardwareSettings.DeleteAll();
        // Remove any .old/.new update files beside the exe and abandoned driver temp dirs
        // before dropping the log directory so cleanup errors still have a log to write to.
        ApplicationUpdateService.RemoveUpdateLeftovers();
        DriverTransferService.CleanupTempStaging();
        // Written before the folder goes: the log lives in it, and writing after the
        // deletion would recreate the directory with this one line in it.
        AppLog.Info("Application state removed for the uninstall cleanup");
        RemoveLocalData();
    }

    private static void RemoveLocalData()
    {
        var directory = Path.GetDirectoryName(AppLog.FilePath);
        if (string.IsNullOrEmpty(directory))
            return;

        try
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, true);
        }
        catch (Exception exception)
        {
            // Nothing is left to report to: the tray is gone and the process ends here.
            // The log cannot take it either - that would put the folder back.
            Debug.WriteLine(exception);
        }
    }
}
