namespace HonorMagicBookHelper;

using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Globalization;

/// <summary>
/// What the title row of the state card has to say about a strip of dashes. Three
/// different situations end in the same empty cells and need three different sentences:
/// a read that is under way, a machine whose background task was never bound - the dashes
/// are missing rights, not a fault - and a read that failed with the task in place.
/// </summary>
internal enum SensorHint
{
    /// <summary>The firmware snapshot is fresh; the cells carry values.</summary>
    Values,
    /// <summary>The privileged read the tray was asked for has not answered yet.</summary>
    Reading,
    /// <summary>No snapshot and no background task to read one: the fix is the settings page.</summary>
    NotAuthorized,
    /// <summary>No snapshot, and the task is bound: the read itself failed or timed out.</summary>
    Stale
}

/// <summary>
/// Overview: a strip of live sensor values and customizable dual-action shortcut tiles.
/// The values come from the same <see cref="DeviceState"/> as the tray tooltip, so
/// there can be no discrepancy between the window and the icon. The operating-system
/// values (load, memory, free space, network) come from <see cref="SystemSensors"/>, which
/// is sampled while this page is on screen and not at all while it is not.
///
/// Shortcut tiles fill a two-column grid row by row from <c>_configured</c>, hiding
/// unsupported kinds without rewriting the persisted selection. Clicking the tile body
/// switches or cycles the setting; the top-right button jumps to its settings page.
/// </summary>
internal sealed class OverviewPage : ControlPanelPage
{
    // Once a second: it is the interval at which a load or a network figure reads as live,
    // and it costs two system calls, one drive query and one enumeration of the adapters.
    private const int SystemSampleIntervalMilliseconds = 1_000;

    // Rate-limits overview sensor refresh requests (the tray path passes force: true).
    private const int SensorRefreshRequestIntervalMilliseconds = 5_000;
    private const int TileAnimIntervalMilliseconds = 16;
    private const int TileSpinnerPeriodMilliseconds = 1000;
    private const int TileAppliedHoldMilliseconds = 2200;
    private const int TileOutcomeHoldMilliseconds = 3000;
    private const int TileDropFlashMilliseconds = 160;

    private static readonly TimeSpan AsyncTileQueryMinInterval = TimeSpan.FromSeconds(2);

    private static readonly EyeCareColorSpace[] AllColorSpaces =
    [
        EyeCareColorSpace.Native, EyeCareColorSpace.Srgb, EyeCareColorSpace.P3, EyeCareColorSpace.CinemaD65,
        EyeCareColorSpace.CinemaDci, EyeCareColorSpace.Hdtv, EyeCareColorSpace.Sdtv, EyeCareColorSpace.Sdtv9300,
        EyeCareColorSpace.SdtvPal, EyeCareColorSpace.GraphicDesign, EyeCareColorSpace.PhotographyPrinting,
        EyeCareColorSpace.GamePro, EyeCareColorSpace.MagicP3, EyeCareColorSpace.MagicVivid
    ];

    // Not readonly: the strip is built by BuildSensorCard, and a readonly field cannot be
    // assigned from a method the constructor calls.
    private Label _cpuValue = null!;
    private Label _fanValue = null!;
    private Label _batterySensorValue = null!;
    private Label _memoryValue = null!;
    private Label _diskValue = null!;
    private Label _networkValue = null!;
    private Label _sensorStale = null!;
    private FlatActionButton _sensorBindLink = null!;
    private readonly System.Windows.Forms.Timer _systemTimer = new() { Interval = SystemSampleIntervalMilliseconds };
    // The last firmware snapshot: the strip mixes it with the fresh system values, so it
    // has to be kept between ticks.
    private DeviceState _state;

    // Set between the request for a privileged read and the tray's answer: the strip says
    // that it is reading instead of saying that nothing was refreshed.
    private bool _sensorRefreshPending;
    private long _lastSensorRefreshRequest = -SensorRefreshRequestIntervalMilliseconds;

    // Whether the privileged task is bound to this file: null while the question has not
    // been answered. The answer only decides which sentence the title row carries, so it is
    // asked for while there is no snapshot and never on the interface thread.
    private bool? _taskBound;
    private bool _taskCheckRunning;
    // The link and the status share the title row, so which one is up has to be remembered:
    // Control.Visible answers false for a control whose page is hidden.
    private bool _bindHintShown;

    private readonly int _iconSize;
    private readonly int _captionTop;
    private readonly int _captionHeight;
    private readonly int _buttonSize;
    private readonly int _topButtonTop;
    private readonly int _valueTop;
    private readonly int _subTop;
    private readonly int _subHeight;
    private readonly int _meterTop;
    private readonly int _meterHeight;
    private readonly int _cellHeight;

    // Shortcut tile grid and edit state.
    private readonly Dictionary<OverviewTileKind, TileViewRefs> _visibleTileViews = new();
    private readonly List<OverviewTileKind> _visibleOrder = new();
    private IReadOnlyList<OverviewTileKind> _configured = Array.Empty<OverviewTileKind>();
    private Panel _tileGrid = null!;
    private Panel? _dropTailSlot;
    private int _tileColumns = 2;
    private Label _emptyLabel = null!;
    private Panel _editBar = null!;
    private FlatActionButton _addTileButton = null!;
    private FlatActionButton _resetTilesButton = null!;
    private FlatActionButton _hiddenTilesButton = null!;
    private FlatActionButton _editModeButton = null!;
    private Label _statusLabel = null!;
    private Card _sensorCard = null!;
    private Card _tilesCard = null!;
    private bool _isEditing;
    private bool _statusIsEditHint;
    private bool _suppressEditHint;

    // Capture-based drag-and-drop reordering in edit mode (no OLE DoDragDrop).
    private OverviewTileKind? _dragSourceKind;
    private Point _dragStartScreen;
    private bool _isDragging;
    private OverviewTileKind? _dragTargetKind;
    private TileDropEdge _dragTargetEdge;
    private bool _dragTargetFiller;
    private bool _suppressNextBodyClick;
    private OverviewTileKind? _justDroppedKind;
    private long _justDroppedUntilTicks;

    // Shared on-demand timer driving busy spinners, transient inline feedback expiry,
    // and the brief post-drop highlight. Stopped whenever no tile has active animation.
    private readonly System.Windows.Forms.Timer _tileAnimTimer = new() { Interval = TileAnimIntervalMilliseconds };
    private readonly Dictionary<OverviewTileKind, TileFeedback> _tileFeedback = new();
    private int _tileFeedbackGen;
    private long _spinnerOriginTicks;
    private float _spinnerAngle;

    // Concurrency guards (all non-blocking, on the UI thread).
    private readonly HashSet<OverviewTileKind> _busyTiles = new();
    private bool _backlightSwitchBusy;
    private bool _batterySwitchBusy;
    private bool _eyeCareBusy;

    // Display-mode facts refreshed only in RefreshState's single Query() block.
    private bool _refreshRateSingleDisplay;
    private bool _refreshRateAutoSupported;
    private RefreshRateController.DisplayMode? _refreshDisplay;
    private IReadOnlyList<uint> _refreshRates = Array.Empty<uint>();
    private readonly bool _touchscreenSupported;
    private readonly bool _cameraSupported;
    private bool _windowsBalancedScheme;
    private WindowsPowerMode? _windowsPowerMode;

    // Async state caches: written and read only on the UI thread.
    private readonly TouchscreenShortcut _touchscreen = new(
        () => Task.Run(TouchscreenController.IsEnabled),
        TouchpadApplyService.ApplyTouchscreenOffAsync);
    private DateTime _lastTouchscreenQueryUtc = DateTime.MinValue;

    private bool? _micMutedCache;
    private int _micMuteQueryGen;
    private Task<bool?>? _micMuteReadTask;
    private DateTime _lastMicMuteQueryUtc = DateTime.MinValue;

    private bool? _cameraOffCache;
    private int _cameraQueryGen;
    private DateTime _lastCameraQueryUtc = DateTime.MinValue;

    private AudioProfile? _speakerProfileCache;
    private bool _speakerEverRead;
    private int _speakerQueryGen;
    private DateTime _lastSpeakerQueryUtc = DateTime.MinValue;

    private MicrophoneScene? _micSceneCache;
    private int _micQueryGen;
    private DateTime _lastMicQueryUtc = DateTime.MinValue;

    private bool? _callNoiseEnabledCache;
    private int _callNoiseQueryGen;
    private DateTime _lastCallNoiseQueryUtc = DateTime.MinValue;

    // Late DTS write reconciliation (mirrors AudioPage's pending target tracking).
    private AudioProfile? _pendingDtsProfile;
    private int _pendingDtsGeneration;
    private int _speakerWriteGen;

    private enum TileFeedbackKind
    {
        None,
        Busy,
        Applied,
        Warning,
        Error
    }

    private sealed record TileFeedback(
        TileFeedbackKind Kind,
        string Text,
        Color? Color,
        long ExpiresAtTicks,
        int Gen);

    private sealed class TileSpinner : Control
    {
        private float _angle;

        internal TileSpinner()
        {
            SetStyle(
                ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
                    | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw,
                true);
            TabStop = false;
            Visible = false;
        }

        internal void SetAngle(float angle)
        {
            _angle = angle;
            if (Visible)
                Invalidate();
        }

        protected override void OnPaint(PaintEventArgs paint)
        {
            var graphics = paint.Graphics;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.Clear(BackColor);
            var stroke = Math.Max(1.5F, FlatPaint.StrokeWidth(this));
            var inset = stroke / 2F + 0.5F;
            var size = Math.Max(2F, Math.Min(Width, Height) - inset * 2F);
            var rect = new RectangleF((Width - size) / 2F, (Height - size) / 2F, size, size);
            using var track = new Pen(AppTheme.Separator, stroke);
            graphics.DrawEllipse(track, rect);
            using var arc = new Pen(AppTheme.Accent, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            graphics.DrawArc(arc, rect, _angle, 120F);
        }
    }

    private sealed class OverviewMiniSwitch : Control
    {
        private bool _isOn;

        internal OverviewMiniSwitch()
        {
            SetStyle(
                ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
                    | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw,
                true);
            TabStop = false;
            Visible = false;
            BackColor = AppTheme.TileSurface;
        }

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        internal bool IsOn
        {
            get => _isOn;
            set
            {
                if (_isOn == value)
                    return;
                _isOn = value;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs paint)
        {
            var graphics = paint.Graphics;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.Clear(BackColor);

            var width = Metrics.Scale(this, Metrics.TileSwitchWidth);
            var height = Metrics.Scale(this, Metrics.TileSwitchHeight);
            var knobSize = Metrics.Scale(this, Metrics.TileSwitchKnobSize);
            var x = Math.Max(0, (Width - width) / 2);
            var y = Math.Max(0, (Height - height) / 2);
            var radius = height / 2F;

            if (_isOn)
            {
                using (var trackBrush = new SolidBrush(AppTheme.Accent))
                using (var trackPath = FlatPaint.RoundedRect(new RectangleF(x, y, width, height), radius))
                    graphics.FillPath(trackBrush, trackPath);

                var inset = (height - knobSize) / 2F;
                var knobColor = AppTheme.IsDark ? Color.FromArgb(20, 24, 28) : Color.White;
                using var knobBrush = new SolidBrush(knobColor);
                graphics.FillEllipse(knobBrush, x + width - knobSize - inset, y + inset, knobSize, knobSize);
            }
            else
            {
                var stroke = FlatPaint.StrokeWidth(this);
                var prevOffset = graphics.PixelOffsetMode;
                graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                try
                {
                    var half = stroke / 2F;
                    using var trackPath = FlatPaint.RoundedRect(
                        new RectangleF(x + half, y + half, Math.Max(1F, width - stroke), Math.Max(1F, height - stroke)),
                        Math.Max(0F, radius - half));
                    using var pen = new Pen(AppTheme.Muted, stroke);
                    graphics.DrawPath(pen, trackPath);
                }
                finally
                {
                    graphics.PixelOffsetMode = prevOffset;
                }

                var inset = (height - knobSize) / 2F;
                using var knobBrush = new SolidBrush(AppTheme.Muted);
                graphics.FillEllipse(knobBrush, x + inset, y + inset, knobSize, knobSize);
            }
        }
    }

    private sealed class TileViewRefs
    {
        internal OverviewTile Cell = null!;
        internal Label Caption = null!;
        internal Label Value = null!;
        internal FadingLabel Sub = null!;
        internal TileSpinner Spinner = null!;
        internal TileMeter Meter = null!;
        internal OverviewMiniSwitch MiniSwitch = null!;
        internal PanelIconView IconView = null!;
        internal PanelIconView DragHandle = null!;
        internal FlatActionButton JumpButton = null!;
        internal FlatActionButton RemoveButton = null!;
        internal OverviewTileKind Kind;
        internal int InnerX;
        internal int TextLeft;
        internal string BaseSubText = string.Empty;
        internal bool SpinnerShown;
        internal bool MeterShown = true;
        internal bool MiniSwitchShown;
        internal Action<TileDropEdge> SetDropEdge = _ => { };
        internal Action<bool> SetJustDropped = _ => { };
    }

    internal OverviewPage(ControlPanelForm owner) : base(owner)
    {
        BuildHeader(
            L.T("Обзор", "Overview", "概览"));

        // Row heights are computed from the actual fonts: at 225 % the caption
        // takes 36 points, and a hard-coded design value would cut everything off.
        var legend = AppTheme.LegendFont.Height;
        _iconSize = Owner.Scale(Metrics.IconInline);
        // The icon shares the caption line and is taller than the caption text, so the
        // line is as high as the icon: otherwise the icon would reach into the value below.
        _captionHeight = Math.Max(legend, _iconSize);
        _captionTop = Owner.Scale(Metrics.TilePaddingTop);
        // Reserve vertical room for the top-right jump/remove icon button above the value row
        // so the value always gets the full tile width at every DPI scale instead of shrinking
        // by the button width + gutter.
        _buttonSize = Owner.Scale(Metrics.OverviewJumpButtonSize);
        _topButtonTop = Math.Max(Owner.Scale(Metrics.Space4), _captionTop + (_captionHeight - _buttonSize) / 2);
        var topButtonBottom = _topButtonTop + _buttonSize;
        _valueTop = Math.Max(
            _captionTop + _captionHeight + Owner.Scale(Metrics.Space4),
            topButtonBottom);
        _subTop = _valueTop + AppTheme.ValueFont.Height + Owner.Scale(Metrics.Space2);
        _subHeight = legend;
        _meterTop = _subTop + _subHeight + Owner.Scale(Metrics.TileMeterGap);
        _meterHeight = Owner.Scale(Metrics.TileMeterControlHeight);
        _cellHeight = _meterTop + _meterHeight + Owner.Scale(Metrics.TilePaddingBottom);

        // SetupAPI device-tree lookup runs once: built-in touchscreens are not hot-pluggable.
        _touchscreenSupported = TouchscreenController.IsSupported();
        // ASvidDMFT registry key presence reflects installed camera privacy filter driver.
        _cameraSupported = CameraMuteController.IsSupported();
        try
        {
            _configured = OverviewTileLayout.ResolveConfigured(HardwareSettings.OverviewTilesRaw);
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not read configured overview tiles", exception);
            _configured = OverviewTileLayout.ResolveConfigured(null);
        }

        BuildSensorCard();

        // The strip mixes the firmware snapshot with the operating-system values, which
        // change every second. The timer runs only while this page is actually on screen:
        // a tray application should not keep a one-second loop alive for a window nobody
        // is looking at.
        _systemTimer.Tick += (_, _) =>
        {
            if (Owner.IsSliding || Owner.WindowState == FormWindowState.Minimized)
            {
                _systemTimer.Stop();
                return;
            }

            try
            {
                if (!HasFreshSnapshot(_state.HasHardwareState, _state.SampledAt, DateTime.UtcNow))
                {
                    // Re-read the registry snapshot without running RefreshRateController.Query():
                    // if the tray polled meanwhile we get the fresh values; if not, blank the stale
                    // firmware readings and ask the tray once for a refresh.
                    _state = DeviceState.Read();
                    if (!_state.HasHardwareState)
                    {
                        RequestTaskBindingCheck();
                        RequestSensorRefreshIfStale();
                    }
                }

                SystemSensors.Refresh();
                UpdateSensorValues();
            }
            catch (Exception exception)
            {
                // A reading that fails must not reach the interface thread handler: the timer
                // fires every second, and a card would appear once per half minute for as long
                // as the failure lasts. The run stops instead and starts again the next time
                // the page is shown or the panel finishes sliding in.
                AppLog.Error("Updating the system sensor strip failed", exception);
                _systemTimer.Stop();
            }
        };

        _tileAnimTimer.Tick += OnTileAnimTick;
        Owner.Resize += OnOwnerResize;
        Owner.VisibleChanged += OnOwnerVisibleChanged;

        var editText = L.T("Настроить", "Edit", "编辑");
        var doneText = L.T("Готово", "Done", "完成");
        _editModeButton = CreateActionButton(editText, Metrics.MinLabelWidth);
        _editModeButton.Font = AppTheme.LegendFont;
        _editModeButton.Height = Owner.Scale(Metrics.TileEditButtonHeight);
        var editTextWidth = Math.Max(
            TextRenderer.MeasureText(editText, _editModeButton.Font, new Size(int.MaxValue, 0), TextFormatFlags.NoPrefix).Width,
            TextRenderer.MeasureText(doneText, _editModeButton.Font, new Size(int.MaxValue, 0), TextFormatFlags.NoPrefix).Width);
        _editModeButton.Width = Math.Max(
            Owner.Scale(Metrics.MinLabelWidth),
            editTextWidth + Owner.Scale(Metrics.Space12 * 2));
        _editModeButton.AccessibleName = editText;
        _editModeButton.Click += (_, _) => RunGuarded(() => SetEditMode(!_isEditing));

        var card = CreateSectionWithAction(
            L.T("Быстрый доступ", "Quick access", "快捷入口"),
            null,
            _editModeButton,
            PanelIcon.Overview,
            Owner.Scale(Metrics.Space8));
        _tilesCard = card;
        card.Margin = new Padding(card.Margin.Left, card.Margin.Top, card.Margin.Right, OverviewGapFor(Owner.Density));
        card.Resize += OnOwnerResize;

        _tileGrid = new Panel
        {
            AutoSize = false,
            BackColor = AppTheme.Card,
            Margin = Padding.Empty
        };
        _tileGrid.Resize += (_, _) => LayoutTileGrid();

        _emptyLabel = new Label
        {
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Muted,
            BackColor = AppTheme.Card,
            AutoSize = false,
            AutoEllipsis = true,
            Height = LineHeight(AppTheme.LegendFont),
            Margin = new Padding(0, Owner.Scale(Metrics.Space8), 0, 0),
            Text = L.T("Нет отображаемых плиток", "No tiles to show", "暂未显示快捷磁贴")
        };

        _editBar = new Panel
        {
            AutoSize = false,
            Height = Owner.Scale(Metrics.ActionButtonHeight),
            BackColor = AppTheme.Card,
            Margin = new Padding(0, Owner.Scale(Metrics.Space8), 0, 0)
        };
        _addTileButton = new FlatActionButton
        {
            Variant = ActionButtonVariant.Secondary,
            Text = L.T("Добавить", "Add", "添加"),
            AccessibleName = L.T("Добавить", "Add", "添加"),
            Height = Owner.Scale(Metrics.ActionButtonHeight)
        };
        _resetTilesButton = new FlatActionButton
        {
            Variant = ActionButtonVariant.Secondary,
            Text = L.T("Сбросить", "Restore defaults", "恢复默认"),
            AccessibleName = L.T("Сбросить", "Restore defaults", "恢复默认"),
            Height = Owner.Scale(Metrics.ActionButtonHeight)
        };
        _hiddenTilesButton = new FlatActionButton
        {
            Variant = ActionButtonVariant.Link,
            Font = AppTheme.LegendFont,
            BackColor = AppTheme.Card,
            TextAlign = ContentAlignment.MiddleRight,
            AutoSize = false,
            Height = Owner.Scale(Metrics.ActionButtonHeight),
            Visible = false
        };
        _addTileButton.Click += (_, _) => RunGuarded(ShowAddTileMenu);
        _resetTilesButton.Click += (_, _) => RunGuarded(ConfirmResetToDefault);
        _hiddenTilesButton.Click += (_, _) => RunGuarded(ShowHiddenTilesMenu);
        _editBar.Controls.Add(_addTileButton);
        _editBar.Controls.Add(_resetTilesButton);
        _editBar.Controls.Add(_hiddenTilesButton);
        _editBar.Resize += (_, _) => LayoutEditBar();

        _statusLabel = CreateStatusLabel();
        _statusLabel.BackColor = AppTheme.Card;
        _statusLabel.Margin = new Padding(0, Owner.Scale(Metrics.Space4), 0, 0);

        card.Controls.Add(_tileGrid);
        card.Controls.Add(_emptyLabel);
        card.Controls.Add(_editBar);
        card.Controls.Add(_statusLabel);
        FitChildren(card);

        Owner.SlideCompleted += (_, _) =>
        {
            UpdateSystemSampling();
            EnsureTileAnimTimer();
        };

        SubscribeServiceEvents();
        RefreshState();
        RebuildVisibleGrid();
        RefreshEditControls();
    }

    private int OverviewGapFor(PanelDensity density)
        => Owner.Scale(density == PanelDensity.Compact
            ? Metrics.OverviewSectionGapCompact
            : Metrics.OverviewSectionGap);

    protected override void OnDensityApplied(PanelDensity density)
    {
        var gap = OverviewGapFor(density);
        if (_sensorCard is not null && !_sensorCard.IsDisposed)
            _sensorCard.Margin = new Padding(_sensorCard.Margin.Left, _sensorCard.Margin.Top, _sensorCard.Margin.Right, gap);
        if (_tilesCard is not null && !_tilesCard.IsDisposed)
            _tilesCard.Margin = new Padding(_tilesCard.Margin.Left, _tilesCard.Margin.Top, _tilesCard.Margin.Right, gap);
    }

