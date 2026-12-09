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
        if (NahimicAudio.IsAvailable)
        {
            var current = AudioController.Current;
            foreach (var profile in NahimicAudio.Profiles)
            {
                var value = profile;
                menu.AddItem(
                    NahimicAudio.Name(value),
                    () => _ = AudioController.ApplyAsync(value),
                    @checked: current == value);
            }
        }

        if (!MicrophoneSceneController.IsAvailable)
            return;

        var microphone = menu.AddSubMenu(
            L.T("Микрофон", "Microphone", "麦克风拾音"),
            L.T("Что слышит микрофон; обрабатывает APO захвата.",
                "What the microphone listens to; the capture APO does the processing.",
                "麦克风拾取的范围，由采集 APO 处理。"));
        var scene = AudioController.Microphone;
        foreach (var value in new[] { MicrophoneScene.Single, MicrophoneScene.Group, MicrophoneScene.Ambient })
        {
            var target = value;
            microphone.AddItem(
                MicrophoneSceneController.Name(target),
                () => MicrophoneSceneController.Write(target),
                @checked: scene == target);
        }
    }
}
