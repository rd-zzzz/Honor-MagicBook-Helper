using System.ComponentModel;
using System.Diagnostics;

namespace HonorMagicBookHelper;

/// <summary>
/// The result of applying a setting for the control panel window: in the window a refusal is shown
/// as a line inside the section rather than a dialog, so the outcome is needed as a separate value.
/// </summary>
internal enum HardwareApplyOutcome
{
    Applied,
    Declined,
    Busy,
    PerformanceRejected,
    Failed
}

/// <summary>
/// The common scenario for applying a hardware setting from the tray menu.
///
/// First the command goes to the background scheduler task, which already runs
/// with administrator rights and does not show a UAC prompt. If the task is not
/// installed yet or did not respond, the application is restarted elevated:
/// that run both applies the setting and registers the task for the future.
/// </summary>
internal static class HardwareCommand
{
    /// <param name="tryPrivilegedTask">Attempt to execute the command through the background task.</param>
    /// <param name="argument">Command-line argument for the fallback launch with UAC.</param>
    /// <param name="value">The argument value.</param>
    /// <param name="startFailedMessage">Message if the process could not be started.</param>
    /// <param name="onApplied">Called only after a successful apply.</param>
    internal static async Task ApplyAsync(
        Func<Task<bool>> tryPrivilegedTask,
        string argument,
        string value,
        string startFailedMessage,
        Action onApplied)
    {
        var applied = false;
        try
        {
            applied = await tryPrivilegedTask() || await RunElevatedAsync(argument, value, startFailedMessage);
        }
        catch (HardwareCommandBusyException exception)
        {
            // Not a hardware refusal and not a refusal of elevation: the command simply did
            // not get into the single slot because another one is already there. The person
            // pressed the button - they need to be told about it, but not as an error.
            MessageBox.Show(exception.Message, "Honor MagicBook Helper",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (HardwareCommandUnconfirmedException exception)
        {
            // The command reached the privileged task, so a UAC fallback would write the
            // hardware a second time. The person is told that the state is not confirmed
            // instead, and a silent sensor read brings the real value to the panel.
            _ = PrivilegedHardware.TryReadSensorsSilentlyAsync();
            MessageBox.Show(exception.Message, "Honor MagicBook Helper",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode == 1223)
        {
            // The user cancelled the UAC prompt - exit silently.
            PrivilegedHardware.NoteElevationDeclined();
        }
        catch (ElevationHandledException)
        {
            // The privileged instance has already shown the hardware error.
            // A second UAC and a second window would be redundant.
        }
        catch (Exception exception)
        {
            MessageBox.Show(exception.Message, "Honor MagicBook Helper", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        if (applied)
            RunAppliedCallbackSafely(onApplied);
    }

    /// <summary>
    /// Runs <paramref name="onApplied"/> outside the hardware try/catch so a post-apply
    /// state/notification error is logged instead of misreported as a failed hardware write.
    /// </summary>
    internal static void RunAppliedCallbackSafely(Action onApplied, Action<Exception>? logError = null)
    {
        try
        {
            onApplied();
        }
        catch (Exception exception)
        {
            if (logError is not null)
                logError(exception);
            else
                AppLog.Error("Post-apply callback failed after hardware command succeeded", exception);
        }
    }

    /// <summary>
    /// The same apply, but for the window: the outcome is returned to the caller so
    /// the section status line shows "applied / declined / busy / failure".
    /// There are no dialogs here: in the window they only interrupt the work.
    /// </summary>
    internal static Task<(HardwareApplyOutcome Outcome, string? Error)> ApplyInlineAsync(
        Func<Task<bool>> tryPrivilegedTask, string argument, string value)
        => ApplyInlineAsync(tryPrivilegedTask, () => RunElevatedAsync(argument, value, L.T(
                "Не удалось запустить применение настройки.",
                "Could not start applying the setting.",
                "无法启动设置的应用过程。")));

    internal static async Task<(HardwareApplyOutcome Outcome, string? Error)> ApplyInlineAsync(
        Func<Task<bool>> tryPrivilegedTask, Func<Task<bool>> runElevated)
    {
        try
        {
            if (await tryPrivilegedTask())
                return (HardwareApplyOutcome.Applied, null);

            var applied = await runElevated();
            return applied
                ? (HardwareApplyOutcome.Applied, null)
                : (HardwareApplyOutcome.Failed, L.T(
                    "Настройка не применилась. Подробности в журнале.",
                    "The setting was not applied. See the log for details.",
                    "设置未生效，详情见日志。"));
        }
        catch (HardwareCommandBusyException exception)
        {
            return (HardwareApplyOutcome.Busy, exception.Message);
        }
        catch (HardwareCommandUnconfirmedException exception)
        {
            // The same rule as in the menu path: the command is already in the privileged
            // task, so no second UAC. Busy is the closest outcome the section can show -
            // the command is in flight, not refused and not failed.
            _ = PrivilegedHardware.TryReadSensorsSilentlyAsync();
            return (HardwareApplyOutcome.Busy, exception.Message);
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode == 1223)
        {
            // The person dismissed the UAC prompt: this is not a hardware error.
            PrivilegedHardware.NoteElevationDeclined();
            return (HardwareApplyOutcome.Declined, null);
        }
        catch (PerformanceRejectedException exception)
        {
            return (HardwareApplyOutcome.PerformanceRejected, exception.Message);
        }
        catch (ElevationHandledException)
        {
            // The elevated instance has already shown the reason for the refusal itself.
            return (HardwareApplyOutcome.Failed, L.T(
                "Настройка не применилась. Подробности в журнале.",
                "The setting was not applied. See the log for details.",
                "设置未生效，详情见日志。"));
        }
        catch (Exception exception)
        {
            return (HardwareApplyOutcome.Failed, exception.Message);
        }
    }

    private static async Task<bool> RunElevatedAsync(string argument, string value, string startFailedMessage)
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
        startInfo.ArgumentList.Add(argument);
        startInfo.ArgumentList.Add(value);

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException(startFailedMessage);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            // The error window of the privileged instance could have been waiting for a person.
            AppLog.Error($"Elevated command {argument} did not finish in time");
            return false;
        }
        PrivilegedHardware.CheckElevatedPerformanceResult(argument, process.ExitCode);
        return process.ExitCode == 0;
    }
}
