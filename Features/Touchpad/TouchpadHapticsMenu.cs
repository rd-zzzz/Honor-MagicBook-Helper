namespace HonorMagicBookHelper;

internal static class TouchpadHapticsMenu
{
    internal static void Build(NativePopupMenu menu)
    {
        var current = HardwareSettings.TouchpadHaptics;

        AddLevel(menu, L.T("Низкая", "Low", "低"), TouchpadHapticsLevel.Low, current);
        AddLevel(menu, L.T("Умеренная", "Medium", "中"), TouchpadHapticsLevel.Medium, current);
        AddLevel(menu, L.T("Высокая", "High", "高"), TouchpadHapticsLevel.High, current);
    }

    private static void AddLevel(
        NativePopupMenu menu, string text, TouchpadHapticsLevel level, TouchpadHapticsLevel? current)
    {
        menu.AddItem(text, () => Apply(level), @checked: current == level);
    }

    private static async void Apply(TouchpadHapticsLevel level)
    {
        var (_, error) = await TouchpadApplyService.ApplyHapticsAsync(level);
        if (error is not null)
            MessageBox.Show(error, "Honor MagicBook Helper", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
}
