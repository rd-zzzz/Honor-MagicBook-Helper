using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;

namespace HonorMagicBookHelper;

/// <summary>
/// Camera switch (F8 key).
///
/// The camera remains an enabled device: frames are suppressed by the Device MFT in the
/// camera driver. It reads `HKLM\SOFTWARE\HONOR\ASvidDMFT\Settings\CameraStatus`
/// right in the frame processing (`ControlPrivacy` in SonixDeviceMFT.dll), so
/// writing the value changes the picture immediately, even on a live stream - neither reconnecting
/// the device nor restarting applications is required. 1 - the camera sees,
/// 0 - applications receive a black frame.
///
/// The same value is used by Honor PC Manager: captured by a probe from a running
/// MagicBook Pro 14 - when F8 is pressed (OemWMIEvent 0x288) it toggles
/// exactly CameraStatus, without touching either the Windows privacy switches
/// or the state of the device itself.
///
/// The key belongs to administrators, so write permission is granted to the current
/// user once - by the privileged task, as for ACPI-WMI.
/// </summary>
internal static class CameraMuteController
{
    private const string SettingsPath = @"SOFTWARE\HONOR\ASvidDMFT\Settings";
    private const string CameraStatusValue = "CameraStatus";

    /// <summary>
    /// true when HONOR's camera privacy filter registry key is present. Without ASvidDMFT
    /// installed, writing CameraStatus would leave the live video feed untouched while
    /// falsely reporting the camera as disabled.
    /// </summary>
    internal static bool IsSupported()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(SettingsPath);
            return key is not null;
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not probe the camera switch", exception);
            return false;
        }
    }

    /// <summary>
    /// true - the camera is currently off. If the value is absent (a driver with this MFT
    /// is not installed) - the camera is considered on.
    /// </summary>
    internal static bool IsCameraOff()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(SettingsPath);
            return key?.GetValue(CameraStatusValue) as int? == 0;
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not read the camera switch", exception);
            return false;
        }
    }

    /// <summary>
    /// true - write permission has already been granted and the value is written from here directly.
    /// The check changes nothing: the key is only opened for writing.
    /// </summary>
    internal static bool IsWriteAllowed()
    {
        using var key = OpenForWrite();
        return key is not null;
    }

    /// <summary>
    /// Fast path: writing from a normal process. Returns false until write
    /// permission is granted - then the caller goes through the privileged task.
    /// </summary>
    internal static bool TrySetCameraOff(bool off)
    {
        using var key = OpenForWrite();
        if (key is null)
            return false;

        try
        {
            key.SetValue(CameraStatusValue, off ? 0 : 1, RegistryValueKind.DWord);
            return true;
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not write the camera switch", exception);
            return false;
        }
    }

    private static RegistryKey? OpenForWrite()
    {
        try
        {
            // The rights are granted narrowly, for two value operations: opening
            // the whole key for writing would also request creating subkeys
            // and would run into a denial.
            return Registry.LocalMachine.OpenSubKey(
                SettingsPath,
                RegistryKeyPermissionCheck.ReadWriteSubTree,
                RegistryRights.QueryValues | RegistryRights.SetValue);
        }
        catch (Exception)
        {
            // Access denied is expected here: the key is opened for writing only to
            // administrators until the permission is granted.
            return null;
        }
    }

    // Runs in the privileged instance of the application.
    internal static void SetCameraOff(bool off)
    {
        using var key = Registry.LocalMachine.CreateSubKey(SettingsPath, true)
            ?? throw new InvalidOperationException(L.T(
                "Не удалось открыть ветку выключателя камеры.",
                "Could not open the camera switch key.",
                "无法打开摄像头开关注册表项。"));
        key.SetValue(CameraStatusValue, off ? 0 : 1, RegistryValueKind.DWord);
    }

    // Runs in the privileged instance of the application.
    internal static void GrantAccess()
    {
        var sid = WindowsIdentity.GetCurrent().User
            ?? throw new InvalidOperationException("Не удалось определить SID пользователя.");

        // The key is created by the camera driver installer, but on a fresh system it
        // may not exist yet: create it first, then grant the rights.
        Registry.LocalMachine.CreateSubKey(SettingsPath, true)?.Dispose();

        // Changing the access list requires a separate right; normal write access
        // does not include it.
        using var key = Registry.LocalMachine.OpenSubKey(
            SettingsPath,
            RegistryKeyPermissionCheck.ReadWriteSubTree,
            RegistryRights.ReadPermissions | RegistryRights.ChangePermissions)
            ?? throw new InvalidOperationException("Не удалось открыть ветку выключателя камеры.");

        // The rights are granted narrowly - for reading and writing the values of this key:
        // the rest of its contents is configured by the camera driver.
        var security = key.GetAccessControl(AccessControlSections.Access);
        security.AddAccessRule(new RegistryAccessRule(
            sid,
            RegistryRights.QueryValues | RegistryRights.SetValue,
            InheritanceFlags.None,
            PropagationFlags.None,
            AccessControlType.Allow));
        key.SetAccessControl(security);
    }

    // Runs in the elevated uninstall cleanup instance: removes the user ACE added by GrantAccess.
    internal static void RevokeAccess()
    {
        var sid = WindowsIdentity.GetCurrent().User;
        if (sid is null)
            return;

        using var key = Registry.LocalMachine.OpenSubKey(
            SettingsPath,
            RegistryKeyPermissionCheck.ReadWriteSubTree,
            RegistryRights.ReadPermissions | RegistryRights.ChangePermissions);
        if (key is null)
            return;

        var security = key.GetAccessControl(AccessControlSections.Access);
        security.RemoveAccessRule(new RegistryAccessRule(
            sid,
            RegistryRights.QueryValues | RegistryRights.SetValue,
            InheritanceFlags.None,
            PropagationFlags.None,
            AccessControlType.Allow));
        key.SetAccessControl(security);
    }
}
