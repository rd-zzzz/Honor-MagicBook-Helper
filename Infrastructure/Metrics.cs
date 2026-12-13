namespace HonorMagicBookHelper;

/// <summary>
/// The layout constants of both windows, in design points at 96 dpi.
///
/// Before this class every distance was a literal next to the code that used it:
/// <c>Owner.Scale(8)</c> appeared ten times across seven files, once as the gap between
/// cards and once as the gap between two choice buttons, and changing either meant
/// reading all of them to find out which was which.
///
/// Two kinds of constant live here, and the difference matters when a value is changed:
///
/// <list type="bullet">
/// <item><b>Role constants</b> (<see cref="CardPaddingX"/>, <see cref="SectionGap"/>,
/// <see cref="RowHeight"/>, <see cref="IconInline"/>…) name a place in the layout. They
/// are what a design change touches, and they are deliberately separate even where the
/// numbers coincide: the card's inner padding and the gap below a section header are
/// both 12 points today and will not stay equal.</item>
/// <item><b>The ramp</b> (<see cref="Space2"/>…<see cref="Space18"/>) is for the micro
/// distances that have no role of their own - a label nudged down by two points, a
/// hairline with one point above it. Naming those by role would be a guess.</item>
/// </list>
///
/// The values are design points, not pixels: every call site still multiplies by the
/// screen scale. <see cref="Scale(Control, int)"/> is the one place that multiplication
/// is written for controls; the two windows keep their own factor because it is captured
/// from the monitor the window opened on, which is not the same as the control's own
/// <see cref="Control.DeviceDpi"/> when the two windows are on different monitors.
/// </summary>
internal static class Metrics
{
    // ---- Generic ramp ---------------------------------------------------------
    // Micro distances with no role of their own. Kept as a ramp rather than named by
    // role: "the two points under this label" is not a layout concept. New code uses
    // multiples of four, and Space2 for a nudge the size of a hairline; Space3, Space6,
    // Space10, Space14 and Space18 are frozen - a new use of one of them is a value that
    // should have been a role constant.
    internal const int Space1 = 1;
    internal const int Space2 = 2;
    internal const int Space3 = 3;
    internal const int Space4 = 4;
    internal const int Space6 = 6;
    internal const int Space8 = 8;
    internal const int Space10 = 10;
    internal const int Space12 = 12;
    internal const int Space14 = 14;
    internal const int Space16 = 16;
    internal const int Space18 = 18;

    // ---- Page -----------------------------------------------------------------
    internal const int PagePaddingX = 16;
    internal const int PagePaddingY = 10;
    internal const int HeaderGap = 12;
    internal const int SectionGap = 8;
    /// <summary>
    /// Space kept free on the right of a page for the scroll bar. A page reserves it in its
    /// padding while the bar is hidden and gives it back when the bar appears, so the cards
    /// keep one width whether the page scrolls or not.
    /// </summary>
    internal const int ScrollBarGutter = 17;

    // ---- Card -----------------------------------------------------------------
    internal const int CardPaddingX = 12;
    internal const int CardPaddingY = 8;

    // ---- Shapes ---------------------------------------------------------------
    /// <summary>
    /// Corner radius of every rounded control: buttons, the stepper and the navigation
    /// entries. Cards stay square; the notification card has a larger radius of its own.
    /// </summary>
    internal const int Radius = 4;
    /// <summary>Inset of the keyboard focus rectangle, the same in every control that draws one.</summary>
    internal const int FocusInset = 2;

    // ---- Rows and controls ----------------------------------------------------
    internal const int RowHeight = 36;
    internal const int RowHeightWithSub = 56;
    internal const int SwitchRowHeight = 24;
    internal const int ChoiceDefaultWidth = 96;
    internal const int ChoiceGap = 8;
    /// <summary>
    /// Caption column of a labelled choice row. Wide enough for the longest caption the
    /// panel has ("Чувствительность нажатия", 167 points at the 9.5 body size); a narrower
    /// column clipped it, because the caption label has no ellipsis.
    /// </summary>
    internal const int LabeledCaptionWidth = 176;
    // Wide enough for "Fn+R" and "YOYO": the function-key rows line up on one column, so
    // the caption width cannot follow the text of each row.
    internal const int HotkeyCaptionWidth = 64;
    internal const int ActionButtonHeight = 36;
    internal const int ActionButtonGap = 8;
    /// <summary>The narrowest an action button may become, so a short caption still reads as a button.</summary>
    internal const int ActionButtonMinWidth = 150;
    /// <summary>Width of an action button whose row does not compute one with ActionButtonWidth.</summary>
    internal const int ActionButtonDefaultWidth = 180;
    internal const int HourStepperWidth = 104;
    internal const int HourStepperHeight = 28;
    internal const int HourStepperButtonWidth = 26;
    internal const int SwitchTrackWidth = 34;
    internal const int SwitchTrackHeight = 18;
    internal const int SwitchKnobSize = 12;
    internal const int StatusBadgeSize = 10;
    internal const int StatusBadgeGap = 6;
    internal const int InfoRowBarWidth = 3;
    /// <summary>Gap between the "from" and "to" halves of a two-time row.</summary>
    internal const int TimeFieldsGap = 28;
    internal const int SpacerHeight = 10;

