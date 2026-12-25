using Microsoft.Win32;

namespace HonorMagicBookHelper;

internal enum SpeakerBackendKind
{
    None,
    Nahimic,
    HonorHisten,
    Awinic
}

/// <summary>
/// Selects and drives the machine's speaker sound-effect backend in strict priority order:
/// <list type="number">
///   <item>Nahimic APO4 (<c>SOFTWARE\Nahimic\...\Default\ProfileId</c>).</item>
///   <item>HONOR Histen (<c>SOFTWARE\HonorAPO\HonorAlgoMode</c>), syncing Awinic APO when present.</item>
///   <item>Awinic APO standalone (<c>SOFTWARE\AwinicAPO\mode\mode</c>).</item>
/// </list>
/// All three write under <c>HKLM</c> and must run inside the privileged task via
/// <c>--set-audio-profile</c> / <c>--apply-audio-profile</c>. DTS:X Ultra (<c>DtsApo4Service</c>)
/// is intentionally deferred until its MIDL RPC layout is decoded or verified on a DTS device.
/// </summary>
internal static class SpeakerEffectController
{
    private const string HistenKeyPath = @"SOFTWARE\HonorAPO";
    private const string HistenValueName = "HonorAlgoMode";
    private const string AwinicKeyPath = @"SOFTWARE\AwinicAPO\mode";
    private const string AwinicValueName = "mode";

    internal const int HistenMaxMode = 18;
    internal const int AwinicMaxMode = 15;

    internal static readonly AudioProfile[] Profiles = NahimicAudio.Profiles;

    internal static SpeakerBackendKind ResolveBackendKind(bool hasNahimic, bool hasHisten, bool hasAwinic)
    {
        if (hasNahimic)
            return SpeakerBackendKind.Nahimic;
        if (hasHisten)
            return SpeakerBackendKind.HonorHisten;
        if (hasAwinic)
            return SpeakerBackendKind.Awinic;
        return SpeakerBackendKind.None;
    }

    internal static bool IsValidHistenMode(int value) => value is >= 0 and <= HistenMaxMode;

    internal static bool IsValidAwinicMode(int value) => value is >= 0 and <= AwinicMaxMode;

    /// <summary>Maps the shared five presets to PC Manager's <c>HonorAlgoMode</c> / Awinic IDs.</summary>
    internal static int HistenValueFor(AudioProfile profile) => profile switch
    {
        AudioProfile.Music => 1,
        AudioProfile.Game => 2,
        AudioProfile.Movie => 3,
        AudioProfile.Call => 4,
        _ => 5 // StandardStyle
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

    internal static SpeakerBackendKind ActiveBackend
        => ResolveBackendKind(NahimicAudio.IsAvailable, HasHistenKey(), HasAwinicKey());

    internal static bool IsAvailable => ActiveBackend != SpeakerBackendKind.None;

    internal static string BackendDisplayName(SpeakerBackendKind backend) => backend switch
    {
        SpeakerBackendKind.Nahimic => "Nahimic APO4",
        SpeakerBackendKind.HonorHisten => HasAwinicKey() ? "HONOR Histen + Awinic" : "HONOR Histen",
        SpeakerBackendKind.Awinic => "Awinic APO",
        _ => "none"
    };

    internal static string Name(AudioProfile profile)
    {
        if (profile == AudioProfile.Smart && ActiveBackend is SpeakerBackendKind.HonorHisten or SpeakerBackendKind.Awinic)
            return L.T("Стандартный", "Standard", "标准");

        return NahimicAudio.Name(profile);
    }

    internal static string ProbeDiagnosticsSummary()
    {
        var nahimic = NahimicAudio.IsAvailable;
        var histen = HasHistenKey();
        var awinic = HasAwinicKey();
        return $"nahimic={(nahimic ? "ok" : "no")}; histen={(histen ? "ok" : "no")}; awinic={(awinic ? "ok" : "no")}; dts=deferred";
    }

    internal static AudioProfile? Current => ActiveBackend switch
    {
        SpeakerBackendKind.Nahimic => NahimicAudio.Current,
        SpeakerBackendKind.HonorHisten => ReadDwordProfile(HistenKeyPath, HistenValueName, IsValidHistenMode),
        SpeakerBackendKind.Awinic => ReadDwordProfile(AwinicKeyPath, AwinicValueName, IsValidAwinicMode),
        _ => null
    };

    /// <summary>Runs inside the privileged instance and verifies readback on every written key.</summary>
    internal static void Write(AudioProfile profile)
    {
        var backend = ActiveBackend;
        switch (backend)
        {
            case SpeakerBackendKind.Nahimic:
                NahimicAudio.Write(profile);
                return;
            case SpeakerBackendKind.HonorHisten:
            {
                var value = HistenValueFor(profile);
                WriteDwordAndVerify(HistenKeyPath, HistenValueName, value, "HONOR Histen");
                if (HasAwinicKey() && IsValidAwinicMode(value))
                    WriteDwordAndVerify(AwinicKeyPath, AwinicValueName, value, "Awinic APO");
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
            default:
                throw new PrivilegedCommandException(L.T(
                    "Не найдены совместимые настройки звука.",
                    "No compatible speaker effect backend was found.",
                    "未找到兼容的扬声器音效后端。"));
        }
    }

    private static bool HasHistenKey() => HasDwordValue(HistenKeyPath, HistenValueName);

    private static bool HasAwinicKey() => HasDwordValue(AwinicKeyPath, AwinicValueName);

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
