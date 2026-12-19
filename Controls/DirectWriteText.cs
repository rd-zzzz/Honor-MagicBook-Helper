using System.Runtime.InteropServices;

namespace HonorMagicBookHelper;

/// <summary>
/// Minimal zero-dependency Direct2D + DirectWrite text measurer and renderer for 32bpp
/// premultiplied DIB surfaces (<see cref="NotificationOverlay"/>).
///
/// Using DirectWrite (<c>dwrite.dll</c> + <c>d2d1.dll</c>) with grayscale antialiasing matches
/// Windows 11's native XAML flyouts and Chromium/Electron apps: smooth unhinted stem weights,
/// automatic font-linking from Segoe UI Variable Text to Microsoft YaHei for CJK glyphs, and
/// crisp premultiplied alpha output directly onto DWM Acrylic glass without GDI hinting artifacts.
///
/// The vtable slots called below were checked against the Windows SDK's recompiled IDL headers
/// (microsoft/win32metadata, generation/WinSDK/RecompiledIdlHeaders) and must not be
/// "corrected" from memory: the number only comes out right when every method is counted.
/// ID2D1Factory inherits IUnknown directly and has fourteen of its own, which puts
/// CreateDCRenderTarget at 16. ID2D1RenderTarget inherits ID2D1Resource, so
/// CreateSolidColorBrush is 8, DrawTextLayout 28, SetTextAntialiasMode 34, BeginDraw 48 and
/// EndDraw 49, and ID2D1DCRenderTarget::BindDC is 57. IDWriteFactory::CreateTextFormat is 15,
/// CreateTextLayout 18 and CreateEllipsisTrimmingSign 20; IDWriteTextFormat::SetParagraphAlignment
/// is 4, SetWordWrapping 5 and SetTrimming 9, and IDWriteTextLayout::GetMetrics is 60.
/// </summary>
internal sealed unsafe class DirectWriteText : IDisposable
{
    private const uint D2D1FactoryTypeSingleThreaded = 0;
    private const uint DWriteFactoryTypeShared = 0;
    private const uint DxgiFormatB8G8R8A8Unorm = 87;
    private const uint D2D1AlphaModePremultiplied = 1;
    private const uint D2D1TextAntialiasModeGrayscale = 2;
    private const uint DWriteFontWeightRegular = 400;
    private const uint DWriteFontStyleNormal = 0;
    private const uint DWriteFontStretchNormal = 5;
    private const uint DWriteWordWrappingWrap = 0;
    private const uint DWriteWordWrappingNoWrap = 1;
    private const uint DWriteParagraphAlignmentNear = 0;
    private const uint DWriteParagraphAlignmentCenter = 2;
    private const uint DWriteTrimmingGranularityCharacter = 1;
    private const uint D2D1DrawTextOptionsClip = 0x00000002;

    private static Guid IidD2D1Factory = new("06152247-6f50-465a-9245-118bfd3b6007");
    private static Guid IidDWriteFactory = new("b859ee5a-d838-4b5b-a2e8-1adc7d93db48");

