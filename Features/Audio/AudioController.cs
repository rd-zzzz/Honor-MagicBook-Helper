namespace HonorMagicBookHelper;

/// <summary>
/// The speaker presets, from the point of view of the window and the tray menu. The state is
/// read from Nahimic every time instead of being remembered, because PC Manager writes the same
/// value and whichever tool changed it last is the truth.
/// </summary>
internal static class AudioController
{
    internal static bool IsSupported => NahimicAudio.IsAvailable;

    internal static AudioProfile? Current => NahimicAudio.Current;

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
}
