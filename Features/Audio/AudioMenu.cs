namespace HonorMagicBookHelper;

internal static class AudioMenu
{
    /// <summary>
    /// The tray copy of the page. The write needs the privileged task, so the item starts the
    /// apply and returns: the outcome is in the log, and the next open of the menu reads the
    /// profile that Nahimic actually holds.
    /// </summary>
    internal static void Build(NativePopupMenu menu)
    {
        if (SpeakerEffectController.IsAvailable)
        {
            var current = AudioController.Current;
            foreach (var profile in SpeakerEffectController.Profiles)
            {
                var value = profile;
                menu.AddItem(
                    SpeakerEffectController.Name(value),
                    () => _ = HardwareCommand.ApplyAsync(
                        () => PrivilegedHardware.TryRunAudioProfileTaskAsync(value),
                        "--set-audio-profile",
                        value.ToString(),
                        L.T("Не удалось применить звуковой профиль.",
                            "Could not apply the audio profile.",
                            "无法应用音效模式。"),
                        () => { }),
                    @checked: current == value);
            }
        }

        if (!MicrophoneSceneController.IsAvailable)
            return;

        var microphone = menu.AddSubMenu(
            L.T("Микрофон", "Microphone", "麦克风拾音"));
        var scene = AudioController.CachedMicrophone;
        _ = Task.Run(MicrophoneSceneController.Read);
        foreach (var value in new[] { MicrophoneScene.Single, MicrophoneScene.Group, MicrophoneScene.Ambient })
        {
            var target = value;
            microphone.AddItem(
                MicrophoneSceneController.Name(target),
                () => _ = AudioController.ApplyMicrophoneFromMenuAsync(target),
                @checked: scene == target);
        }
    }
}
