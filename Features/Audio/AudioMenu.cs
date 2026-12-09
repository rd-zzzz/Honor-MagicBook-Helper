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
}
