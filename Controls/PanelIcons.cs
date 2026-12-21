using System.Drawing.Drawing2D;

namespace HonorMagicBookHelper;

/// <summary>
/// The icons of the control panel. Every entry is drawn as a vector, so the panel no
/// longer depends on the Segoe MDL2 Assets font being installed, and an icon can say
/// what a setting is instead of borrowing a neighbouring glyph (the backlight used to
/// share the brightness sun, haptics the sliders of an unrelated setting).
/// </summary>
internal enum PanelIcon
{
    Overview,
    Battery,
    BatteryFull,
    Keyboard,
    Touch,
    Touchpad,
    TouchpadOff,
    Display,
    Bolt,
    BoltOff,
    Gear,
    Honor,
    Activity,
    Chip,
    Range,
    Backlight,
    BacklightOff,
    BacklightLow,
    BacklightHigh,
    Clock,
    Calendar,
    Haptics,
    HapticsLow,
    HapticsMedium,
    HapticsHigh,
    Edge,
    Pressure,
    ControlCenter,
    WindowCorner,
    Touchscreen,
    TouchscreenOff,
    RefreshRate,
    Shield,
    Sun,
    Moon,
    Speaker,
    Microphone,
    MicrophoneOff,
    Plug,
    Home,
    Briefcase,
    Suitcase,
    SpeedSlow,
    SpeedFast,
    PinTop,
    Fullscreen,
    Power,
    Restore,
    Open,
    Download,
    Chevron,
    ChevronDown,
    Thermometer,
    Fan,
    Memory,
    Disk,
    Network,
    Settings,
    Language,
    Theme,
    Notifications,
    Info,
    Log,
    Palette,
    UpdateCheck,
    Window,
    Trash,
    Awake,
    AwakeOff,
    Package,
    Camera,
    CameraOff,
    FnLock,
    WinKey,
    WinKeyOff,
    SelfTest,
    Copy,
    Close,
}

/// <summary>
/// Draws <see cref="PanelIcon"/> values on a 16-unit grid: one grid unit is one pixel
/// at 96 dpi when the icon is 16 pixels wide, and the stroke grows with the icon so
/// that a 24-pixel navigation icon keeps the proportions of a 16-pixel inline one.
///
/// Two paths are built per icon: geometry that is stroked (outlines, lines, arcs) and
/// geometry that is filled (the key dots, the battery charge, the wheels of a
/// suitcase). The geometry is authored in grid units and transformed once, which
/// keeps the icon definitions readable and lets the caller pass any rectangle.
/// </summary>
internal static class PanelIcons
{
    private const float GridSize = 16F;
    private const float StrokeWidth = 1.25F;

