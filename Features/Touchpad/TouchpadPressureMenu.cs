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

    private static void Apply(TouchpadPressureSensitivity level)
    {
        try
        {
            TouchpadPressureController.SetLevel(level);
            HardwareSettings.TouchpadPressure = level;
        }
        catch (Exception exception)
        {
            AppLog.Error("Failed to set touchpad press sensitivity", exception);
            MessageBox.Show(exception.Message, "Honor MagicBook Helper",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
