using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace HonorMagicBookHelper;

/// <summary>
/// The tray menu. Every item is owner-drawn: the system menu keeps the light theme next
/// to a dark control panel, and its check marks, separators and captions are painted with
/// the system palette, so a dark window would be followed by a white menu. Drawing the
/// items here keeps the menu in the same flat language as the panel.
///
/// The behaviour stays the system's: keyboard navigation, submenus, the disabled items
/// that are skipped by the arrow keys and the returned command id all come from
/// <c>TrackPopupMenuEx</c>. Only the pixels are ours, which is why the menus that build
/// items are untouched - they still add text, a callback and a hint.
/// </summary>
internal sealed class NativePopupMenu : IDisposable
{
    // Item identifiers must fit into 16 bits: WM_MENUSELECT
    // reports them in the low word of WPARAM. The counter is local to the menu, so it
    // does not overflow when the tray menu is opened repeatedly.
    private const int FirstItemId = 1000;
    private const int LastItemId = 0xEFFF;

    // Design points at 96 dpi: the menu is measured in physical pixels, so every value
    // goes through the scale of the window that owns the menu.
    private const int ItemHeight = 28;
    private const int HeaderHeight = 24;
    private const int SeparatorHeight = 9;
    private const int SeparatorWidth = 60;
    private const int GutterWidth = 26;
    private const int TextPadding = 14;
    private const int ArrowWidth = 18;
    private const int ArrowInset = 10;
    private const int SeparatorInset = 8;

    /// <summary>
    /// How far an item paints beyond its own rectangle. The system leaves a hairline of its
    /// own background between two items and a light frame around the menu; the part of it
    /// that lies inside the clipping region is covered by this. The outermost pixels of the
    /// frame cannot be reached from WM_DRAWITEM and stay light.
    /// </summary>
    private const int FrameBleed = 2;

    /// <summary>What the menu has to know about an item to paint it.</summary>
    private sealed record MenuEntry(
        string Text, bool Enabled, bool Checked, bool Separator, bool SubMenu, bool Header);

    private static readonly MenuEntry SeparatorEntry = new(string.Empty, false, false, true, false, false);

    /// <summary>Shared state of the root menu and all of its submenus.</summary>
    private sealed class MenuState
    {
        internal readonly Dictionary<int, Action> Callbacks = [];
        internal readonly Dictionary<int, string> Tooltips = [];
        internal readonly Dictionary<(IntPtr Menu, int Index), string> SubMenuTooltips = [];
        // Keyed by the value the item carries in MENUITEMINFO.dwItemData: a submenu item has
        // no command id, and an index is not unique across the tree of submenus.
        internal readonly Dictionary<IntPtr, MenuEntry> Entries = [];
        internal int NextId = FirstItemId;
        internal int NextEntryKey = 1;
        internal float Scale = 1F;
    }

    // The menu is tracked only in the UI thread where it is created and handled.
    [ThreadStatic] private static NativePopupMenu? _activeMenu;

    internal IntPtr Handle { get; }
    private readonly MenuState _state;
    private readonly bool _ownsHandle;

    internal NativePopupMenu() : this(new MenuState(), ownsHandle: true)
    {
    }

    private NativePopupMenu(MenuState state, bool ownsHandle)
    {
        Handle = NativeMethods.CreatePopupMenu();
        _state = state;
        _ownsHandle = ownsHandle;
    }

    internal NativePopupMenu AddSubMenu(string text, string? tooltip = null)
    {
        var index = NativeMethods.GetMenuItemCount(Handle);
        var sub = new NativePopupMenu(_state, ownsHandle: false);
        Insert(index, new MenuEntry(text, true, false, false, true, false),
            NativeMethods.MfsEnabled, id: 0, sub.Handle);
        if (tooltip is not null)
            _state.SubMenuTooltips[(Handle, index)] = tooltip;
        return sub;
    }

