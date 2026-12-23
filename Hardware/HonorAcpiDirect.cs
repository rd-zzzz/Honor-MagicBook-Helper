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
    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(10);

    private static readonly Lock Gate = new();
    private static ManagementObject? _method;
    private static bool _accessDenied;
    private static bool _grantRequested;
    private static long _nextGrantAttempt;

    /// <summary>
    /// Returns false when the direct path did not succeed (unavailable, access denied,
    /// firmware rejection, empty response, or a failure after invoking the method).
    /// Background callers pass allowElevation: false so startup and mixer sync never trigger UAC.
    /// </summary>
    internal static bool TryCall(byte group, byte command, byte value, bool allowElevation = true)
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
                RequestAccessOnce(allowElevation);
                return false;
            }

            var invoked = false;
            try
            {
                return CallCore(group, command, value, ref invoked);
            }
            catch (Exception exception) when (IsAccessDenied(exception))
            {
                // System.Management reports WMI access denials as ManagementException with
                // ErrorCode = AccessDenied (0x80041003), not UnauthorizedAccessException.
                // Previously only UnauthorizedAccessException landed here, so one-time
                // permission granting was never triggered and brightness stayed on the
                // silent WmiSetBrightness fallback forever.
                DenyAccess(group, command, exception, allowElevation);
                return false;
            }
            catch (Exception exception)
            {
                // Only retry before InvokeMethod has been entered: retrying after a timeout
                // or error inside InvokeMethod could execute the same firmware step twice.
                Reset();
                if (invoked)
                {
                    AppLog.Error(
                        $"Honor ACPI direct command {group:X2} {command:X2} failed after invoke",
                        exception);
                    return false;
                }

                try
                {
                    return CallCore(group, command, value, ref invoked);
                }
                catch (Exception retryException) when (IsAccessDenied(retryException))
                {
                    DenyAccess(group, command, retryException, allowElevation);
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

    internal static bool IsAccessDenied(Exception exception)
        => exception is UnauthorizedAccessException
            or ManagementException { ErrorCode: ManagementStatus.AccessDenied };

    private static void DenyAccess(byte group, byte command, Exception exception, bool allowElevation)
    {
        _accessDenied = true;
        Reset();
        AppLog.Error(
            $"Honor ACPI direct command {group:X2} {command:X2} needs access",
            exception);
        RequestAccessOnce(allowElevation);
    }

    private static bool CallCore(byte group, byte command, byte value, ref bool invoked)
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
        invoked = true;
        using var result = _method.InvokeMethod(
            MethodName,
            parameters,
            new InvokeMethodOptions { Timeout = CallTimeout });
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
        var scope = new ManagementScope(Namespace)
        {
            Options = { Timeout = CallTimeout }
        };
        scope.Connect();
        using var searcher = new ManagementObjectSearcher(
            scope,
            new ObjectQuery($"SELECT * FROM {ClassName}"),
            new System.Management.EnumerationOptions { Timeout = CallTimeout });
        using var instances = searcher.Get();
        return HonorWmiSession.SelectInstance(instances.Cast<ManagementObject>());
    }

    private static void Reset()
    {
        _method?.Dispose();
        _method = null;
    }

    // Asks the privileged task to grant the current user the right to call the ACPI-WMI data
    // block, retrying at most once every five minutes after a failed attempt.
    private static void RequestAccessOnce(bool allowElevation)
    {
        if (_grantRequested)
            return;

        // Background syncs must not trigger UAC on fresh installs, and skipping them must
        // not start the five-minute cooldown that would hold back an explicit hotkey press.
        if (!allowElevation && !PrivilegedHardware.AreTasksAvailable())
            return;

        // The right is not granted instantly, and a failed attempt must not start
        // a new UAC prompt on every key press.
        var now = Environment.TickCount64;
        if (now < Interlocked.Read(ref _nextGrantAttempt))
            return;

        var elevation = allowElevation ? Elevation.UnlessDeclined : Elevation.Never;
        _grantRequested = true;
        _ = Task.Run(() =>
        {
            try
            {
                if (!PrivilegedHardware.TryRunGrantBrightnessAccessTask(elevation))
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

        using var key = Registry.LocalMachine.CreateSubKey(SecurityKeyPath, true)
            ?? throw new InvalidOperationException("Не удалось открыть ветку безопасности WMI.");

        RawSecurityDescriptor descriptor;
        if (key.GetValue(DataBlockGuid) is byte[] existing && existing.Length > 0)
        {
            try
            {
                descriptor = new RawSecurityDescriptor(existing, 0);
            }
            catch (Exception)
            {
                descriptor = CreateDefaultDescriptor();
            }
        }
        else
        {
            descriptor = CreateDefaultDescriptor();
        }

        descriptor.DiscretionaryAcl ??= new RawAcl(GenericAcl.AclRevision, 3);
        var hasUserAce = false;
        for (var i = 0; i < descriptor.DiscretionaryAcl.Count; i++)
        {
            if (descriptor.DiscretionaryAcl[i] is CommonAce ace
                && ace.AceType == AceType.AccessAllowed
                && ace.SecurityIdentifier == sid
                && (ace.AccessMask & 0x2001f) == 0x2001f)
            {
                hasUserAce = true;
                break;
            }
        }

        if (!hasUserAce)
        {
            descriptor.DiscretionaryAcl.InsertAce(
                descriptor.DiscretionaryAcl.Count,
                new CommonAce(AceFlags.None, AceQualifier.AccessAllowed, 0x2001f, sid, false, null));
        }

        var binary = new byte[descriptor.BinaryLength];
        descriptor.GetBinaryForm(binary, 0);
        key.SetValue(DataBlockGuid, binary, RegistryValueKind.Binary);
    }

    // Runs in the elevated uninstall cleanup instance: removes the user ACE added by GrantAccess
    // while keeping SYSTEM, Administrators, and any pre-existing entries intact.
    internal static void RevokeAccess()
    {
        var sid = WindowsIdentity.GetCurrent().User;
        if (sid is null)
            return;

        using var key = Registry.LocalMachine.OpenSubKey(SecurityKeyPath, true);
        if (key?.GetValue(DataBlockGuid) is not byte[] existing || existing.Length == 0)
            return;

        RawSecurityDescriptor descriptor;
        try
        {
            descriptor = new RawSecurityDescriptor(existing, 0);
        }
        catch (Exception)
        {
            return;
        }

        var dacl = descriptor.DiscretionaryAcl;
        if (dacl is null)
            return;

        var removed = false;
        for (var i = dacl.Count - 1; i >= 0; i--)
        {
            if (dacl[i] is CommonAce ace
                && ace.AceType == AceType.AccessAllowed
                && ace.SecurityIdentifier == sid
                && ace.AceFlags == AceFlags.None
                && ace.AccessMask == 0x2001f)
            {
                dacl.RemoveAce(i);
                removed = true;
            }
        }

        if (!removed)
            return;

        var binary = new byte[descriptor.BinaryLength];
        descriptor.GetBinaryForm(binary, 0);
        key.SetValue(DataBlockGuid, binary, RegistryValueKind.Binary);
    }

    private static RawSecurityDescriptor CreateDefaultDescriptor()
        => new("O:BAG:BAD:(A;;0x1fffff;;;SY)(A;;0x1fffff;;;BA)");
}
