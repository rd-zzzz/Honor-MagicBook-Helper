using System.Management;

namespace HonorMagicBookHelper;

internal sealed class HonorWmiCommandException(int errorCode, string message) : InvalidOperationException(message)
{
    internal int ErrorCode { get; } = errorCode;
}

/// <summary>
/// Reusable HONOR BIOS WMI connection. Connecting to the scope and locating the
/// OemWMIMethod instance is expensive, so a single session can be shared across
/// several commands (e.g. one sensor refresh) instead of reconnecting per call.
/// </summary>
internal sealed class HonorWmiSession : IDisposable
{
    // There are sometimes two OemWMIMethod instances (HWMI_0 and HWMI_1), and the WMI
    // enumeration order is not guaranteed in any way. PC Manager talks to HWMI_0.
    private const string PreferredInstance = "HWMI_0";

    // A hung WMI provider would otherwise block the call and hold the privileged
    // command slot indefinitely.
    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(20);

    private ManagementObject? _instance;

    /// <summary>
    /// Selects HWMI_0, and if it is absent - the first instance found.
    /// Every unselected instance is disposed immediately so COM objects are never
    /// left waiting for the finalizer across repeated sensor polls.
    /// </summary>
    internal static ManagementObject? SelectInstance(IEnumerable<ManagementObject> instances)
    {
        ManagementObject? chosen = null;
        foreach (var instance in instances)
        {
            if (chosen is null || (!IsPreferred(chosen) && IsPreferred(instance)))
            {
                chosen?.Dispose();
                chosen = instance;
            }
            else
            {
                instance.Dispose();
            }
        }

        return chosen;
    }

    private static bool IsPreferred(ManagementObject instance)
        => instance["InstanceName"] is string name
            && name.EndsWith(PreferredInstance, StringComparison.OrdinalIgnoreCase);

    private ManagementObject GetInstance()
    {
        if (_instance is not null)
            return _instance;

        var scope = new ManagementScope(@"\\.\root\wmi");
        scope.Options.EnablePrivileges = true;
        scope.Connect();

        using var searcher = new ManagementObjectSearcher(
            scope,
            new ObjectQuery("SELECT * FROM OemWMIMethod"),
            new System.Management.EnumerationOptions { Timeout = CallTimeout });
        using var instances = searcher.Get();
        return _instance = SelectInstance(instances.Cast<ManagementObject>())
            ?? throw new InvalidOperationException(L.T(
                "Интерфейс HONOR BIOS WMI не найден.",
                "HONOR BIOS WMI interface was not found.",
                "未找到荣耀 BIOS 的 WMI 接口。"));
    }

    internal byte[] Call(ulong command, bool logFailure = true)
    {
        var input = new byte[64];
        BitConverter.GetBytes(command).CopyTo(input, 0);
        return CallBuffer(input, command, logFailure);
    }

    /// <summary>
    /// Invokes <paramref name="methodName"/> (default <c>OemWMIfun</c>; use <c>OemWMIfunEx</c>
    /// for 4128-byte BIOS calibration flash reads such as <c>0xBBAA2306</c>) with a caller-sized
    /// input buffer. Retries never run once <c>InvokeMethod</c> has been entered.
    /// </summary>
    internal byte[] CallBuffer(
        byte[] input, ulong logCommand, bool logFailure = true, string methodName = "OemWMIfun")
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentException.ThrowIfNullOrWhiteSpace(methodName);
        if (input.Length == 0)
            throw new ArgumentException("WMI input buffer must not be empty.", nameof(input));

        Exception? lastError = null;

        for (var attempt = 0; attempt < 2; attempt++)
        {
            var invoked = false;
            try
            {
                var instance = GetInstance();
                using var parameters = instance.GetMethodParameters(methodName);
                parameters["u8Input"] = input;
                invoked = true;
                using var result = instance.InvokeMethod(
                    methodName,
                    parameters,
                    new InvokeMethodOptions { Timeout = CallTimeout });
                var output = (byte[]?)result?["u8Output"]
                    ?? throw new InvalidOperationException(L.T(
                        "BIOS не вернул ответ.",
                        "BIOS did not return a response.",
                        "BIOS 没有返回结果。"));

                if (output.Length > 0 && output[0] == 0)
                    return output;

                // BIOS answered with a refusal - the command got through, there is no point repeating it.
                var errorCode = output.Length > 0 ? output[0] : 255;
                lastError = new HonorWmiCommandException(errorCode, L.T(
                    $"BIOS отклонил команду (код {errorCode}).",
                    $"BIOS rejected the command (code {errorCode}).",
                    $"BIOS 拒绝了该命令（错误码 {errorCode}）。"));
                break;
            }
            catch (Exception exception) when (HonorAcpiDirect.IsAccessDenied(exception))
            {
                throw new InvalidOperationException(L.T(
                    "Для обращения к HONOR BIOS нужны права администратора.",
                    "Administrator privileges are required to access HONOR BIOS.",
                    "访问荣耀 BIOS 需要管理员权限。"), exception);
            }
            catch (ManagementException exception)
            {
                lastError = new InvalidOperationException(L.T(
                    "Ошибка HONOR BIOS WMI: ",
                    "HONOR BIOS WMI error: ",
                    "荣耀 BIOS WMI 错误：") + exception.Message, exception);
                // Drop the cached instance so the next call reconnects.
                _instance?.Dispose();
                _instance = null;
                // Never retry after InvokeMethod has been entered: a timeout can arrive
                // after BIOS already ran the command, and repeating it would write twice.
                if (invoked)
                    break;
            }
        }

        var finalError = lastError ?? new InvalidOperationException(L.T(
            "Команда BIOS не выполнена.",
            "BIOS command was not executed.",
            "BIOS 命令未执行。"));
        // Expected refusals (a model that does not have the command) pass logFailure:
        // false - otherwise the caller's own catch cannot keep the log quiet, and the
        // entry repeats on every sensor poll until it pushes the real failure out of
        // the rotating log.
        if (logFailure)
            AppLog.Error($"HONOR WMI command 0x{logCommand:X} failed", finalError);
        throw finalError;
    }

    public void Dispose()
    {
        _instance?.Dispose();
        _instance = null;
    }
}

internal static class HonorWmi
{
    internal static byte[] Call(ulong command)
    {
        using var session = new HonorWmiSession();
        return session.Call(command);
    }
}
