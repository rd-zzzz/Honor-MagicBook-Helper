using Gestures = HonorMagicBookHelper.TouchpadBrightnessService;
using VendorLink = HonorMagicBookHelper.TouchpadVendorLink;

namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static byte[] ZqcGestureReport() => [0x0E, 0xF0, 0x78, 0x80, 0x15, 0x08, 0x00, 0x00, 0x00];

    private static void VerifyReadOnlyTouchpads()
    {
        var vendor = new HidDeviceInfo("private-path", 123, 456, 0xff00, 1, 33, 33);
        var pad = vendor with { UsagePage = 13, Usage = 5, OutputReportLength = 0 };
        var known = vendor with { ProductId = 321, OutputReportLength = 9 };
        (ushort, ushort)[] allowed = [(123, 321)];
        var candidates = VendorLink.DescribeReadOnlyCandidates([known, vendor, pad, vendor], allowed);
        Assert(candidates.Length == 1 && candidates[0].Contains("Out=33")
            && !candidates[0].Contains(vendor.Path), "Unique sanitized candidate alongside known pad");
        Assert(VendorLink.IsControlDevice(known, allowed) && !VendorLink.IsControlDevice(vendor, allowed),
            "Discovery never authorizes a vendor write");
        Assert(VendorLink.DescribeReadOnlyCandidates([vendor, pad with { ProductId = 99 }], allowed).Length == 0,
            "Unrelated vendor collection excluded");
        Assert(VendorLink.DescribeReadOnlyCandidates([pad, vendor with { OutputReportLength = 2 }], allowed).Length == 0,
            "Short reports excluded");
        Assert(VendorLink.DescribeReadOnlyCandidates([vendor with { VendorId = 0x27C6, ProductId = 0x01E0 }], allowed).Length == 1,
            "Retain legacy diagnostic hint");
    }

    private static void VerifyDiscovery()
    {
        var parsed = VendorLink.ParseHardwareIds(
        [
            ("1006GoodixForcePad", @"HID\VID_27C6&PID_0F9A"),
            ("1007goodixforcepad_alt", @"HID\VID_35cc&PID_0104;HID\VID_27C6&PID_0F9A"),
            ("1008GoodixForcePad_pair", @"HID\VID_1234&REV_01;HID\PID_5678"),
            ("18GoodixFingerPrint", @"USB\VID_27C6&PID_6F94"),
            ("1009Touchpad", @"HID\VID_347D&PID_7853"),
            ("1010GoodixForcePad_zero", @"HID\VID_0000&PID_1234")
        ]);
        AssertEqual(parsed.Length, 2, "Only valid GoodixForcePad pairs extracted and deduplicated");
        AssertEqual(parsed[0], ((ushort)0x27C6, (ushort)0x0F9A), "First parsed VID/PID");
        AssertEqual(parsed[1], ((ushort)0x35CC, (ushort)0x0104), "Second parsed VID/PID");

        var merged = VendorLink.MergeCandidates(
            [((ushort)0x1111, (ushort)0x2222), ((ushort)0x27C6, (ushort)0x0F9A)],
            [((ushort)0x27C6, (ushort)0x0F9A), ((ushort)0x35CC, (ushort)0x0104)]);
        AssertEqual(merged.Length, 3, "MergeCandidates preserves order and deduplicates");
        AssertEqual(merged[0], ((ushort)0x1111, (ushort)0x2222), "Registry candidate stays ahead of fallback");

        Assert(VendorLink.SupportedDevices.Contains(((ushort)0x347D, (ushort)0x7853)),
            "2026 33-byte touchpad VID/PID is registered");
        Assert(VendorLink.IsForcePadReportLength(9), "9-byte report supports force-pad feel");
        Assert(!VendorLink.IsForcePadReportLength(0), "0-byte report does not support force-pad feel");
        Assert(!VendorLink.IsForcePadReportLength(33), "33-byte report hides force-pad feel");
        Assert(!VendorLink.UsesSetOutputReport(9), "9-byte report keeps WriteFile path");
        Assert(VendorLink.UsesSetOutputReport(33), "33-byte report uses HidD_SetOutputReport");

        // Live ZQC-P capture of 0E F0 00 response.
        var zqcpReport = ZqcGestureReport();
        var zqcpIds = VendorLink.DecodeSupportedGestureIds(zqcpReport);
        Assert(zqcpIds.SequenceEqual([3, 4, 5, 6, 15, 16, 18, 20, 27]), "ZQC-P 0xF0 bitmap decodes expected IDs");
        Assert(!VendorLink.IsGestureIdSupported(zqcpReport, 1), "ZQC-P gesture 1 unsupported");
        Assert(!VendorLink.IsGestureIdSupported(zqcpReport, 2), "ZQC-P gesture 2 unsupported");
        Assert(!VendorLink.IsGestureIdSupported(zqcpReport, 17), "ZQC-P gesture 17 unsupported");
        Assert(!VendorLink.IsGestureIdSupported(zqcpReport, 26), "ZQC-P gesture 26 unsupported");
        Assert(VendorLink.IsEdgeGestureSupported(zqcpReport, TouchpadEdgeGesture.Brightness), "ZQC-P brightness supported");
        Assert(VendorLink.IsEdgeGestureSupported(zqcpReport, TouchpadEdgeGesture.Volume), "ZQC-P volume supported");
        Assert(VendorLink.IsEdgeGestureSupported(zqcpReport, TouchpadEdgeGesture.ControlCenter), "ZQC-P control center supported");
        Assert(VendorLink.IsEdgeGestureSupported(zqcpReport, TouchpadEdgeGesture.WindowCorners), "ZQC-P window corners supported");

        byte[] cornersOnly = [0x0E, 0xF0, 0x00, 0x80, 0x00];
        Assert(!VendorLink.IsEdgeGestureSupported(cornersOnly, TouchpadEdgeGesture.Brightness), "Short bitmap hides brightness");
        Assert(!VendorLink.IsEdgeGestureSupported(cornersOnly, TouchpadEdgeGesture.Volume), "Short bitmap hides volume");
        Assert(!VendorLink.IsEdgeGestureSupported(cornersOnly, TouchpadEdgeGesture.ControlCenter), "Short bitmap hides control center");
        Assert(VendorLink.IsEdgeGestureSupported(cornersOnly, TouchpadEdgeGesture.WindowCorners), "Bit 15 enables window corners");
        Assert(!VendorLink.IsGestureIdSupported(cornersOnly, 24), "Out-of-bounds gesture ID rejected by maxBits");
        Assert(!VendorLink.IsGestureIdSupported([0x0E, 0x0E, 0xFF, 0xFF, 0xFF], 3), "Wrong subcommand 0x0E rejected");
        Assert(!VendorLink.IsGestureIdSupported([0x0E, 0xF0], 0), "Truncated 2-byte report rejected");
        Assert(!VendorLink.IsGestureIdSupported(zqcpReport, -1), "Negative gesture ID rejected");
        Assert(!VendorLink.TryStoreCapabilities([0x0E, 0x0E, 0xFF]), "TryStoreCapabilities rejects non-0xF0 report");
        byte[] allZeroCapabilities = [0x0E, 0xF0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00];
        Assert(!VendorLink.IsPlausibleCapabilityReport([0x0E, 0xF0, 0x00]), "3-byte 0xF0 echo rejected as implausible");
        Assert(!VendorLink.TryStoreCapabilities([0x0E, 0xF0, 0x00]), "3-byte 0xF0 echo is not stored");
        Assert(VendorLink.IsGestureSupported(TouchpadEdgeGesture.Brightness), "Rejected echo keeps gestures supported");
        Assert(!VendorLink.IsPlausibleCapabilityReport(allZeroCapabilities), "All-zero capability bitmap rejected");
        Assert(!VendorLink.TryStoreCapabilities(allZeroCapabilities), "All-zero capability bitmap is not stored");
        Assert(VendorLink.IsGestureSupported(TouchpadEdgeGesture.WindowCorners), "Rejected all-zero bitmap keeps gestures supported");
        Assert(VendorLink.IsPlausibleCapabilityReport(cornersOnly), "5-byte cornersOnly bitmap remains plausible");

        // A write that is retried with a fresh enumeration must not drop the bitmap: the
        // reader asks the firmware for it once per run, so it would stay missing until the
        // device changed and every gesture would be shown as supported in the meantime.
        Assert(VendorLink.TryStoreCapabilities(cornersOnly), "TryStoreCapabilities accepts a 0xF0 report");
        Assert(!VendorLink.IsGestureSupported(TouchpadEdgeGesture.Brightness), "Stored bitmap hides brightness");
        VendorLink.InvalidateDevicePath();
        Assert(!VendorLink.IsGestureSupported(TouchpadEdgeGesture.Brightness), "Write retry keeps the gesture capabilities");
        Assert(VendorLink.IsGestureSupported(TouchpadEdgeGesture.WindowCorners), "Write retry keeps supported gestures visible");
        VendorLink.InvalidateCache();
        Assert(VendorLink.IsGestureSupported(TouchpadEdgeGesture.Brightness), "HID device change drops the gesture capabilities");

        // A reply that was read before an invalidation or reader restart must not overwrite
        // the newer capability state.
        var staleGeneration = VendorLink.CapabilityGeneration;
        VendorLink.InvalidateCache();
        Assert(!VendorLink.TryStoreCapabilities(cornersOnly, staleGeneration), "Reply from before a cache invalidation is rejected");
        Assert(VendorLink.IsGestureSupported(TouchpadEdgeGesture.Brightness), "Stale reply does not gate gestures");
        var restartedGeneration = VendorLink.CapabilityGeneration;
        VendorLink.AdvanceCapabilityGeneration();
        Assert(!VendorLink.TryStoreCapabilities(cornersOnly, restartedGeneration), "Reply from before a reader restart is rejected");
        var currentGeneration = VendorLink.CapabilityGeneration;
        Assert(VendorLink.TryStoreCapabilities(cornersOnly, currentGeneration), "Current-generation capability reply is stored");
        Assert(!VendorLink.IsGestureSupported(TouchpadEdgeGesture.Brightness), "Current-generation bitmap gates gestures");
        VendorLink.InvalidateCache();
        Assert(VendorLink.IsGestureSupported(TouchpadEdgeGesture.Brightness), "Invalidation clears the current-generation bitmap");
    }

    private static void VerifyCornerActions()
    {
        // The corner close follows the official CloseWindowsOrder: tabbed browsers get
        // Ctrl+W (close the tab), the two video players get SC_CLOSE, everything else
        // WM_CLOSE.
        AssertEqual(WindowCornerActions.ClassifyCloseTarget("msedge"), CornerCloseAction.CloseTab, "Edge closes the tab");
        AssertEqual(WindowCornerActions.ClassifyCloseTarget("Chrome.EXE"), CornerCloseAction.CloseTab, "Chrome closes the tab (case/extension ignored)");
        AssertEqual(WindowCornerActions.ClassifyCloseTarget(@"C:\Program Files\GooBrowser.exe"), CornerCloseAction.CloseTab, "GooBrowser closes the tab");
        AssertEqual(WindowCornerActions.ClassifyCloseTarget("QQLive"), CornerCloseAction.SystemClose, "QQLive gets SC_CLOSE");
        AssertEqual(WindowCornerActions.ClassifyCloseTarget("QyClient.exe"), CornerCloseAction.SystemClose, "QyClient gets SC_CLOSE");
        AssertEqual(WindowCornerActions.ClassifyCloseTarget("firefox"), CornerCloseAction.CloseWindow, "Other apps close the window");
        AssertEqual(WindowCornerActions.ClassifyCloseTarget("explorer"), CornerCloseAction.CloseWindow, "Explorer closes the window");
        AssertEqual(WindowCornerActions.ClassifyCloseTarget(null), CornerCloseAction.CloseWindow, "Unknown name closes the window");

        AssertEqual(Gestures.ClassifyReport(0xF0, 0x78), Gestures.TouchpadReportKind.Capabilities, "0xF0 report classified as Capabilities");
        AssertEqual(Gestures.ClassifyReport(0x0E, 0x08), Gestures.TouchpadReportKind.TelemetryStatus, "0x0E status report classified as TelemetryStatus");
        AssertEqual(Gestures.ClassifyReport(0x08, 0x00), Gestures.TouchpadReportKind.TopLeftCorner, "0x08 0x00 classified as TopLeftCorner");
        AssertEqual(Gestures.ClassifyReport(0x09, 0x00), Gestures.TouchpadReportKind.TopRightCorner, "0x09 0x00 classified as TopRightCorner");
        AssertEqual(Gestures.ClassifyReport(0x0A, 0x03), Gestures.TouchpadReportKind.ControlCenter, "0x0A 0x03 classified as ControlCenter");
        AssertEqual(Gestures.ClassifyReport(0x03, 0x01), Gestures.TouchpadReportKind.BrightnessUp, "0x03 0x01 classified as BrightnessUp");
        AssertEqual(Gestures.ClassifyReport(0x03, 0x02), Gestures.TouchpadReportKind.BrightnessDown, "0x03 0x02 classified as BrightnessDown");
        AssertEqual(Gestures.ClassifyReport(0x04, 0x01), Gestures.TouchpadReportKind.VolumeUp, "0x04 0x01 classified as VolumeUp");
        AssertEqual(Gestures.ClassifyReport(0x04, 0x02), Gestures.TouchpadReportKind.VolumeDown, "0x04 0x02 classified as VolumeDown");
        AssertEqual(Gestures.ClassifyReport(0x04, 0x00), Gestures.TouchpadReportKind.Unknown, "0x04 0x00 stays Unknown");
        AssertEqual(Gestures.ClassifyReport(0x0A, 0x01), Gestures.TouchpadReportKind.Unknown, "0x0A 0x01 stays Unknown");

        // Repeat suppression is tracked per report type, so an interleaved volume or
        // Control Center report cannot let a duplicate brightness report through.
        var repeatState = new Dictionary<byte, (byte Direction, long Time)>();
        Assert(!Gestures.IsRepeatReport(repeatState, 0x03, 0x01, 1_000, 150), "First brightness report accepted");
        Assert(Gestures.IsRepeatReport(repeatState, 0x03, 0x01, 1_100, 150), "Repeated brightness within 150 ms suppressed");
        Assert(!Gestures.IsRepeatReport(repeatState, 0x04, 0x01, 1_110, 150), "Interleaved volume report accepted");
        Assert(Gestures.IsRepeatReport(repeatState, 0x03, 0x01, 1_120, 150), "Brightness repeat stays suppressed after interleaved volume report");
        Assert(!Gestures.IsRepeatReport(repeatState, 0x03, 0x02, 1_130, 150), "Opposite brightness direction accepted");
        Assert(!Gestures.IsRepeatReport(repeatState, 0x0A, 0x03, 1_140, 150), "First Control Center report accepted");
        Assert(!Gestures.IsRepeatReport(repeatState, 0x03, 0x01, 1_150, 150), "Interleaved brightness direction accepted");
        Assert(Gestures.IsRepeatReport(repeatState, 0x0A, 0x03, 1_160, 150), "Control Center repeat stays suppressed after interleaved brightness");
        Assert(Gestures.IsRepeatReport(repeatState, 0x03, 0x01, 1_290, 150), "Brightness repeat within window stays suppressed");
        Assert(!Gestures.IsRepeatReport(repeatState, 0x03, 0x01, 1_301, 150), "Brightness after suppression window accepted");

        // Runtime handlers require both the stored switch and the capability bitmap.
        Assert(!TouchpadGesturesController.ShouldHandleGesture(false, true), "Disabled gesture is inactive even when supported");
        Assert(!TouchpadGesturesController.ShouldHandleGesture(true, false), "Unsupported gesture is inactive even when enabled");
        Assert(TouchpadGesturesController.ShouldHandleGesture(true, true), "Enabled supported gesture is active");
        Assert(!TouchpadGesturesController.ShouldHandleGesture(false, false), "Disabled unsupported gesture is inactive");

        var plainCtrlW = WindowCornerActions.BuildCtrlWInputs(false, false, false, false, false, false, false, false);
        AssertEqual(plainCtrlW.Length, 4, "Plain Ctrl+W sends 4 events");
        AssertEqual(plainCtrlW[0].Union.Ki.WVk, NativeMethods.VkControl, "Ctrl down first");
        AssertEqual(plainCtrlW[0].Union.Ki.DwFlags, 0u, "Ctrl pressed");
        AssertEqual(plainCtrlW[1].Union.Ki.WVk, NativeMethods.VkW, "W down second");
        AssertEqual(plainCtrlW[2].Union.Ki.DwFlags, NativeMethods.KeyEventFKeyUp, "W released third");
        AssertEqual(plainCtrlW[3].Union.Ki.DwFlags, NativeMethods.KeyEventFKeyUp, "Ctrl released fourth");

        var modCtrlW = WindowCornerActions.BuildCtrlWInputs(true, false, false, true, false, false, false, false);
        AssertEqual(modCtrlW.Length, 6, "Held LShift and RAlt emit 2 leading key-up events");
        AssertEqual(modCtrlW[0].Union.Ki.WVk, NativeMethods.VkLShift, "LShift released first");
        AssertEqual(modCtrlW[0].Union.Ki.DwFlags, NativeMethods.KeyEventFKeyUp, "LShift is key-up");
        AssertEqual(modCtrlW[1].Union.Ki.WVk, NativeMethods.VkRMenu, "RAlt released second");
        AssertEqual(modCtrlW[1].Union.Ki.DwFlags, NativeMethods.KeyEventFKeyUp, "RAlt is key-up");
        AssertEqual(modCtrlW[2].Union.Ki.WVk, NativeMethods.VkControl, "Ctrl down follows modifier releases");
        AssertEqual(modCtrlW[5].Union.Ki.WVk, NativeMethods.VkControl, "No trailing modifier re-press after Ctrl up");

        var heldCtrlW = WindowCornerActions.BuildCtrlWInputs(false, false, false, false, true, false, false, false);
        AssertEqual(heldCtrlW.Length, 2, "Held left Ctrl injects only W down/up");
        AssertEqual(heldCtrlW[0].Union.Ki.WVk, NativeMethods.VkW, "W down first when Ctrl held");
        AssertEqual(heldCtrlW[0].Union.Ki.DwFlags, 0u, "W pressed when Ctrl held");
        AssertEqual(heldCtrlW[1].Union.Ki.WVk, NativeMethods.VkW, "W up second when Ctrl held");
        AssertEqual(heldCtrlW[1].Union.Ki.DwFlags, NativeMethods.KeyEventFKeyUp, "W released when Ctrl held");
        var heldRightCtrlW = WindowCornerActions.BuildCtrlWInputs(false, false, false, false, false, true, false, false);
        AssertEqual(heldRightCtrlW.Length, 2, "Held right Ctrl also omits Ctrl injection");
        var heldCtrlShiftW = WindowCornerActions.BuildCtrlWInputs(true, false, false, false, true, false, false, false);
        AssertEqual(heldCtrlShiftW.Length, 3, "Held Ctrl still releases held Shift before W down/up");
        AssertEqual(heldCtrlShiftW[0].Union.Ki.WVk, NativeMethods.VkLShift, "Shift released first when Ctrl held");
        AssertEqual(heldCtrlShiftW[1].Union.Ki.WVk, NativeMethods.VkW, "W down after Shift release");
        AssertEqual(heldCtrlShiftW[2].Union.Ki.DwFlags, NativeMethods.KeyEventFKeyUp, "W released after Shift release");
        var heldWinW = WindowCornerActions.BuildCtrlWInputs(false, false, false, false, false, false, true, false);
        AssertEqual(heldWinW.Length, 0, "Held left Win skips Ctrl+W");
        var heldWinRightW = WindowCornerActions.BuildCtrlWInputs(true, false, false, false, true, false, false, true);
        AssertEqual(heldWinRightW.Length, 0, "Held right Win skips Ctrl+W even with other modifiers");
    }

    private static void VerifyCapabilityChanges()
    {
        // Storing a bitmap raises the change event the control panel listens to; a rejected
        // report must not.
        var capabilityNotifications = 0;
        Action capabilityHandler = () => capabilityNotifications++;
        VendorLink.CapabilitiesChanged += capabilityHandler;
        try
        {
            Assert(!VendorLink.TryStoreCapabilities([0x0E, 0x0E, 0xFF]), "Non-0xF0 report still rejected");
            AssertEqual(capabilityNotifications, 0, "Rejected report does not raise CapabilitiesChanged");
            Assert(VendorLink.TryStoreCapabilities(ZqcGestureReport()), "0xF0 report stored");
            AssertEqual(capabilityNotifications, 1, "Stored bitmap raises CapabilitiesChanged");
            VendorLink.InvalidateCache();
            AssertEqual(capabilityNotifications, 2, "Clearing a stored bitmap raises CapabilitiesChanged");
            Assert(VendorLink.IsGestureSupported(TouchpadEdgeGesture.Brightness), "InvalidateCache drops the stored bitmap");
            VendorLink.InvalidateCache();
            AssertEqual(capabilityNotifications, 2, "InvalidateCache without a stored bitmap does not raise CapabilitiesChanged");
        }
        finally
        {
            VendorLink.CapabilitiesChanged -= capabilityHandler;
            VendorLink.InvalidateCache();
        }
    }

    private static void VerifyDevicePaths()
    {
        AssertEqual(
            Gestures.ExtractDeviceIdPrefix(@"\\?\HID#TOPS010&COL07#5&1234abcd&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}"),
            "TOPS010&COL07",
            "I2C HID interface path extracts hardware ID segment");
        Gestures.RememberDeviceIds([@"\\?\HID#TOPS010&COL07#5&1234abcd&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}"]);
        Assert(
            Gestures.IsSupportedDevicePath(@"\\?\HID#TOPS010&COL07#5&9999&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}"),
            "I2C touchpad without VID/PID matches remembered device ID");
        Assert(
            !Gestures.IsSupportedDevicePath(@"\\?\HID#TOPS0100&COL07#5&9999&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}"),
            "Prefix match is exact and does not accept unrelated device ID");
        // cold-plug I2C touchpad path is accepted and remembered when present in live enumeration.
        var learned = new List<string>();
        var i2cPath = @"\\?\HID#TOPS010&COL07#5&12345678&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}";
        var foreignPath = @"\\?\HID#OTHERDEV&COL01#5&12345678&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}";
        var matched = Gestures.IsSupportedDevicePath(
            i2cPath,
            [(0x27C6, 0x0F9A)],
            Array.Empty<string>(),
            () => [i2cPath],
            paths => learned.AddRange(paths));
        Assert(matched && learned.Count == 1, "cold-plug I2C touchpad matched and remembered");
        var foreignMatched = Gestures.IsSupportedDevicePath(
            foreignPath,
            [(0x27C6, 0x0F9A)],
            Array.Empty<string>(),
            () => [i2cPath]);
        Assert(!foreignMatched, "foreign I2C device remains rejected");
    }
}