    // ---- Icons ----------------------------------------------------------------
    internal const int IconInline = 16;
    internal const int IconRail = 24;
    internal const int IconTile = 18;
    internal const int IconGap = 6;
    /// <summary>Icon size of a navigation entry that carries a caption next to it.</summary>
    internal const int IconNavLabelled = 20;

    // ---- Navigation rail ------------------------------------------------------
    internal const int RailWidth = 60;
    internal const int NavItemWidth = 48;
    internal const int NavItemHeight = 40;
    /// <summary>The shortest a rail entry may become when the window is not tall enough for all of them.</summary>
    internal const int NavItemMinHeight = 32;
    internal const int NavItemGap = 2;
    internal const int NavRailPadding = 6;
    internal const int NavSeparatorWidth = 36;
    internal const int NavSeparatorGap = 11;
    internal const int NavAccentBarWidth = 3;
    internal const int NavAccentBarInsetX = 6;
    internal const int NavAccentBarInsetY = 10;

    // ---- Windows --------------------------------------------------------------
    // The centered panel is the Start-menu shape: a narrow column, centred against the bottom
    // edge. Its pages are read top to bottom, and the column shows more of a long page before
    // the scroll bar appears.
    internal const int PanelWidth = 620;
    internal const int PanelHeight = 690;
    // A floating window is a work surface and keeps the wide layout. It can be resized, and
    // the size is remembered.
    internal const int FloatingPanelWidth = 760;
    internal const int FloatingPanelHeight = 470;
    internal const int PanelMinWidth = 600;
    // The rail holds nine entries at 40 points plus their gaps, the group separator and the
    // rail padding. FitRail shrinks the entries down to NavItemMinHeight when the window is
    // shorter, which is what lets the 470-point floating window show every icon.
    internal const int PanelMinHeight = 430;
    internal const int PanelMargin = 12;
    internal const int WorkAreaMargin = 24;
    internal const int FooterHeight = 26;
    internal const int FooterUpdateWidth = 200;
    internal const int FooterPinWidth = 34;

    // ---- Overview tiles -------------------------------------------------------
    internal const int TilePaddingX = 14;
    internal const int TilePaddingTop = 12;
    internal const int TilePaddingBottom = 14;
    internal const int TileMeterGap = 10;
    internal const int TileMeterHeight = 4;
    internal const int TileMeterSegmentGap = 3;
    internal const int TileSeparatorInset = 10;
    internal const int SensorGap = 8;

    // ---- Charge range bar -----------------------------------------------------
    internal const int RangeBarTopPadding = 10;
    internal const int RangeBarTrackHeight = 6;
    internal const int RangeBarBottomInset = 5;
    internal const int RangeBarTrackRadius = 2;
    internal const int RangeBarTickLength = 3;
    internal const int RangeBarMarkerHalfWidth = 4;
    internal const int RangeBarMarkerHeight = 5;
    internal const int RangeBarMarkerGap = 2;
    internal const int RangeBarMarkerStroke = 2;
    internal const int RangeBarLabelGap = 4;

    // ---- Result box (HONOR services page) --------------------------------------
    internal const int ResultBoxExtraHeight = 24;
    internal const int ResultBoxMarginTop = 6;
    internal const int ResultBoxMarginBottom = 2;
    internal const int ResultBoxPaddingX = 12;
    internal const int ResultBoxPaddingY = 8;

    // ---- Notification card -----------------------------------------------------
    internal const int NotificationMaxWidth = 460;
    internal const int NotificationInitialHeight = 56;
    internal const int NotificationPadding = 22;
    internal const int NotificationIconGap = 10;
    internal const int NotificationRadius = 12;

    // ---- Layout floors --------------------------------------------------------
    // The narrowest a container will squeeze a child to before it stops shrinking.
    internal const int MinChildWidth = 80;
    internal const int MinDescriptionWidth = 120;
    internal const int MinStackWidth = 240;
    internal const int MinLabelWidth = 40;

    /// <summary>
    /// Design points to physical pixels of the control's own monitor. This replaces the
    /// identical private helper that ten controls used to carry; the rounding is the same,
    /// so nothing moves.
    /// </summary>
    internal static int Scale(Control control, int value)
        => (int)Math.Round(value * control.DeviceDpi / 96F);
}
