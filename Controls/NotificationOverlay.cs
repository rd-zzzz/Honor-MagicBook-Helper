using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace HonorMagicBookHelper;

/// <summary>
/// Optional stepped progress bar rendered inside <see cref="NotificationOverlay"/>, mirroring
/// Windows 11's native volume/brightness hardware indicator flyout. Notifications sharing the
/// same <see cref="Group"/> update the bar in place with smooth interpolation instead of
/// playing a slide-out/slide-in replacement.
/// </summary>
internal readonly record struct NotificationMeter(double Progress, string? ValueText, string Group);

/// <summary>
/// A pop-up hardware indicator pill at the bottom-centre of the screen, styled after Windows 11's
/// native volume/brightness flyout (frosted Acrylic backdrop, DWM rounded corners and shadow,
/// shell light/dark theme, system accent progress bar, ClearType DIB text, and DwmFlush-paced
/// slide transitions).
///
/// On Windows 11 (build &gt;= 22000), <c>WS_EX_LAYERED</c> (<see cref="Form.Opacity"/>) is
/// intentionally never used: Windows 11 DWM disables <c>ACCENT_ENABLE_ACRYLICBLURBEHIND</c>
/// on layered popups (producing flat grey or solid black after hide/show). Instead, slide
/// transitions animate position, backdrop tint alpha, and premultiplied DIB foreground alpha
/// directly at compositor cadence.
///
/// On Windows 10 (build &lt; 22000), falls back to a rounded translucent card with the same layout.
/// </summary>
internal sealed class NotificationOverlay : Form
{
    private const int HoldMilliseconds = 2_500;
    private const int SlideInDurationMilliseconds = 160;
    private const int SlideOutDurationMilliseconds = 150;
    private const int ReplaceOutDurationMilliseconds = 85;
    private const int MeterAnimationMilliseconds = 120;
    private const float LatinFontDip = 14.5F;
    private const float CjkFontDip = 13.0F;
    private const float MinCjkFontPixels = 14.0F;
    private const float IconStrokeWidth = 1.05F;
    private const double LegacyShownOpacity = 0.94;

    private const int WmNcCalcSize = 0x0083;
    private const int WmNcHitTest = 0x0084;
    private const int WmEraseBkgnd = 0x0014;
    private const int WmPaint = 0x000F;
    private const int HtClient = 1;
    private const int WsPopup = unchecked((int)0x80000000);
    private const int WsThickFrame = 0x00040000;
    private const int WsCaption = 0x00C00000;
    private const int WsExNoActivate = 0x08000000;
    private const int WsExToolWindow = 0x00000080;

    private const int DwmwaCloaked = 14;
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaBorderColor = 34;
    private const int DwmwcpRound = 2;
    private const int WcaAccentPolicy = 19;
    private const int AccentEnableGradient = 1;
    private const int AccentEnableAcrylicBlurBehind = 4;
    private const uint SrcCopy = 0x00CC0020;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;
    private static readonly IntPtr HwndTopMost = new(-1);
    private const uint ProcessQueryLimitedInformation = 0x1000;

    private const uint DttTextColor = 0x00000001;
    private const uint DttComposited = 0x00002000;
    private const uint DtLeft = 0x00000000;
    private const uint DtVCenter = 0x00000004;
    private const uint DtWordBreak = 0x00000010;
    private const uint DtSingleLine = 0x00000020;
    private const uint DtCalcRect = 0x00000400;
    private const uint DtNoPrefix = 0x00000800;
    private const uint DtEndEllipsis = 0x00008000;

    private const int DwmwaColorNone = unchecked((int)0xFFFFFFFE);
    // Windows 11 Acrylic flyout tint RGB (in BGR byte order for ABGR packing).
    // Alpha is modulated smoothly during slide-in/out without enabling WS_EX_LAYERED.
    private const uint DarkTintBgr = 0x002F2D2Du;
    private const byte DarkAcrylicAlpha = 0xCC;
    private const uint LightTintBgr = 0x00F9F9F9u;
    private const byte LightAcrylicAlpha = 0xD4;
    private const int LightBorderColorBgr = 0x00E2E2E2;

    private static readonly Color DefaultDarkAccent = Color.FromArgb(76, 194, 255);
    private static readonly Color DefaultLightAccent = Color.FromArgb(0, 95, 184);

    private readonly record struct Spec(string Title, PanelIcon? Icon, NotificationMeter? Meter);

    private enum MotionPhase
    {
        Hidden,
        SlidingIn,
        Holding,
        SlidingOut,
        ReplacingOut
    }

    private static NotificationOverlay? _current;

    private readonly bool _useNativeBackdrop;
    private readonly bool _dark;
    private readonly bool _transparencyEnabled;
    private readonly Color _accentColor;
    private readonly float _scale;
    private readonly float _textScale;
    private readonly Font _latinFont;
    private readonly Font _cjkFont;
    private readonly System.Windows.Forms.Timer _holdTimer;
    private readonly PanelSlideAnimator _animator;

    private Spec _activeSpec;
    private Spec? _pendingSpec;
    private MotionPhase _phase = MotionPhase.Hidden;
    private long _phaseStartTimestamp;
    private int _restLeft;
    private int _restTop;
    private int _motionFromTop;
    private double _motionFromAlpha;
    private double _contentAlpha = 1.0;
    private byte _lastAppliedBackdropAlpha;
    private Size _lastRegionSize;

    // Smooth progress bar interpolation for stepped items (e.g. keyboard backlight 0 -> 1 -> 2).
    private double _displayedProgress;
    private double _meterFromProgress;
    private double _meterTargetProgress;
    private long _meterStartTimestamp;
    private bool _meterAnimating;

    // Reusable 32bpp DIB backing store and uxtheme handle for crisp ClearType text on DWM glass.
    private IntPtr _dibDc;
    private IntPtr _dibBitmap;
    private IntPtr _dibOldBitmap;
    private IntPtr _dibBits;
    private Size _dibSize;
    private IntPtr _themeHandle;
    private IntPtr _latinHFont;
    private IntPtr _cjkHFont;

