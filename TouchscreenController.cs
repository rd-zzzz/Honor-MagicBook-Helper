using System.Runtime.InteropServices;

namespace HonorPCHelper;

/// <summary>
/// Выключатель сенсорного экрана.
///
/// Отдельной команды прошивки для сенсора нет: HONOR PC Manager выключал
/// само устройство через диспетчер устройств, и после его удаления
/// переключателя не осталось. Приложение делает то же самое, но выключает
/// не HID-набор (<c>HID\FTSC1000&amp;COL01</c>), а его родителя - контроллер
/// <c>ACPI\FTSC1000\2</c> (I2C HID).
///
/// Почему не набор: выключение одного набора оставляет родителя и соседние
/// наборы в дереве, а при включении Windows только помечает узел рабочим.
/// Драйвер ввода при этом заново не поднимается - диспетчер устройств
/// показывает «включено», а касания не доходят. Проверено на MagicBook Pro 14:
/// после такого цикла помогает только перезагрузка. Выключение контроллера
/// убирает все его наборы целиком (они становятся phantom), а включение
/// создаёт их заново - касания возвращаются сразу.
///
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
    internal static bool IsSupported() => FindControllerId() is not null;

    /// <summary>
    /// true - сенсорный экран работает, false - выключен, null - устройства нет.
    /// </summary>
    internal static bool? IsEnabled()
    {
        var controllerId = FindControllerId();
        if (controllerId is null)
            return null;
        // Устройство найдено, но открыть его узел не удалось: состояние
        // неизвестно, и показывать «включён» было бы вымыслом.
        if (!Locate(controllerId, out var deviceInstance))
            return null;

        return !IsDisabled(deviceInstance);
    }

    // Выполняется в привилегированном экземпляре приложения.
    internal static void SetOff(bool off)
    {
        var controllerId = FindControllerId()
            ?? throw new InvalidOperationException(L.T(
                "Сенсорный экран не найден.",
                "No touchscreen was found.",
                "未找到触摸屏设备。"));

        if (!Locate(controllerId, out var deviceInstance))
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

        if (off)
            return;

        // Родитель поднялся, но подчинённые наборы перечисляем принудительно:
        // на части машин Windows создаёт их только по «Обновить конфигурацию
        // оборудования», и без этого касания не возвращаются. Ошибка здесь
        // не отменяет включение - узел уже рабочий.
        var reenumerate = NativeMethods.CM_Reenumerate_DevNode(
            deviceInstance, NativeMethods.CmReenumerateSubDevices);
        if (reenumerate != 0)
        {
            AppLog.Error(
                $"Touchscreen controller re-enumeration returned {reenumerate}; " +
                "the device is enabled but input may need a manual hardware rescan");
        }
    }

    /// <summary>
    /// Идентификатор контроллера (родителя набора). Запоминается: у выключенного
    /// контроллера дочерние наборы из перечисления пропадают, а включать его всё
    /// равно нужно по тому же имени. Если устройство заменили, сохранённое имя
    /// не находится и поиск выполняется заново.
    /// </summary>
    private static string? FindControllerId()
    {
        var stored = HardwareSettings.TouchscreenControllerId;
        if (!string.IsNullOrEmpty(stored) && Locate(stored, out _))
            return stored;

        var collection = DiscoverCollectionId();
        if (collection is null)
            return null;

        // Родителя может не быть (набор висит прямо на корне): тогда работаем
        // с самим набором - это прежнее поведение, и оно лучше, чем ничего.
        var controller = ParentIdOf(collection) ?? collection;
        HardwareSettings.TouchscreenControllerId = controller;
        return controller;
    }

    private static string? DiscoverCollectionId()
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

    private static string? ParentIdOf(string instanceId)
        => Locate(instanceId, out var deviceInstance) ? ParentIdOf(deviceInstance) : null;

    private static string? ParentIdOf(uint deviceInstance)
    {
        if (NativeMethods.CM_Get_Parent(out var parent, deviceInstance, 0) != 0)
            return null;

        var buffer = Marshal.AllocHGlobal(NativeMethods.MaxDeviceIdLength * 2);
        try
        {
            return NativeMethods.CM_Get_Device_ID(
                parent, buffer, NativeMethods.MaxDeviceIdLength, 0) == 0
                ? Marshal.PtrToStringUni(buffer)
                : null;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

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