    internal int AddItem(string text, Action? onClick, bool enabled = true, bool @checked = false, string? tooltip = null)
    {
        var id = _state.NextId++;
        if (_state.NextId > LastItemId)
            _state.NextId = FirstItemId;
        if (onClick != null)
            _state.Callbacks[id] = onClick;
        if (tooltip != null)
            _state.Tooltips[id] = tooltip;
        // A disabled item with neither an action nor a hint is a caption of a group, not an
        // action that is unavailable: the menus build their headers with exactly this combination.
        var header = !enabled && onClick is null && tooltip is null;
        Insert(
            NativeMethods.GetMenuItemCount(Handle),
            new MenuEntry(text, enabled, @checked, false, false, header),
            enabled ? NativeMethods.MfsEnabled : NativeMethods.MfsGrayed | NativeMethods.MfsDisabled,
            id,
            IntPtr.Zero);
        return id;
    }

    internal void AddSeparator()
        => Insert(
            NativeMethods.GetMenuItemCount(Handle),
            SeparatorEntry,
            NativeMethods.MfsGrayed | NativeMethods.MfsDisabled,
            id: 0,
            IntPtr.Zero);

    private void Insert(int index, MenuEntry entry, uint state, int id, IntPtr subMenu)
    {
        var key = (IntPtr)_state.NextEntryKey++;
        _state.Entries[key] = entry;
        var info = new NativeMethods.MenuItemInfo
        {
            Size = (uint)Marshal.SizeOf<NativeMethods.MenuItemInfo>(),
            // A submenu item must not carry an id: the system ignores it and would report
            // a command that does nothing.
            Mask = NativeMethods.MiimType | NativeMethods.MiimState | NativeMethods.MiimData
                | (subMenu != IntPtr.Zero ? NativeMethods.MiimSubMenu : NativeMethods.MiimId),
            Type = NativeMethods.MftOwnerDraw,
            State = state,
            ID = (uint)id,
            SubMenu = subMenu,
            ItemData = key
        };
        NativeMethods.InsertMenuItem(Handle, (uint)index, true, ref info);
    }

    internal int Show(IntPtr owner)
    {
        NativeMethods.SetForegroundWindow(owner);
        var pos = Control.MousePosition;
        _activeMenu = this;
        _state.Scale = ResolveScale(owner, pos);
        try
        {
            return NativeMethods.TrackPopupMenuEx(
                Handle,
                NativeMethods.TpmReturnCmd | NativeMethods.TpmLeftAlign | NativeMethods.TpmTopAlign | NativeMethods.TpmRightButton,
                pos.X, pos.Y,
                owner,
                IntPtr.Zero);
        }
        finally
        {
            if (_activeMenu == this)
                _activeMenu = null;
        }
    }

    /// <summary>
    /// The menu is measured and painted in physical pixels, so the design points need the
    /// DPI of the monitor under the pointer rather than the tray's hidden owner window.
    /// </summary>
    private static float ResolveScale(IntPtr owner, Point position)
    {
        try
        {
            if (WindowDpi.ScaleOf(Screen.FromPoint(position)) is { } monitorScale)
                return monitorScale;

            using var graphics = Graphics.FromHwnd(owner);
            return Math.Max(1F, graphics.DpiX / 96F);
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not read the tray menu scale", exception);
            return 1F;
        }
    }

