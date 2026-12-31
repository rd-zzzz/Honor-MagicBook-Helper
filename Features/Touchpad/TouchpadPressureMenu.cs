namespace HonorMagicBookHelper;

internal static class TouchpadPressureMenu
{
    internal static void Build(NativePopupMenu menu)
    {
        var current = HardwareSettings.TouchpadPressure;

        AddLevel(menu, L.T("Низкая", "Low", "低"), TouchpadPressureSensitivity.Low, current);
        AddLevel(menu, L.T("Высокая", "High", "高"), TouchpadPressureSensitivity.High, current);
    }

    private static void AddLevel(
        NativePopupMenu menu, string text, TouchpadPressureSensitivity level,
        TouchpadPressureSensitivity? current)
    {
        menu.AddItem(text, () => Apply(level), @checked: current == level);
    }

    private static async void Apply(TouchpadPressureSensitivity level)
    {
        var (_, error) = await TouchpadApplyService.ApplyPressureAsync(level);
        if (error is not null)
            MessageBox.Show(error, "Honor MagicBook Helper", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
}
