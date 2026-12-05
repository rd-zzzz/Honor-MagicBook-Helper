using System.Runtime.InteropServices;

namespace HonorPCHelper;

/// <summary>
/// Выключатель сенсорного экрана.
///
/// Отдельной команды прошивки для сенсора нет: HONOR PC Manager выключал
/// само устройство «HID-совместимый сенсорный экран» через диспетчер
/// устройств, и после его удаления переключателя не осталось. Приложение
/// делает то же самое: находит HID-набор с назначением «сенсорный экран»
/// (usage page 0x0D, usage 0x04) и выключает его узел в дереве устройств.
/// Состояние хранит сам драйвер в ConfigFlags, поэтому выбор переживает
/// перезагрузку и повторно применяется не приложением, а системой.
///
/// Обе операции меняют состояние системы, поэтому выполняются только
/// в привилегированном экземпляре приложения - как и остальные аппаратные
/// настройки.
/// </summary>
internal static class TouchscreenController
{
    // HID\VID_xxxx&UP:000D_U:0004 - так Windows помечает набор сенсорного
    // экрана в списке аппаратных идентификаторов. В отличие от имени
    // устройства эта строка не зависит от языка системы.
    private const string TouchscreenHardwareId = "UP:000D_U:0004";

    /// <summary>true - в системе есть сенсорный экран, пункт меню имеет смысл.</summary>
    internal static bool IsSupported() => FindInstanceId() is not null;

    /// <summary>
    /// true - сенсорный экран работает, false - выключен, null - устройства нет.
    /// </summary>
    internal static bool? IsEnabled()
    {
        var instanceId = FindInstanceId();
        if (instanceId is null)
            return null;
        // Устройство найдено, но открыть его узел не удалось: состояние
        // неизвестно, и показывать «включён» было бы вымыслом.
        if (!Locate(instanceId, out var deviceInstance))
            return null;

        return !IsDisabled(deviceInstance);
    }

    // Выполняется в привилегированном экземпляре приложения.
    internal static void SetOff(bool off)
    {
        var instanceId = FindInstanceId()
            ?? throw new InvalidOperationException(L.T(
                "Сенсорный экран не найден.",
                "No touchscreen was found.",
                "未找到触摸屏设备。"));

        if (!Locate(instanceId, out var deviceInstance))
            throw new InvalidOperationException(L.T(
                "Не удалось открыть устройство сенсорного экрана.",
                "Could not open the touchscreen device.",
                "无法打开触摸屏设备。"));

        var result = off
            ? NativeMethods.CM_Disable_DevNode(deviceInstance, 0)
            : NativeMethods.CM_Enable_DevNode(deviceInstance, 0);
        if (result != 0)
            throw new InvalidOperationException(L.T(
                $"Не удалось переключить сенсорный экран (код {result}).",
                $"Could not switch the touchscreen (code {result}).",
                $"无法切换触摸屏（代码 {result}）。"));
    }

    // Идентификатор запоминается: выключенное устройство остаётся в дереве,
    // но перечисление может его пропустить, а включать его всё равно нужно
    // по тому же имени. Если устройство заменили, сохранённое имя не
    // находится и поиск выполняется заново.
    private static string? FindInstanceId()
    {
        var stored = HardwareSettings.TouchscreenInstanceId;
        if (!string.IsNullOrEmpty(stored) && Locate(stored, out _))
            return stored;

        var discovered = DiscoverInstanceId();
        if (discovered is not null)
            HardwareSettings.TouchscreenInstanceId = discovered;
        return discovered;
    }

    private static string? DiscoverInstanceId()
    {
        var classGuid = NativeMethods.GuidDevClassHid;
        var set = NativeMethods.SetupDiGetClassDevsW(
            ref classGuid, IntPtr.Zero, IntPtr.Zero, NativeMethods.DigcfPresent);
        if (set == new IntPtr(-1))
            return null;

        try
        {
            for (uint index = 0; ; index++)
            {
                var info = new NativeMethods.SpDevInfoData
                {
                    Size = (uint)Marshal.SizeOf<NativeMethods.SpDevInfoData>()
                };
                if (!NativeMethods.SetupDiEnumDeviceInfo(set, index, ref info))
                    break;

                var hardwareIds = ReadHardwareIds(set, ref info);
                if (!hardwareIds.Any(id => id.Contains(TouchscreenHardwareId, StringComparison.OrdinalIgnoreCase)))
                    continue;

                return ReadInstanceId(set, ref info);
            }
        }
        finally
        {
            NativeMethods.SetupDiDestroyDeviceInfoList(set);
        }

        return null;
    }

    private static bool Locate(string instanceId, out uint deviceInstance)
        => NativeMethods.CM_Locate_DevNode(out deviceInstance, instanceId, NativeMethods.CmLocateDevNodeNormal) == 0;

    private static bool IsDisabled(uint deviceInstance)
    {
        // Выключенное устройство остаётся в дереве, но получает проблему
        // CM_PROB_DISABLED - по ней и читается состояние для галочки в меню.
        return NativeMethods.CM_Get_DevNode_Status(out var status, out var problem, deviceInstance, 0) == 0
            && (status & NativeMethods.DnHasProblem) != 0
            && problem == NativeMethods.CmProbDisabled;
    }

    private static IReadOnlyList<string> ReadHardwareIds(IntPtr set, ref NativeMethods.SpDevInfoData info)
    {
        NativeMethods.SetupDiGetDeviceRegistryProperty(
            set, ref info, NativeMethods.SpdrpHardwareId, out _, IntPtr.Zero, 0, out var size);
        if (size == 0)
            return [];

        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (!NativeMethods.SetupDiGetDeviceRegistryProperty(
                    set, ref info, NativeMethods.SpdrpHardwareId, out _, buffer, size, out _))
                return [];

            // REG_MULTI_SZ: строки через ноль, список завершается пустой строкой.
            var values = new List<string>();
            var offset = 0;
            while ((offset + 1) * 2 <= size)
            {
                var value = Marshal.PtrToStringUni(IntPtr.Add(buffer, offset * 2));
                if (string.IsNullOrEmpty(value))
                    break;

                values.Add(value);
                offset += value.Length + 1;
            }

            return values;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static string? ReadInstanceId(IntPtr set, ref NativeMethods.SpDevInfoData info)
    {
        NativeMethods.SetupDiGetDeviceInstanceId(set, ref info, IntPtr.Zero, 0, out var size);
        if (size == 0)
            return null;

        var buffer = Marshal.AllocHGlobal((int)size * 2);
        try
        {
            return NativeMethods.SetupDiGetDeviceInstanceId(set, ref info, buffer, size, out _)
                ? Marshal.PtrToStringUni(buffer)
                : null;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }
}
