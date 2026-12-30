namespace HonorMagicBookHelper;

internal enum MagneticCameraSlotState
{
    Unknown,
    Removed,
    Stored
}

internal enum MagneticCameraOrientation
{
    Unknown,
    FacingUser,
    FacingAway
}

internal enum MagneticCameraConnectionState
{
    Unknown,
    Connected,
    Disconnected
}

internal enum MagneticCameraEventKind
{
    SlotRemoved,
    SlotStored,
    OrientationFacingUser,
    OrientationFacingAway,
    DeviceConnected,
    DeviceDisconnected,
    PrivacyChanged
}

internal enum MagneticCameraNotificationKind
{
    None,
    Connected,
    ConnectedFacingUser,
    ConnectedFacingAway,
    ConnectedPrivacyOff,
    OrientationFacingUser,
    OrientationFacingAway,
    PrivacyOff,
    Stored
}

internal readonly record struct MagneticCameraState(
    MagneticCameraSlotState Slot,
    MagneticCameraOrientation Orientation,
    MagneticCameraConnectionState Connection,
    bool IsPrivacyOff,
    bool HasObservedMagneticEvent,
    long LastNotificationTick,
    MagneticCameraNotificationKind LastNotification,
    long LastConnectTick,
    long LastDisconnectTick,
    long LastMagneticTick = 0,
    string? DevicePath = null,
    string? PendingPath = null)
{
    internal static MagneticCameraState Initial => new(
        MagneticCameraSlotState.Unknown,
        MagneticCameraOrientation.Unknown,
        MagneticCameraConnectionState.Unknown,
        IsPrivacyOff: false,
        HasObservedMagneticEvent: false,
        LastNotificationTick: 0,
        LastNotification: MagneticCameraNotificationKind.None,
        LastConnectTick: 0,
        LastDisconnectTick: 0);
}

/// <summary>
/// Pure state derivation and notification deduplication for magnetic cameras (MagicBook Art 14
/// MRA/MRB). Never opens the camera, never infers storage from USB disappearance alone, and
/// never clears the user's privacy setting.
/// </summary>
internal static class MagneticCameraPolicy
{
    internal const string VideoCameraInterfaceGuid = "e5323777-f976-4f5b-9b55-b94699c46e44";
    internal const string VideoCaptureInterfaceGuid = "65e8773d-8f56-11d0-a3b9-00a0c9223196";
    private const long CorrelationMilliseconds = 2_500;
    internal const long DuplicateDebounceMilliseconds = 1_500;
    internal const long ShortReconnectSuppressMilliseconds = 2_500;

    internal static bool IsCameraDevicePath(string? devicePath)
        => !string.IsNullOrWhiteSpace(devicePath)
            && (devicePath.Contains(VideoCameraInterfaceGuid, StringComparison.OrdinalIgnoreCase)
                || devicePath.Contains(VideoCaptureInterfaceGuid, StringComparison.OrdinalIgnoreCase));

