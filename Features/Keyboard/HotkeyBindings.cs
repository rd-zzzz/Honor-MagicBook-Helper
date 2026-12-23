namespace HonorMagicBookHelper;

/// <summary>
/// Function keys whose action the application performs itself.
///
/// Brightness, volume, the backlight and the touchpad are absent on purpose: the embedded
/// controller changes those values before any software is told about the press, so another
/// action cannot be assigned to them without a keyboard filter driver. Their <em>actions</em>
/// can still be given to these keys - that direction only needs the application to call the
/// same channel.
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

/// <summary>
/// What a remappable key does. <see cref="None"/> keeps the press silent.
///
/// Three kinds live here: the actions this application implements (microphone, camera,
/// backlight...), the ones Windows implements and only needs the standard key for (volume,
/// media, lock), and <see cref="Calculator"/>, which just starts a program.
/// </summary>
internal enum HotkeyAction
{
    None,
    MicMute,
    Camera,
    Screenshot,
    ControlPanel,
    RefreshRate,
    PerformanceMode,
    EyeCare,
    BrightnessUp,
    BrightnessDown,
    BacklightCycle,
    Touchscreen,
    VolumeUp,
    VolumeDown,
    VolumeMute,
    PlayPause,
    NextTrack,
    PreviousTrack,
    LockScreen,
    ScreenOff,
    Calculator,
    SystemTheme,
    KeepAwake,
    WinKeyLock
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

    /// <summary>
    /// The actions in the order the menu lists them, grouped by where the work happens.
    /// The separators are not decoration: twenty entries in one column read as a wall.
    /// </summary>
    internal static readonly HotkeyAction[][] ActionGroups =
    [
        [
            HotkeyAction.MicMute,
            HotkeyAction.Camera,
            HotkeyAction.Screenshot,
            HotkeyAction.ControlPanel,
            HotkeyAction.RefreshRate,
            HotkeyAction.PerformanceMode,
            HotkeyAction.EyeCare
        ],
        [
            HotkeyAction.BrightnessUp,
            HotkeyAction.BrightnessDown,
            HotkeyAction.BacklightCycle,
            HotkeyAction.Touchscreen
        ],
        [
            HotkeyAction.VolumeUp,
            HotkeyAction.VolumeDown,
            HotkeyAction.VolumeMute,
            HotkeyAction.PlayPause,
            HotkeyAction.NextTrack,
            HotkeyAction.PreviousTrack
        ],
        [
            HotkeyAction.LockScreen,
            HotkeyAction.ScreenOff,
            HotkeyAction.Calculator,
            HotkeyAction.SystemTheme,
            HotkeyAction.KeepAwake,
            HotkeyAction.WinKeyLock
        ],
        [
            HotkeyAction.None
        ]
    ];

    /// <summary>Every action once, for the width of the button that opens the list.</summary>
    internal static IEnumerable<HotkeyAction> Actions => ActionGroups.SelectMany(group => group);

    /// <summary>The action a key keeps while no other one is chosen.</summary>
    internal static HotkeyAction Default(HotkeyKey key) => key switch
    {
        HotkeyKey.F7 => HotkeyAction.MicMute,
        HotkeyKey.F8 => HotkeyAction.Camera,
        HotkeyKey.F10 => HotkeyAction.ControlPanel,
        HotkeyKey.F12 => HotkeyAction.Screenshot,
        HotkeyKey.FnR => HotkeyAction.RefreshRate,
        HotkeyKey.Yoyo => HotkeyAction.ControlPanel,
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