    private IntPtr _d2dFactory;
    private IntPtr _dwFactory;
    private IntPtr _dcTarget;
    private IntPtr _wrapFormat;
    private IntPtr _singleLineFormat;
    private IntPtr _ellipsisSign;
    private bool _disposed;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point2F
    {
        public float X;
        public float Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ColorF
    {
        public float R;
        public float G;
        public float B;
        public float A;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D2D1PixelFormat
    {
        public uint Format;
        public uint AlphaMode;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D2D1RenderTargetProperties
    {
        public uint Type;
        public D2D1PixelFormat PixelFormat;
        public float DpiX;
        public float DpiY;
        public uint Usage;
        public uint MinLevel;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DWriteTrimming
    {
        public uint Granularity;
        public uint Delimiter;
        public uint DelimiterCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DWriteTextMetrics
    {
        public float Left;
        public float Top;
        public float Width;
        public float WidthIncludingTrailingWhitespace;
        public float Height;
        public float LayoutWidth;
        public float LayoutHeight;
        public uint MaxBidiReorderingDepth;
        public uint LineCount;
    }

    [DllImport("d2d1.dll")]
    private static extern int D2D1CreateFactory(
        uint factoryType, ref Guid riid, IntPtr factoryOptions, out IntPtr factory);

    [DllImport("dwrite.dll")]
    private static extern int DWriteCreateFactory(
        uint factoryType, ref Guid iid, out IntPtr factory);

    internal static DirectWriteText? TryCreate(float fontPixels)
    {
        var instance = new DirectWriteText();
        if (instance.Initialize(fontPixels))
            return instance;

        instance.Dispose();
        return null;
    }

    private DirectWriteText()
    {
    }

    private bool Initialize(float fontPixels)
    {
        try
        {
            if (D2D1CreateFactory(D2D1FactoryTypeSingleThreaded, ref IidD2D1Factory, IntPtr.Zero, out _d2dFactory) != 0)
                return false;

            if (DWriteCreateFactory(DWriteFactoryTypeShared, ref IidDWriteFactory, out _dwFactory) != 0)
                return false;

            var props = new D2D1RenderTargetProperties
            {
                Type = 0,
                PixelFormat = new D2D1PixelFormat
                {
                    Format = DxgiFormatB8G8R8A8Unorm,
                    AlphaMode = D2D1AlphaModePremultiplied
                },
                DpiX = 96F,
                DpiY = 96F
            };

            // ID2D1Factory::CreateDCRenderTarget (vtable slot 16)
            var createDcRt = (delegate* unmanaged[Stdcall]<IntPtr, D2D1RenderTargetProperties*, IntPtr*, int>)(*(void***)_d2dFactory)[16];
            IntPtr target;
            if (createDcRt(_d2dFactory, &props, &target) != 0 || target == IntPtr.Zero)
                return false;
            _dcTarget = target;

            // Segoe UI Variable Text on Windows 11 (auto-links CJK to Microsoft YaHei via DirectWrite);
            // falls back cleanly to Segoe UI on Windows 10.
            var family = HasFontFamily("Segoe UI Variable Text") ? "Segoe UI Variable Text" : "Segoe UI";
            _singleLineFormat = CreateTextFormat(family, fontPixels, wrap: false, centerVertically: true);
            _wrapFormat = CreateTextFormat(family, fontPixels, wrap: true, centerVertically: false);
            if (_singleLineFormat == IntPtr.Zero || _wrapFormat == IntPtr.Zero)
                return false;

            // IDWriteFactory::CreateEllipsisTrimmingSign (vtable slot 20)
            var createEllipsis = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)(*(void***)_dwFactory)[20];
            IntPtr sign;
            if (createEllipsis(_dwFactory, _singleLineFormat, &sign) == 0 && sign != IntPtr.Zero)
            {
                _ellipsisSign = sign;
                var trimming = new DWriteTrimming { Granularity = DWriteTrimmingGranularityCharacter };
                SetTrimming(_singleLineFormat, &trimming, _ellipsisSign);
                SetTrimming(_wrapFormat, &trimming, _ellipsisSign);
            }

            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    internal Size Measure(string text, float maxWidth, bool wrap)
    {
        if (_disposed || string.IsNullOrEmpty(text))
            return Size.Empty;

        var format = wrap ? _wrapFormat : _singleLineFormat;
        var layout = CreateTextLayout(text, format, Math.Max(1F, maxWidth), 4096F);
        if (layout == IntPtr.Zero)
            return Size.Empty;

        try
        {
            // IDWriteTextLayout::GetMetrics (vtable slot 60)
            var getMetrics = (delegate* unmanaged[Stdcall]<IntPtr, DWriteTextMetrics*, int>)(*(void***)layout)[60];
            DWriteTextMetrics metrics;
            if (getMetrics(layout, &metrics) != 0)
                return Size.Empty;

            return new Size(
                (int)Math.Ceiling(Math.Max(metrics.Width, metrics.WidthIncludingTrailingWhitespace)),
                (int)Math.Ceiling(metrics.Height));
        }
        finally
        {
            Release(layout);
        }
    }

    /// <summary>
    /// Draws <paramref name="text"/> onto the 32bpp premultiplied DIB currently selected into
    /// <paramref name="dibDc"/> without clearing existing pixels (vector icon / progress bar).
    /// </summary>
    internal bool Draw(IntPtr dibDc, Size surfaceSize, string text, Rectangle bounds, bool wrap, Color color)
    {
        if (_disposed || _dcTarget == IntPtr.Zero || string.IsNullOrEmpty(text)
            || bounds.Width <= 0 || bounds.Height <= 0)
            return false;

        var format = wrap ? _wrapFormat : _singleLineFormat;
        var layout = CreateTextLayout(text, format, bounds.Width, bounds.Height);
        if (layout == IntPtr.Zero)
            return false;

        IntPtr brush = IntPtr.Zero;
        try
        {
            // ID2D1DCRenderTarget::BindDC (vtable slot 57)
            var bindDc = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, NativeRect*, int>)(*(void***)_dcTarget)[57];
            var subRect = new NativeRect { Left = 0, Top = 0, Right = surfaceSize.Width, Bottom = surfaceSize.Height };
            if (bindDc(_dcTarget, dibDc, &subRect) != 0)
                return false;

            // ID2D1RenderTarget::CreateSolidColorBrush (vtable slot 8)
            var createBrush = (delegate* unmanaged[Stdcall]<IntPtr, ColorF*, IntPtr, IntPtr*, int>)(*(void***)_dcTarget)[8];
            var d2dColor = new ColorF
            {
                R = color.R / 255F,
                G = color.G / 255F,
                B = color.B / 255F,
                A = color.A / 255F
            };
            if (createBrush(_dcTarget, &d2dColor, IntPtr.Zero, &brush) != 0 || brush == IntPtr.Zero)
                return false;

            // BeginDraw=48, SetTextAntialiasMode=34, DrawTextLayout=28, EndDraw=49
            var beginDraw = (delegate* unmanaged[Stdcall]<IntPtr, void>)(*(void***)_dcTarget)[48];
            var setTextAA = (delegate* unmanaged[Stdcall]<IntPtr, uint, void>)(*(void***)_dcTarget)[34];
            var drawLayout = (delegate* unmanaged[Stdcall]<IntPtr, Point2F, IntPtr, IntPtr, uint, void>)(*(void***)_dcTarget)[28];
            var endDraw = (delegate* unmanaged[Stdcall]<IntPtr, ulong*, ulong*, int>)(*(void***)_dcTarget)[49];

            beginDraw(_dcTarget);
            setTextAA(_dcTarget, D2D1TextAntialiasModeGrayscale);
            drawLayout(_dcTarget, new Point2F { X = bounds.X, Y = bounds.Y }, layout, brush, D2D1DrawTextOptionsClip);
            ulong tag1, tag2;
            return endDraw(_dcTarget, &tag1, &tag2) == 0;
        }
        finally
        {
            Release(brush);
            Release(layout);
        }
    }

    private IntPtr CreateTextFormat(string family, float fontPixels, bool wrap, bool centerVertically)
    {
        // IDWriteFactory::CreateTextFormat (vtable slot 15)
        var createFmt = (delegate* unmanaged[Stdcall]<IntPtr, char*, IntPtr, uint, uint, uint, float, char*, IntPtr*, int>)(*(void***)_dwFactory)[15];
        var locale = System.Globalization.CultureInfo.CurrentUICulture.Name;
        if (string.IsNullOrEmpty(locale))
            locale = "en-US";

        IntPtr format;
        fixed (char* pFamily = family)
        fixed (char* pLocale = locale)
        {
            if (createFmt(
                    _dwFactory,
                    pFamily,
                    IntPtr.Zero,
                    DWriteFontWeightRegular,
                    DWriteFontStyleNormal,
                    DWriteFontStretchNormal,
                    fontPixels,
                    pLocale,
                    &format) != 0 || format == IntPtr.Zero)
                return IntPtr.Zero;
        }

        // SetParagraphAlignment=4, SetWordWrapping=5
        var setPara = (delegate* unmanaged[Stdcall]<IntPtr, uint, int>)(*(void***)format)[4];
        setPara(format, centerVertically ? DWriteParagraphAlignmentCenter : DWriteParagraphAlignmentNear);

        var setWrap = (delegate* unmanaged[Stdcall]<IntPtr, uint, int>)(*(void***)format)[5];
        setWrap(format, wrap ? DWriteWordWrappingWrap : DWriteWordWrappingNoWrap);

        return format;
    }

    private IntPtr CreateTextLayout(string text, IntPtr format, float maxWidth, float maxHeight)
    {
        // IDWriteFactory::CreateTextLayout (vtable slot 18)
        var createLayout = (delegate* unmanaged[Stdcall]<IntPtr, char*, uint, IntPtr, float, float, IntPtr*, int>)(*(void***)_dwFactory)[18];
        IntPtr layout;
        fixed (char* pText = text)
        {
            if (createLayout(_dwFactory, pText, (uint)text.Length, format, maxWidth, maxHeight, &layout) != 0)
                return IntPtr.Zero;
        }
        return layout;
    }

    private static void SetTrimming(IntPtr format, DWriteTrimming* trimming, IntPtr sign)
    {
        // IDWriteTextFormat::SetTrimming (vtable slot 9)
        var setTrimming = (delegate* unmanaged[Stdcall]<IntPtr, DWriteTrimming*, IntPtr, int>)(*(void***)format)[9];
        _ = setTrimming(format, trimming, sign);
    }

    private static bool HasFontFamily(string familyName)
    {
        try
        {
            using var family = new FontFamily(familyName);
            return family.Name.Equals(familyName, StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static void Release(IntPtr comObject)
    {
        if (comObject == IntPtr.Zero)
            return;

        var release = (delegate* unmanaged[Stdcall]<IntPtr, uint>)(*(void***)comObject)[2];
        release(comObject);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        Release(_ellipsisSign);
        _ellipsisSign = IntPtr.Zero;
        Release(_singleLineFormat);
        _singleLineFormat = IntPtr.Zero;
        Release(_wrapFormat);
        _wrapFormat = IntPtr.Zero;
        Release(_dcTarget);
        _dcTarget = IntPtr.Zero;
        Release(_dwFactory);
        _dwFactory = IntPtr.Zero;
        Release(_d2dFactory);
        _d2dFactory = IntPtr.Zero;
    }
}
