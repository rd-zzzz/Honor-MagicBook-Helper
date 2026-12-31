using Microsoft.Win32;

namespace HonorMagicBookHelper;

internal enum SpeakerBackendKind
{
    None,
    Nahimic,
    HonorHisten,
    Awinic,
    DtsXUltra
}

internal enum HistenModeKind
{
    Unknown,
    Preset,
    Stereo,
    Spatial
}

internal readonly record struct SpeakerSelfTestProbe(
    SpeakerBackendKind Backend,
    AudioProfile? Profile,
    string Detail,
    bool RegistryValueValid = false);

/// <summary>
/// Selects and drives the machine's speaker sound-effect backend in strict priority order:
/// <list type="number">
///   <item>Nahimic APO4 (<c>SOFTWARE\Nahimic\...\Default\ProfileId</c>).</item>
///   <item>HONOR Histen (<c>SOFTWARE\HonorAPO\HonorAlgoMode</c>), syncing Awinic APO when present.</item>
///   <item>Awinic APO standalone (<c>SOFTWARE\AwinicAPO\mode\mode</c>).</item>
///   <item>DTS:X Ultra (<c>DtsApo4Service</c> local RPC, user mode first; never restarted).</item>
/// </list>
/// Registry-backed backends write under <c>HKLM</c> and must run inside the privileged task via
/// <c>--set-audio-profile</c> / <c>--apply-audio-profile</c>. DTS:X Ultra uses
/// <see cref="DtsAudioRpc"/> in user mode and only escalates on access denied.
/// </summary>
internal static class SpeakerEffectController
{
    private const string HistenKeyPath = @"SOFTWARE\HonorAPO";
    private const string HistenHeadphoneKeyPath = @"SOFTWARE\HonorHpAPO";
    private const string HistenValueName = "HonorAlgoMode";
    private const string AwinicKeyPath = @"SOFTWARE\AwinicAPO\mode";
    private const string AwinicValueName = "mode";

    internal const int HistenMaxMode = 18;
    internal const int HistenHeadphoneMaxMode = 14;
    internal const int HistenStereoMode = 8;
    internal const int HistenSpatialMode = 11;
    internal const int HistenHeadphoneSpatialMode = 5;
    internal const int AwinicMaxMode = 15;

    internal static readonly AudioProfile[] Profiles = NahimicAudio.Profiles;

    internal static SpeakerBackendKind ResolveBackendKind(
        bool hasNahimic, bool hasHisten, bool hasAwinic, bool hasDts = false)
        => ResolveBackendKind(hasNahimic, hasHisten, hasAwinic, () => hasDts);

    internal static SpeakerBackendKind ResolveBackendKind(
        bool hasNahimic, bool hasHisten, bool hasAwinic, Func<bool> probeDts)
    {
        if (hasNahimic)
            return SpeakerBackendKind.Nahimic;
        if (hasHisten)
            return SpeakerBackendKind.HonorHisten;
        if (hasAwinic)
            return SpeakerBackendKind.Awinic;
        return probeDts() ? SpeakerBackendKind.DtsXUltra : SpeakerBackendKind.None;
    }

    internal static bool IsValidHistenMode(int value) => value is >= 0 and <= HistenMaxMode;

    internal static bool IsValidHistenHeadphoneMode(int value) => value is >= 0 and <= HistenHeadphoneMaxMode;

    /// <summary>
    /// Classifies an <c>HonorAPO\HonorAlgoMode</c> speaker value per SpatialForManagerApi.dll:
    /// 1..5 are the shared presets, 8 is dual-mode stereo, 11 is spatial audio.
    /// </summary>
    internal static HistenModeKind ClassifyHistenSpeakerMode(int value) => value switch
    {
        >= 1 and <= 5 => HistenModeKind.Preset,
        HistenStereoMode => HistenModeKind.Stereo,
        HistenSpatialMode => HistenModeKind.Spatial,
        _ => HistenModeKind.Unknown
    };

    /// <summary>
    /// Remaps raw <c>HonorHpAPO\HonorAlgoMode</c> values matching <c>SwsGetHpMode</c>:
    /// values 10..13 map to 1..4, out-of-range values return -1, and other values pass through.
    /// </summary>
    internal static int RemapHistenHeadphoneMode(int raw) => raw switch
    {
        < 0 or > HistenHeadphoneMaxMode => -1,
        10 => 1,
        11 => 2,
        12 => 3,
        13 => 4,
        _ => raw
    };

    internal static bool IsHistenHeadphoneSpatial(int remappedMode) => remappedMode == HistenHeadphoneSpatialMode;

    internal static bool IsValidAwinicMode(int value) => value is >= 0 and <= AwinicMaxMode;

