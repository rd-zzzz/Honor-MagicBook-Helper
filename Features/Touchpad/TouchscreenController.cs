using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace HonorMagicBookHelper;

/// <summary>
/// Touchscreen switch.
///
/// There is no dedicated firmware command for the sensor: HONOR PC Manager turned
/// the device itself off through Device Manager, and after its removal
/// no switch was left. The application does the same, except it switches off
/// not the HID collection (<c>HID\FTSC1000&amp;COL01</c>), but its parent - the controller
/// <c>ACPI\FTSC1000\2</c> (I2C HID).
///
/// Why not the collection: disabling one collection leaves the parent and sibling
/// collections in the tree, and on enable Windows only marks the node as working.
/// The input driver is not brought up again in this case - Device Manager
/// shows "enabled", but touches do not arrive. Verified on MagicBook Pro 14:
/// after such a cycle only a reboot helps. Disabling the controller
/// removes all of its collections entirely (they become phantom), and enabling
/// recreates them - touches come back immediately.
///
/// CM_Disable_DevNode with CM_DISABLE_PERSIST stores the disabled state in
/// ConfigFlags (CONFIGFLAG_DISABLED), so the choice survives a reboot and is
/// reapplied not by the application but by the system.
///
/// Both operations change system state, so they are performed only
/// in the privileged instance of the application - like the other hardware
/// settings.
/// </summary>
internal static class TouchscreenController
{
    // HID\VID_xxxx&UP:000D_U:0004 - this is how Windows marks the touchscreen
    // collection in the list of hardware IDs. Unlike the device name,
    // this string does not depend on the system language.
    private const string TouchscreenHardwareId = "UP:000D_U:0004";
    // Stored under HKLM (admin/SYSTEM writable only) rather than HKCU so a standard-user
    // process cannot point the privileged enable/disable call at another device.
    private const string MachineRegistryPath = @"SOFTWARE\HonorMagicBookHelper";
    private const string ControllerIdValue = "TouchscreenControllerId";

    /// <summary>true - the system has a touchscreen, so the menu item makes sense.</summary>
    internal static bool IsSupported() => FindControllerId() is not null;

    /// <summary>
    /// true - the touchscreen works, false - it is disabled, null - there is no device.
    /// </summary>
    internal static bool? IsEnabled()
    {
        var controllerId = FindControllerId();
        if (controllerId is null)
            return null;
        // The device was found, but its node could not be opened: the state
        // is unknown, and showing "enabled" would be a fabrication.
        if (!Locate(controllerId, out var deviceInstance))
            return null;

        return !IsDisabled(deviceInstance);
    }

    // Executed in the privileged instance of the application.
    internal static void SetOff(bool off)
    {
        var controllerId = FindControllerId(persistToMachine: true)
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
            ? NativeMethods.CM_Disable_DevNode(deviceInstance, NativeMethods.CmDisablePersist)
            : NativeMethods.CM_Enable_DevNode(deviceInstance, 0);
        if (result != 0)
            throw new InvalidOperationException(L.T(
                $"Не удалось переключить сенсорный экран (код {result}).",
                $"Could not switch the touchscreen (code {result}).",
                $"无法切换触摸屏（代码 {result}）。"));

        if (off)
            return;

        ReenumerateSubDevices(deviceInstance);
    }

    private static void ReenumerateSubDevices(uint deviceInstance)
    {
        // The parent came up, but we re-enumerate the child collections forcibly:
        // on some machines Windows creates them only via "Scan for hardware
        // changes", and without that touches do not come back. An error here
        // does not cancel the enable - the node is already working.
        var reenumerate = NativeMethods.CM_Reenumerate_DevNode(
            deviceInstance,
            NativeMethods.CmReenumerateSynchronous | NativeMethods.CmReenumerateRetryInstallation);
        if (reenumerate != 0)
        {
            AppLog.Error(
                $"Touchscreen controller re-enumeration returned {reenumerate}; " +
                "the device is enabled but input may need a manual hardware rescan");
        }
    }

