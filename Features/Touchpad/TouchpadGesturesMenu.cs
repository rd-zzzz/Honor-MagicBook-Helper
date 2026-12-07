namespace HonorMagicBookHelper;

internal static class TouchpadGesturesMenu
{
    internal static void Build(NativePopupMenu menu)
    {
        AddGesture(menu,
            L.T("Яркость (слева)", "Brightness (left)", "亮度（左侧）"),
            L.T("Проведите вертикально вдоль левого края одним пальцем.",
                "Swipe vertically along the left edge with one finger.",
                "用一根手指沿左边缘垂直滑动。"),
            TouchpadEdgeGesture.Brightness);

        AddGesture(menu,
            L.T("Громкость (справа)", "Volume (right)", "音量（右侧）"),
            L.T("Проведите вертикально вдоль правого края одним пальцем.",
                "Swipe vertically along the right edge with one finger.",
                "用一根手指沿右边缘垂直滑动。"),
            TouchpadEdgeGesture.Volume);

        AddGesture(menu,
            L.T("Открыть панель (справа)", "Open panel (right)", "打开面板（右侧）"),
            L.T("Проведите двумя пальцами от правого края влево, чтобы открыть или закрыть панель программы.",
                "Swipe left from the right edge with two fingers to open or close this app's panel.",
                "双指从右边缘向左滑动，打开或关闭本程序的控制面板。"),
            TouchpadEdgeGesture.ControlCenter);

        AddGesture(menu,
            L.T("Закрыть / свернуть (углы)", "Close / minimize (corners)", "关闭 / 最小化（角落）"),
            L.T("Нажмите верхний левый угол, чтобы свернуть окно, верхний правый - чтобы закрыть.",
                "Press the top-left corner to minimize the window, the top-right to close it.",
                "按压左上角最小化窗口，右上角关闭窗口。"),
            TouchpadEdgeGesture.WindowCorners);
    }

    private static void AddGesture(
        NativePopupMenu menu, string text, string tooltip, TouchpadEdgeGesture gesture)
    {
        var enabled = TouchpadGesturesController.IsEnabled(gesture);
        menu.AddItem(text, () => Toggle(gesture, !enabled), @checked: enabled, tooltip: tooltip);
    }

    private static void Toggle(TouchpadEdgeGesture gesture, bool enabled)
    {
        try
        {
            TouchpadGesturesController.Apply(gesture, enabled);
        }
        catch (Exception exception)
        {
            AppLog.Error($"Failed to set touchpad edge gesture {gesture}", exception);
            MessageBox.Show(exception.Message, "Honor MagicBook Helper",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
