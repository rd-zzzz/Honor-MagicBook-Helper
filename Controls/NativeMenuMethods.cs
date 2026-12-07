using System.Runtime.InteropServices;

namespace HonorMagicBookHelper;

/// <summary>
/// Interop for the owner-drawn tray menu. It is a second partial of
/// <see cref="NativeMethods"/> so that the hardware file stays about hardware:
/// nothing here talks to the firmware, it only builds and paints menu items.
/// </summary>
internal static partial class NativeMethods
{
    internal const int WmDrawItem = 0x002B;
    internal const int WmMeasureItem = 0x002C;

    /// <summary>ODT_MENU: the item belongs to a menu, not to a control.</summary>
    internal const uint OdtMenu = 1;

    internal const uint OdsSelected = 0x0001;

    internal const uint MiimState = 0x00000001;
    internal const uint MiimId = 0x00000002;
    internal const uint MiimSubMenu = 0x00000004;
    internal const uint MiimData = 0x00000020;
    internal const uint MiimType = 0x00000100;

    /// <summary>
    /// MFT_OWNERDRAW. It cannot be combined with MFT_SEPARATOR, which is why a separator
    /// is an owner-drawn, disabled item here: the system one keeps the light theme next to
    /// a dark menu.
    /// </summary>
    internal const uint MftOwnerDraw = 0x00000100;

    internal const uint MfsEnabled = 0x00000000;
    internal const uint MfsGrayed = 0x00000001;
    internal const uint MfsDisabled = 0x00000002;

    /// <summary>MENUITEMINFOW. Only the fields the menu sets are ever read back.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct MenuItemInfo
    {
        internal uint Size;
        internal uint Mask;
        internal uint Type;
        internal uint State;
        internal uint ID;
        internal IntPtr SubMenu;
        internal IntPtr CheckedBitmap;
        internal IntPtr UncheckedBitmap;
        internal IntPtr ItemData;
        internal IntPtr TypeData;
        internal uint TypeDataLength;
        internal IntPtr ItemBitmap;
    }

    /// <summary>MEASUREITEMSTRUCT: the size is in physical pixels of the menu's DC.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct MeasureItemStruct
    {
        internal uint CtlType;
        internal uint CtlID;
        internal uint ItemID;
        internal uint ItemWidth;
        internal uint ItemHeight;
        internal IntPtr ItemData;
    }

    /// <summary>DRAWITEMSTRUCT.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct DrawItemStruct
    {
        internal uint CtlType;
        internal uint CtlID;
        internal uint ItemID;
        internal uint ItemAction;
        internal uint ItemState;
        internal IntPtr ItemHandle;
        internal IntPtr DeviceContext;
        internal Rect ItemRect;
        internal IntPtr ItemData;
    }

    [LibraryImport("user32.dll", EntryPoint = "InsertMenuItemW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool InsertMenuItem(
        IntPtr menu, uint item, [MarshalAs(UnmanagedType.Bool)] bool byPosition, ref MenuItemInfo info);
}
