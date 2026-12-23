using Microsoft.Win32;

namespace HonorMagicBookHelper;

internal static class StartupManager
{
    private const string RegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupApprovedPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string ValueName = "HonorMagicBookHelper";

    internal static bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RegistryPath);
            if (key?.GetValue(ValueName) is string value)
            {
                // The value stays behind after the exe is moved. Without comparing
                // the path, the menu item would look enabled, while clicking it
                // would turn autostart off.
                var registered = value.Trim().Trim('"');
                if (string.Equals(registered, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
                    return IsApprovedInTaskManager();
            }

            return false;
        }
    }

    internal static bool IsStartupApprovedEnabled(byte[]? raw)
        => raw is null || raw.Length == 0 || (raw[0] & 1) == 0;

    internal static bool ShouldEnableByDefault(bool defaultApplied, bool hasExistingRunEntry)
        => !defaultApplied && !hasExistingRunEntry;

    /// <summary>
    /// Enables autostart once on a fresh launch when no Run entry exists yet. Existing entries
    /// (including entries disabled in Task Manager) and later manual opt-outs are left alone.
    /// </summary>
    internal static void ApplyDefaultIfNeeded()
    {
        if (HardwareSettings.StartupDefaultApplied)
            return;

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RegistryPath);
            var hasExisting = key?.GetValue(ValueName) is string value && value.Trim().Length > 0;
            if (ShouldEnableByDefault(defaultApplied: false, hasExisting))
                SetEnabled(true);
            else
                HardwareSettings.StartupDefaultApplied = true;
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not apply the default autostart setting", exception);
        }
    }

    private static bool IsApprovedInTaskManager()
    {
        using var approved = Registry.CurrentUser.OpenSubKey(StartupApprovedPath);
        return IsStartupApprovedEnabled(approved?.GetValue(ValueName) as byte[]);
    }

    internal static void SetEnabled(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RegistryPath, true);
        if (enabled)
        {
            var executable = Environment.ProcessPath
                ?? throw new InvalidOperationException(L.T(
                    "Не удалось определить путь приложения.",
                    "Could not determine the application path.",
                    "无法确定应用程序路径。"));
            key.SetValue(ValueName, $"\"{executable}\"");
            // Clear any Task Manager disabled override so re-enabling here actually takes effect.
            ClearStartupApprovedOverride();
        }
        else
        {
            key.DeleteValue(ValueName, false);
            ClearStartupApprovedOverride();
        }

        HardwareSettings.StartupDefaultApplied = true;
    }

    private static void ClearStartupApprovedOverride()
    {
        using var approved = Registry.CurrentUser.OpenSubKey(StartupApprovedPath, writable: true);
        approved?.DeleteValue(ValueName, false);
    }
}