    /// <summary>
    /// The live values that no setting on the panel can show: they are read from the
    /// sensors the tray already polls and from the operating system, so the strip costs
    /// no extra work. It used to be one line of small text at the right edge of the
    /// performance page header, where it was read by nobody who was not already on that
    /// page.
    ///
    /// Two rows of three, one subject per cell: the processor with its temperature, load and
    /// package power, the fans, the battery with its temperature and power, then memory, the
    /// system drive and the network.
    /// </summary>
    private void BuildSensorCard()
    {
        // The two cards get their own captions: an untitled pair read as one long panel,
        // and the lower card is a set of shortcuts rather than more state.
        var card = CreateSection(
            L.T("Состояние", "State", "系统状态"),
            null,
            out _sensorStale,
            out _sensorBindLink,
            PanelIcon.Activity);
        _sensorCard = card;
        card.Margin = new Padding(card.Margin.Left, card.Margin.Top, card.Margin.Right, OverviewGapFor(Owner.Density));
        _sensorBindLink.Text = SensorsNotAuthorized;
        _sensorBindLink.AccessibleName = SensorsNotAuthorized;
        _sensorBindLink.Click += (_, _) => Owner.OpenBackgroundAccess();
        var rowHeight = AppTheme.LegendFont.Height + Owner.Scale(Metrics.Space2) + AppTheme.BaseFont.Height;

        var columns = 3;
        var strip = new TableLayoutPanel
        {
            ColumnCount = columns,
            RowCount = 3,
            // Two rows of cells with a hairline between them: without the line the two ran
            // together as one block of six values.
            Height = rowHeight * 2 + Owner.Scale(Metrics.Space12),
            BackColor = AppTheme.Card,
            Margin = Padding.Empty
        };
        for (var column = 0; column < columns; column++)
            strip.ColumnStyles.Add(new ColumnStyle(
                SizeType.Percent,
                column switch
                {
                    0 => Metrics.SensorColumnFirst,
                    1 => Metrics.SensorColumnSecond,
                    _ => Metrics.SensorColumnThird
                }));
        strip.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));
        strip.RowStyles.Add(new RowStyle(SizeType.Absolute, 1));
        strip.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));
        strip.Controls.Add(new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = AppTheme.Separator,
            Margin = Padding.Empty
        }, 0, 1);
        strip.SetColumnSpan(strip.GetControlFromPosition(0, 1)!, columns);

        _cpuValue = AddSensor(strip, 0, 0, L.T("Процессор", "CPU", "处理器"), PanelIcon.Thermometer);
        _fanValue = AddSensor(strip, 1, 0, L.T("Вентиляторы", "Fans", "风扇"), PanelIcon.Fan);
        _batterySensorValue = AddSensor(strip, 2, 0, L.T("Батарея", "Battery", "电池"), PanelIcon.Battery);

        _memoryValue = AddSensor(strip, 0, 2, L.T("Память", "Memory", "内存"), PanelIcon.Memory);
        var systemRoot = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
        var drive = systemRoot.TrimEnd('\\').TrimEnd(':');
        _diskValue = AddSensor(
            strip, 1, 2,
            L.T($"{drive}: свободно", $"{drive}: free", $"{drive}盘可用空间"),
            PanelIcon.Disk);
        _networkValue = AddSensor(strip, 2, 2, L.T("Сеть", "Network", "网络"), PanelIcon.Network);

        card.Controls.Add(strip);
        FitChildren(card);
    }

    private Label AddSensor(TableLayoutPanel strip, int column, int row, string caption, PanelIcon icon)
    {
        var iconSize = Owner.Scale(Metrics.IconInline);
        var cell = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = AppTheme.Card,
            Margin = Padding.Empty
        };
        var iconView = new PanelIconView(icon)
        {
            Size = new Size(iconSize, iconSize),
            Location = new Point(0, Math.Max(0, (cell.Height - iconSize) / 2)),
            ForeColor = AppTheme.Muted,
            BackColor = AppTheme.Card,
            Margin = Padding.Empty
        };
        var left = Owner.Scale(Metrics.CardTextLeft);
        var captionLabel = new Label
        {
            Text = caption,
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Muted,
            BackColor = AppTheme.Card,
            AutoSize = false,
            Height = AppTheme.LegendFont.Height,
            Location = new Point(left, 0),
            AutoEllipsis = true,
            Margin = Padding.Empty
        };
        // A plain label, not a FadingLabel: the strip is repainted once a second, and the
        // fade starts by painting the text in the background colour. At a five-second
        // sensor poll that was a soft highlight; at one second per value it is a flicker.
        var valueLabel = new Label
        {
            Text = "—",
            Font = AppTheme.BaseFont,
            ForeColor = AppTheme.Foreground,
            BackColor = AppTheme.Card,
            AutoSize = false,
            Height = AppTheme.BaseFont.Height,
            Location = new Point(left, AppTheme.LegendFont.Height + Owner.Scale(Metrics.Space2)),
            AutoEllipsis = true,
            Margin = Padding.Empty
        };
        cell.Controls.Add(iconView);
        cell.Controls.Add(captionLabel);
        cell.Controls.Add(valueLabel);
        var rightPad = column < strip.ColumnCount - 1 ? Owner.Scale(Metrics.Space8) : 0;
        void LayoutSensorCell()
        {
            var gap = Owner.Scale(Metrics.Space2);
            var captionH = captionLabel.Height > 0 ? captionLabel.Height : AppTheme.LegendFont.Height;
            var valueH = valueLabel.Height > 0 ? valueLabel.Height : AppTheme.ValueFont.Height;
            var textBlockHeight = captionH + gap + valueH;
            var textTop = Math.Max(0, (cell.ClientSize.Height - textBlockHeight) / 2);
            var iconTop = Math.Max(0, (cell.ClientSize.Height - iconView.Height) / 2);
            iconView.Top = iconTop;
            captionLabel.Top = textTop;
            valueLabel.Top = textTop + captionH + gap;
            var width = Math.Max(Owner.Scale(Metrics.MinLabelWidth), cell.ClientSize.Width - left - rightPad);
            captionLabel.Width = width;
            valueLabel.Width = width;
        }
        cell.Resize += (_, _) => LayoutSensorCell();
        LayoutSensorCell();

        strip.Controls.Add(cell, column, row);
        return valueLabel;
    }

    private static string OnOffText(bool on) => on ? L.T("Включено", "On", "开") : L.T("Выключено", "Off", "关");

    private static string GetTileTitle(OverviewTileKind kind) => kind switch
    {
        OverviewTileKind.Battery => L.T("Батарея", "Battery", "电池"),
        OverviewTileKind.Backlight => L.T("Подсветка", "Backlight", "键盘背光"),
        OverviewTileKind.RefreshRate => L.T("Частота обновления", "Refresh rate", "刷新率"),
        OverviewTileKind.Performance => L.T("Высокая производительность", "High performance", "性能模式"),
        OverviewTileKind.KeepAwake => L.T("Не усыплять", "Keep awake", "保持亮屏"),
        OverviewTileKind.EyeCare => L.T("Защита зрения", "Eye comfort", "护眼模式"),
        OverviewTileKind.WinKeyLock => L.T("Блокировка клавиши Windows", "Windows key lock", "Win 键锁"),
        OverviewTileKind.BacklightSchedule => L.T("Расписание подсветки", "Backlight schedule", "背光定时"),
        OverviewTileKind.FnLock => L.T("Режим Fn", "Fn mode", "Fn 锁"),
        OverviewTileKind.LidOpenPowerOn => L.T("При открытии крышки", "On lid open", "开盖开机"),
        OverviewTileKind.CallNoiseReduction => L.T("Шумоподавление звонков", "Call noise reduction", "通话降噪"),
        OverviewTileKind.ExternalBrightness => L.T("Яркость мониторов", "External brightness", "外接亮度同步"),
        OverviewTileKind.ColorMode => L.T("Цветовой режим", "Colour mode", "色彩模式"),
        OverviewTileKind.Touchscreen => L.T("Сенсорный экран", "Touchscreen", "触摸屏"),
        OverviewTileKind.EyeCareColorMode => L.T("Режимы экрана", "Screen modes", "显示模式"),
        OverviewTileKind.NaturalLight => L.T("Природный свет", "Natural light", "类自然光护眼"),
        OverviewTileKind.RefreshRateAutoSwitch => L.T("Следовать за питанием", "Follow the power source", "随电源自动切换"),
        OverviewTileKind.FunctionHotkeys => L.T("Обрабатывать горячие клавиши", "Handle hardware shortcuts", "响应硬件快捷键"),
        OverviewTileKind.LowChargerAlert => L.T("Предупреждение о зарядке", "Weak charger alert", "充电器功率不足时提醒"),
        OverviewTileKind.LowBatteryAlert => L.T("Низкий заряд", "Low battery alert", "低电量提醒"),
        OverviewTileKind.Notifications => L.T("Карточки уведомлений", "Notification cards", "通知卡片"),
        OverviewTileKind.TouchpadGestureBrightness => L.T("Левый край меняет яркость", "Left edge adjusts brightness", "左侧边缘调亮度"),
        OverviewTileKind.TouchpadGestureVolume => L.T("Правый край меняет громкость", "Right edge adjusts volume", "右侧边缘调音量"),
        OverviewTileKind.TouchpadGestureControlCenter => L.T("Правый край открывает панель", "Right edge opens the panel", "右侧边缘打开面板"),
        OverviewTileKind.TouchpadGestureWindowCorners => L.T("Углы закрывают или сворачивают", "Corners close or minimize", "角落关闭或最小化"),
        OverviewTileKind.TouchpadPressure => L.T("Чувствительность нажатия", "Press sensitivity", "按压灵敏度"),
        OverviewTileKind.TouchpadHaptics => L.T("Сила вибрации", "Vibration strength", "振动强度"),
        OverviewTileKind.AutoStart => L.T("Запускать вместе с Windows", "Start with Windows", "开机自启动"),
        OverviewTileKind.WindowTopMost => L.T("Окно поверх остальных", "Window above others", "窗口置顶"),
        OverviewTileKind.SpeakerProfile => L.T("Воспроизведение", "Speaker playback", "扬声器播放效果"),
        OverviewTileKind.MicScene => L.T("Микрофон", "Microphone", "麦克风拾音"),
        OverviewTileKind.WindowsTheme => L.T("Тема Windows", "Windows theme", "Windows 深浅色"),
        OverviewTileKind.MicMute => L.T("Отключение микрофона", "Mic mute", "麦克风静音"),
        OverviewTileKind.CameraMute => L.T("Камера", "Camera", "摄像头"),
        OverviewTileKind.WindowsPowerMode => L.T("Режим питания Windows", "Windows power mode", "Windows 电源模式"),
        OverviewTileKind.OneTimeFullCharge => L.T("Разовый 100%", "100% once", "临时充满一次"),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null)
    };

    private static PanelIcon GetTileIcon(OverviewTileKind kind) => kind switch
    {
        OverviewTileKind.Battery => PanelIcon.Battery,
        OverviewTileKind.Backlight => PanelIcon.Backlight,
        OverviewTileKind.RefreshRate => PanelIcon.RefreshRate,
        OverviewTileKind.Performance => PanelIcon.Bolt,
        OverviewTileKind.KeepAwake => PanelIcon.Awake,
        OverviewTileKind.EyeCare => PanelIcon.Eye,
        OverviewTileKind.WinKeyLock => PanelIcon.WinKey,
        OverviewTileKind.BacklightSchedule => PanelIcon.Calendar,
        OverviewTileKind.FnLock => PanelIcon.FnLock,
        OverviewTileKind.LidOpenPowerOn => PanelIcon.Power,
        OverviewTileKind.CallNoiseReduction => PanelIcon.Microphone,
        OverviewTileKind.ExternalBrightness => PanelIcon.Sun,
        OverviewTileKind.ColorMode => PanelIcon.Palette,
        OverviewTileKind.Touchscreen => PanelIcon.Touchscreen,
        OverviewTileKind.EyeCareColorMode => PanelIcon.Eye,
        OverviewTileKind.NaturalLight => PanelIcon.Moon,
        OverviewTileKind.RefreshRateAutoSwitch => PanelIcon.RefreshRate,
        OverviewTileKind.FunctionHotkeys => PanelIcon.Keyboard,
        OverviewTileKind.LowChargerAlert => PanelIcon.Plug,
        OverviewTileKind.LowBatteryAlert => PanelIcon.Battery,
        OverviewTileKind.Notifications => PanelIcon.Notifications,
        OverviewTileKind.TouchpadGestureBrightness => PanelIcon.Sun,
        OverviewTileKind.TouchpadGestureVolume => PanelIcon.Speaker,
        OverviewTileKind.TouchpadGestureControlCenter => PanelIcon.ControlCenter,
        OverviewTileKind.TouchpadGestureWindowCorners => PanelIcon.WindowCorner,
        OverviewTileKind.TouchpadPressure => PanelIcon.Pressure,
        OverviewTileKind.TouchpadHaptics => PanelIcon.Haptics,
        OverviewTileKind.AutoStart => PanelIcon.Gear,
        OverviewTileKind.WindowTopMost => PanelIcon.PinTop,
        OverviewTileKind.SpeakerProfile => PanelIcon.Speaker,
        OverviewTileKind.MicScene => PanelIcon.Microphone,
        OverviewTileKind.WindowsTheme => PanelIcon.Theme,
        OverviewTileKind.MicMute => PanelIcon.MicrophoneOff,
        OverviewTileKind.CameraMute => PanelIcon.Camera,
        OverviewTileKind.WindowsPowerMode => PanelIcon.Power,
        OverviewTileKind.OneTimeFullCharge => PanelIcon.BatteryFull,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null)
    };

    private static string GetGroupTitle(OverviewTileGroup group) => group switch
    {
        OverviewTileGroup.BatteryAndPower => L.T("Питание и батарея", "Power & battery", "电池与电源"),
        OverviewTileGroup.DisplayAndEyeCare => L.T("Экран и зрение", "Display & eye care", "显示与护眼"),
        OverviewTileGroup.KeyboardAndKeys => L.T("Клавиатура и клавиши", "Keyboard & keys", "键盘与快捷键"),
        OverviewTileGroup.TouchAndGestures => L.T("Касание и жесты", "Touch & gestures", "触控与手势"),
        OverviewTileGroup.AudioAndSystem => L.T("Звук и система", "Audio & system", "音频与系统"),
        _ => throw new ArgumentOutOfRangeException(nameof(group), group, null)
    };

    private static TouchpadEdgeGesture EdgeGestureOf(OverviewTileKind kind) => kind switch
    {
        OverviewTileKind.TouchpadGestureBrightness => TouchpadEdgeGesture.Brightness,
        OverviewTileKind.TouchpadGestureVolume => TouchpadEdgeGesture.Volume,
        OverviewTileKind.TouchpadGestureControlCenter => TouchpadEdgeGesture.ControlCenter,
        OverviewTileKind.TouchpadGestureWindowCorners => TouchpadEdgeGesture.WindowCorners,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null)
    };

    private bool IsTileSupported(OverviewTileKind kind) => kind switch
    {
        OverviewTileKind.Battery or OverviewTileKind.OneTimeFullCharge => _state.Controls.ShowCharge,
        OverviewTileKind.Backlight or OverviewTileKind.BacklightSchedule => _state.Controls.ShowLevel,
        OverviewTileKind.RefreshRate
            or OverviewTileKind.KeepAwake
            or OverviewTileKind.EyeCare
            or OverviewTileKind.WinKeyLock
            or OverviewTileKind.NaturalLight
            or OverviewTileKind.FunctionHotkeys
            or OverviewTileKind.LowChargerAlert
            or OverviewTileKind.LowBatteryAlert
            or OverviewTileKind.Notifications
            or OverviewTileKind.AutoStart
            or OverviewTileKind.WindowTopMost
            or OverviewTileKind.WindowsTheme
            or OverviewTileKind.MicMute => true,
        OverviewTileKind.CameraMute => _cameraSupported,
        OverviewTileKind.Performance => _state.HunterModeActive || PowerUnlockController.ShouldShowEntry(_state.Capabilities),
        OverviewTileKind.WindowsPowerMode => WindowsPowerModeController.IsOverlaySupported,
        OverviewTileKind.FnLock => FnLockController.IsSupported(),
        OverviewTileKind.LidOpenPowerOn => LidOpenPowerOnController.IsSupported(),
        OverviewTileKind.CallNoiseReduction => CallNoiseReductionController.IsAvailableCached,
        OverviewTileKind.ExternalBrightness => Owner.ExternalBrightness.HasExternalMonitors,
        OverviewTileKind.ColorMode => OverviewTileLayout.IsColorModeSupported(
            ColorModeController.IsSupported(),
            ColorModeController.IsColorSpaceAvailable()),
        OverviewTileKind.EyeCareColorMode => OverviewTileLayout.IsEyeCareColorModeSupported(
            PixelTransformation.IsAvailable()),
        OverviewTileKind.Touchscreen => _touchscreenSupported,
        OverviewTileKind.RefreshRateAutoSwitch => _refreshRateAutoSupported,
        OverviewTileKind.TouchpadGestureBrightness
            or OverviewTileKind.TouchpadGestureVolume
            or OverviewTileKind.TouchpadGestureControlCenter
            or OverviewTileKind.TouchpadGestureWindowCorners => OverviewTileLayout.IsGestureTileSupported(
            TouchpadVendorLink.IsSupported(),
            TouchpadVendorLink.IsGestureSupported(EdgeGestureOf(kind))),
        OverviewTileKind.TouchpadPressure
            or OverviewTileKind.TouchpadHaptics => TouchpadHapticsController.IsSupported(),
        OverviewTileKind.SpeakerProfile => SpeakerEffectController.IsAvailable,
        OverviewTileKind.MicScene => MicrophoneSceneController.IsAvailableCached,
        _ => false
    };

    private static List<EyeCareColorSpace> AvailableColorSpaces()
        => AllColorSpaces.Where(ColorModeController.IsModeAvailable).ToList();

    private int ComputeDesiredTileColumns(int visibleCount)
    {
        var formAvailablePixels = Math.Max(0, Owner.ClientSize.Width - Owner.Scale(
            Metrics.RailWidth + 1 + Metrics.PagePaddingX * 2 + Metrics.ScrollBarGutter + Metrics.CardPaddingX * 2));
        // Before handle creation WinForms panels can still report their default 200 px width or
        // the stack's minimum floor; rely on the form width until the card is genuinely laid out.
        var availablePixels = _tilesCard is { IsDisposed: false, IsHandleCreated: true } card
            && card.ClientSize.Width > 0
            ? card.ClientSize.Width - card.Padding.Horizontal
            : formAvailablePixels;
        var scale = Owner.ScaleFactor > 0f ? Owner.ScaleFactor : 1f;
        var availablePoints = (int)Math.Floor(availablePixels / scale);
        return OverviewTileLayout.ResolveColumnCount(visibleCount, availablePoints);
    }

    private void RebuildVisibleGrid()
    {
        if (IsDisposed || _tileGrid.IsDisposed)
            return;

        CancelTileDrag();
        var savedScroll = new Point(-AutoScrollPosition.X, -AutoScrollPosition.Y);
        var previousVisible = new HashSet<OverviewTileKind>(_visibleOrder);
        var old = _visibleTileViews.Values.ToList();
        _visibleTileViews.Clear();
        _visibleOrder.Clear();
        _tileGrid.Controls.Clear();
        foreach (var view in old)
            view.Cell.Dispose();
        if (_dropTailSlot is not null)
        {
            _dropTailSlot.Dispose();
            _dropTailSlot = null;
        }

        var visibleKinds = _configured.Where(IsTileSupported).ToList();
        var columns = ComputeDesiredTileColumns(visibleKinds.Count);
        _tileColumns = columns;
        var rows = Math.Max(1, (visibleKinds.Count + columns - 1) / columns);
        var gap = Owner.Scale(Metrics.TileGap);

        _tileGrid.Height = rows * _cellHeight + (rows - 1) * gap;
        _tileGrid.Visible = visibleKinds.Count > 0;
        _emptyLabel.Visible = visibleKinds.Count == 0;
        if (visibleKinds.Count == 0)
            _emptyLabel.Text = GetEmptyLabelText();
        _editBar.Visible = _isEditing;

        for (var index = 0; index < visibleKinds.Count; index++)
        {
            var kind = visibleKinds[index];
            var view = CreateTileView(kind);
            _tileGrid.Controls.Add(view.Cell);
            _visibleTileViews[kind] = view;
            _visibleOrder.Add(kind);
            UpdateTileChrome(view);
            RefreshVisibleTileValuesOnly(kind);
            if (_justDroppedKind == kind && Stopwatch.GetTimestamp() < _justDroppedUntilTicks)
                view.SetJustDropped(true);
        }

        // Invisible trailing drop zone on partial last rows so edit-mode drag can still land
        // at the end without drawing empty divider boxes.
        var remainder = visibleKinds.Count % columns;
        if (visibleKinds.Count > 1 && remainder != 0)
        {
            var tailSlot = new Panel
            {
                BackColor = AppTheme.Card,
                Margin = Padding.Empty
            };
            tailSlot.Paint += (_, paint) =>
            {
                if (_dragTargetFiller && tailSlot.Width >= 6 && tailSlot.Height >= 6)
                {
                    var graphics = paint.Graphics;
                    graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    var stroke = Math.Max(2, FlatPaint.StrokeWidth(tailSlot) + 1);
                    var pad = Metrics.Scale(tailSlot, Metrics.TileRadius);
                    using var accent = new SolidBrush(AppTheme.Accent);
                    using var path = FlatPaint.RoundedRect(
                        new RectangleF(0, pad, stroke, Math.Max(4, tailSlot.Height - pad * 2)),
                        stroke / 2F);
                    graphics.FillPath(accent, path);
                }
            };
            _dropTailSlot = tailSlot;
            _tileGrid.Controls.Add(tailSlot);
        }

        LayoutTileGrid();

        _touchscreen.SetPresent(_visibleTileViews.ContainsKey(OverviewTileKind.Touchscreen));
        if (previousVisible.Contains(OverviewTileKind.MicMute)
            && !_visibleTileViews.ContainsKey(OverviewTileKind.MicMute))
        {
            _micMutedCache = null;
            _micMuteReadTask = null;
            ++_micMuteQueryGen;
        }
        if (previousVisible.Contains(OverviewTileKind.CameraMute)
            && !_visibleTileViews.ContainsKey(OverviewTileKind.CameraMute))
        {
            _cameraOffCache = null;
            ++_cameraQueryGen;
        }
        if (previousVisible.Contains(OverviewTileKind.CallNoiseReduction)
            && !_visibleTileViews.ContainsKey(OverviewTileKind.CallNoiseReduction))
        {
            _callNoiseEnabledCache = null;
            ++_callNoiseQueryGen;
        }

        foreach (var staleKind in _tileFeedback.Keys.ToList())
        {
            if (!_visibleTileViews.ContainsKey(staleKind) && !_busyTiles.Contains(staleKind))
                _tileFeedback.Remove(staleKind);
        }

        if (savedScroll.X > 0 || savedScroll.Y > 0)
            AutoScrollPosition = savedScroll;

        EnsureTileAnimTimer();
        RefreshNewlyVisibleAsyncTiles(previousVisible);
    }

    private void LayoutTileGrid()
    {
        if (IsDisposed || _tileGrid.IsDisposed || _visibleOrder.Count == 0)
            return;

        var columns = Math.Max(1, _tileColumns);
        var gap = Owner.Scale(Metrics.TileGap);
        var gridWidth = Math.Max(0, _tileGrid.ClientSize.Width);
        if (gridWidth <= 0)
            return;

        var totalGap = gap * (columns - 1);
        var usable = Math.Max(columns, gridWidth - totalGap);
        var baseWidth = usable / columns;
        var extra = usable - baseWidth * columns;

        var colLeft = new int[columns];
        var colWidth = new int[columns];
        var x = 0;
        for (var col = 0; col < columns; col++)
        {
            var width = baseWidth + (col < extra ? 1 : 0);
            colLeft[col] = x;
            colWidth[col] = width;
            x += width + gap;
        }

        for (var index = 0; index < _visibleOrder.Count; index++)
        {
            var kind = _visibleOrder[index];
            if (!_visibleTileViews.TryGetValue(kind, out var view) || view.Cell.IsDisposed)
                continue;
            var col = index % columns;
            var row = index / columns;
            view.Cell.SetBounds(colLeft[col], row * (_cellHeight + gap), colWidth[col], _cellHeight);
        }

        var rows = (_visibleOrder.Count + columns - 1) / columns;
        var expectedHeight = rows * _cellHeight + (rows - 1) * gap;
        if (_tileGrid.Height != expectedHeight)
            _tileGrid.Height = expectedHeight;

        if (_dropTailSlot is { IsDisposed: false } tailSlot)
        {
            var remainder = _visibleOrder.Count % columns;
            if (remainder != 0)
            {
                var left = colLeft[remainder];
                tailSlot.SetBounds(left, (rows - 1) * (_cellHeight + gap), Math.Max(0, gridWidth - left), _cellHeight);
            }
        }
    }

    private void RefreshNewlyVisibleAsyncTiles(HashSet<OverviewTileKind> previousVisible)
    {
        if (IsDisposed)
            return;

        foreach (var kind in _visibleOrder.ToArray())
        {
            if (previousVisible.Contains(kind))
                continue;

            switch (kind)
            {
                case OverviewTileKind.Touchscreen:
                    _ = RunCacheRefreshSafeAsync(RefreshTouchscreenCacheAsync, true);
                    break;
                case OverviewTileKind.MicMute:
                    _ = RunCacheRefreshSafeAsync(RefreshMicMuteCacheAsync, true);
                    break;
                case OverviewTileKind.CameraMute:
                    _ = RunCacheRefreshSafeAsync(RefreshCameraCacheAsync, true);
                    break;
                case OverviewTileKind.SpeakerProfile:
                    _ = RunCacheRefreshSafeAsync(RefreshSpeakerCacheAsync, true);
                    break;
                case OverviewTileKind.MicScene:
                    _ = RunCacheRefreshSafeAsync(RefreshMicSceneCacheAsync, true);
                    break;
                case OverviewTileKind.CallNoiseReduction:
                    _ = RunCacheRefreshSafeAsync(RefreshCallNoiseCacheAsync, true);
                    break;
            }
        }
    }

    private void UpdateTileChrome(TileViewRefs view)
    {
        view.RemoveButton.Visible = _isEditing;
        view.DragHandle.Visible = _isEditing;
        view.Meter.Visible = !_isEditing && view.MeterShown;
        view.MiniSwitch.Visible = !_isEditing && view.MiniSwitchShown;
        view.JumpButton.Visible = !_isEditing
            && OverviewTileLayout.GetJumpPage(view.Kind) is { } jumpPage
            && Owner.PageIndex(jumpPage) >= 0;
        LayoutCaptionAndTopButtons(view);

        var cursor = _isEditing ? Cursors.SizeAll : Cursors.Hand;
        view.Cell.Cursor = cursor;
        view.Caption.Cursor = cursor;
        view.Value.Cursor = cursor;
        view.Sub.Cursor = cursor;
        view.Spinner.Cursor = cursor;
        view.Meter.Cursor = cursor;
        view.MiniSwitch.Cursor = cursor;
        view.IconView.Cursor = cursor;
        view.DragHandle.Cursor = cursor;
    }

    private void LayoutCaptionAndTopButtons(TileViewRefs view)
    {
        var cell = view.Cell;
        var innerX = view.InnerX;
        var textLeft = view.TextLeft;
        var contentRight = Math.Max(textLeft, cell.ClientSize.Width - innerX);
        var gutter = Owner.Scale(Metrics.Space4);

        var bx = Math.Max(textLeft, cell.ClientSize.Width - Math.Max(Owner.Scale(Metrics.Space8), innerX - Owner.Scale(Metrics.Space4)) - view.JumpButton.Width);
        view.JumpButton.SetBounds(bx, _topButtonTop, view.JumpButton.Width, view.JumpButton.Height);
        view.RemoveButton.SetBounds(bx, _topButtonTop, view.RemoveButton.Width, view.RemoveButton.Height);

        var handleSize = view.DragHandle.Width;
        var handleX = Math.Max(textLeft, bx - gutter - handleSize);
        var handleY = _topButtonTop + Math.Max(0, (view.RemoveButton.Height - handleSize) / 2);
        view.DragHandle.SetBounds(handleX, handleY, handleSize, handleSize);

        var topRightObstacleLeft = !_isEditing && OverviewTileLayout.GetJumpPage(view.Kind) is { } jp && Owner.PageIndex(jp) >= 0
            ? view.JumpButton.Left
            : _isEditing
                ? Math.Min(view.RemoveButton.Left, view.DragHandle.Left)
                : (int?)null;

        // Any label sharing a horizontal band with the top-right button or drag handle must
        // stop before it, otherwise it paints underneath and steals clicks.
        int WidthBesideTopButton(int rowTop, int rowHeight, int rowLeft)
        {
            var overlaps = topRightObstacleLeft is not null && rowTop < view.RemoveButton.Bottom && rowTop + rowHeight > _topButtonTop;
            var right = overlaps ? Math.Max(rowLeft, topRightObstacleLeft!.Value - gutter) : contentRight;
            return Math.Max(0, right - rowLeft);
        }

        var switchWidth = Owner.Scale(Metrics.TileSwitchWidth);
        var switchHeight = Owner.Scale(Metrics.TileSwitchHeight);
        var switchX = Math.Max(textLeft, contentRight - switchWidth);
        var switchBandTop = _valueTop;
        var switchBandBottom = _subTop + _subHeight;
        var switchY = switchBandTop + Math.Max(0, (switchBandBottom - switchBandTop - switchHeight) / 2);
        view.MiniSwitch.SetBounds(switchX, switchY, switchWidth, switchHeight);

        var bodyRight = !_isEditing && view.MiniSwitchShown
            ? Math.Max(textLeft, switchX - Owner.Scale(Metrics.Space8))
            : contentRight;

        view.Caption.Width = WidthBesideTopButton(view.Caption.Top, view.Caption.Height, view.Caption.Left);
        view.Value.Width = Math.Min(WidthBesideTopButton(view.Value.Top, view.Value.Height, view.Value.Left), Math.Max(0, bodyRight - view.Value.Left));
        var subAvailable = Math.Min(WidthBesideTopButton(view.Sub.Top, view.Sub.Height, textLeft), Math.Max(0, bodyRight - textLeft));
        LayoutSubRow(view, subAvailable);
        view.Meter.Width = Math.Max(0, contentRight - view.Meter.Left);
    }

    private void LayoutSubRow(TileViewRefs view, int availableWidth)
    {
        if (view.SpinnerShown)
        {
            var size = view.Spinner.Width;
            var gap = Owner.Scale(Metrics.Space4);
            var spinnerY = _subTop + Math.Max(0, (_subHeight - size) / 2);
            view.Spinner.Location = new Point(view.TextLeft, spinnerY);
            var subLeft = view.TextLeft + size + gap;
            view.Sub.Left = subLeft;
            view.Sub.Width = Math.Max(0, availableWidth - size - gap);
        }
        else
        {
            view.Sub.Left = view.TextLeft;
            view.Sub.Width = Math.Max(0, availableWidth);
        }
    }

    private TileViewRefs CreateTileView(OverviewTileKind kind)
    {
        var capturedKind = kind;
        var caption = GetTileTitle(capturedKind);
        var normal = AppTheme.TileSurface;
        var hovered = AppTheme.TileHover;
        var pressed = AppTheme.TilePressed;
        var normalBorder = AppTheme.TileBorder;
        var hoveredBorder = AppTheme.TileHoverBorder;

        var cell = new OverviewTile
        {
            BackColor = AppTheme.Card,
            SurfaceFill = normal,
            BorderColor = normalBorder,
            Margin = Padding.Empty,
            AccessibleName = caption,
            AccessibleRole = AccessibleRole.PushButton,
            Cursor = _isEditing ? Cursors.SizeAll : Cursors.Hand
        };

        var innerX = Owner.Scale(Metrics.TilePaddingX);
        var textLeft = innerX;
        var captionLeft = innerX + _iconSize + Owner.Scale(Metrics.Space8);

        var iconView = new PanelIconView(GetTileIcon(capturedKind))
        {
            Size = new Size(_iconSize, _iconSize),
            Location = new Point(innerX, _captionTop + Math.Max(0, (_captionHeight - _iconSize) / 2)),
            ForeColor = AppTheme.Muted,
            BackColor = normal,
            Margin = Padding.Empty
        };
        var captionLabel = new Label
        {
            Text = caption,
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Muted,
            BackColor = normal,
            AutoSize = false,
            AutoEllipsis = true,
            Height = _captionHeight,
            Location = new Point(captionLeft, _captionTop),
            Margin = Padding.Empty
        };
        var valueLabel = new FadingLabel
        {
            Text = "—",
            Font = AppTheme.ValueFont,
            ForeColor = AppTheme.Foreground,
            BackColor = normal,
            AutoSize = false,
            AutoEllipsis = true,
            Height = AppTheme.ValueFont.Height,
            Location = new Point(textLeft, _valueTop),
            Margin = Padding.Empty
        };
        var spinnerSize = Math.Max(10, Math.Min(_subHeight - Owner.Scale(Metrics.Space2), Owner.Scale(Metrics.IconInline)));
        var spinner = new TileSpinner
        {
            Size = new Size(spinnerSize, spinnerSize),
            BackColor = normal,
            Margin = Padding.Empty,
            Visible = false
        };
        var subLabel = new FadingLabel
        {
            Text = string.Empty,
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Muted,
            BackColor = normal,
            AutoSize = false,
            Height = _subHeight,
            Location = new Point(textLeft, _subTop),
            AutoEllipsis = true,
            Margin = Padding.Empty
        };
        var meter = new TileMeter(capturedKind == OverviewTileKind.Battery
            ? TileMeter.MeterKind.Range
            : TileMeter.MeterKind.Dots)
        {
            Height = _meterHeight,
            Location = new Point(textLeft, _meterTop),
            BackColor = normal,
            Margin = Padding.Empty
        };
        var miniSwitch = new OverviewMiniSwitch
        {
            BackColor = normal,
            Margin = Padding.Empty,
            Visible = false
        };

        var buttonSize = _buttonSize;
        var handleSize = Owner.Scale(Metrics.IconInline);
        var dragHandle = new PanelIconView(PanelIcon.DragHandle)
        {
            Size = new Size(handleSize, handleSize),
            ForeColor = AppTheme.Muted,
            BackColor = normal,
            Margin = Padding.Empty,
            Visible = false
        };
        var jumpButton = new FlatActionButton
        {
            Variant = ActionButtonVariant.Icon,
            Icon = PanelIcon.Chevron,
            IconPaddingPoints = Metrics.Space8,
            Text = string.Empty,
            Size = new Size(buttonSize, buttonSize),
            TabStop = true,
            AccessibleRole = AccessibleRole.PushButton,
            AccessibleName = caption,
            BackColor = normal,
            Margin = Padding.Empty,
            Visible = false
        };
        var removeButton = new FlatActionButton
        {
            Variant = ActionButtonVariant.Icon,
            Icon = PanelIcon.Close,
            IconPaddingPoints = Metrics.Space8,
            Text = string.Empty,
            Size = new Size(buttonSize, buttonSize),
            TabStop = true,
            AccessibleRole = AccessibleRole.PushButton,
            AccessibleName = L.T("Убрать плитку", "Remove tile", "移除磁贴"),
            BackColor = normal,
            Margin = Padding.Empty,
            Visible = false
        };

        cell.Controls.Add(iconView);
        cell.Controls.Add(captionLabel);
        cell.Controls.Add(valueLabel);
        cell.Controls.Add(spinner);
        cell.Controls.Add(subLabel);
        cell.Controls.Add(meter);
        cell.Controls.Add(miniSwitch);
        cell.Controls.Add(dragHandle);
        cell.Controls.Add(jumpButton);
        cell.Controls.Add(removeButton);
        // Controls[0] is topmost in WinForms: keep the top-right buttons above the labels.
        jumpButton.BringToFront();
        removeButton.BringToFront();

        var view = new TileViewRefs
        {
            Cell = cell,
            Caption = captionLabel,
            Value = valueLabel,
            Sub = subLabel,
            Spinner = spinner,
            Meter = meter,
            MiniSwitch = miniSwitch,
            IconView = iconView,
            DragHandle = dragHandle,
            JumpButton = jumpButton,
            RemoveButton = removeButton,
            Kind = capturedKind,
            InnerX = innerX,
            TextLeft = textLeft
        };

        cell.Resize += (_, _) => LayoutCaptionAndTopButtons(view);

        var childParts = new List<Control> { iconView, captionLabel, valueLabel, spinner, subLabel, meter, miniSwitch, dragHandle };
        var interactiveParts = new List<Control>(childParts.Count + 1) { cell };
        interactiveParts.AddRange(childParts);

        void Tint(Color fill, Color border, bool highlighted)
        {
            cell.SurfaceFill = fill;
            cell.BorderColor = border;
            foreach (var part in childParts)
                part.BackColor = fill;
            jumpButton.BackColor = fill;
            jumpButton.SubtleFill = highlighted && !_isEditing;
            removeButton.BackColor = fill;
            jumpButton.Invalidate();
            removeButton.Invalidate();
        }

        bool pointerOver = false;
        void RefreshTint()
        {
            var highlighted = cell.Focused || cell.ContainsFocus || cell.DropTarget || cell.JustDropped || pointerOver;
            Tint(highlighted ? hovered : normal, highlighted ? hoveredBorder : normalBorder, highlighted);
        }
        view.SetDropEdge = edge =>
        {
            cell.DropEdge = edge;
            RefreshTint();
        };
        view.SetJustDropped = active =>
        {
            cell.JustDropped = active;
            RefreshTint();
        };

        EventHandler onEnter = (_, _) =>
        {
            pointerOver = true;
            RefreshTint();
        };
        EventHandler onLeave = (_, _) =>
        {
            PostFromService(() =>
            {
                if (!IsDisposed && !cell.IsDisposed)
                {
                    pointerOver = cell.Visible && cell.RectangleToScreen(cell.ClientRectangle).Contains(Control.MousePosition);
                    RefreshTint();
                }
            });
        };

        foreach (var target in interactiveParts)
        {
            target.MouseEnter += onEnter;
            target.MouseLeave += onLeave;
            target.MouseDown += (_, e) =>
            {
                if (e.Button != MouseButtons.Left)
                    return;
                _suppressNextBodyClick = false;
                Tint(pressed, hoveredBorder, true);
                if (_isEditing)
                {
                    _dragSourceKind = capturedKind;
                    _dragStartScreen = Control.MousePosition;
                    _isDragging = false;
                }
            };
            target.MouseMove += (_, e) =>
            {
                if (!_isEditing || (e.Button & MouseButtons.Left) == 0 || _dragSourceKind != capturedKind)
                    return;
                HandleTileDragMove(capturedKind);
            };
            target.MouseUp += (_, e) =>
            {
                if (e.Button == MouseButtons.Left && _dragSourceKind == capturedKind)
                    CompleteTileDrag(capturedKind);
                if (!IsDisposed && !cell.IsDisposed)
                    RefreshTint();
            };
            target.MouseCaptureChanged += (_, _) =>
            {
                if (_dragSourceKind == capturedKind && _isDragging)
                    CancelTileDrag();
            };
        }
        foreach (var button in new[] { jumpButton, removeButton })
        {
            button.MouseEnter += onEnter;
            button.MouseLeave += onLeave;
        }
        cell.GotFocus += (_, _) => RefreshTint();
        cell.LostFocus += (_, _) => RefreshTint();
        jumpButton.GotFocus += (_, _) => RefreshTint();
        jumpButton.LostFocus += (_, _) => RefreshTint();
        removeButton.GotFocus += (_, _) => RefreshTint();
        removeButton.LostFocus += (_, _) => RefreshTint();

        cell.Activate = () =>
        {
            if (!_isEditing)
                _ = SwitchTileAsync(capturedKind);
        };
        EventHandler onBodyClick = (_, _) =>
        {
            if (IsDisposed || cell.IsDisposed)
                return;
            if (_suppressNextBodyClick)
            {
                _suppressNextBodyClick = false;
                return;
            }
            RunGuarded(() =>
            {
                if (_isEditing)
                    ShowTileActionsMenu(capturedKind);
                else
                    _ = SwitchTileAsync(capturedKind);
            });
        };
        cell.Click += onBodyClick;
        captionLabel.Click += onBodyClick;
        valueLabel.Click += onBodyClick;
        spinner.Click += onBodyClick;
        subLabel.Click += onBodyClick;
        meter.Click += onBodyClick;
        miniSwitch.Click += onBodyClick;
        iconView.Click += onBodyClick;
        dragHandle.Click += onBodyClick;

        jumpButton.Click += (_, _) =>
        {
            if (IsDisposed)
                return;
            RunGuarded(() =>
            {
                if (OverviewTileLayout.GetJumpPage(capturedKind) is { } p && Owner.PageIndex(p) >= 0)
                    Owner.SelectPage(p);
            });
        };
        removeButton.Click += (_, _) =>
        {
            if (IsDisposed)
                return;
            RunGuarded(() => RemoveConfiguredTile(capturedKind));
        };
        cell.KeyCommand = e => HandleTileKey(capturedKind, e);

        LayoutCaptionAndTopButtons(view);
        Tint(normal, normalBorder, false);
        return view;
    }

    private bool HandleTileKey(OverviewTileKind kind, KeyEventArgs e)
    {
        int idx = _visibleOrder.IndexOf(kind);
        if (idx < 0)
            return false;

        int? targetIndex = e.KeyCode switch
        {
            Keys.Left => OverviewTileLayout.MoveFocusIndex(idx, _visibleOrder.Count, _tileColumns, 0, -1),
            Keys.Right => OverviewTileLayout.MoveFocusIndex(idx, _visibleOrder.Count, _tileColumns, 0, 1),
            Keys.Up => OverviewTileLayout.MoveFocusIndex(idx, _visibleOrder.Count, _tileColumns, -1, 0),
            Keys.Down => OverviewTileLayout.MoveFocusIndex(idx, _visibleOrder.Count, _tileColumns, 1, 0),
            _ => null
        };
        if (e.KeyCode is not (Keys.Left or Keys.Right or Keys.Up or Keys.Down))
        {
            switch (e.KeyCode)
            {
                case Keys.Delete:
                    if (_isEditing)
                    {
                        RunGuarded(() => RemoveConfiguredTile(kind));
                        return true;
                    }
                    return false;
                case Keys.Enter:
                case Keys.Space:
                    if (_isEditing)
                    {
                        RunGuarded(() => ShowTileActionsMenu(kind));
                        return true;
                    }
                    return false;
                default:
                    return false;
            }
        }

        if (targetIndex is { } target)
            if (_visibleTileViews.TryGetValue(_visibleOrder[target], out var targetView))
                targetView.Cell.Focus();
        return true;
    }

    internal override void RefreshState()
    {
        if (IsDisposed)
            return;

        var state = DeviceState.Read();
        _state = state;

        // Single display-mode query per RefreshState: reused by both the refresh-rate tile
        // values and the auto-switch support flag. Never runs in the one-second timer.
        if (RefreshRateController.Query() is { } display)
        {
            _refreshDisplay = display;
            _refreshRates = RefreshRateController.AvailableRates(display);
            _refreshRateSingleDisplay = RefreshRateController.IsSingleDisplay();
            _refreshRateAutoSupported = OverviewTileLayout.IsAutoRefreshRateSupported(_refreshRates.Count);
        }
        else
        {
            _refreshDisplay = null;
            _refreshRates = Array.Empty<uint>();
            _refreshRateSingleDisplay = false;
            _refreshRateAutoSupported = false;
        }

        // Fast path for non-blocking cached audio properties (skipped while the tile is writing).
        if (!_busyTiles.Contains(OverviewTileKind.MicScene))
            _micSceneCache = AudioController.CachedMicrophone;
        if (WindowsPowerModeController.IsOverlaySupported)
        {
            _windowsBalancedScheme = WindowsPowerModeController.IsBalancedSchemeActive();
            _windowsPowerMode = _windowsBalancedScheme ? WindowsPowerModeController.GetCurrentMode() : null;
        }
        else
        {
            _windowsBalancedScheme = false;
            _windowsPowerMode = null;
        }

        // Reconcile visibility before refreshing values so returning to Overview picks up
        // changes such as BIOS ICC restore, display topology changes, or single-rate panels.
        if (!ReconcileTilesIfNeeded())
        {
            foreach (var kind in _visibleOrder.ToArray())
                RefreshVisibleTileValuesOnly(kind);
        }

        // Throttled (2 s), visible-only background verification for the cached async tiles.
        _ = RunCacheRefreshSafeAsync(RefreshTouchscreenCacheAsync, false);
        _ = RunCacheRefreshSafeAsync(RefreshMicMuteCacheAsync, false);
        _ = RunCacheRefreshSafeAsync(RefreshCameraCacheAsync, false);
        _ = RunCacheRefreshSafeAsync(RefreshSpeakerCacheAsync, false);
        _ = RunCacheRefreshSafeAsync(RefreshMicSceneCacheAsync, false);
        _ = RunCacheRefreshSafeAsync(RefreshCallNoiseCacheAsync, false);

        // Opening or switching to the page is also what starts the one-second sampling;
        // the first sample only establishes the CPU and network baselines.
        UpdateSystemSampling();
        if (!state.HasHardwareState)
            RequestTaskBindingCheck();
        UpdateSensorValues();
    }

    // Switch tiles light one blue segment only while on; off (or unknown) leaves the whole
    // track in Separator. Setting Tone.Muted on segment 0 instead would paint a bright gray
    // highlight bar, which still reads as active at a glance.
    private void ShowRangeMeter(TileViewRefs view, int start, int end, int? marker, bool activeAccent)
    {
        view.MeterShown = true;
        view.MiniSwitchShown = false;
        view.Meter.Kind = TileMeter.MeterKind.Range;
        view.Meter.Tone = activeAccent ? Tone.Accent : Tone.Muted;
        view.Meter.SetRange(start, end, marker);
        view.Meter.Visible = !_isEditing;
        view.MiniSwitch.Visible = false;
        view.IconView.ForeColor = activeAccent ? AppTheme.Accent : AppTheme.Muted;
        LayoutCaptionAndTopButtons(view);
    }

    private void ShowLevelsMeter(TileViewRefs view, int count, int? selected, bool activeAccent)
    {
        view.MeterShown = true;
        view.MiniSwitchShown = false;
        view.Meter.Kind = TileMeter.MeterKind.Levels;
        view.Meter.Tone = activeAccent ? Tone.Accent : Tone.Muted;
        view.Meter.SetSegments(count, selected);
        view.Meter.Visible = !_isEditing;
        view.MiniSwitch.Visible = false;
        view.IconView.ForeColor = activeAccent ? AppTheme.Accent : AppTheme.Muted;
        LayoutCaptionAndTopButtons(view);
    }

    private void ShowDotsMeter(TileViewRefs view, int count, int? selected, Tone tone, bool activeAccent)
    {
        view.MeterShown = true;
        view.MiniSwitchShown = false;
        view.Meter.Kind = TileMeter.MeterKind.Dots;
        view.Meter.Tone = tone;
        view.Meter.SetSegments(count, selected);
        view.Meter.Visible = !_isEditing;
        view.MiniSwitch.Visible = false;
        view.IconView.ForeColor = activeAccent ? AppTheme.Accent : AppTheme.Muted;
        LayoutCaptionAndTopButtons(view);
    }

    private void ShowSwitchIndicator(TileViewRefs view, bool? on)
    {
        view.MeterShown = false;
        view.MiniSwitchShown = on.HasValue;
        view.Meter.Visible = false;
        if (on is { } state)
            view.MiniSwitch.IsOn = state;
        view.MiniSwitch.Visible = !_isEditing && on.HasValue;
        view.IconView.ForeColor = on == true ? AppTheme.Accent : AppTheme.Muted;
        LayoutCaptionAndTopButtons(view);
    }

    private void RefreshVisibleTileValuesOnly(OverviewTileKind kind)
    {
        if (IsDisposed || !_visibleTileViews.TryGetValue(kind, out var view) || view.Cell.IsDisposed)
            return;

        switch (kind)
        {
            case OverviewTileKind.Battery:
            {
                var power = SystemInformation.PowerStatus;
                var percent = DeviceState.BatteryPercent(power);
                view.Value.Text = percent is { } value ? $"{value}%" : "—";
                var batteryModeText = HardwareSettings.OneTimeFullChargeRestoreMode.HasValue
                    ? L.T("Разовый 100%", "100% once", "临时充满")
                    : ModeName(_state.BatteryMode);
                view.Sub.Text = $"{PowerWord(power)} · {batteryModeText}";
                var range = _state.ChargeStart.HasValue && _state.ChargeEnd.HasValue
                    ? (Start: _state.ChargeStart.Value, End: _state.ChargeEnd.Value)
                    : DeviceState.NominalRange(_state.BatteryMode) ?? (0, 100);
                ShowRangeMeter(view, range.Start, range.End, percent, percent.HasValue);
                break;
            }
            case OverviewTileKind.Backlight:
            {
                view.Value.Text = BacklightName(_state.Backlight);
                view.Sub.Text = TimeoutName(_state.KeyboardBacklightTimeout ?? HardwareSettings.KeyboardBacklightTimeout);
                var level = _state.Backlight;
                var active = level is KeyboardBacklightLevel.Low or KeyboardBacklightLevel.High;
                ShowDotsMeter(view, 3, level switch
                {
                    KeyboardBacklightLevel.Off => 0,
                    KeyboardBacklightLevel.Low => 1,
                    KeyboardBacklightLevel.High => 2,
                    _ => (int?)null
                }, active ? Tone.Accent : Tone.Muted, active);
                break;
            }
            case OverviewTileKind.RefreshRate:
                if (_refreshDisplay is { } display)
                {
                    view.Value.Text = $"{display.Hertz} Hz";
                    var suffix = _refreshRateSingleDisplay
                        ? (SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Online
                            ? L.T("от сети", "on AC power", "接通电源")
                            : L.T("от батареи", "on battery", "使用电池"))
                        : L.T("несколько экранов", "multi-display", "多屏显示");
                    view.Sub.Text = $"{display.Width}×{display.Height} · {suffix}";
                    var segments = Math.Clamp(_refreshRates.Count, 1, 6);
                    var activeIndex = -1;
                    for (var index = 0; index < _refreshRates.Count; index++)
                    {
                        if (_refreshRates[index] == display.Hertz)
                        {
                            activeIndex = index;
                            break;
                        }
                    }
                    int? selectedSegment = activeIndex < 0
                        ? null
                        : _refreshRates.Count <= segments
                            ? activeIndex
                            : (int)Math.Round(activeIndex * (segments - 1) / (double)(_refreshRates.Count - 1));
                    ShowLevelsMeter(view, segments, selectedSegment, selectedSegment.HasValue);
                }
                else
                {
                    view.Value.Text = "—";
                    view.Sub.Text = L.T("встроенный экран не найден", "no internal display", "未找到内置屏幕");
                    ShowLevelsMeter(view, 2, null, false);
                }
                break;
            case OverviewTileKind.Performance:
                if (_state.HunterModeActive)
                {
                    view.Value.Text = "HUNTER";
                    view.Sub.Text = L.T(
                        "управляется HONOR PC Manager",
                        "controlled by HONOR PC Manager",
                        "由电脑管家控制");
                    ShowDotsMeter(view, 2, null, Tone.Muted, false);
                }
                else
                {
                    var perf = _state.PerformanceModeActive;
                    view.Value.Text = perf
                        ? L.T("производительный", "performance", "高性能")
                        : L.T("умный", "smart", "智能");
                    view.Sub.Text = perf
                        ? L.T("Fn+P выключает", "Fn+P turns it off", "Fn+P 可关闭")
                        : L.T("Fn+P включает", "Fn+P turns it on", "Fn+P 可开启");
                    ShowDotsMeter(view, 2, perf ? 1 : 0, perf ? Tone.Accent : Tone.Muted, perf);
                }
                break;
            case OverviewTileKind.KeepAwake:
            {
                var on = Owner.KeepAwake.IsActive;
                view.Value.Text = OnOffText(on);
                view.Sub.Text = Owner.KeepAwake.FormatStatus();
                ShowSwitchIndicator(view, on);
                break;
            }
            case OverviewTileKind.EyeCare:
            {
                var on = HardwareSettings.EyeCareEnabled;
                view.Value.Text = OnOffText(on);
                view.Sub.Text = on
                    ? HardwareSettings.EyeCareTemperature switch
                    {
                        EyeCareTemperature.Cool => L.T("Холодный", "Cool", "冷"),
                        EyeCareTemperature.Standard => L.T("Нейтральный", "Neutral", "标准"),
                        EyeCareTemperature.Warm => L.T("Тёплый", "Warm", "暖"),
                        _ => ""
                    }
                    : L.T("Выключено", "Off", "已关闭");
                ShowSwitchIndicator(view, on);
                break;
            }
            case OverviewTileKind.WinKeyLock:
            {
                var mode = Owner.WinKeyLock.Mode;
                view.Value.Text = OnOffText(mode != WinKeyLockMode.Normal);
                view.Sub.Text = WinKeyLockService.ModeName(mode);
                ShowSwitchIndicator(view, mode != WinKeyLockMode.Normal);
                break;
            }
            case OverviewTileKind.BacklightSchedule:
            {
                var on = HardwareSettings.BacklightScheduleEnabled;
                view.Value.Text = OnOffText(on);
                view.Sub.Text = $"{L.T("Вкл", "On", "开")} {HardwareSettings.BacklightOnHour:00}:00 · {L.T("Выкл", "Off", "关")} {HardwareSettings.BacklightOffHour:00}:00";
                ShowSwitchIndicator(view, on);
                break;
            }
            case OverviewTileKind.FnLock:
            {
                var mode = _state.FnLock;
                view.Value.Text = mode switch
                {
                    FnLockMode.Multimedia => L.T("Мультимедиа", "Media keys", "多媒体键"),
                    FnLockMode.FunctionKeys => L.T("Функциональные", "Fn keys", "Fn 键"),
                    _ => "—"
                };
                view.Sub.Text = mode switch
                {
                    FnLockMode.Multimedia => L.T("Клавиши F1–F12", "Press F1–F12", "F1–F12 直接触发"),
                    FnLockMode.FunctionKeys => L.T("Fn + F1–F12", "Press Fn + F1–F12", "Fn + F1–F12 触发"),
                    _ => ""
                };
                ShowDotsMeter(view, 2, mode == FnLockMode.Multimedia ? 0 : mode == FnLockMode.FunctionKeys ? 1 : (int?)null,
                    Tone.Accent, mode.HasValue);
                break;
            }
            case OverviewTileKind.LidOpenPowerOn:
            {
                var lid = _state.LidOpenPowerOn ?? HardwareSettings.LidOpenPowerOn;
                view.Value.Text = lid is { } v ? OnOffText(v) : "—";
                view.Sub.Text = L.T("При открытии крышки", "On lid open", "开盖时开机");
                ShowSwitchIndicator(view, lid);
                break;
            }
            case OverviewTileKind.CallNoiseReduction:
            {
                var callNoise = _callNoiseEnabledCache;
                view.Value.Text = callNoise is { } b ? OnOffText(b) : "—";
                view.Sub.Text = L.T("Шумоподавление", "Noise reduction", "通话降噪");
                ShowSwitchIndicator(view, callNoise);
                break;
            }
            case OverviewTileKind.ExternalBrightness:
            {
                var on = HardwareSettings.ExternalBrightnessSync;
                view.Value.Text = OnOffText(on);
                view.Sub.Text = L.T("Синхронизация с экраном", "Sync with display", "随亮度调节联动");
                ShowSwitchIndicator(view, on);
                break;
            }
            case OverviewTileKind.ColorMode:
            {
                var available = AvailableColorSpaces();
                var current = HardwareSettings.EyeCareColorSpace;
                var isCalibrated = current != EyeCareColorSpace.Native;
                view.Value.Text = ColorModeController.ModeName(current);
                view.Sub.Text = L.T("Цветовая калибровка", "Colour calibration", "色彩校准");
                var idx = available.IndexOf(current);
                var dots = Math.Clamp(available.Count, 2, 6);
                int? selectedDot = idx < 0
                    ? null
                    : available.Count <= dots
                        ? idx
                        : !isCalibrated
                            ? 0
                            : Math.Clamp(
                                1 + (int)Math.Round((idx - 1) * (dots - 2) / (double)Math.Max(1, available.Count - 2)),
                                1,
                                dots - 1);
                ShowDotsMeter(view, dots, selectedDot, isCalibrated ? Tone.Accent : Tone.Muted, isCalibrated);
                break;
            }
            case OverviewTileKind.Touchscreen:
            {
                var touch = _touchscreen.Enabled;
                view.Value.Text = touch is { } v ? OnOffText(v) : "—";
                view.Sub.Text = L.T("Сенсорный экран", "Touchscreen", "触摸屏");
                ShowSwitchIndicator(view, touch);
                break;
            }
            case OverviewTileKind.EyeCareColorMode:
            {
                var mode = HardwareSettings.EyeCareColorMode;
                view.Value.Text = mode switch
                {
                    EyeCareColorMode.Off => L.T("Выключено", "Off", "关闭"),
                    EyeCareColorMode.Ebook => L.T("Электронная книга", "E-book", "电子书"),
                    EyeCareColorMode.Comfort => L.T("Комфортный показ", "Comfort display", "舒视显示"),
                    _ => "—"
                };
                view.Sub.Text = L.T("Оттенок экрана", "Screen tone", "护眼色调");
                var active = mode is EyeCareColorMode.Ebook or EyeCareColorMode.Comfort;
                ShowDotsMeter(view, 3, mode switch
                {
                    EyeCareColorMode.Off => 0,
                    EyeCareColorMode.Ebook => 1,
                    EyeCareColorMode.Comfort => 2,
                    _ => (int?)null
                }, active ? Tone.Accent : Tone.Muted, active);
                break;
            }
            case OverviewTileKind.NaturalLight:
            {
                var on = HardwareSettings.EyeCareNaturalLight;
                view.Value.Text = OnOffText(on);
                view.Sub.Text = L.T("Ритм яркости", "Brightness rhythm", "亮度节律");
                ShowSwitchIndicator(view, on);
                break;
            }
            case OverviewTileKind.RefreshRateAutoSwitch:
            {
                var on = HardwareSettings.RefreshRateSwitch;
                view.Value.Text = OnOffText(on);
                view.Sub.Text = L.T("Правила питания", "Power rules", "电源规则");
                ShowSwitchIndicator(view, on);
                break;
            }
            case OverviewTileKind.FunctionHotkeys:
            {
                var on = HardwareSettings.FunctionHotkeysEnabled;
                view.Value.Text = OnOffText(on);
                view.Sub.Text = L.T("Быстрые клавиши Fn", "Fn shortcuts", "Fn 快捷键");
                ShowSwitchIndicator(view, on);
                break;
            }
            case OverviewTileKind.LowChargerAlert:
            {
                var on = HardwareSettings.LowPowerChargerAlertEnabled;
                view.Value.Text = OnOffText(on);
                view.Sub.Text = L.T("При подключении сети", "On AC plug-in", "接电时检测");
                ShowSwitchIndicator(view, on);
                break;
            }
            case OverviewTileKind.LowBatteryAlert:
            {
                var on = HardwareSettings.LowBatteryAlertEnabled;
                view.Value.Text = OnOffText(on);
                view.Sub.Text = $"{HardwareSettings.LowBatteryAlertPercent}%";
                ShowSwitchIndicator(view, on);
                break;
            }
            case OverviewTileKind.Notifications:
            {
                var on = HardwareSettings.NotificationsEnabled;
                view.Value.Text = OnOffText(on);
                view.Sub.Text = L.T("Уведомления панели", "App notifications", "应用通知");
                ShowSwitchIndicator(view, on);
                break;
            }
            case OverviewTileKind.TouchpadGestureBrightness:
            case OverviewTileKind.TouchpadGestureVolume:
            case OverviewTileKind.TouchpadGestureControlCenter:
            case OverviewTileKind.TouchpadGestureWindowCorners:
            {
                var on = HardwareSettings.GetTouchpadEdgeGesture(EdgeGestureOf(kind)) ?? true;
                view.Value.Text = OnOffText(on);
                view.Sub.Text = L.T("Жест тачпада", "Touchpad gesture", "触控板手势");
                ShowSwitchIndicator(view, on);
                break;
            }
            case OverviewTileKind.TouchpadPressure:
                view.Value.Text = HardwareSettings.TouchpadPressure switch
                {
                    TouchpadPressureSensitivity.Low => L.T("Низкая", "Low", "低"),
                    TouchpadPressureSensitivity.High => L.T("Высокая", "High", "高"),
                    _ => "—"
                };
                view.Sub.Text = HardwareSettings.TouchpadPressure is null
                    ? L.T("По умолчанию", "Factory default", "出厂默认")
                    : L.T("Настроено вручную", "Set manually", "手动设置");
                ShowLevelsMeter(view, 2, HardwareSettings.TouchpadPressure switch
                {
                    TouchpadPressureSensitivity.Low => 0,
                    TouchpadPressureSensitivity.High => 1,
                    _ => (int?)null
                }, HardwareSettings.TouchpadPressure.HasValue);
                break;
            case OverviewTileKind.TouchpadHaptics:
                view.Value.Text = HardwareSettings.TouchpadHaptics switch
                {
                    TouchpadHapticsLevel.Low => L.T("Низкая", "Low", "低"),
                    TouchpadHapticsLevel.Medium => L.T("Умеренная", "Medium", "中"),
                    TouchpadHapticsLevel.High => L.T("Высокая", "High", "高"),
                    _ => "—"
                };
                view.Sub.Text = HardwareSettings.TouchpadHaptics is null
                    ? L.T("По умолчанию", "Factory default", "出厂默认")
                    : L.T("Настроено вручную", "Set manually", "手动设置");
                ShowLevelsMeter(view, 3, HardwareSettings.TouchpadHaptics switch
                {
                    TouchpadHapticsLevel.Low => 0,
                    TouchpadHapticsLevel.Medium => 1,
                    TouchpadHapticsLevel.High => 2,
                    _ => (int?)null
                }, HardwareSettings.TouchpadHaptics.HasValue);
                break;
            case OverviewTileKind.AutoStart:
            {
                var on = StartupManager.IsEnabled;
                view.Value.Text = OnOffText(on);
                view.Sub.Text = L.T("Вместе с Windows", "With Windows", "随 Windows 启动");
                ShowSwitchIndicator(view, on);
                break;
            }
            case OverviewTileKind.WindowTopMost:
            {
                var on = Owner.TopMostEnabled;
                view.Value.Text = OnOffText(on);
                view.Sub.Text = L.T("Только свободное окно", "Floating window only", "仅浮动窗口生效");
                ShowSwitchIndicator(view, on);
                break;
            }
            case OverviewTileKind.SpeakerProfile:
            {
                view.Value.Text = _speakerProfileCache is { } p ? SpeakerEffectController.Name(p) : "—";
                view.Sub.Text = L.T("Профиль звука", "Sound profile", "音效模式");
                var profiles = SpeakerEffectController.Profiles;
                var currentIndex = -1;
                for (var i = 0; i < profiles.Length; i++)
                {
                    if (profiles[i] == _speakerProfileCache)
                    {
                        currentIndex = i;
                        break;
                    }
                }
                if (profiles.Length >= 1 && profiles.Length <= 6)
                    ShowDotsMeter(view, profiles.Length, currentIndex >= 0 && currentIndex < profiles.Length ? currentIndex : (int?)null,
                        Tone.Accent, currentIndex >= 0);
                else
                    ShowDotsMeter(view, 5, null, Tone.Muted, false);
                break;
            }
            case OverviewTileKind.MicScene:
                view.Value.Text = _micSceneCache is { } m ? MicrophoneSceneController.Name(m) : "—";
                view.Sub.Text = L.T("Режим микрофона", "Mic mode", "拾音模式");
                ShowDotsMeter(view, 3, _micSceneCache switch
                {
                    MicrophoneScene.Single => 0,
                    MicrophoneScene.Group => 1,
                    MicrophoneScene.Ambient => 2,
                    _ => (int?)null
                }, Tone.Accent, _micSceneCache.HasValue);
                break;
            case OverviewTileKind.WindowsTheme:
            {
                var dark = SystemTheme.IsDark;
                view.Value.Text = dark ? L.T("Тёмная", "Dark", "深色") : L.T("Светлая", "Light", "浅色");
                view.Sub.Text = L.T("Система и приложения", "System and apps", "系统与应用");
                ShowDotsMeter(view, 2, dark ? 1 : 0, Tone.Accent, true);
                break;
            }
            case OverviewTileKind.MicMute:
                view.IconView.Icon = _micMutedCache == true ? PanelIcon.MicrophoneOff : PanelIcon.Microphone;
                view.Value.Text = _micMutedCache switch
                {
                    true => L.T("Выключен", "Muted", "已静音"),
                    false => L.T("Включён", "On", "开启"),
                    null => "—"
                };
                view.Sub.Text = _micMutedCache switch
                {
                    true => L.T("Микрофон заглушён", "Microphone muted", "输入已静音"),
                    false => L.T("Микрофон активен", "Microphone active", "正在收音"),
                    null => L.T("Нет устройства ввода", "No input device", "未读到输入设备")
                };
                ShowSwitchIndicator(view, _micMutedCache is { } micMuted ? !micMuted : null);
                break;
            case OverviewTileKind.CameraMute:
                view.IconView.Icon = _cameraOffCache == true ? PanelIcon.CameraOff : PanelIcon.Camera;
                view.Value.Text = _cameraOffCache is { } cameraOff ? OnOffText(!cameraOff) : "—";
                view.Sub.Text = _cameraOffCache switch
                {
                    true => L.T("Камера отключена", "Camera blocked", "已遮黑输出"),
                    false => L.T("Камера активна", "Camera on", "画面正常输出"),
                    null => L.T("Камера", "Camera", "摄像头")
                };
                ShowSwitchIndicator(view, _cameraOffCache is { } offState ? !offState : null);
                break;
            case OverviewTileKind.WindowsPowerMode:
                if (!_windowsBalancedScheme)
                {
                    view.Value.Text = "—";
                    view.Sub.Text = L.T("Не сбалансированная схема", "Not on Balanced plan", "非平衡电源计划");
                    ShowLevelsMeter(view, 3, null, false);
                }
                else
                {
                    view.Value.Text = _windowsPowerMode is { } mode
                        ? WindowsPowerModeController.ModeName(mode)
                        : "—";
                    view.Sub.Text = HardwareSettings.WindowsPowerModeAutoSwitch
                        ? L.T("Автопереключение", "Auto-switch on power", "随电源自动切换")
                        : L.T("Схема питания", "Power overlay", "电源滑块模式");
                    ShowLevelsMeter(view, 3, _windowsPowerMode switch
                    {
                        WindowsPowerMode.BestPowerEfficiency => 0,
                        WindowsPowerMode.Balanced => 1,
                        WindowsPowerMode.BestPerformance => 2,
                        _ => (int?)null
                    }, _windowsPowerMode.HasValue);
                }
                break;
            case OverviewTileKind.OneTimeFullCharge:
            {
                var restoreMode = HardwareSettings.OneTimeFullChargeRestoreMode;
                var active = restoreMode.HasValue;
                view.Value.Text = OnOffText(active);
                view.Sub.Text = active
                    ? $"{L.T("Затем", "Then", "充满后恢复")} {ModeName(restoreMode)}"
                    : _state.BatteryMode == BatteryProtectionMode.Disabled
                        ? L.T("Лимит уже выключен", "Limit is already off", "当前已允许充满")
                        : _state.BatteryMode is null
                            ? L.T("Нет данных о лимите", "Limit unknown", "未读到充电范围")
                            : L.T("Зарядит один раз до 100%", "Charge to 100% once", "本次充至 100% 后恢复");
                ShowSwitchIndicator(view, active ? true : _state.BatteryMode is null ? null : false);
                break;
            }
        }

        view.BaseSubText = view.Sub.Text;
        ApplyTileFeedbackToView(kind, view);
    }

    private async Task SwitchTileAsync(OverviewTileKind kind)
    {
        if (IsDisposed || _isEditing)
            return;

        try
        {
            switch (kind)
            {
                case OverviewTileKind.Battery:
                    await ToggleBatteryTileAsync();
                    break;
                case OverviewTileKind.Performance:
                    await TogglePerformanceTileAsync();
                    break;
                case OverviewTileKind.Backlight:
                    await ToggleBacklightTileAsync();
                    break;
                case OverviewTileKind.RefreshRate:
                    await CycleRefreshRateTileAsync();
                    break;
                case OverviewTileKind.KeepAwake:
                    ToggleKeepAwakeTile();
                    break;
                case OverviewTileKind.EyeCare:
                    await ApplyEyeCareTileAsync(kind, () => Owner.EyeCare.SetEnabledAsync(!HardwareSettings.EyeCareEnabled), colorSpace: false);
                    break;
                case OverviewTileKind.WinKeyLock:
                    ToggleWinKeyLockTile();
                    break;
                case OverviewTileKind.BacklightSchedule:
                    await ToggleBacklightScheduleTileAsync();
                    break;
                case OverviewTileKind.FnLock:
                    await ToggleFnLockTileAsync();
                    break;
                case OverviewTileKind.LidOpenPowerOn:
                    await ToggleLidOpenPowerOnTileAsync();
                    break;
                case OverviewTileKind.CallNoiseReduction:
                    if (!CallNoiseReductionController.IsAvailableCached)
                        ShowUnavailableTileStatus(kind);
                    else
                        await ToggleCallNoiseTileAsync();
                    break;
                case OverviewTileKind.ExternalBrightness:
                    ToggleExternalBrightnessTile();
                    break;
                case OverviewTileKind.ColorMode:
                {
                    if (!OverviewTileLayout.IsColorModeSupported(
                        ColorModeController.IsSupported(),
                        ColorModeController.IsColorSpaceAvailable()))
                    {
                        ShowUnavailableTileStatus(kind);
                        break;
                    }
                    var available = AvailableColorSpaces();
                    var next = OverviewTileLayout.NextColorSpace(HardwareSettings.EyeCareColorSpace, available);
                    if (next == HardwareSettings.EyeCareColorSpace)
                    {
                        ShowUnavailableTileStatus(kind);
                        break;
                    }
                    await ApplyEyeCareTileAsync(kind, () => Owner.EyeCare.SetColorSpaceAsync(next), colorSpace: true);
                    break;
                }
                case OverviewTileKind.Touchscreen:
                    await ToggleTouchscreenTileAsync();
                    break;
                case OverviewTileKind.EyeCareColorMode:
                {
                    if (!OverviewTileLayout.IsEyeCareColorModeSupported(PixelTransformation.IsAvailable()))
                    {
                        ShowUnavailableTileStatus(kind);
                        break;
                    }
                    var next = OverviewTileLayout.NextEyeCareColorMode(HardwareSettings.EyeCareColorMode);
                    await ApplyEyeCareTileAsync(kind, () => Owner.EyeCare.SetColorModeAsync(next), colorSpace: false);
                    break;
                }
                case OverviewTileKind.NaturalLight:
                    await ApplyEyeCareTileAsync(kind, () => Owner.EyeCare.SetNaturalLightAsync(!HardwareSettings.EyeCareNaturalLight), colorSpace: false);
                    break;
                case OverviewTileKind.RefreshRateAutoSwitch:
                    await ToggleRefreshRateAutoSwitchTileAsync();
                    break;
                case OverviewTileKind.FunctionHotkeys:
                    ToggleRegistrySwitchTile(kind, () =>
                    {
                        try { HardwareSettings.FunctionHotkeysEnabled = !HardwareSettings.FunctionHotkeysEnabled; ShowTileApplied(kind); }
                        catch (Exception ex) { AppLog.Error("Could not toggle function hotkeys", ex); ShowTileStatus(kind, DescribeOutcome(HardwareApplyOutcome.Failed, ex.Message), AppTheme.Danger); }
                    });
                    break;
                case OverviewTileKind.LowChargerAlert:
                    ToggleRegistrySwitchTile(kind, () =>
                    {
                        try { HardwareSettings.LowPowerChargerAlertEnabled = !HardwareSettings.LowPowerChargerAlertEnabled; ShowTileApplied(kind); }
                        catch (Exception ex) { AppLog.Error("Could not toggle charger alert", ex); ShowTileStatus(kind, DescribeOutcome(HardwareApplyOutcome.Failed, ex.Message), AppTheme.Danger); }
                    });
                    break;
                case OverviewTileKind.LowBatteryAlert:
                    ToggleRegistrySwitchTile(kind, () =>
                    {
                        try { HardwareSettings.LowBatteryAlertEnabled = !HardwareSettings.LowBatteryAlertEnabled; ShowTileApplied(kind); }
                        catch (Exception ex) { AppLog.Error("Could not toggle battery alert", ex); ShowTileStatus(kind, DescribeOutcome(HardwareApplyOutcome.Failed, ex.Message), AppTheme.Danger); }
                    });
                    break;
                case OverviewTileKind.Notifications:
                    ToggleRegistrySwitchTile(kind, () =>
                    {
                        try { HardwareSettings.NotificationsEnabled = !HardwareSettings.NotificationsEnabled; ShowTileApplied(kind); }
                        catch (Exception ex) { AppLog.Error("Could not toggle notifications", ex); ShowTileStatus(kind, DescribeOutcome(HardwareApplyOutcome.Failed, ex.Message), AppTheme.Danger); }
                    });
                    break;
                case OverviewTileKind.TouchpadGestureBrightness:
                case OverviewTileKind.TouchpadGestureVolume:
                case OverviewTileKind.TouchpadGestureControlCenter:
                case OverviewTileKind.TouchpadGestureWindowCorners:
                    if (!OverviewTileLayout.IsGestureTileSupported(
                        TouchpadVendorLink.IsSupported(),
                        TouchpadVendorLink.IsGestureSupported(EdgeGestureOf(kind))))
                        ShowUnavailableTileStatus(kind);
                    else
                        await ToggleGestureTileAsync(EdgeGestureOf(kind), _statusLabel);
                    break;
                case OverviewTileKind.TouchpadPressure:
                    if (!TouchpadHapticsController.IsSupported())
                        ShowUnavailableTileStatus(kind);
                    else
                        await ApplyTouchpadTileAsync(kind, () => TouchpadApplyService.ApplyPressureAsync(OverviewTileLayout.NextTouchpadPressure(HardwareSettings.TouchpadPressure)));
                    break;
                case OverviewTileKind.TouchpadHaptics:
                    if (!TouchpadHapticsController.IsSupported())
                        ShowUnavailableTileStatus(kind);
                    else
                        await ApplyTouchpadTileAsync(kind, () => TouchpadApplyService.ApplyHapticsAsync(OverviewTileLayout.NextTouchpadHaptics(HardwareSettings.TouchpadHaptics)));
                    break;
                case OverviewTileKind.AutoStart:
                    ToggleRegistrySwitchTile(kind, () =>
                    {
                        try { StartupManager.SetEnabled(!StartupManager.IsEnabled); ShowTileApplied(kind); }
                        catch (Exception ex) { AppLog.Error("Could not change autostart", ex); ShowTileStatus(kind, DescribeOutcome(HardwareApplyOutcome.Failed, ex.Message), AppTheme.Danger); }
                    });
                    break;
                case OverviewTileKind.WindowTopMost:
                    ToggleRegistrySwitchTile(kind, () =>
                    {
                        Owner.SetTopMost(!Owner.TopMostEnabled);
                        ShowTileApplied(kind);
                    });
                    break;
                case OverviewTileKind.SpeakerProfile:
                    if (!SpeakerEffectController.IsAvailable)
                        ShowUnavailableTileStatus(kind);
                    else
                        await ToggleSpeakerProfileAsync(_statusLabel);
                    break;
                case OverviewTileKind.MicScene:
                    if (!MicrophoneSceneController.IsAvailableCached)
                        ShowUnavailableTileStatus(kind);
                    else
                        await ToggleMicSceneTileAsync();
                    break;
                case OverviewTileKind.WindowsTheme:
                    ToggleWindowsThemeTile();
                    break;
                case OverviewTileKind.MicMute:
                    await ToggleMicMuteTileAsync();
                    break;
                case OverviewTileKind.CameraMute:
                    await ToggleCameraMuteTileAsync();
                    break;
                case OverviewTileKind.WindowsPowerMode:
                    await ToggleWindowsPowerModeTileAsync();
                    break;
                case OverviewTileKind.OneTimeFullCharge:
                    await ToggleOneTimeFullChargeTileAsync();
                    break;
            }
        }
        catch (Exception ex)
        {
            AppLog.Error($"Overview tile switch failed for {kind}", ex);
            if (!IsDisposed)
                ShowTileStatus(kind, DescribeOutcome(HardwareApplyOutcome.Failed, ex.Message), AppTheme.Danger);
        }
    }

    private static long MsToTicks(int milliseconds)
        => milliseconds * Stopwatch.Frequency / 1000;

    private void BeginTileBusy(OverviewTileKind kind)
    {
        _statusIsEditHint = false;
        var text = L.T("Применяется…", "Applying…", "正在应用…");
        _tileFeedback[kind] = new TileFeedback(TileFeedbackKind.Busy, text, AppTheme.Muted, long.MaxValue, ++_tileFeedbackGen);
        if (_spinnerOriginTicks == 0)
            _spinnerOriginTicks = Stopwatch.GetTimestamp();
        if (_visibleTileViews.TryGetValue(kind, out var view))
            ApplyTileFeedbackToView(kind, view);
        EnsureTileAnimTimer();
        SetBusy(_statusLabel, text);
    }

    private void FinishTileBusy(OverviewTileKind kind)
    {
        _busyTiles.Remove(kind);
        if (_tileFeedback.TryGetValue(kind, out var feedback) && feedback.Kind == TileFeedbackKind.Busy)
        {
            _tileFeedback.Remove(kind);
            if (_visibleTileViews.TryGetValue(kind, out var view))
                ApplyTileFeedbackToView(kind, view);
            EnsureTileAnimTimer();
        }
    }

    private void SetTileTransientFeedback(OverviewTileKind kind, TileFeedbackKind feedbackKind, string text, Color? color, int holdMs)
    {
        var expiresAt = Stopwatch.GetTimestamp() + MsToTicks(holdMs);
        _tileFeedback[kind] = new TileFeedback(feedbackKind, text, color, expiresAt, ++_tileFeedbackGen);
        if (_visibleTileViews.TryGetValue(kind, out var view))
            ApplyTileFeedbackToView(kind, view);
        EnsureTileAnimTimer();
    }

    private void ApplyTileFeedbackToView(OverviewTileKind kind, TileViewRefs view)
    {
        if (view.Cell.IsDisposed || view.Sub.IsDisposed || view.Spinner.IsDisposed)
            return;

        if (_tileFeedback.TryGetValue(kind, out var feedback))
        {
            var isBusy = feedback.Kind == TileFeedbackKind.Busy;
            var changedSpinner = view.SpinnerShown != isBusy;
            view.SpinnerShown = isBusy;
            view.Spinner.Visible = isBusy;
            if (isBusy)
                view.Spinner.SetAngle(_spinnerAngle);
            view.Sub.Animate = false;
            view.Sub.ForeColor = feedback.Color ?? AppTheme.Muted;
            view.Sub.Text = feedback.Text;
            if (changedSpinner)
                LayoutCaptionAndTopButtons(view);
        }
        else
        {
            var changedSpinner = view.SpinnerShown;
            view.SpinnerShown = false;
            view.Spinner.Visible = false;
            view.Sub.Animate = false;
            view.Sub.ForeColor = AppTheme.Muted;
            view.Sub.Text = view.BaseSubText;
            view.Sub.Animate = true;
            if (changedSpinner)
                LayoutCaptionAndTopButtons(view);
        }
    }

    private void EnsureTileAnimTimer()
    {
        if (IsDisposed)
        {
            _tileAnimTimer.Stop();
            return;
        }

        var now = Stopwatch.GetTimestamp();
        ExpireTileFeedback(now);
        if (!Visible || !Owner.Visible || Owner.WindowState == FormWindowState.Minimized)
        {
            if (_tileAnimTimer.Enabled)
                _tileAnimTimer.Stop();
            return;
        }

        var hasBusy = false;
        var expiries = new List<long>();
        foreach (var feedback in _tileFeedback.Values)
        {
            if (feedback.Kind == TileFeedbackKind.Busy)
                hasBusy = true;
            else
                expiries.Add(feedback.ExpiresAtTicks);
        }
        if (_justDroppedKind is not null)
            expiries.Add(_justDroppedUntilTicks);

        var delay = ComputeTileAnimDelayMilliseconds(
            hasBusy,
            CanAnimateTileFrames(),
            now,
            expiries,
            Stopwatch.Frequency);
        if (delay <= 0)
        {
            if (_tileAnimTimer.Enabled)
                _tileAnimTimer.Stop();
            return;
        }

        if (_tileAnimTimer.Interval != delay)
            _tileAnimTimer.Interval = delay;
        if (!_tileAnimTimer.Enabled)
            _tileAnimTimer.Start();
    }

    // Spinner frames run only while the page is actually on screen and system animations are
    // enabled; transient feedback needs a single wake-up at its expiry instead of a 16 ms loop.
    internal static int ComputeTileAnimDelayMilliseconds(
        bool hasBusyFeedback,
        bool canAnimateFrames,
        long nowTicks,
        IReadOnlyList<long> expiryTicks,
        long frequency)
    {
        if (hasBusyFeedback && canAnimateFrames)
            return TileAnimIntervalMilliseconds;

        var nearest = long.MaxValue;
        foreach (var expiry in expiryTicks)
        {
            if (expiry != long.MaxValue && expiry > nowTicks && expiry < nearest)
                nearest = expiry;
        }
        if (nearest == long.MaxValue)
            return 0;

        var remainingTicks = nearest - nowTicks;
        var milliseconds = remainingTicks * 1000d / frequency;
        return Math.Max(1, (int)Math.Min(int.MaxValue, Math.Ceiling(milliseconds)));
    }

    private bool CanAnimateTileFrames()
        => Visible
           && Owner.Visible
           && !Owner.IsSliding
           && Owner.WindowState != FormWindowState.Minimized
           && Motion.AnimationsEnabled;

    private void ExpireTileFeedback(long now)
    {
        if (_tileFeedback.Count > 0)
        {
            foreach (var (kind, feedback) in _tileFeedback.ToList())
            {
                if (feedback.Kind == TileFeedbackKind.Busy || now < feedback.ExpiresAtTicks)
                    continue;
                _tileFeedback.Remove(kind);
                if (_visibleTileViews.TryGetValue(kind, out var view))
                    ApplyTileFeedbackToView(kind, view);
            }
        }

        if (_justDroppedKind is { } dropped && now >= _justDroppedUntilTicks)
        {
            _justDroppedKind = null;
            if (_visibleTileViews.TryGetValue(dropped, out var view) && !view.Cell.IsDisposed)
                view.SetJustDropped(false);
        }
    }

    private void OnTileAnimTick(object? sender, EventArgs eventArgs)
    {
        if (IsDisposed)
        {
            _tileAnimTimer.Stop();
            return;
        }

        var now = Stopwatch.GetTimestamp();
        ExpireTileFeedback(now);

        var hasBusy = false;
        foreach (var feedback in _tileFeedback.Values)
        {
            if (feedback.Kind == TileFeedbackKind.Busy)
            {
                hasBusy = true;
                break;
            }
        }

        if (hasBusy && CanAnimateTileFrames())
        {
            if (_spinnerOriginTicks == 0)
                _spinnerOriginTicks = now;
            var elapsedMs = (now - _spinnerOriginTicks) * 1000d / Stopwatch.Frequency;
            _spinnerAngle = (float)((elapsedMs % TileSpinnerPeriodMilliseconds) / TileSpinnerPeriodMilliseconds * 360d);
            foreach (var (kind, feedback) in _tileFeedback)
            {
                if (feedback.Kind == TileFeedbackKind.Busy && _visibleTileViews.TryGetValue(kind, out var view) && !view.Spinner.IsDisposed)
                    view.Spinner.SetAngle(_spinnerAngle);
            }
            if (_tileAnimTimer.Interval != TileAnimIntervalMilliseconds)
                _tileAnimTimer.Interval = TileAnimIntervalMilliseconds;
            return;
        }

        if (!hasBusy)
            _spinnerOriginTicks = 0;
        EnsureTileAnimTimer();
    }

    private void ShowUnavailableTileStatus(OverviewTileKind kind)
        => ShowTileStatus(kind, L.T("Сейчас недоступно", "Currently unavailable", "当前不可用"), null);

    private void ShowTileStatus(OverviewTileKind kind, string text, Color? color = null)
    {
        _statusIsEditHint = false;
        var feedbackKind = color == AppTheme.Danger ? TileFeedbackKind.Error : TileFeedbackKind.Warning;
        SetTileTransientFeedback(kind, feedbackKind, text, color, TileOutcomeHoldMilliseconds);
        SetStatus(_statusLabel, $"{GetTileTitle(kind)} · {text}", color);
    }

    private void ShowTileApplied(OverviewTileKind kind)
    {
        _statusIsEditHint = false;
        SetTileTransientFeedback(
            kind,
            TileFeedbackKind.Applied,
            L.T("✓ Применено", "✓ Applied", "✓ 已应用"),
            AppTheme.Accent,
            TileAppliedHoldMilliseconds);
        if (_busyTiles.Count <= 1)
            SetStatus(_statusLabel, null);
    }

    private void ShowHardwareOutcome(Label statusLabel, OverviewTileKind kind, HardwareApplyOutcome outcome, string? error)
    {
        if (outcome == HardwareApplyOutcome.Applied && error is not null)
            ShowTileStatus(kind, error, AppTheme.Danger);
        else if (outcome == HardwareApplyOutcome.Applied)
            ShowTileApplied(kind);
        else
            ShowTileStatus(kind, DescribeOutcome(outcome, error), outcome == HardwareApplyOutcome.Declined ? null : AppTheme.Danger);
    }

    private async Task ToggleBatteryTileAsync()
    {
        var kind = OverviewTileKind.Battery;
        if (_busyTiles.Contains(kind))
            return;
        if (_batterySwitchBusy)
        {
            SetStatus(_statusLabel, L.T("Настройки питания применяются", "Power settings are being applied", "正在应用电源设置"), null);
            return;
        }
        if (!OverviewTileLayout.CanCycleBatteryMode(_state.BatteryMode))
        {
            ShowTileStatus(kind, L.T(
                "Не удалось прочитать текущее состояние",
                "Could not read the current state",
                "无法读取当前状态"), AppTheme.Danger);
            return;
        }

        _busyTiles.Add(kind);
        _batterySwitchBusy = true;
        BeginTileBusy(kind);
        try
        {
            var next = OverviewTileLayout.NextBatteryMode(_state.BatteryMode);
            var (outcome, error) = await BatteryApplyService.ApplyBatteryModeAsync(next);
            if (IsDisposed)
                return;
            ShowHardwareOutcome(_statusLabel, kind, outcome, error);
        }
        finally
        {
            _batterySwitchBusy = false;
            FinishTileBusy(kind);
            if (!IsDisposed)
                RefreshState();
        }
    }

    private async Task TogglePerformanceTileAsync()
    {
        var statusLabel = _statusLabel;
        if (_state.HunterModeActive)
        {
            SetStatus(statusLabel, L.T("управляется HONOR PC Manager", "controlled by HONOR PC Manager", "由电脑管家控制"), null);
            return;
        }
        if (!PowerUnlockController.ShouldShowEntry(_state.Capabilities))
        {
            SetStatus(statusLabel, PowerUnlockController.WriteUnavailableError(_state.Capabilities), AppTheme.Danger);
            return;
        }

        var kind = OverviewTileKind.Performance;
        if (_busyTiles.Contains(kind))
            return;
        if (_batterySwitchBusy)
        {
            SetStatus(statusLabel, L.T("Настройки питания применяются", "Power settings are being applied", "正在应用电源设置"), null);
            return;
        }

        // Match BatteryPage's manual switch pre-check: only gate enabling, never turning performance off.
        // Give the exact AC / 20% battery policy reason inline instead of writing EC first and rolling back.
        var enablePerformance = !_state.PerformanceModeActive;
        if (enablePerformance && !PerformanceModePolicy.CanEnable(out var reason))
        {
            SetStatus(statusLabel, reason, AppTheme.Danger);
            return;
        }

        _busyTiles.Add(kind);
        _batterySwitchBusy = true;
        BeginTileBusy(kind);
        try
        {
            var result = await PerformanceApplyService.ApplyPerformanceAsync(
                enablePerformance, null, "panel", true, Owner.NotifyPerformanceModeChanged, Owner.RequestSensorRefresh,
                Owner.PreparePerformanceAsync, () => !IsDisposed);
            if (IsDisposed)
                return;
            ShowPerformanceResult(statusLabel, null, result, kind);
        }
        finally
        {
            _batterySwitchBusy = false;
            FinishTileBusy(kind);
            if (!IsDisposed)
                RefreshState();
        }
    }

    private void ShowPerformanceResult(Label label, Label? secondaryLabel, PerformanceApplyResult result, OverviewTileKind kind)
    {
        switch (result.Kind)
        {
            case PerformanceApplyKind.Applied:
                ShowTileApplied(kind);
                if (secondaryLabel is not null) SetStatus(secondaryLabel, string.Empty);
                break;
            case PerformanceApplyKind.WindowsOnly:
                ShowTileStatus(kind, PerformanceApplyService.WindowsOnlyMessage());
                if (secondaryLabel is not null) SetStatus(secondaryLabel, string.Empty);
                break;
            case PerformanceApplyKind.PowerModeSyncFailed:
                ShowTileStatus(kind, L.T("Не удалось применить режим питания.", "Could not apply the power mode.", "无法应用电源模式。"), AppTheme.Danger);
                if (secondaryLabel is not null) SetStatus(secondaryLabel, string.Empty);
                break;
            case PerformanceApplyKind.ConditionsChanged:
                ShowTileStatus(kind, L.T("Условия изменились, режим не применён.", "Conditions changed; mode was not applied.", "条件已变化，未应用高性能模式。"), AppTheme.Danger);
                break;
            default: // PerformanceApplyKind.Rejected
                ShowTileStatus(kind, DescribeOutcome(result.Outcome, result.Error),
                    result.Outcome == HardwareApplyOutcome.Declined ? null : AppTheme.Danger);
                break;
        }
    }

    private async Task ToggleBacklightTileAsync()
    {
        var kind = OverviewTileKind.Backlight;
        if (_busyTiles.Contains(kind))
            return;
        if (_backlightSwitchBusy)
        {
            SetStatus(_statusLabel, L.T("Настройки подсветки применяются", "Backlight settings are being applied", "正在应用背光设置"), null);
            return;
        }
        if (!OverviewTileLayout.CanCycleBacklight(_state.Backlight))
        {
            ShowTileStatus(kind, L.T(
                "Не удалось прочитать текущее состояние",
                "Could not read the current state",
                "无法读取当前状态"), AppTheme.Danger);
            return;
        }

        _busyTiles.Add(kind);
        _backlightSwitchBusy = true;
        BeginTileBusy(kind);
        try
        {
            var next = OverviewTileLayout.NextBacklightLevel(_state.Backlight);
            var (outcome, error) = await KeyboardApplyService.ApplyBacklightLevelAsync(next, Owner.BacklightSchedule);
            if (IsDisposed)
                return;
            ShowHardwareOutcome(_statusLabel, kind, outcome, error);
        }
        finally
        {
            _backlightSwitchBusy = false;
            FinishTileBusy(kind);
            if (!IsDisposed)
                RefreshState();
        }
    }

    private async Task CycleRefreshRateTileAsync()
    {
        var statusLabel = _statusLabel;
        if (!_refreshRateSingleDisplay)
        {
            SetStatus(statusLabel, L.T("Частота не меняется при нескольких экранах", "Refresh rate is not changed with multiple displays", "多屏显示时不切换刷新率"), null);
            return;
        }
        if (_busyTiles.Contains(OverviewTileKind.RefreshRate))
            return;

        _busyTiles.Add(OverviewTileKind.RefreshRate);
        BeginTileBusy(OverviewTileKind.RefreshRate);
        try
        {
            var (outcome, _, _) = await Owner.CycleRefreshRateAsync();
            if (IsDisposed)
                return;
            switch (outcome)
            {
                case RefreshRateApplyOutcome.Applied:
                    ShowTileApplied(OverviewTileKind.RefreshRate);
                    Owner.RefreshOverview();
                    RefreshState();
                    break;
                case RefreshRateApplyOutcome.NoChange:
                    _statusIsEditHint = false;
                    SetStatus(statusLabel, null);
                    RefreshState();
                    break;
                case RefreshRateApplyOutcome.Skipped:
                    ShowTileStatus(OverviewTileKind.RefreshRate, L.T("Нет другой частоты", "No other refresh rate", "没有其他可切换的刷新率"), null);
                    RefreshState();
                    break;
                case RefreshRateApplyOutcome.SkippedMultiDisplay:
                    ShowTileStatus(OverviewTileKind.RefreshRate, L.T("Частота не меняется при нескольких экранах", "Refresh rate is not changed with multiple displays", "多屏显示时不切换刷新率"), null);
                    RefreshState();
                    break;
                case RefreshRateApplyOutcome.Busy:
                    ShowTileStatus(OverviewTileKind.RefreshRate, L.T("Другое изменение экрана ещё выполняется", "Another display change is still running", "另一项显示设置正在应用"), null);
                    RefreshState();
                    break;
                default:
                    ShowTileStatus(OverviewTileKind.RefreshRate, L.T("Не удалось изменить частоту обновления", "Could not change refresh rate", "无法更改刷新率"), AppTheme.Danger);
                    RefreshState();
                    break;
            }
        }
        finally
        {
            FinishTileBusy(OverviewTileKind.RefreshRate);
            if (!IsDisposed)
                RefreshState();
        }
    }

    private void ToggleKeepAwakeTile()
    {
        var kind = OverviewTileKind.KeepAwake;
        if (_busyTiles.Contains(kind))
            return;
        _busyTiles.Add(kind);
        try
        {
            var expected = !Owner.KeepAwake.IsActive;
            Owner.KeepAwake.Toggle();
            var actual = Owner.KeepAwake.IsActive;
            if (actual == expected)
            {
                _statusIsEditHint = false;
                SetStatus(_statusLabel, null);
            }
            else
                ShowTileStatus(kind, L.T("Не удалось переключить режим бодрствования", "Could not toggle keep-awake", "无法切换保持亮屏状态"), AppTheme.Danger);
        }
        finally
        {
            FinishTileBusy(kind);
            if (!IsDisposed)
                RefreshState();
        }
    }

    private async Task ApplyEyeCareTileAsync(OverviewTileKind kind, Func<Task<EyeCareOutcome?>> apply, bool colorSpace)
    {
        if (_busyTiles.Contains(kind))
            return;
        if (_eyeCareBusy)
        {
            SetStatus(_statusLabel, L.T("Настройки экрана применяются", "Display settings are being applied", "正在应用护眼设置"), null);
            return;
        }

        _busyTiles.Add(kind);
        _eyeCareBusy = true;
        BeginTileBusy(kind);
        try
        {
            var r = await apply();
            if (IsDisposed)
                return;
            if (r is { } o)
            {
                if (colorSpace)
                    ShowColorOutcome(kind, o);
                else
                    ShowEyeCareOutcome(kind, o);
            }
            else
            {
                _statusIsEditHint = false;
                SetStatus(_statusLabel, null);
            }
        }
        finally
        {
            _eyeCareBusy = false;
            FinishTileBusy(kind);
            if (!IsDisposed)
                RefreshState();
        }
    }

    private void ShowColorOutcome(OverviewTileKind kind, EyeCareOutcome outcome)
    {
        if (outcome.Error is { } error) { ShowTileStatus(kind, error, AppTheme.Danger); return; }
        if (outcome.Applied) ShowTileApplied(kind); else ShowTileStatus(kind, L.T("Родной режим восстановлен.", "Native mode restored.", "已恢复原生模式。"));
    }

    private void ShowEyeCareOutcome(OverviewTileKind kind, EyeCareOutcome outcome)
    {
        if (outcome.Error is { } error) ShowTileStatus(kind, error, AppTheme.Danger);
        else if (outcome.Applied) ShowTileApplied(kind);
        else { _statusIsEditHint = false; SetStatus(_statusLabel, null); }
    }

    private void ToggleWinKeyLockTile()
    {
        var kind = OverviewTileKind.WinKeyLock;
        if (_busyTiles.Contains(kind))
            return;
        _busyTiles.Add(kind);
        try
        {
            var target = OverviewTileLayout.NextWinKeyLockMode(Owner.WinKeyLock.Mode);
            if (Owner.WinKeyLock.TrySetMode(target, showNotification: true, out var error))
                ShowTileApplied(kind);
            else
                ShowTileStatus(kind, string.IsNullOrEmpty(error) ? L.T("Не удалось изменить режим клавиши Windows", "Could not change Windows key mode", "无法更改 Windows 键状态") : error, AppTheme.Danger);
        }
        finally
        {
            FinishTileBusy(kind);
            if (!IsDisposed)
                RefreshState();
        }
    }

    private async Task ToggleBacklightScheduleTileAsync()
    {
        var kind = OverviewTileKind.BacklightSchedule;
        if (_busyTiles.Contains(kind))
            return;
        if (_backlightSwitchBusy)
        {
            SetStatus(_statusLabel, L.T("Настройки подсветки применяются", "Backlight settings are being applied", "正在应用背光设置"), null);
            return;
        }

        _busyTiles.Add(kind);
        _backlightSwitchBusy = true;
        BeginTileBusy(kind);
        try
        {
            var (outcome, error) = await Owner.BacklightSchedule.SetEnabledInlineAsync(!HardwareSettings.BacklightScheduleEnabled);
            if (IsDisposed)
                return;
            ShowHardwareOutcome(_statusLabel, kind, outcome, error);
        }
        finally
        {
            _backlightSwitchBusy = false;
            FinishTileBusy(kind);
            if (!IsDisposed)
                RefreshState();
        }
    }

    private async Task ToggleFnLockTileAsync()
    {
        var kind = OverviewTileKind.FnLock;
        if (_busyTiles.Contains(kind))
            return;
        if (!OverviewTileLayout.CanCycleFnLock(_state.FnLock))
        {
            ShowTileStatus(kind, L.T(
                "Не удалось прочитать текущее состояние",
                "Could not read the current state",
                "无法读取当前状态"), AppTheme.Danger);
            return;
        }

        _busyTiles.Add(kind);
        BeginTileBusy(kind);
        try
        {
            var next = OverviewTileLayout.NextFnLockMode(_state.FnLock);
            var (outcome, error) = await KeyboardApplyService.ApplyFnLockAsync(
                next, m => Owner.Notify(FnLockController.NotificationText(m), PanelIcon.FnLock));
            if (IsDisposed)
                return;
            ShowHardwareOutcome(_statusLabel, kind, outcome, error);
        }
        finally
        {
            FinishTileBusy(kind);
            if (!IsDisposed)
                RefreshState();
        }
    }

    private async Task ToggleLidOpenPowerOnTileAsync()
    {
        var kind = OverviewTileKind.LidOpenPowerOn;
        if (_busyTiles.Contains(kind))
            return;
        if ((_state.LidOpenPowerOn ?? HardwareSettings.LidOpenPowerOn) is not { } current)
        {
            ShowTileStatus(kind, L.T(
                "Не удалось прочитать текущее состояние",
                "Could not read the current state",
                "无法读取当前状态"), AppTheme.Danger);
            return;
        }
        if (_batterySwitchBusy)
        {
            SetStatus(_statusLabel, L.T("Настройки питания применяются", "Power settings are being applied", "正在应用电源设置"), null);
            return;
        }

        _busyTiles.Add(kind);
        _batterySwitchBusy = true;
        BeginTileBusy(kind);
        try
        {
            var target = !current;
            var (outcome, error) = await BatteryApplyService.ApplyLidOpenPowerOnAsync(target);
            if (IsDisposed)
                return;
            ShowHardwareOutcome(_statusLabel, kind, outcome, error);
        }
        finally
        {
            _batterySwitchBusy = false;
            FinishTileBusy(kind);
            if (!IsDisposed)
                RefreshState();
        }
    }

    private async Task ToggleCallNoiseTileAsync()
    {
        var kind = OverviewTileKind.CallNoiseReduction;
        if (_busyTiles.Contains(kind))
            return;

        var writeGen = ++_callNoiseQueryGen;
        _busyTiles.Add(kind);
        BeginTileBusy(kind);
        try
        {
            var (target, outcome, error) = await AudioController.ToggleCallNoiseReductionAsync(CanApply);
            if (!CanApply())
                return;
            if (outcome == HardwareApplyOutcome.Applied)
            {
                _callNoiseEnabledCache = target;
                RefreshVisibleTileValuesOnly(kind);
                ShowTileApplied(kind);
            }
            else
            {
                if (target is null && outcome == HardwareApplyOutcome.Failed)
                {
                    _callNoiseEnabledCache = null;
                    RefreshVisibleTileValuesOnly(kind);
                }
                ShowHardwareOutcome(_statusLabel, kind, outcome, error);
            }
        }
        finally
        {
            FinishTileBusy(kind);
            if (!IsDisposed)
                _ = RunCacheRefreshSafeAsync(RefreshCallNoiseCacheAsync, true);
        }

        bool CanApply() => !IsDisposed
            && OverviewTileLayout.CanCommitTileResult(writeGen, _callNoiseQueryGen, _visibleTileViews.ContainsKey(kind));
    }

    private void ToggleExternalBrightnessTile()
    {
        if (!Owner.ExternalBrightness.HasExternalMonitors
            || !Owner.ExternalBrightness.Monitors.Any(m => m.SupportsBrightness))
        {
            ShowUnavailableTileStatus(OverviewTileKind.ExternalBrightness);
            return;
        }

        var kind = OverviewTileKind.ExternalBrightness;
        if (_busyTiles.Contains(kind))
            return;
        _busyTiles.Add(kind);
        try
        {
            Owner.ExternalBrightness.UpdateSyncSetting(!HardwareSettings.ExternalBrightnessSync);
            ShowTileApplied(kind);
            RefreshState();
        }
        finally
        {
            FinishTileBusy(kind);
            if (!IsDisposed)
                RefreshState();
        }
    }

    private async Task ToggleTouchscreenTileAsync()
    {
        var kind = OverviewTileKind.Touchscreen;
        if (_busyTiles.Contains(kind))
            return;

        var started = false;
        try
        {
            var result = await _touchscreen.ToggleAsync(() =>
            {
                started = true;
                _busyTiles.Add(kind);
                BeginTileBusy(kind);
            });
            if (IsDisposed)
                return;

            if (result is not { } completed)
            {
                if (!started)
                {
                    ShowUnavailableTileStatus(kind);
                    _ = RunCacheRefreshSafeAsync(RefreshTouchscreenCacheAsync, false);
                }
                return;
            }

            var (outcome, error) = completed;
            if (outcome == HardwareApplyOutcome.Applied)
            {
                RefreshVisibleTileValuesOnly(kind);
                ShowTileApplied(kind);
            }
            else
            {
                ShowHardwareOutcome(_statusLabel, kind, outcome, error);
            }
        }
        finally
        {
            if (started)
            {
                FinishTileBusy(kind);
                if (!IsDisposed)
                {
                    await RunCacheRefreshSafeAsync(RefreshTouchscreenCacheAsync, true);
                    if (!IsDisposed)
                        RefreshState();
                }
            }
        }
    }

    private async Task ToggleRefreshRateAutoSwitchTileAsync()
    {
        var kind = OverviewTileKind.RefreshRateAutoSwitch;
        var statusLabel = _statusLabel;
        if (_busyTiles.Contains(kind))
            return;

        _busyTiles.Add(kind);
        BeginTileBusy(kind);
        try
        {
            // Keep RefreshRateSwitch as the user's persistent preference (DisplayPage DI-D3):
            // never revert it on Busy/Failed, and never promise next power-event switch when off.
            HardwareSettings.RefreshRateSwitch = !HardwareSettings.RefreshRateSwitch;
            var outcome = await Owner.ApplyRefreshRateSetting(false);
            if (IsDisposed)
                return;

            switch (outcome)
            {
                case RefreshRateApplyOutcome.Applied:
                case RefreshRateApplyOutcome.NoChange:
                    ShowTileApplied(kind);
                    break;
                case RefreshRateApplyOutcome.SkippedMultiDisplay:
                    ShowTileStatus(kind, L.T(
                        "Сохранено. Автопереключение сработает при работе только со встроенным экраном.",
                        "Saved. Automatic switching will resume when using the built-in screen alone.",
                        "已保存。将在仅使用内置屏幕时自动切换。"));
                    break;
                case RefreshRateApplyOutcome.Busy:
                    ShowTileStatus(kind, L.T(
                        "Переключение уже выполняется…",
                        "A switch is already in progress…",
                        "正在切换刷新率…"));
                    break;
                case RefreshRateApplyOutcome.Failed:
                    ShowTileStatus(kind, L.T(
                        "Не удалось переключить частоту, подробности в журнале.",
                        "Could not switch the refresh rate. See the log for details.",
                        "无法切换刷新率，详情见日志。"), AppTheme.Danger);
                    break;
                default:
                    // RefreshRateApplyOutcome.Skipped (feature off short-circuit or fullscreen app).
                    if (!HardwareSettings.RefreshRateSwitch)
                    {
                        ShowTileStatus(kind, L.T(
                            "Сохранено. Автопереключение выключено.",
                            "Saved. Automatic switching is off.",
                            "已保存，自动切换已关闭。"));
                    }
                    else
                    {
                        ShowTileStatus(kind, L.T(
                            "Сохранено. Частота изменится при следующем событии питания.",
                            "Saved. The rate will follow on the next power event.",
                            "已保存。将在下次电源变化时切换刷新率。"));
                    }
                    break;
            }
        }
        finally
        {
            FinishTileBusy(kind);
            if (!IsDisposed)
                RefreshState();
        }
    }

    private void ToggleRegistrySwitchTile(OverviewTileKind kind, Action write)
    {
        if (_busyTiles.Contains(kind))
            return;
        _busyTiles.Add(kind);
        try
        {
            write();
        }
        finally
        {
            FinishTileBusy(kind);
            if (!IsDisposed)
                RefreshState();
        }
    }

    private async Task ToggleGestureTileAsync(TouchpadEdgeGesture gesture, Label statusLabel)
    {
        var kind = gesture switch
        {
            TouchpadEdgeGesture.Brightness => OverviewTileKind.TouchpadGestureBrightness,
            TouchpadEdgeGesture.Volume => OverviewTileKind.TouchpadGestureVolume,
            TouchpadEdgeGesture.ControlCenter => OverviewTileKind.TouchpadGestureControlCenter,
            _ => OverviewTileKind.TouchpadGestureWindowCorners
        };
        if (_busyTiles.Contains(kind))
            return;

        _busyTiles.Add(kind);
        BeginTileBusy(kind);
        try
        {
            var on = HardwareSettings.GetTouchpadEdgeGesture(gesture) ?? true;
            var (outcome, error) = await TouchpadApplyService.ApplyGestureAsync(gesture, !on);
            if (IsDisposed)
                return;
            ShowHardwareOutcome(statusLabel, kind, outcome, error);
        }
        finally
        {
            FinishTileBusy(kind);
            if (!IsDisposed)
                RefreshState();
        }
    }

    private async Task ApplyTouchpadTileAsync(OverviewTileKind kind, Func<Task<(HardwareApplyOutcome Outcome, string? Error)>> apply)
    {
        if (_busyTiles.Contains(kind))
            return;

        _busyTiles.Add(kind);
        BeginTileBusy(kind);
        try
        {
            var (outcome, error) = await apply();
            if (IsDisposed)
                return;
            ShowHardwareOutcome(_statusLabel, kind, outcome, error);
        }
        finally
        {
            FinishTileBusy(kind);
            if (!IsDisposed)
                RefreshState();
        }
    }

    private async Task ToggleSpeakerProfileAsync(Label statusLabel)
    {
        var kind = OverviewTileKind.SpeakerProfile;
        if (_isEditing || _busyTiles.Contains(kind))
            return;
        var profiles = SpeakerEffectController.Profiles;
        if (profiles.Length == 0)
        {
            ShowUnavailableTileStatus(kind);
            return;
        }

        _busyTiles.Add(kind);
        ++_speakerQueryGen; // Invalidate all in-flight status queries issued before this click.
        var generation = ++_speakerWriteGen;
        var previousPendingProfile = _pendingDtsProfile;
        var isDts = SpeakerEffectController.ActiveBackend == SpeakerBackendKind.DtsXUltra;
        BeginTileBusy(kind);
        try
        {
            var currentProfile = _speakerProfileCache;
            if (currentProfile is null)
            {
                currentProfile = await Task.Run(() => AudioController.Current);
                if (IsDisposed || generation != _speakerWriteGen)
                    return;
                if (currentProfile is not { } readProfile)
                {
                    _speakerEverRead = false;
                    ShowTileStatus(kind, L.T(
                        "Не удалось прочитать текущий профиль звука",
                        "Could not read current sound profile",
                        "无法读取当前音效模式"), AppTheme.Danger);
                    return;
                }
                _speakerProfileCache = readProfile;
                _speakerEverRead = true;
                RefreshVisibleTileValuesOnly(kind);
            }

            if (OverviewTileLayout.NextSpeakerProfile(currentProfile, profiles) is not { } target)
                return;

            if (isDts)
            {
                // Preset before await so a fast native notification cannot arrive before tracking is armed.
                _pendingDtsProfile = target;
                _pendingDtsGeneration = generation;
            }

            HardwareApplyOutcome outcome;
            string? error;
            try
            {
                (outcome, error) = await AudioController.ApplyAsync(target);
            }
            catch (Exception exception)
            {
                AppLog.Error($"Unexpected overview audio profile error for {target}", exception);
                outcome = HardwareApplyOutcome.Failed;
                error = L.T("Не удалось применить звуковой профиль.", "Could not apply the audio profile.", "无法应用音效模式。");
            }

            if (IsDisposed || generation != _speakerWriteGen)
                return;

            if (outcome == HardwareApplyOutcome.Applied)
            {
                if (_pendingDtsGeneration == generation)
                    _pendingDtsProfile = null;
                _speakerProfileCache = target;
                _speakerEverRead = true;
                RefreshVisibleTileValuesOnly(kind);
                ShowTileApplied(kind);
            }
            else
            {
                if (outcome == HardwareApplyOutcome.Busy && isDts)
                {
                    // An immediate Busy refusal must not displace an earlier timed-out write's record.
                    var inFlight = AudioController.InFlightDtsProfile;
                    if (inFlight == target)
                    {
                        _pendingDtsProfile = target;
                        _pendingDtsGeneration = generation;
                    }
                    else if (previousPendingProfile is { } prior && (inFlight is null || inFlight == prior))
                    {
                        _pendingDtsProfile = prior;
                        _pendingDtsGeneration = generation;
                    }
                    else if (inFlight is { } activeProfile)
                    {
                        _pendingDtsProfile = activeProfile;
                        _pendingDtsGeneration = generation;
                    }
                    else
                    {
                        _pendingDtsProfile = null;
                    }
                }
                else if (_pendingDtsGeneration == generation)
                {
                    _pendingDtsProfile = null;
                }

                ShowTileStatus(kind, DescribeOutcome(outcome, error),
                    outcome == HardwareApplyOutcome.Declined ? null : AppTheme.Danger);
            }
        }
        finally
        {
            FinishTileBusy(kind);
            if (!IsDisposed)
                await RunCacheRefreshSafeAsync(RefreshSpeakerCacheAsync, true);
        }
    }

    private async Task ToggleMicSceneTileAsync()
    {
        var kind = OverviewTileKind.MicScene;
        if (_busyTiles.Contains(kind))
            return;

        ++_micQueryGen;
        _busyTiles.Add(kind);
        BeginTileBusy(kind);
        try
        {
            var currentScene = _micSceneCache;
            if (currentScene is null)
            {
                currentScene = await AudioController.ReadMicrophoneAsync();
                if (IsDisposed)
                    return;
                if (currentScene is not { } readScene)
                {
                    ShowTileStatus(kind, L.T(
                        "Не удалось прочитать текущий режим микрофона",
                        "Could not read current microphone mode",
                        "无法读取当前拾音模式"), AppTheme.Danger);
                    return;
                }
                _micSceneCache = readScene;
                RefreshVisibleTileValuesOnly(kind);
            }

            var next = OverviewTileLayout.NextMicrophoneScene(currentScene);
            var (outcome, error) = await AudioController.ApplyMicrophoneAsync(next);
            if (IsDisposed)
                return;
            if (outcome == HardwareApplyOutcome.Applied)
            {
                _micSceneCache = next;
                RefreshVisibleTileValuesOnly(kind);
                ShowTileApplied(kind);
            }
            else
            {
                ShowHardwareOutcome(_statusLabel, kind, outcome, error);
            }
        }
        finally
        {
            FinishTileBusy(kind);
            if (!IsDisposed)
            {
                await RunCacheRefreshSafeAsync(RefreshMicSceneCacheAsync, true);
                if (!IsDisposed)
                    RefreshState();
            }
        }
    }

    private async Task RunCacheRefreshSafeAsync(Func<bool, Task> refreshAsync, bool force)
    {
        try
        {
            await refreshAsync(force);
        }
        catch (Exception exception)
        {
            // A refresh after apply must never overwrite the already-reported apply outcome,
            // and fire-and-forget callers must never leak an unobserved task exception.
            AppLog.Error("Overview cached tile refresh failed", exception);
        }
    }

    private async Task RefreshTouchscreenCacheAsync(bool force)
    {
        var kind = OverviewTileKind.Touchscreen;
        if (IsDisposed || !_visibleTileViews.ContainsKey(kind) || _busyTiles.Contains(kind))
            return;
        var now = DateTime.UtcNow;
        if (!force && now - _lastTouchscreenQueryUtc < AsyncTileQueryMinInterval)
            return;
        _lastTouchscreenQueryUtc = now;
        if (await _touchscreen.RefreshAsync() && !IsDisposed && !_busyTiles.Contains(kind))
            RefreshVisibleTileValuesOnly(kind);
    }

    private void ToggleWindowsThemeTile()
    {
        var kind = OverviewTileKind.WindowsTheme;
        var targetDark = !SystemTheme.IsDark;
        SystemTheme.SetDark(targetDark);
        if (AppTheme.Mode == AppThemeMode.System && AppTheme.RefreshFromSystem())
        {
            // Rebuilding disposes this page; never touch controls or fields afterwards.
            Owner.RebuildForAppearanceChange();
            return;
        }
        ShowTileApplied(kind);
        RefreshVisibleTileValuesOnly(kind);
    }

    internal void OnSystemThemeChanged()
    {
        if (!IsDisposed)
            RefreshVisibleTileValuesOnly(OverviewTileKind.WindowsTheme);
    }

    private async Task ToggleMicMuteTileAsync()
    {
        var kind = OverviewTileKind.MicMute;
        if (_busyTiles.Contains(kind))
            return;

        var writeGen = ++_micMuteQueryGen;
        _micMuteReadTask = null;
        _busyTiles.Add(kind);
        BeginTileBusy(kind);
        try
        {
            var muted = await Task.Run(() => Owner.MicMute.Toggle());
            if (IsDisposed)
                return;

            if (muted is { } result)
            {
                if (writeGen == _micMuteQueryGen && _visibleTileViews.ContainsKey(kind))
                    _micMutedCache = result;
                ShowTileApplied(kind);
            }
            else
            {
                ShowTileStatus(kind, L.T(
                    "Не удалось переключить микрофон",
                    "Could not toggle microphone",
                    "无法切换麦克风静音"), AppTheme.Danger);
            }
        }
        finally
        {
            FinishTileBusy(kind);
            if (!IsDisposed)
            {
                await RunCacheRefreshSafeAsync(RefreshMicMuteCacheAsync, true);
                RefreshVisibleTileValuesOnly(kind);
            }
        }
    }

    private async Task ToggleCameraMuteTileAsync()
    {
        var kind = OverviewTileKind.CameraMute;
        if (!_cameraSupported || !CameraMuteController.IsSupported())
        {
            ShowUnavailableTileStatus(kind);
            return;
        }
        if (_busyTiles.Contains(kind))
            return;

        var writeGen = ++_cameraQueryGen;
        _busyTiles.Add(kind);
        BeginTileBusy(kind);
        try
        {
            var off = await Task.Run(() => Owner.CameraMute.Toggle());
            if (IsDisposed)
                return;

            if (off is { } result)
            {
                if (writeGen == _cameraQueryGen && _visibleTileViews.ContainsKey(kind))
                    _cameraOffCache = result;
                ShowTileApplied(kind);
            }
            else
            {
                ShowTileStatus(kind, L.T(
                    "Не удалось переключить камеру",
                    "Could not toggle camera",
                    "无法切换摄像头"), AppTheme.Danger);
            }
        }
        finally
        {
            FinishTileBusy(kind);
            if (!IsDisposed)
            {
                await RunCacheRefreshSafeAsync(RefreshCameraCacheAsync, true);
                RefreshVisibleTileValuesOnly(kind);
            }
        }
    }

    private async Task ToggleWindowsPowerModeTileAsync()
    {
        var kind = OverviewTileKind.WindowsPowerMode;
        if (!WindowsPowerModeController.IsOverlaySupported)
        {
            ShowUnavailableTileStatus(kind);
            return;
        }
        if (!WindowsPowerModeController.IsBalancedSchemeActive())
        {
            ShowTileStatus(kind, L.T(
                "Доступно только на сбалансированной схеме.",
                "Available only on the Balanced plan.",
                "仅在平衡电源计划下可切换。"), null);
            RefreshState();
            return;
        }
        if (_busyTiles.Contains(kind))
            return;
        if (_batterySwitchBusy)
        {
            SetStatus(_statusLabel, L.T("Настройки питания применяются", "Power settings are being applied", "正在应用电源设置"), null);
            return;
        }

        var current = WindowsPowerModeController.GetCurrentMode();
        var canWriteBios = PowerUnlockController.ShouldShowEntry(_state.Capabilities);
        var includeBest = !_state.HunterModeActive
            && (!canWriteBios || HardwareSettings.PerformanceModeActive || PerformanceModePolicy.CanEnable(out _));
        var next = OverviewTileLayout.NextWindowsPowerMode(current, includeBest);

        if (canWriteBios && next == WindowsPowerMode.BestPerformance && !HardwareSettings.PerformanceModeActive)
        {
            if (_state.HunterModeActive)
            {
                ShowTileStatus(kind, L.T("управляется HONOR PC Manager", "controlled by HONOR PC Manager", "由电脑管家控制"), null);
                return;
            }
            if (!PerformanceModePolicy.CanEnable(out var reason))
            {
                ShowTileStatus(kind, reason, AppTheme.Danger);
                return;
            }

            _busyTiles.Add(kind);
            _batterySwitchBusy = true;
            BeginTileBusy(kind);
            try
            {
                var result = await PerformanceApplyService.ApplyPerformanceAsync(
                    true, WindowsPowerMode.BestPerformance, "panel", true, Owner.NotifyPerformanceModeChanged, Owner.RequestSensorRefresh,
                    Owner.PreparePerformanceAsync, () => !IsDisposed);
                if (IsDisposed)
                    return;
                ShowPerformanceResult(_statusLabel, null, result, kind);
            }
            finally
            {
                _batterySwitchBusy = false;
                FinishTileBusy(kind);
                if (!IsDisposed)
                    RefreshState();
            }
            return;
        }

        if (canWriteBios && next != WindowsPowerMode.BestPerformance && HardwareSettings.PerformanceModeActive)
        {
            _busyTiles.Add(kind);
            _batterySwitchBusy = true;
            BeginTileBusy(kind);
            try
            {
                var result = await PerformanceApplyService.ApplyPerformanceAsync(
                    false, next, "panel", true, Owner.NotifyPerformanceModeChanged, Owner.RequestSensorRefresh,
                    Owner.PreparePerformanceAsync, () => !IsDisposed);
                if (IsDisposed)
                    return;
                ShowPerformanceResult(_statusLabel, null, result, kind);
            }
            finally
            {
                _batterySwitchBusy = false;
                FinishTileBusy(kind);
                if (!IsDisposed)
                    RefreshState();
            }
            return;
        }

        _busyTiles.Add(kind);
        try
        {
            var applied = WindowsPowerModeService.TrySetOverlayIfBalanced(next, "panel");
            Owner.NotifyPerformanceModeChanged();
            if (applied)
                ShowTileApplied(kind);
            else
                ShowTileStatus(kind, L.T(
                    "Не удалось применить режим питания.",
                    "Could not apply the power mode.",
                    "无法应用电源模式。"), AppTheme.Danger);
        }
        finally
        {
            FinishTileBusy(kind);
            if (!IsDisposed)
                RefreshState();
        }
    }

    private async Task ToggleOneTimeFullChargeTileAsync()
    {
        var kind = OverviewTileKind.OneTimeFullCharge;
        if (_busyTiles.Contains(kind))
            return;
        if (_batterySwitchBusy)
        {
            SetStatus(_statusLabel, L.T("Настройки питания применяются", "Power settings are being applied", "正在应用电源设置"), null);
            return;
        }

        var currentMode = DeviceState.Read().BatteryMode;
        var restore = HardwareSettings.OneTimeFullChargeRestoreMode;
        if (!OverviewTileLayout.CanToggleOneTimeFullCharge(currentMode, restore))
        {
            if (currentMode == BatteryProtectionMode.Disabled)
                ShowTileStatus(kind, L.T("Лимит заряда уже выключен", "Charge limit is already off", "当前未开启充电限制"), null);
            else
                ShowUnavailableTileStatus(kind);
            return;
        }

        _busyTiles.Add(kind);
        _batterySwitchBusy = true;
        BeginTileBusy(kind);
        try
        {
            var (outcome, error) = restore is { } restoreMode
                ? await BatteryApplyService.ApplyBatteryModeAsync(restoreMode)
                : await BatteryApplyService.ApplyOneTimeFullChargeAsync(currentMode!.Value);
            if (IsDisposed)
                return;
            ShowHardwareOutcome(_statusLabel, kind, outcome, error);
        }
        finally
        {
            _batterySwitchBusy = false;
            FinishTileBusy(kind);
            if (!IsDisposed)
                RefreshState();
        }
    }

    private async Task RefreshMicMuteCacheAsync(bool force)
    {
        var kind = OverviewTileKind.MicMute;
        if (IsDisposed || !_visibleTileViews.ContainsKey(kind) || _busyTiles.Contains(kind))
            return;
        var now = DateTime.UtcNow;
        if (!force && now - _lastMicMuteQueryUtc < AsyncTileQueryMinInterval)
            return;
        _lastMicMuteQueryUtc = now;

        var task = Owner.MicMute.ReadMutedAsync();
        if (ReferenceEquals(_micMuteReadTask, task))
            return;

        _micMuteReadTask = task;
        var gen = ++_micMuteQueryGen;
        bool? read;
        try
        {
            read = await task;
        }
        catch (Exception ex)
        {
            AppLog.Error("Overview microphone mute state query failed", ex);
            read = null;
        }
        finally
        {
            if (ReferenceEquals(_micMuteReadTask, task))
                _micMuteReadTask = null;
        }
        if (IsDisposed || gen != _micMuteQueryGen || _busyTiles.Contains(kind))
            return;
        _micMutedCache = read;
        RefreshVisibleTileValuesOnly(kind);
    }

    private async Task RefreshCameraCacheAsync(bool force)
    {
        if (IsDisposed || !_visibleTileViews.ContainsKey(OverviewTileKind.CameraMute))
            return;
        var now = DateTime.UtcNow;
        if (!force && now - _lastCameraQueryUtc < AsyncTileQueryMinInterval)
            return;
        _lastCameraQueryUtc = now;
        var gen = ++_cameraQueryGen;
        bool? read;
        try
        {
            read = await Task.Run(() => CameraMuteController.IsSupported() ? (bool?)CameraMuteController.IsCameraOff() : null);
        }
        catch (Exception ex)
        {
            AppLog.Error("Overview camera state query failed", ex);
            read = null;
        }
        if (IsDisposed || gen != _cameraQueryGen || _busyTiles.Contains(OverviewTileKind.CameraMute))
            return;
        _cameraOffCache = read;
        RefreshVisibleTileValuesOnly(OverviewTileKind.CameraMute);
    }

    private async Task RefreshSpeakerCacheAsync(bool force)
    {
        if (IsDisposed)
            return;
        if (!_visibleTileViews.ContainsKey(OverviewTileKind.SpeakerProfile))
            return; // Never run DtsAudioRpc.Read() for tiles not shown in the grid.
        var now = DateTime.UtcNow;
        if (!force && now - _lastSpeakerQueryUtc < AsyncTileQueryMinInterval)
            return;
        _lastSpeakerQueryUtc = now;
        var gen = ++_speakerQueryGen;
        AudioProfile? read;
        try
        {
            read = await Task.Run(() => AudioController.Current);
        }
        catch (Exception ex)
        {
            AppLog.Error("Overview speaker state query failed", ex);
            return;
        }
        if (IsDisposed || gen != _speakerQueryGen || _busyTiles.Contains(OverviewTileKind.SpeakerProfile))
            return;
        _speakerProfileCache = read;
        _speakerEverRead = read is not null;
        RefreshVisibleTileValuesOnly(OverviewTileKind.SpeakerProfile);
    }

    private async Task RefreshMicSceneCacheAsync(bool force)
    {
        if (IsDisposed)
            return;
        if (!_visibleTileViews.ContainsKey(OverviewTileKind.MicScene))
            return;
        var now = DateTime.UtcNow;
        if (!force && now - _lastMicQueryUtc < AsyncTileQueryMinInterval)
            return;
        _lastMicQueryUtc = now;
        var gen = ++_micQueryGen;
        MicrophoneScene? read;
        try
        {
            read = await AudioController.ReadMicrophoneAsync();
        }
        catch (Exception ex)
        {
            AppLog.Error("Overview microphone state query failed", ex);
            return;
        }
        if (IsDisposed || gen != _micQueryGen || _busyTiles.Contains(OverviewTileKind.MicScene))
            return;
        _micSceneCache = read;
        RefreshVisibleTileValuesOnly(OverviewTileKind.MicScene);
    }

    private async Task RefreshCallNoiseCacheAsync(bool force)
    {
        if (IsDisposed)
            return;
        var kind = OverviewTileKind.CallNoiseReduction;
        if (!_visibleTileViews.ContainsKey(kind) || _busyTiles.Contains(kind))
            return;
        var now = DateTime.UtcNow;
        if (!force && now - _lastCallNoiseQueryUtc < AsyncTileQueryMinInterval)
            return;
        _lastCallNoiseQueryUtc = now;
        var gen = ++_callNoiseQueryGen;
        var read = await AudioController.ReadCallNoiseReductionAsync();
        if (IsDisposed || gen != _callNoiseQueryGen || _busyTiles.Contains(kind))
            return;
        _callNoiseEnabledCache = read;
        RefreshVisibleTileValuesOnly(kind);
    }

    internal override bool HandleEscape()
    {
        if (!_isEditing)
            return false;
        CancelTileDrag();
        SetEditMode(false);
        return true;
    }

    private string GetEmptyLabelText()
    {
        if (_configured.Count > 0)
        {
            var hiddenCount = _configured.Count(k => !IsTileSupported(k));
            return L.T(
                "Настроенные плитки сейчас недоступны",
                "Configured tiles are unavailable right now",
                $"当前配置的 {hiddenCount} 张磁贴暂不可用");
        }
        return _isEditing
            ? L.T(
                "Нет плиток, нажмите Добавить или Сбросить",
                "No tiles yet, click Add or Restore defaults",
                "暂无快捷磁贴，点击下方添加或恢复默认")
            : L.T("Нет отображаемых плиток", "No tiles to show", "暂未显示快捷磁贴");
    }

    private void LayoutEditBar()
    {
        if (_editBar.IsDisposed || _addTileButton.IsDisposed || _resetTilesButton.IsDisposed || _hiddenTilesButton.IsDisposed)
            return;
        var gap = Owner.Scale(Metrics.ActionButtonGap);
        var total = _editBar.ClientSize.Width;
        var hiddenWidth = 0;
        if (_hiddenTilesButton.Visible)
        {
            var measured = TextRenderer.MeasureText(
                _hiddenTilesButton.Text, _hiddenTilesButton.Font, new Size(int.MaxValue, 0), TextFormatFlags.NoPrefix).Width;
            hiddenWidth = Math.Min(Math.Max(Owner.Scale(Metrics.MinLabelWidth), measured + Owner.Scale(Metrics.Space8)), Math.Max(0, total / 2));
        }

        var reserved = hiddenWidth > 0 ? hiddenWidth + gap : 0;
        var pairSpace = Math.Max(0, total - reserved - gap);
        var w = Math.Max(
            Math.Min(Owner.Scale(Metrics.ActionButtonMinWidth), pairSpace / 2),
            Math.Min(Owner.Scale(Metrics.ActionButtonDefaultWidth), pairSpace / 2));
        var maxX = Math.Max(0, total - reserved - w);
        _addTileButton.SetBounds(0, 0, w, _addTileButton.Height);
        _resetTilesButton.SetBounds(Math.Min(w + gap, maxX), 0, w, _resetTilesButton.Height);
        if (_hiddenTilesButton.Visible)
            _hiddenTilesButton.SetBounds(Math.Max(0, total - hiddenWidth), 0, hiddenWidth, _hiddenTilesButton.Height);
    }

    private void HandleTileDragMove(OverviewTileKind sourceKind)
    {
        var currentScreen = Control.MousePosition;
        if (!_isDragging)
        {
            var dragSize = SystemInformation.DragSize;
            if (Math.Abs(currentScreen.X - _dragStartScreen.X) < dragSize.Width / 2
                && Math.Abs(currentScreen.Y - _dragStartScreen.Y) < dragSize.Height / 2)
                return;
            _isDragging = true;
            _suppressNextBodyClick = true;
        }

        if (_tileGrid.IsDisposed)
            return;
        var client = _tileGrid.PointToClient(currentScreen);
        OverviewTileKind? hitKind = null;
        var hitEdge = TileDropEdge.None;
        var hitFiller = false;
        var sourceIndex = _visibleOrder.IndexOf(sourceKind);
        for (var i = 0; i < _visibleOrder.Count; i++)
        {
            var kind = _visibleOrder[i];
            if (!_visibleTileViews.TryGetValue(kind, out var view) || !view.Cell.Visible || !view.Cell.Bounds.Contains(client))
                continue;

            var edge = client.X >= view.Cell.Left + view.Cell.Width / 2 ? TileDropEdge.Right : TileDropEdge.Left;
            var destination = OverviewTileLayout.ComputeInsertDestination(sourceIndex, i, edge == TileDropEdge.Right);
            if (sourceIndex >= 0 && destination != sourceIndex)
            {
                hitKind = kind;
                hitEdge = edge;
            }
            break;
        }
        if (hitKind is null && sourceIndex >= 0 && sourceIndex != _visibleOrder.Count - 1)
        {
            if (_dropTailSlot is { IsDisposed: false, Visible: true } tailSlot && tailSlot.Bounds.Contains(client))
                hitFiller = true;
        }

        SetDragTarget(hitKind, hitEdge, hitFiller);
    }

    private void SetDragTarget(OverviewTileKind? targetKind, TileDropEdge targetEdge, bool targetFiller)
    {
        if (_dragTargetKind == targetKind && _dragTargetEdge == targetEdge && _dragTargetFiller == targetFiller)
            return;

        if (_dragTargetKind is { } oldKind && _visibleTileViews.TryGetValue(oldKind, out var oldView) && !oldView.Cell.IsDisposed)
            oldView.SetDropEdge(TileDropEdge.None);
        if (_dragTargetFiller && _dropTailSlot is { IsDisposed: false } oldTail)
        {
            _dragTargetFiller = false;
            oldTail.Invalidate();
        }

        _dragTargetKind = targetKind;
        _dragTargetEdge = targetKind is null ? TileDropEdge.None : targetEdge;
        _dragTargetFiller = targetFiller;
        if (targetKind is { } newKind && _visibleTileViews.TryGetValue(newKind, out var newView) && !newView.Cell.IsDisposed)
            newView.SetDropEdge(_dragTargetEdge);
        if (targetFiller && _dropTailSlot is { IsDisposed: false } newTail)
            newTail.Invalidate();
    }

    private void CompleteTileDrag(OverviewTileKind sourceKind)
    {
        var wasDragging = _isDragging;
        var targetKind = _dragTargetKind;
        var targetEdge = _dragTargetEdge;
        var targetFiller = _dragTargetFiller;
        CancelTileDrag();

        if (!wasDragging || !_isEditing)
            return;

        var sourceVisibleIndex = _visibleOrder.IndexOf(sourceKind);
        if (sourceVisibleIndex < 0)
            return;

        int destVisibleIndex;
        if (targetKind is { } hitKind)
        {
            var targetVisibleIndex = _visibleOrder.IndexOf(hitKind);
            if (targetVisibleIndex < 0)
                return;
            destVisibleIndex = OverviewTileLayout.ComputeInsertDestination(
                sourceVisibleIndex, targetVisibleIndex, targetEdge == TileDropEdge.Right);
        }
        else if (targetFiller && _visibleOrder.Count > 0)
        {
            destVisibleIndex = _visibleOrder.Count - 1;
        }
        else
        {
            return;
        }

        if (destVisibleIndex == sourceVisibleIndex)
            return;

        var fromRaw = IndexOfConfigured(sourceKind);
        var toRaw = IndexOfConfigured(_visibleOrder[destVisibleIndex]);
        if (fromRaw < 0 || toRaw < 0)
            return;

        var next = OverviewTileLayout.MoveVisibleTo(_configured, fromRaw, toRaw, IsTileSupported);
        if (next.SequenceEqual(_configured))
            return;
        _suppressEditHint = false;
        SetStatus(_statusLabel, null);
        if (Motion.AnimationsEnabled)
        {
            _justDroppedKind = sourceKind;
            _justDroppedUntilTicks = Stopwatch.GetTimestamp() + MsToTicks(TileDropFlashMilliseconds);
        }
        ApplyConfiguredChange(next, focusKind: sourceKind);
        EnsureTileAnimTimer();
    }

    private void CancelTileDrag()
    {
        SetDragTarget(null, TileDropEdge.None, false);
        _dragSourceKind = null;
        _isDragging = false;
    }

    private int IndexOfConfigured(OverviewTileKind kind)
    {
        for (var i = 0; i < _configured.Count; i++)
            if (_configured[i] == kind)
                return i;
        return -1;
    }

    private OverviewTileKind? FocusedTileKind()
    {
        foreach (var (kind, view) in _visibleTileViews)
            if (!view.Cell.IsDisposed && (view.Cell.Focused || view.Cell.ContainsFocus))
                return kind;
        return null;
    }

    private void RestoreTileFocus(OverviewTileKind? preferredKind, int preferredVisibleIndex = -1)
    {
        if (IsDisposed)
            return;
        if (preferredKind is { } kind && _visibleTileViews.TryGetValue(kind, out var view) && !view.Cell.IsDisposed)
        {
            view.Cell.Focus();
            return;
        }
        if (preferredVisibleIndex >= 0 && _visibleOrder.Count > 0)
        {
            var clamped = Math.Clamp(preferredVisibleIndex, 0, _visibleOrder.Count - 1);
            if (_visibleTileViews.TryGetValue(_visibleOrder[clamped], out var neighbor) && !neighbor.Cell.IsDisposed)
            {
                neighbor.Cell.Focus();
                return;
            }
        }
        if (_visibleOrder.Count > 0 && _visibleTileViews.TryGetValue(_visibleOrder[0], out var first) && !first.Cell.IsDisposed)
        {
            first.Cell.Focus();
            return;
        }
        _editModeButton.Focus();
    }

    private void SetEditMode(bool editing)
    {
        if (_isEditing == editing)
            return;
        var hadFocus = _tileGrid.ContainsFocus;
        var focusedKind = hadFocus ? FocusedTileKind() : null;
        var focusedIndex = focusedKind is { } fk ? _visibleOrder.IndexOf(fk) : -1;
        var savedScroll = new Point(-AutoScrollPosition.X, -AutoScrollPosition.Y);
        CancelTileDrag();
        _suppressNextBodyClick = false;
        _suppressEditHint = false;
        _isEditing = editing;
        var text = editing ? L.T("Готово", "Done", "完成") : L.T("Настроить", "Edit", "编辑");
        _editModeButton.Variant = editing ? ActionButtonVariant.Primary : ActionButtonVariant.Secondary;
        _editModeButton.Text = text;
        _editModeButton.AccessibleName = text;
        _editModeButton.Invalidate();
        _statusIsEditHint = false;
        SetStatus(_statusLabel, null);
        RebuildVisibleGrid();
        RefreshEditControls();
        if (savedScroll.X > 0 || savedScroll.Y > 0)
            AutoScrollPosition = savedScroll;
        if (hadFocus)
            RestoreTileFocus(focusedKind, focusedIndex);
    }

    private void RefreshEditControls()
    {
        if (_addTileButton.IsDisposed)
            return;
        var hiddenCount = _configured.Count(k => !IsTileSupported(k));
        _addTileButton.Enabled = _configured.Count < OverviewTileLayout.MaxTiles;
        _resetTilesButton.Enabled = !_configured.SequenceEqual(OverviewTileLayout.DefaultIds);
        _hiddenTilesButton.Visible = _isEditing && hiddenCount > 0;
        if (_hiddenTilesButton.Visible)
        {
            var hiddenText = L.T($"Скрыто {hiddenCount}", $"{hiddenCount} hidden", $"未显示 {hiddenCount} 张");
            _hiddenTilesButton.Text = hiddenText;
            _hiddenTilesButton.AccessibleName = hiddenText;
        }
        LayoutEditBar();

        if (!_isEditing)
        {
            if (_statusIsEditHint)
            {
                _statusIsEditHint = false;
                SetStatus(_statusLabel, null);
            }
            return;
        }

        if (_busyTiles.Count > 0 || _suppressEditHint)
            return;
        // Keep a non-edit status (for example a failure reason or an applied notice) readable;
        // only replace an existing edit hint or fill an empty status line.
        if (!_statusIsEditHint && !string.IsNullOrEmpty(_statusLabel.Text))
            return;

        string? hint;
        if (_configured.Count >= OverviewTileLayout.MaxTiles)
        {
            hint = hiddenCount > 0
                ? L.T(
                    "Достигнут лимит 8 плиток, есть скрытые",
                    "Limit of 8 tiles reached, some are hidden",
                    $"已达 8 张上限，另有 {hiddenCount} 张未显示")
                : L.T(
                    "Достигнут лимит 8 плиток",
                    "Limit of 8 tiles reached",
                    "已达 8 张上限");
        }
        else if (_visibleOrder.Count > 0)
        {
            hint = L.T(
                "Перетащите для порядка или нажмите для правки",
                "Drag to reorder or click a tile to edit",
                "拖动调整顺序，点击磁贴移动或替换");
        }
        else
        {
            hint = null;
        }

        _statusIsEditHint = hint is not null;
        SetStatus(_statusLabel, hint, null);
    }

    private bool ReconcileTilesIfNeeded()
    {
        if (IsDisposed)
            return false;

        foreach (var kind in _visibleOrder.ToArray())
            if (_visibleTileViews.TryGetValue(kind, out var view))
                UpdateTileChrome(view);

        var desired = _configured.Where(IsTileSupported).ToList();
        var rebuilt = false;
        if (!_visibleOrder.SequenceEqual(desired))
        {
            var hadFocus = _tileGrid.ContainsFocus;
            var focusedKind = hadFocus ? FocusedTileKind() : null;
            var focusedPos = focusedKind is { } fk ? _visibleOrder.IndexOf(fk) : -1;
            RebuildVisibleGrid();
            if (hadFocus)
                RestoreTileFocus(focusedKind, focusedPos);
            rebuilt = true;
        }
        RefreshEditControls();
        return rebuilt;
    }

    private void ApplyConfiguredChange(
        IReadOnlyList<OverviewTileKind> nextList,
        OverviewTileKind? focusKind = null,
        int focusVisibleIndex = -1)
    {
        var changed = !nextList.SequenceEqual(_configured);
        _configured = nextList.ToList();
        string? persistError = null;
        if (changed)
        {
            try
            {
                HardwareSettings.OverviewTilesRaw = OverviewTileLayout.Serialize(_configured);
            }
            catch (Exception ex)
            {
                AppLog.Error("Could not save overview tiles", ex);
                persistError = ex.Message;
            }
        }

        var hadFocusInGrid = _tileGrid.ContainsFocus;
        var priorFocusKind = focusKind ?? (hadFocusInGrid ? FocusedTileKind() : null);
        var priorFocusPos = focusVisibleIndex >= 0
            ? focusVisibleIndex
            : priorFocusKind is { } pk ? _visibleOrder.IndexOf(pk) : -1;
        RebuildVisibleGrid();
        if (!IsDisposed && hadFocusInGrid)
            RestoreTileFocus(priorFocusKind, priorFocusPos);
        if (persistError is { } err)
        {
            _suppressEditHint = true;
            _statusIsEditHint = false;
            SetStatus(_statusLabel, DescribeOutcome(HardwareApplyOutcome.Failed, err), AppTheme.Danger);
        }
        else
        {
            _suppressEditHint = false;
        }
        RefreshEditControls();
    }

    private void AddConfiguredTile(OverviewTileKind kind)
    {
        var before = _configured;
        var next = OverviewTileLayout.Add(before, kind);
        var changed = !next.SequenceEqual(before);
        if (changed)
        {
            _suppressEditHint = false;
            SetStatus(_statusLabel, null);
        }
        ApplyConfiguredChange(next, focusKind: changed ? kind : null);
    }

    private void RemoveConfiguredTile(OverviewTileKind kind)
    {
        var rawIndex = IndexOfConfigured(kind);
        if (rawIndex < 0)
            return;
        var visIndex = _visibleOrder.IndexOf(kind);
        var next = OverviewTileLayout.RemoveAt(_configured, rawIndex);
        _suppressEditHint = false;
        SetStatus(_statusLabel, null);
        ApplyConfiguredChange(next, focusKind: null, focusVisibleIndex: visIndex);
    }

    private void ReplaceConfiguredAt(OverviewTileKind currentKind, OverviewTileKind newKind)
    {
        var rawIndex = IndexOfConfigured(currentKind);
        if (rawIndex < 0)
            return;
        var next = OverviewTileLayout.ReplaceAt(_configured, rawIndex, newKind);
        if (next.SequenceEqual(_configured))
            return;
        _suppressEditHint = false;
        SetStatus(_statusLabel, null);
        ApplyConfiguredChange(next, focusKind: newKind);
    }

    private void MoveConfiguredByKind(OverviewTileKind kind, int direction)
    {
        var rawIndex = IndexOfConfigured(kind);
        if (rawIndex < 0)
            return;
        var next = OverviewTileLayout.MoveVisible(_configured, rawIndex, direction, IsTileSupported);
        if (next.SequenceEqual(_configured))
            return;
        _suppressEditHint = false;
        SetStatus(_statusLabel, null);
        ApplyConfiguredChange(next, focusKind: kind);
    }

    private void ConfirmResetToDefault()
    {
        if (_configured.SequenceEqual(OverviewTileLayout.DefaultIds))
            return;
        if (MessageBox.Show(Owner,
            L.T("Вернуть шесть плиток по умолчанию? Текущий выбор будет заменён.",
                "Restore the six default tiles? Your current selection will be replaced.",
                "恢复默认的 6 张磁贴？当前的自定义选择将被替换。"),
            "Honor MagicBook Helper", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;
        _suppressEditHint = false;
        SetStatus(_statusLabel, null);
        ApplyConfiguredChange(OverviewTileLayout.ResetToDefault());
    }

    private void ShowHiddenTilesMenu()
    {
        var hidden = _configured.Where(k => !IsTileSupported(k)).ToList();
        if (hidden.Count == 0)
            return;

        using var menu = new NativePopupMenu();
        menu.AddItem(L.T("Нажмите, чтобы убрать", "Click to remove", "点击即可移除"), null, enabled: false);
        menu.AddSeparator();
        foreach (var kind in hidden)
        {
            var captured = kind;
            menu.AddItem(GetTileTitle(captured), onClick: () => RunGuarded(() => RemoveConfiguredTile(captured)));
        }

        var screenPos = _hiddenTilesButton.PointToScreen(new Point(0, _hiddenTilesButton.Height));
        var commandId = menu.Show(Owner.Handle, screenPos);
        menu.GetCallback(commandId)?.Invoke();
    }

    private void FillCandidateSubmenus(NativePopupMenu parent, IReadOnlyList<OverviewTileKind> excluded, Action<OverviewTileKind> onPick)
    {
        var groups = OverviewTileLayout.CandidatesGrouped(excluded, IsTileSupported);
        for (int gi = 0; gi < groups.Count; gi++)
        {
            var sub = parent.AddSubMenu(GetGroupTitle(groups[gi].Group));
            foreach (var kind in groups[gi].Kinds)
            {
                var captured = kind;
                sub.AddItem(GetTileTitle(captured), onClick: () => RunGuarded(() => onPick(captured)));
            }
        }
    }

    private void ShowAddTileMenu()
    {
        var groups = OverviewTileLayout.CandidatesGrouped(_configured, IsTileSupported);
        var actionableCount = groups.Sum(g => g.Kinds.Count);
        if (actionableCount == 0)
        {
            _suppressEditHint = true;
            _statusIsEditHint = false;
            SetStatus(_statusLabel, L.T("Нет доступных плиток для добавления", "No available tiles to add", "没有更多可添加的磁贴"), null);
            return;
        }

        using var menu = new NativePopupMenu();
        FillCandidateSubmenus(menu, _configured, kind => AddConfiguredTile(kind));
        var screenPos = _addTileButton.PointToScreen(new Point(0, _addTileButton.Height));
        var commandId = menu.Show(Owner.Handle, screenPos);
        menu.GetCallback(commandId)?.Invoke();
    }

    private void ShowTileActionsMenu(OverviewTileKind kind)
    {
        if (!_isEditing || !_visibleTileViews.TryGetValue(kind, out var view))
            return;

        var rawIndex = IndexOfConfigured(kind);
        if (rawIndex < 0)
            return;

        var visibleRawIndices = new List<int>();
        for (int i = 0; i < _configured.Count; i++)
            if (IsTileSupported(_configured[i]))
                visibleRawIndices.Add(i);
        int pos = visibleRawIndices.IndexOf(rawIndex);
        bool canMoveUp = pos > 0;
        bool canMoveDown = pos >= 0 && pos < visibleRawIndices.Count - 1;

        using var menu = new NativePopupMenu();
        menu.AddItem(L.T("Переместить раньше", "Move earlier", "前移一位"),
            () => RunGuarded(() => MoveConfiguredByKind(kind, -1)), enabled: canMoveUp);
        menu.AddItem(L.T("Переместить позже", "Move later", "后移一位"),
            () => RunGuarded(() => MoveConfiguredByKind(kind, 1)), enabled: canMoveDown);

        var actionableCount = OverviewTileLayout.CandidatesGrouped(_configured, IsTileSupported).Sum(g => g.Kinds.Count);
        if (actionableCount > 0)
        {
            menu.AddSeparator();
            var replaceMenu = menu.AddSubMenu(L.T("Заменить на", "Replace with", "替换为"));
            FillCandidateSubmenus(replaceMenu, _configured, kindToReplace =>
                RunGuarded(() => ReplaceConfiguredAt(kind, kindToReplace)));
        }

        menu.AddSeparator();
        menu.AddItem(L.T("Убрать плитку", "Remove tile", "移除磁贴"),
            onClick: () => RunGuarded(() => RemoveConfiguredTile(kind)), enabled: true);

        var screenPos = view.Cell.PointToScreen(new Point(0, view.Cell.Height));
        var commandId = menu.Show(Owner.Handle, screenPos);
        menu.GetCallback(commandId)?.Invoke();
    }

    private void RunGuarded(Action action)
    {
        try
        {
            action();
        }
        catch (Exception exception)
        {
            AppLog.Error("Overview shortcut edit action failed", exception);
            if (!IsDisposed)
            {
                _statusIsEditHint = false;
                SetStatus(_statusLabel, DescribeOutcome(HardwareApplyOutcome.Failed, exception.Message), AppTheme.Danger);
            }
        }
    }

    private void PostFromService(Action action)
    {
        if (IsDisposed || !IsHandleCreated)
            return;
        try
        {
            BeginInvoke(() =>
            {
                if (!IsDisposed)
                    action();
            });
        }
        catch (InvalidOperationException)
        {
            // Handle destroyed concurrently during window close; drop the refresh.
        }
    }

    private void SubscribeServiceEvents()
    {
        Owner.KeepAwake.Changed += OnKeepAwakeChanged;
        Owner.WinKeyLock.StateChanged += OnWinKeyLockStateChanged;
        Owner.EyeCare.ScheduleBoundaryChanged += OnEyeCareScheduleBoundaryChanged;
        Owner.ExternalBrightness.Changed += OnExternalBrightnessChanged;
        Owner.MicMute.MuteChanged += OnMicMuteChanged;
        Owner.CameraMute.StateChanged += OnCameraStateChanged;
        CallNoiseReductionController.BackendResolved += OnAudioBackendAvailabilityChanged;
        CallNoiseReductionController.BackgroundProbeFailed += OnAudioBackendAvailabilityChanged;
        MicrophoneSceneController.BackendResolved += OnAudioBackendAvailabilityChanged;
        DtsAudioRpc.BackendResolved += OnAudioBackendAvailabilityChanged;
        TouchpadVendorLink.CapabilitiesChanged += OnTouchpadCapabilitiesChanged;
        AudioController.DtsWriteCompleted += OnOverviewDtsWriteCompleted;
        AudioController.SpeakerProfileChanged += OnSpeakerProfileChanged;
        AudioController.CallNoiseWriteCompleted += OnOverviewCallNoiseWriteCompleted;
    }

    private void UnsubscribeServiceEvents()
    {
        Owner.KeepAwake.Changed -= OnKeepAwakeChanged;
        Owner.WinKeyLock.StateChanged -= OnWinKeyLockStateChanged;
        Owner.EyeCare.ScheduleBoundaryChanged -= OnEyeCareScheduleBoundaryChanged;
        Owner.ExternalBrightness.Changed -= OnExternalBrightnessChanged;
        Owner.MicMute.MuteChanged -= OnMicMuteChanged;
        Owner.CameraMute.StateChanged -= OnCameraStateChanged;
        CallNoiseReductionController.BackendResolved -= OnAudioBackendAvailabilityChanged;
        CallNoiseReductionController.BackgroundProbeFailed -= OnAudioBackendAvailabilityChanged;
        MicrophoneSceneController.BackendResolved -= OnAudioBackendAvailabilityChanged;
        DtsAudioRpc.BackendResolved -= OnAudioBackendAvailabilityChanged;
        TouchpadVendorLink.CapabilitiesChanged -= OnTouchpadCapabilitiesChanged;
        AudioController.DtsWriteCompleted -= OnOverviewDtsWriteCompleted;
        AudioController.SpeakerProfileChanged -= OnSpeakerProfileChanged;
        AudioController.CallNoiseWriteCompleted -= OnOverviewCallNoiseWriteCompleted;
    }

    private void OnKeepAwakeChanged()
        => PostFromService(() =>
        {
            if (IsDisposed) return;
            RefreshVisibleTileValuesOnly(OverviewTileKind.KeepAwake);
        });

    private void OnWinKeyLockStateChanged()
        => PostFromService(() =>
        {
            if (IsDisposed) return;
            RefreshVisibleTileValuesOnly(OverviewTileKind.WinKeyLock);
        });

    private void OnEyeCareScheduleBoundaryChanged()
        => PostFromService(() =>
        {
            if (IsDisposed) return;
            RefreshState();
        });

    private void OnExternalBrightnessChanged()
        => PostFromService(() =>
        {
            if (IsDisposed) return;
            ReconcileTilesIfNeeded();
            RefreshVisibleTileValuesOnly(OverviewTileKind.ExternalBrightness);
        });

    private void OnMicMuteChanged()
        => PostFromService(() =>
        {
            if (IsDisposed || _busyTiles.Contains(OverviewTileKind.MicMute))
                return;
            // Re-read the live endpoint: notifications can arrive out of order and their old
            // payload must never overwrite the cache or supersede an in-flight fresh read.
            _ = RunCacheRefreshSafeAsync(RefreshMicMuteCacheAsync, true);
        });

    private void OnCameraStateChanged()
        => PostFromService(() =>
        {
            if (IsDisposed || _busyTiles.Contains(OverviewTileKind.CameraMute))
                return;
            _ = RunCacheRefreshSafeAsync(RefreshCameraCacheAsync, true);
        });

    private void OnAudioBackendAvailabilityChanged()
        => PostFromService(HandleAudioBackendAvailabilityChanged);

    private void HandleAudioBackendAvailabilityChanged()
    {
        if (IsDisposed) return;
        ReconcileTilesIfNeeded();
        RefreshState();
    }

    private void OnTouchpadCapabilitiesChanged()
        => PostFromService(() =>
        {
            if (IsDisposed) return;
            ReconcileTilesIfNeeded();
            RefreshState();
        });

    private void OnOverviewDtsWriteCompleted(AudioProfile profile, SpeakerWriteStatus status)
        => PostFromService(() => HandleDtsWriteCompletedOnUi(profile, status));

    private void OnSpeakerProfileChanged()
        => PostFromService(() =>
        {
            if (IsDisposed || _busyTiles.Contains(OverviewTileKind.SpeakerProfile))
                return;
            _lastSpeakerQueryUtc = DateTime.MinValue;
            _speakerProfileCache = null;
            _speakerEverRead = false;
            _ = RunCacheRefreshSafeAsync(RefreshSpeakerCacheAsync, true);
        });

    private void HandleDtsWriteCompletedOnUi(AudioProfile profile, SpeakerWriteStatus status)
    {
        if (IsDisposed || _pendingDtsProfile != profile)
            return; // Only track the write this page is waiting for; never overwrite status for tray/page writes.
        _pendingDtsProfile = null;
        if (_busyTiles.Contains(OverviewTileKind.SpeakerProfile))
            return; // A newer write from this page is in flight: release the pointer without touching its message.

        if (status == SpeakerWriteStatus.Applied)
        {
            _speakerProfileCache = profile;
            _speakerEverRead = true;
            ShowTileApplied(OverviewTileKind.SpeakerProfile);
        }
        else if (status == SpeakerWriteStatus.NeedsElevation)
        {
            ShowTileStatus(OverviewTileKind.SpeakerProfile, DescribeOutcome(HardwareApplyOutcome.Failed,
                L.T("Для применения профиля DTS:X Ultra требуются права администратора.",
                    "Administrator rights are required to apply the DTS:X Ultra profile.",
                    "应用该 DTS:X Ultra 音效模式需要管理员权限。")), AppTheme.Danger);
        }
        else
        {
            ShowTileStatus(OverviewTileKind.SpeakerProfile, DescribeOutcome(HardwareApplyOutcome.Failed,
                L.T("Служба DTS:X Ultra не приняла профиль звука.",
                    "DTS:X Ultra did not accept the audio profile.",
                    "DTS:X Ultra 没有接受该音效模式。")), AppTheme.Danger);
        }

        RefreshVisibleTileValuesOnly(OverviewTileKind.SpeakerProfile);
        _ = RunCacheRefreshSafeAsync(RefreshSpeakerCacheAsync, true);
    }

    private void OnOverviewCallNoiseWriteCompleted(bool enabled, CallNoiseReductionWriteStatus status)
        => PostFromService(() =>
        {
            if (IsDisposed || _busyTiles.Contains(OverviewTileKind.CallNoiseReduction)
                || !_visibleTileViews.ContainsKey(OverviewTileKind.CallNoiseReduction))
                return;
            if (status == CallNoiseReductionWriteStatus.Applied)
                _callNoiseEnabledCache = AudioController.CachedCallNoiseReduction;
            RefreshVisibleTileValuesOnly(OverviewTileKind.CallNoiseReduction);
            _ = RunCacheRefreshSafeAsync(RefreshCallNoiseCacheAsync, true);
        });

    /// <summary>
    /// Starts or stops the one-second sampling with the page's visibility. <c>Visible</c>
    /// is the effective visibility here, which is exactly the question: the page is only
    /// on screen while the panel is open and this page is the selected one.
    /// </summary>
    private void UpdateSystemSampling()
    {
        if (IsDisposed)
        {
            _systemTimer.Stop();
            return;
        }

        // While the panel is moving, a one-second timer and the repaint it causes are frames
        // the slide cannot afford; SlideCompleted below starts it once the panel is in place.
        if (!Visible || !Owner.Visible || Owner.IsSliding || Owner.WindowState == FormWindowState.Minimized)
        {
            _systemTimer.Stop();
            return;
        }

        if (_systemTimer.Enabled)
            return;

        try
        {
            // Begin a fresh visible session so the first sample establishes new baselines
            // instead of averaging CPU load or network rate across the whole hidden interval.
            SystemSensors.ResetBaselines();
            SystemSensors.Refresh();
        }
        catch (Exception exception)
        {
            // Same rule as in the tick above: the first sample of a run must not throw out of
            // a visibility handler either, and without it there is nothing to show.
            AppLog.Error("Sampling the system sensors failed", exception);
            return;
        }

        _systemTimer.Start();
    }

    protected override void OnVisibleChanged(EventArgs eventArgs)
    {
        base.OnVisibleChanged(eventArgs);
        UpdateSystemSampling();
        EnsureTileAnimTimer();
        if (Visible)
        {
            // Another page can have changed a preset inside the normal throttle window.
            _lastSpeakerQueryUtc = DateTime.MinValue;
            _speakerProfileCache = null;
            _speakerEverRead = false;
            RequestSensorRefreshIfStale();
        }
        else
            CancelTileDrag();
    }

    private void RequestSensorRefreshIfStale()
    {
        if (IsDisposed || _sensorRefreshPending)
            return;

        if (HasFreshSnapshot(_state.HasHardwareState, _state.SampledAt, DateTime.UtcNow))
            return;

        _state = DeviceState.Read();
        if (_state.HasHardwareState)
            return;

        var now = Environment.TickCount64;
        if (now - _lastSensorRefreshRequest < SensorRefreshRequestIntervalMilliseconds)
            return;

        _lastSensorRefreshRequest = now;
        _sensorRefreshPending = true;
        UpdateSensorValues();
        Owner.RequestSensorRefresh();
    }

    internal void OnSensorsFinished(bool succeeded)
    {
        if (!_sensorRefreshPending && !succeeded)
            return;

        _sensorRefreshPending = false;
        ReconcileTilesIfNeeded();
        RefreshState();
    }

    internal void OnBackgroundTaskBound()
    {
        _taskBound = true;
        _sensorRefreshPending = true;
        _lastSensorRefreshRequest = Environment.TickCount64;
        UpdateSensorValues();
        Owner.RequestSensorRefresh();
    }

    private void UpdateSensorValues()
    {
        var system = SystemSensors.Current;
        var state = ExpireIfStale(_state, DateTime.UtcNow);

        _cpuValue.Text = FormatProcessor(
            state.CpuTemperature,
            system.CpuLoadPercent,
            system.CpuPackageWatts);
        _fanValue.Text = FormatFans(state.Fan1Rpm, state.Fan2Rpm);
        _batterySensorValue.Text = FormatBattery(state.BatteryTemperature, system.BatteryPowerWatts);

        var hint = ResolveSensorHint(state.HasHardwareState, _sensorRefreshPending, _taskBound);
        if (hint == SensorHint.Values)
            _sensorRefreshPending = false;

        ShowBindHint(hint == SensorHint.NotAuthorized);
        if (hint != SensorHint.NotAuthorized)
        {
            var text = hint switch
            {
                SensorHint.Values => string.Empty,
                SensorHint.Reading => SensorsRefreshing,
                _ => SensorsStale
            };
            if (_sensorStale.Text != text)
            {
                _sensorStale.ForeColor = hint == SensorHint.Reading ? AppTheme.Muted : AppTheme.Danger;
                _sensorStale.Text = text;
            }
        }

        _memoryValue.Text = system is { MemoryUsedBytes: { } used, MemoryTotalBytes: { } total }
            ? $"{Gigabytes(used, "0.0")} / {Gigabytes(total, "0")} " + ByteUnit
            : "—";
        _diskValue.Text = system.DiskFreeBytes is { } free ? $"{Gigabytes(free, "0")} " + ByteUnit : "—";
        _networkValue.Text = FormatNetwork(system.NetworkDownBytesPerSecond, system.NetworkUpBytesPerSecond);
    }

    internal static bool HasFreshSnapshot(bool hasHardwareState, DateTime? sampledAt, DateTime utcNow)
        => hasHardwareState && sampledAt is { } at && HardwareSensorSnapshot.IsFreshAt(at, utcNow);

    internal static DeviceState ExpireIfStale(DeviceState state, DateTime utcNow)
        => HasFreshSnapshot(state.HasHardwareState, state.SampledAt, utcNow)
            ? state
            : state with
            {
                HasHardwareState = false,
                SampledAt = null,
                CpuTemperature = null,
                BatteryTemperature = null,
                Fan1Rpm = null,
                Fan2Rpm = null,
                Fan1TargetRpm = null,
                Fan2TargetRpm = null
            };

    internal static SensorHint ResolveSensorHint(bool hasSnapshot, bool reading, bool? taskBound)
        => hasSnapshot ? SensorHint.Values
            : reading ? SensorHint.Reading
            : taskBound == false ? SensorHint.NotAuthorized
            : SensorHint.Stale;

    private void ShowBindHint(bool show)
    {
        if (_bindHintShown == show)
            return;

        _bindHintShown = show;
        _sensorBindLink.Visible = show;
        _sensorStale.Visible = !show;
    }

    private void RequestTaskBindingCheck()
    {
        if (_taskCheckRunning || IsDisposed)
            return;

        _taskCheckRunning = true;
        _ = CheckTaskBindingAsync();
    }

    private async Task CheckTaskBindingAsync()
    {
        var bound = true;
        try
        {
            bound = await Task.Run(PrivilegedHardware.AreTasksAvailable);
        }
        catch (Exception exception)
        {
            AppLog.Error("Checking the privileged background task failed", exception);
        }
        finally
        {
            _taskCheckRunning = false;
        }

        if (IsDisposed)
            return;

        _taskBound = bound;
        UpdateSensorValues();
    }

    private static string FormatProcessor(int? temperature, int? load, double? watts)
        => (temperature is { } value ? $"{value} °C" : "—")
            + " · "
            + (load is { } percent ? $"{percent}%" : "—")
            + (watts is { } power ? " · " + FormatPower(power, withSign: false) : string.Empty);

    private static string FormatBattery(int? temperature, double? watts)
        => (temperature is { } value ? $"{value} °C" : "—")
            + " · "
            + FormatPower(watts, withSign: true);

    private static string FormatPower(double? watts, bool withSign)
    {
        if (watts is not { } value)
            return "—";

        var unit = " W";
        if (Math.Abs(value) < 0.05)
            return "0" + unit;

        var number = value.ToString("0.0", CultureInfo.CurrentCulture);
        if (!withSign)
            return number + unit;

        return (value > 0 ? "+" : "-") + Math.Abs(value).ToString("0.0", CultureInfo.CurrentCulture) + unit;
    }

    private string FormatFans(int? first, int? second)
    {
        var unit = "RPM";
        return first is { } left && second is { } right
            ? $"{left} / {right} {unit}"
            : (first ?? second) is { } fan
                ? $"{fan} {unit}"
                : "—";
    }

    private static string ByteUnit => L.T("ГБ", "GB", "GB");

    private static string Gigabytes(long bytes, string format)
        => (bytes / 1024d / 1024d / 1024d).ToString(format, CultureInfo.CurrentCulture);

    private static string FormatNetwork(long? down, long? up)
    {
        if (down is not { } downBytes || up is not { } upBytes)
            return "—";

        var downMegabytes = IsMegabytes(downBytes);
        var upMegabytes = IsMegabytes(upBytes);
        return downMegabytes == upMegabytes
            ? $"↓{RateValue(downBytes, downMegabytes)} ↑{RateValue(upBytes, upMegabytes)}{RateUnit(downMegabytes)}"
            : $"↓{RateValue(downBytes, downMegabytes)}{RateUnit(downMegabytes)}"
                + $" ↑{RateValue(upBytes, upMegabytes)}{RateUnit(upMegabytes)}";
    }

    private static bool IsMegabytes(long bytesPerSecond) => bytesPerSecond / (1024d * 1024d) >= 1;

    private static string RateValue(long bytesPerSecond, bool megabytes)
        => megabytes
            ? (bytesPerSecond / (1024d * 1024d)).ToString("0.0", CultureInfo.CurrentCulture)
            : (bytesPerSecond / 1024d).ToString("0", CultureInfo.CurrentCulture);

    private static string RateUnit(bool megabytes)
        => megabytes ? L.T(" МБ/с", " MB/s", " MB/s") : L.T(" КБ/с", " KB/s", " KB/s");

    private void OnOwnerResize(object? sender, EventArgs eventArgs)
    {
        UpdateSystemSampling();
        EnsureTileAnimTimer();
        if (IsDisposed || _tileGrid.IsDisposed)
            return;
        var visibleCount = _configured.Count(IsTileSupported);
        if (ComputeDesiredTileColumns(visibleCount) != _tileColumns)
        {
            var hadFocus = _tileGrid.ContainsFocus;
            var focusedKind = hadFocus ? FocusedTileKind() : null;
            var focusedIndex = focusedKind is { } fk ? _visibleOrder.IndexOf(fk) : -1;
            RebuildVisibleGrid();
            if (hadFocus)
                RestoreTileFocus(focusedKind, focusedIndex);
        }
    }

    private void OnOwnerVisibleChanged(object? sender, EventArgs eventArgs)
    {
        if (!IsDisposed)
            EnsureTileAnimTimer();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _touchscreen.SetPresent(false);
            CancelTileDrag();
            Owner.Resize -= OnOwnerResize;
            Owner.VisibleChanged -= OnOwnerVisibleChanged;
            if (_tilesCard is not null && !_tilesCard.IsDisposed)
                _tilesCard.Resize -= OnOwnerResize;
            UnsubscribeServiceEvents();
            _tileAnimTimer.Stop();
            _tileAnimTimer.Dispose();
            _systemTimer.Dispose();
        }
        base.Dispose(disposing);
    }
}