    internal static MagneticCameraState Transition(
        MagneticCameraState current,
        MagneticCameraEventKind eventKind,
        long nowTick,
        bool privacyOff,
        out MagneticCameraNotificationKind notification,
        string? devicePath = null)
    {
        notification = MagneticCameraNotificationKind.None;
        // Interface paths stay in memory. A camera class GUID alone is never proof of identity.
        if (eventKind is MagneticCameraEventKind.DeviceConnected or MagneticCameraEventKind.DeviceDisconnected)
        {
            if (string.IsNullOrWhiteSpace(devicePath))
                return current;
            if (current.DevicePath is not null &&
                !string.Equals(current.DevicePath, devicePath, StringComparison.OrdinalIgnoreCase))
                return current;
        }

        if (eventKind is MagneticCameraEventKind.SlotRemoved or MagneticCameraEventKind.OrientationFacingUser
            or MagneticCameraEventKind.OrientationFacingAway)
        {
            if (current.Slot == MagneticCameraSlotState.Stored && eventKind != MagneticCameraEventKind.SlotRemoved)
                return current;
            var arrivedFirst = current.PendingPath is not null &&
                IsWithin(current.LastConnectTick, nowTick, CorrelationMilliseconds);
            current = current with
            {
                LastMagneticTick = nowTick,
                DevicePath = arrivedFirst ? current.PendingPath : current.DevicePath,
                Connection = arrivedFirst ? MagneticCameraConnectionState.Connected : current.Connection,
                PendingPath = null
            };
        }
        switch (eventKind)
        {
            case MagneticCameraEventKind.SlotRemoved:
            {
                var updated = current with
                {
                    HasObservedMagneticEvent = true,
                    Slot = MagneticCameraSlotState.Removed,
                    IsPrivacyOff = privacyOff
                };
                // Wait for USB connection evidence unless the camera already arrived out of order.
                if (current.Connection == MagneticCameraConnectionState.Connected
                    && !IsConnectedNotification(current.LastNotification))
                {
                    notification = PickConnectedNotification(updated.Orientation, privacyOff);
                    return updated with
                    {
                        LastNotificationTick = nowTick,
                        LastNotification = notification
                    };
                }
                return updated;
            }

            case MagneticCameraEventKind.SlotStored:
            {
                var duplicate = current.Slot == MagneticCameraSlotState.Stored
                    && current.LastNotification == MagneticCameraNotificationKind.Stored
                    && IsWithin(current.LastNotificationTick, nowTick, DuplicateDebounceMilliseconds);
                var updated = current with
                {
                    HasObservedMagneticEvent = true,
                    Slot = MagneticCameraSlotState.Stored,
                    DevicePath = null,
                    PendingPath = null,
                    LastConnectTick = 0,
                    LastDisconnectTick = 0,
                    LastMagneticTick = 0,
                    Connection = MagneticCameraConnectionState.Disconnected,
                    Orientation = MagneticCameraOrientation.Unknown,
                    IsPrivacyOff = privacyOff
                };
                if (duplicate)
                    return updated;

                notification = MagneticCameraNotificationKind.Stored;
                return updated with
                {
                    LastNotificationTick = nowTick,
                    LastNotification = notification
                };
            }

            case MagneticCameraEventKind.OrientationFacingUser:
            case MagneticCameraEventKind.OrientationFacingAway:
            {
                var orientation = eventKind == MagneticCameraEventKind.OrientationFacingUser
                    ? MagneticCameraOrientation.FacingUser
                    : MagneticCameraOrientation.FacingAway;
                var sameOrientation = current.Orientation == orientation;
                var updated = current with
                {
                    HasObservedMagneticEvent = true,
                    Orientation = orientation,
                    IsPrivacyOff = privacyOff
                };

                if (current.Connection != MagneticCameraConnectionState.Connected)
                    return updated;

                if (sameOrientation && IsWithin(current.LastNotificationTick, nowTick, DuplicateDebounceMilliseconds))
                    return updated;

                if (current.LastNotification is MagneticCameraNotificationKind.None or MagneticCameraNotificationKind.Stored)
                {
                    notification = PickConnectedNotification(orientation, privacyOff);
                    return updated with
                    {
                        LastNotificationTick = nowTick,
                        LastNotification = notification
                    };
                }

                if (sameOrientation)
                    return updated;

                notification = orientation == MagneticCameraOrientation.FacingUser
                    ? MagneticCameraNotificationKind.OrientationFacingUser
                    : MagneticCameraNotificationKind.OrientationFacingAway;
                return updated with
                {
                    LastNotificationTick = nowTick,
                    LastNotification = notification
                };
            }

            case MagneticCameraEventKind.DeviceConnected:
            {
                if (current.Connection == MagneticCameraConnectionState.Connected)
                    return current;
                if (current.Slot == MagneticCameraSlotState.Stored)
                    return current;
                if (current.DevicePath is null && !IsWithin(current.LastMagneticTick, nowTick, CorrelationMilliseconds))
                {
                    // Two unpaired interfaces arriving together cannot be attributed to the lens.
                    var ambiguous = IsWithin(current.LastConnectTick, nowTick, CorrelationMilliseconds)
                        && !string.Equals(current.PendingPath, devicePath, StringComparison.OrdinalIgnoreCase);
                    return current with { PendingPath = ambiguous ? null : devicePath, LastConnectTick = nowTick };
                }
                var shortReconnect = current.LastDisconnectTick > 0
                    && IsWithin(current.LastDisconnectTick, nowTick, ShortReconnectSuppressMilliseconds)
                    && IsConnectedNotification(current.LastNotification);
                var updated = current with
                {
                    DevicePath = devicePath,
                    Connection = MagneticCameraConnectionState.Connected,
                    IsPrivacyOff = privacyOff,
                    LastConnectTick = nowTick
                };

                // Non-magnetic machines never emit slot/orientation events, so stay silent.
                if (!current.HasObservedMagneticEvent)
                    return updated;

                if (shortReconnect)
                {
                    if (privacyOff && !current.IsPrivacyOff)
                    {
                        notification = MagneticCameraNotificationKind.PrivacyOff;
                        return updated with
                        {
                            LastNotificationTick = nowTick,
                            LastNotification = notification
                        };
                    }
                    return updated;
                }

                var candidate = PickConnectedNotification(updated.Orientation, privacyOff);
                if (candidate == current.LastNotification
                    && IsWithin(current.LastNotificationTick, nowTick, DuplicateDebounceMilliseconds))
                    return updated;

                notification = candidate;
                return updated with
                {
                    LastNotificationTick = nowTick,
                    LastNotification = notification
                };
            }

            case MagneticCameraEventKind.DeviceDisconnected:
                if (current.DevicePath is null)
                    return string.Equals(current.PendingPath, devicePath, StringComparison.OrdinalIgnoreCase)
                        ? current with { PendingPath = null, LastConnectTick = 0 }
                        : current;
                // USB disappearance can be temporary or caused by sleep/rotation; never infer Stored.
                return current with
                {
                    Connection = MagneticCameraConnectionState.Unknown,
                    IsPrivacyOff = privacyOff,
                    LastDisconnectTick = nowTick
                };

            case MagneticCameraEventKind.PrivacyChanged:
            {
                var updated = current with { IsPrivacyOff = privacyOff };
                if (!current.HasObservedMagneticEvent
                    || current.Connection != MagneticCameraConnectionState.Connected
                    || !privacyOff)
                    return updated;

                if (current.IsPrivacyOff
                    && current.LastNotification is MagneticCameraNotificationKind.PrivacyOff
                        or MagneticCameraNotificationKind.ConnectedPrivacyOff)
                    return updated;

                notification = MagneticCameraNotificationKind.PrivacyOff;
                return updated with
                {
                    LastNotificationTick = nowTick,
                    LastNotification = notification
                };
            }

            default:
                return current;
        }
    }

