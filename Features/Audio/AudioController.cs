namespace HonorMagicBookHelper;

/// <summary>
/// The speaker presets, from the point of view of the window and the tray menu. The state is
/// read from the active speaker backend every time instead of being remembered, because PC
/// Manager writes the same value and whichever tool changed it last is the truth.
/// </summary>
internal static class AudioController
{
    /// <summary>
    /// Either half is enough for the page to exist: speaker presets need Nahimic, HONOR Histen,
    /// or Awinic; pickup modes need a supported microphone backend; a machine may have one
    /// without the other.
    /// </summary>
    internal static bool IsSupported => SpeakerEffectController.IsAvailable || MicrophoneSceneController.IsAvailable;

    internal static AudioProfile? Current => SpeakerEffectController.Current;

    internal static MicrophoneScene? Microphone => MicrophoneSceneController.Read();

    internal static MicrophoneScene? CachedMicrophone => MicrophoneSceneController.CachedScene;

    /// <summary>
    /// Writes the profile through the privileged task: the Nahimic settings live under HKLM,
    /// and the task is what keeps the click free of a UAC prompt.
    /// </summary>
    internal static Task<(HardwareApplyOutcome Outcome, string? Error)> ApplyAsync(AudioProfile profile)
    {
        AppLog.Info($"Audio profile requested: {profile}");
        return HardwareCommand.ApplyInlineAsync(
            () => PrivilegedHardware.TryRunAudioProfileTaskAsync(profile),
            "--set-audio-profile",
            profile.ToString());
    }

    /// <summary>
    /// Writes the microphone pickup mode in user mode first. Escalates through the privileged
    /// task only when the active backend reports <see cref="MicrophoneWriteStatus.NeedsElevation"/>
    /// (for example <c>E_ACCESSDENIED</c> on Senary <c>IPropertyStore</c>).
    /// </summary>
    internal static async Task<(HardwareApplyOutcome Outcome, string? Error)> ApplyMicrophoneAsync(MicrophoneScene scene)
    {
        AppLog.Info($"Microphone pickup scene requested: {scene}");
        MicrophoneWriteStatus status;
        try
        {
            status = await Task.Run(() => MicrophoneSceneController.WriteDirect(scene));
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not change microphone scene to {scene}", exception);
            return (HardwareApplyOutcome.Failed, L.T(
                "Драйвер не принял режим микрофона.",
                "The driver did not accept the microphone mode.",
                "驱动没有接受麦克风拾音模式。"));
        }

        return status switch
        {
            MicrophoneWriteStatus.Applied => (HardwareApplyOutcome.Applied, null),
            MicrophoneWriteStatus.NeedsElevation => await HardwareCommand.ApplyInlineAsync(
                () => PrivilegedHardware.TryRunMicrophoneSceneTaskAsync(scene),
                "--set-microphone-scene",
                scene.ToString()),
            _ => (HardwareApplyOutcome.Failed, L.T(
                "Драйвер не принял режим микрофона.",
                "The driver did not accept the microphone mode.",
                "驱动没有接受麦克风拾音模式。"))
        };
    }

    internal static async Task ApplyMicrophoneFromMenuAsync(MicrophoneScene scene)
    {
        AppLog.Info($"Microphone pickup scene requested from menu: {scene}");
        MicrophoneWriteStatus status;
        try
        {
            status = await Task.Run(() => MicrophoneSceneController.WriteDirect(scene));
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not switch microphone pickup mode to {scene}", exception);
            return;
        }

        if (status == MicrophoneWriteStatus.NeedsElevation)
        {
            await HardwareCommand.ApplyAsync(
                () => PrivilegedHardware.TryRunMicrophoneSceneTaskAsync(scene),
                "--set-microphone-scene",
                scene.ToString(),
                L.T("Не удалось переключить режим микрофона.",
                    "Could not switch the microphone pickup mode.",
                    "无法切换麦克风拾音模式。"),
                // Refresh tray-side cache from the driver after the elevated child process exits.
                () => _ = Task.Run(MicrophoneSceneController.Read));
        }
        else if (status != MicrophoneWriteStatus.Applied)
        {
            AppLog.Error($"Could not switch microphone pickup mode to {scene} (status={status})");
        }
    }
}