    /// <summary>
    /// WM_MEASUREITEM and WM_DRAWITEM for a menu of this class.
    ///
    /// The system sends both to the window whose handle was passed to <see cref="Show"/>, so
    /// every window that puts up one of these menus has to answer them here. The tray's hidden
    /// window did; the control panel, which shows the same menu for the function keys, did not,
    /// and its popup collapsed to a strip a few pixels wide that nothing could be chosen from.
    /// </summary>
    internal static bool TryHandleOwnerDrawMessage(ref Message message)
    {
        if (message.Msg == NativeMethods.WmMeasureItem && message.LParam != IntPtr.Zero)
        {
            var measure = Marshal.PtrToStructure<NativeMethods.MeasureItemStruct>(message.LParam);
            if (measure.CtlType != NativeMethods.OdtMenu)
                return false;

            MeasureItem(ref measure);
            Marshal.StructureToPtr(measure, message.LParam, false);
            message.Result = (IntPtr)1;
            return true;
        }

        if (message.Msg == NativeMethods.WmDrawItem && message.LParam != IntPtr.Zero)
        {
            var draw = Marshal.PtrToStructure<NativeMethods.DrawItemStruct>(message.LParam);
            if (draw.CtlType != NativeMethods.OdtMenu)
                return false;

            DrawItem(in draw);
            message.Result = (IntPtr)1;
            return true;
        }

        return false;
    }

    /// <summary>
    /// WM_MEASUREITEM: the system asks for the size of an item before the menu is shown.
    /// An unknown item still gets a size, otherwise the menu would collapse around it.
    /// </summary>
    internal static void MeasureItem(ref NativeMethods.MeasureItemStruct item)
    {
        if (_activeMenu is not { } menu)
            return;

        var scale = menu._state.Scale;
        try
        {
            if (!menu._state.Entries.TryGetValue(item.ItemData, out var entry))
            {
                item.ItemWidth = (uint)Scaled(scale, SeparatorWidth);
                item.ItemHeight = (uint)Scaled(scale, ItemHeight);
                return;
            }

            if (entry.Separator)
            {
                item.ItemWidth = (uint)Scaled(scale, SeparatorWidth);
                item.ItemHeight = (uint)Scaled(scale, SeparatorHeight);
                return;
            }

            var font = entry.Header ? AppTheme.LegendFont : AppTheme.BaseFont;
            var textWidth = TextRenderer.MeasureText(entry.Text, font).Width;
            var arrow = entry.SubMenu ? Scaled(scale, ArrowWidth) : 0;
            item.ItemWidth = (uint)(Scaled(scale, GutterWidth) + textWidth + Scaled(scale, TextPadding) + arrow);
            item.ItemHeight = (uint)Math.Max(
                Scaled(scale, entry.Header ? HeaderHeight : ItemHeight),
                font.Height + Scaled(scale, entry.Header ? 8 : 10));
        }
        catch (Exception exception)
        {
            // The menu is already on screen: a failed measurement must not take the process down.
            AppLog.Error("Tray menu item measurement failed", exception);
            item.ItemWidth = (uint)Scaled(scale, SeparatorWidth);
            item.ItemHeight = (uint)Scaled(scale, ItemHeight);
        }
    }

