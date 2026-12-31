namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static void VerifyMagneticCameraPolicy()
    {
        Assert(MagneticCameraPolicy.IsCameraDevicePath(@"\\?\USB#VID_04F2&PID_B75C#{e5323777-f976-4f5b-9b55-b94699c46e44}\global"),
            "matches KSCATEGORY_VIDEO_CAMERA interface path");
        Assert(!MagneticCameraPolicy.IsCameraDevicePath(@"\\?\HID#VID_27C6&PID_0F9A#{4d1e55b2-f16f-11cf-88cb-001111000030}"),
            "ignores non-camera HID path");

        // 1. Non-magnetic machine: USB camera events stay silent without prior WMI magnetic events.
        var s = MagneticCameraState.Initial;
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.DeviceConnected, 1000, privacyOff: false, out var n, "camera-A");
        AssertEqual(n, MagneticCameraNotificationKind.None, "non-magnetic webcam attach stays silent");
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.DeviceDisconnected, 2000, privacyOff: false, out n, "camera-A");
        AssertEqual(n, MagneticCameraNotificationKind.None, "disconnect stays silent");
        AssertEqual(s.Slot, MagneticCameraSlotState.Unknown, "USB disappearance never infers stored");

        // 2. Normal pull -> orient -> connect -> duplicate rotate -> flip -> brief disconnect/reconnect -> store.
        s = MagneticCameraState.Initial;
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.SlotRemoved, 1000, false, out n);
        AssertEqual(n, MagneticCameraNotificationKind.None, "slot removed waits for USB connection");
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.OrientationFacingUser, 1100, false, out n);
        AssertEqual(n, MagneticCameraNotificationKind.None, "orientation before USB waits for connection");
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.DeviceConnected, 1400, false, out n, "camera-A");
        AssertEqual(n, MagneticCameraNotificationKind.ConnectedFacingUser, "connect reports facing user");
        // Duplicate orientation inside debounce window suppressed.
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.OrientationFacingUser, 1600, false, out n);
        AssertEqual(n, MagneticCameraNotificationKind.None, "duplicate facing-user event suppressed");
        // Actual orientation flip notifies once.
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.OrientationFacingAway, 2000, false, out n);
        AssertEqual(n, MagneticCameraNotificationKind.OrientationFacingAway, "orientation change notifies once");
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.OrientationFacingAway, 2200, false, out n);
        AssertEqual(n, MagneticCameraNotificationKind.None, "repeated facing-away suppressed");
        // Brief USB bounce must not infer stored or spam Connected again.
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.DeviceDisconnected, 3000, false, out n, "camera-A");
        AssertEqual(n, MagneticCameraNotificationKind.None, "brief disconnect emits nothing");
        AssertEqual(s.Slot, MagneticCameraSlotState.Removed, "brief disconnect keeps slot removed");
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.DeviceConnected, 3500, false, out n, "camera-A");
        AssertEqual(n, MagneticCameraNotificationKind.None, "short reconnect suppressed");
        var paired = s;
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.DeviceConnected, 3600, false, out n, "camera-B");
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.DeviceDisconnected, 3700, false, out n, "camera-B");
        AssertEqual(s, paired, "a different camera cannot disconnect or replace a paired device");
        // F8 privacy off while connected warns without unmuting.
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.PrivacyChanged, 4000, true, out n);
        AssertEqual(n, MagneticCameraNotificationKind.PrivacyOff, "privacy off reminds user");
        Assert(s.IsPrivacyOff, "privacy flag stays preserved");
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.PrivacyChanged, 4100, true, out n);
        AssertEqual(n, MagneticCameraNotificationKind.None, "duplicate privacy-off suppressed");
        // Confirmed storage notifies once.
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.SlotStored, 5000, true, out n);
        AssertEqual(n, MagneticCameraNotificationKind.Stored, "confirmed storage notifies");
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.SlotStored, 5200, true, out n);
        AssertEqual(n, MagneticCameraNotificationKind.None, "duplicate storage suppressed");

        var stored = s;
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.DeviceConnected, 5300, true, out n, "camera-B");
        Assert(n == MagneticCameraNotificationKind.None && s == stored, "external USB does not open a stored slot");
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.SlotRemoved, 6000, false, out n);
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.DeviceConnected, 12000, false, out n, "camera-B");
        Assert(n == MagneticCameraNotificationKind.None && s.Connection != MagneticCameraConnectionState.Connected,
            "old magnetic event cannot authorize a later USB arrival");
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.OrientationFacingUser, 16000, false, out n);
        Assert(n == MagneticCameraNotificationKind.None && s.DevicePath is null, "unpaired USB evidence expires");

        s = MagneticCameraPolicy.Transition(MagneticCameraState.Initial, MagneticCameraEventKind.DeviceConnected,
            1000, false, out n, "camera-A");
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.DeviceConnected, 1100, false, out n, "camera-B");
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.SlotRemoved, 1200, false, out n);
        Assert(n == MagneticCameraNotificationKind.None && s.DevicePath is null, "ambiguous arrivals stay unpaired");

        // 3. Out-of-order: USB arrives before SlotRemoved while privacy is off.
        s = MagneticCameraState.Initial;
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.DeviceConnected, 1000, true, out n, "camera-A");
        AssertEqual(n, MagneticCameraNotificationKind.None, "no notification until magnetic clue observed");
        s = MagneticCameraPolicy.Transition(s, MagneticCameraEventKind.SlotRemoved, 1200, true, out n);
        AssertEqual(n, MagneticCameraNotificationKind.ConnectedPrivacyOff, "out-of-order attach reports connected with privacy off");
        Assert(MagneticCameraPolicy.NotificationText(n) is not null, "all emitted notifications have localized text");
    }

    private static void VerifyCameraMuteAvailability()
    {
        // absent ASvidDMFT rejects writes loudly.
        CameraMuteController.EnsureSupported(true);
        AssertThrows<PrivilegedCommandException>(() => CameraMuteController.EnsureSupported(false),
            "unsupported camera throws PrivilegedCommandException");
    }
}