    /// <summary>Maps the shared five presets to PC Manager's <c>HonorAlgoMode</c> / Awinic IDs.</summary>
    internal static int HistenValueFor(AudioProfile profile) => profile switch
    {
        AudioProfile.Music => 1,
        AudioProfile.Game => 2,
        AudioProfile.Movie => 3,
        AudioProfile.Call => 4,
        AudioProfile.Smart => 5, // StandardStyle
        _ => throw new ArgumentOutOfRangeException(nameof(profile), profile, "Undefined audio profile.")
    };

    /// <summary>Decodes <c>HonorAlgoMode</c> / Awinic IDs back into a preset, or null for unknown/extended values.</summary>
    internal static AudioProfile? ProfileFromHistenValue(int value) => value switch
    {
        1 => AudioProfile.Music,
        2 => AudioProfile.Game,
        3 => AudioProfile.Movie,
        4 => AudioProfile.Call,
        5 => AudioProfile.Smart,
        _ => null
    };

    internal static bool HasRegistryBackend
        => NahimicAudio.IsAvailable || HasHistenKey() || HasAwinicKey();

    internal static SpeakerBackendKind ActiveBackend
        => ResolveBackendKind(
            NahimicAudio.IsAvailable,
            HasHistenKey(),
            HasAwinicKey(),
            // Only ask DTS when no registry backend exists: on registry machines the lazy
            // DtsAudioRpc.IsAvailableCached call would still schedule a background probe.
            () => DtsAudioRpc.IsAvailableCached);

    internal static bool IsAvailable => ActiveBackend != SpeakerBackendKind.None;

    internal static string BackendDisplayName(SpeakerBackendKind backend) => backend switch
    {
        SpeakerBackendKind.Nahimic => "Nahimic APO4",
        SpeakerBackendKind.HonorHisten => HasAwinicKey() ? "HONOR Histen + Awinic" : "HONOR Histen",
        SpeakerBackendKind.Awinic => "Awinic APO",
        SpeakerBackendKind.DtsXUltra => "DTS:X Ultra",
        _ => "none"
    };

    internal static string Name(AudioProfile profile)
    {
        if (profile == AudioProfile.Smart && ActiveBackend is SpeakerBackendKind.HonorHisten or SpeakerBackendKind.Awinic)
            return L.T("Стандартный", "Standard", "标准");
        if (profile == AudioProfile.Smart && ActiveBackend == SpeakerBackendKind.DtsXUltra)
            return L.T("Авто", "Auto", "自动");

        return NahimicAudio.Name(profile);
    }

    internal static string ProbeDiagnosticsSummary()
        => ProbeForSelfTest().Detail;

    /// <summary>
    /// Probes the active backend synchronously once and returns the classification together
    /// with the same observation as detail text, so the self-test cannot say unsupported while
    /// its own diagnostics report a ready backend.
    /// </summary>
    internal static SpeakerSelfTestProbe ProbeForSelfTest()
    {
        var nahimic = NahimicAudio.IsAvailable;
        var histen = HasHistenKey();
        var histenHp = HasHistenHeadphoneKey();
        var awinic = HasAwinicKey();
        var registryBackend = ResolveBackendKind(nahimic, histen, awinic, () => false);
        if (registryBackend != SpeakerBackendKind.None)
        {
            var profile = ReadProfileForBackend(registryBackend);
            var valid = profile.HasValue || registryBackend switch
            {
                SpeakerBackendKind.HonorHisten => ReadRawDword(HistenKeyPath, HistenValueName) is { } mode && IsValidHistenMode(mode),
                SpeakerBackendKind.Awinic => ReadRawDword(AwinicKeyPath, AwinicValueName) is { } raw && IsValidAwinicMode(raw),
                _ => false
            };
            return new SpeakerSelfTestProbe(
                registryBackend,
                profile,
                $"nahimic={(nahimic ? "ok" : "no")}; histen={(histen ? "ok" : "no")}; histenHp={(histenHp ? "ok" : "no")}; awinic={(awinic ? "ok" : "no")}; dts=skipped (registry backend)", valid);
        }

        var dts = DtsAudioRpc.ProbeDiagnostics(publish: false);
        if (dts.Available)
            return new SpeakerSelfTestProbe(SpeakerBackendKind.DtsXUltra, dts.Profile, $"dts={dts.Summary}");

        return new SpeakerSelfTestProbe(
            SpeakerBackendKind.None,
            null,
            $"nahimic=no; histen=no; histenHp={(histenHp ? "ok" : "no")}; awinic=no; dts={dts.Summary}");
    }

