using System.Runtime.InteropServices;

namespace HonorPCHelper;

/// <summary>
/// Клавиша F7: выключение микрофона вместе с индикатором на самой клавише.
///
/// Прошивка по нажатию только шлёт событие OemWMIEvent 0x287 - ни звук,
/// ни лампочку она не трогает. Honor PC Manager делал и то, и другое; без него
/// клавиша мертва, а индикатор остаётся в прежнем положении. Здесь переключается
/// общий mute конечной точки захвата (его видят все программы и параметры звука
/// Windows), а следом лампочка приводится к тому же состоянию.
///
/// Состояние микрофона слушается через IAudioEndpointVolumeCallback, поэтому
/// выключение микрофона мимо клавиши - из микшера или параметров звука -
/// тоже доходит до индикатора.
/// </summary>
internal sealed class MicMuteService : IDisposable
{
    private readonly Lock _gate = new();
    private CoreAudio.IMMDeviceEnumerator? _enumerator;
    private CoreAudio.IAudioEndpointVolume? _volume;
    private MuteCallback? _callback;
    private DeviceNotificationClient? _notificationClient;
    private IntPtr _notificationPointer;
    private string? _endpointId;
    private bool _failureLogged;
    private bool _disposed;
    // Что последним записано в индикатор: -1 - неизвестно, 0 - погашен, 1 - горит.
    // Уведомление звукового движка приходит и на каждое движение громкости
    // микрофона, а вызов BIOS нужен только когда меняется сам признак mute.
    private int _ledState = -1;

    /// <summary>Приводит индикатор к текущему состоянию микрофона.</summary>
    internal void Sync()
    {
        lock (_gate)
        {
            if (_disposed)
                return;

            var volume = Resolve();
            if (volume is null || volume.GetMute(out var muted) != 0)
                return;

            // Прошивка могла погасить индикатор во сне, поэтому запись обязательна.
            UpdateLed(muted, force: true);
        }
    }

    /// <summary>
    /// Переключает микрофон и индикатор и возвращает новое состояние:
    /// true - выключен. null - переключить не удалось, причина уже в журнале.
    /// Вызывается из обработчика события WMI.
    /// </summary>
    internal bool? Toggle()
    {
        lock (_gate)
        {
            if (_disposed)
                return null;

            var volume = Resolve();
            if (volume is null)
                return null;

            if (volume.GetMute(out var muted) != 0)
            {
                Release();
                return null;
            }

            var target = !muted;
            if (volume.SetMute(target, IntPtr.Zero) != 0)
            {
                // Конечная точка могла исчезнуть вместе с устройством - следующий
                // вызов найдёт её заново.
                Release();
                return null;
            }

            UpdateLed(target, force: false);
            AppLog.Info($"Microphone {(target ? "muted" : "unmuted")} by Fn key");
            return target;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            Release();
            ReleaseEnumerator();
        }
    }

    /// <summary>
    /// Возвращает регулятор конечной точки по умолчанию, переоткрывая его,
    /// когда устройство ввода сменилось: иначе клавиша продолжала бы выключать
    /// прежний микрофон.
    /// </summary>
    private CoreAudio.IAudioEndpointVolume? Resolve()
    {
        try
        {
            _enumerator ??= CreateRegisteredEnumerator();

            var status = _enumerator.GetDefaultAudioEndpoint(
                CoreAudio.DataFlowCapture, CoreAudio.RoleConsole, out var device);
            if (status != 0 || device is null)
            {
                // На машине без микрофона это штатный ответ, а не поломка.
                if (status != CoreAudio.ErrorNotFound)
                    LogFailureOnce($"No default capture endpoint (0x{status:X8})");
                Release();
                return null;
            }

            try
            {
                if (device.GetId(out var id) != 0 || id is null)
                {
                    Release();
                    return null;
                }

                if (_volume is not null && id == _endpointId)
                    return _volume;

                Release();

                var interfaceId = CoreAudio.AudioEndpointVolumeId;
                if (device.Activate(ref interfaceId, CoreAudio.ClsCtxInprocServer, IntPtr.Zero, out var instance) != 0
                    || instance is not CoreAudio.IAudioEndpointVolume volume)
                {
                    LogFailureOnce("Could not activate the capture endpoint volume");
                    return null;
                }

                _volume = volume;
                _endpointId = id;
                _callback = new MuteCallback(this);
                if (volume.RegisterControlChangeNotify(_callback) != 0)
                    _callback = null;

                _failureLogged = false;
                return volume;
            }
            finally
            {
                ReleaseComObject(device);
            }
        }
        catch (Exception exception)
        {
            LogFailureOnce($"Microphone mute is unavailable: {exception.Message}");
            Release();
            ReleaseEnumerator();
            return null;
        }
    }

