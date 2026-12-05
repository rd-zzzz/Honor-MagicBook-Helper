using System.Management;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;

namespace HonorPCHelper;

/// <summary>
/// Прямой вызов ACPI-WMI Honor из обычного пользовательского процесса:
/// OemWMIMethod.OemWMIfun, вход 64 байта `&lt;группа&gt; &lt;команда&gt; &lt;значение&gt;`.
/// Тем же путём идёт Honor PC Manager (снято хуком IWbemServices::ExecMethod
/// в MBAMessageCenter.exe).
///
/// Этот путь нужен там, где команда идёт в ответ на нажатие клавиши и обязана
/// отработать сразу: круг через привилегированную задачу стоит сотни
/// миллисекунд, и шаг яркости или индикатор микрофона заметно отставали бы.
/// Блок данных по умолчанию доступен только администраторам, поэтому право
/// вызывать его выдаётся текущему пользователю один раз - привилегированной
/// задачей. Разрешение выдаётся на весь блок, поэтому одной выдачи хватает
/// всем командам этого пути.
/// </summary>
internal static class HonorAcpiDirect
{
    private const string Namespace = @"root\WMI";
    private const string ClassName = "OemWMIMethod";
    private const string MethodName = "OemWMIfun";
    private const int InputLength = 64;

    // GUID блока данных ACPI-WMI (класс OemWMIMethod).
    private const string DataBlockGuid = "abbc0f5b-8ea1-11d1-a000-c90629100000";
    private const string SecurityKeyPath = @"SYSTEM\CurrentControlSet\Control\WMI\Security";
    private const int GrantRetryDelayMilliseconds = 5 * 60 * 1000;

    private static readonly Lock Gate = new();
    private static ManagementObject? _method;
    private static bool _accessDenied;
    private static bool _grantRequested;
    private static long _nextGrantAttempt;

    /// <summary>
    /// Возвращает false, если прямой путь недоступен - вызывающий решает,
    /// чем его заменить: яркость откатывается на WmiSetBrightness,
    /// индикатор микрофона просто остаётся как есть.
    /// </summary>
    internal static bool TryCall(byte group, byte command, byte value)
    {
        lock (Gate)
        {
            if (_accessDenied)
                return false;

            try
            {
                return CallCore(group, command, value);
            }
            catch (UnauthorizedAccessException exception)
            {
                // Только отсутствие прав означает, что путь закрыт до выдачи
                // разрешения. Раньше сюда попадали любые сбои, и один таймаут
                // WMI выключал прямой путь до конца жизни процесса.
                DenyAccess(group, command, exception);
                return false;
            }
            catch (Exception)
            {
                // Кэш мог устареть (перезапуск WMI) - одна повторная попытка с нуля.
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
                    // Сбой непостоянен: следующий вызов снова попробует прямой
                    // путь, а пока вызывающий пользуется запасным.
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

        // Параметры и ответ - COM-объекты WMI: без Dispose они держатся до
        // сборки мусора, а жест яркости вызывает метод десятки раз подряд.
        using var parameters = _method.GetMethodParameters(MethodName);
        parameters["u8Input"] = input;
        using var result = _method.InvokeMethod(MethodName, parameters, null);
        // Тот же признак отказа, что и у HonorWmiSession: нулевой первый байт
        // ответа. Без проверки отклонённая прошивкой команда считалась
        // выполненной, и яркость не откатывалась на WmiSetBrightness.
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

    // Один раз за сеанс просит привилегированную задачу выдать текущему пользователю
    // право вызывать блок данных. После успеха путь снова становится доступен.
    private static void RequestAccessOnce()
    {
        if (_grantRequested)
            return;

        // Право выдаётся не мгновенно, а неудачная попытка не должна запускать
        // новый запрос UAC на каждое нажатие клавиши.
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
                // В том числе отказ от запроса UAC: остаётся запасной путь яркости.
                AppLog.Error("Could not grant Honor ACPI direct access", exception);
                return;
            }
            finally
            {
                // Разрешение могло не выдаться - через несколько минут можно
                // попробовать снова, не дожидаясь перезапуска приложения.
                Interlocked.Exchange(ref _nextGrantAttempt, Environment.TickCount64 + GrantRetryDelayMilliseconds);
                _grantRequested = false;
            }
            lock (Gate)
            {
                _accessDenied = false;
                Reset();
            }
            // Выдача удалась - следующая возможная блокировка снова может
            // запросить разрешение, не дожидаясь пяти минут.
            Interlocked.Exchange(ref _nextGrantAttempt, 0);
            AppLog.Info("Honor ACPI direct access granted");
        });
    }

    // Выполняется в привилегированном экземпляре приложения.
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
