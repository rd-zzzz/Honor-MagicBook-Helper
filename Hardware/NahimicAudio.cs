using System.Diagnostics;
using System.Globalization;
using Microsoft.Win32;

namespace HonorMagicBookHelper;

/// <summary>The five sound presets of PC Manager's smart audio page.</summary>
internal enum AudioProfile
{
    Smart = 0,
    Movie = 1,
    Music = 2,
    Game = 3,
    Call = 4
}

/// <summary>
/// The speaker presets are Nahimic audio profiles. PC Manager computes nothing here: it
/// rewrites one string - the profile of the "Default" application entry - and the APO picks it
/// up from the registry, because NahimicAPO4.dll watches that key.
///
/// The five ids below were read off the machine while PC Manager switched modes one by one:
/// the profile tree in the same key holds exactly these five, so the mapping is not a guess.
/// Reading needs no rights; writing does, and goes through the privileged task like every other
/// hardware write.
/// </summary>
internal static class NahimicAudio
{
    private const string KeyPath =
        @"SOFTWARE\Nahimic\NahimicAPO4\A-Volute.Nahimic\NahimicSettings\Applications\Default";

    private const string NotificationClientsPath =
        @"SOFTWARE\Nahimic\NahimicAPO4\A-Volute.Nahimic\NahimicSettings\NotificationClients";

    private const string ValueName = "ProfileId";
    private const string AppIdValueName = "AppId";

    internal static readonly AudioProfile[] Profiles = Enum.GetValues<AudioProfile>();

    internal static string ProfileId(AudioProfile profile) => profile switch
    {
        AudioProfile.Smart => "{8AC497F0-3975-4018-A9EF-B08CF31379BD}",
        AudioProfile.Movie => "{77F15D11-D6B9-11E7-8F1A-0800200C9A66}",
        AudioProfile.Music => "{77F15D10-D6B9-11E7-8F1A-0800200C9A66}",
        AudioProfile.Game => "{77F18421-D6B9-11E7-8F1A-0800200C9A66}",
        _ => "{77F18420-D6B9-11E7-8F1A-0800200C9A66}"
    };

    internal static string Name(AudioProfile profile) => profile switch
    {
        AudioProfile.Smart => L.T("Динамический", "Dynamic", "动态"),
        AudioProfile.Movie => L.T("Кино", "Movie", "电影"),
        AudioProfile.Music => L.T("Музыка", "Music", "音乐"),
        AudioProfile.Game => L.T("Игра", "Game", "游戏"),
        _ => L.T("Звонок", "Call", "通话")
    };

    /// <summary>
    /// True when the Nahimic settings key is there, whatever it currently holds: an application
    /// with its own entry may hand the block a profile this build does not know, and that must
    /// not hide the section.
    /// </summary>
    internal static bool IsAvailable
    {
        get
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(KeyPath);
                return key?.GetValue(ValueName) is string;
            }
            catch (Exception exception)
            {
                AppLog.Error("Could not read the Nahimic audio profile", exception);
                return false;
            }
        }
    }

    /// <summary>The profile in use, or null when something else wrote a profile id.</summary>
    internal static AudioProfile? Current
    {
        get
        {
            string? id;
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(KeyPath);
                id = key?.GetValue(ValueName) as string;
            }
            catch (Exception exception)
            {
                AppLog.Error("Could not read the Nahimic audio profile", exception);
                return null;
            }

            if (id is null)
                return null;

            foreach (var profile in Profiles)
            {
                if (string.Equals(ProfileId(profile), id, StringComparison.OrdinalIgnoreCase))
                    return profile;
            }

            return null;
        }
    }

    /// <summary>Runs in the privileged instance; the caller has already checked the key exists.</summary>
    internal static void Write(AudioProfile profile)
    {
        using var key = Registry.LocalMachine.OpenSubKey(KeyPath, writable: true)
            ?? throw new PrivilegedCommandException(L.T(
                "Не удалось открыть настройки Nahimic для записи.",
                "Could not open the Nahimic settings for writing.",
                "无法写入 Nahimic 的音频设置。"));

        var wanted = ProfileId(profile);
        key.SetValue(ValueName, wanted, RegistryValueKind.String);
        if (!string.Equals(key.GetValue(ValueName) as string, wanted, StringComparison.OrdinalIgnoreCase))
        {
            throw new PrivilegedCommandException(L.T(
                "Аудиопрофиль не совпал при обратном чтении.",
                "The audio profile did not read back as written.",
                "音频配置写入后读回不一致。"));
        }

        // Best-effort notification matching PC Manager's ApplicationChanged entries so active
        // Nahimic clients can reload the updated Default profile without restarting playback.
        if (key.GetValue(AppIdValueName) is string appId && !string.IsNullOrWhiteSpace(appId))
            NotifyApplicationChangedBestEffort(appId);
    }

    private static void NotifyApplicationChangedBestEffort(string appId)
    {
        try
        {
            using var clients = Registry.LocalMachine.OpenSubKey(NotificationClientsPath);
            if (clients is null)
                return;

            var stamp = Stopwatch.GetTimestamp();
            foreach (var clientName in clients.GetSubKeyNames())
            {
                using var changed = clients.OpenSubKey($@"{clientName}\ApplicationChanged", writable: true);
                if (changed is null)
                    continue;

                var nextStamp = stamp;
                foreach (var existing in changed.GetValueNames())
                {
                    if (long.TryParse(existing, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                        && parsed >= nextStamp)
                        nextStamp = parsed + 1;
                }

                changed.SetValue(nextStamp.ToString(CultureInfo.InvariantCulture), appId, RegistryValueKind.String);
            }
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not write Nahimic ApplicationChanged notification", exception);
        }
    }
}
