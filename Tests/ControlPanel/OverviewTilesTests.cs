using Tile = HonorMagicBookHelper.OverviewTileKind;
using Tiles = HonorMagicBookHelper.OverviewTileLayout;

namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static void AssertIds(IReadOnlyList<OverviewTileKind> expected, IReadOnlyList<OverviewTileKind> actual, string message)
    {
        AssertEqual(actual.Count, expected.Count, message);
        AssertEqual(actual.SequenceEqual(expected), true, message);
    }

    private static void VerifyOverviewTilePersistence()
    {
        var defaultList = Tiles.ResolveConfigured(null);
        AssertIds(Tiles.DefaultIds, defaultList, "null registry value resolves to default six tiles");
        AssertEqual(Tiles.DefaultIds.Count, 6, "DefaultIds has six items");
        var secondDefault = Tiles.ResolveConfigured(null);
        AssertEqual(!ReferenceEquals(defaultList, secondDefault), true, "ResolveConfigured returns fresh list instances");
        var defaultCopy = new List<OverviewTileKind>(defaultList);
        defaultCopy.RemoveAt(0);
        AssertIds(Tiles.DefaultIds, defaultList, "mutating returned list does not affect DefaultIds");

        AssertEqual(Tiles.ResolveConfigured("").Count, 0, "empty string stays empty (user removed all)");
        AssertEqual(Tiles.ResolveConfigured("   ").Count, 0, "whitespace string parses to empty");
        AssertEqual(Tiles.Parse(null).Count, 0, "Parse(null) returns empty list");

        AssertIds(new[] { Tile.Battery, Tile.Backlight, Tile.RefreshRate },
            Tiles.ResolveConfigured(" Battery, backLIGHT ,999,-1,unknown_kind, battery ,refresh_rate "),
            "parse trims, ignores case, skips numeric/unknown tokens, and deduplicates first occurrence");
        // IDs are matched case-insensitively: "Battery" is a case variant of id "battery", not a distinct enum-name form.
        AssertIds(new[] { Tile.Battery },
            Tiles.Parse("Battery,Button,True"),
            "only battery matches; non-ID tokens Button and True are filtered");
        AssertEqual(Tiles.Parse("RefreshRate,KeepAwake,FnLock,TouchpadPressure,SpeakerProfile").Count,
            0,
            "PascalCase enum names that are not mere case variants of IDs are rejected");

        // MaxTiles cap applies when loading tampered/oversized registry values, while still skipping
        // unknown and duplicate tokens before reaching the cap.
        var oversizedRaw = "unknown,battery,battery,backlight,refresh_rate,performance,keep_awake,eye_care,win_key_lock,fn_lock,lid_open_power_on,touchscreen";
        var capped = Tiles.ResolveConfigured(oversizedRaw);
        AssertIds(
            new[]
            {
                Tile.Battery, Tile.Backlight, Tile.RefreshRate,
                Tile.Performance, Tile.KeepAwake, Tile.EyeCare,
                Tile.WinKeyLock, Tile.FnLock
            },
            capped,
            "ResolveConfigured caps loaded tiles at MaxTiles (8) after skipping unknowns and duplicates");
        AssertEqual(Tiles.Parse(oversizedRaw).Count, Tiles.MaxTiles, "Parse enforces MaxTiles cap");

        var serializedDefault = Tiles.Serialize(Tiles.DefaultIds);
        AssertEqual(serializedDefault, "battery,performance,refresh_rate,eye_care,backlight,windows_theme", "default IDs serialize without spaces");
        AssertIds(Tiles.DefaultIds, Tiles.ResolveConfigured(serializedDefault), "default Serialize/ResolveConfigured roundtrip");
        AssertIds(Tiles.DefaultIds, Tiles.Parse(serializedDefault), "default Serialize/Parse roundtrip");
        AssertEqual(Tiles.Serialize(Array.Empty<OverviewTileKind>()), "", "empty list serializes to empty string");

        // Multi-step in-memory store loop (no real registry access).
        string? store = null;
        var current = Tiles.ResolveConfigured(store);
        AssertIds(Tiles.DefaultIds, current, "fresh install starts with defaults");

        var expected = new List<OverviewTileKind>(current);
        void Step(IReadOnlyList<OverviewTileKind> next, string label)
        {
            expected.Clear();
            expected.AddRange(next);
            store = Tiles.Serialize(next);
            current = Tiles.ResolveConfigured(store);
            AssertIds(expected, current, label);
        }

        Step(Tiles.Add(current, Tile.ExternalBrightness), "add ExternalBrightness");
        Step(Tiles.Add(current, Tile.KeepAwake), "add KeepAwake");
        Step(Tiles.ReplaceAt(current, 1, Tile.FnLock), "replace index 1 with FnLock");
        Func<OverviewTileKind, bool> visibleWithoutExternal = k => k != Tile.ExternalBrightness;
        Step(Tiles.MoveVisible(current, 7, -1, visibleWithoutExternal), "move last visible earlier across hidden item");
        // Hidden item ExternalBrightness keeps its slot while visible neighbors swap.
        AssertEqual(current[6], Tile.ExternalBrightness, "hidden item keeps raw index after MoveVisible roundtrip");
        Step(Tiles.MoveVisible(current, 6, 1, visibleWithoutExternal), "moving hidden item itself is a no-op");

        while (current.Count > 0)
            Step(Tiles.RemoveAt(current, current.Count - 1), "remove items one by one down to empty");
        AssertEqual(store, "", "removing every tile stores empty string");
        AssertEqual(Tiles.ResolveConfigured(store).Count, 0, "reloading empty string does not resurrect defaults");

        Step(Tiles.ResetToDefault(), "explicit reset restores defaults and persists non-null IDs");
        AssertEqual(store, serializedDefault, "reset persists serialized default IDs");
    }

    private static void VerifyOverviewTileCatalog()
    {
        var values = Enum.GetValues<OverviewTileKind>();
        AssertEqual(values.Length, 36, "OverviewTileKind has 36 members (30 active + 6 retired for legacy configs)");
        AssertEqual(values.Select(v => (int)v).OrderBy(n => n).SequenceEqual(Enumerable.Range(0, 36)), true, "enum values are contiguous 0..35");
        AssertEqual(Tiles.Ids.Count, 36, "Ids dictionary has 36 entries");

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var kind in values)
        {
            var id = Tiles.ToId(kind);
            AssertEqual(!string.IsNullOrEmpty(id), true, "ToId returns non-empty string");
            AssertEqual(System.Text.RegularExpressions.Regex.IsMatch(id, "^[a-z0-9_]+$"), true, "ToId is lowercase id format");
            AssertEqual(Tiles.Ids[id], kind, "Ids[ToId(kind)] roundtrips");
            AssertEqual(ids.Add(id), true, "ToId values are unique");
            var page = Tiles.GetJumpPage(kind);
            if (kind is Tile.MicMute or Tile.CameraMute)
                AssertEqual(page.HasValue, false, "MicMute and CameraMute have no jump page");
            else
                AssertEqual(page.HasValue && Enum.IsDefined(typeof(PanelPageKind), page.Value), true, "GetJumpPage returns a valid PanelPageKind");
        }

        var expectedIds = new HashSet<string>(new[]
        {
            "battery", "backlight", "refresh_rate", "performance", "keep_awake", "eye_care",
            "win_key_lock", "backlight_schedule", "fn_lock", "lid_open_power_on", "call_noise_reduction",
            "external_brightness", "color_mode", "touchscreen", "eye_care_mode", "natural_light",
            "refresh_rate_auto", "function_hotkeys", "low_charger_alert", "low_battery_alert", "notifications",
            "gesture_brightness", "gesture_volume", "gesture_control_center", "gesture_corners",
            "touchpad_pressure", "touchpad_haptics", "auto_start", "window_topmost", "speaker_profile", "mic_scene",
            "windows_theme", "mic_mute", "camera_mute", "windows_power_mode", "one_time_full_charge"
        }, StringComparer.Ordinal);
        AssertEqual(ids.SetEquals(expectedIds), true, "ToId set matches exact 36 literal stable IDs");

        var threwOutOfRange = false;
        try
        {
            _ = Tiles.ToId((OverviewTileKind)999);
        }
        catch (ArgumentOutOfRangeException)
        {
            threwOutOfRange = true;
        }
        AssertEqual(threwOutOfRange, true, "ToId(999) throws ArgumentOutOfRangeException");

        var retiredKinds = new[]
        {
            Tile.FunctionHotkeys, Tile.LowChargerAlert, Tile.LowBatteryAlert,
            Tile.Notifications, Tile.AutoStart, Tile.WindowTopMost
        };
        var activeExpected = values.Except(retiredKinds).ToHashSet();

        var groups = Tiles.CandidatesGrouped(Array.Empty<OverviewTileKind>(), _ => true);
        AssertEqual(groups.Count, 5, "CandidatesGrouped returns five groups when nothing excluded");
        var expectedCounts = new[] { 6, 7, 4, 7, 6 };
        for (int i = 0; i < groups.Count; i++)
        {
            AssertEqual((int)groups[i].Group, i, "groups are ordered 0..4");
            AssertEqual(groups[i].Kinds.Count, expectedCounts[i], "group candidate count matches fixed table");
        }
        var flatKinds = groups.SelectMany(g => g.Kinds).ToList();
        AssertEqual(flatKinds.Count, 30, "group union has 30 active candidates");
        AssertEqual(flatKinds.Distinct().Count(), 30, "group union has no duplicate candidates");
        AssertEqual(new HashSet<OverviewTileKind>(flatKinds).SetEquals(activeExpected), true, "group union equals the 30 active enum values");
        foreach (var retired in retiredKinds)
            AssertEqual(flatKinds.Contains(retired), false, "retired low-frequency tile is omitted from candidates");

        var legacyParsed = Tiles.Parse("window_topmost,auto_start,notifications,low_battery_alert,low_charger_alert,function_hotkeys");
        AssertEqual(legacyParsed.Count, 6, "retired tile IDs still parse for existing registry configs");

        var excludedConfigured = new[] { Tile.Battery, Tile.Touchscreen, Tile.MicScene };
        var filtered = Tiles.CandidatesGrouped(
            excludedConfigured,
            k => k != Tile.ColorMode && k != Tile.TouchpadHaptics);
        var filteredFlat = filtered.SelectMany(g => g.Kinds).ToList();
        AssertEqual(filteredFlat.Count, 25, "five filtered candidates are removed from groups");
        foreach (var banned in excludedConfigured.Concat(new[] { Tile.ColorMode, Tile.TouchpadHaptics }))
            AssertEqual(filteredFlat.Contains(banned), false, "filtered candidate is absent");

        var audioSystemExcluded = new[]
        {
            Tile.WindowsTheme, Tile.MicMute, Tile.CameraMute,
            Tile.SpeakerProfile, Tile.MicScene, Tile.CallNoiseReduction
        };
        var withoutAudioSystem = Tiles.CandidatesGrouped(audioSystemExcluded, _ => true);
        AssertEqual(withoutAudioSystem.Any(g => g.Group == OverviewTileGroup.AudioAndSystem), false, "empty group is omitted");
        AssertEqual(withoutAudioSystem.Select(g => (int)g.Group).SequenceEqual(new[] { 0, 1, 2, 3 }), true, "remaining group order preserved");
        AssertEqual(withoutAudioSystem.Select(g => g.Kinds.Count).SequenceEqual(new[] { 6, 7, 4, 7 }), true, "remaining group sizes preserved");

        AssertEqual(Tiles.NextWindowsPowerMode(WindowsPowerMode.BestPowerEfficiency, true), WindowsPowerMode.Balanced, "power mode efficiency -> balanced");
        AssertEqual(Tiles.NextWindowsPowerMode(WindowsPowerMode.Balanced, true), WindowsPowerMode.BestPerformance, "power mode balanced -> best performance when allowed");
        AssertEqual(Tiles.NextWindowsPowerMode(WindowsPowerMode.BestPerformance, true), WindowsPowerMode.BestPowerEfficiency, "power mode best performance -> efficiency");
        AssertEqual(Tiles.NextWindowsPowerMode(WindowsPowerMode.Balanced, false), WindowsPowerMode.BestPowerEfficiency, "power mode balanced -> efficiency when best performance disallowed");
        AssertEqual(Tiles.NextWindowsPowerMode(null, true), WindowsPowerMode.Balanced, "power mode null -> balanced");

        AssertEqual(Tiles.CanToggleOneTimeFullCharge(BatteryProtectionMode.Home, null), true, "one-time full charge enabled in Home mode");
        AssertEqual(Tiles.CanToggleOneTimeFullCharge(BatteryProtectionMode.Office, null), true, "one-time full charge enabled in Office mode");
        AssertEqual(Tiles.CanToggleOneTimeFullCharge(BatteryProtectionMode.Travel, null), true, "one-time full charge enabled in Travel mode");
        AssertEqual(Tiles.CanToggleOneTimeFullCharge(BatteryProtectionMode.Disabled, null), false, "one-time full charge disabled when limit is off");
        AssertEqual(Tiles.CanToggleOneTimeFullCharge(null, null), false, "one-time full charge disabled when limit is unknown");
        AssertEqual(Tiles.CanToggleOneTimeFullCharge(BatteryProtectionMode.Disabled, BatteryProtectionMode.Office), true, "canceling active one-time full charge is allowed even while limit reads Disabled");
    }

    private static void VerifyOverviewTileMoves()
    {
        var configured = new[]
        {
            Tile.Battery, Tile.ExternalBrightness, Tile.Backlight,
            Tile.FnLock, Tile.EyeCare
        };
        Func<OverviewTileKind, bool> isVisible = k => k != Tile.ExternalBrightness && k != Tile.FnLock;

        var moved = Tiles.MoveVisible(configured, 2, -1, isVisible);
        AssertIds(new[] { Tile.Backlight, Tile.ExternalBrightness, Tile.Battery, Tile.FnLock, Tile.EyeCare },
            moved,
            "MoveVisible swaps visible slots only");
        AssertEqual(moved[1], Tile.ExternalBrightness, "hidden index 1 unchanged");
        AssertEqual(moved[3], Tile.FnLock, "hidden index 3 unchanged");
        AssertIds(moved, Tiles.Parse(Tiles.Serialize(moved)), "moved list serializes and parses back");

        // Bounds, hidden entries and zero displacement leave the raw positions unchanged.
        foreach (var (index, delta) in new[] { (0, -1), (4, 1), (1, -1), (1, 1), (-1, 1), (99, 1), (2, 0) })
            AssertIds(configured, Tiles.MoveVisible(configured, index, delta, isVisible),
                $"no move for index={index}, delta={delta}");

        var entries = Tiles.VisibleEntries(configured, isVisible);
        AssertEqual(entries.Count, 3, "only visible entries");
        for (int i = 0; i < entries.Count; i++)
            AssertEqual((entries[i].Kind, entries[i].RawIndex), (configured[i * 2], i * 2), $"entry {i}");

        AssertIds(new[] { Tile.Battery, Tile.ExternalBrightness, Tile.Backlight, Tile.EyeCare },
            Tiles.RemoveAt(configured, 3),
            "RemoveAt removes raw index and shifts later items");

        AssertIds(configured, Tiles.ReplaceAt(configured, -1, Tile.KeepAwake), "ReplaceAt negative index no-op");
        AssertIds(configured, Tiles.ReplaceAt(configured, 99, Tile.KeepAwake), "ReplaceAt out-of-range no-op");
        AssertIds(configured, Tiles.ReplaceAt(configured, 0, Tile.Backlight), "ReplaceAt existing target no-op");
        AssertIds(configured, Tiles.ReplaceAt(configured, 0, Tile.EyeCare), "ReplaceAt existing EyeCare no-op");
        AssertIds(new[] { Tile.KeepAwake, Tile.ExternalBrightness, Tile.Backlight, Tile.FnLock, Tile.EyeCare },
            Tiles.ReplaceAt(configured, 0, Tile.KeepAwake),
            "ReplaceAt new target replaces in place without changing length");

        var eight = new List<OverviewTileKind>
        {
            Tile.Battery, Tile.Backlight, Tile.RefreshRate, Tile.Performance,
            Tile.KeepAwake, Tile.EyeCare, Tile.WinKeyLock, Tile.FnLock
        };
        AssertIds(eight, Tiles.Add(eight, Tile.LidOpenPowerOn), "Add 9th item rejected at MaxTiles");
        AssertIds(eight.Take(5).ToList(), Tiles.Add(eight.Take(5).ToList(), Tile.Battery), "Add duplicate rejected below MaxTiles");
        var replacedFull = Tiles.ReplaceAt(eight, 0, Tile.LidOpenPowerOn);
        AssertEqual(replacedFull.Count, 8, "ReplaceAt on full list keeps count 8");
        AssertEqual(replacedFull[0], Tile.LidOpenPowerOn, "ReplaceAt on full list replaces in place");
        AssertIds(new[] { Tile.Backlight, Tile.Battery, Tile.RefreshRate, Tile.Performance,
                    Tile.KeepAwake, Tile.EyeCare, Tile.WinKeyLock, Tile.FnLock },
            Tiles.MoveVisible(eight, 1, -1, _ => true),
            "MoveVisible works on full 8-item list");
        AssertEqual(Tiles.RemoveAt(eight, 0).Count, 7, "RemoveAt works on full 8-item list");
        AssertIds(Tiles.DefaultIds, Tiles.ResetToDefault(), "ResetToDefault returns fresh default list");
        AssertEqual(!ReferenceEquals(Tiles.ResetToDefault(), Tiles.ResetToDefault()), true, "ResetToDefault returns new list each call");

        // Drag-and-drop reorder helper (MoveVisibleTo) shifts visible items across hidden slots without moving hidden entries.
        var shiftedForward = Tiles.MoveVisibleTo(configured, 0, 4, isVisible);
        AssertIds(new[] { Tile.Backlight, Tile.ExternalBrightness, Tile.EyeCare, Tile.FnLock, Tile.Battery },
            shiftedForward,
            "MoveVisibleTo shifts first visible to last visible while keeping hidden indices");
        AssertEqual(shiftedForward[1], Tile.ExternalBrightness, "MoveVisibleTo preserves hidden slot 1");
        AssertEqual(shiftedForward[3], Tile.FnLock, "MoveVisibleTo preserves hidden slot 3");
        var shiftedBackward = Tiles.MoveVisibleTo(shiftedForward, 4, 0, isVisible);
        AssertIds(configured, shiftedBackward, "MoveVisibleTo roundtrips last visible back to first visible");
        AssertIds(configured, Tiles.MoveVisibleTo(configured, 1, 2, isVisible), "MoveVisibleTo from hidden slot is a no-op");
        AssertIds(configured, Tiles.MoveVisibleTo(configured, 0, 3, isVisible), "MoveVisibleTo to hidden slot is a no-op");
        AssertIds(configured, Tiles.MoveVisibleTo(configured, 0, 0, isVisible), "MoveVisibleTo same slot is a no-op");
        AssertIds(configured, Tiles.MoveVisibleTo(configured, -1, 2, isVisible), "MoveVisibleTo negative index is a no-op");
        AssertIds(configured, Tiles.MoveVisibleTo(configured, 0, 99, isVisible), "MoveVisibleTo out-of-range index is a no-op");

        // Support gating parity rules.
        AssertEqual(Tiles.IsGestureTileSupported(false, true), false, "gesture tile hidden when touchpad hardware absent even if capability is unknown");
        AssertEqual(Tiles.IsGestureTileSupported(true, false), false, "gesture tile hidden when firmware capability reports unsupported");
        AssertEqual(Tiles.IsGestureTileSupported(true, true), true, "gesture tile shown only when both touchpad and capability are true");
        AssertEqual(Tiles.IsEyeCareColorModeSupported(false), false, "screen modes tile hidden without PixelTransformation");
        AssertEqual(Tiles.IsEyeCareColorModeSupported(true), true, "screen modes tile shown with PixelTransformation");
        AssertEqual(Tiles.IsColorModeSupported(true, true), true, "colour mode tile follows DisplayPage gating without requiring HonorNative.icc");
        AssertEqual(Tiles.IsColorModeSupported(true, false), false, "colour mode tile hidden without any available colour space");
        AssertEqual(Tiles.IsColorModeSupported(false, true), false, "colour mode tile hidden when ColorModeController unsupported");
        AssertEqual(Tiles.IsAutoRefreshRateSupported(0), false, "auto refresh rate unsupported with 0 rates");
        AssertEqual(Tiles.IsAutoRefreshRateSupported(1), false, "auto refresh rate unsupported with single rate");
        AssertEqual(Tiles.IsAutoRefreshRateSupported(2), true, "auto refresh rate supported with 2+ rates");
    }

    private static void VerifyOverviewTileCycles()
    {
        var battery = Tiles.NextBatteryMode(BatteryProtectionMode.Office);
        AssertEqual(battery, BatteryProtectionMode.Home, "Battery Office -> Home");
        battery = Tiles.NextBatteryMode(battery);
        AssertEqual(battery, BatteryProtectionMode.Travel, "Battery Home -> Travel");
        battery = Tiles.NextBatteryMode(battery);
        AssertEqual(battery, BatteryProtectionMode.Office, "Battery Travel -> Office");
        AssertEqual(Tiles.NextBatteryMode(null), BatteryProtectionMode.Office, "Battery null -> Office");
        AssertEqual(Tiles.NextBatteryMode(BatteryProtectionMode.Disabled), BatteryProtectionMode.Office, "Battery Disabled -> Office");
        AssertEqual(Tiles.NextBatteryMode((BatteryProtectionMode)999), BatteryProtectionMode.Office, "Battery unknown -> Office");
        var loopBattery = BatteryProtectionMode.Office;
        for (int i = 0; i < 20; i++)
        {
            loopBattery = Tiles.NextBatteryMode(loopBattery);
            AssertEqual(loopBattery != BatteryProtectionMode.Disabled, true, "Battery cycle never enters Disabled");
        }

        AssertEqual(Tiles.NextBacklightLevel(KeyboardBacklightLevel.Off), KeyboardBacklightLevel.Low, "Backlight Off -> Low");
        AssertEqual(Tiles.NextBacklightLevel(KeyboardBacklightLevel.Low), KeyboardBacklightLevel.High, "Backlight Low -> High");
        AssertEqual(Tiles.NextBacklightLevel(KeyboardBacklightLevel.High), KeyboardBacklightLevel.Off, "Backlight High -> Off");
        AssertEqual(Tiles.NextBacklightLevel(null), KeyboardBacklightLevel.Off, "Backlight null -> Off");

        // Tile clicks must reject an unread state before cycling into the compatibility fallback.
        Assert(!Tiles.CanCycleBatteryMode(null), "Battery null cannot cycle");
        Assert(Tiles.CanCycleBatteryMode(BatteryProtectionMode.Home), "Battery known can cycle");
        Assert(!Tiles.CanCycleBacklight(null), "Backlight null cannot cycle");
        Assert(Tiles.CanCycleBacklight(KeyboardBacklightLevel.Low), "Backlight known can cycle");
        Assert(!Tiles.CanCycleFnLock(null), "FnLock null cannot cycle");
        Assert(Tiles.CanCycleFnLock(FnLockMode.FunctionKeys), "FnLock known can cycle");

        AssertEqual(Tiles.NextWinKeyLockMode(WinKeyLockMode.Normal), WinKeyLockMode.BlockStandalone, "WinKey Normal -> BlockStandalone");
        AssertEqual(Tiles.NextWinKeyLockMode(WinKeyLockMode.BlockStandalone), WinKeyLockMode.Normal, "WinKey BlockStandalone -> Normal");
        AssertEqual(Tiles.NextWinKeyLockMode(WinKeyLockMode.BlockAll), WinKeyLockMode.Normal, "WinKey BlockAll -> Normal");
        AssertEqual(Tiles.NextWinKeyLockMode((WinKeyLockMode)99), WinKeyLockMode.Normal, "WinKey unknown -> Normal");
        foreach (var mode in new[] { WinKeyLockMode.Normal, WinKeyLockMode.BlockStandalone, WinKeyLockMode.BlockAll })
            AssertEqual(Tiles.NextWinKeyLockMode(mode) != WinKeyLockMode.BlockAll, true, "NextWinKeyLockMode never returns BlockAll");

        AssertEqual(Tiles.NextFnLockMode(FnLockMode.Multimedia), FnLockMode.FunctionKeys, "FnLock Multimedia -> FunctionKeys");
        AssertEqual(Tiles.NextFnLockMode(FnLockMode.FunctionKeys), FnLockMode.Multimedia, "FnLock FunctionKeys -> Multimedia");
        AssertEqual(Tiles.NextFnLockMode(null), FnLockMode.Multimedia, "FnLock null -> Multimedia");

        AssertEqual(Tiles.NextEyeCareColorMode(EyeCareColorMode.Off), EyeCareColorMode.Ebook, "EyeCareColorMode Off -> Ebook");
        AssertEqual(Tiles.NextEyeCareColorMode(EyeCareColorMode.Ebook), EyeCareColorMode.Comfort, "EyeCareColorMode Ebook -> Comfort");
        AssertEqual(Tiles.NextEyeCareColorMode(EyeCareColorMode.Comfort), EyeCareColorMode.Off, "EyeCareColorMode Comfort -> Off");
        AssertEqual(Tiles.NextEyeCareColorMode((EyeCareColorMode)99), EyeCareColorMode.Off, "EyeCareColorMode unknown -> Off");

        var spaces = new[] { EyeCareColorSpace.Native, EyeCareColorSpace.Srgb, EyeCareColorSpace.P3 };
        AssertEqual(Tiles.NextColorSpace(EyeCareColorSpace.Native, spaces), EyeCareColorSpace.Srgb, "ColorSpace Native -> Srgb");
        AssertEqual(Tiles.NextColorSpace(EyeCareColorSpace.Srgb, spaces), EyeCareColorSpace.P3, "ColorSpace Srgb -> P3");
        AssertEqual(Tiles.NextColorSpace(EyeCareColorSpace.P3, spaces), EyeCareColorSpace.Native, "ColorSpace P3 -> Native");
        AssertEqual(Tiles.NextColorSpace((EyeCareColorSpace)999, spaces), EyeCareColorSpace.Native, "ColorSpace unknown -> first available");
        AssertEqual(Tiles.NextColorSpace(EyeCareColorSpace.Srgb, Array.Empty<EyeCareColorSpace>()),
            EyeCareColorSpace.Srgb,
            "ColorSpace empty available returns current unchanged");
        var allSpaces = new[]
        {
            EyeCareColorSpace.Native, EyeCareColorSpace.Srgb, EyeCareColorSpace.P3, EyeCareColorSpace.CinemaD65,
            EyeCareColorSpace.CinemaDci, EyeCareColorSpace.Hdtv, EyeCareColorSpace.Sdtv, EyeCareColorSpace.Sdtv9300,
            EyeCareColorSpace.SdtvPal, EyeCareColorSpace.GraphicDesign, EyeCareColorSpace.PhotographyPrinting,
            EyeCareColorSpace.GamePro, EyeCareColorSpace.MagicP3, EyeCareColorSpace.MagicVivid
        };
        AssertEqual(allSpaces.Length, 14, "full color space list has 14 entries");
        var csLoop = EyeCareColorSpace.Native;
        for (int i = 0; i < 14; i++)
        {
            csLoop = Tiles.NextColorSpace(csLoop, allSpaces);
            AssertEqual(allSpaces.Contains(csLoop), true, "ColorSpace cycle stays within available list");
        }
        AssertEqual(csLoop, EyeCareColorSpace.Native, "ColorSpace 14-step cycle returns to start");

        AssertEqual(Tiles.NextTouchpadPressure(TouchpadPressureSensitivity.Low), TouchpadPressureSensitivity.High, "Pressure Low -> High");
        AssertEqual(Tiles.NextTouchpadPressure(TouchpadPressureSensitivity.High), TouchpadPressureSensitivity.Low, "Pressure High -> Low");
        AssertEqual(Tiles.NextTouchpadPressure(null), TouchpadPressureSensitivity.Low, "Pressure null -> Low");
        AssertEqual(Tiles.NextTouchpadPressure((TouchpadPressureSensitivity)99), TouchpadPressureSensitivity.Low, "Pressure unknown -> Low");

        AssertEqual(Tiles.NextTouchpadHaptics(TouchpadHapticsLevel.Low), TouchpadHapticsLevel.Medium, "Haptics Low -> Medium");
        AssertEqual(Tiles.NextTouchpadHaptics(TouchpadHapticsLevel.Medium), TouchpadHapticsLevel.High, "Haptics Medium -> High");
        AssertEqual(Tiles.NextTouchpadHaptics(TouchpadHapticsLevel.High), TouchpadHapticsLevel.Low, "Haptics High -> Low");
        AssertEqual(Tiles.NextTouchpadHaptics(null), TouchpadHapticsLevel.Low, "Haptics null -> Low");
        AssertEqual(Tiles.NextTouchpadHaptics((TouchpadHapticsLevel)99), TouchpadHapticsLevel.Low, "Haptics unknown -> Low");

        AssertEqual(Tiles.NextMicrophoneScene(MicrophoneScene.Single), MicrophoneScene.Group, "Mic Single -> Group");
        AssertEqual(Tiles.NextMicrophoneScene(MicrophoneScene.Group), MicrophoneScene.Ambient, "Mic Group -> Ambient");
        AssertEqual(Tiles.NextMicrophoneScene(MicrophoneScene.Ambient), MicrophoneScene.Single, "Mic Ambient -> Single");
        AssertEqual((int)Tiles.NextMicrophoneScene(MicrophoneScene.Group), 19, "Mic underlying value 3 -> 19");
        AssertEqual((int)Tiles.NextMicrophoneScene(MicrophoneScene.Single), 3, "Mic underlying value 2 -> 3");
        AssertEqual((int)Tiles.NextMicrophoneScene(MicrophoneScene.Ambient), 2, "Mic underlying value 19 -> 2");
        AssertEqual(Tiles.NextMicrophoneScene(null), MicrophoneScene.Single, "Mic null -> Single");
        AssertEqual(Tiles.NextMicrophoneScene((MicrophoneScene)7), MicrophoneScene.Single, "Mic unknown -> Single");

        var pair = new[] { AudioProfile.Movie, AudioProfile.Game };
        AssertEqual(Tiles.NextSpeakerProfile(AudioProfile.Movie, pair), AudioProfile.Game, "Speaker Movie -> Game");
        AssertEqual(Tiles.NextSpeakerProfile(AudioProfile.Game, pair), AudioProfile.Movie, "Speaker Game -> Movie");
        AssertEqual(Tiles.NextSpeakerProfile(null, pair), AudioProfile.Movie, "Speaker null -> first profile");
        AssertEqual(Tiles.NextSpeakerProfile(AudioProfile.Game, new[] { AudioProfile.Movie }), AudioProfile.Movie, "Speaker current not in list -> first");
        AssertEqual(Tiles.NextSpeakerProfile(AudioProfile.Movie, Array.Empty<AudioProfile>()).HasValue, false, "Speaker empty list -> null");
        AssertEqual(Tiles.NextSpeakerProfile(AudioProfile.Movie, null).HasValue, false, "Speaker null list -> null");
    }

    private static void VerifyAnimationExpiry()
    {
        static void Check(bool busy, bool animate, long[] expiries, int expected)
        {
            var delay = OverviewPage.ComputeTileAnimDelayMilliseconds(busy, animate, 1000, expiries, 1000);
            AssertEqual(delay, expected, $"busy={busy}, animate={animate}, expiries={string.Join(',', expiries)}");
        }

        Check(true, true, [], 16);
        Check(true, false, [long.MaxValue], 0);
        Check(true, false, [2500], 1500);
        Check(false, true, [1500], 500);
        Check(false, true, [1500, 1200], 200);
        Check(false, false, [900, 1000, long.MaxValue], 0);
    }
}
