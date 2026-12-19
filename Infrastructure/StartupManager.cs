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
    }

    private static void ClearStartupApprovedOverride()
    {
        using var approved = Registry.CurrentUser.OpenSubKey(StartupApprovedPath, writable: true);
        approved?.DeleteValue(ValueName, false);
    }
}