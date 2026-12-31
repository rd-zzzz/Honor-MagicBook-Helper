namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static void VerifyOverviewTileLayout()
    {
        VerifyOverviewTilePersistence();
        VerifyOverviewTileCatalog();
        VerifyOverviewTileMoves();
        VerifyOverviewTileCycles();
    }

    private static void AssertIds(IReadOnlyList<OverviewTileKind> expected, IReadOnlyList<OverviewTileKind> actual, string message)
    {
        AssertEqual(actual.Count, expected.Count, message);
        AssertEqual(actual.SequenceEqual(expected), true, message);
    }

    private static void VerifyOverviewTilePersistence()
    {
        var defaultList = OverviewTileLayout.ResolveConfigured(null);
        AssertIds(OverviewTileLayout.DefaultIds, defaultList, "null registry value resolves to default six tiles");
        AssertEqual(OverviewTileLayout.DefaultIds.Count, 6, "DefaultIds has six items");
        var secondDefault = OverviewTileLayout.ResolveConfigured(null);
        AssertEqual(!ReferenceEquals(defaultList, secondDefault), true, "ResolveConfigured returns fresh list instances");
        var defaultCopy = new List<OverviewTileKind>(defaultList);
        defaultCopy.RemoveAt(0);
        AssertIds(OverviewTileLayout.DefaultIds, defaultList, "mutating returned list does not affect DefaultIds");

        AssertEqual(OverviewTileLayout.ResolveConfigured("").Count, 0, "empty string stays empty (user removed all)");
        AssertEqual(OverviewTileLayout.ResolveConfigured("   ").Count, 0, "whitespace string parses to empty");
        AssertEqual(OverviewTileLayout.Parse(null).Count, 0, "Parse(null) returns empty list");

        AssertIds(
            new[] { OverviewTileKind.Battery, OverviewTileKind.Backlight, OverviewTileKind.RefreshRate },
            OverviewTileLayout.ResolveConfigured(" Battery, backLIGHT ,999,-1,unknown_kind, battery ,refresh_rate "),
            "parse trims, ignores case, skips numeric/unknown tokens, and deduplicates first occurrence");
        // IDs are matched case-insensitively: "Battery" is a case variant of id "battery", not a distinct enum-name form.
        AssertIds(
            new[] { OverviewTileKind.Battery },
            OverviewTileLayout.Parse("Battery,Button,True"),
            "only battery matches; non-ID tokens Button and True are filtered");
        AssertEqual(
            OverviewTileLayout.Parse("RefreshRate,KeepAwake,FnLock,TouchpadPressure,SpeakerProfile").Count,
            0,
            "PascalCase enum names that are not mere case variants of IDs are rejected");

        // MaxTiles cap applies when loading tampered/oversized registry values, while still skipping
        // unknown and duplicate tokens before reaching the cap.
        var oversizedRaw = "unknown,battery,battery,backlight,refresh_rate,performance,keep_awake,eye_care,win_key_lock,fn_lock,lid_open_power_on,touchscreen";
        var capped = OverviewTileLayout.ResolveConfigured(oversizedRaw);
        AssertIds(
            new[]
            {
                OverviewTileKind.Battery, OverviewTileKind.Backlight, OverviewTileKind.RefreshRate,
                OverviewTileKind.Performance, OverviewTileKind.KeepAwake, OverviewTileKind.EyeCare,
                OverviewTileKind.WinKeyLock, OverviewTileKind.FnLock
            },
            capped,
            "ResolveConfigured caps loaded tiles at MaxTiles (8) after skipping unknowns and duplicates");
        AssertEqual(OverviewTileLayout.Parse(oversizedRaw).Count, OverviewTileLayout.MaxTiles,
            "Parse enforces MaxTiles cap");

        var serializedDefault = OverviewTileLayout.Serialize(OverviewTileLayout.DefaultIds);
        AssertEqual(serializedDefault, "battery,performance,refresh_rate,eye_care,backlight,windows_theme", "default IDs serialize without spaces");
        AssertIds(OverviewTileLayout.DefaultIds, OverviewTileLayout.ResolveConfigured(serializedDefault), "default Serialize/ResolveConfigured roundtrip");
        AssertIds(OverviewTileLayout.DefaultIds, OverviewTileLayout.Parse(serializedDefault), "default Serialize/Parse roundtrip");
        AssertEqual(OverviewTileLayout.Serialize(Array.Empty<OverviewTileKind>()), "", "empty list serializes to empty string");

        // Multi-step in-memory store loop (no real registry access).
        string? store = null;
        var current = OverviewTileLayout.ResolveConfigured(store);
        AssertIds(OverviewTileLayout.DefaultIds, current, "fresh install starts with defaults");

        var expected = new List<OverviewTileKind>(current);
        void Step(IReadOnlyList<OverviewTileKind> next, string label)
        {
            expected.Clear();
            expected.AddRange(next);
            store = OverviewTileLayout.Serialize(next);
            current = OverviewTileLayout.ResolveConfigured(store);
            AssertIds(expected, current, label);
        }

        Step(OverviewTileLayout.Add(current, OverviewTileKind.ExternalBrightness), "add ExternalBrightness");
        Step(OverviewTileLayout.Add(current, OverviewTileKind.KeepAwake), "add KeepAwake");
        Step(OverviewTileLayout.ReplaceAt(current, 1, OverviewTileKind.FnLock), "replace index 1 with FnLock");
        Func<OverviewTileKind, bool> visibleWithoutExternal = k => k != OverviewTileKind.ExternalBrightness;
        Step(OverviewTileLayout.MoveVisible(current, 7, -1, visibleWithoutExternal), "move last visible earlier across hidden item");
        // Hidden item ExternalBrightness keeps its slot while visible neighbors swap.
        AssertEqual(current[6], OverviewTileKind.ExternalBrightness, "hidden item keeps raw index after MoveVisible roundtrip");
        Step(OverviewTileLayout.MoveVisible(current, 6, 1, visibleWithoutExternal), "moving hidden item itself is a no-op");

        while (current.Count > 0)
            Step(OverviewTileLayout.RemoveAt(current, current.Count - 1), "remove items one by one down to empty");
        AssertEqual(store, "", "removing every tile stores empty string");
        AssertEqual(OverviewTileLayout.ResolveConfigured(store).Count, 0, "reloading empty string does not resurrect defaults");

        Step(OverviewTileLayout.ResetToDefault(), "explicit reset restores defaults and persists non-null IDs");
        AssertEqual(store, serializedDefault, "reset persists serialized default IDs");
    }

    private static void VerifyOverviewTileCatalog()
    {
        var values = Enum.GetValues<OverviewTileKind>();
        AssertEqual(values.Length, 36, "OverviewTileKind has 36 members (30 active + 6 retired for legacy configs)");
        AssertEqual(values.Select(v => (int)v).OrderBy(n => n).SequenceEqual(Enumerable.Range(0, 36)), true, "enum values are contiguous 0..35");
        AssertEqual(OverviewTileLayout.Ids.Count, 36, "Ids dictionary has 36 entries");

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var kind in values)
        {
            var id = OverviewTileLayout.ToId(kind);
            AssertEqual(!string.IsNullOrEmpty(id), true, "ToId returns non-empty string");
            AssertEqual(System.Text.RegularExpressions.Regex.IsMatch(id, "^[a-z0-9_]+$"), true, "ToId is lowercase id format");
            AssertEqual(OverviewTileLayout.Ids[id], kind, "Ids[ToId(kind)] roundtrips");
            AssertEqual(ids.Add(id), true, "ToId values are unique");
            var page = OverviewTileLayout.GetJumpPage(kind);
            if (kind is OverviewTileKind.MicMute or OverviewTileKind.CameraMute)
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
            _ = OverviewTileLayout.ToId((OverviewTileKind)999);
        }
        catch (ArgumentOutOfRangeException)
        {
            threwOutOfRange = true;
        }
        AssertEqual(threwOutOfRange, true, "ToId(999) throws ArgumentOutOfRangeException");

        var retiredKinds = new[]
        {
            OverviewTileKind.FunctionHotkeys, OverviewTileKind.LowChargerAlert, OverviewTileKind.LowBatteryAlert,
            OverviewTileKind.Notifications, OverviewTileKind.AutoStart, OverviewTileKind.WindowTopMost
        };
        var activeExpected = values.Except(retiredKinds).ToHashSet();

        var groups = OverviewTileLayout.CandidatesGrouped(Array.Empty<OverviewTileKind>(), _ => true);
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

        var legacyParsed = OverviewTileLayout.Parse("window_topmost,auto_start,notifications,low_battery_alert,low_charger_alert,function_hotkeys");
        AssertEqual(legacyParsed.Count, 6, "retired tile IDs still parse for existing registry configs");

        var excludedConfigured = new[] { OverviewTileKind.Battery, OverviewTileKind.Touchscreen, OverviewTileKind.MicScene };
        var filtered = OverviewTileLayout.CandidatesGrouped(
            excludedConfigured,
            k => k != OverviewTileKind.ColorMode && k != OverviewTileKind.TouchpadHaptics);
        var filteredFlat = filtered.SelectMany(g => g.Kinds).ToList();
        AssertEqual(filteredFlat.Count, 25, "five filtered candidates are removed from groups");
        foreach (var banned in excludedConfigured.Concat(new[] { OverviewTileKind.ColorMode, OverviewTileKind.TouchpadHaptics }))
            AssertEqual(filteredFlat.Contains(banned), false, "filtered candidate is absent");

        var audioSystemExcluded = new[]
        {
            OverviewTileKind.WindowsTheme, OverviewTileKind.MicMute, OverviewTileKind.CameraMute,
            OverviewTileKind.SpeakerProfile, OverviewTileKind.MicScene, OverviewTileKind.CallNoiseReduction
        };
        var withoutAudioSystem = OverviewTileLayout.CandidatesGrouped(audioSystemExcluded, _ => true);
        AssertEqual(withoutAudioSystem.Any(g => g.Group == OverviewTileGroup.AudioAndSystem), false, "empty group is omitted");
        AssertEqual(withoutAudioSystem.Select(g => (int)g.Group).SequenceEqual(new[] { 0, 1, 2, 3 }), true, "remaining group order preserved");
        AssertEqual(withoutAudioSystem.Select(g => g.Kinds.Count).SequenceEqual(new[] { 6, 7, 4, 7 }), true, "remaining group sizes preserved");

        AssertEqual(OverviewTileLayout.NextWindowsPowerMode(WindowsPowerMode.BestPowerEfficiency, true), WindowsPowerMode.Balanced, "power mode efficiency -> balanced");
        AssertEqual(OverviewTileLayout.NextWindowsPowerMode(WindowsPowerMode.Balanced, true), WindowsPowerMode.BestPerformance, "power mode balanced -> best performance when allowed");
        AssertEqual(OverviewTileLayout.NextWindowsPowerMode(WindowsPowerMode.BestPerformance, true), WindowsPowerMode.BestPowerEfficiency, "power mode best performance -> efficiency");
        AssertEqual(OverviewTileLayout.NextWindowsPowerMode(WindowsPowerMode.Balanced, false), WindowsPowerMode.BestPowerEfficiency, "power mode balanced -> efficiency when best performance disallowed");
        AssertEqual(OverviewTileLayout.NextWindowsPowerMode(null, true), WindowsPowerMode.Balanced, "power mode null -> balanced");

        AssertEqual(OverviewTileLayout.CanToggleOneTimeFullCharge(BatteryProtectionMode.Home, null), true, "one-time full charge enabled in Home mode");
        AssertEqual(OverviewTileLayout.CanToggleOneTimeFullCharge(BatteryProtectionMode.Office, null), true, "one-time full charge enabled in Office mode");
        AssertEqual(OverviewTileLayout.CanToggleOneTimeFullCharge(BatteryProtectionMode.Travel, null), true, "one-time full charge enabled in Travel mode");
        AssertEqual(OverviewTileLayout.CanToggleOneTimeFullCharge(BatteryProtectionMode.Disabled, null), false, "one-time full charge disabled when limit is off");
        AssertEqual(OverviewTileLayout.CanToggleOneTimeFullCharge(null, null), false, "one-time full charge disabled when limit is unknown");
        AssertEqual(OverviewTileLayout.CanToggleOneTimeFullCharge(BatteryProtectionMode.Disabled, BatteryProtectionMode.Office), true, "canceling active one-time full charge is allowed even while limit reads Disabled");
    }

    private static void VerifyOverviewTileMoves()
    {
        var configured = new[]
        {
            OverviewTileKind.Battery, OverviewTileKind.ExternalBrightness, OverviewTileKind.Backlight,
            OverviewTileKind.FnLock, OverviewTileKind.EyeCare
        };
        Func<OverviewTileKind, bool> isVisible = k => k != OverviewTileKind.ExternalBrightness && k != OverviewTileKind.FnLock;

        var moved = OverviewTileLayout.MoveVisible(configured, 2, -1, isVisible);
        AssertIds(
            new[] { OverviewTileKind.Backlight, OverviewTileKind.ExternalBrightness, OverviewTileKind.Battery, OverviewTileKind.FnLock, OverviewTileKind.EyeCare },
            moved,
            "MoveVisible swaps visible slots only");
        AssertEqual(moved[1], OverviewTileKind.ExternalBrightness, "hidden index 1 unchanged");
        AssertEqual(moved[3], OverviewTileKind.FnLock, "hidden index 3 unchanged");
        AssertIds(moved, OverviewTileLayout.Parse(OverviewTileLayout.Serialize(moved)), "moved list serializes and parses back");

        AssertIds(configured, OverviewTileLayout.MoveVisible(configured, 0, -1, isVisible), "first visible cannot move earlier");
        AssertIds(configured, OverviewTileLayout.MoveVisible(configured, 4, 1, isVisible), "last visible cannot move later");
        AssertIds(configured, OverviewTileLayout.MoveVisible(configured, 1, -1, isVisible), "hidden item cannot move earlier");
        AssertIds(configured, OverviewTileLayout.MoveVisible(configured, 1, 1, isVisible), "hidden item cannot move later");
        AssertIds(configured, OverviewTileLayout.MoveVisible(configured, -1, 1, isVisible), "negative rawIndex is a no-op");
        AssertIds(configured, OverviewTileLayout.MoveVisible(configured, 99, 1, isVisible), "out-of-range rawIndex is a no-op");
        AssertIds(configured, OverviewTileLayout.MoveVisible(configured, 2, 0, isVisible), "delta zero is a no-op");

        var entries = OverviewTileLayout.VisibleEntries(configured, isVisible);
        AssertEqual(entries.Count, 3, "VisibleEntries returns only visible entries");
        AssertEqual(entries[0].Kind, OverviewTileKind.Battery, "entry 0 kind");
        AssertEqual(entries[0].RawIndex, 0, "entry 0 RawIndex");
        AssertEqual(entries[1].Kind, OverviewTileKind.Backlight, "entry 1 kind");
        AssertEqual(entries[1].RawIndex, 2, "entry 1 RawIndex");
        AssertEqual(entries[2].Kind, OverviewTileKind.EyeCare, "entry 2 kind");
        AssertEqual(entries[2].RawIndex, 4, "entry 2 RawIndex");

        AssertIds(
            new[] { OverviewTileKind.Battery, OverviewTileKind.ExternalBrightness, OverviewTileKind.Backlight, OverviewTileKind.EyeCare },
            OverviewTileLayout.RemoveAt(configured, 3),
            "RemoveAt removes raw index and shifts later items");

        AssertIds(configured, OverviewTileLayout.ReplaceAt(configured, -1, OverviewTileKind.KeepAwake), "ReplaceAt negative index no-op");
        AssertIds(configured, OverviewTileLayout.ReplaceAt(configured, 99, OverviewTileKind.KeepAwake), "ReplaceAt out-of-range no-op");
        AssertIds(configured, OverviewTileLayout.ReplaceAt(configured, 0, OverviewTileKind.Backlight), "ReplaceAt existing target no-op");
        AssertIds(configured, OverviewTileLayout.ReplaceAt(configured, 0, OverviewTileKind.EyeCare), "ReplaceAt existing EyeCare no-op");
        AssertIds(
            new[] { OverviewTileKind.KeepAwake, OverviewTileKind.ExternalBrightness, OverviewTileKind.Backlight, OverviewTileKind.FnLock, OverviewTileKind.EyeCare },
            OverviewTileLayout.ReplaceAt(configured, 0, OverviewTileKind.KeepAwake),
            "ReplaceAt new target replaces in place without changing length");

        var eight = new List<OverviewTileKind>
        {
            OverviewTileKind.Battery, OverviewTileKind.Backlight, OverviewTileKind.RefreshRate, OverviewTileKind.Performance,
            OverviewTileKind.KeepAwake, OverviewTileKind.EyeCare, OverviewTileKind.WinKeyLock, OverviewTileKind.FnLock
        };
        AssertIds(eight, OverviewTileLayout.Add(eight, OverviewTileKind.LidOpenPowerOn), "Add 9th item rejected at MaxTiles");
        AssertIds(eight.Take(5).ToList(), OverviewTileLayout.Add(eight.Take(5).ToList(), OverviewTileKind.Battery), "Add duplicate rejected below MaxTiles");
        var replacedFull = OverviewTileLayout.ReplaceAt(eight, 0, OverviewTileKind.LidOpenPowerOn);
        AssertEqual(replacedFull.Count, 8, "ReplaceAt on full list keeps count 8");
        AssertEqual(replacedFull[0], OverviewTileKind.LidOpenPowerOn, "ReplaceAt on full list replaces in place");
        AssertIds(
            new[] { OverviewTileKind.Backlight, OverviewTileKind.Battery, OverviewTileKind.RefreshRate, OverviewTileKind.Performance,
                    OverviewTileKind.KeepAwake, OverviewTileKind.EyeCare, OverviewTileKind.WinKeyLock, OverviewTileKind.FnLock },
            OverviewTileLayout.MoveVisible(eight, 1, -1, _ => true),
            "MoveVisible works on full 8-item list");
        AssertEqual(OverviewTileLayout.RemoveAt(eight, 0).Count, 7, "RemoveAt works on full 8-item list");
        AssertIds(OverviewTileLayout.DefaultIds, OverviewTileLayout.ResetToDefault(), "ResetToDefault returns fresh default list");
        AssertEqual(!ReferenceEquals(OverviewTileLayout.ResetToDefault(), OverviewTileLayout.ResetToDefault()), true, "ResetToDefault returns new list each call");

        // Drag-and-drop reorder helper (MoveVisibleTo) shifts visible items across hidden slots without moving hidden entries.
        var shiftedForward = OverviewTileLayout.MoveVisibleTo(configured, 0, 4, isVisible);
        AssertIds(
            new[] { OverviewTileKind.Backlight, OverviewTileKind.ExternalBrightness, OverviewTileKind.EyeCare, OverviewTileKind.FnLock, OverviewTileKind.Battery },
            shiftedForward,
            "MoveVisibleTo shifts first visible to last visible while keeping hidden indices");
        AssertEqual(shiftedForward[1], OverviewTileKind.ExternalBrightness, "MoveVisibleTo preserves hidden slot 1");
        AssertEqual(shiftedForward[3], OverviewTileKind.FnLock, "MoveVisibleTo preserves hidden slot 3");
        var shiftedBackward = OverviewTileLayout.MoveVisibleTo(shiftedForward, 4, 0, isVisible);
        AssertIds(configured, shiftedBackward, "MoveVisibleTo roundtrips last visible back to first visible");
        AssertIds(configured, OverviewTileLayout.MoveVisibleTo(configured, 1, 2, isVisible), "MoveVisibleTo from hidden slot is a no-op");
        AssertIds(configured, OverviewTileLayout.MoveVisibleTo(configured, 0, 3, isVisible), "MoveVisibleTo to hidden slot is a no-op");
        AssertIds(configured, OverviewTileLayout.MoveVisibleTo(configured, 0, 0, isVisible), "MoveVisibleTo same slot is a no-op");
        AssertIds(configured, OverviewTileLayout.MoveVisibleTo(configured, -1, 2, isVisible), "MoveVisibleTo negative index is a no-op");
        AssertIds(configured, OverviewTileLayout.MoveVisibleTo(configured, 0, 99, isVisible), "MoveVisibleTo out-of-range index is a no-op");

        // Support gating parity rules.
        AssertEqual(OverviewTileLayout.IsGestureTileSupported(false, true), false, "gesture tile hidden when touchpad hardware absent even if capability is unknown");
        AssertEqual(OverviewTileLayout.IsGestureTileSupported(true, false), false, "gesture tile hidden when firmware capability reports unsupported");
        AssertEqual(OverviewTileLayout.IsGestureTileSupported(true, true), true, "gesture tile shown only when both touchpad and capability are true");
        AssertEqual(OverviewTileLayout.IsEyeCareColorModeSupported(false), false, "screen modes tile hidden without PixelTransformation");
        AssertEqual(OverviewTileLayout.IsEyeCareColorModeSupported(true), true, "screen modes tile shown with PixelTransformation");
        AssertEqual(OverviewTileLayout.IsColorModeSupported(true, true), true, "colour mode tile follows DisplayPage gating without requiring HonorNative.icc");
        AssertEqual(OverviewTileLayout.IsColorModeSupported(true, false), false, "colour mode tile hidden without any available colour space");
        AssertEqual(OverviewTileLayout.IsColorModeSupported(false, true), false, "colour mode tile hidden when ColorModeController unsupported");
        AssertEqual(OverviewTileLayout.IsAutoRefreshRateSupported(0), false, "auto refresh rate unsupported with 0 rates");
        AssertEqual(OverviewTileLayout.IsAutoRefreshRateSupported(1), false, "auto refresh rate unsupported with single rate");
        AssertEqual(OverviewTileLayout.IsAutoRefreshRateSupported(2), true, "auto refresh rate supported with 2+ rates");
    }

    private static void VerifyOverviewTileCycles()
    {
        var battery = OverviewTileLayout.NextBatteryMode(BatteryProtectionMode.Office);
        AssertEqual(battery, BatteryProtectionMode.Home, "Battery Office -> Home");
        battery = OverviewTileLayout.NextBatteryMode(battery);
        AssertEqual(battery, BatteryProtectionMode.Travel, "Battery Home -> Travel");
        battery = OverviewTileLayout.NextBatteryMode(battery);
        AssertEqual(battery, BatteryProtectionMode.Office, "Battery Travel -> Office");
        AssertEqual(OverviewTileLayout.NextBatteryMode(null), BatteryProtectionMode.Office, "Battery null -> Office");
        AssertEqual(OverviewTileLayout.NextBatteryMode(BatteryProtectionMode.Disabled), BatteryProtectionMode.Office, "Battery Disabled -> Office");
        AssertEqual(OverviewTileLayout.NextBatteryMode((BatteryProtectionMode)999), BatteryProtectionMode.Office, "Battery unknown -> Office");
        var loopBattery = BatteryProtectionMode.Office;
        for (int i = 0; i < 20; i++)
        {
            loopBattery = OverviewTileLayout.NextBatteryMode(loopBattery);
            AssertEqual(loopBattery != BatteryProtectionMode.Disabled, true, "Battery cycle never enters Disabled");
        }

        AssertEqual(OverviewTileLayout.NextBacklightLevel(KeyboardBacklightLevel.Off), KeyboardBacklightLevel.Low, "Backlight Off -> Low");
        AssertEqual(OverviewTileLayout.NextBacklightLevel(KeyboardBacklightLevel.Low), KeyboardBacklightLevel.High, "Backlight Low -> High");
        AssertEqual(OverviewTileLayout.NextBacklightLevel(KeyboardBacklightLevel.High), KeyboardBacklightLevel.Off, "Backlight High -> Off");
        AssertEqual(OverviewTileLayout.NextBacklightLevel(null), KeyboardBacklightLevel.Off, "Backlight null -> Off");

        // Tile clicks must reject an unread state before cycling into the compatibility fallback.
        Assert(!OverviewTileLayout.CanCycleBatteryMode(null), "Battery null cannot cycle");
        Assert(OverviewTileLayout.CanCycleBatteryMode(BatteryProtectionMode.Home), "Battery known can cycle");
        Assert(!OverviewTileLayout.CanCycleBacklight(null), "Backlight null cannot cycle");
        Assert(OverviewTileLayout.CanCycleBacklight(KeyboardBacklightLevel.Low), "Backlight known can cycle");
        Assert(!OverviewTileLayout.CanCycleFnLock(null), "FnLock null cannot cycle");
        Assert(OverviewTileLayout.CanCycleFnLock(FnLockMode.FunctionKeys), "FnLock known can cycle");

        AssertEqual(OverviewTileLayout.NextWinKeyLockMode(WinKeyLockMode.Normal), WinKeyLockMode.BlockStandalone, "WinKey Normal -> BlockStandalone");
        AssertEqual(OverviewTileLayout.NextWinKeyLockMode(WinKeyLockMode.BlockStandalone), WinKeyLockMode.Normal, "WinKey BlockStandalone -> Normal");
        AssertEqual(OverviewTileLayout.NextWinKeyLockMode(WinKeyLockMode.BlockAll), WinKeyLockMode.Normal, "WinKey BlockAll -> Normal");
        AssertEqual(OverviewTileLayout.NextWinKeyLockMode((WinKeyLockMode)99), WinKeyLockMode.Normal, "WinKey unknown -> Normal");
        foreach (var mode in new[] { WinKeyLockMode.Normal, WinKeyLockMode.BlockStandalone, WinKeyLockMode.BlockAll })
            AssertEqual(OverviewTileLayout.NextWinKeyLockMode(mode) != WinKeyLockMode.BlockAll, true, "NextWinKeyLockMode never returns BlockAll");

        AssertEqual(OverviewTileLayout.NextFnLockMode(FnLockMode.Multimedia), FnLockMode.FunctionKeys, "FnLock Multimedia -> FunctionKeys");
        AssertEqual(OverviewTileLayout.NextFnLockMode(FnLockMode.FunctionKeys), FnLockMode.Multimedia, "FnLock FunctionKeys -> Multimedia");
        AssertEqual(OverviewTileLayout.NextFnLockMode(null), FnLockMode.Multimedia, "FnLock null -> Multimedia");

        AssertEqual(OverviewTileLayout.NextEyeCareColorMode(EyeCareColorMode.Off), EyeCareColorMode.Ebook, "EyeCareColorMode Off -> Ebook");
        AssertEqual(OverviewTileLayout.NextEyeCareColorMode(EyeCareColorMode.Ebook), EyeCareColorMode.Comfort, "EyeCareColorMode Ebook -> Comfort");
        AssertEqual(OverviewTileLayout.NextEyeCareColorMode(EyeCareColorMode.Comfort), EyeCareColorMode.Off, "EyeCareColorMode Comfort -> Off");
        AssertEqual(OverviewTileLayout.NextEyeCareColorMode((EyeCareColorMode)99), EyeCareColorMode.Off, "EyeCareColorMode unknown -> Off");

        var spaces = new[] { EyeCareColorSpace.Native, EyeCareColorSpace.Srgb, EyeCareColorSpace.P3 };
        AssertEqual(OverviewTileLayout.NextColorSpace(EyeCareColorSpace.Native, spaces), EyeCareColorSpace.Srgb, "ColorSpace Native -> Srgb");
        AssertEqual(OverviewTileLayout.NextColorSpace(EyeCareColorSpace.Srgb, spaces), EyeCareColorSpace.P3, "ColorSpace Srgb -> P3");
        AssertEqual(OverviewTileLayout.NextColorSpace(EyeCareColorSpace.P3, spaces), EyeCareColorSpace.Native, "ColorSpace P3 -> Native");
        AssertEqual(OverviewTileLayout.NextColorSpace((EyeCareColorSpace)999, spaces), EyeCareColorSpace.Native, "ColorSpace unknown -> first available");
        AssertEqual(
            OverviewTileLayout.NextColorSpace(EyeCareColorSpace.Srgb, Array.Empty<EyeCareColorSpace>()),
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
            csLoop = OverviewTileLayout.NextColorSpace(csLoop, allSpaces);
            AssertEqual(allSpaces.Contains(csLoop), true, "ColorSpace cycle stays within available list");
        }
        AssertEqual(csLoop, EyeCareColorSpace.Native, "ColorSpace 14-step cycle returns to start");

        AssertEqual(OverviewTileLayout.NextTouchpadPressure(TouchpadPressureSensitivity.Low), TouchpadPressureSensitivity.High, "Pressure Low -> High");
        AssertEqual(OverviewTileLayout.NextTouchpadPressure(TouchpadPressureSensitivity.High), TouchpadPressureSensitivity.Low, "Pressure High -> Low");
        AssertEqual(OverviewTileLayout.NextTouchpadPressure(null), TouchpadPressureSensitivity.Low, "Pressure null -> Low");
        AssertEqual(OverviewTileLayout.NextTouchpadPressure((TouchpadPressureSensitivity)99), TouchpadPressureSensitivity.Low, "Pressure unknown -> Low");

        AssertEqual(OverviewTileLayout.NextTouchpadHaptics(TouchpadHapticsLevel.Low), TouchpadHapticsLevel.Medium, "Haptics Low -> Medium");
        AssertEqual(OverviewTileLayout.NextTouchpadHaptics(TouchpadHapticsLevel.Medium), TouchpadHapticsLevel.High, "Haptics Medium -> High");
        AssertEqual(OverviewTileLayout.NextTouchpadHaptics(TouchpadHapticsLevel.High), TouchpadHapticsLevel.Low, "Haptics High -> Low");
        AssertEqual(OverviewTileLayout.NextTouchpadHaptics(null), TouchpadHapticsLevel.Low, "Haptics null -> Low");
        AssertEqual(OverviewTileLayout.NextTouchpadHaptics((TouchpadHapticsLevel)99), TouchpadHapticsLevel.Low, "Haptics unknown -> Low");

        AssertEqual(OverviewTileLayout.NextMicrophoneScene(MicrophoneScene.Single), MicrophoneScene.Group, "Mic Single -> Group");
        AssertEqual(OverviewTileLayout.NextMicrophoneScene(MicrophoneScene.Group), MicrophoneScene.Ambient, "Mic Group -> Ambient");
        AssertEqual(OverviewTileLayout.NextMicrophoneScene(MicrophoneScene.Ambient), MicrophoneScene.Single, "Mic Ambient -> Single");
        AssertEqual((int)OverviewTileLayout.NextMicrophoneScene(MicrophoneScene.Group), 19, "Mic underlying value 3 -> 19");
        AssertEqual((int)OverviewTileLayout.NextMicrophoneScene(MicrophoneScene.Single), 3, "Mic underlying value 2 -> 3");
        AssertEqual((int)OverviewTileLayout.NextMicrophoneScene(MicrophoneScene.Ambient), 2, "Mic underlying value 19 -> 2");
        AssertEqual(OverviewTileLayout.NextMicrophoneScene(null), MicrophoneScene.Single, "Mic null -> Single");
        AssertEqual(OverviewTileLayout.NextMicrophoneScene((MicrophoneScene)7), MicrophoneScene.Single, "Mic unknown -> Single");

        var pair = new[] { AudioProfile.Movie, AudioProfile.Game };
        AssertEqual(OverviewTileLayout.NextSpeakerProfile(AudioProfile.Movie, pair), AudioProfile.Game, "Speaker Movie -> Game");
        AssertEqual(OverviewTileLayout.NextSpeakerProfile(AudioProfile.Game, pair), AudioProfile.Movie, "Speaker Game -> Movie");
        AssertEqual(OverviewTileLayout.NextSpeakerProfile(null, pair), AudioProfile.Movie, "Speaker null -> first profile");
        AssertEqual(OverviewTileLayout.NextSpeakerProfile(AudioProfile.Game, new[] { AudioProfile.Movie }), AudioProfile.Movie, "Speaker current not in list -> first");
        AssertEqual(OverviewTileLayout.NextSpeakerProfile(AudioProfile.Movie, Array.Empty<AudioProfile>()).HasValue, false, "Speaker empty list -> null");
        AssertEqual(OverviewTileLayout.NextSpeakerProfile(AudioProfile.Movie, null).HasValue, false, "Speaker null list -> null");
    }
}
