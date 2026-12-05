using Microsoft.Win32;

namespace HonorPCHelper;

internal static class StartupManager
{
    private const string RegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "HonorPCHelper";

    private static string LegacyShortcutPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Startup), "HonorPCHelper.lnk");

    internal static bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RegistryPath);
            if (key?.GetValue(ValueName) is string value)
            {
                // Запись остаётся после переноса exe. Без сверки пути пункт меню
                // выглядел бы включённым, а нажатие выключало бы автозапуск.
                var registered = value.Trim().Trim('"');
                if (string.Equals(registered, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return File.Exists(LegacyShortcutPath);
        }
    }

    internal static void SetEnabled(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RegistryPath, true);
        if (enabled)
        {
            var executable = Environment.ProcessPath
                ?? throw new InvalidOperationException("Не удалось определить путь приложения.");
            key.SetValue(ValueName, $"\"{executable}\"");
        }
        else
        {
            key.DeleteValue(ValueName, false);
            File.Delete(LegacyShortcutPath);
        }
    }
}
