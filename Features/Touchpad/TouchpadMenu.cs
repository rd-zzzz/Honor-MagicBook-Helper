namespace HonorMagicBookHelper;

/// <summary>
/// The single "Touchpad" tray submenu: press sensitivity, haptic feedback strength
/// and gestures at the edges and in the top corners. All groups live in the touchpad
/// firmware and are re-applied at the same points.
/// </summary>
internal static class TouchpadMenu
{
    internal static void Build(NativePopupMenu menu)
    {
        var hasFeel = TouchpadVendorLink.SupportsForcePadFeel;
        if (hasFeel)
        {
            menu.AddItem(L.T("Чувствительность нажатия", "Press sensitivity", "按压灵敏度"), null, enabled: false);
            TouchpadPressureMenu.Build(menu);

            menu.AddSeparator();

            menu.AddItem(L.T("Интенсивность вибрации", "Vibration strength", "振动强度"), null, enabled: false);
            TouchpadHapticsMenu.Build(menu);
        }

        if (TouchpadGesturesController.All.Any(TouchpadVendorLink.IsGestureSupported))
        {
            if (hasFeel)
                menu.AddSeparator();

            menu.AddItem(L.T("Жесты тачпада", "Touchpad gestures", "触控板手势"), null, enabled: false);
            TouchpadGesturesMenu.Build(menu);
        }
    }
}
