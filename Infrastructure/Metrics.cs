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
internal enum PanelDensity
{
    Standard,
    Compact
}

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
    /// <summary>Page top inset below the fixed right-side title/action bar.</summary>
    internal const int PagePaddingTop = 0;
    internal const int PagePaddingTopCompact = 0;
    internal const int PagePaddingBottom = 10;
    internal const int HeaderGap = 16;
    internal const int HeaderGapCompact = 8;
    internal const int SectionGap = 12;
    internal const int SectionGapCompact = 8;
    /// <summary>
    /// Space kept free on the right of a page for the scroll bar. A page reserves it in its
    /// padding while the bar is hidden and gives it back when the bar appears, so the cards
    /// keep one width whether the page scrolls or not.
    /// </summary>
    internal const int ScrollBarGutter = 17;

    // ---- Card -----------------------------------------------------------------
    internal const int CardPaddingX = 12;
    internal const int CardPaddingY = 12;
    internal const int CardPaddingYCompact = 8;
    /// <summary>
    /// Where the text of a card starts when an icon stands in front of it. Icons sit at the
    /// card's own left edge; every caption, value and tile title begins here, so a card has
    /// one left edge for text instead of one per kind of row.
    /// </summary>
    internal const int CardTextLeft = 24;

    // ---- Shapes ---------------------------------------------------------------
    /// <summary>
    /// Corner radius of inline controls: buttons, the stepper and the navigation entries.
    /// </summary>
    internal const int Radius = 4;
    /// <summary>Corner radius of control-panel section cards, matching notification cards.</summary>
    internal const int CardRadius = 8;
    /// <summary>
    /// The radius of a picture rather than of a control: a thumbnail in a row or a tile of the
    /// wallpaper picker, where the full control radius would round away a quarter of the image.
    /// </summary>
    internal const int RadiusSmall = 2;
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
    internal const int SliderHeight = 28;
    internal const int SliderTrackHeight = 4;
    internal const int SliderTrackRadius = 2;
    internal const int SliderThumbSize = 12;
    internal const int SliderThumbMargin = 8;
    internal const int SliderValueWidth = 44;
    internal const int StatusBadgeSize = 10;
    internal const int StatusBadgeGap = 6;
    internal const int InfoRowBarWidth = 3;

    // ---- Icons ----------------------------------------------------------------
    internal const int IconInline = 16;
    internal const int IconRail = 24;
    internal const int IconTile = 18;
    internal const int IconGap = 6;
    /// <summary>Icon size of a navigation entry that carries a caption next to it.</summary>
    internal const int IconNavLabelled = 20;

    // ---- Wallpaper picker -----------------------------------------------------
    /// <summary>
    /// A picture in front of a picker label: 16:9 at the height of the row, small enough that
    /// the file name still fits beside it.
    /// </summary>
    internal const int WallpaperPreviewWidth = 40;
    /// <summary>A tile of the wallpaper picker: the size Windows uses for the same row.</summary>
    internal const int WallpaperTileWidth = 80;
    internal const int WallpaperTileHeight = 45;
    internal const int WallpaperTileGap = 8;
    internal const int WallpaperPopupPadding = 12;
    /// <summary>Gap between the row that opened the picker and the picker itself.</summary>
    internal const int WallpaperPopupOffset = 4;

    // ---- Navigation rail ------------------------------------------------------
    internal const int RailWidth = 60;
    internal const int NavItemWidth = 48;
    internal const int NavItemHeight = 40;
    /// <summary>The shortest a rail entry may become when the window is not tall enough for all of them.</summary>
    internal const int NavItemMinHeight = 32;
    internal const int NavItemGap = 2;
    internal const int NavRailPadding = 6;
    /// <summary>Top inset of the first rail icon; separate so icon x positions stay on the 60 pt rail grid.</summary>
    internal const int NavRailPaddingTop = 16;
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
    /// <summary>Gap kept between the bottom edge of a docked panel and the top of the taskbar, matching the Windows 11 Start menu.</summary>
    internal const int DockBottomMargin = 12;
    /// <summary>Gap kept between the left edge of a left-docked panel and the screen edge, matching the Windows 11 Start menu.</summary>
    internal const int DockSideMargin = 12;
    internal const int WorkAreaMargin = 24;
    // Compact window-action cluster floating in the top-right corner of the frameless panel:
    // the available update link, always-on-top pin and close button, without reserving a
    // full-width empty strip above the sidebar and page header.
    // Right-side fixed title/action bar above the scrollable page host (the rail keeps
    // running from y = 0). Pin/close stay anchored at y = TopBarPadding..TopBarHeight, while
    // the page title lines up with the top edge of the first sidebar item.
    internal const int TopBarHeight = 32;
    internal const int TopBarActionHeight = 24;
    internal const int TopBarPadding = 8;
    /// <summary>Midpoint (design points) of CJK glyphs inside the Segoe UI Bold 16 pt box (minY=4, maxY=26).</summary>
    internal const int TitleInkCenterOffset = 15;
    /// <summary>Bottom spacing under the fixed page title before the first card.</summary>
    internal const int TopBarTitleBottom = 16;
    internal const int TopBarTitleBottomCompact = 12;
    // Client-height thresholds (design points) for automatic compact/standard panel density.
    // Hysteresis prevents rapid flipping while dragging a floating window across the boundary.
    internal const int CompactHeightThreshold = 540;
    internal const int StandardHeightThreshold = 564;
    /// <summary>Blank run that keeps the window-action items apart; a Margin would be ignored on a docked control.</summary>
    internal const int TopBarItemGap = 4;
    /// <summary>Width of the always-on-top pin. Deliberately separate from <see cref="CloseButtonWidth"/>, which is the same size today.</summary>
    internal const int TopBarPinWidth = 32;
    internal const int CloseButtonWidth = 32;
    internal const int FloatingResizeGrip = 4;

    // ---- Overview sensor strip ------------------------------------------------
    /// <summary>
    /// Column widths of the sensor strip, in percent. The first column carries the three
    /// processor readings ("99 °C · 100% · 65.0 瓦", 137 pt), the second carries four-digit
    /// Russian fan speeds ("2294 / 1946 об/мин", 125 pt; raised from 32% to 34%), and the third drops
    /// the trailing column gap so battery and network keep almost the same room as before.
    /// </summary>
    internal const float SensorColumnFirst = 36F;
    internal const float SensorColumnSecond = 34F;
    internal const float SensorColumnThird = 30F;

    // ---- Overview tiles -------------------------------------------------------
    internal const int TileRadius = 6;
    internal const int TileGap = 8;
    internal const int TilePaddingX = 12;
    internal const int TilePaddingTop = 12;
    internal const int TilePaddingBottom = 8;
    internal const int TileMeterGap = 8;
    internal const int TileMeterHeight = 3;
    internal const int TileMeterSegmentGap = 4;
    /// <summary>Control height of the overview tile meter; accommodates the rounded battery marker.</summary>
    internal const int TileMeterControlHeight = 12;
    internal const int TileMeterMarkerWidth = 3;
    internal const int TileMeterMarkerHeight = 10;
    internal const int TileLevelBarWidth = 18;
    internal const int TileLevelBarHeight = 4;
    internal const int TileDotSize = 5;
    internal const int TileDotPillWidth = 14;
    internal const int TileDotGap = 5;
    internal const int TileSwitchWidth = 30;
    internal const int TileSwitchHeight = 16;
    internal const int TileSwitchKnobSize = 10;
    internal const int TileEditButtonHeight = 28;
    /// <summary>Bottom margin between the overview cards.</summary>
    internal const int OverviewSectionGap = 12;
    internal const int OverviewSectionGapCompact = 8;
    /// <summary>Square edge length of the overview tile jump and remove icon buttons.</summary>
    internal const int OverviewJumpButtonSize = 24;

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
    internal const int NotificationMaxWidth = 420;
    internal const int NotificationMinHeight = 48;
    internal const int NotificationPaddingX = 16;
    internal const int NotificationPaddingY = 12;
    internal const int NotificationIconSize = 16;
    internal const int NotificationIconGap = 12;
    internal const int NotificationMeterWidth = 112;
    internal const int NotificationMeterHeight = 4;
    internal const int NotificationMeterValueGap = 12;
    internal const int NotificationBottomMargin = 16;
    internal const int NotificationStackGap = 8;
    internal const int NotificationSlideOffset = 12;
    internal const int NotificationRadius = 8;

    // ---- Driver window ---------------------------------------------------------
    // The driver window keeps its own numbers: it is a wide table rather than a column of
    // cards, and its inset was tuned against that table. They are named here instead of
    // being left as literals in the form, so that every distance of the project is in one
    // place and a change to one does not have to be hunted for.
    internal const int DriverWidth = 1280;
    internal const int DriverHeight = 1050;
    internal const int DriverMinWidth = 1050;
    internal const int DriverMinHeight = 700;
    /// <summary>Space kept between the window and the edge of the work area.</summary>
    internal const int DriverAreaMargin = 24;
    internal const int DriverFitMinHeight = 680;
    internal const int DriverFitMaxWidth = 1260;
    internal const int DriverContentPaddingX = 20;
    internal const int DriverContentPaddingTop = 16;
    internal const int DriverContentPaddingBottom = 8;
    internal const int DriverCardGap = 12;
    internal const int DriverCardPaddingX = 16;
    internal const int DriverCardPaddingTop = 12;
    internal const int DriverCardPaddingBottom = 14;
    internal const int DriverProgressHeight = 3;
    internal const int DriverHeaderTitleGap = 4;
    internal const int DriverHeaderBottom = 12;
    internal const int DriverTitleHeight = 44;
    internal const int DriverTitleIconSize = 20;
    internal const int DriverTitleTextLeft = 28;
    internal const int SerialDialogWidth = 440;
    internal const int SerialPictureWidth = 144;
    internal const int SerialPictureHeight = 56;
    internal const int SerialDialogGap = 16;
    internal const int DriverButtonHeight = 36;
    internal const int DriverRefreshButtonWidth = 44;
    internal const int DriverUpdatesLabelLeft = 112;
    internal const int DriverUpdatesLabelGap = 10;
    internal const int DriverButtonGap = 8;
    internal const int DriverTransferButtonPadding = 24;
    internal const int DriverFooterHeight = 44;
    internal const int DriverFooterPaddingX = 20;
    internal const int DriverFooterItemHeight = 20;
    internal const int DriverSerialWidth = 240;
    internal const int DriverSerialGap = 8;
    /// <summary>Height of the serial number text box above the height of its font.</summary>
    internal const int DriverSerialExtraHeight = 6;
    internal const int DriverLegendGap = 16;
    internal const int DriverLegendDotSize = 8;
    /// <summary>Width a legend sample reserves for its dot, dot and caption together.</summary>
    internal const int DriverLegendDotGutter = 18;
    internal const int DriverLegendTextLeft = 16;
    internal const int DriverHeaderRowHeight = 30;
    /// <summary>Height of a header row above the height of its caption font.</summary>
    internal const int DriverHeaderRowExtra = 14;
    internal const int DriverRowHeight = 40;
    /// <summary>Height of a data row above the height of its font.</summary>
    internal const int DriverRowExtra = 16;
    internal const int DriverCellPaddingLeft = 5;
    internal const int DriverCellPaddingTop = 3;
    internal const int DriverCellPaddingRight = 3;
    internal const int DriverCellPaddingBottom = 2;
    /// <summary>The version cell starts further left than the text cells.</summary>
    internal const int DriverVersionCellPaddingLeft = 2;
    internal const int DriverCategoryColumnPercent = 15;
    internal const int DriverDeviceColumnPercent = 39;
    internal const int DriverDateColumnPercent = 18;
    internal const int DriverVersionColumnPercent = 28;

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
    internal static PanelDensity ResolvePanelDensity(int clientHeightPoints, PanelDensity? current = null)
    {
        if (clientHeightPoints < CompactHeightThreshold)
            return PanelDensity.Compact;
        if (clientHeightPoints >= StandardHeightThreshold)
            return PanelDensity.Standard;
        if (current is { } existing)
            return existing;
        return clientHeightPoints < (CompactHeightThreshold + StandardHeightThreshold) / 2
            ? PanelDensity.Compact
            : PanelDensity.Standard;
    }

    internal static int Scale(Control control, int value)
        => (int)Math.Round(value * control.DeviceDpi / 96F);
}
