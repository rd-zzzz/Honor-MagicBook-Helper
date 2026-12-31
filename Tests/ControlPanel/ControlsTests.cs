namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static void VerifyPageShortcuts()
    {
        Assert(ControlPanelForm.TryResolvePageShortcut(Keys.Control | Keys.Tab, 0, 9, out var next), "Ctrl+Tab should resolve");
        AssertEqual(next, 1, "Ctrl+Tab from 0");
        Assert(ControlPanelForm.TryResolvePageShortcut(Keys.Control | Keys.Tab, 8, 9, out var wrapForward), "Ctrl+Tab wrap");
        AssertEqual(wrapForward, 0, "Ctrl+Tab wrap to 0");
        Assert(ControlPanelForm.TryResolvePageShortcut(Keys.Control | Keys.Shift | Keys.Tab, 0, 9, out var wrapBack), "Ctrl+Shift+Tab wrap");
        AssertEqual(wrapBack, 8, "Ctrl+Shift+Tab wrap to 8");
        Assert(ControlPanelForm.TryResolvePageShortcut(Keys.Alt | Keys.D3, 0, 9, out var alt3), "Alt+3");
        AssertEqual(alt3, 2, "Alt+3 maps to index 2");
        Assert(ControlPanelForm.TryResolvePageShortcut(Keys.Control | Keys.NumPad5, 0, 9, out var ctrlPad5), "Ctrl+NumPad5");
        AssertEqual(ctrlPad5, 4, "Ctrl+NumPad5 maps to index 4");
        Assert(!ControlPanelForm.TryResolvePageShortcut(Keys.Alt | Keys.D9, 0, 8, out _), "Out-of-range page index must not match");
        Assert(!ControlPanelForm.TryResolvePageShortcut(Keys.Control | Keys.Tab, 0, 0, out _), "Zero pages must not match");
        Assert(!ControlPanelForm.TryResolvePageShortcut(Keys.Control | Keys.Shift | Keys.D2, 0, 9, out _), "Ctrl+Shift+digit is not bound");

        Assert(ControlPanelForm.CanRunPendingReopen(disposed: false, hiding: false, closeAllowed: false, visible: true),
            "Pending rebuild reopens a visible live panel");
        Assert(!ControlPanelForm.CanRunPendingReopen(disposed: true, hiding: false, closeAllowed: false, visible: true),
            "Pending rebuild skips a disposed panel");
        Assert(!ControlPanelForm.CanRunPendingReopen(disposed: false, hiding: true, closeAllowed: false, visible: true),
            "Pending rebuild skips a panel sliding out");
        Assert(!ControlPanelForm.CanRunPendingReopen(disposed: false, hiding: false, closeAllowed: true, visible: true),
            "Pending rebuild skips a panel already closing");
        Assert(!ControlPanelForm.CanRunPendingReopen(disposed: false, hiding: false, closeAllowed: false, visible: false),
            "Pending rebuild skips a hidden panel");
    }

    private static void VerifyControlAccessibility()
    {
        using var slider = new FlatSlider { AccessibleName = "External Display", Value = 65 };
        AssertEqual(slider.AccessibilityObject.Role, AccessibleRole.Slider, "FlatSlider role");
        AssertEqual(slider.AccessibilityObject.Value, "65%", "FlatSlider initial value");
        slider.Value = 150;
        AssertEqual(slider.Value, 100, "FlatSlider clamp max");
        AssertEqual(slider.AccessibilityObject.Value, "100%", "FlatSlider clamped accessible value");

        using var stepper = new HourStepper { Caption = "Turn on at", Value = 8 };
        AssertEqual(stepper.AccessibilityObject.Role, AccessibleRole.SpinButton, "HourStepper role");
        AssertEqual(stepper.AccessibilityObject.Value, "08:00", "HourStepper value");
        AssertEqual(stepper.AccessibleName, "Turn on at", "HourStepper caption AccessibleName");

        using var scrollHost = new Form { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-20000, -20000), Size = new Size(300, 200) };
        var panel = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        panel.Controls.Add(new Panel { Location = new Point(0, 0), Size = new Size(200, 600) });
        scrollHost.Controls.Add(panel);
        scrollHost.Show();
        panel.PerformLayout();
        panel.AutoScrollPosition = new Point(0, 180);
        AssertEqual(-panel.AutoScrollPosition.Y, 180, "Scroll offset applied cleanly");
        scrollHost.Close();
    }

    private static void VerifySensorHint()
    {
        // A fresh snapshot outranks everything: the title row carries no sentence at all.
        AssertEqual(OverviewPage.ResolveSensorHint(true, false, false), SensorHint.Values,
            "Values without a bound task still show the readings");
        AssertEqual(OverviewPage.ResolveSensorHint(true, true, null), SensorHint.Values,
            "A snapshot wins over a read that is still running");

        // A read under way outranks the missing binding it would otherwise hide.
        AssertEqual(OverviewPage.ResolveSensorHint(false, true, false), SensorHint.Reading,
            "Reading outranks a known missing binding");

        // The actionable reason is only named when the inspection actually answered no.
        AssertEqual(OverviewPage.ResolveSensorHint(false, false, false), SensorHint.NotAuthorized,
            "An unbound task offers the binding link");
        AssertEqual(OverviewPage.ResolveSensorHint(false, false, true), SensorHint.Stale,
            "A bound task with no readings stays a stale reading");
        AssertEqual(OverviewPage.ResolveSensorHint(false, false, null), SensorHint.Stale,
            "An unanswered inspection is not an accusation");
    }

    private static void VerifyShouldSaveBounds()
    {
        var original = new Rectangle(120, 80, 760, 470);
        var moved = new Rectangle(240, 120, 760, 470);
        var resized = new Rectangle(120, 80, 820, 520);

        Assert(ControlPanelForm.ShouldSaveBounds(false, FormWindowState.Normal, original, null),
            "Normal floating close saves bounds");
        Assert(!ControlPanelForm.ShouldSaveBounds(true, FormWindowState.Normal, original, null),
            "Docked panel never overwrites floating bounds");
        Assert(!ControlPanelForm.ShouldSaveBounds(false, FormWindowState.Minimized, original, null),
            "Minimized floating panel skips saving bounds");
        Assert(!ControlPanelForm.ShouldSaveBounds(false, FormWindowState.Maximized, original, null),
            "Maximized floating panel skips saving bounds");
        Assert(!ControlPanelForm.ShouldSaveBounds(false, FormWindowState.Normal, original, original),
            "Unchanged floating panel after reset skips saving bounds");
        Assert(ControlPanelForm.ShouldSaveBounds(false, FormWindowState.Normal, moved, original),
            "Moved floating panel after reset saves new bounds");
        Assert(ControlPanelForm.ShouldSaveBounds(false, FormWindowState.Normal, resized, original),
            "Resized floating panel after reset saves new bounds");

        var defaultBounds = ControlPanelForm.DefaultFloatingBounds(new Rectangle(0, 0, 3120, 1972), 2.25f);
        AssertEqual(defaultBounds, new Rectangle(1383, 887, 1710, 1058),
            "Default floating bounds sit at bottom-right at 225% DPI");

        var smallBounds = ControlPanelForm.DefaultFloatingBounds(new Rectangle(0, 0, 800, 600), 1.5f);
        AssertEqual(smallBounds.Width, 800 - (int)Math.Round(Metrics.WorkAreaMargin * 1.5f),
            "Small working area clamps default floating width");

        var centeredDock = ControlPanelForm.DockBounds(
            new Rectangle(100, 0, 1920, 1032), new Size(620, 690), bottomMargin: 12, sideMargin: 0,
            ControlPanelPlacement.Docked);
        AssertEqual(centeredDock, new Rectangle(750, 330, 620, 690),
            "Centered dock bounds sit horizontally centred above the taskbar");

        var leftDock = ControlPanelForm.DockBounds(
            new Rectangle(100, 0, 1920, 1032), new Size(620, 690), bottomMargin: 12, sideMargin: 12,
            ControlPanelPlacement.DockedLeft);
        AssertEqual(leftDock, new Rectangle(112, 330, 620, 690),
            "Left dock bounds align to the working area left edge with matching bottom and side gaps");
    }
}