    [StructLayout(LayoutKind.Sequential)]
    private struct Margins
    {
        public int Left;
        public int Right;
        public int Top;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy
    {
        public int AccentState;
        public int AccentFlags;
        public uint GradientColor;
        public int AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowCompositionAttributeData
    {
        public int Attribute;
        public IntPtr Data;
        public int SizeOfData;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PaintStruct
    {
        public IntPtr Hdc;
        public int FErase;
        public NativeRect RcPaint;
        public int FRestore;
        public int FIncUpdate;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public byte[] RgbReserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public int Size;
        public int Width;
        public int Height;
        public short Planes;
        public short BitCount;
        public int Compression;
        public int SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public int ClrUsed;
        public int ClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DttOpts
    {
        public int Size;
        public uint Flags;
        public uint TextColor;
        public uint BorderColor;
        public uint ShadowColor;
        public int TextShadowType;
        public Point ShadowOffset;
        public int BorderSize;
        public int FontPropId;
        public int ColorPropId;
        public int StateId;
        public int ApplyOverlay;
        public int GlowSize;
        public IntPtr DrawTextCallback;
        public IntPtr LParam;
    }

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins margins);

    [DllImport("user32.dll")]
    private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

    [DllImport("user32.dll")]
    private static extern IntPtr BeginPaint(IntPtr hwnd, out PaintStruct paint);

    [DllImport("user32.dll")]
    private static extern bool EndPaint(IntPtr hwnd, ref PaintStruct paint);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(
        IntPtr hwnd, IntPtr hwndInsertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, StringBuilder buffer, int maxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int DrawTextW(IntPtr hdc, string text, int count, ref NativeRect rect, uint format);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr OpenThemeData(IntPtr hwnd, string classList);

    [DllImport("uxtheme.dll")]
    private static extern int CloseThemeData(IntPtr hTheme);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int DrawThemeTextEx(
        IntPtr hTheme, IntPtr hdc, int partId, int stateId, string text, int charCount,
        uint flags, ref NativeRect rect, ref DttOpts options);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder exeName, ref int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateDIBSection(
        IntPtr hdc, ref BitmapInfoHeader header, uint usage, out IntPtr bits, IntPtr section, uint offset);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr handle);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr handle);

    [DllImport("gdi32.dll")]
    private static extern bool BitBlt(
        IntPtr destDc, int destX, int destY, int width, int height,
        IntPtr srcDc, int srcX, int srcY, uint rop);

    /// <summary>
    /// Shows the indicator pill, replacing or smoothly updating the previous one.
    /// Returns false if the window could not be created so the caller can fall back to the shell balloon.
    /// </summary>
    internal static bool TryPresent(string title, PanelIcon? icon = null, NotificationMeter? meter = null)
    {
        NotificationOverlay? overlay = null;
        try
        {
            var screen = Screen.FromPoint(Cursor.Position);
            var dark = ShellPrefersDark();
            var transparency = ShellTransparencyEnabled();
            var accent = ShellAccentColor(dark);
            var textScale = ShellTextScaleFactor();

            overlay = _current;
            if (overlay is { IsDisposed: false } && !overlay.MatchesEnvironment(screen, dark, transparency, accent, textScale))
            {
                overlay.Dispose();
                overlay = null;
                _current = null;
            }

            if (overlay is null || overlay.IsDisposed)
                _current = overlay = new NotificationOverlay(screen, dark, transparency, accent, textScale);

            overlay.Present(new Spec(title, icon, meter), screen);
            return true;
        }
        catch (Exception exception)
        {
            AppLog.Error("Notification overlay failed", exception);
            if (ReferenceEquals(_current, overlay))
                _current = null;
            try
            {
                overlay?.Hide();
                overlay?.Dispose();
            }
            catch (ObjectDisposedException)
            {
            }
            return false;
        }
    }

    /// <summary>
    /// Drops the cached overlay when the system shell theme or accent changes so the next card
    /// is built with the updated backdrop and palette.
    /// </summary>
    internal static void InvalidateShellAppearance()
    {
        var overlay = _current;
        if (overlay is null || overlay.IsDisposed)
            return;

        if (!overlay.Visible)
        {
            _current = null;
            try
            {
                overlay.Dispose();
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    /// <summary>Closes the card when the application exits.</summary>
    internal static void Shutdown()
    {
        var overlay = _current;
        _current = null;
        if (overlay is null)
            return;

        try
        {
            overlay.Dispose();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    /// <summary>
    /// Resolves the Windows 11 Fluent accent fill colour for progress bars:
    /// index 1 (SystemAccentColorLight2) in dark shell mode, index 4 (SystemAccentColorDark1)
    /// in light shell mode, falling back to DWM AccentColor and then Fluent defaults.
    /// </summary>
    internal static Color ResolveAccentColor(byte[]? accentPalette, int? dwmAccentAbgr, bool dark)
    {
        var offset = dark ? 4 : 16;
        if (accentPalette is not null && accentPalette.Length >= offset + 3)
            return Color.FromArgb(accentPalette[offset], accentPalette[offset + 1], accentPalette[offset + 2]);

        if (dwmAccentAbgr is { } abgr)
        {
            var r = abgr & 0xFF;
            var g = (abgr >> 8) & 0xFF;
            var b = (abgr >> 16) & 0xFF;
            return Color.FromArgb(r, g, b);
        }

        return dark ? DefaultDarkAccent : DefaultLightAccent;
    }

    /// <summary>Maps a discrete zero-based step (e.g. keyboard backlight 0/1/2) to [0, 1].</summary>
    internal static double StepProgress(int step, int maxStep)
        => maxStep <= 0 ? 0.0 : Math.Clamp((double)step / maxStep, 0.0, 1.0);

    /// <summary>
    /// Maps a selected refresh rate inside its available ascending list to a visible progress fraction.
    /// Uses proportional rate/max when rates are positive, clamped so the lowest rate still shows a fill.
    /// </summary>
    internal static double RateProgress(uint currentRate, IReadOnlyList<uint> rates)
    {
        if (rates.Count == 0 || currentRate == 0)
            return 0.0;

        var maxRate = rates[^1];
        if (maxRate == 0)
            return 0.0;

        return Math.Clamp((double)currentRate / maxRate, 0.15, 1.0);
    }

    internal static bool ShellPrefersDark()
    {
        try
        {
            var value = Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "SystemUsesLightTheme", null);
            if (value is not null)
                return Convert.ToInt32(value) == 0;
        }
        catch (Exception)
        {
        }

        return AppTheme.SystemPrefersDark();
    }

    private static bool ShellTransparencyEnabled()
    {
        try
        {
            var value = Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "EnableTransparency", 1);
            return value is null || Convert.ToInt32(value) != 0;
        }
        catch (Exception)
        {
            return true;
        }
    }

    private static Color ShellAccentColor(bool dark)
    {
        byte[]? palette = null;
        int? dwmAccent = null;
        try
        {
            palette = Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Accent",
                "AccentPalette", null) as byte[];
        }
        catch (Exception)
        {
        }

        if (palette is null || palette.Length < 20)
        {
            try
            {
                var raw = Registry.GetValue(
                    @"HKEY_CURRENT_USER\Software\Microsoft\Windows\DWM",
                    "AccentColor", null);
                if (raw is not null)
                    dwmAccent = unchecked((int)Convert.ToUInt32(raw));
            }
            catch (Exception)
            {
            }
        }

        return ResolveAccentColor(palette, dwmAccent, dark);
    }

    /// <summary>
    /// Returns true if <paramref name="text"/> contains CJK ideographs or full-width punctuation
    /// that require a CJK-capable font (e.g. Microsoft YaHei UI) rather than Segoe UI Variable.
    /// Cyrillic and accented Latin scripts return false and stay on Segoe UI Variable.
    /// </summary>
    internal static bool ContainsCjk(string text)
    {
        foreach (var ch in text)
        {
            if (ch is (>= '\u2E80' and <= '\u9FFF')
                or (>= '\uF900' and <= '\uFAFF')
                or (>= '\uFF00' and <= '\uFFEF'))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Computes pixel em-height across display DPI scales (100%–250%+) and Windows Accessibility
    /// TextScaleFactor (1.0–1.75). Enforces a 14 px floor for CJK glyphs so complex strokes remain
    /// legible at 100% DPI while staying optically matched to 14.5 dip Latin/Cyrillic at high DPI.
    /// </summary>
    internal static float ComputeFontPixels(bool isCjk, float dpiScale, float textScale)
    {
        var safeDpi = Math.Max(1.0F, dpiScale);
        var safeText = Math.Clamp(textScale, 1.0F, 1.75F);
        if (isCjk)
            return Math.Max(MinCjkFontPixels, CjkFontDip * safeDpi * safeText);

        return Math.Max(LatinFontDip, LatinFontDip * safeDpi * safeText);
    }

    private static float ShellTextScaleFactor()
    {
        try
        {
            var value = Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Accessibility",
                "TextScaleFactor", 100);
            if (value is not null)
                return Math.Clamp(Convert.ToInt32(value) / 100F, 1.0F, 1.75F);
        }
        catch (Exception)
        {
        }

        return 1.0F;
    }

    private static bool SupportsNativeWin11Backdrop()
        => Environment.OSVersion.Version.Major > 10
            || (Environment.OSVersion.Version.Major == 10 && Environment.OSVersion.Version.Build >= 22000);

    private NotificationOverlay(Screen screen, bool dark, bool transparencyEnabled, Color accentColor, float textScale)
    {
        _useNativeBackdrop = SupportsNativeWin11Backdrop();
        _dark = dark;
        _transparencyEnabled = transparencyEnabled;
        _accentColor = accentColor;
        _scale = WindowDpi.ScaleOf(screen) ?? 1F;
        _textScale = textScale;

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = !_useNativeBackdrop;
        SetStyle(ControlStyles.ResizeRedraw | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);

        BackColor = _useNativeBackdrop
            ? Color.Black
            : (_dark ? Color.FromArgb(44, 44, 44) : Color.FromArgb(245, 245, 245));
        ForeColor = ForegroundColor();

        _latinFont = CreateLatinFont(_scale, _textScale);
        _cjkFont = CreateCjkFont(_scale, _textScale);
        _latinHFont = _latinFont.ToHfont();
        _cjkHFont = _cjkFont.ToHfont();
        Size = new Size(Scale(Metrics.NotificationMaxWidth), Scale(Metrics.NotificationMinHeight));

        _holdTimer = new System.Windows.Forms.Timer { Interval = HoldMilliseconds };
        _holdTimer.Tick += OnHoldTimerTick;
        _animator = new PanelSlideAnimator(this, OnAnimationFrame);

        Click += OnCardClick;
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            if (_useNativeBackdrop)
                parameters.Style = WsPopup | WsThickFrame | WsCaption;
            parameters.ExStyle |= WsExNoActivate | WsExToolWindow;
            return parameters;
        }
    }

    protected override void OnHandleCreated(EventArgs eventArgs)
    {
        base.OnHandleCreated(eventArgs);
        if (_useNativeBackdrop)
        {
            _themeHandle = OpenThemeData(Handle, "Window");
            ApplyNativeWindowFrame();
            ApplyNativeBackdropAlpha(_contentAlpha, force: true);
        }
    }

    protected override void OnHandleDestroyed(EventArgs eventArgs)
    {
        if (_themeHandle != IntPtr.Zero)
        {
            CloseThemeData(_themeHandle);
            _themeHandle = IntPtr.Zero;
        }
        ReleaseDibSurface();
        base.OnHandleDestroyed(eventArgs);
    }

    protected override void OnVisibleChanged(EventArgs eventArgs)
    {
        base.OnVisibleChanged(eventArgs);
        if (_useNativeBackdrop && Visible && IsHandleCreated)
        {
            // Re-assert Acrylic whenever the popup transitions from hidden to visible:
            // DWM can drop AccentPolicy on hidden windows across hide/show cycles.
            ApplyNativeWindowFrame();
            ApplyNativeBackdropAlpha(_contentAlpha, force: true);
        }
    }

    protected override void WndProc(ref Message message)
    {
        if (_useNativeBackdrop)
        {
            if (message.Msg == WmNcCalcSize && message.WParam != IntPtr.Zero)
            {
                message.Result = IntPtr.Zero;
                return;
            }

            if (message.Msg == WmNcHitTest)
            {
                message.Result = new IntPtr(HtClient);
                return;
            }

            if (message.Msg == WmEraseBkgnd)
            {
                message.Result = new IntPtr(1);
                return;
            }

            if (message.Msg == WmPaint)
            {
                PaintNativeSurface();
                return;
            }
        }

        base.WndProc(ref message);
    }

    protected override void OnPaint(PaintEventArgs paint)
    {
        if (_useNativeBackdrop)
            return;

        base.OnPaint(paint);
        var graphics = paint.Graphics;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

        RenderLegacyContent(graphics, ClientSize);

        var borderColor = _dark
            ? Color.FromArgb(48, 255, 255, 255)
            : Color.FromArgb(36, 0, 0, 0);
        using var pen = new Pen(borderColor);
        using var path = CreateCardPath(1);
        graphics.DrawPath(pen, path);
    }

    private void ApplyNativeWindowFrame()
    {
        var darkVal = _dark ? 1 : 0;
        DwmSetWindowAttribute(Handle, DwmwaUseImmersiveDarkMode, ref darkVal, sizeof(int));

        var corner = DwmwcpRound;
        DwmSetWindowAttribute(Handle, DwmwaWindowCornerPreference, ref corner, sizeof(int));

        var border = _dark ? DwmwaColorNone : LightBorderColorBgr;
        DwmSetWindowAttribute(Handle, DwmwaBorderColor, ref border, sizeof(int));

        var margins = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        DwmExtendFrameIntoClientArea(Handle, ref margins);
    }

    private void ApplyNativeBackdropAlpha(double factor, bool force = false)
    {
        if (!_useNativeBackdrop || !IsHandleCreated)
            return;

        var targetAlpha = _transparencyEnabled
            ? (_dark ? DarkAcrylicAlpha : LightAcrylicAlpha)
            : (byte)0xFF;
        // Keep alpha >= 1 when Acrylic is active: alpha == 0 tells DWM to treat the tint as opaque black.
        var alpha = (byte)Math.Clamp((int)Math.Round(targetAlpha * Math.Clamp(factor, 0.0, 1.0)), 1, 255);
        if (!force && alpha == _lastAppliedBackdropAlpha)
            return;

        _lastAppliedBackdropAlpha = alpha;
        var baseBgr = _dark ? DarkTintBgr : LightTintBgr;
        var policy = new AccentPolicy
        {
            AccentState = _transparencyEnabled ? AccentEnableAcrylicBlurBehind : AccentEnableGradient,
            AccentFlags = 2,
            GradientColor = ((uint)alpha << 24) | baseBgr
        };
        var size = Marshal.SizeOf(policy);
        var pointer = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(policy, pointer, false);
            var data = new WindowCompositionAttributeData
            {
                Attribute = WcaAccentPolicy,
                Data = pointer,
                SizeOfData = size
            };
            SetWindowCompositionAttribute(Handle, ref data);
        }
        finally
        {
            Marshal.FreeHGlobal(pointer);
        }
    }

    private bool MatchesEnvironment(Screen screen, bool dark, bool transparencyEnabled, Color accentColor, float textScale)
    {
        if (dark != _dark
            || transparencyEnabled != _transparencyEnabled
            || accentColor != _accentColor
            || Math.Abs(textScale - _textScale) >= 0.01F)
            return false;

        return WindowDpi.ScaleOf(screen) is not { } scale || Math.Abs(scale - _scale) < 0.01F;
    }

    private Color ForegroundColor() => _dark ? Color.White : Color.FromArgb(24, 24, 24);

    private Color TrackColor() => _dark
        ? Color.FromArgb(148, 255, 255, 255)
        : Color.FromArgb(105, 0, 0, 0);

    private int Scale(int value) => (int)Math.Round(value * _scale);

    private static Font CreateLatinFont(float scale, float textScale)
    {
        var pixelSize = ComputeFontPixels(isCjk: false, scale, textScale);
        try
        {
            using var family = new FontFamily("Segoe UI Variable Text");
            return new Font(family, pixelSize, FontStyle.Regular, GraphicsUnit.Pixel);
        }
        catch (ArgumentException)
        {
            try
            {
                using var family = new FontFamily("Segoe UI");
                return new Font(family, pixelSize, FontStyle.Regular, GraphicsUnit.Pixel);
            }
            catch (ArgumentException)
            {
                var fallback = SystemFonts.MessageBoxFont ?? SystemFonts.DefaultFont;
                return new Font(fallback.FontFamily, pixelSize, FontStyle.Regular, GraphicsUnit.Pixel);
            }
        }
    }

    private static Font CreateCjkFont(float scale, float textScale)
    {
        var pixelSize = ComputeFontPixels(isCjk: true, scale, textScale);
        try
        {
            using var family = new FontFamily("Microsoft YaHei UI");
            return new Font(family, pixelSize, FontStyle.Regular, GraphicsUnit.Pixel);
        }
        catch (ArgumentException)
        {
            var systemFont = SystemFonts.MessageBoxFont ?? SystemFonts.DefaultFont;
            return new Font(systemFont.FontFamily, pixelSize, FontStyle.Regular, GraphicsUnit.Pixel);
        }
    }

    private Font FontFor(string text) => ContainsCjk(text) ? _cjkFont : _latinFont;

    private IntPtr HFontFor(string text) => ContainsCjk(text) ? _cjkHFont : _latinHFont;

    private void Present(Spec spec, Screen screen)
    {
        _holdTimer.Stop();

        var isSameMeterGroup = Visible
            && _phase != MotionPhase.Hidden
            && _phase != MotionPhase.ReplacingOut
            && _activeSpec.Meter is { Group.Length: > 0 } currentMeter
            && spec.Meter is { Group.Length: > 0 } nextMeter
            && string.Equals(currentMeter.Group, nextMeter.Group, StringComparison.Ordinal);

        if (isSameMeterGroup)
        {
            UpdateInPlace(spec, screen);
            return;
        }

        var shouldReplace = Visible
            && SystemInformation.UIEffectsEnabled
            && _phase is MotionPhase.SlidingIn or MotionPhase.Holding or MotionPhase.SlidingOut or MotionPhase.ReplacingOut;

        if (shouldReplace)
        {
            _pendingSpec = spec;
            if (_phase != MotionPhase.ReplacingOut)
            {
                _motionFromTop = Top;
                _motionFromAlpha = _contentAlpha;
                _phase = MotionPhase.ReplacingOut;
                _phaseStartTimestamp = Stopwatch.GetTimestamp();
                _animator.Start();
            }
            return;
        }

        _pendingSpec = null;
        ApplySpecAndSlideIn(spec, screen);
    }

    private void UpdateInPlace(Spec spec, Screen screen)
    {
        var previousProgress = _displayedProgress;
        _activeSpec = spec;

        var targetProgress = Math.Clamp(spec.Meter!.Value.Progress, 0.0, 1.0);
        if (SystemInformation.UIEffectsEnabled && Math.Abs(targetProgress - previousProgress) > 0.001)
        {
            _meterFromProgress = previousProgress;
            _meterTargetProgress = targetProgress;
            _meterStartTimestamp = Stopwatch.GetTimestamp();
            _meterAnimating = true;
        }
        else
        {
            _displayedProgress = targetProgress;
            _meterTargetProgress = targetProgress;
            _meterAnimating = false;
        }

        LayoutAndComputeAnchor(screen);

        if (_phase == MotionPhase.SlidingOut && SystemInformation.UIEffectsEnabled)
        {
            _motionFromTop = Top;
            _motionFromAlpha = _contentAlpha;
            _phase = MotionPhase.SlidingIn;
            _phaseStartTimestamp = Stopwatch.GetTimestamp();
        }
        else if (_phase != MotionPhase.SlidingIn)
        {
            Location = new Point(_restLeft, _restTop);
            SetVisualAlpha(1.0);
            _phase = MotionPhase.Holding;
            _holdTimer.Start();
        }
        else
        {
            Left = _restLeft;
        }

        if (_meterAnimating || _phase == MotionPhase.SlidingIn)
            _animator.Start();

        Invalidate();
    }

    private void ApplySpecAndSlideIn(Spec spec, Screen screen)
    {
        _activeSpec = spec;
        _displayedProgress = spec.Meter is { } meter ? Math.Clamp(meter.Progress, 0.0, 1.0) : 0.0;
        _meterTargetProgress = _displayedProgress;
        _meterAnimating = false;

        LayoutAndComputeAnchor(screen);

        if (!SystemInformation.UIEffectsEnabled)
        {
            _animator.Stop();
            _phase = MotionPhase.Holding;
            Location = new Point(_restLeft, _restTop);
            SetVisualAlpha(1.0);
            if (!Visible)
                ShowTopMostNoActivate();
            Invalidate();
            _holdTimer.Start();
            return;
        }

        var slideOffset = Scale(Metrics.NotificationSlideOffset);
        _motionFromTop = _restTop + slideOffset;
        _motionFromAlpha = 0.05;
        Location = new Point(_restLeft, _motionFromTop);
        SetVisualAlpha(_motionFromAlpha);

        if (!Visible)
            ShowTopMostNoActivate();

        Invalidate();
        _phase = MotionPhase.SlidingIn;
        _phaseStartTimestamp = Stopwatch.GetTimestamp();
        _animator.Start();
    }

    private void ShowTopMostNoActivate()
    {
        Show();
        if (IsHandleCreated)
        {
            SetWindowPos(
                Handle,
                HwndTopMost,
                0, 0, 0, 0,
                SwpNoMove | SwpNoSize | SwpNoActivate | SwpShowWindow);
        }
    }

    private void SetVisualAlpha(double alpha)
    {
        _contentAlpha = Math.Clamp(alpha, 0.0, 1.0);
        if (_useNativeBackdrop)
            ApplyNativeBackdropAlpha(_contentAlpha);
        else
            Opacity = Math.Clamp(LegacyShownOpacity * _contentAlpha, 0.0, LegacyShownOpacity);
    }

    private void LayoutAndComputeAnchor(Screen screen)
    {
        var size = MeasureCardSize(_activeSpec);
        if (_useNativeBackdrop)
        {
            // WM_NCCALCSIZE returns 0 so the full window bounds are the client surface; assigning
            // ClientSize would make WinForms inflate Size by the hidden WS_CAPTION + WS_THICKFRAME.
            if (Size != size)
                Size = size;
        }
        else
        {
            if (ClientSize != size)
                ClientSize = size;
            ApplyRoundedRegion();
        }

        var area = screen.WorkingArea;
        _restLeft = area.Left + (area.Width - Width) / 2;
        var defaultTop = area.Bottom - Scale(Metrics.NotificationBottomMargin) - Height;

        // If Windows' own bottom-centre volume/brightness flyout is currently visible, stack
        // cleanly above it so the shell's higher Z-order band never covers our notification.
        if (FindNativeFlyoutRect(screen) is { } nativeRect)
        {
            var overlapsVertically = defaultTop < nativeRect.Bottom && defaultTop + Height > nativeRect.Top;
            if (overlapsVertically)
                defaultTop = nativeRect.Top - Scale(Metrics.NotificationStackGap) - Height;
        }

        _restTop = Math.Clamp(defaultTop, area.Top, Math.Max(area.Top, area.Bottom - Height));
    }

    private Size MeasureCardSize(Spec spec)
    {
        var padX = Scale(Metrics.NotificationPaddingX);
        var padY = Scale(Metrics.NotificationPaddingY);
        var minHeight = Scale(Metrics.NotificationMinHeight);
        var maxWidth = Scale(Metrics.NotificationMaxWidth);
        var iconSize = Scale(Metrics.NotificationIconSize);
        var iconGap = Scale(Metrics.NotificationIconGap);
        var hasIcon = spec.Icon.HasValue;

        if (spec.Meter is { } meter)
        {
            var width = padX * 2 + Scale(Metrics.NotificationMeterWidth);
            if (hasIcon)
                width += iconSize + iconGap;

            var valueHeight = 0;
            if (!string.IsNullOrEmpty(meter.ValueText))
            {
                var valueSize = MeasureText(meter.ValueText, maxWidth, wrap: false);
                width += Scale(Metrics.NotificationMeterValueGap) + valueSize.Width + 2;
                valueHeight = valueSize.Height;
            }

            var height = Math.Max(minHeight, Math.Max(iconSize, valueHeight) + padY * 2);
            return new Size(Math.Min(maxWidth, width), height);
        }

        var iconGutter = hasIcon ? iconSize + iconGap : 0;
        var maxTextWidth = Math.Max(Scale(Metrics.MinLabelWidth), maxWidth - padX * 2 - iconGutter);
        var textSize = MeasureText(spec.Title, maxTextWidth, wrap: true);

        var cardWidth = Math.Min(maxWidth, padX * 2 + iconGutter + textSize.Width + 2);
        var cardHeight = Math.Max(minHeight, Math.Max(hasIcon ? iconSize : 0, textSize.Height) + padY * 2);
        return new Size(cardWidth, cardHeight);
    }

    private Size MeasureText(string text, int maxWidth, bool wrap)
    {
        if (string.IsNullOrEmpty(text))
            return Size.Empty;

        var dc = CreateCompatibleDC(IntPtr.Zero);
        if (dc != IntPtr.Zero)
        {
            var oldFont = SelectObject(dc, HFontFor(text));
            try
            {
                var rect = new NativeRect { Left = 0, Top = 0, Right = maxWidth, Bottom = 0 };
                var flags = DtCalcRect | DtNoPrefix | (wrap ? DtWordBreak : DtSingleLine);
                DrawTextW(dc, text, text.Length, ref rect, flags);
                return new Size(Math.Max(0, rect.Right - rect.Left), Math.Max(0, rect.Bottom - rect.Top));
            }
            finally
            {
                SelectObject(dc, oldFont);
                DeleteDC(dc);
            }
        }

        return TextRenderer.MeasureText(
            text,
            FontFor(text),
            new Size(maxWidth, 0),
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | (wrap ? TextFormatFlags.WordBreak : TextFormatFlags.SingleLine));
    }

    private void PaintNativeSurface()
    {
        var hdc = BeginPaint(Handle, out var paint);
        try
        {
            var size = Size;
            if (size.Width <= 0 || size.Height <= 0)
                return;

            if (!EnsureDibSurface(hdc, size))
                return;

            var padX = Scale(Metrics.NotificationPaddingX);
            var padY = Scale(Metrics.NotificationPaddingY);
            var iconSize = Scale(Metrics.NotificationIconSize);
            var iconGap = Scale(Metrics.NotificationIconGap);
            var foreground = ForegroundColor();
            var cursorX = padX;

            using (var bitmap = new Bitmap(size.Width, size.Height, size.Width * 4, PixelFormat.Format32bppPArgb, _dibBits))
            using (var graphics = Graphics.FromImage(bitmap))
            {
                graphics.Clear(Color.Transparent);
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;

                if (_activeSpec.Icon is { } icon)
                {
                    var iconBounds = new Rectangle(cursorX, (size.Height - iconSize) / 2, iconSize, iconSize);
                    PanelIcons.Draw(graphics, icon, iconBounds, foreground, IconStrokeWidth);
                    cursorX += iconSize + iconGap;
                }

                if (_activeSpec.Meter is not null)
                {
                    var barWidth = Scale(Metrics.NotificationMeterWidth);
                    var barHeight = Math.Max(4, Scale(Metrics.NotificationMeterHeight));
                    var barY = (size.Height - barHeight) / 2F;
                    FillPill(graphics, new RectangleF(cursorX, barY, barWidth, barHeight), TrackColor());

                    var fillFraction = Math.Clamp(_displayedProgress, 0.0, 1.0);
                    if (fillFraction > 0.001)
                    {
                        var fillWidth = Math.Max(barHeight, (float)(barWidth * fillFraction));
                        FillPill(graphics, new RectangleF(cursorX, barY, Math.Min(barWidth, fillWidth), barHeight), _accentColor);
                    }
                }
            }

            // Draw text via uxtheme DrawThemeTextEx(DTT_COMPOSITED) on the same 32bpp DIB so
            // Windows renders native ClearType glyphs with proper alpha onto the Acrylic glass.
            if (_activeSpec.Meter is { } meter)
            {
                if (!string.IsNullOrEmpty(meter.ValueText))
                {
                    var valueX = cursorX + Scale(Metrics.NotificationMeterWidth) + Scale(Metrics.NotificationMeterValueGap);
                    var rect = new NativeRect
                    {
                        Left = valueX,
                        Top = 0,
                        Right = Math.Max(valueX + 1, size.Width - padX + 2),
                        Bottom = size.Height
                    };
                    DrawCompositedText(_dibDc, meter.ValueText, rect, wrap: false, foreground);
                }
            }
            else if (!string.IsNullOrEmpty(_activeSpec.Title))
            {
                var availableWidth = Math.Max(1, size.Width - cursorX - padX + 2);
                var singleLine = MeasureText(_activeSpec.Title, int.MaxValue, wrap: false);
                if (singleLine.Width <= availableWidth)
                {
                    // Use the same DtSingleLine | DtVCenter path as meter value labels so single-line
                    // toggle pills (microphone, camera, performance mode) align vertically identically.
                    var rect = new NativeRect
                    {
                        Left = cursorX,
                        Top = 0,
                        Right = cursorX + availableWidth,
                        Bottom = size.Height
                    };
                    DrawCompositedText(_dibDc, _activeSpec.Title, rect, wrap: false, foreground);
                }
                else
                {
                    var measured = MeasureText(_activeSpec.Title, availableWidth, wrap: true);
                    var top = Math.Max(padY, (size.Height - measured.Height) / 2);
                    var rect = new NativeRect
                    {
                        Left = cursorX,
                        Top = top,
                        Right = cursorX + availableWidth,
                        Bottom = Math.Min(size.Height, top + measured.Height + 2)
                    };
                    DrawCompositedText(_dibDc, _activeSpec.Title, rect, wrap: true, foreground);
                }
            }

            if (_contentAlpha < 0.995)
                ScaleDibPremultipliedAlpha(_dibBits, size.Width * size.Height, _contentAlpha);

            BitBlt(hdc, 0, 0, size.Width, size.Height, _dibDc, 0, 0, SrcCopy);
        }
        finally
        {
            EndPaint(Handle, ref paint);
        }
    }

    private void DrawCompositedText(IntPtr dc, string text, NativeRect rect, bool wrap, Color color)
    {
        if (_themeHandle != IntPtr.Zero)
        {
            var oldFont = SelectObject(dc, HFontFor(text));
            try
            {
                var options = new DttOpts
                {
                    Size = Marshal.SizeOf<DttOpts>(),
                    Flags = DttTextColor | DttComposited,
                    TextColor = (uint)(color.R | (color.G << 8) | (color.B << 16))
                };
                var flags = DtLeft | DtNoPrefix | DtEndEllipsis | (wrap ? DtWordBreak : DtSingleLine | DtVCenter);
                if (DrawThemeTextEx(_themeHandle, dc, 0, 0, text, text.Length, flags, ref rect, ref options) == 0)
                    return;
            }
            finally
            {
                SelectObject(dc, oldFont);
            }
        }

        // Fallback if uxtheme is unavailable (e.g. classic/high-contrast session).
        using var bitmap = new Bitmap(_dibSize.Width, _dibSize.Height, _dibSize.Width * 4, PixelFormat.Format32bppPArgb, _dibBits);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        using var brush = new SolidBrush(color);
        using var format = CreateStringFormat(wrap);
        if (!wrap)
            format.LineAlignment = StringAlignment.Center;
        graphics.DrawString(
            text,
            FontFor(text),
            brush,
            new RectangleF(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top),
            format);
    }

    private static unsafe void ScaleDibPremultipliedAlpha(IntPtr bits, int pixelCount, double alpha)
    {
        var scale = (int)Math.Clamp(Math.Round(alpha * 256.0), 0, 256);
        if (scale >= 256)
            return;

        var ptr = (byte*)bits;
        var byteCount = pixelCount * 4;
        for (var i = 0; i < byteCount; i++)
            ptr[i] = (byte)((ptr[i] * scale) >> 8);
    }

    private bool EnsureDibSurface(IntPtr hdc, Size size)
    {
        if (_dibDc != IntPtr.Zero && _dibSize == size)
            return true;

        ReleaseDibSurface();

        var header = new BitmapInfoHeader
        {
            Size = Marshal.SizeOf<BitmapInfoHeader>(),
            Width = size.Width,
            Height = -size.Height, // top-down 32bpp DIB
            Planes = 1,
            BitCount = 32,
            Compression = 0
        };

        var dc = CreateCompatibleDC(hdc);
        if (dc == IntPtr.Zero)
            return false;

        var bitmap = CreateDIBSection(dc, ref header, 0, out var bits, IntPtr.Zero, 0);
        if (bitmap == IntPtr.Zero || bits == IntPtr.Zero)
        {
            if (bitmap != IntPtr.Zero)
                DeleteObject(bitmap);
            DeleteDC(dc);
            return false;
        }

        _dibDc = dc;
        _dibBitmap = bitmap;
        _dibOldBitmap = SelectObject(dc, bitmap);
        _dibBits = bits;
        _dibSize = size;
        return true;
    }

    private void ReleaseDibSurface()
    {
        if (_dibDc != IntPtr.Zero)
        {
            if (_dibOldBitmap != IntPtr.Zero)
                SelectObject(_dibDc, _dibOldBitmap);
            if (_dibBitmap != IntPtr.Zero)
                DeleteObject(_dibBitmap);
            DeleteDC(_dibDc);
        }

        _dibDc = IntPtr.Zero;
        _dibBitmap = IntPtr.Zero;
        _dibOldBitmap = IntPtr.Zero;
        _dibBits = IntPtr.Zero;
        _dibSize = Size.Empty;
    }

    private void RenderLegacyContent(Graphics graphics, Size size)
    {
        var padX = Scale(Metrics.NotificationPaddingX);
        var padY = Scale(Metrics.NotificationPaddingY);
        var iconSize = Scale(Metrics.NotificationIconSize);
        var iconGap = Scale(Metrics.NotificationIconGap);
        var foreground = ForegroundColor();

        var cursorX = padX;
        if (_activeSpec.Icon is { } icon)
        {
            var iconBounds = new Rectangle(cursorX, (size.Height - iconSize) / 2, iconSize, iconSize);
            PanelIcons.Draw(graphics, icon, iconBounds, foreground, IconStrokeWidth);
            cursorX += iconSize + iconGap;
        }

        if (_activeSpec.Meter is { } meter)
        {
            var barWidth = Scale(Metrics.NotificationMeterWidth);
            var barHeight = Math.Max(4, Scale(Metrics.NotificationMeterHeight));
            var barY = (size.Height - barHeight) / 2F;
            FillPill(graphics, new RectangleF(cursorX, barY, barWidth, barHeight), TrackColor());

            var fillFraction = Math.Clamp(_displayedProgress, 0.0, 1.0);
            if (fillFraction > 0.001)
            {
                var fillWidth = Math.Max(barHeight, (float)(barWidth * fillFraction));
                FillPill(graphics, new RectangleF(cursorX, barY, Math.Min(barWidth, fillWidth), barHeight), _accentColor);
            }

            if (!string.IsNullOrEmpty(meter.ValueText))
            {
                using var format = CreateStringFormat(wrap: false);
                var font = FontFor(meter.ValueText);
                var valueX = cursorX + barWidth + Scale(Metrics.NotificationMeterValueGap);
                var valueSize = graphics.MeasureString(meter.ValueText, font, PointF.Empty, format);
                var valueY = (size.Height - valueSize.Height) / 2F;
                using var brush = new SolidBrush(foreground);
                graphics.DrawString(meter.ValueText, font, brush, valueX, valueY, format);
            }

            return;
        }

        var availableWidth = Math.Max(1, size.Width - cursorX - padX);
        using var textFormat = CreateStringFormat(wrap: true);
        var titleFont = FontFor(_activeSpec.Title);
        var textSize = graphics.MeasureString(_activeSpec.Title, titleFont, new SizeF(availableWidth, 0), textFormat);
        var textTop = Math.Max(padY, (size.Height - textSize.Height) / 2F);
        var textRect = new RectangleF(cursorX, textTop, availableWidth, Math.Max(textSize.Height, size.Height - textTop));
        using var textBrush = new SolidBrush(foreground);
        graphics.DrawString(_activeSpec.Title, titleFont, textBrush, textRect, textFormat);
    }

    private static StringFormat CreateStringFormat(bool wrap)
    {
        var format = (StringFormat)StringFormat.GenericTypographic.Clone();
        format.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;
        if (!wrap)
            format.FormatFlags |= StringFormatFlags.NoWrap;
        format.Trimming = StringTrimming.EllipsisCharacter;
        return format;
    }

    private static void FillPill(Graphics graphics, RectangleF rect, Color color)
    {
        if (rect.Width <= 0 || rect.Height <= 0)
            return;

        var radius = Math.Min(rect.Height / 2F, rect.Width / 2F);
        var diameter = radius * 2F;
        using var path = new GraphicsPath();
        path.AddArc(rect.Left, rect.Top, diameter, diameter, 180, 90);
        path.AddArc(rect.Right - diameter, rect.Top, diameter, diameter, 270, 90);
        path.AddArc(rect.Right - diameter, rect.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(rect.Left, rect.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        using var brush = new SolidBrush(color);
        graphics.FillPath(brush, path);
    }

    private void ApplyRoundedRegion()
    {
        if (ClientSize == _lastRegionSize && Region is not null)
            return;

        _lastRegionSize = ClientSize;
        using var path = CreateCardPath(0);
        var previous = Region;
        Region = new Region(path);
        previous?.Dispose();
    }

    private GraphicsPath CreateCardPath(int inset)
    {
        var radius = Math.Max(1, Math.Min(ClientSize.Height / 2, Scale(Metrics.NotificationRadius)) - inset);
        var left = inset;
        var top = inset;
        var right = ClientSize.Width - inset - 1;
        var bottom = ClientSize.Height - inset - 1;
        var diameter = radius * 2;

        var path = new GraphicsPath();
        path.AddArc(left, top, diameter, diameter, 180, 90);
        path.AddArc(right - diameter, top, diameter, diameter, 270, 90);
        path.AddArc(right - diameter, bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(left, bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    private void OnHoldTimerTick(object? sender, EventArgs eventArgs)
    {
        _holdTimer.Stop();
        if (_phase != MotionPhase.Holding)
            return;

        if (!SystemInformation.UIEffectsEnabled)
        {
            Dismiss();
            return;
        }

        _motionFromTop = Top;
        _motionFromAlpha = _contentAlpha;
        _phase = MotionPhase.SlidingOut;
        _phaseStartTimestamp = Stopwatch.GetTimestamp();
        _animator.Start();
    }

    private void OnAnimationFrame(long _)
    {
        if (IsDisposed)
            return;

        var keepAnimating = false;
        var needsRepaint = false;

        if (_meterAnimating)
        {
            var meterProgress = Math.Clamp(
                ElapsedMilliseconds(_meterStartTimestamp) / (double)MeterAnimationMilliseconds, 0.0, 1.0);
            var eased = Motion.SlideIn.Ease(meterProgress);
            _displayedProgress = _meterFromProgress + (_meterTargetProgress - _meterFromProgress) * eased;
            needsRepaint = true;
            if (meterProgress < 1.0)
                keepAnimating = true;
            else
            {
                _displayedProgress = _meterTargetProgress;
                _meterAnimating = false;
            }
        }

        switch (_phase)
        {
            case MotionPhase.SlidingIn:
            {
                var progress = Math.Clamp(
                    ElapsedMilliseconds(_phaseStartTimestamp) / (double)SlideInDurationMilliseconds, 0.0, 1.0);
                var eased = Motion.SlideIn.Ease(progress);
                var top = (int)Math.Round(_motionFromTop + (_restTop - _motionFromTop) * eased);
                var alpha = _motionFromAlpha + (1.0 - _motionFromAlpha) * eased;
                Location = new Point(_restLeft, top);
                SetVisualAlpha(alpha);
                needsRepaint = true;

                if (progress < 1.0)
                {
                    keepAnimating = true;
                }
                else
                {
                    Location = new Point(_restLeft, _restTop);
                    SetVisualAlpha(1.0);
                    _phase = MotionPhase.Holding;
                    _holdTimer.Start();
                }
                break;
            }

            case MotionPhase.SlidingOut:
            {
                var progress = Math.Clamp(
                    ElapsedMilliseconds(_phaseStartTimestamp) / (double)SlideOutDurationMilliseconds, 0.0, 1.0);
                var eased = Motion.SlideOut.Ease(progress);
                var targetTop = _restTop + Scale(Metrics.NotificationSlideOffset);
                var top = (int)Math.Round(_motionFromTop + (targetTop - _motionFromTop) * eased);
                var alpha = _motionFromAlpha * (1.0 - eased);
                Location = new Point(_restLeft, top);
                SetVisualAlpha(alpha);
                needsRepaint = true;

                if (progress < 1.0)
                {
                    keepAnimating = true;
                }
                else
                {
                    FinishHide();
                    return;
                }
                break;
            }

            case MotionPhase.ReplacingOut:
            {
                var progress = Math.Clamp(
                    ElapsedMilliseconds(_phaseStartTimestamp) / (double)ReplaceOutDurationMilliseconds, 0.0, 1.0);
                var eased = Motion.SlideOut.Ease(progress);
                var targetTop = _restTop + Scale(Metrics.NotificationSlideOffset);
                var top = (int)Math.Round(_motionFromTop + (targetTop - _motionFromTop) * eased);
                var alpha = _motionFromAlpha * (1.0 - eased);
                Location = new Point(_restLeft, top);
                SetVisualAlpha(alpha);
                needsRepaint = true;

                if (progress < 1.0)
                {
                    keepAnimating = true;
                }
                else if (_pendingSpec is { } next)
                {
                    _pendingSpec = null;
                    ApplySpecAndSlideIn(next, Screen.FromPoint(Cursor.Position));
                    return;
                }
                else
                {
                    FinishHide();
                    return;
                }
                break;
            }
        }

        if (needsRepaint && Visible)
            Invalidate();

        if (!keepAnimating)
            _animator.Stop();
    }

    /// <summary>
    /// Best-effort read-only check for a visible Windows 11 hardware indicator flyout
    /// (volume/brightness pill hosted by ShellHost / ShellExperienceHost / explorer)
    /// occupying the bottom-centre area of <paramref name="screen"/>.
    /// </summary>
    private Rectangle? FindNativeFlyoutRect(Screen screen)
    {
        if (!_useNativeBackdrop)
            return null;

        var area = screen.WorkingArea;
        var centerX = area.Left + area.Width / 2;
        var minWidth = Scale(100);
        var maxWidth = Scale(460);
        var minHeight = Scale(28);
        var maxHeight = Scale(110);
        var maxCenterDrift = Scale(80);
        var maxBottomDistance = Scale(160);
        var ownHandle = IsHandleCreated ? Handle : IntPtr.Zero;

        Rectangle? found = null;
        var className = new StringBuilder(64);
        var exePath = new StringBuilder(260);

        EnumWindows((hwnd, _) =>
        {
            if (hwnd == ownHandle || !IsWindowVisible(hwnd))
                return true;

            if (!GetWindowRect(hwnd, out var rect))
                return true;

            var width = rect.Right - rect.Left;
            var height = rect.Bottom - rect.Top;
            if (width < minWidth || width > maxWidth || height < minHeight || height > maxHeight)
                return true;

            var windowCenterX = (rect.Left + rect.Right) / 2;
            if (Math.Abs(windowCenterX - centerX) > maxCenterDrift)
                return true;

            if (rect.Bottom > area.Bottom + Scale(12) || area.Bottom - rect.Bottom > maxBottomDistance)
                return true;

            className.Clear();
            if (GetClassName(hwnd, className, className.Capacity) <= 0)
                return true;

            var cls = className.ToString();
            if (cls is not ("XamlExplorerHostIslandWindow"
                or "Xaml_WindowedPopupClass"
                or "Windows.UI.Core.CoreWindow"
                or "NativeHWNDHost"))
                return true;

            if (DwmGetWindowAttribute(hwnd, DwmwaCloaked, out var cloaked, sizeof(int)) == 0 && cloaked != 0)
                return true;

            if (!IsShellFlyoutProcess(hwnd, exePath))
                return true;

            found = Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
            return false;
        }, IntPtr.Zero);

        return found;
    }

    private static bool IsShellFlyoutProcess(IntPtr hwnd, StringBuilder pathBuffer)
    {
        _ = GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0)
            return false;

        var process = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (process == IntPtr.Zero)
            return false;

        try
        {
            pathBuffer.Clear();
            var capacity = pathBuffer.Capacity;
            if (!QueryFullProcessImageName(process, 0, pathBuffer, ref capacity))
                return false;

            var fileName = Path.GetFileName(pathBuffer.ToString());
            return fileName.Equals("ShellHost.exe", StringComparison.OrdinalIgnoreCase)
                || fileName.Equals("ShellExperienceHost.exe", StringComparison.OrdinalIgnoreCase)
                || fileName.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            CloseHandle(process);
        }
    }

    private static long ElapsedMilliseconds(long startTimestamp)
        => (Stopwatch.GetTimestamp() - startTimestamp) * 1000 / Stopwatch.Frequency;

    private void OnCardClick(object? sender, EventArgs eventArgs) => Dismiss();

    private void Dismiss() => FinishHide();

    private void FinishHide()
    {
        _holdTimer.Stop();
        _animator.Stop();
        _pendingSpec = null;
        _meterAnimating = false;
        _phase = MotionPhase.Hidden;
        Hide();

        if (_useNativeBackdrop)
        {
            // Windows 11 DWM permanently drops ACCENT_ENABLE_ACRYLICBLURBEHIND on an HWND
            // after ShowWindow(SW_HIDE), leaving subsequent shows solid black. Disposing on
            // hide guarantees a fresh HWND (and releases idle DIB/thread resources) next time.
            if (ReferenceEquals(_current, this))
                _current = null;
            if (IsHandleCreated && !IsDisposed)
            {
                try
                {
                    BeginInvoke(() =>
                    {
                        if (!IsDisposed)
                            Dispose();
                    });
                }
                catch (InvalidOperationException)
                {
                    Dispose();
                }
            }
        }
        else
        {
            SetVisualAlpha(1.0);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _holdTimer.Tick -= OnHoldTimerTick;
            _holdTimer.Dispose();
            _animator.Dispose();
            if (_latinHFont != IntPtr.Zero)
            {
                DeleteObject(_latinHFont);
                _latinHFont = IntPtr.Zero;
            }
            if (_cjkHFont != IntPtr.Zero)
            {
                DeleteObject(_cjkHFont);
                _cjkHFont = IntPtr.Zero;
            }
            _latinFont.Dispose();
            _cjkFont.Dispose();
            Region?.Dispose();
            Region = null;
            if (_themeHandle != IntPtr.Zero)
            {
                CloseThemeData(_themeHandle);
                _themeHandle = IntPtr.Zero;
            }
            ReleaseDibSurface();
        }

        base.Dispose(disposing);
    }
}