    internal static string? NotificationText(MagneticCameraNotificationKind kind) => kind switch
    {
        MagneticCameraNotificationKind.Connected => L.T(
            "Камера подключена",
            "Camera connected",
            "摄像头已连接"),
        MagneticCameraNotificationKind.ConnectedFacingUser => L.T(
            "Камера подключена, объектив направлен на вас",
            "Camera connected, facing you",
            "摄像头已连接，镜头朝向你"),
        MagneticCameraNotificationKind.ConnectedFacingAway => L.T(
            "Камера подключена, объектив направлен наружу",
            "Camera connected, facing away",
            "摄像头已连接，镜头朝向外侧"),
        MagneticCameraNotificationKind.ConnectedPrivacyOff => L.T(
            "Камера подключена, изображение выключено",
            "Camera connected, video is off",
            "摄像头已连接，画面已关闭"),
        MagneticCameraNotificationKind.OrientationFacingUser => L.T(
            "Объектив направлен на вас",
            "Camera facing you",
            "镜头朝向你"),
        MagneticCameraNotificationKind.OrientationFacingAway => L.T(
            "Объектив направлен наружу",
            "Camera facing away",
            "镜头朝向外侧"),
        MagneticCameraNotificationKind.PrivacyOff => L.T(
            "Изображение камеры выключено",
            "Camera video is off",
            "摄像头画面已关闭"),
        MagneticCameraNotificationKind.Stored => L.T(
            "Камера убрана в корпус",
            "Camera stored",
            "摄像头已收纳"),
        _ => null
    };

    private static MagneticCameraNotificationKind PickConnectedNotification(
        MagneticCameraOrientation orientation,
        bool privacyOff)
    {
        if (privacyOff)
            return MagneticCameraNotificationKind.ConnectedPrivacyOff;
        return orientation switch
        {
            MagneticCameraOrientation.FacingUser => MagneticCameraNotificationKind.ConnectedFacingUser,
            MagneticCameraOrientation.FacingAway => MagneticCameraNotificationKind.ConnectedFacingAway,
            _ => MagneticCameraNotificationKind.Connected
        };
    }

    private static bool IsConnectedNotification(MagneticCameraNotificationKind kind)
        => kind is MagneticCameraNotificationKind.Connected
            or MagneticCameraNotificationKind.ConnectedFacingUser
            or MagneticCameraNotificationKind.ConnectedFacingAway
            or MagneticCameraNotificationKind.ConnectedPrivacyOff
            or MagneticCameraNotificationKind.OrientationFacingUser
            or MagneticCameraNotificationKind.OrientationFacingAway;

    private static bool IsWithin(long previousTick, long nowTick, long windowMs)
        => previousTick > 0 && nowTick >= previousTick && nowTick - previousTick < windowMs;
}
