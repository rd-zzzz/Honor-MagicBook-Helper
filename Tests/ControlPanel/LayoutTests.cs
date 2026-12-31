namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static void VerifyNavPillMotion()
    {
        var startDown = Motion.ComputeNavPillSpan(10F, 30F, 90F, 110F, 0d);
        AssertEqual(startDown.Top, 10F, "downward pill starts at exact fromTop");
        AssertEqual(startDown.Bottom, 30F, "downward pill starts at exact fromBottom");

        var midDown = Motion.ComputeNavPillSpan(10F, 30F, 90F, 110F, 0.25d);
        AssertEqual(midDown.Bottom - midDown.Top > 20F, true, "downward pill stretches in flight");
        AssertEqual(midDown.Top >= 10F && midDown.Bottom <= 110F, true, "downward pill stays inside travel bounds");

        var endDown = Motion.ComputeNavPillSpan(10F, 30F, 90F, 110F, 1d);
        AssertEqual(endDown.Top, 90F, "downward pill ends at exact toTop");
        AssertEqual(endDown.Bottom, 110F, "downward pill ends at exact toBottom");

        var midUp = Motion.ComputeNavPillSpan(90F, 110F, 10F, 30F, 0.25d);
        AssertEqual(midUp.Bottom - midUp.Top > 20F, true, "upward pill stretches in flight");
        AssertEqual(midUp.Top >= 10F && midUp.Bottom <= 110F, true, "upward pill stays inside travel bounds");

        var endUp = Motion.ComputeNavPillSpan(90F, 110F, 10F, 30F, 1d);
        AssertEqual(endUp.Top, 10F, "upward pill ends at exact toTop");
        AssertEqual(endUp.Bottom, 30F, "upward pill ends at exact toBottom");

        var same = Motion.ComputeNavPillSpan(50F, 70F, 50F, 70F, 0.5d);
        AssertEqual(same.Top, 50F, "stationary pill keeps top");
        AssertEqual(same.Bottom, 70F, "stationary pill keeps bottom");

        // A nine-item rail at 225% used to grow a 46 px pill to nearly 600 px.
        var span = new Motion.NavPillSpan(62, 108);
        foreach (var to in new[] { 897F, 62F, 458F, 897F, 62F })
        {
            for (int ms = 0; ms <= Motion.NavIndicatorMilliseconds; ms++)
            {
                var sample = Motion.ComputeNavPillSpan(span.Top, span.Bottom, to, to + 46,
                    (double)ms / Motion.NavIndicatorMilliseconds);
                AssertEqual(sample.Bottom - sample.Top is >= 45.999F and <= 71.301F, true,
                    "long jumps and mid-flight reversals keep the pill compact");
                AssertEqual(sample.Top >= Math.Min(span.Top, to) && sample.Top <= Math.Max(span.Top, to)
                    && sample.Bottom >= Math.Min(span.Bottom, to + 46) && sample.Bottom <= Math.Max(span.Bottom, to + 46),
                    true, "neither edge overshoots on a reversal");
            }
            span = Motion.ComputeNavPillSpan(span.Top, span.Bottom, to, to + 46, 0.32d);
        }

        var clock = new Motion.NavClock();
        AssertEqual(clock.Advance(90), 0L, "a delayed first paint starts at the source");
        AssertEqual(clock.Advance(98), 8L, "the next frame advances normally");
        AssertEqual(clock.Advance(150), 8L + Motion.LateFrameMilliseconds, "late frames are bounded");
        AssertEqual(clock.Advance(90 + Motion.LimitMilliseconds), (long)Motion.NavIndicatorMilliseconds,
            "a stalled transition settles");
        clock = default;
        AssertEqual(clock.Advance(0), 0L, "a new run resets the clock");
        AssertEqual(clock.Advance(60), (long)Motion.LateFrameMilliseconds, "zero is a valid first timestamp");

        var cStart = Color.FromArgb(255, 20, 40, 60);
        var cEnd = Color.FromArgb(255, 120, 140, 160);
        AssertEqual(Motion.LerpColor(cStart, cEnd, -0.5d), cStart, "LerpColor clamps below 0");
        AssertEqual(Motion.LerpColor(cStart, cEnd, 1.5d), cEnd, "LerpColor clamps above 1");
        AssertEqual(Motion.LerpColor(cStart, cEnd, 0.5d), Color.FromArgb(255, 70, 90, 110), "LerpColor interpolates midpoint");
    }

    private static void VerifyNavSelectionFade()
    {
        using var button = new NavItem("Test", PanelIcon.Overview, iconOnly: true);
        button.Size = new Size(Metrics.Scale(button, Metrics.NavItemWidth), Metrics.Scale(button, Metrics.NavItemHeight));
        using var image = new Bitmap(button.Width, button.Height);
        int Background()
        {
            button.DrawToBitmap(image, button.ClientRectangle);
            return image.GetPixel(button.Width * 7 / 8, button.Height / 2).ToArgb();
        }

        button.Checked = true;
        AssertEqual(Background(), AppTheme.Sidebar.ToArgb(), "native check cannot reveal the next selection");
        button.BeginSelectionFade();
        button.SetSelectionProgress(true, 0.5);
        var half = Background();
        AssertEqual(half, Motion.LerpColor(AppTheme.Sidebar, AppTheme.Surface, 0.5).ToArgb(), "mid-fade fill");
        button.Checked = false;
        button.BeginSelectionFade();
        button.SetSelectionProgress(false, 0);
        AssertEqual(Background(), half, "redirect starts from the live fill");
        button.SetSelectionProgress(false, 0.5);
        AssertEqual(Background(), Motion.LerpColor(AppTheme.Sidebar, AppTheme.Surface, 0.25).ToArgb(),
            "a third selection fades earlier items out");
        button.SetSelectionProgress(false, 1);
        AssertEqual(Background(), AppTheme.Sidebar.ToArgb(), "idle endpoint");
        button.SetSelectionProgress(true, 1);
        AssertEqual(Background(), AppTheme.Surface.ToArgb(), "selected endpoint survives early native uncheck");
    }

    private static void VerifyPanelDensity()
    {
        AssertEqual(Metrics.ResolvePanelDensity(470), PanelDensity.Compact, "default floating height is compact");
        AssertEqual(Metrics.ResolvePanelDensity(690), PanelDensity.Standard, "default docked height is standard");
        AssertEqual(Metrics.ResolvePanelDensity(539), PanelDensity.Compact, "below compact threshold is compact");
        AssertEqual(Metrics.ResolvePanelDensity(564), PanelDensity.Standard, "at standard threshold is standard");
        AssertEqual(Metrics.ResolvePanelDensity(550, PanelDensity.Compact), PanelDensity.Compact,
            "hysteresis keeps compact inside deadband");
        AssertEqual(Metrics.ResolvePanelDensity(550, PanelDensity.Standard), PanelDensity.Standard,
            "hysteresis keeps standard inside deadband");
        AssertEqual(Metrics.ResolvePanelDensity(564, PanelDensity.Compact), PanelDensity.Standard,
            "crossing upper threshold switches to standard");
        AssertEqual(Metrics.ResolvePanelDensity(539, PanelDensity.Standard), PanelDensity.Compact,
            "crossing lower threshold switches to compact");
        AssertEqual(Metrics.ResolvePanelDensity(551), PanelDensity.Compact, "initial midpoint below half is compact");
        AssertEqual(Metrics.ResolvePanelDensity(552), PanelDensity.Standard, "initial midpoint at half is standard");
    }

    private static void VerifyAdaptiveTileGrid()
    {
        AssertEqual(OverviewTileLayout.ResolveColumnCount(0, 800), 1, "zero tiles use 1 column");
        AssertEqual(OverviewTileLayout.ResolveColumnCount(1, 800), 1, "single tile uses 1 column");
        AssertEqual(OverviewTileLayout.ResolveColumnCount(2, 626), 2, "two tiles on wide float use 2 columns");
        AssertEqual(OverviewTileLayout.ResolveColumnCount(4, 626), 2, "four tiles stay balanced in 2 columns");
        AssertEqual(OverviewTileLayout.ResolveColumnCount(6, 486), 2, "six tiles on 620pt docked panel stay 2 columns");
        AssertEqual(OverviewTileLayout.ResolveColumnCount(6, 626), 3, "six tiles on 760pt floating panel use 3x2");
        AssertEqual(OverviewTileLayout.ResolveColumnCount(7, 626), 3, "seven tiles on wide float use 3 columns");
        AssertEqual(OverviewTileLayout.ResolveColumnCount(8, 626), 3, "eight tiles on 760pt float cap at 3 columns");
        AssertEqual(OverviewTileLayout.ResolveColumnCount(8, 820), 4, "eight tiles on ultra-wide float use 4 columns");
        AssertEqual(OverviewTileLayout.ResolveColumnCount(6, 320), 1, "narrow width falls back to 1 column");

        // 3-column focus movement on 5 tiles: [0,1,2 / 3,4]
        AssertEqual(OverviewTileLayout.MoveFocusIndex(0, 5, 3, 0, -1), (int?)null, "left edge stops");
        AssertEqual(OverviewTileLayout.MoveFocusIndex(0, 5, 3, 0, 1), (int?)1, "right moves inside row");
        AssertEqual(OverviewTileLayout.MoveFocusIndex(2, 5, 3, 0, 1), (int?)null, "right edge of 3-col stops");
        AssertEqual(OverviewTileLayout.MoveFocusIndex(3, 5, 3, 0, -1), (int?)null, "row-2 left edge stops");
        AssertEqual(OverviewTileLayout.MoveFocusIndex(4, 5, 3, 0, 1), (int?)null, "last partial-row tile stops right");
        AssertEqual(OverviewTileLayout.MoveFocusIndex(1, 5, 3, 1, 0), (int?)4, "down moves by column count");
        AssertEqual(OverviewTileLayout.MoveFocusIndex(2, 5, 3, 1, 0), (int?)null, "down into empty slot stops");
        AssertEqual(OverviewTileLayout.MoveFocusIndex(4, 5, 3, -1, 0), (int?)1, "up moves by column count");

        // Insert edge destination rules
        AssertEqual(OverviewTileLayout.ComputeInsertDestination(1, 1, false), 1, "same tile left is no-op");
        AssertEqual(OverviewTileLayout.ComputeInsertDestination(1, 0, true), 1, "after previous tile is no-op");
        AssertEqual(OverviewTileLayout.ComputeInsertDestination(1, 2, false), 1, "before next tile is no-op");
        AssertEqual(OverviewTileLayout.ComputeInsertDestination(0, 2, false), 1, "drag 0 before 2 lands at 1");
        AssertEqual(OverviewTileLayout.ComputeInsertDestination(0, 2, true), 2, "drag 0 after 2 lands at 2");
        AssertEqual(OverviewTileLayout.ComputeInsertDestination(3, 1, false), 1, "drag 3 before 1 lands at 1");
        AssertEqual(OverviewTileLayout.ComputeInsertDestination(3, 1, true), 2, "drag 3 after 1 lands at 2");
    }

    private static void VerifyScalingAndBounds()
    {
        // DecodeDwmAccent preserves negative REG_DWORD without OverflowException.
        var negDwm = unchecked((int)0xFFD06B10);
        AssertEqual(NotificationOverlay.DecodeDwmAccent(negDwm), (int?)negDwm, "negative DWORD preserved");
        AssertEqual(NotificationOverlay.DecodeDwmAccent(0xFFD06B10u), (int?)negDwm, "uint DWORD preserved");
        AssertEqual(NotificationOverlay.DecodeDwmAccent(null), (int?)null, "null returns null");
        AssertEqual(NotificationOverlay.DecodeDwmAccent("bad"), (int?)null, "non-numeric returns null");

        // menu pixel font size scales proportionally.
        Assert(Math.Abs(NativePopupMenu.FontPixelSize(9.5F, 1.5F) - NativePopupMenu.FontPixelSize(9.5F, 1.0F) * 1.5F) < 0.01F,
            "menu font scales linearly with DPI");

        // browse tile layout clamps caption inside height even on mixed DPI.
        var (_, captionRect) = WallpaperPickerPopup.LayoutBrowseTile(width: 80, height: 45, iconSize: 20, gap: 4, captionHeight: 32);
        Assert(captionRect.Top >= 0 && captionRect.Bottom <= 45, "caption rect clamped within tile height");

        // ClampBoundsToWorkingArea raises to MinimumSize and re-clamps location inside screen.
        var raised = ControlPanelForm.ClampBoundsToWorkingArea(
            desired: new Rectangle(1800, 1000, 500, 350),
            minimumSize: new Size(900, 645),
            workingArea: new Rectangle(0, 0, 1920, 1040));
        AssertEqual(raised.Width, 900, "raised to min width");
        AssertEqual(raised.Height, 645, "raised to min height");
        Assert(raised.Right <= 1920 && raised.Bottom <= 1040, "pulled back inside working area");
    }

    private static void VerifyTitleScaling()
    {
        // title line height follows the target monitor scale instead of the static font DPI.
        var baseTitleHeight = ControlPanelForm.ResolveTitleLineHeight(AppTheme.TitleFont, 1f);
        var scaledTitleHeight = ControlPanelForm.ResolveTitleLineHeight(AppTheme.TitleFont, 2.25f);
        Assert(baseTitleHeight > 0, "base title line height is positive");
        Assert(scaledTitleHeight >= baseTitleHeight * 2, "title line height scales with target DPI");
        AssertEqual(ControlPanelForm.ResolveTitleLineHeight(AppTheme.TitleFont, 0.5f), baseTitleHeight,
            "title line height clamps scale below 1");
    }
}
