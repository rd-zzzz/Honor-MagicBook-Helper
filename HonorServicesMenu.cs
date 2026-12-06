namespace HonorPCHelper;

/// <summary>
/// Два отдельных пункта, а не один переключатель: отключение и включение
/// служб HONOR - это две самостоятельные команды, у которых нет значения
/// "сейчас включено/выключено" для галочки (служба может отсутствовать
/// вовсе, если HONOR PC Manager уже удалён).
/// </summary>
internal static class HonorServicesMenu
{
    internal static void Build(NativePopupMenu menu)
    {
        menu.AddItem(
            L.T("Отключить службы HONOR (рекомендуется удалить HONOR PC Manager)",
                "Disable HONOR services (uninstalling HONOR PC Manager is recommended)",
                "禁用荣耀服务（建议直接卸载荣耀电脑管家）"),
            async () => await SetEnabledAsync(false),
            tooltip: L.T(
                "Останавливает и отключает автозапуск служб OSDServer, MBAMainService и HnUpdateService. " +
                "Названия служб могут отличаться на других моделях и версиях PC Manager - если ничего не " +
                "изменилось, надёжнее удалить HONOR PC Manager обычным способом через \"Параметры\" Windows.",
                "Stops and disables autostart for the OSDServer, MBAMainService and HnUpdateService services. " +
                "Service names may differ on other models and PC Manager versions - if nothing changes, " +
                "uninstalling HONOR PC Manager the normal way through Windows Settings is more reliable.",
                "停止并禁用 OSDServer、MBAMainService、HnUpdateService 三个服务的自启动。不同机型和电脑管家版本的" +
                "服务名称可能不同——如果没有效果，建议直接通过 Windows 设置卸载荣耀电脑管家更可靠。"));
        menu.AddItem(
            L.T("Включить службы HONOR обратно", "Re-enable HONOR services", "重新启用荣耀服务"),
            async () => await SetEnabledAsync(true),
            tooltip: L.T(
                "Восстанавливает автозапуск служб OSDServer, MBAMainService и HnUpdateService и запускает их снова. " +
                "Если HONOR PC Manager уже удалён, службы не найдутся - это ожидаемо, их включать и не нужно.",
                "Restores autostart for the OSDServer, MBAMainService and HnUpdateService services and starts " +
                "them again. If HONOR PC Manager is already uninstalled, the services won't be found - that's " +
                "expected, there is nothing left to re-enable.",
                "恢复 OSDServer、MBAMainService、HnUpdateService 三个服务的自启动并重新启动它们。如果荣耀电脑管家" +
                "已经卸载，会找不到这些服务——这是正常的，本来也没有需要重新启用的东西。"));
    }

    private static Task SetEnabledAsync(bool enabled)
        => HardwareCommand.ApplyAsync(
            () => PrivilegedHardware.TryRunHonorServicesTaskAsync(enabled),
            "--set-honor-services",
            enabled.ToString(),
            enabled
                ? L.T("Не удалось включить службы HONOR.", "Could not enable the HONOR services.", "无法启用荣耀服务。")
                : L.T("Не удалось отключить службы HONOR.", "Could not disable the HONOR services.", "无法禁用荣耀服务。"),
            () => AppLog.Info($"HONOR services {(enabled ? "enabled" : "disabled")} from menu"));
}