    /// <summary>
    /// Открывает перечислитель и подписывается на смену устройства по
    /// умолчанию. Без подписки Resolve() узнавал о новом микрофоне только
    /// при следующем нажатии F7, а индикатор продолжал отражать старый.
    /// </summary>
    private CoreAudio.IMMDeviceEnumerator CreateRegisteredEnumerator()
    {
        var enumerator = CoreAudio.CreateEnumerator();
        var client = new DeviceNotificationClient(this);
        var pointer = Marshal.GetComInterfaceForObject(client, typeof(CoreAudio.IMMNotificationClient));
        if (enumerator.RegisterEndpointNotificationCallback(pointer) != 0)
        {
            Marshal.Release(pointer);
            LogFailureOnce("Could not subscribe to audio device notifications");
            return enumerator;
        }

        _notificationClient = client;
        _notificationPointer = pointer;
        return enumerator;
    }

    // Вызывается только под _gate.
    private void ReleaseEnumerator()
    {
        if (_enumerator is not null && _notificationPointer != IntPtr.Zero)
        {
            try
            {
                _enumerator.UnregisterEndpointNotificationCallback(_notificationPointer);
            }
            catch (COMException)
            {
            }
        }

        if (_notificationPointer != IntPtr.Zero)
        {
            Marshal.Release(_notificationPointer);
            _notificationPointer = IntPtr.Zero;
        }

        _notificationClient = null;
        ReleaseComObject(_enumerator);
        _enumerator = null;
    }

    // Вызывается только под _gate.
    private void Release()
    {
        if (_volume is not null)
        {
            if (_callback is not null)
            {
                try
                {
                    _volume.UnregisterControlChangeNotify(_callback);
                }
                catch (COMException)
                {
                }
            }

            ReleaseComObject(_volume);
        }

        _volume = null;
        _callback = null;
        _endpointId = null;
    }

    /// <summary>
    /// Приводит индикатор к состоянию микрофона. Без force запись пропускается,
    /// если индикатор уже в нужном положении: смена mute через клавишу даёт
    /// ещё и уведомление звукового движка, и лампочка писалась бы дважды.
    /// </summary>
    private void UpdateLed(bool muted, bool force)
    {
        var state = muted ? 1 : 0;
        if (Interlocked.Exchange(ref _ledState, state) == state && !force)
            return;

        if (!MicMuteLedController.TrySet(muted))
            Interlocked.CompareExchange(ref _ledState, -1, state);
    }

    private void LogFailureOnce(string message)
    {
        if (_failureLogged)
            return;

        _failureLogged = true;
        AppLog.Error(message);
    }

    private static void ReleaseComObject(object? value)
    {
        if (value is not null && Marshal.IsComObject(value))
            Marshal.FinalReleaseComObject(value);
    }

    /// <summary>
    /// Уведомления Core Audio. Приходят из потока звукового движка, поэтому
    /// работа с микрофоном уходит в пул потоков: здесь нельзя ни ждать, ни
    /// брать блокировку сервиса.
    /// </summary>
    private sealed class DeviceNotificationClient(MicMuteService owner) : CoreAudio.IMMNotificationClient
    {
        public int OnDeviceStateChanged(string deviceId, int newState) => 0;

        public int OnDeviceAdded(string deviceId) => 0;

        public int OnDeviceRemoved(string deviceId)
        {
            // Устройство могло быть текущей конечной точкой - Resolve() заново
            // выберет микрофон по умолчанию. Чужие устройства не трогаем:
            // иначе каждое отключение наушников писало бы в индикатор.
            if (!owner._disposed
                && string.Equals(owner._endpointId, deviceId, StringComparison.OrdinalIgnoreCase))
                _ = Task.Run(owner.Sync);
            return 0;
        }

        public int OnDefaultDeviceChanged(int flow, int role, string? defaultDeviceId)
        {
            if (flow != CoreAudio.DataFlowCapture || role != CoreAudio.RoleConsole || owner._disposed)
                return 0;

            _ = Task.Run(owner.Sync);
            return 0;
        }

        public int OnPropertyValueChanged(string deviceId, CoreAudio.PropertyKey key) => 0;
    }

    /// <summary>
    /// Уведомление приходит из звукового движка, и задерживать его нельзя,
    /// поэтому обращение к BIOS уходит в пул потоков.
    /// </summary>
    private sealed class MuteCallback(MicMuteService owner) : CoreAudio.IAudioEndpointVolumeCallback
    {
        public int OnNotify(IntPtr notificationData)
        {
            if (notificationData == IntPtr.Zero || owner._disposed)
                return 0;

            var muted = Marshal.ReadInt32(notificationData, CoreAudio.MutedOffset) != 0;
            if (Volatile.Read(ref owner._ledState) != (muted ? 1 : 0))
                _ = Task.Run(() => owner.UpdateLed(muted, force: false));
            return 0;
        }
    }
}
