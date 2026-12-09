namespace HonorMagicBookHelper;

/// <summary>
/// Function keys whose action the application performs itself.
///
/// Brightness, volume, the backlight and the touchpad are absent on purpose: the embedded
/// controller changes those values before any software is told about the press, so another
/// action cannot be assigned to them without a keyboard filter driver.
/// </summary>
internal enum HotkeyKey
{
    F7,
    F8,
    F10,
    F12,
    FnR,
    Yoyo
}

/// <summary>What a remappable key does. <see cref="None"/> keeps the press silent.</summary>
internal enum HotkeyAction
{
    None,
    MicMute,
    Camera,
    Screenshot,
    ControlPanel,
    RefreshRate
}

/// <summary>
/// The action assigned to each remappable key.
///
/// The default is not stored: a key without a registry value keeps the action it had
/// before the mapping existed, so an upgrade changes nothing until someone chooses. Picking
/// a key's own default again clears the value instead of storing it - a default that later
/// changes should reach that key too.
/// </summary>
internal static class HotkeyBindings
{
    /// <summary>The keys in the order the page lists them.</summary>
    internal static readonly HotkeyKey[] Keys =
    [
        HotkeyKey.F7,
        HotkeyKey.F8,
        HotkeyKey.F10,
        HotkeyKey.F12,
        HotkeyKey.FnR,
        HotkeyKey.Yoyo
    ];

    /// <summary>The actions in the order the menu lists them.</summary>
    internal static readonly HotkeyAction[] Actions =
    [
        HotkeyAction.MicMute,
        HotkeyAction.Camera,
        HotkeyAction.Screenshot,
        HotkeyAction.ControlPanel,
        HotkeyAction.RefreshRate,
        HotkeyAction.None
    ];

    /// <summary>The action a key keeps while no other one is chosen.</summary>
    internal static HotkeyAction Default(HotkeyKey key) => key switch
    {
        HotkeyKey.F7 => HotkeyAction.MicMute,
        HotkeyKey.F8 => HotkeyAction.Camera,
        HotkeyKey.F10 => HotkeyAction.ControlPanel,
        HotkeyKey.F12 => HotkeyAction.Screenshot,
        HotkeyKey.FnR => HotkeyAction.RefreshRate,
        _ => HotkeyAction.None
    };

    /// <summary>The action the key performs now.</summary>
    internal static HotkeyAction Resolve(HotkeyKey key)
        => HardwareSettings.GetHotkeyBinding(key) ?? Default(key);

    internal static void Assign(HotkeyKey key, HotkeyAction action)
        => HardwareSettings.SetHotkeyBinding(key, action == Default(key) ? null : action);

    internal static void ResetAll()
    {
        foreach (var key in Keys)
            HardwareSettings.SetHotkeyBinding(key, null);
    }
}