    /// <summary>WM_DRAWITEM: paints one item into the rectangle the system provides.</summary>
    internal static void DrawItem(in NativeMethods.DrawItemStruct item)
    {
        if (_activeMenu is not { } menu || item.DeviceContext == IntPtr.Zero)
            return;
        if (!menu._state.Entries.TryGetValue(item.ItemData, out var entry))
            return;

        var scale = menu._state.Scale;
        var bounds = new Rectangle(
            item.ItemRect.Left,
            item.ItemRect.Top,
            item.ItemRect.Right - item.ItemRect.Left,
            item.ItemRect.Bottom - item.ItemRect.Top);

        try
        {
            using var graphics = Graphics.FromHdc(item.DeviceContext);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;

            var selected = (item.ItemState & NativeMethods.OdsSelected) != 0;
            var highlighted = selected && entry.Enabled && !entry.Separator;
            // The whole item is filled first: a failure in the details below then leaves a
            // clean row instead of whatever the previous item painted. The margin around it
            // is filled with the neutral colour so that a highlighted row does not grow over
            // its neighbours; see FrameBleed for why the margin is needed at all.
            var bleed = Scaled(scale, FrameBleed);
            using (var frame = new SolidBrush(AppTheme.Card))
                graphics.FillRectangle(
                    frame,
                    bounds.X - bleed,
                    bounds.Y - bleed,
                    bounds.Width + bleed * 2,
                    bounds.Height + bleed * 2);
            using (var background = new SolidBrush(highlighted ? AppTheme.Surface : AppTheme.Card))
                graphics.FillRectangle(background, bounds.X, bounds.Y, bounds.Width, bounds.Height + 1);
            if (entry.Separator)
            {
                using var pen = new Pen(AppTheme.Separator);
                var y = bounds.Top + bounds.Height / 2;
                graphics.DrawLine(
                    pen,
                    bounds.Left + Scaled(scale, SeparatorInset),
                    y,
                    bounds.Right - Scaled(scale, SeparatorInset),
                    y);
                return;
            }

            if (entry.Checked)
                DrawCheck(graphics, bounds, scale, entry.Enabled ? AppTheme.Accent : AppTheme.Muted);

            var font = entry.Header ? AppTheme.LegendFont : AppTheme.BaseFont;
            var color = entry.Enabled && !entry.Header ? AppTheme.Foreground : AppTheme.Muted;
            var gutter = Scaled(scale, GutterWidth);
            var arrow = entry.SubMenu ? Scaled(scale, ArrowWidth) : 0;
            TextRenderer.DrawText(
                graphics,
                entry.Text,
                font,
                new Rectangle(bounds.Left + gutter, bounds.Top, Math.Max(0, bounds.Width - gutter - arrow), bounds.Height),
                color,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix
                    | TextFormatFlags.EndEllipsis);

            if (entry.SubMenu)
                DrawArrow(graphics, bounds, scale, selected ? AppTheme.Foreground : AppTheme.Muted);
        }
        catch (Exception exception)
        {
            AppLog.Error("Tray menu item painting failed", exception);
        }
    }

    private static int Scaled(float scale, int value) => (int)Math.Round(value * scale);

    /// <summary>
    /// The check mark is drawn with a pen rather than a font glyph: it has to appear on
    /// every system, and the icon font is allowed to be missing.
    /// </summary>
    private static void DrawCheck(Graphics graphics, Rectangle bounds, float scale, Color color)
    {
        var size = Math.Max(8F, 10F * scale);
        var left = bounds.Left + (Scaled(scale, GutterWidth) - size) / 2F;
        var top = bounds.Top + (bounds.Height - size) / 2F;
        using var pen = new Pen(color, Math.Max(1.5F, size / 6F))
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };
        graphics.DrawLines(pen,
        [
            new PointF(left, top + size * 0.55F),
            new PointF(left + size * 0.38F, top + size * 0.92F),
            new PointF(left + size, top + size * 0.12F)
        ]);
    }

    /// <summary>The submenu arrow: a filled triangle, for the same reason as the check mark.</summary>
    private static void DrawArrow(Graphics graphics, Rectangle bounds, float scale, Color color)
    {
        var size = Math.Max(4F, 5F * scale);
        var right = bounds.Right - Scaled(scale, ArrowInset);
        var center = bounds.Top + bounds.Height / 2F;
        using var brush = new SolidBrush(color);
        graphics.FillPolygon(brush,
        [
            new PointF(right - size, center - size),
            new PointF(right, center),
            new PointF(right - size, center + size)
        ]);
    }

    internal Action? GetCallback(int commandId)
        => _state.Callbacks.GetValueOrDefault(commandId);

    internal static string? GetTooltip(int commandId)
        => _activeMenu is { } menu && menu._state.Tooltips.TryGetValue(commandId, out var text) ? text : null;

    internal static string? GetSubMenuTooltip(IntPtr menuHandle, int itemIndex)
        => _activeMenu is { } menu && menu._state.SubMenuTooltips.TryGetValue((menuHandle, itemIndex), out var text)
            ? text
            : null;

    private bool _disposed;

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        // DestroyMenu destroys nested submenus recursively.
        if (_ownsHandle && Handle != IntPtr.Zero)
            NativeMethods.DestroyMenu(Handle);
    }
}