    /// <summary>
    /// Paints <paramref name="icon"/> centred in <paramref name="bounds"/>, using the
    /// shorter side as the icon size.
    /// </summary>
    internal static void Draw(Graphics graphics, PanelIcon icon, Rectangle bounds, Color color, float strokeWidth = StrokeWidth)
    {
        var size = Math.Min(bounds.Width, bounds.Height);
        if (size <= 0)
            return;

        using var stroke = new GraphicsPath();
        using var fill = new GraphicsPath();
        Build(icon, stroke, fill);

        var scale = size / GridSize;
        using (var move = new Matrix(scale, 0, 0, scale, bounds.X + (bounds.Width - size) / 2F, bounds.Y + (bounds.Height - size) / 2F))
        {
            stroke.Transform(move);
            fill.Transform(move);
        }

        var smoothing = graphics.SmoothingMode;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (var pen = new Pen(color, strokeWidth * scale)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round,
        })
            graphics.DrawPath(pen, stroke);
        using (var brush = new SolidBrush(color))
            graphics.FillPath(brush, fill);
        graphics.SmoothingMode = smoothing;
    }

    private static void Build(PanelIcon icon, GraphicsPath stroke, GraphicsPath fill)
    {
        switch (icon)
        {
            case PanelIcon.Overview: Overview(stroke, fill); break;
            case PanelIcon.Battery: Battery(stroke, fill); break;
            case PanelIcon.BatteryFull: BatteryFull(stroke, fill); break;
            case PanelIcon.Keyboard: Keyboard(stroke, fill); break;
            case PanelIcon.Touch: Touch(stroke, fill); break;
            case PanelIcon.Touchpad: Touchpad(stroke, fill); break;
            case PanelIcon.TouchpadOff: TouchpadOff(stroke, fill); break;
            case PanelIcon.Display: Monitor(stroke, fill); break;
            case PanelIcon.Bolt: Bolt(stroke, fill); break;
            case PanelIcon.BoltOff: BoltOff(stroke, fill); break;
            case PanelIcon.Gear: Gear(stroke, fill); break;
            case PanelIcon.Honor: Honor(stroke, fill); break;
            case PanelIcon.Activity: Activity(stroke, fill); break;
            case PanelIcon.Chip: Chip(stroke, fill); break;
            case PanelIcon.Range: Range(stroke, fill); break;
            case PanelIcon.Backlight: Backlight(stroke, fill); break;
            case PanelIcon.BacklightOff: KeyboardKeys(stroke, fill); break;
            case PanelIcon.BacklightLow: BacklightLow(stroke, fill); break;
            case PanelIcon.BacklightHigh: BacklightHigh(stroke, fill); break;
            case PanelIcon.Clock: Clock(stroke, fill); break;
            case PanelIcon.Calendar: Calendar(stroke, fill); break;
            case PanelIcon.Haptics: Haptics(stroke, fill); break;
            case PanelIcon.HapticsLow: HapticsCore(stroke, fill); break;
            case PanelIcon.HapticsMedium: HapticsMedium(stroke, fill); break;
            case PanelIcon.HapticsHigh: HapticsHigh(stroke, fill); break;
            case PanelIcon.Edge: Edge(stroke, fill); break;
            case PanelIcon.Pressure: Pressure(stroke, fill); break;
            case PanelIcon.ControlCenter: ControlCenter(stroke, fill); break;
            case PanelIcon.WindowCorner: WindowCorner(stroke, fill); break;
            case PanelIcon.Touchscreen: Touchscreen(stroke, fill); break;
            case PanelIcon.TouchscreenOff: TouchscreenOff(stroke, fill); break;
            case PanelIcon.RefreshRate: RefreshRate(stroke, fill); break;
            case PanelIcon.Shield: Shield(stroke, fill); break;
            case PanelIcon.Sun: Sun(stroke, fill); break;
            case PanelIcon.Moon: Moon(stroke, fill); break;
            case PanelIcon.Palette: Palette(stroke, fill); break;
            case PanelIcon.Speaker: Speaker(stroke, fill); break;
            case PanelIcon.Microphone: Microphone(stroke, fill); break;
            case PanelIcon.MicrophoneOff: MicrophoneOff(stroke, fill); break;
            case PanelIcon.Plug: Plug(stroke, fill); break;
            case PanelIcon.Home: Home(stroke, fill); break;
            case PanelIcon.Briefcase: Briefcase(stroke, fill); break;
            case PanelIcon.Suitcase: Suitcase(stroke, fill); break;
            case PanelIcon.SpeedSlow: SpeedSlow(stroke, fill); break;
            case PanelIcon.SpeedFast: SpeedFast(stroke, fill); break;
            case PanelIcon.PinTop: PinTop(stroke, fill); break;
            case PanelIcon.Fullscreen: Fullscreen(stroke, fill); break;
            case PanelIcon.Power: Power(stroke, fill); break;
            case PanelIcon.Restore: Restore(stroke, fill); break;
            case PanelIcon.Open: Open(stroke, fill); break;
            case PanelIcon.Download: Download(stroke, fill); break;
            case PanelIcon.Chevron: Chevron(stroke, fill); break;
            case PanelIcon.ChevronDown: ChevronDown(stroke, fill); break;
            case PanelIcon.Thermometer: Thermometer(stroke, fill); break;
            case PanelIcon.Fan: Fan(stroke, fill); break;
            case PanelIcon.Memory: Memory(stroke, fill); break;
            case PanelIcon.Disk: Disk(stroke, fill); break;
            case PanelIcon.Network: Network(stroke, fill); break;
            case PanelIcon.Settings: Settings(stroke, fill); break;
            case PanelIcon.Language: Language(stroke, fill); break;
            case PanelIcon.Theme: Theme(stroke, fill); break;
            case PanelIcon.Notifications: Notifications(stroke, fill); break;
            case PanelIcon.Info: Info(stroke, fill); break;
            case PanelIcon.Log: Log(stroke, fill); break;
            case PanelIcon.UpdateCheck: UpdateCheck(stroke, fill); break;
            case PanelIcon.Window: Window(stroke, fill); break;
            case PanelIcon.Trash: Trash(stroke, fill); break;
            case PanelIcon.Awake: Awake(stroke, fill); break;
            case PanelIcon.AwakeOff: AwakeOff(stroke, fill); break;
            case PanelIcon.Package: Package(stroke, fill); break;
            case PanelIcon.Camera: Camera(stroke, fill); break;
            case PanelIcon.CameraOff: CameraOff(stroke, fill); break;
            case PanelIcon.FnLock: FnLock(stroke, fill); break;
            case PanelIcon.WinKey: WinKey(stroke, fill); break;
            case PanelIcon.WinKeyOff: WinKeyOff(stroke, fill); break;
            case PanelIcon.SelfTest: SelfTest(stroke, fill); break;
            case PanelIcon.Copy: Copy(stroke, fill); break;
            case PanelIcon.Close: Close(stroke, fill); break;
        }
    }

    /// <summary>
    /// A check inside a circle: "check for updates" is a verification, and the refresh-rate
    /// icon (a monitor with two arrows) read as a display setting for a network action.
    /// </summary>
    private static void UpdateCheck(GraphicsPath stroke, GraphicsPath fill)
    {
        Circle(stroke, 8, 8, 5.8F);
        Polyline(stroke, 5.1F, 8.0F, 7.1F, 10.0F, 10.9F, 6.0F);
    }

    /// <summary>A window with a title bar: the page that places the panel.</summary>
    private static void Window(GraphicsPath stroke, GraphicsPath fill)
    {
        RoundedRect(stroke, 2, 3, 12, 10, 1.2F);
        Line(stroke, 2, 6, 14, 6);
    }

    private static void Line(GraphicsPath path, float x1, float y1, float x2, float y2)
    {
        path.StartFigure();
        path.AddLine(x1, y1, x2, y2);
    }

    private static void Polyline(GraphicsPath path, params float[] points)
    {
        path.StartFigure();
        for (var i = 0; i + 3 < points.Length; i += 2)
            path.AddLine(points[i], points[i + 1], points[i + 2], points[i + 3]);
    }

    private static void RoundedRect(GraphicsPath path, float x, float y, float width, float height, float radius)
    {
        var diameter = radius * 2;
        path.StartFigure();
        path.AddArc(x, y, diameter, diameter, 180, 90);
        path.AddArc(x + width - diameter, y, diameter, diameter, 270, 90);
        path.AddArc(x + width - diameter, y + height - diameter, diameter, diameter, 0, 90);
        path.AddArc(x, y + height - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
    }

    private static void Circle(GraphicsPath path, float centerX, float centerY, float radius)
    {
        path.StartFigure();
        path.AddEllipse(centerX - radius, centerY - radius, radius * 2, radius * 2);
    }

    private static void Dot(GraphicsPath path, float centerX, float centerY, float radius)
    {
        path.StartFigure();
        path.AddEllipse(centerX - radius, centerY - radius, radius * 2, radius * 2);
    }

    /// <summary>
    /// Adds an arc in the GDI+ convention: degrees, zero at three o'clock, positive
    /// clockwise on screen. A negative sweep bends the other way, which is how the
    /// left halves of the symmetric "vibration" icons are drawn.
    /// </summary>
    private static void Arc(GraphicsPath path, float centerX, float centerY, float radius, float startAngle, float sweepAngle)
    {
        path.StartFigure();
        path.AddArc(centerX - radius, centerY - radius, radius * 2, radius * 2, startAngle, sweepAngle);
    }

    private static void Overview(GraphicsPath stroke, GraphicsPath fill)
    {
        RoundedRect(stroke, 2, 2, 5, 5, 1);
        RoundedRect(stroke, 9, 2, 5, 5, 1);
        RoundedRect(stroke, 2, 9, 5, 5, 1);
        RoundedRect(stroke, 9, 9, 5, 5, 1);
    }

    private static void BatteryBody(GraphicsPath stroke, GraphicsPath fill)
    {
        RoundedRect(stroke, 1.5F, 4.5F, 11.5F, 7, 1.5F);
        RoundedRect(fill, 13.6F, 6.4F, 1.2F, 3.2F, 0.6F);
    }

    private static void Battery(GraphicsPath stroke, GraphicsPath fill)
    {
        BatteryBody(stroke, fill);
        RoundedRect(fill, 3.3F, 6.3F, 5, 3.4F, 0.6F);
    }

    private static void BatteryFull(GraphicsPath stroke, GraphicsPath fill)
    {
        BatteryBody(stroke, fill);
        RoundedRect(fill, 3.3F, 6.3F, 7.6F, 3.4F, 0.6F);
    }

    private static void Keyboard(GraphicsPath stroke, GraphicsPath fill)
    {
        RoundedRect(stroke, 1.5F, 4, 13, 8, 1.5F);
        Dot(fill, 4.6F, 6.9F, 0.7F);
        Dot(fill, 8, 6.9F, 0.7F);
        Dot(fill, 11.4F, 6.9F, 0.7F);
        Line(stroke, 5.4F, 9.6F, 10.6F, 9.6F);
    }

    /// <summary>Index finger tapping under a touch arc: covers both touchpad and touchscreen.</summary>
    private static void Touch(GraphicsPath stroke, GraphicsPath fill)
    {
        Arc(stroke, 8.0F, 5.6F, 3.2F, 210F, 120F);
        stroke.StartFigure();
        stroke.AddLine(6.8F, 10.6F, 6.8F, 5.6F);
        stroke.AddArc(6.8F, 4.4F, 2.4F, 2.4F, 180F, 180F);
        stroke.AddLine(9.2F, 5.6F, 9.2F, 8.4F);
        stroke.AddBezier(9.2F, 8.4F, 11.0F, 8.4F, 11.6F, 9.2F, 11.4F, 11.0F);
        stroke.AddBezier(11.4F, 11.0F, 11.2F, 12.8F, 10.3F, 13.8F, 8.6F, 13.8F);
        stroke.AddLine(8.6F, 13.8F, 6.8F, 13.8F);
        stroke.AddBezier(6.8F, 13.8F, 5.7F, 13.8F, 5.1F, 13.1F, 4.6F, 12.1F);
        stroke.AddLine(4.6F, 12.1F, 3.9F, 10.6F);
        stroke.AddArc(3.9F, 9.0F, 2.0F, 2.0F, 155F, 150F);
        stroke.AddLine(5.6F, 9.4F, 6.8F, 10.6F);
    }

    private static void Touchpad(GraphicsPath stroke, GraphicsPath fill)
    {
        RoundedRect(stroke, 2.0F, 3.2F, 12.0F, 9.6F, 1.5F);
        Line(stroke, 2.2F, 9.8F, 13.8F, 9.8F);
        Line(stroke, 8.0F, 9.8F, 8.0F, 12.8F);
    }

    private static void TouchpadOff(GraphicsPath stroke, GraphicsPath fill)
    {
        Touchpad(stroke, fill);
        Line(stroke, 2.2F, 2.2F, 13.8F, 13.8F);
    }

    private static void Monitor(GraphicsPath stroke, GraphicsPath fill)
    {
        RoundedRect(stroke, 1.5F, 2.5F, 13, 9, 1.2F);
        Line(stroke, 8, 11.5F, 8, 13.5F);
        Line(stroke, 5.4F, 13.5F, 10.6F, 13.5F);
    }

    private static void Bolt(GraphicsPath stroke, GraphicsPath fill)
    {
        stroke.StartFigure();
        stroke.AddLines([
            new PointF(9.3F, 1.8F), new PointF(4.2F, 8.9F), new PointF(7.6F, 8.9F),
            new PointF(6.8F, 14.2F), new PointF(11.9F, 7.1F), new PointF(8.5F, 7.1F),
        ]);
        stroke.CloseFigure();
    }

    private static void BoltOff(GraphicsPath stroke, GraphicsPath fill)
    {
        Bolt(stroke, fill);
        Line(stroke, 2.2F, 2.2F, 13.8F, 13.8F);
    }

    private static void Gear(GraphicsPath stroke, GraphicsPath fill)
    {
        // Eight teeth on a 6.4-unit outer radius and a 4.7-unit root radius; the tip
        // is narrower than the gap so the outline reads as a gear at 16 pixels, where
        // a plain circle with rays reads as a sun.
        stroke.StartFigure();
        stroke.AddLines([
            new PointF(12.56F, 6.86F), new PointF(14.32F, 7.00F), new PointF(14.32F, 9.00F), new PointF(12.56F, 9.14F),
            new PointF(12.03F, 10.42F), new PointF(13.18F, 11.76F), new PointF(11.76F, 13.18F), new PointF(10.42F, 12.03F),
            new PointF(9.14F, 12.56F), new PointF(9.00F, 14.32F), new PointF(7.00F, 14.32F), new PointF(6.86F, 12.56F),
            new PointF(5.58F, 12.03F), new PointF(4.24F, 13.18F), new PointF(2.82F, 11.76F), new PointF(3.97F, 10.42F),
            new PointF(3.44F, 9.14F), new PointF(1.68F, 9.00F), new PointF(1.68F, 7.00F), new PointF(3.44F, 6.86F),
            new PointF(3.97F, 5.58F), new PointF(2.82F, 4.24F), new PointF(4.24F, 2.82F), new PointF(5.58F, 3.97F),
            new PointF(6.86F, 3.44F), new PointF(7.00F, 1.68F), new PointF(9.00F, 1.68F), new PointF(9.14F, 3.44F),
            new PointF(10.42F, 3.97F), new PointF(11.76F, 2.82F), new PointF(13.18F, 4.24F), new PointF(12.03F, 5.58F),
        ]);
        stroke.CloseFigure();
        Circle(stroke, 8, 8, 1.9F);
    }

    private static void Chip(GraphicsPath stroke, GraphicsPath fill)
    {
        RoundedRect(stroke, 4.5F, 4.5F, 7, 7, 1);
        Line(stroke, 6.5F, 4.5F, 6.5F, 2.5F);
        Line(stroke, 9.5F, 4.5F, 9.5F, 2.5F);
        Line(stroke, 6.5F, 11.5F, 6.5F, 13.5F);
        Line(stroke, 9.5F, 11.5F, 9.5F, 13.5F);
        Line(stroke, 4.5F, 6.5F, 2.5F, 6.5F);
        Line(stroke, 4.5F, 9.5F, 2.5F, 9.5F);
        Line(stroke, 11.5F, 6.5F, 13.5F, 6.5F);
        Line(stroke, 11.5F, 9.5F, 13.5F, 9.5F);
        RoundedRect(fill, 7, 7, 2, 2, 0.4F);
    }

    private static void Range(GraphicsPath stroke, GraphicsPath fill)
    {
        Line(stroke, 2, 8, 3.7F, 8);
        Line(stroke, 7.1F, 8, 8.9F, 8);
        Line(stroke, 12.3F, 8, 14, 8);
        Circle(stroke, 5.4F, 8, 1.7F);
        Circle(stroke, 10.6F, 8, 1.7F);
    }

    /// <summary>The keyboard with its keys, shared by the three backlight levels.</summary>
    private static void KeyboardKeys(GraphicsPath stroke, GraphicsPath fill)
    {
        RoundedRect(stroke, 1.5F, 6.4F, 13, 7.2F, 1.4F);
        Dot(fill, 4.6F, 9.2F, 0.65F);
        Dot(fill, 8, 9.2F, 0.65F);
        Dot(fill, 11.4F, 9.2F, 0.65F);
        Line(stroke, 5.6F, 11.6F, 10.4F, 11.6F);
    }

    private static void Backlight(GraphicsPath stroke, GraphicsPath fill)
    {
        KeyboardKeys(stroke, fill);
        Line(stroke, 8.0F, 2.1F, 8.0F, 3.6F);
        Line(stroke, 4.8F, 3.1F, 5.6F, 4.2F);
        Line(stroke, 11.2F, 3.1F, 10.4F, 4.2F);
    }

    private static void BacklightLow(GraphicsPath stroke, GraphicsPath fill)
    {
        KeyboardKeys(stroke, fill);
        Line(stroke, 6.2F, 4.2F, 6.2F, 2.6F);
        Line(stroke, 9.8F, 4.2F, 9.8F, 2.6F);
    }

    private static void BacklightHigh(GraphicsPath stroke, GraphicsPath fill)
    {
        KeyboardKeys(stroke, fill);
        Line(stroke, 4.6F, 4.4F, 4.6F, 2.2F);
        Line(stroke, 8, 4.4F, 8, 2.2F);
        Line(stroke, 11.4F, 4.4F, 11.4F, 2.2F);
    }

    private static void Clock(GraphicsPath stroke, GraphicsPath fill)
    {
        Circle(stroke, 8, 8.5F, 5.5F);
        Polyline(stroke, 8, 5.4F, 8, 8.5F, 10.3F, 9.9F);
    }

    private static void Calendar(GraphicsPath stroke, GraphicsPath fill)
    {
        RoundedRect(stroke, 2, 3.4F, 12, 10.6F, 1.5F);
        Line(stroke, 5.4F, 1.8F, 5.4F, 4.6F);
        Line(stroke, 10.6F, 1.8F, 10.6F, 4.6F);
        Line(stroke, 2, 7, 14, 7);
        Line(stroke, 5.2F, 10.4F, 7, 10.4F);
        Line(stroke, 9, 10.4F, 10.8F, 10.4F);
    }

    private static void Haptics(GraphicsPath stroke, GraphicsPath fill)
    {
        RoundedRect(stroke, 5.6F, 5.6F, 4.8F, 4.8F, 1.2F);
        Arc(stroke, 6.73F, 8, 4.2F, 221.8F, -83.6F);
        Arc(stroke, 9.27F, 8, 4.2F, 318.2F, 83.6F);
        Arc(stroke, 6.82F, 8, 6.6F, 221.8F, -83.6F);
        Arc(stroke, 9.18F, 8, 6.6F, 318.2F, 83.6F);
    }

    /// <summary>A contact point with one pair of waves; the levels add further pairs.</summary>
    private static void HapticsCore(GraphicsPath stroke, GraphicsPath fill)
    {
        Dot(fill, 8, 8, 1.4F);
        Arc(stroke, 8, 8, 3, 220, -80);
        Arc(stroke, 8, 8, 3, 320, 80);
    }

    private static void HapticsMedium(GraphicsPath stroke, GraphicsPath fill)
    {
        HapticsCore(stroke, fill);
        Arc(stroke, 8, 8, 4.8F, 220, -80);
        Arc(stroke, 8, 8, 4.8F, 320, 80);
    }

    private static void HapticsHigh(GraphicsPath stroke, GraphicsPath fill)
    {
        HapticsMedium(stroke, fill);
        Arc(stroke, 8, 8, 6.6F, 220, -80);
        Arc(stroke, 8, 8, 6.6F, 320, 80);
    }

    private static void Edge(GraphicsPath stroke, GraphicsPath fill)
    {
        RoundedRect(stroke, 2.5F, 3.5F, 11, 9, 1.5F);
        Line(stroke, 4.7F, 11.4F, 4.7F, 5.4F);
        Polyline(stroke, 3.5F, 6.7F, 4.7F, 5.4F, 5.9F, 6.7F);
        Line(stroke, 11.3F, 11.4F, 11.3F, 5.4F);
        Polyline(stroke, 10.1F, 6.7F, 11.3F, 5.4F, 12.5F, 6.7F);
    }

    /// <summary>Downward press arrow onto a surface line: touchpad click force.</summary>
    private static void Pressure(GraphicsPath stroke, GraphicsPath fill)
    {
        Line(stroke, 8.0F, 2.4F, 8.0F, 9.4F);
        Polyline(stroke, 5.4F, 6.8F, 8.0F, 9.4F, 10.6F, 6.8F);
        Line(stroke, 2.6F, 12.6F, 13.4F, 12.6F);
    }

    /// <summary>A panel with two sliders: the Control Center that the edge swipe opens.</summary>
    private static void ControlCenter(GraphicsPath stroke, GraphicsPath fill)
    {
        RoundedRect(stroke, 2, 3.5F, 12, 9, 1.5F);
        Line(stroke, 4.6F, 6.3F, 11.4F, 6.3F);
        Dot(fill, 6.6F, 6.3F, 1);
        Line(stroke, 4.6F, 9.7F, 11.4F, 9.7F);
        Dot(fill, 9.4F, 9.7F, 1);
    }

    /// <summary>A window with an arrow to its top-right corner: close/minimize by a corner press.</summary>
    private static void WindowCorner(GraphicsPath stroke, GraphicsPath fill)
    {
        RoundedRect(stroke, 2.4F, 3.4F, 11.2F, 9.2F, 1.2F);
        Line(stroke, 2.4F, 6.4F, 13.6F, 6.4F);
        Line(stroke, 9.4F, 10.4F, 12.6F, 7.2F);
        Polyline(stroke, 12.6F, 9.9F, 12.6F, 7.2F, 9.9F, 7.2F);
    }

    private static void Touchscreen(GraphicsPath stroke, GraphicsPath fill)
    {
        Monitor(stroke, fill);
        Dot(fill, 8.0F, 7.2F, 1.2F);
        Arc(stroke, 8.0F, 7.2F, 2.7F, 220F, 100F);
    }

    private static void TouchscreenOff(GraphicsPath stroke, GraphicsPath fill)
    {
        Touchscreen(stroke, fill);
        Line(stroke, 2.2F, 2.2F, 13.8F, 13.8F);
    }

    private static void RefreshRate(GraphicsPath stroke, GraphicsPath fill)
    {
        Monitor(stroke, fill);
        Line(stroke, 4.8F, 6.2F, 11.2F, 6.2F);
        Polyline(stroke, 9.6F, 4.9F, 11.2F, 6.2F, 9.6F, 7.5F);
        Line(stroke, 11.2F, 8.6F, 4.8F, 8.6F);
        Polyline(stroke, 6.4F, 7.3F, 4.8F, 8.6F, 6.4F, 9.9F);
    }

    private static void Shield(GraphicsPath stroke, GraphicsPath fill)
    {
        stroke.StartFigure();
        stroke.AddLine(8, 1.8F, 13, 3.9F);
        stroke.AddLine(13, 3.9F, 13, 8.1F);
        stroke.AddBezier(13, 8.1F, 13, 11, 10.8F, 13.1F, 8, 14.2F);
        stroke.AddBezier(8, 14.2F, 5.2F, 13.1F, 3, 11, 3, 8.1F);
        stroke.AddLine(3, 8.1F, 3, 3.9F);
        stroke.CloseFigure();
    }

    /// <summary>Shield with a geometric H: HONOR background services and protection.</summary>
    private static void Honor(GraphicsPath stroke, GraphicsPath fill)
    {
        Shield(stroke, fill);
        Line(stroke, 6.2F, 5.6F, 6.2F, 10.2F);
        Line(stroke, 9.8F, 5.6F, 9.8F, 10.2F);
        Line(stroke, 6.2F, 7.9F, 9.8F, 7.9F);
    }

    /// <summary>Pulse waveform: live system status without duplicating the CPU thermometer.</summary>
    private static void Activity(GraphicsPath stroke, GraphicsPath fill)
    {
        Polyline(stroke, 1.8F, 8.4F, 4.3F, 8.4F, 5.9F, 4.2F, 8.3F, 11.8F, 10.1F, 7.0F, 11.3F, 8.4F, 14.2F, 8.4F);
    }

    /// <summary>
    /// Three overlapping dots - the three channels a colour space is made of. Drawn on the
    /// same 16-unit grid as the rest, so it sits next to them without redrawing.
    /// </summary>
    private static void Palette(GraphicsPath stroke, GraphicsPath fill)
    {
        Circle(stroke, 6.2F, 6.4F, 2.3F);
        Circle(stroke, 9.8F, 6.4F, 2.3F);
        Circle(stroke, 8.0F, 9.7F, 2.3F);
        fill.AddEllipse(5.5F, 5.7F, 1.4F, 1.4F);
        fill.AddEllipse(9.1F, 5.7F, 1.4F, 1.4F);
        fill.AddEllipse(7.3F, 9.0F, 1.4F, 1.4F);
    }

    private static void Sun(GraphicsPath stroke, GraphicsPath fill)
    {
        Circle(stroke, 8, 8, 2.6F);
        Line(stroke, 8, 1.8F, 8, 3.4F);
        Line(stroke, 8, 12.6F, 8, 14.2F);
        Line(stroke, 1.8F, 8, 3.4F, 8);
        Line(stroke, 12.6F, 8, 14.2F, 8);
        Line(stroke, 3.6F, 3.6F, 4.7F, 4.7F);
        Line(stroke, 11.3F, 11.3F, 12.4F, 12.4F);
        Line(stroke, 3.6F, 12.4F, 4.7F, 11.3F);
        Line(stroke, 11.3F, 4.7F, 12.4F, 3.6F);
    }

    private static void Microphone(GraphicsPath stroke, GraphicsPath fill)
    {
        // A capsule over a stand: the same 16-unit grid as the other icons.
        RoundedRect(stroke, 6.2F, 2.2F, 3.6F, 7.2F, 1.8F);
        stroke.StartFigure();
        stroke.AddArc(3.6F, 5.4F, 8.8F, 8.8F, 0, 180);
        Line(stroke, 8, 14.2F, 8, 15.4F);
        Line(stroke, 5.8F, 15.4F, 10.2F, 15.4F);
    }

    private static void MicrophoneOff(GraphicsPath stroke, GraphicsPath fill)
    {
        Microphone(stroke, fill);
        Line(stroke, 2.2F, 2.2F, 13.8F, 13.8F);
    }

    private static void Moon(GraphicsPath stroke, GraphicsPath fill)
    {
        // Outer circle with a smaller one cut out of its upper right: both arcs are
        // part of one figure, so the closing line joins them without a stray edge.
        stroke.StartFigure();
        // Shifted down by 0.4 units: with the inner circle at -0.14 the top of the moon
        // fell outside the 16-unit grid and was clipped at grid-sized icons.
        stroke.AddArc(2, 2.4F, 12, 12, 4.76F, 260.47F);
        stroke.AddArc(6.74F, 0.26F, 9.4F, 9.4F, 212.93F, -155.86F);
        stroke.CloseFigure();
    }

    private static void Speaker(GraphicsPath stroke, GraphicsPath fill)
    {
        stroke.StartFigure();
        stroke.AddLines([
            new PointF(2.4F, 6.2F), new PointF(5, 6.2F), new PointF(8.2F, 3.6F),
            new PointF(8.2F, 12.4F), new PointF(5, 9.8F), new PointF(2.4F, 9.8F),
        ]);
        stroke.CloseFigure();
        Arc(stroke, 8.586F, 8, 2.7F, 312.2F, 95.6F);
        Arc(stroke, 8.548F, 8, 5.2F, 316.2F, 87.6F);
    }

    private static void Plug(GraphicsPath stroke, GraphicsPath fill)
    {
        Line(stroke, 5.6F, 2.4F, 5.6F, 5.4F);
        Line(stroke, 10.4F, 2.4F, 10.4F, 5.4F);
        stroke.StartFigure();
        stroke.AddLine(4, 5.4F, 12, 5.4F);
        stroke.AddLine(12, 5.4F, 12, 8.4F);
        stroke.AddArc(4, 4.4F, 8, 8, 0, 180);
        stroke.CloseFigure();
        Line(stroke, 8, 12.4F, 8, 14.2F);
    }

    private static void Home(GraphicsPath stroke, GraphicsPath fill)
    {
        Polyline(stroke, 2.6F, 7.6F, 8, 3, 13.4F, 7.6F);
        Polyline(stroke, 4.2F, 6.2F, 4.2F, 13.5F, 11.8F, 13.5F, 11.8F, 6.2F);
    }

    private static void Briefcase(GraphicsPath stroke, GraphicsPath fill)
    {
        RoundedRect(stroke, 2, 5, 12, 8.4F, 1.2F);
        stroke.StartFigure();
        stroke.AddLine(5.8F, 5, 5.8F, 3.7F);
        stroke.AddArc(5.8F, 2.7F, 2, 2, 180, 90);
        stroke.AddLine(6.8F, 2.7F, 9.2F, 2.7F);
        stroke.AddArc(8.2F, 2.7F, 2, 2, 270, 90);
        stroke.AddLine(10.2F, 3.7F, 10.2F, 5);
        Line(stroke, 2, 9.2F, 14, 9.2F);
    }

    private static void Suitcase(GraphicsPath stroke, GraphicsPath fill)
    {
        RoundedRect(stroke, 4.2F, 4.8F, 7.6F, 8.2F, 1.2F);
        Polyline(stroke, 6.6F, 4.8F, 6.6F, 2.4F, 9.4F, 2.4F, 9.4F, 4.8F);
        Dot(fill, 5.9F, 14.2F, 0.7F);
        Dot(fill, 10.1F, 14.2F, 0.7F);
    }

    private static void SpeedSlow(GraphicsPath stroke, GraphicsPath fill)
        => Polyline(stroke, 6.4F, 4.6F, 10, 8, 6.4F, 11.4F);

    private static void SpeedFast(GraphicsPath stroke, GraphicsPath fill)
    {
        Polyline(stroke, 4.2F, 4.6F, 7.8F, 8, 4.2F, 11.4F);
        Polyline(stroke, 8.6F, 4.6F, 12.2F, 8, 8.6F, 11.4F);
    }

    /// <summary>Diagonal pushpin: always-on-top window toggle.</summary>
    private static void PinTop(GraphicsPath stroke, GraphicsPath fill)
    {
        Line(stroke, 9.8F, 2.6F, 13.4F, 6.2F);
        Line(stroke, 10.5F, 3.3F, 6.9F, 6.9F);
        Line(stroke, 12.7F, 5.5F, 9.1F, 9.1F);
        Line(stroke, 5.6F, 5.6F, 10.4F, 10.4F);
        Line(stroke, 8.0F, 8.0F, 3.0F, 13.0F);
    }

    private static void Fullscreen(GraphicsPath stroke, GraphicsPath fill)
    {
        Polyline(stroke, 2.6F, 6, 2.6F, 2.6F, 6, 2.6F);
        Polyline(stroke, 10, 2.6F, 13.4F, 2.6F, 13.4F, 6);
        Polyline(stroke, 13.4F, 10, 13.4F, 13.4F, 10, 13.4F);
        Polyline(stroke, 6, 13.4F, 2.6F, 13.4F, 2.6F, 10);
    }

    private static void Power(GraphicsPath stroke, GraphicsPath fill)
    {
        Line(stroke, 8, 2.4F, 8, 7.6F);
        Arc(stroke, 8, 8.265F, 4.8F, 229.8F, -279.6F);
    }

    private static void Restore(GraphicsPath stroke, GraphicsPath fill)
    {
        Arc(stroke, 8.003F, 8.4F, 5.4F, 30, 285);
        Polyline(stroke, 11.82F, 1.9F, 11.82F, 4.58F, 9.14F, 4.58F);
    }

    private static void Open(GraphicsPath stroke, GraphicsPath fill)
    {
        Polyline(stroke, 9.2F, 2.6F, 13.4F, 2.6F, 13.4F, 6.8F);
        Line(stroke, 13.4F, 2.6F, 7.4F, 8.6F);
        Polyline(stroke, 12.2F, 9.4F, 12.2F, 13.2F, 2.8F, 13.2F, 2.8F, 3.8F, 6.6F, 3.8F);
    }

    private static void Download(GraphicsPath stroke, GraphicsPath fill)
    {
        Line(stroke, 8, 2.6F, 8, 10.2F);
        Polyline(stroke, 4.8F, 7.2F, 8, 10.4F, 11.2F, 7.2F);
        Line(stroke, 3, 13.2F, 13, 13.2F);
    }

    private static void Chevron(GraphicsPath stroke, GraphicsPath fill)
        => Polyline(stroke, 6, 4, 10, 8, 6, 12);

    /// <summary>Pointing down, for a control that opens a list rather than another page.</summary>
    private static void ChevronDown(GraphicsPath stroke, GraphicsPath fill)
        => Polyline(stroke, 5, 7, 8, 10, 11, 7);

    /// <summary>
    /// A thermometer: a tube with a bulb. The outline is one figure - two side lines,
    /// a rounded cap and the bottom half of the bulb - so the tube and the bulb cannot
    /// show a seam where two separate shapes overlap.
    /// </summary>
    private static void Thermometer(GraphicsPath stroke, GraphicsPath fill)
    {
        stroke.StartFigure();
        stroke.AddLine(5.6F, 11, 5.6F, 3.9F);
        stroke.AddArc(5.6F, 1.9F, 4.8F, 4, 180, 180);
        stroke.AddLine(10.4F, 3.9F, 10.4F, 11);
        Arc(stroke, 8, 11, 2.4F, 180, -180);
        Dot(fill, 8, 11, 1.1F);
        Line(stroke, 8, 6, 8, 9.4F);
    }

    /// <summary>
    /// A fan: a ring with three blades around a hub. The blades are arcs on the hub's
    /// own circle, which is what makes them read as blades at 16 pixels; three straight
    /// spokes would read as a wheel.
    /// </summary>
    private static void Fan(GraphicsPath stroke, GraphicsPath fill)
    {
        Circle(stroke, 8, 8, 6.2F);
        Dot(fill, 8, 8, 1.1F);
        Arc(stroke, 8, 8, 3.4F, 20, 80);
        Arc(stroke, 8, 8, 3.4F, 140, 80);
        Arc(stroke, 8, 8, 3.4F, 260, 80);
    }

    /// <summary>
    /// A memory module: the board with its contacts along the bottom edge. Four contacts
    /// are enough at 16 pixels - more of them read as a comb.
    /// </summary>
    private static void Memory(GraphicsPath stroke, GraphicsPath fill)
    {
        RoundedRect(stroke, 1.6F, 3.6F, 12.8F, 6.4F, 1);
        Line(stroke, 4.2F, 10, 4.2F, 12.8F);
        Line(stroke, 6.9F, 10, 6.9F, 12.8F);
        Line(stroke, 9.6F, 10, 9.6F, 12.8F);
        Line(stroke, 12.3F, 10, 12.3F, 12.8F);
    }

    /// <summary>
    /// A drive seen from the side: the housing, the platter line and the activity dot.
    /// A stack of disks was the alternative and read as a database at this size.
    /// </summary>
    private static void Disk(GraphicsPath stroke, GraphicsPath fill)
    {
        RoundedRect(stroke, 1.8F, 4.6F, 12.4F, 6.8F, 1.2F);
        Line(stroke, 1.8F, 8, 14.2F, 8);
        Dot(fill, 12.4F, 9.8F, 0.8F);
    }

    /// <summary>
    /// Two arrows, down and up: throughput. A globe was the alternative and at 16 pixels
    /// it is a circle with two lines - it says "web", not "traffic".
    /// </summary>
    private static void Network(GraphicsPath stroke, GraphicsPath fill)
    {
        Polyline(stroke, 5.4F, 3.2F, 5.4F, 12.8F);
        Polyline(stroke, 2.9F, 10.3F, 5.4F, 12.8F, 7.9F, 10.3F);
        Polyline(stroke, 10.6F, 12.8F, 10.6F, 3.2F);
        Polyline(stroke, 8.1F, 5.7F, 10.6F, 3.2F, 13.1F, 5.7F);
    }

    /// <summary>
    /// Two sliders, not three: three rails on a 16-unit grid are 3.6 units apart with a
    /// 1.25 stroke, and the knobs then read as a row of dots on a burger icon. Two rails
    /// with larger knobs stay legible at 16 pixels. A gear would collide with the one on
    /// the HONOR services page.
    /// </summary>
    private static void Settings(GraphicsPath stroke, GraphicsPath fill)
    {
        Line(stroke, 2.4F, 5F, 13.6F, 5F);
        Line(stroke, 2.4F, 11F, 13.6F, 11F);
        Dot(fill, 5.4F, 5F, 2F);
        Dot(fill, 10.6F, 11F, 2F);
    }

    /// <summary>
    /// A globe with a central meridian: the one shape that says "language" without
    /// letters, which cannot be drawn on this grid in any language.
    /// </summary>
    private static void Language(GraphicsPath stroke, GraphicsPath fill)
    {
        Circle(stroke, 8, 8, 5.8F);
        Line(stroke, 2.2F, 8, 13.8F, 8);
        stroke.StartFigure();
        stroke.AddEllipse(5.4F, 2.2F, 5.2F, 11.6F);
    }

    /// <summary>
    /// A circle with its right half filled: the light and the dark side of one shape,
    /// which is what the three-way choice is about.
    /// </summary>
    private static void Theme(GraphicsPath stroke, GraphicsPath fill)
    {
        Circle(stroke, 8, 8, 5.8F);
        fill.StartFigure();
        fill.AddArc(8 - 5.8F, 8 - 5.8F, 11.6F, 11.6F, -90, 180);
        fill.CloseFigure();
    }

    private static void Notifications(GraphicsPath stroke, GraphicsPath fill)
    {
        stroke.StartFigure();
        stroke.AddLine(4.4F, 11.2F, 4.4F, 6.2F);
        stroke.AddArc(4.4F, 2.6F, 7.2F, 7.2F, 180, 180);
        stroke.AddLine(11.6F, 6.2F, 11.6F, 11.2F);
        Line(stroke, 2.8F, 11.2F, 13.2F, 11.2F);
        Arc(stroke, 8, 11.2F, 1.4F, 0, 180);
    }

    private static void Info(GraphicsPath stroke, GraphicsPath fill)
    {
        Circle(stroke, 8, 8, 5.8F);
        Dot(fill, 8, 5.1F, 0.95F);
        Line(stroke, 8, 7.4F, 8, 11.2F);
    }

    /// <summary>A sheet with three lines: the log file the settings page opens.</summary>
    private static void Log(GraphicsPath stroke, GraphicsPath fill)
    {
        Polyline(stroke, 3.2F, 2.6F, 12.8F, 2.6F, 12.8F, 13.4F, 3.2F, 13.4F, 3.2F, 2.6F);
        Line(stroke, 5.6F, 5.8F, 10.4F, 5.8F);
        Line(stroke, 5.6F, 8.2F, 10.4F, 8.2F);
        Line(stroke, 5.6F, 10.6F, 8.4F, 10.6F);
    }

    /// <summary>
    /// A waste bin: the lid, the handle above it and the tapered body with two ribs. The
    /// uninstall card removes what the application registered, and no existing icon says
    /// that - a cross would have read as "close the window".
    /// </summary>
    private static void Trash(GraphicsPath stroke, GraphicsPath fill)
    {
        Line(stroke, 2.6F, 4.4F, 13.4F, 4.4F);
        Polyline(stroke, 6.2F, 4.4F, 6.2F, 2.9F, 9.8F, 2.9F, 9.8F, 4.4F);
        Polyline(stroke, 4.3F, 4.4F, 5.2F, 13.2F, 10.8F, 13.2F, 11.7F, 4.4F);
        Line(stroke, 6.9F, 6.6F, 7.1F, 11.2F);
        Line(stroke, 9.1F, 6.6F, 8.9F, 11.2F);
    }

    /// <summary>A coffee cup with two short steam lines: keeps the screen awake.</summary>
    private static void Awake(GraphicsPath stroke, GraphicsPath fill)
    {
        Polyline(stroke, 3.0F, 6.4F, 3.0F, 11.4F, 10.6F, 11.4F, 10.6F, 6.4F, 3.0F, 6.4F);
        stroke.StartFigure();
        stroke.AddArc(9.0F, 7.2F, 3.8F, 3.2F, -90, 180);
        Line(stroke, 2.4F, 13.4F, 11.2F, 13.4F);
        Line(stroke, 5.4F, 2.8F, 5.4F, 4.6F);
        Line(stroke, 8.2F, 2.8F, 8.2F, 4.6F);
    }

    private static void AwakeOff(GraphicsPath stroke, GraphicsPath fill)
    {
        Awake(stroke, fill);
        Line(stroke, 2.2F, 2.2F, 13.8F, 13.8F);
    }

    private static void Package(GraphicsPath stroke, GraphicsPath fill)
    {
        stroke.StartFigure();
        stroke.AddLines([
            new PointF(8, 2.2F), new PointF(13.2F, 5.1F), new PointF(13.2F, 10.9F),
            new PointF(8, 13.8F), new PointF(2.8F, 10.9F), new PointF(2.8F, 5.1F),
        ]);
        stroke.CloseFigure();
        Line(stroke, 8, 8, 2.8F, 5.1F);
        Line(stroke, 8, 8, 13.2F, 5.1F);
        Line(stroke, 8, 8, 8, 13.8F);
    }

    private static void Camera(GraphicsPath stroke, GraphicsPath fill)
    {
        RoundedRect(stroke, 2.0F, 4.8F, 12.0F, 8.4F, 1.5F);
        Polyline(stroke, 5.4F, 4.8F, 6.3F, 2.8F, 9.7F, 2.8F, 10.6F, 4.8F);
        Circle(stroke, 8.0F, 9.0F, 2.2F);
    }

    private static void CameraOff(GraphicsPath stroke, GraphicsPath fill)
    {
        Camera(stroke, fill);
        Line(stroke, 2.2F, 2.2F, 13.8F, 13.8F);
    }

    private static void FnLock(GraphicsPath stroke, GraphicsPath fill)
    {
        RoundedRect(stroke, 3.5F, 7.0F, 9.0F, 7.0F, 1.4F);
        stroke.StartFigure();
        stroke.AddArc(5.0F, 2.2F, 6.0F, 5.6F, 180F, 180F);
        Line(stroke, 5.0F, 5.0F, 5.0F, 7.0F);
        Line(stroke, 11.0F, 5.0F, 11.0F, 7.0F);
        Dot(fill, 8.0F, 10.5F, 0.95F);
    }

    /// <summary>Four rounded panes representing the Windows key.</summary>
    private static void WinKey(GraphicsPath stroke, GraphicsPath fill)
    {
        RoundedRect(stroke, 2.6F, 2.6F, 4.4F, 4.4F, 0.7F);
        RoundedRect(stroke, 9.0F, 2.6F, 4.4F, 4.4F, 0.7F);
        RoundedRect(stroke, 2.6F, 9.0F, 4.4F, 4.4F, 0.7F);
        RoundedRect(stroke, 9.0F, 9.0F, 4.4F, 4.4F, 0.7F);
    }

    private static void WinKeyOff(GraphicsPath stroke, GraphicsPath fill)
    {
        WinKey(stroke, fill);
        Line(stroke, 2.2F, 2.2F, 13.8F, 13.8F);
    }

    private static void SelfTest(GraphicsPath stroke, GraphicsPath fill)
    {
        RoundedRect(stroke, 2.6F, 2.4F, 10.8F, 11.2F, 1.5F);
        Polyline(stroke, 4.4F, 8.4F, 6.4F, 8.4F, 7.6F, 5.4F, 9.0F, 10.8F, 10.2F, 8.4F, 11.6F, 8.4F);
        Dot(fill, 5.2F, 4.8F, 0.7F);
    }

    private static void Copy(GraphicsPath stroke, GraphicsPath fill)
    {
        RoundedRect(stroke, 5.2F, 2.4F, 8.2F, 9.2F, 1.2F);
        stroke.StartFigure();
        stroke.AddLine(5.2F, 4.4F, 3.6F, 4.4F);
        stroke.AddLine(3.6F, 4.4F, 2.6F, 5.4F);
        stroke.AddLine(2.6F, 5.4F, 2.6F, 12.6F);
        stroke.AddLine(2.6F, 12.6F, 3.6F, 13.6F);
        stroke.AddLine(3.6F, 13.6F, 10.0F, 13.6F);
        stroke.AddLine(10.0F, 13.6F, 11.0F, 12.6F);
        stroke.AddLine(11.0F, 12.6F, 11.0F, 11.6F);
    }

    private static void Close(GraphicsPath stroke, GraphicsPath fill)
    {
        Line(stroke, 4.0F, 4.0F, 12.0F, 12.0F);
        Line(stroke, 12.0F, 4.0F, 4.0F, 12.0F);
    }
}
