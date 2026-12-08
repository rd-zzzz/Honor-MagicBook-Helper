using Microsoft.Win32;

namespace HonorMagicBookHelper;

internal static class StartupManager
{
    private const string RegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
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
                    return true;
            }

            return false;
        }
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
        }
        else
        {
            key.DeleteValue(ValueName, false);
        }
    }
}