    /// <summary>
    /// Controller (parent of the collection) ID. Resolution order:
    /// 1. Live present HID touchscreen collection (when enabled).
    /// 2. Stored HKLM record (admin-only, so user scope cannot redirect the privileged call).
    /// 3. Phantom HID touchscreen collection whose parent controller is still present in the
    ///    tree and disabled (CM_PROB_DISABLED), so the switch stays recoverable even if the
    ///    HKLM record was removed while the touchscreen was off.
    /// </summary>
    private static string? FindControllerId(bool persistToMachine = false)
    {
        var collection = DiscoverCollectionId();
        if (collection is not null)
        {
            // There may be no parent (the collection hangs directly off the root): then we
            // work with the collection itself - previous behavior, still better than nothing.
            var controller = ParentIdOf(collection) ?? collection;
            if (persistToMachine)
                WriteStoredControllerId(controller);
            return controller;
        }

        var stored = ReadStoredControllerId();
        if (!string.IsNullOrEmpty(stored) && Locate(stored, out _))
            return stored;

        var disabledController = DiscoverDisabledControllerId();
        if (disabledController is not null && persistToMachine)
            WriteStoredControllerId(disabledController);
        return disabledController;
    }

    private static string? ReadStoredControllerId()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(MachineRegistryPath, writable: false);
            return key?.GetValue(ControllerIdValue) as string;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static void WriteStoredControllerId(string controllerId)
    {
        try
        {
            using var key = Registry.LocalMachine.CreateSubKey(MachineRegistryPath, writable: true);
            key.SetValue(ControllerIdValue, controllerId, RegistryValueKind.String);
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not store touchscreen controller ID in HKLM", exception);
        }
    }

    /// <summary>
    /// Re-enables the recorded touchscreen controller if it is currently disabled, then removes
    /// the HKLM record during uninstall cleanup. If re-enabling fails, the record is kept so
    /// the device does not become stranded without an entry point to turn it back on.
    /// </summary>
    internal static bool CleanupMachineState()
    {
        try
        {
            var stored = ReadStoredControllerId();
            var targetId = !string.IsNullOrEmpty(stored) ? stored : DiscoverDisabledControllerId();
            if (!string.IsNullOrEmpty(targetId)
                && Locate(targetId, out var deviceInstance)
                && IsDisabled(deviceInstance))
            {
                var enableResult = NativeMethods.CM_Enable_DevNode(deviceInstance, 0);
                if (enableResult != 0)
                {
                    if (string.IsNullOrEmpty(stored))
                        WriteStoredControllerId(targetId);
                    AppLog.Error(
                        $"Could not re-enable touchscreen controller '{targetId}' during cleanup (code {enableResult}); " +
                        "keeping HKLM record so it can still be recovered");
                    return false;
                }

                ReenumerateSubDevices(deviceInstance);
            }

            using var key = Registry.LocalMachine.OpenSubKey(MachineRegistryPath, writable: true);
            if (key is null)
                return true;
            key.DeleteValue(ControllerIdValue, throwOnMissingValue: false);
            if (key.ValueCount == 0 && key.SubKeyCount == 0)
            {
                key.Close();
                Registry.LocalMachine.DeleteSubKey(MachineRegistryPath, throwOnMissingSubKey: false);
            }
            return true;
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not remove touchscreen state from HKLM during cleanup", exception);
            return false;
        }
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

    /// <summary>
    /// Fallback for when the touchscreen controller is disabled and its HKLM record is missing.
    /// Enumerates all HID class nodes (including phantom children), resolves the parent directly
    /// via <c>info.DevInst</c> (normal CM_Locate_DevNode fails on phantom nodes), and accepts
    /// only a parent that is still present in the device tree with <c>CM_PROB_DISABLED</c> so
    /// previously attached external USB touchscreens are not misidentified.
    /// </summary>
    private static string? DiscoverDisabledControllerId()
    {
        var classGuid = NativeMethods.GuidDevClassHid;
        var set = NativeMethods.SetupDiGetClassDevsW(
            ref classGuid, IntPtr.Zero, IntPtr.Zero, 0);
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

                var parentId = ParentIdOf(info.DevInst);
                if (parentId is not null
                    && Locate(parentId, out var parentInstance)
                    && IsDisabled(parentInstance))
                {
                    return parentId;
                }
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
        // A disabled device stays in the tree but gets the
        // CM_PROB_DISABLED problem - that is how the state for the menu checkmark is read.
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

            // REG_MULTI_SZ: strings separated by null, the list ends with an empty string.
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
