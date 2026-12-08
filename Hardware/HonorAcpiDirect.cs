using System.Management;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;

namespace HonorMagicBookHelper;

/// <summary>
/// A direct ACPI-WMI Honor call from an ordinary user process:
/// OemWMIMethod.OemWMIfun, a 64-byte input `&lt;group&gt; &lt;command&gt; &lt;value&gt;`.
/// Honor PC Manager uses the same path (captured with an IWbemServices::ExecMethod
/// hook in MBAMessageCenter.exe).
///
/// This path is needed where a command runs in response to a key press and must
/// take effect immediately: a round trip through the privileged task costs hundreds of
/// milliseconds, and a brightness step or the microphone indicator would lag noticeably.
/// The data block is available only to administrators by default, so the right
/// to call it is granted to the current user once - by the privileged
/// task. The permission covers the whole block, so one grant is enough
/// for all commands on this path.
/// </summary>
internal static class HonorAcpiDirect
{
    private const string Namespace = @"root\WMI";
    private const string ClassName = "OemWMIMethod";
    private const string MethodName = "OemWMIfun";
    private const int InputLength = 64;

    // GUID of the ACPI-WMI data block (class OemWMIMethod).
    private const string DataBlockGuid = "abbc0f5b-8ea1-11d1-a000-c90629100000";
    private const string SecurityKeyPath = @"SYSTEM\CurrentControlSet\Control\WMI\Security";
    private const int GrantRetryDelayMilliseconds = 5 * 60 * 1000;

    private static readonly Lock Gate = new();
    private static ManagementObject? _method;
    private static bool _accessDenied;
    private static bool _grantRequested;
    private static long _nextGrantAttempt;

    /// <summary>
    /// Returns false if the direct path is unavailable - the caller decides
    /// what to fall back to: brightness reverts to WmiSetBrightness,
    /// the microphone indicator simply stays as it is.
    /// </summary>
    internal static bool TryCall(byte group, byte command, byte value)
    {
        lock (Gate)
        {
            if (_accessDenied)
            {
                // The right may arrive later: the grant goes through the privileged task,
                // which can be busy or have its UAC prompt declined once. RequestAccessOnce
                // rate-limits itself to one attempt per five minutes, so asking again here
                // is what keeps the promised retry alive - without it the direct path stays
                // closed until the process restarts.
                RequestAccessOnce();
                return false;
            }

            try
            {
                return CallCore(group, command, value);
            }
            catch (UnauthorizedAccessException exception)
            {
                // Only a lack of rights means the path is closed until the permission
                // is granted. Previously any failure landed here, and one WMI
                // timeout disabled the direct path for the rest of the process lifetime.
                DenyAccess(group, command, exception);
                return false;
            }
            catch (Exception)
            {
                // The cache may be stale (a WMI restart) - one retry from scratch.
                Reset();
                try
                {
                    return CallCore(group, command, value);
                }
                catch (UnauthorizedAccessException exception)
                {
                    DenyAccess(group, command, exception);
                    return false;
                }
                catch (Exception retryException)
                {
                    // The failure is transient: the next call will try the direct
                    // path again, and meanwhile the caller uses the fallback.
                    Reset();
                    AppLog.Error(
                        $"Honor ACPI direct command {group:X2} {command:X2} unavailable",
                        retryException);
                    return false;
                }
            }
        }
    }

    private static void DenyAccess(byte group, byte command, Exception exception)
    {
        _accessDenied = true;
        Reset();
        AppLog.Error(
            $"Honor ACPI direct command {group:X2} {command:X2} needs access",
            exception);
        RequestAccessOnce();
    }

    private static bool CallCore(byte group, byte command, byte value)
    {
        _method ??= FindInstance();
        if (_method is null)
            return false;

        var input = new byte[InputLength];
        input[0] = group;
        input[1] = command;
        input[2] = value;

        // The parameters and the response are WMI COM objects: without Dispose they are held until
        // garbage collection, and a brightness gesture calls the method dozens of times in a row.
        using var parameters = _method.GetMethodParameters(MethodName);
        parameters["u8Input"] = input;
        using var result = _method.InvokeMethod(MethodName, parameters, null);
        // The same failure sign as in HonorWmiSession: a non-zero first byte
        // of the response. Without the check, a command rejected by the firmware was considered
        // executed, and brightness did not revert to WmiSetBrightness.
        var output = result?["u8Output"] as byte[];
        if (output is null || output.Length == 0)
        {
            AppLog.Error($"Honor ACPI direct command {group:X2} {command:X2} returned no response");
            return false;
        }

        if (output[0] != 0)
        {
            AppLog.Error($"BIOS rejected Honor ACPI direct command {group:X2} {command:X2} "
                + $"(code {output[0]})");
            return false;
        }

        return true;
    }

    private static ManagementObject? FindInstance()
    {
        using var searcher = new ManagementObjectSearcher(Namespace, $"SELECT * FROM {ClassName}");
        using var instances = searcher.Get();
        return HonorWmiSession.SelectInstance(instances.Cast<ManagementObject>());
    }

    private static void Reset()
    {
        _method?.Dispose();
        _method = null;
    }

    // Once per session, asks the privileged task to grant the current user
    // the right to call the data block. After success the path becomes available again.
    private static void RequestAccessOnce()
    {
        if (_grantRequested)
            return;

        // The right is not granted instantly, and a failed attempt must not start
        // a new UAC prompt on every key press.
        var now = Environment.TickCount64;
        if (now < Interlocked.Read(ref _nextGrantAttempt))
            return;

        _grantRequested = true;
        _ = Task.Run(() =>
        {
            try
            {
                if (!PrivilegedHardware.TryRunGrantBrightnessAccessTask())
                    return;
            }
            catch (Exception exception)
            {
                // Including a refusal of the UAC prompt: the brightness fallback remains.
                AppLog.Error("Could not grant Honor ACPI direct access", exception);
                return;
            }
            finally
            {
                // The permission may not have been granted - after a few minutes one can
                // try again without waiting for an application restart.
                Interlocked.Exchange(ref _nextGrantAttempt, Environment.TickCount64 + GrantRetryDelayMilliseconds);
                _grantRequested = false;
            }
            lock (Gate)
            {
                _accessDenied = false;
                Reset();
            }
            // The grant succeeded - the next possible block can request
            // permission again without waiting five minutes.
            Interlocked.Exchange(ref _nextGrantAttempt, 0);
            AppLog.Info("Honor ACPI direct access granted");
        });
    }

    // Runs in the privileged instance of the application.
    internal static void GrantAccess()
    {
        var sid = WindowsIdentity.GetCurrent().User
            ?? throw new InvalidOperationException("Не удалось определить SID пользователя.");

        var descriptor = new RawSecurityDescriptor(
            $"O:BAG:BAD:(A;;0x1fffff;;;SY)(A;;0x1fffff;;;BA)(A;;0x2001f;;;{sid.Value})");
        var binary = new byte[descriptor.BinaryLength];
        descriptor.GetBinaryForm(binary, 0);

        using var key = Registry.LocalMachine.CreateSubKey(SecurityKeyPath, true)
            ?? throw new InvalidOperationException("Не удалось открыть ветку безопасности WMI.");
        key.SetValue(DataBlockGuid, binary, RegistryValueKind.Binary);
    }
}