    /// <summary>
    /// Formats a readable fallback label for self-test diagnostics when the active Histen
    /// value is a non-preset dual-mode state (8 = Stereo, 11 = Spatial), plus 3.5 mm headphone
    /// <c>HonorHpAPO</c> status when present.
    /// </summary>
    internal static string FormatSelfTestDetail(AudioProfile? profile)
    {
        var parts = new List<string>(2);
        if (profile is { } p)
        {
            parts.Add($"current={p}");
        }
        else if (ActiveBackend == SpeakerBackendKind.HonorHisten
            && ReadRawDword(HistenKeyPath, HistenValueName) is { } raw
            && IsValidHistenMode(raw))
        {
            var label = ClassifyHistenSpeakerMode(raw) switch
            {
                HistenModeKind.Stereo => $"Stereo ({raw})",
                HistenModeKind.Spatial => $"Spatial ({raw})",
                _ => $"raw={raw}"
            };
            parts.Add($"current={label}");
        }
        else
        {
            parts.Add("current=default");
        }

        if (ReadRawDword(HistenHeadphoneKeyPath, HistenValueName) is { } hpRaw)
        {
            var remapped = RemapHistenHeadphoneMode(hpRaw);
            var hpText = remapped < 0
                ? $"invalid({hpRaw})"
                : IsHistenHeadphoneSpatial(remapped) ? $"Spatial({remapped})" : remapped.ToString();
            parts.Add($"histenHp={hpText}");
        }

        return string.Join(", ", parts);
    }

    internal static AudioProfile? Current => ActiveBackend switch
    {
        SpeakerBackendKind.Nahimic => NahimicAudio.Current,
        SpeakerBackendKind.HonorHisten => ReadProfileForBackend(SpeakerBackendKind.HonorHisten),
        SpeakerBackendKind.Awinic => ReadProfileForBackend(SpeakerBackendKind.Awinic),
        SpeakerBackendKind.DtsXUltra => DtsAudioRpc.Read(),
        _ => null
    };

    private static AudioProfile? ReadProfileForBackend(SpeakerBackendKind backend) => backend switch
    {
        SpeakerBackendKind.Nahimic => NahimicAudio.Current,
        SpeakerBackendKind.HonorHisten => ReadDwordProfile(HistenKeyPath, HistenValueName, IsValidHistenMode),
        SpeakerBackendKind.Awinic => ReadDwordProfile(AwinicKeyPath, AwinicValueName, IsValidAwinicMode),
        _ => null
    };

    /// <summary>
    /// Attempts to write the preset in user mode. Only DTS:X Ultra RPC runs without elevation;
    /// HKLM registry backends always return <see cref="SpeakerWriteStatus.NeedsElevation"/>.
    /// </summary>
    internal static SpeakerWriteStatus WriteDirect(AudioProfile profile)
        => ActiveBackend == SpeakerBackendKind.DtsXUltra
            ? DtsAudioRpc.Write(profile)
            : SpeakerWriteStatus.NeedsElevation;

    /// <summary>Runs inside the privileged instance and verifies readback on every written key.</summary>
    internal static void Write(AudioProfile profile)
    {
        var backend = ResolveBackendKind(NahimicAudio.IsAvailable, HasHistenKey(), HasAwinicKey());
        if (backend == SpeakerBackendKind.None && DtsAudioRpc.ProbeDiagnostics().Available)
            backend = SpeakerBackendKind.DtsXUltra;
        switch (backend)
        {
            case SpeakerBackendKind.Nahimic:
                NahimicAudio.Write(profile);
                return;
            case SpeakerBackendKind.HonorHisten:
            {
                var value = HistenValueFor(profile);
                var previousHisten = ReadRawDword(HistenKeyPath, HistenValueName);
                var syncAwinic = HasAwinicKey() && IsValidAwinicMode(value);
                WriteHistenWithAwinic(
                    previousHisten,
                    value,
                    syncAwinic,
                    v => WriteDwordAndVerify(HistenKeyPath, HistenValueName, v, "HONOR Histen"),
                    v => WriteDwordAndVerify(AwinicKeyPath, AwinicValueName, v, "Awinic APO"),
                    message => AppLog.Error(message));
                return;
            }
            case SpeakerBackendKind.Awinic:
            {
                var value = HistenValueFor(profile);
                if (!IsValidAwinicMode(value))
                    throw new PrivilegedCommandException(L.T(
                        "Неподдерживаемый режим аудио.",
                        "Unsupported audio profile value.",
                        "不支持的音效模式值。"));
                WriteDwordAndVerify(AwinicKeyPath, AwinicValueName, value, "Awinic APO");
                return;
            }
            case SpeakerBackendKind.DtsXUltra:
            {
                if (DtsAudioRpc.Write(profile) != SpeakerWriteStatus.Applied)
                    throw new PrivilegedCommandException(L.T(
                        "Служба DTS:X Ultra не приняла профиль звука.",
                        "DTS:X Ultra did not accept the audio profile.",
                        "DTS:X Ultra 没有接受该音效模式。"));
                return;
            }
            default:
                throw new PrivilegedCommandException(L.T(
                    "Не найдены совместимые настройки звука.",
                    "No compatible speaker effect backend was found.",
                    "未找到兼容的扬声器音效后端。"));
        }
    }

