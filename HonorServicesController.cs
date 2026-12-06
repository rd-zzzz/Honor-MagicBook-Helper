namespace HonorPCHelper;

/// <summary>
/// Включение и отключение фоновых служб HONOR (PC Manager, OSD, обновления),
/// которые могут конфликтовать с этим приложением. Выполняется через
/// одноразовый запрос прав, как и остальные аппаратные команды - приложение
/// само не держит повышенные права постоянно.
///
/// Имена служб нужно проверить на машине с установленным HONOR PC Manager:
/// это единственный способ убедиться, что они верны для конкретной модели
/// и версии. Если после отключения ничего не изменилось, надёжнее удалить
/// HONOR PC Manager обычным способом через "Параметры" Windows.
/// </summary>
internal static class HonorServicesController
{
    private static readonly string[] ServiceNames = ["OSDServer", "MBAMainService", "HnUpdateService"];

    internal static bool SetEnabled(bool enabled) => enabled ? EnableAll() : DisableAll();

    private static bool DisableAll()
    {
        var ok = true;
        foreach (var name in ServiceNames)
        {
            // Останов и отключение автозапуска - раздельные попытки: если
            // служба не успела остановиться вовремя, отключение автозапуска
            // всё равно должно пройти, иначе после сбоя останова служба
            // продолжит подниматься при каждой загрузке.
            if (!TryStopService(name))
                ok = false;
            if (!TryDisableAutostart(name))
                ok = false;
        }
        return ok;
    }

    private static bool EnableAll()
    {
        var ok = true;
        foreach (var name in ServiceNames)
        {
            if (!TryRestoreAutostart(name))
                ok = false;
        }
        foreach (var name in ServiceNames)
        {
            if (!TryStartService(name))
                ok = false;
        }
        return ok;
    }

    private static bool TryStopService(string name)
    {
        try
        {
            using var service = new System.ServiceProcess.ServiceController(name);
            if (service.Status is not System.ServiceProcess.ServiceControllerStatus.Stopped
                and not System.ServiceProcess.ServiceControllerStatus.StopPending)
            {
                service.Stop();
                service.WaitForStatus(System.ServiceProcess.ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(10));
            }
            AppLog.Info($"HONOR service stopped: {name}");
            return true;
        }
        catch (Exception exception)
        {
            // Службы может не быть (другая модель, другая версия PC Manager,
            // или уже удалена) - это не повод прерывать отключение остальных.
            AppLog.Error($"Could not stop HONOR service {name}", exception);
            return false;
        }
    }

    private static bool TryStartService(string name)
    {
        try
        {
            using var service = new System.ServiceProcess.ServiceController(name);
            if (service.Status is not System.ServiceProcess.ServiceControllerStatus.Running
                and not System.ServiceProcess.ServiceControllerStatus.StartPending)
            {
                service.Start();
                service.WaitForStatus(System.ServiceProcess.ServiceControllerStatus.Running, TimeSpan.FromSeconds(10));
            }
            AppLog.Info($"HONOR service started: {name}");
            return true;
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not start HONOR service {name}", exception);
            return false;
        }
    }

    private static bool TryDisableAutostart(string name)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Services\" + name, writable: true);
            if (key is null)
                return false;
            // 4 = Disabled.
            key.SetValue("Start", 4, Microsoft.Win32.RegistryValueKind.DWord);
            return true;
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not disable autostart for {name}", exception);
            return false;
        }
    }

    private static bool TryRestoreAutostart(string name)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Services\" + name, writable: true);
            if (key is null)
                return false;
            // 2 = Automatic. Большинство служб HONOR по умолчанию ставятся
            // именно так; если у конкретной службы изначально было 3
            // (Manual), это сделает автозапуск шире прежнего, но лучше так,
            // чем оставить службу выключенной после явного "включить".
            key.SetValue("Start", 2, Microsoft.Win32.RegistryValueKind.DWord);
            return true;
        }
        catch (Exception exception)
        {
            AppLog.Error($"Could not restore autostart for {name}", exception);
            return false;
        }
    }
}
