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
        var addedAny = false;
        var backend = SpeakerEffectController.ActiveBackend;
        if (backend != SpeakerBackendKind.None)
        {
            addedAny = true;
            AudioProfile? current;
            if (backend == SpeakerBackendKind.DtsXUltra)
            {
                current = DtsAudioRpc.CachedProfile;
                _ = Task.Run(DtsAudioRpc.Read);
            }
            else
            {
                current = AudioController.Current;
            }

            foreach (var profile in SpeakerEffectController.Profiles)
            {
                var value = profile;
                menu.AddItem(
                    SpeakerEffectController.Name(value),
                    () => _ = AudioController.ApplyFromMenuAsync(value),
                    @checked: current == value);
            }
        }

        if (MicrophoneSceneController.IsAvailableCached)
        {
            addedAny = true;
            var microphone = menu.AddSubMenu(
                L.T("Микрофон", "Microphone", "麦克风拾音"));
            var scene = AudioController.CachedMicrophone;
            _ = AudioController.ReadMicrophoneAsync();
            foreach (var value in new[] { MicrophoneScene.Single, MicrophoneScene.Group, MicrophoneScene.Ambient })
            {
                var target = value;
                microphone.AddItem(
                    MicrophoneSceneController.Name(target),
                    () => _ = AudioController.ApplyMicrophoneFromMenuAsync(target),
                    @checked: scene == target);
            }
        }

        if (!CallNoiseReductionController.IsAvailableCached)
            return;

        if (addedAny)
            menu.AddSeparator();

        var callNoise = AudioController.CachedCallNoiseReduction;
        _ = Task.Run(CallNoiseReductionController.Read);
        menu.AddItem(
            L.T("Шумоподавление звонков", "Call noise reduction", "通话降噪"),
            () => _ = AudioController.ToggleCallNoiseReductionFromMenuAsync(),
            @checked: callNoise == true);
    }
}