    private static bool HasHistenKey() => HasDwordValue(HistenKeyPath, HistenValueName);

    private static bool HasHistenHeadphoneKey() => HasDwordValue(HistenHeadphoneKeyPath, HistenValueName);

    private static bool HasAwinicKey() => HasDwordValue(AwinicKeyPath, AwinicValueName);

    private static int? ReadRawDword(string keyPath, string valueName)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(keyPath);
            return key?.GetValue(valueName) is int value ? value : null;
        }
        catch (Exception exception)
        {
            AppLog.Info($"Could not read HKLM\\{keyPath}\\{valueName}: {exception.Message}");
            return null;
        }
    }

    private static bool HasDwordValue(string keyPath, string valueName)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(keyPath);
            return key?.GetValue(valueName) is int;
        }
        catch (Exception exception)
        {
            AppLog.Info($"Could not inspect HKLM\\{keyPath}\\{valueName}: {exception.Message}");
            return false;
        }
    }

    private static AudioProfile? ReadDwordProfile(string keyPath, string valueName, Func<int, bool> isValid)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(keyPath);
            if (key?.GetValue(valueName) is not int raw || !isValid(raw))
                return null;

            return ProfileFromHistenValue(raw);
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not read HKLM\\{keyPath}\\{valueName}", exception);
            return null;
        }
    }

    /// <summary>
    /// Writes HONOR Histen and optionally Awinic APO, rolling Histen back to its prior value
    /// if the paired Awinic write fails so the UI does not report the new preset as active
    /// while the two keys disagree.
    /// </summary>
    internal static void WriteHistenWithAwinic(
        int? previousHisten,
        int value,
        bool syncAwinic,
        Action<int> writeHisten,
        Action<int> writeAwinic,
        Action<string> logError)
    {
        writeHisten(value);
        if (!syncAwinic)
            return;

        try
        {
            writeAwinic(value);
        }
        catch (Exception awinicException)
        {
            var rolledBack = false;
            Exception? rollbackException = null;
            if (previousHisten is { } previous)
            {
                try
                {
                    writeHisten(previous);
                    rolledBack = true;
                }
                catch (Exception ex)
                {
                    rollbackException = ex;
                }
            }

            if (rolledBack)
            {
                logError($"Awinic APO write failed for mode={value}; HONOR Histen rolled back to {previousHisten}: {awinicException.Message}");
                throw new PrivilegedCommandException(L.T(
                    "Не удалось обновить Awinic APO; настройка HONOR Histen возвращена к прежней.",
                    "Awinic APO update failed; HONOR Histen was restored to its previous mode.",
                    "Awinic APO 写入失败，已将 HONOR Histen 回滚至原档位。"));
            }

            logError(
                $"HONOR Histen/Awinic partial commit: Histen committed={value}, Awinic failed={awinicException.Message}, "
                + $"rollback={(rollbackException is null ? "skipped (no previous value)" : $"failed ({rollbackException.Message})")}");
            throw new PrivilegedCommandException(L.T(
                "Частичное применение: HONOR Histen изменён, но Awinic APO не обновился.",
                "Partial apply: HONOR Histen changed, but Awinic APO failed to update.",
                "部分生效：HONOR Histen 已写入，但 Awinic APO 写入失败。"));
        }
    }

    private static void WriteDwordAndVerify(string keyPath, string valueName, int value, string backendLabel)
    {
        using var key = Registry.LocalMachine.OpenSubKey(keyPath, writable: true)
            ?? throw new PrivilegedCommandException(L.T(
                $"Не удалось открыть настройки {backendLabel} для записи.",
                $"Could not open {backendLabel} settings for writing.",
                $"无法写入 {backendLabel} 的音频设置。"));

        key.SetValue(valueName, value, RegistryValueKind.DWord);
        if (key.GetValue(valueName) is not int readback || readback != value)
        {
            throw new PrivilegedCommandException(L.T(
                "Аудиопрофиль не совпал при обратном чтении.",
                "The audio profile did not read back as written.",
                "音频配置写入后读回不一致。"));
        }
    }
}
