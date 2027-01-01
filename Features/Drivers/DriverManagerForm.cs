using System.Globalization;
using System.Management;
using System.Drawing.Drawing2D;
using Microsoft.Win32;

namespace HonorMagicBookHelper;

internal sealed class DriverManagerForm : Form
{
    private sealed record DriverRow(DriverComponent Component, Label Date, FlatActionButton Version);
    private sealed record UpdateCheck(DriverCheckResult Drivers, ApplicationUpdateCheck? Application);
    private static readonly Lock UpdateCheckLock = new();
    private static Task<UpdateCheck>? _firstUpdateCheckTask;
    private static long _cachedRestoreVersion;
    private static int _cacheGeneration;
    private const int ClosedCacheRetentionMilliseconds = 60_000;
    // The fonts are shared by all openings of the window and by the control panel:
    // a new Font for every label would pile up GDI objects when it is reopened.
    private static readonly Font BaseFont = AppTheme.BaseFont;
    private static readonly Font BoldFont = AppTheme.BoldFont;
    private static readonly Font LegendFont = AppTheme.LegendFont;
    private static readonly Font LegendBoldFont = AppTheme.LegendBoldFont;
    private static readonly Font TitleFont = AppTheme.TitleFont;
    private static readonly TimeSpan InitialListTimeout = TimeSpan.FromSeconds(5);
    private readonly DriverUpdateService _service = new();
    private readonly ApplicationUpdateService _applicationUpdateService = new();
    private readonly Panel _content = new();
    private readonly TableLayoutPanel _biosTable = CreateUpdateTable();
    private readonly TableLayoutPanel _driversTable = CreateUpdateTable();
    private readonly Label _updatesLabel = new();
    private readonly FlatActionButton _refreshButton = new();
    private readonly FlatActionButton _matchButton = new() { Visible = false };
    private readonly FlatActionButton _exportButton = new();
    private readonly FlatActionButton _importButton = new();
    private readonly Panel _footer = new();
    private readonly Label _serialLabel = new();
    private readonly List<Label> _legendSamples = [];
    private readonly ToolTip _toolTip = new();
    private readonly FlatProgressBar _progress = new();
    private readonly TextBox _serialNumber = new();
    private readonly Color _eco = AppTheme.Accent;
    private readonly Color _turbo = AppTheme.Danger;
    private readonly Color _background;
    private readonly Color _foreground;
    private readonly Color _muted;
    private readonly Color _card;
    private readonly Color _cardBorder;
    private readonly Color _separator;
    private readonly float _scale;
    private readonly Action<DriverManagerForm> _scaleChanged;
    // Set while a package download is running: the window must not be replaced or closed then.
    // Driver backup/restore runs in the shared service and survives closing this window.
    private bool _busyWithDownload;
    private bool _scaleChangePending;
    private bool _transferActiveShown;
    private bool _scanCompleted;
    private long _scanRestoreVersion;
    private bool _pendingRebootNotice;
    private string? _lastTerminalRunId;
    private long _inventoryVersion;
    private bool _initializing = true;
    private bool _showTransferResult;
    private static bool IsDriverTransferActive
        => DriverTransferService.CurrentSnapshot is { IsActive: true } or { StillRunningInBackground: true };
    private bool IsBusyWithTransfer => _busyWithDownload || IsDriverTransferActive;
    private Panel _headerPanel = new();
    private Card _biosCard = null!;
    private Card _driversCard = null!;
    private Panel _biosTitle = new();
    private Panel _driversTitle = new();
    private Panel _spacer = new();
    private CancellationTokenSource? _scanCancellation;
    // A package download outlives the window closing if it is not cancelled:
    // after Dispose the progress and MessageBox would address a dead form.
    private readonly CancellationTokenSource _downloadCancellation = new();
    private Task<IReadOnlyList<DriverComponent>>? _initialComponentsTask;
    private IReadOnlyList<DriverComponent> _components = [];
    private bool _initialListRendered;
    private string _idleUpdatesText = string.Empty;
    private Color _idleUpdatesColor;
    private readonly Dictionary<int, DriverRow> _driverRows = [];

    internal DriverManagerForm(Action<DriverManagerForm> scaleChanged, Task<IReadOnlyList<DriverComponent>>? initialComponentsTask = null)
    {
        Interlocked.Increment(ref _cacheGeneration);
        _scaleChanged = scaleChanged;
        _initialComponentsTask = initialComponentsTask;
        _background = AppTheme.Background;
        _foreground = AppTheme.Foreground;
        _muted = AppTheme.Muted;
        _card = AppTheme.Card;
        _cardBorder = AppTheme.Separator;
        _separator = AppTheme.Separator;
        Text = L.T("BIOS и обновления драйверов", "BIOS and Driver Updates", "BIOS 与驱动更新");
        StartPosition = FormStartPosition.CenterScreen;
        // The constants below are design points. WinForms scales the controls by the font and
        // leaves hand-placed distances alone, so at 225% the labels grew while the padding did
        // not; the control panel computes the same factor for itself.
        AutoScaleMode = AutoScaleMode.None;
        // The factor of the monitor the window is about to be centred on, read from the
        // monitor itself: the handle created here is placed by Windows, and under
        // per-monitor DPI its monitor is not necessarily the one the window ends up on.
        var screen = Screen.FromPoint(Cursor.Position);
        _scale = WindowDpi.ScaleOf(screen) ?? WindowDpi.ScaleOf(this);
        var workingArea = screen.WorkingArea;
        MinimumSize = new Size(
            Math.Min(Scale(Metrics.DriverMinWidth), workingArea.Width - Scale(Metrics.DriverAreaMargin)),
            Math.Min(Scale(Metrics.DriverMinHeight), workingArea.Height - Scale(Metrics.DriverAreaMargin)));
        Size = new Size(Scale(Metrics.DriverWidth), Scale(Metrics.DriverHeight));
        Opacity = 0;
        ShowIcon = false;
        KeyPreview = true;
        KeyDown += (_, eventArgs) =>
        {
            if (eventArgs.KeyCode != Keys.Escape || _busyWithDownload)
                return;

            eventArgs.Handled = true;
            Close();
        };
        Font = BaseFont;
        BackColor = _background;
        ForeColor = _foreground;
        // The control panel themes its frame the same way; the two windows stand
        // side by side, so a light title bar on one of them would show.
        WindowChrome.Apply(this);

        _headerPanel = CreateHeader();
        _biosTitle = CreateTitle("BIOS", PanelIcon.Chip, includeRefresh: true);
        _biosCard = CreateCard(_biosTitle, _biosTable);
        _driversTitle = CreateTitle(
            L.T("Драйверы и программы", "Drivers and Software", "驱动与软件"),
            PanelIcon.Package,
            includeRefresh: false);
        _driversCard = CreateCard(_driversTitle, _driversTable);
        _spacer = new Panel { Dock = DockStyle.Top, Height = Scale(Metrics.DriverCardGap), BackColor = _background };
        ConfigureFooter();

        _content.Dock = DockStyle.Fill;
        _content.AutoScroll = false;
        _content.BackColor = _background;
        _content.Padding = new Padding(
            Scale(Metrics.DriverContentPaddingX),
            Scale(Metrics.DriverContentPaddingTop),
            Scale(Metrics.DriverContentPaddingX),
            Scale(Metrics.DriverContentPaddingBottom));
        // Docked children are laid out from the last one added: this is bottom to top.
        _content.Controls.Add(_driversCard);
        _content.Controls.Add(_spacer);
        _content.Controls.Add(_biosCard);
        _content.Controls.Add(_headerPanel);

        _progress.Dock = DockStyle.Bottom;
        _progress.Height = Scale(Metrics.DriverProgressHeight);
        _progress.Style = ProgressBarStyle.Marquee;
        _progress.Visible = false;
        Controls.Add(_content);
        Controls.Add(_progress);
        Controls.Add(_footer);

        _refreshButton.Enabled = false;
        _refreshButton.Click += async (_, _) =>
        {
            _showTransferResult = false;
            await ScanAsync(force: true);
        };
        var initialTransfer = DriverTransferService.CurrentSnapshot;
        _inventoryVersion = initialTransfer.RestoreVersion;
        _pendingRebootNotice = initialTransfer.RestartPending;
        if (!initialTransfer.IsActive && !initialTransfer.StillRunningInBackground)
            _lastTerminalRunId = initialTransfer.RunId;
        DriverTransferService.ActiveStateChanged += OnDriverTransferStateChanged;
        SyncDriverTransferState();
        Shown += (_, _) => BeginInvoke(async () => await InitializeAsync());
        FormClosed += (_, _) =>
        {
            DriverTransferService.ActiveStateChanged -= OnDriverTransferStateChanged;
            _scanCancellation?.Cancel();
            _downloadCancellation.Cancel();
            _toolTip.Dispose();
            ScheduleClosedCacheRelease();
        };
    }

    protected override void WndProc(ref Message message)
    {
        if (NativePopupMenu.TryHandleOwnerDrawMessage(ref message))
            return;
        base.WndProc(ref message);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            DriverTransferService.ActiveStateChanged -= OnDriverTransferStateChanged;
        base.Dispose(disposing);
    }

    /// <summary>Design points to physical pixels of the current monitor.</summary>
    private int Scale(int value) => (int)Math.Round(value * _scale);

    /// <summary>
    /// The window is on a monitor of another scale. There is no second layout - every control
    /// was built with the factor it opened with - so the window is rebuilt instead of being
    /// left at the size of the previous screen. A transfer or a download holds files and the
    /// cancellation token: closing the window would cancel it, so the rebuild waits until it
    /// has finished.
    /// </summary>
    protected override void OnDpiChanged(DpiChangedEventArgs eventArgs)
    {
        base.OnDpiChanged(eventArgs);
        if (!IsHandleCreated || !Visible)
            return;

        if (_busyWithDownload)
        {
            _scaleChangePending = true;
            return;
        }

        _scaleChanged(this);
    }

    private void RebuildWhenIdle()
    {
        if (!_scaleChangePending || IsDisposed)
            return;

        _scaleChangePending = false;
        _scaleChanged(this);
    }

    /// <summary>
    /// The device list is being built while the program is still starting, so by the time
    /// the window opens it is usually ready. Then the rows appear before the first
    /// showing of the window: it opens at the required height at once and does not grow
    /// a second after opening.
    /// </summary>
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        var initialTask = _initialComponentsTask;
        if (initialTask is not { IsCompletedSuccessfully: true }) return;
        _initialComponentsTask = null;
        if (!CanShowInitialInventory(_inventoryVersion, DriverTransferService.CurrentSnapshot))
            return;
        _components = initialTask.Result;
        RenderRows(_components, []);
        if (IsDriverTransferActive)
            SyncDriverTransferState();
        else
            SetCheckingLabel();
        Opacity = 1;
    }

    /// <summary>
    /// The page header of the control panel, so that both windows open with the same
    /// hierarchy: a title, then one line that says what the window is for.
    /// </summary>
    private Panel CreateHeader()
    {
        var title = L.T("BIOS и обновления драйверов", "BIOS and Driver Updates", "BIOS 与驱动更新");
        var titleSize = TextRenderer.MeasureText(title, TitleFont);
        var panel = new Panel
        {
            Dock = DockStyle.Top,
            BackColor = _background,
            Height = titleSize.Height + Scale(Metrics.DriverHeaderBottom)
        };
        panel.Controls.Add(new Label
        {
            Text = title,
            Font = TitleFont,
            AutoSize = false,
            Size = titleSize,
            Location = new Point(0, 0),
            ForeColor = _foreground,
            BackColor = _background
        });
        return panel;
    }

    /// <summary>
    /// A card of the driver window. It is the same component the control panel uses, with
    /// this window's wider inset and the colours captured when the window was created. The
    /// height is not automatic here: <see cref="FitWindowToRows"/> sizes the window to its
    /// content before it is shown, so the card has to report a height first.
    /// </summary>
    private Card CreateCard(Panel header, TableLayoutPanel table)
    {
        var card = new Card(
            new Padding(
                Scale(Metrics.DriverCardPaddingX),
                Scale(Metrics.DriverCardPaddingTop),
                Scale(Metrics.DriverCardPaddingX),
                Scale(Metrics.DriverCardPaddingBottom)),
            _card,
            _cardBorder)
        {
            Dock = DockStyle.Top,
            AutoSize = false,
            Margin = Padding.Empty
        };
        table.BackColor = _card;
        table.ForeColor = _foreground;
        // The card stacks its children by flow, so the header has to come first and neither
        // child may ask for docking the card does not honour. The margins go too: a docked
        // child sits on the card's inner edge, and the flow layout would add the default
        // three points on top of the inset.
        table.Dock = DockStyle.None;
        table.Margin = Padding.Empty;
        header.Dock = DockStyle.None;
        header.Margin = Padding.Empty;
        // The table must not size itself: an AutoSize table takes its width from its
        // contents, and a two-row BIOS table would then be half as wide as the card it
        // sits in. The card fits it to its inner width and CardHeight sets the height.
        table.AutoSize = false;
        card.Controls.Add(header);
        card.Controls.Add(table);
        return card;
    }

    private static void SizeCard(Card card, TableLayoutPanel table)
    {
        // The table is not AutoSize, so its height has to be set from the rows before the
        // card can stack it; the card then takes its own height from its children.
        table.Height = table.PreferredSize.Height;
        card.Arrange();
    }

    private Panel CreateTitle(string title, PanelIcon icon, bool includeRefresh)
    {
        var panel = new Panel
        {
            // The card stacks its children by flow and fits them to its inner width, so the
            // header takes part in that instead of asking for a dock the card does not honour.
            Dock = DockStyle.None,
            Height = Scale(Metrics.DriverTitleHeight),
            BackColor = _card
        };
        var iconSize = Scale(Metrics.DriverTitleIconSize);
        panel.Controls.Add(new PanelIconView(icon)
        {
            Size = new Size(iconSize, iconSize),
            Location = new Point(0, (panel.Height - iconSize) / 2),
            ForeColor = _muted,
            BackColor = _card
        });

        panel.Controls.Add(new Label
        {
            Text = title,
            Font = BoldFont,
            AutoSize = true,
            Location = new Point(Scale(Metrics.DriverTitleTextLeft), (panel.Height - BoldFont.Height) / 2),
            ForeColor = _foreground,
            BackColor = _card
        });
        if (!includeRefresh) return AddTransferButtons(panel);

        _updatesLabel.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _updatesLabel.Font = BoldFont;
        _updatesLabel.TextAlign = ContentAlignment.MiddleRight;
        _updatesLabel.Height = Scale(Metrics.DriverButtonHeight);
        _updatesLabel.ForeColor = _eco;
        _updatesLabel.AutoEllipsis = true;
        _updatesLabel.BackColor = _card;
        _refreshButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _refreshButton.Text = string.Empty;
        _refreshButton.Icon = PanelIcon.Restore;
        _refreshButton.Size = new Size(Scale(Metrics.DriverRefreshButtonWidth), Scale(Metrics.DriverButtonHeight));
        _toolTip.SetToolTip(_refreshButton, L.T("Обновить список", "Refresh list", "刷新列表"));
        panel.Controls.Add(_updatesLabel);
        panel.Controls.Add(_refreshButton);
        void Align()
        {
            _refreshButton.Location = new Point(
                panel.ClientSize.Width - _refreshButton.Width,
                (panel.ClientSize.Height - _refreshButton.Height) / 2);
            _updatesLabel.Width = Math.Max(0, _refreshButton.Left - Scale(Metrics.DriverUpdatesLabelLeft + Metrics.DriverUpdatesLabelGap));
            _updatesLabel.Location = new Point(
                _refreshButton.Left - _updatesLabel.Width - Scale(Metrics.DriverUpdatesLabelGap),
                (panel.ClientSize.Height - _updatesLabel.Height) / 2);
        }
        panel.Resize += (_, _) => Align();
        Align();
        return panel;
    }

    /// <summary>
    /// The driver transfer buttons live in the header of the «Drivers and
    /// Software» section: they relate to the whole list, not to a single row.
    /// </summary>
    private Panel AddTransferButtons(Panel panel)
    {
        // The labels are short: the section is already called «Drivers and Software»,
        // and the detail goes into the tooltip.
        var export = L.T("Копия", "Back up", "备份");
        var import = L.T("Восстановить", "Restore", "恢复");
        // The same width based on the longest label: a pair of buttons of different
        // sizes in the header looks sloppy, and the label length depends
        // on both the language and the interface scale.
        var size = new Size(
            Math.Max(TransferButtonWidth(export), TransferButtonWidth(import)),
            Scale(Metrics.DriverButtonHeight));
        ConfigureTransferButton(_exportButton, export, size,
            L.T("Сохранить сторонние драйверы в архив (.zip) или папку.",
                "Back up third-party drivers to a zip archive (.zip) or a folder.",
                "将第三方驱动程序备份为压缩包（.zip）或文件夹。"));
        ConfigureTransferButton(_importButton, import, size,
            L.T("Восстановить драйверы из архива (.zip), файла INF или папки.",
                "Restore drivers from an archive (.zip), an INF file, or a folder.",
                "从压缩包（.zip）、INF 文件或文件夹恢复驱动程序。"));
        var match = L.T("Точный подбор", "Match by serial", "精确匹配驱动更新");
        ConfigureTransferButton(_matchButton, match, new Size(TransferButtonWidth(match), size.Height),
            L.T("По серийному номеру с подтверждением", "Confirm before sending the serial number", "确认后仅发送一次序列号"));
        _matchButton.Click += async (_, _) =>
        {
            if (_scanCancellation is not null || IsBusyWithTransfer || _initializing)
                return;
            _showTransferResult = false;
            await ScanAsync(force: false, precise: true);
        };
        panel.Controls.Add(_matchButton);
        _exportButton.Click += (_, _) => ShowBackupTargetMenu();
        _importButton.Click += (_, _) => ShowRestoreSourceMenu();
        panel.Controls.Add(_exportButton);
        panel.Controls.Add(_importButton);
        void Align()
        {
            var top = Math.Max(0, (panel.ClientSize.Height - _importButton.Height) / 2);
            _importButton.Location = new Point(panel.ClientSize.Width - _importButton.Width, top);
            _exportButton.Location = new Point(
                _importButton.Left - _exportButton.Width - Scale(Metrics.DriverButtonGap), top);
            _matchButton.Location = new Point(_exportButton.Left - _matchButton.Width - Scale(Metrics.DriverButtonGap), top);
        }
        panel.Resize += (_, _) => Align();
        Align();
        return panel;
    }

    private int TransferButtonWidth(string text)
        => TextRenderer.MeasureText(text, BaseFont).Width + Scale(Metrics.DriverTransferButtonPadding);

    private void ConfigureTransferButton(FlatActionButton button, string text, Size size, string hint)
    {
        button.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        button.Text = text;
        button.Size = size;
        button.Margin = Padding.Empty;
        button.Padding = Padding.Empty;
        _toolTip.SetToolTip(button, hint);
    }

    private void OnDriverTransferStateChanged()
    {
        if (IsDisposed || !IsHandleCreated)
            return;

        try
        {
            BeginInvoke(() =>
            {
                if (!IsDisposed)
                    SyncDriverTransferState();
            });
        }
        catch (InvalidOperationException)
        {
        }
    }

    internal static bool ShouldReuseUpdateCheckCache(
        bool force,
        bool taskCompletedSuccessfully,
        long cachedRestoreVersion,
        long currentRestoreVersion)
        => !force && taskCompletedSuccessfully && cachedRestoreVersion == currentRestoreVersion;

    // A backup leaves installed versions untouched. Show the read-only rows while
    // it runs, but defer the online check until the transfer releases the window.
    internal static bool CanShowInitialInventory(long readVersion, DriverTransferSnapshot current)
        => CanApplyInventory(readVersion, current) ||
            (current.Operation == DriverTransferOperation.Backup && readVersion == current.RestoreVersion);

    internal static bool CanApplyInventory(long readVersion, DriverTransferSnapshot current)
        => !current.IsActive && !current.StillRunningInBackground && readVersion == current.RestoreVersion;

    internal static bool ShouldShowScanStatus(bool showingTransferResult, bool transferActive)
        => !showingTransferResult && !transferActive;

    private void SyncDriverTransferState(bool initialize = false)
    {
        if (IsDisposed || _busyWithDownload)
            return;

        var snapshot = DriverTransferService.CurrentSnapshot;
        _pendingRebootNotice = snapshot.RestartPending;
        if (snapshot.IsActive || snapshot.StillRunningInBackground)
            _showTransferResult = false;
        if (snapshot.StillRunningInBackground)
        {
            _transferActiveShown = true;
            _scanCancellation?.Cancel();
            SetDownloadInteractionEnabled(false);
            _progress.Style = ProgressBarStyle.Marquee;
            _progress.Visible = true;
            SetUpdatesStatus(DriverTransferService.FormatStatus(snapshot), _muted, isIdle: false);
            return;
        }

        if (snapshot.IsActive)
        {
            _transferActiveShown = true;
            _scanCancellation?.Cancel();
            SetDownloadInteractionEnabled(false);
            if (snapshot.Percent is { } percent)
            {
                _progress.Style = ProgressBarStyle.Continuous;
                _progress.Value = Math.Clamp(percent, _progress.Minimum, _progress.Maximum);
            }
            else
            {
                _progress.Style = ProgressBarStyle.Marquee;
            }
            _progress.Visible = true;
            SetUpdatesStatus(DriverTransferService.FormatStatus(snapshot), _eco, isIdle: false);
            return;
        }

        var hadShownActive = _transferActiveShown;
        if (hadShownActive)
        {
            _transferActiveShown = false;
            _progress.Visible = false;
            _progress.Style = ProgressBarStyle.Marquee;
            SetDownloadInteractionEnabled(true);
            if (_initializing || _scanCancellation is not null)
                _refreshButton.Enabled = false;
        }

        var newResult = snapshot.RunId is not null && snapshot.RunId != _lastTerminalRunId;
        if (newResult)
        {
            _lastTerminalRunId = snapshot.RunId;
            _showTransferResult = true;
            var status = DriverTransferService.FormatStatus(snapshot);
            if (_pendingRebootNotice && snapshot.LastResult?.RebootRequired != true)
                status += L.T(" · нужна перезагрузка", " · restart required", " · 需重启");
            SetUpdatesStatus(status, snapshot.LastCancelled ? _muted :
                snapshot.LastResult?.Succeeded == true ? _eco : _turbo, isIdle: false);
        }

        // A download can span several transfers. Only mark the inventory current
        // once its rows have actually been rebuilt for the latest restore.
        if (_initializing)
            return;
        // Several queued progress callbacks can all see the same terminal snapshot.
        if (_scanCancellation is { IsCancellationRequested: false } && _scanRestoreVersion == snapshot.RestoreVersion)
            return;
        var reload = !_initialListRendered || _inventoryVersion != snapshot.RestoreVersion;
        if (reload || (!_scanCompleted && (initialize || newResult || hadShownActive)))
            _ = ScanAsync(force: reload);
    }

    private void ShowBackupTargetMenu()
    {
        DriverTransferDialogs.ShowBackupTargetMenu(_exportButton, this, targetPath =>
            _ = StartTransferAsync(() => DriverTransferService.StartBackupAsync(targetPath)));
    }

    private void ShowRestoreSourceMenu()
    {
        DriverTransferDialogs.ShowRestoreSourceMenu(_importButton, this, sourcePath =>
            _ = StartTransferAsync(() => DriverTransferService.StartRestoreAsync(sourcePath)));
    }

    private async Task StartTransferAsync(Func<Task<DriverTransferResult>> start)
    {
        if (_busyWithDownload)
            return;

        try
        {
            var result = await start();
            if (IsDisposed)
                return;

            // Show cross-process busy message when no in-process transfer snapshot was created.
            if (!result.Succeeded && !result.IsInterim
                && !IsDriverTransferActive
                && !ReferenceEquals(DriverTransferService.CurrentSnapshot.LastResult, result))
            {
                _showTransferResult = true;
                SetUpdatesStatus(
                    result.Error ?? L.T("Не удалось перенести драйверы.",
                        "The drivers could not be transferred.", "无法传输驱动程序。"),
                    _turbo, isIdle: false);
            }
        }
        catch (OperationCanceledException)
        {
            // UAC cancellation is already reflected in DriverTransferService.CurrentSnapshot.
        }
        catch (Exception exception)
        {
            AppLog.Error("Driver transfer failed", exception);
            if (!IsDisposed && !IsDriverTransferActive)
            {
                _showTransferResult = true;
                SetUpdatesStatus(exception.Message, _turbo, isIdle: false);
            }
        }
    }

    private void SetScanStatus(string text, Color color, bool isIdle)
    {
        SetUpdatesStatus(text, color, isIdle, publish: ShouldShowScanStatus(_showTransferResult, IsDriverTransferActive));
    }

    private void SetUpdatesStatus(string text, Color color, bool isIdle, bool publish = true)
    {
        if (isIdle && _pendingRebootNotice)
        {
            text += L.T(" · нужна перезагрузка", " · restart required", " · 需重启");
            color = _turbo;
        }
        if (isIdle)
        {
            _idleUpdatesText = text;
            _idleUpdatesColor = color;
        }
        if (publish)
        {
            _updatesLabel.Text = text;
            _updatesLabel.ForeColor = color;
        }
    }

    private void RestoreIdleUpdatesStatus()
    {
        if (!IsDisposed && !_showTransferResult && !string.IsNullOrEmpty(_idleUpdatesText))
        {
            _updatesLabel.Text = _idleUpdatesText;
            _updatesLabel.ForeColor = _idleUpdatesColor;
        }
    }

    /// <summary>
    /// The footer of the control panel: a hairline above, the serial number on the left and
    /// the meaning of the three version colours on the right. The samples are a dot plus a
    /// caption instead of a filled block with white text, which is the badge language the
    /// status lines of the panel already use.
    /// </summary>
    private void ConfigureFooter()
    {
        _footer.Dock = DockStyle.Bottom;
        _footer.Height = Scale(Metrics.DriverFooterHeight);
        _footer.BackColor = _background;
        _footer.Paint += (_, paint) =>
        {
            using var pen = new Pen(_separator);
            paint.Graphics.DrawLine(pen, 0, 0, _footer.Width, 0);
        };

        _serialLabel.Text = L.T("Серийный номер", "Serial", "序列号");
        _serialLabel.Font = LegendBoldFont;
        _serialLabel.AutoSize = false;
        _serialLabel.Size = new Size(
            TextRenderer.MeasureText(_serialLabel.Text, LegendBoldFont).Width,
            Scale(Metrics.DriverFooterItemHeight));
        _serialLabel.TextAlign = ContentAlignment.MiddleLeft;
        _serialLabel.ForeColor = _muted;
        _serialLabel.BackColor = _background;
        _footer.Controls.Add(_serialLabel);

        // A read-only TextBox keeps the serial number selectable and copyable, which a label
        // would not be; without a border it reads as plain text. It stays out of the tab order
        // so that opening the window does not focus it and select the whole value.
        _serialNumber.Text = "...";
        _serialNumber.ReadOnly = true;
        _serialNumber.TabStop = false;
        _serialNumber.BorderStyle = BorderStyle.None;
        _serialNumber.BackColor = _background;
        _serialNumber.ForeColor = _foreground;
        _serialNumber.Font = LegendFont;
        _serialNumber.Size = new Size(
            Scale(Metrics.DriverSerialWidth), LegendFont.Height + Scale(Metrics.DriverSerialExtraHeight));
        _footer.Controls.Add(_serialNumber);

        _legendSamples.Add(LegendSample(
            L.T("Версия не определена", "Can't check local version", "无法检测本地版本"), _muted));
        // The dot for "updated" is the accent green, matching checked rows whose local
        // version is current; unchecked or failed-check rows stay neutral foreground.
        _legendSamples.Add(LegendSample(L.T("Актуально", "Updated", "已更新"), _eco));
        _legendSamples.Add(LegendSample(
            L.T("Доступно обновление", "Update Available", "有可用更新"), _turbo));
        foreach (var sample in _legendSamples)
            _footer.Controls.Add(sample);

        void Align()
        {
            var middle = (_footer.ClientSize.Height - Scale(Metrics.DriverFooterItemHeight)) / 2;
            _serialLabel.Location = new Point(Scale(Metrics.DriverFooterPaddingX), middle);
            _serialNumber.Location = new Point(
                _serialLabel.Right + Scale(Metrics.DriverSerialGap),
                (_footer.ClientSize.Height - _serialNumber.Height) / 2);
            var right = _footer.ClientSize.Width - Scale(Metrics.DriverFooterPaddingX);
            foreach (var sample in Enumerable.Reverse(_legendSamples))
            {
                right -= sample.Width;
                sample.Location = new Point(right, middle);
                right -= Scale(Metrics.DriverLegendGap);
            }
        }

        _footer.Resize += (_, _) => Align();
        Align();
    }

    private Label LegendSample(string text, Color color)
    {
        var label = new Label
        {
            Text = text,
            Font = LegendFont,
            AutoSize = false,
            Size = new Size(
                TextRenderer.MeasureText(text, LegendFont).Width + Scale(Metrics.DriverLegendDotGutter),
                Scale(Metrics.DriverFooterItemHeight)),
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = _foreground,
            BackColor = _background,
            Padding = new Padding(Scale(Metrics.DriverLegendTextLeft), 0, 0, 0)
        };
        label.Paint += (_, paint) =>
        {
            paint.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var brush = new SolidBrush(color);
            var size = Scale(Metrics.DriverLegendDotSize);
            paint.Graphics.FillEllipse(brush, 0, (label.Height - size) / 2, size, size);
        };
        return label;
    }

    private async Task<string?> ConfirmSerialAsync(DriverUpdateService.SerialChallenge challenge, CancellationToken token)
    {
        using var loading = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var dialog = new Form
        {
            Text = _matchButton.Text, ShowInTaskbar = false, StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
            AutoScaleMode = AutoScaleMode.None, Font = BaseFont, BackColor = _background, ForeColor = _foreground
        };
        var gap = Scale(Metrics.SerialDialogGap);
        var width = Scale(Metrics.SerialDialogWidth);
        var inner = width - gap * 2;
        var note = new Label
        {
            Text = L.T(
                "Введите код с картинки. При нажатии кнопки серийный номер будет отправлен в HONOR в Китае один раз для подбора драйверов и BIOS. Разрешение не сохраняется.",
                "Enter the code shown. Sending shares your serial number once with HONOR in China to match drivers and BIOS. Permission is not saved.",
                "请输入图片验证码。点击发送后，设备序列号将仅发送一次至荣耀中国官网，用于匹配驱动和 BIOS。不会保存授权。"),
            Location = new Point(gap, gap), MaximumSize = new Size(inner, 0), AutoSize = true
        };
        dialog.Controls.Add(note);
        note.Size = note.GetPreferredSize(new Size(inner, 0));
        var box = new PictureBox
        {
            SizeMode = PictureBoxSizeMode.Zoom, Location = new Point(gap, note.Bottom + gap),
            Size = new Size(Scale(Metrics.SerialPictureWidth), Scale(Metrics.SerialPictureHeight))
        };
        var code = new TextBox
        {
            MaxLength = 12, BackColor = AppTheme.Surface, ForeColor = _foreground, TabIndex = 0,
            Width = inner - box.Width - gap, AccessibleName = L.T("Код", "Verification code", "验证码")
        };
        code.Location = new Point(box.Right + gap, box.Top + (box.Height - code.Height) / 2);
        var buttonSize = new Size((inner - gap) / 2, Scale(Metrics.DriverButtonHeight));
        var cancel = new FlatActionButton
        {
            Text = L.T("Отмена", "Cancel", "取消"), DialogResult = DialogResult.Cancel,
            Size = buttonSize, Location = new Point(gap, box.Bottom + gap)
        };
        var send = new FlatActionButton
        {
            Text = L.T("Отправить один раз", "Send once", "仅发送一次"), DialogResult = DialogResult.OK,
            Variant = ActionButtonVariant.Primary, Enabled = false,
            Size = buttonSize, Location = new Point(cancel.Right + gap, cancel.Top)
        };
        code.Enabled = false;
        var pending = new Label
        {
            Bounds = box.Bounds, TextAlign = ContentAlignment.MiddleCenter,
            Text = L.T("Загрузка…", "Loading code…", "正在获取验证码…")
        };
        code.TextChanged += (_, _) => send.Enabled = code.Enabled && !string.IsNullOrWhiteSpace(code.Text);
        dialog.Controls.Add(pending);
        dialog.Controls.AddRange([box, code, cancel, send]);
        dialog.ClientSize = new Size(width, send.Bottom + gap);
        dialog.CancelButton = cancel;
        async Task LoadCodeAsync()
        {
            try
            {
                await challenge.LoadAsync(loading.Token);
                loading.Token.ThrowIfCancellationRequested();
                using var stream = new MemoryStream(challenge.Picture);
                using var image = Image.FromStream(stream);
                box.Image = new Bitmap(image);
                pending.Visible = false;
                code.Enabled = true;
                code.Focus();
            }
            catch (OperationCanceledException) when (loading.IsCancellationRequested) { }
            catch
            {
                if (!loading.IsCancellationRequested)
                    dialog.DialogResult = DialogResult.Abort;
                throw;
            }
        }

        Task load = Task.CompletedTask;
        dialog.Shown += (_, _) => load = LoadCodeAsync();
        using var registration = token.Register(() => dialog.DialogResult = DialogResult.Cancel, useSynchronizationContext: true);
        try
        {
            var result = dialog.ShowDialog(this);
            return result == DialogResult.OK && send.Enabled ? code.Text.Trim() : null;
        }
        finally
        {
            loading.Cancel();
            try { await load; }
            finally { box.Image?.Dispose(); }
        }
    }

    private async Task ScanAsync(bool force, bool precise = false)
    {
        if (IsBusyWithTransfer)
            return;

        var attemptRestoreVersion = DriverTransferService.RestoreCompletionVersion;
        if (precise && _inventoryVersion != attemptRestoreVersion)
            return;
        force |= _inventoryVersion != attemptRestoreVersion;
        _scanCancellation?.Cancel();
        var scanCts = new CancellationTokenSource();
        _scanCancellation = scanCts;
        _scanRestoreVersion = attemptRestoreVersion;
        if (!precise) _scanCompleted = false;
        var cancellation = scanCts.Token;
        var previousStatus = _updatesLabel.Text;
        var previousColor = _updatesLabel.ForeColor;
        SetBusy(true);
        SetScanStatus(L.T("Проверка…", "Checking…", "正在检查…"), _eco, isIdle: false);
        Task<UpdateCheck>? attempted = null;
        try
        {
            if (force)
            {
                var freshComponents = await _service.BuildDeviceListAsync(cancellation);
                cancellation.ThrowIfCancellationRequested();
                if (IsDisposed || _busyWithDownload ||
                    !CanApplyInventory(attemptRestoreVersion, DriverTransferService.CurrentSnapshot))
                    return;
                _components = freshComponents;
                RenderRows(_components, []);
                _inventoryVersion = attemptRestoreVersion;
            }

            UpdateCheck check;
            if (precise)
            {
                using var challenge = new DriverUpdateService.SerialChallenge();
                var answer = await ConfirmSerialAsync(challenge, cancellation);
                cancellation.ThrowIfCancellationRequested();
                if (IsDisposed || IsBusyWithTransfer || !CanApplyInventory(attemptRestoreVersion, DriverTransferService.CurrentSnapshot))
                    return;
                if (answer is null)
                {
                    SetScanStatus(previousStatus, previousColor, isIdle: false);
                    return;
                }
                SetScanStatus(L.T("Проверка кода…", "Verifying code…", "正在验证序列号和验证码…"), _eco, isIdle: false);
                var family = await challenge.SubmitAsync(_serialNumber.Text.Trim(), answer, cancellation);
                cancellation.ThrowIfCancellationRequested();
                if (IsDisposed || IsBusyWithTransfer || !CanApplyInventory(attemptRestoreVersion, DriverTransferService.CurrentSnapshot))
                    return;
                if (family is null)
                {
                    AppLog.Info($"HONOR serial match: HTTP {challenge.HttpStatus}, result={challenge.Failure}");
                    var message = challenge.Failure switch
                    {
                        DriverUpdateService.SerialFailure.Verification => L.T("Код неверен или устарел", "Code incorrect or expired", "验证码错误或已过期，请重新获取"),
                        DriverUpdateService.SerialFailure.Rejected => L.T("Запрос отклонён HONOR", "HONOR rejected the request", "荣耀官网拒绝了查询请求"),
                        DriverUpdateService.SerialFailure.NoProduct => L.T("Модель не найдена", "No product found for this serial", "官网未查到该序列号对应的产品"),
                        DriverUpdateService.SerialFailure.MultipleFamilies => L.T("Найдено несколько серий", "Multiple product families found", "官网返回多个产品系列，已保留原列表"),
                        DriverUpdateService.SerialFailure.InvalidProduct => L.T("Неизвестный код модели", "Unrecognized product ID", "无法识别官网返回的产品编号"),
                        _ => L.T("Неверный ответ HONOR", "Unexpected HONOR response", "荣耀官网返回的数据格式异常")
                    };
                    SetScanStatus(message, _turbo, isIdle: true);
                    return;
                }
                SetScanStatus(L.T("Проверка модели…", "Verifying configuration…", "正在核对具体配置…"), _eco, isIdle: false);
                check = await Task.Run(async () =>
                {
                    var match = await DriverUpdateService.ResolveFamilyAsync(family, cancellation);
                    if (match is null)
                        throw new InvalidDataException();
                    // Do not carry packages discovered by a previous anonymous catalog into the new family.
                    var inventory = await _service.BuildDeviceListAsync(cancellation);
                    var drivers = await _service.CheckAsync(inventory, cancellation, match);
                    if (drivers.SupportStatus is not (DriverSupportStatus.Matched or DriverSupportStatus.Incomplete) || drivers.CatalogName is null)
                        throw new InvalidDataException();
                    return new UpdateCheck(drivers, null);
                }, cancellation);
            }
            else
            {
                attempted = GetUpdateCheckTask(force, _components, cancellation, attemptRestoreVersion);
                check = await attempted.WaitAsync(cancellation);
            }
            cancellation.ThrowIfCancellationRequested();
            if (IsDisposed || IsBusyWithTransfer)
                return;
            if (attemptRestoreVersion != DriverTransferService.RestoreCompletionVersion)
            {
                ClearUpdateCheckCache(attempted);
                return;
            }
            var result = check.Drivers;
            var allAnswered = result.AnsweredComponentIds is null
                || DriverUpdateService.AreAllComponentsAnswered(result.Components, result.AnsweredComponentIds);
            var uiStatus = DriverUpdateService.ClassifyUiStatus(result, allAnswered);
            if (uiStatus is DriverCheckUiStatus.ServerNoResponse or DriverCheckUiStatus.PlatformRejected
                or DriverCheckUiStatus.ModelNotMatched
                or DriverCheckUiStatus.ModelAmbiguous)
            {
                ClearUpdateCheckCache(attempted);
                ResetRowsToUnchecked();
                SetScanStatus(
                    uiStatus switch
                    {
                        DriverCheckUiStatus.PlatformRejected => L.T(
                            "Сервер HONOR отклонил запрос", "HONOR rejected the update request", "荣耀更新平台拒绝了查询请求"),
                        DriverCheckUiStatus.ModelNotMatched => L.T(
                            "Модель не найдена в каталоге HONOR",
                            "This model was not matched in the HONOR catalog",
                            "暂未在荣耀目录中匹配到当前机型"),
                        DriverCheckUiStatus.ModelAmbiguous => L.T(
                            "Найдено несколько похожих моделей в каталоге HONOR, подбор пропущен",
                            "Multiple matching models found in the HONOR catalog, match skipped",
                            "荣耀目录存在多个候选配置，已跳过自动匹配"),
                        _ => L.T(
                            "Сервер HONOR не ответил, попробуйте позже",
                            "HONOR server did not respond, try again later",
                            "荣耀服务器无响应，请稍后重试")
                    },
                    _turbo, isIdle: true);
                return;
            }
            var fullyChecked = uiStatus == DriverCheckUiStatus.FullyChecked;
            if (!fullyChecked)
                ClearUpdateCheckCache(attempted);

            var componentsChanged = HaveComponentIdsChanged(_components, result.Components);
            _components = result.Components;
            if (componentsChanged)
                RenderRows(_components, result.Updates, fullyChecked, result.AnsweredComponentIds);
            else
                ApplyUpdates(result.Updates, fullyChecked, result.AnsweredComponentIds);

            ShowCatalogMatch(result);
            var count = result.Updates.Count(update => update.IsUpdate
                && _driverRows.ContainsKey(update.Component.Id));
            SetScanStatus(ScanSummary(result, uiStatus, count), fullyChecked && count == 0 ? _eco : _turbo, isIdle: true);
            _scanCompleted = true;
        }
        catch (OperationCanceledException) when (!precise || cancellation.IsCancellationRequested)
        {
            ClearUpdateCheckCache(attempted);
            if (!IsDisposed && !IsBusyWithTransfer && ReferenceEquals(_scanCancellation, scanCts))
                RestoreIdleUpdatesStatus();
        }
        catch (Exception exception)
        {
            if (precise)
            {
                // Never propagate the serial response or challenge URL into diagnostics.
                if (!IsDisposed && !IsBusyWithTransfer && !cancellation.IsCancellationRequested &&
                    ReferenceEquals(_scanCancellation, scanCts) && attemptRestoreVersion == DriverTransferService.RestoreCompletionVersion)
                {
                    var text = exception is HttpRequestException or OperationCanceledException
                        ? L.T("Ошибка связи. Список сохранён", "Connection failed. Previous list kept", "连接失败，已保留原列表")
                        : L.T("Подбор не удался. Список сохранён", "No verified match. Previous list kept", "精确匹配未成功，已保留原列表");
                    SetScanStatus(text, _turbo, isIdle: true);
                }
                return;
            }
            AppLog.Error("Driver update check failed", exception);
            ClearUpdateCheckCache(attempted);
            if (IsDisposed || IsBusyWithTransfer || cancellation.IsCancellationRequested ||
                attemptRestoreVersion != DriverTransferService.RestoreCompletionVersion)
                return;
            ResetRowsToUnchecked();
            if (_inventoryVersion != attemptRestoreVersion)
            {
                var warning = L.T("Не удалось обновить список драйверов. Повторите проверку.",
                    "Could not refresh installed drivers. Try refreshing again.",
                    "无法刷新已安装的驱动列表，请重试。");
                SetScanStatus(warning, _turbo, isIdle: true);
                if (_showTransferResult)
                    MessageBox.Show(this, warning, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            SetScanStatus(L.T("Ошибка проверки", "Check failed", "检查失败"), _turbo, isIdle: true);
        }
        finally
        {
            if (ReferenceEquals(_scanCancellation, scanCts))
            {
                _scanCancellation = null;
                if (!IsBusyWithTransfer && !IsDisposed)
                    SetBusy(false);
            }
            if (precise)
                scanCts.Dispose();
        }
    }

    // Catalog identification and package availability are independent outcomes.
    internal static string ScanSummary(DriverCheckResult result, DriverCheckUiStatus status, int count)
    {
        var mode = result.SerialMatched
            ? L.T("Модель подтверждена по номеру", "Serial match confirmed", "精确匹配成功")
            : L.T("Обычная проверка", "Standard check", "普通检查");
        var found = count == 0 && status == DriverCheckUiStatus.FullyChecked
            ? L.T("Нет обновлений", "No updates", "暂无更新")
            : L.T($"Обновлений найдено: {count}", $"Updates found: {count}", $"检出 {count} 项更新");
        var reason = result switch
        {
            { BiosBlocked: true } => L.T("BIOS пропущен", "BIOS skipped", "无法确认 BIOS 兼容性，已跳过"),
            { PlatformStatus: DriverPlatformStatus.Rejected } => L.T("Запрос отклонён", "Platform rejected request", "更新平台拒绝查询"),
            { PlatformStatus: DriverPlatformStatus.Failed } => L.T("Ошибка запроса", "Platform unavailable", "更新平台请求失败"),
            { SupportStatus: DriverSupportStatus.NoCatalogMatch } => L.T("Модель не найдена", "No catalog match", "目录未匹配当前机型"),
            { SupportStatus: DriverSupportStatus.AmbiguousMatch } => L.T("Несколько моделей", "Multiple catalog matches", "目录存在多个候选配置"),
            { SupportStatus: DriverSupportStatus.Failed } => L.T("Каталог недоступен", "Catalog unavailable", "官网目录查询失败"),
            { DownloadCheckIncomplete: true } => L.T("Часть ссылок не проверена", "Some download links unverified", "部分下载链接未确认"),
            _ when status != DriverCheckUiStatus.FullyChecked => L.T("Часть данных не проверена", "Some items unverified", "部分项目未确认"),
            _ => ""
        };
        return reason.Length == 0 ? $"{mode} · {found}" : $"{mode} · {found} · {reason}";
    }

    internal static bool HaveComponentIdsChanged(
        IReadOnlyList<DriverComponent> current,
        IReadOnlyList<DriverComponent> updated)
    {
        if (current.Count != updated.Count)
            return true;

        for (var index = 0; index < current.Count; index++)
        {
            if (current[index].Id != updated[index].Id)
                return true;
        }

        return false;
    }

    private async Task InitializeAsync()
    {
        _ = LoadSerialNumberAsync();
        if (!_initialListRendered)
        {
            // While the list is not assembled yet the window stays invisible: otherwise the user
            // sees an empty window that grows in height a second later.
            // The wait is limited in time so that the window does not disappear entirely
            // if the device inventory takes too long.
            var loading = LoadInitialListAsync();
            try { await loading.WaitAsync(InitialListTimeout); }
            catch (TimeoutException) { }
            catch (Exception exception) { AppLog.Error("Initial driver list failed", exception); }
            if (IsDisposed) return;
            Opacity = 1;
            try { await loading; }
            catch { /* the reason is already written to the log */ }
        }
        _initializing = false;
        if (!IsDisposed)
            SyncDriverTransferState(initialize: true);
    }

    private Task<UpdateCheck> GetUpdateCheckTask(
        bool force,
        IReadOnlyList<DriverComponent> components,
        CancellationToken cancellationToken,
        long restoreVersion)
    {
        lock (UpdateCheckLock)
        {
            // Only reuse a completed check that belongs to the current restore generation.
            if (ShouldReuseUpdateCheckCache(
                    force,
                    _firstUpdateCheckTask is { IsCompletedSuccessfully: true },
                    _cachedRestoreVersion,
                    restoreVersion)
                && _firstUpdateCheckTask is { } cached)
            {
                return cached;
            }

            _cachedRestoreVersion = restoreVersion;
            _firstUpdateCheckTask = RunUpdateCheckAsync(components, cancellationToken);
            return _firstUpdateCheckTask;
        }
    }

    private static void ScheduleClosedCacheRelease()
    {
        var generation = Interlocked.Increment(ref _cacheGeneration);
        _ = Task.Run(async () =>
        {
            await Task.Delay(ClosedCacheRetentionMilliseconds).ConfigureAwait(false);
            if (Volatile.Read(ref _cacheGeneration) != generation)
                return;

            lock (UpdateCheckLock)
            {
                if (Volatile.Read(ref _cacheGeneration) == generation)
                    _firstUpdateCheckTask = null;
            }
        });
    }

    /// <summary>
    /// Drops the cached check only if it is still the one this scan started: an older
    /// scan finishing late must not remove the task a newer scan is waiting for.
    /// </summary>
    private static void ClearUpdateCheckCache(Task<UpdateCheck>? attempted)
    {
        lock (UpdateCheckLock)
        {
            if (ReferenceEquals(_firstUpdateCheckTask, attempted))
                _firstUpdateCheckTask = null;
        }
    }

    private async Task<UpdateCheck> RunUpdateCheckAsync(
        IReadOnlyList<DriverComponent> components,
        CancellationToken cancellationToken)
    {
        var driverTask = Task.Run(() => _service.CheckAsync(components, cancellationToken), cancellationToken);
        var ticket = ApplicationUpdateWatcher.BeginCheck();
        var applicationTask = Task.Run(() => _applicationUpdateService.CheckAsync(cancellationToken), cancellationToken);
        ApplicationUpdateCheck? application = null;
        try { application = await applicationTask; }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Observe the sibling task before leaving so a non-cancellation fault cannot
            // surface later as an UnobservedTaskException.
            try { await driverTask; }
            catch (OperationCanceledException) { }
            catch (Exception driverException)
            {
                AppLog.Error("Driver update check failed after cancellation", driverException);
            }
            throw;
        }
        catch (ApplicationUpdateRateLimitException)
        {
            // The window's own label reports the driver side; the program row keeps its state.
            AppLog.Info("Application update check hit the GitHub rate limit");
        }
        catch (Exception exception) { AppLog.Error("Application update check failed", exception); }
        // A check that failed says nothing about the presence of an update, so
        // only a successful one turns the dot on the tray icon off or on.
        if (application is not null)
            ApplicationUpdateWatcher.Publish(ticket, application.Update);
        return new UpdateCheck(await driverTask, application);
    }

    private async Task LoadInitialListAsync()
    {
        var initialTask = Interlocked.Exchange(ref _initialComponentsTask, null);
        var readVersion = _inventoryVersion;
        IReadOnlyList<DriverComponent> components;
        try
        {
            components = initialTask is null
                ? await _service.BuildDeviceListAsync()
                : await initialTask;
        }
        catch (Exception exception)
        {
            if (IsDisposed)
                return;
            AppLog.Error("Initial driver device inventory failed; retrying", exception);
            components = await _service.BuildDeviceListAsync();
        }
        if (IsDisposed || !CanShowInitialInventory(readVersion, DriverTransferService.CurrentSnapshot))
            return;
        _components = components;
        RenderRows(_components, []);
        if (IsDriverTransferActive)
            SyncDriverTransferState();
        else
            SetCheckingLabel();
    }

    private void SetCheckingLabel()
    {
        if (!ShouldShowScanStatus(_showTransferResult, IsDriverTransferActive))
            return;
        _updatesLabel.Text = L.T("Проверка…", "Checking…", "正在检查…");
        _updatesLabel.ForeColor = _eco;
    }

    private async Task LoadSerialNumberAsync()
    {
        try
        {
            var serialNumber = await Task.Run(ReadSerialNumber);
            if (!IsDisposed)
            {
                _serialNumber.Text = serialNumber;
                _matchButton.Visible = DriverUpdateService.CanMatchSerial(serialNumber.Trim());
                _matchButton.Enabled = _scanCancellation is null && !IsBusyWithTransfer;
            }
        }
        catch (Exception exception)
        {
            AppLog.Error("BIOS serial number lookup failed", exception);
            if (!IsDisposed)
                _serialNumber.Text = "—";
        }
    }

    private void RenderRows(
        IReadOnlyList<DriverComponent> components,
        IReadOnlyList<DriverUpdate> updates,
        bool checkedOnline = false,
        IReadOnlySet<int>? answeredIds = null)
    {
        SuspendLayout();
        try
        {
            ClearTable(_biosTable);
            ClearTable(_driversTable);
            AddHeaderRow(_biosTable);
            AddHeaderRow(_driversTable);
            _driverRows.Clear();
            var updatesById = updates.GroupBy(update => update.Component.Id)
                .ToDictionary(group => group.Key, group => group.First());
            var bios = components.FirstOrDefault(component => component.Id == 23);
            if (bios is not null)
                AddRow(_biosTable, bios, updatesById.GetValueOrDefault(23),
                    answeredIds?.Contains(23) ?? checkedOnline);
            else
                AddEmptyRow(_biosTable, L.T(
                    "BIOS не найден в списке устройств.",
                    "No BIOS entry was found in the device list.",
                    "设备清单中未找到 BIOS 条目。"));
            foreach (var component in components
                         .Where(c => c.Id > 0 && c.Id != 23 && c.Id is not 87 and not 88)
                         .OrderBy(Category).ThenBy(c => c.DisplayName))
                AddRow(_driversTable, component, updatesById.GetValueOrDefault(component.Id),
                    answeredIds?.Contains(component.Id) ?? checkedOnline);
            ShowCatalogMatch(null);
            if (IsBusyWithTransfer)
                SetDownloadInteractionEnabled(false);
            _initialListRendered = true;
            FitWindowToRows();
        }
        finally { ResumeLayout(true); }
    }

    /// <summary>
    /// The captions of the columns, in the muted caption font and with the same hairline
    /// under them as under a data row. Without them the first row had to be read to find
    /// out what the third column meant, and the BIOS card - a single data row - looked
    /// like a stray line of text rather than a table.
    /// </summary>
    private void AddHeaderRow(TableLayoutPanel table)
    {
        var row = table.RowCount++;
        table.RowStyles.Add(new RowStyle(
            SizeType.Absolute,
            Math.Max(Scale(Metrics.DriverHeaderRowHeight), LegendBoldFont.Height + Scale(Metrics.DriverHeaderRowExtra))));
        table.Controls.Add(HeaderCell(L.T("Категория", "Category", "类别")), 0, row);
        table.Controls.Add(HeaderCell(L.T("Устройство", "Device", "设备")), 1, row);
        table.Controls.Add(HeaderCell(L.T("Дата", "Date", "日期")), 2, row);
        table.Controls.Add(HeaderCell(L.T("Версия", "Version", "版本")), 4, row);
    }

    private Label HeaderCell(string text)
    {
        var cell = new Label
        {
            Text = text,
            Dock = DockStyle.Fill,
            AutoEllipsis = true,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = LegendBoldFont,
            ForeColor = _muted,
            Padding = new Padding(
                Scale(Metrics.DriverCellPaddingLeft),
                Scale(Metrics.DriverCellPaddingTop),
                Scale(Metrics.DriverCellPaddingRight),
                Scale(Metrics.DriverCellPaddingBottom)),
            Margin = Padding.Empty
        };
        AddRowSeparator(cell);
        return cell;
    }

    /// <summary>
    /// What a card shows when it has no rows. An empty card with a border and a title
    /// reads as a table that failed to load; the line says that there is nothing to show.
    /// </summary>
    private void AddEmptyRow(TableLayoutPanel table, string text)
    {
        var row = table.RowCount++;
        table.RowStyles.Add(new RowStyle(
            SizeType.Absolute,
            Math.Max(Scale(Metrics.DriverRowHeight), Font.Height + Scale(Metrics.DriverRowExtra))));
        var label = new Label
        {
            Text = text,
            Dock = DockStyle.Fill,
            AutoEllipsis = true,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = LegendFont,
            ForeColor = _muted,
            Padding = new Padding(
                Scale(Metrics.DriverCellPaddingLeft),
                Scale(Metrics.DriverCellPaddingTop),
                Scale(Metrics.DriverCellPaddingRight),
                Scale(Metrics.DriverCellPaddingBottom)),
            Margin = Padding.Empty
        };
        table.Controls.Add(label, 0, row);
        table.SetColumnSpan(label, 5);
    }

    private void AddRow(TableLayoutPanel table, DriverComponent component, DriverUpdate? update, bool checkedOnline)
    {        var row = table.RowCount++;
        table.RowStyles.Add(new RowStyle(
            SizeType.Absolute,
            Math.Max(Scale(Metrics.DriverRowHeight), Font.Height + Scale(Metrics.DriverRowExtra))));
        table.Controls.Add(Cell(Category(component)), 0, row);
        // The row title is taken only from local data about the device:
        // after the update check it does not change, so the list remains
        // the very same, and the check only complements the rows with version state.
        var title = Cell(RowTitle(component));
        var date = Cell(FormatDate(update?.ReleaseDate));
        table.Controls.Add(title, 1, row);
        table.Controls.Add(date, 2, row);
        // The version cell is the one place a link stands in for data, and the colour is the
        // state key the legend at the bottom of the window explains: grey when the local
        // version could not be read, green when verified up to date, red when HONOR has a
        // newer one, and neutral foreground before a check completes or after a check fails.
        var version = new FlatActionButton
        {
            Text = DisplayVersion(update, component),
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(
                Scale(Metrics.DriverVersionCellPaddingLeft),
                Scale(Metrics.DriverCellPaddingTop),
                Scale(Metrics.DriverCellPaddingRight),
                Scale(Metrics.DriverCellPaddingBottom)),
            BackColor = _card,
            Variant = ActionButtonVariant.Link,
            LinkColor = RowStateColour(component, update, checkedOnline || update is not null),
            Cursor = update is null ? Cursors.Default : Cursors.Hand,
            Underline = update is null ? LinkUnderline.Never : LinkUnderline.Always
        };
        // A link paints its whole surface and, unlike a Label, does not raise Paint, so the
        // hairline under the row is drawn by the cell that holds it. The link would paint
        // over the last pixel row of that cell, hence the one pixel of padding below it.
        var versionCell = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = _card,
            Margin = Padding.Empty,
            Padding = new Padding(0, 0, 0, 1)
        };
        AddRowSeparator(versionCell);
        versionCell.Controls.Add(version);
        version.Tag = update;
        if (update is not null)
            _toolTip.SetToolTip(version, L.T(
                $"Нажмите, чтобы скачать драйвер версии {update.Version}.",
                $"Click to download driver version {update.Version}.",
                $"点击下载 {update.Version} 版驱动程序。"));
        version.Click += async (_, _) =>
        {
            if (version.Tag is DriverUpdate driverUpdate)
                await DownloadDriverAsync(driverUpdate, version);
        };
        table.Controls.Add(versionCell, 4, row);
        _driverRows[component.Id] = new DriverRow(component, date, version);
    }

    /// <summary>
    /// Single source of truth for version-cell colouring: grey when the installed version
    /// could not be read, neutral before a check finishes or after it fails, red when HONOR
    /// offers a newer package, and green once verified up to date.
    /// </summary>
    private Color RowStateColour(DriverComponent component, DriverUpdate? update, bool checkedOnline)
        => component.CurrentVersion == "0"
            ? _muted
            : update?.IsUpdate == true
                ? _turbo
                : checkedOnline ? _eco : _foreground;

    private void ShowCatalogMatch(DriverCheckResult? result)
    {
        var local = _components.FirstOrDefault(component => component.Id == 23)?.CurrentVersion;
        var caption = L.T("BIOS и обновления драйверов", "BIOS and Driver Updates", "BIOS 与驱动更新");
        var catalog = string.IsNullOrWhiteSpace(result?.CatalogName) ? "" :
            result.SerialMatched ? L.T("   По серийному номеру · ", "   Serial match · ", "   精确匹配 · ") + result.CatalogName :
            L.T("   Каталог HONOR · ", "   HONOR catalog · ", "   荣耀目录 · ") + result.CatalogName;
        Text = $"{caption}: {ReadModel()} {local}{catalog}";
        var status = result?.PlatformStatus switch
        {
            DriverPlatformStatus.Rejected => L.T("Запрос отклонён", "Platform rejected request", "更新平台拒绝查询"),
            DriverPlatformStatus.Failed => L.T("Ошибка запроса", "Platform request failed", "更新平台请求失败"),
            _ => ""
        };
        _toolTip.SetToolTip(_updatesLabel, (status + catalog).Trim());
        if (result?.BiosBlocked == true && _driverRows.TryGetValue(23, out var row))
        {
            row.Date.Text = L.T("Не проверено", "Unverified", "机型未确认");
            _toolTip.SetToolTip(row.Version, L.T("Совместимость BIOS не подтверждена",
                "BIOS compatibility could not be confirmed", "无法确认 BIOS 与本机兼容，已跳过下载") + catalog);
        }
    }

    private void ResetRowsToUnchecked()
    {
        if (_driverRows.Count == 0)
            return;

        ApplyUpdates([], fullyChecked: false);
        ShowCatalogMatch(null);
    }

    private void ApplyUpdates(
        IReadOnlyList<DriverUpdate> updates,
        bool fullyChecked,
        IReadOnlySet<int>? answeredIds = null)
    {
        _biosTable.SuspendLayout();
        _driversTable.SuspendLayout();
        try
        {
            foreach (var update in updates)
            {
                if (!_driverRows.TryGetValue(update.Component.Id, out var row)) continue;
                row.Date.Text = FormatDate(update.ReleaseDate);
                row.Version.Text = DisplayVersion(update, row.Component);
                row.Version.LinkColor = RowStateColour(row.Component, update, checkedOnline: true);
                row.Version.Cursor = Cursors.Hand;
                row.Version.Underline = LinkUnderline.Always;
                row.Version.Tag = update;
                var installedVersion = row.Component.CurrentVersion == "0" ? "—" : row.Component.CurrentVersion;
                _toolTip.SetToolTip(row.Version,
                    L.T($"Доступно: {update.Version}\nУстановлено: {installedVersion}",
                        $"Available: {update.Version}\nInstalled: {installedVersion}",
                        $"可用版本：{update.Version}\n已安装：{installedVersion}"));
            }

            // A package that the server no longer offers used to remain
            // a red clickable link forever: the row is there, the update is not.
            var updatedIds = updates.Select(update => update.Component.Id).ToHashSet();
            foreach (var (id, row) in _driverRows)
            {
                if (updatedIds.Contains(id)) continue;
                row.Date.Text = string.Empty;
                row.Version.Text = DisplayVersion(null, row.Component);
                var rowAnswered = answeredIds?.Contains(id) ?? fullyChecked;
                row.Version.LinkColor = RowStateColour(row.Component, null, checkedOnline: rowAnswered);
                row.Version.Cursor = Cursors.Default;
                row.Version.Underline = LinkUnderline.Never;
                row.Version.Tag = null;
                _toolTip.SetToolTip(row.Version, string.Empty);
            }
        }
        finally
        {
            _driversTable.ResumeLayout(true);
            _biosTable.ResumeLayout(true);
        }
    }

    private async Task DownloadDriverAsync(DriverUpdate update, FlatActionButton link)
    {
        if (IsBusyWithTransfer)
            return;

        using var lease = MaintenanceGate.TryEnter();
        if (lease is null)
        {
            MessageBox.Show(this, MaintenanceGate.BusyMessage, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var versionText = link.Text;
        _showTransferResult = false;
        _busyWithDownload = true;
        _scanCancellation?.Cancel();
        RestoreIdleUpdatesStatus();
        SetDownloadInteractionEnabled(false);
        link.Text = L.T("Подключение…", "Connecting…", "正在连接…");
        _progress.Style = ProgressBarStyle.Continuous;
        _progress.Value = 0;
        _progress.Visible = true;
        try
        {
            var savedPath = await _service.DownloadAsync(update, new Progress<DriverDownloadProgress>(progress =>
            {
                if (IsDisposed)
                    return;
                if (progress.Phase == DriverDownloadPhase.Verifying)
                {
                    _progress.Style = ProgressBarStyle.Continuous;
                    _progress.Value = _progress.Maximum;
                    link.Text = L.T("Проверка файла...", "Verifying file...", "正在验证文件…");
                    return;
                }
                if (progress.TotalBytes is > 0)
                {
                    var percent = (int)Math.Clamp(progress.BytesWritten * 100 / progress.TotalBytes.Value,
                        _progress.Minimum, _progress.Maximum);
                    _progress.Style = ProgressBarStyle.Continuous;
                    _progress.Value = percent;
                    link.Text = percent < 100
                        ? L.T($"Загрузка... {percent}%", $"Downloading... {percent}%", $"正在下载… {percent}%")
                        : L.T("Проверка файла...", "Verifying file...", "正在验证文件…");
                }
                else
                {
                    _progress.Style = ProgressBarStyle.Marquee;
                    var mb = (progress.BytesWritten / (1024d * 1024d)).ToString("0.0");
                    link.Text = L.T($"Загрузка... {mb} МБ", $"Downloading... {mb} MB", $"正在下载… {mb} MB");
                }
            }), _downloadCancellation.Token, owner: this);

            if (!IsDisposed && !string.IsNullOrEmpty(savedPath))
            {
                MessageBox.Show(
                    this,
                    L.T($"Файл сохранён.\n{savedPath}",
                        $"File saved.\n{savedPath}",
                        $"文件已保存。\n{savedPath}"),
                    Text,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception exception)
        {
            AppLog.Error("Driver download failed", exception);
            // The window could have been closed while the package was downloading or being verified.
            if (!IsDisposed)
                MessageBox.Show(this, exception.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _busyWithDownload = false;
            if (!IsDisposed)
            {
                _progress.Visible = false;
                _progress.Style = ProgressBarStyle.Marquee;
                link.Text = versionText;
                SetDownloadInteractionEnabled(true);
                if (_scanCancellation is not null)
                    _refreshButton.Enabled = false;
                // Unconditionally reconcile transfer state so a restore that finished during the
                // download still invalidates caches, refreshes rows, and shows any reboot notice.
                SyncDriverTransferState();
            }

            RebuildWhenIdle();
        }
    }

    private void SetDownloadInteractionEnabled(bool enabled)
    {
        _matchButton.Enabled = enabled && _scanCancellation is null;
        _refreshButton.Enabled = enabled;
        _exportButton.Enabled = enabled;
        _importButton.Enabled = enabled;
        foreach (var row in _driverRows.Values)
            row.Version.Enabled = enabled;
    }

    private void SetBusy(bool busy)
    {
        _matchButton.Enabled = !busy;
        _refreshButton.Enabled = !busy;
        _progress.Visible = busy;
    }

    private Label Cell(string text)
    {
        var cell = new Label
        {
            Text = text,
            Dock = DockStyle.Fill,
            AutoEllipsis = true,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = _foreground,
            Padding = new Padding(
                Scale(Metrics.DriverCellPaddingLeft),
                Scale(Metrics.DriverCellPaddingTop),
                Scale(Metrics.DriverCellPaddingRight),
                Scale(Metrics.DriverCellPaddingBottom)),
            Margin = Padding.Empty
        };
        AddRowSeparator(cell);
        return cell;
    }

    /// <summary>
    /// A hairline under every cell of a row, which reads as one line across the table: the
    /// rows of the panel pages are separated the same way, and a long list without any
    /// separation is hard to follow.
    /// </summary>
    private void AddRowSeparator(Control cell)
    {
        cell.Paint += (_, paint) =>
        {
            using var pen = new Pen(_separator);
            paint.Graphics.DrawLine(pen, 0, cell.Height - 1, cell.Width, cell.Height - 1);
        };
    }

    private static TableLayoutPanel CreateUpdateTable()
    {
        var table = new TableLayoutPanel
        {
            Dock = DockStyle.None,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 5,
            RowCount = 0,
            Margin = Padding.Empty
        };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, Metrics.DriverCategoryColumnPercent));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, Metrics.DriverDeviceColumnPercent));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, Metrics.DriverDateColumnPercent));
        // The id column carries no cell: the version sits in the fifth one, and a component
        // hidden at zero width keeps the proportions of the others easy to read.
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 0));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, Metrics.DriverVersionColumnPercent));
        return table;
    }

    private void FitWindowToRows()
    {
        SizeCard(_biosCard, _biosTable);
        SizeCard(_driversCard, _driversTable);

        var desired = _content.Padding.Vertical + _headerPanel.Height
            + _biosCard.Height + _spacer.Height + _driversCard.Height
            + _footer.Height + _progress.Height;

        var area = Screen.FromControl(this).WorkingArea;
        var available = area.Height - Scale(Metrics.DriverAreaMargin) - (Height - ClientSize.Height);
        var clientHeight = Math.Max(Scale(Metrics.DriverFitMinHeight), desired);
        // A long list must not push the window past the screen: the content scrolls instead.
        var clamped = clientHeight > available;
        _content.AutoScroll = clamped;
        if (clamped)
            WindowChrome.ApplyScrollBars(_content);

        ClientSize = new Size(
            Math.Min(Scale(Metrics.DriverFitMaxWidth), area.Width - Scale(Metrics.DriverAreaMargin)),
            Math.Min(clientHeight, available));
        Location = new Point(
            area.Left + (area.Width - Width) / 2,
            area.Top + (area.Height - Height) / 2);
    }

    private static void ClearTable(TableLayoutPanel table)
    {
        while (table.Controls.Count > 0) table.Controls[0].Dispose();
        table.RowCount = 0;
        table.RowStyles.Clear();
    }

    private static string Category(DriverComponent component) => component.Id switch
    {
        1 or 2 or 4 or 6 or 12 or 55 or 56 or 65 or 73 or 74
            or DriverUpdateService.AmdI2cComponentId
            or DriverUpdateService.AmdPepComponentId
            or DriverUpdateService.AmdPpmComponentId
            or DriverUpdateService.AmdPspComponentId
            or DriverUpdateService.AmdSmbusComponentId
            or DriverUpdateService.AmdGpioComponentId
            or DriverUpdateService.AmdPmfComponentId => L.T("Чипсет", "Chipset", "芯片组"),
        3 or 87 => L.T("Графика", "Graphics", "显卡"),
        14 => L.T("Аудио", "Audio", "音频"),
        15 => L.T("Сеть", "Networking", "网络"),
        16 => "Bluetooth",
        18 => L.T("Сканер отпечатка", "Fingerprint", "指纹识别"),
        41 => L.T("Монитор", "Monitor", "显示器"),
        52 => "NFC",
        // Windows Studio Effects processes the camera image; under "Graphics" the
        // row read as a display driver.
        76 or 78 or DriverUpdateService.HonorCameraComponentId => L.T("Камера", "Camera", "摄像头"),
        DriverUpdateService.HotkeyOsdComponentId => L.T("Горячие клавиши", "Hotkeys", "热键"),
        DriverUpdateService.RetimeComponentId => L.T("Интерфейс USB-C", "USB-C", "接口"),
        88 => L.T("Программы и утилиты", "Software and utilities", "软件和工具"),
        23 => "BIOS",
        _ => component.DisplayName
    };

    private static string RowTitle(DriverComponent component)
        => string.IsNullOrWhiteSpace(component.DeviceName)
            ? ComponentTitle(component)
            : component.DeviceName;

    private static string ComponentTitle(DriverComponent component) => component.Id switch
    {
        1 => L.T("Чипсет", "Chipset", "芯片组"),
        2 => "Intel Management Engine",
        3 => L.T("Графика", "Graphics", "显卡"),
        4 => "Serial IO",
        6 => L.T("Платформенная служба", "Platform framework", "平台框架"),
        12 => L.T("Сторожевой таймер", "Watchdog", "看门狗"),
        14 => L.T("Аудио", "Audio", "音频"),
        15 => "Wi-Fi",
        16 => "Bluetooth",
        18 => L.T("Сканер отпечатка", "Fingerprint", "指纹识别"),
        23 => "BIOS",
        41 => L.T("Монитор", "Monitor", "显示器"),
        52 => "NFC",
        55 => "Intel PPM",
        56 => "Intel TXT",
        65 => "Intel Smart Sound",
        73 => "Intel PMT",
        74 => "Intel NPU",
        76 => L.T("Камера", "Camera", "摄像头"),
        78 => "Windows Studio Effects",
        DriverUpdateService.AmdI2cComponentId => "AMD I2C",
        DriverUpdateService.AmdPepComponentId => "AMD PEP",
        DriverUpdateService.AmdPpmComponentId => "AMD PPM",
        DriverUpdateService.AmdPspComponentId => "AMD PSP",
        DriverUpdateService.AmdSmbusComponentId => "AMD SMBus",
        DriverUpdateService.AmdGpioComponentId => "AMD GPIO",
        DriverUpdateService.AmdPmfComponentId => "AMD PMF",
        DriverUpdateService.HonorCameraComponentId => "HONOR Camera",
        DriverUpdateService.RetimeComponentId => "USB-C Retimer",
        DriverUpdateService.HotkeyOsdComponentId => "OSD",
        87 => L.T("Виртуальный дисплей", "Virtual Display", "虚拟显示器"),
        88 => L.T("Виртуальное HID-устройство", "Virtual HID", "虚拟 HID 设备"),
        _ => component.DisplayName
    };

    private static string FormatDate(string? value)
        => DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var date)
            ? date.ToString("d", CultureInfo.CurrentCulture)
            : string.Empty;

    private static string DisplayVersion(DriverUpdate? update, DriverComponent component)
        => update is null || !update.IsUpdate && component.CurrentVersion != "0"
            ? component.CurrentVersion == "0" ? "—" : component.CurrentVersion
            : update.Version;

    private static string ReadModel() => Convert.ToString(Registry.GetValue(
        @"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS", "SystemProductName", "HONOR")) ?? "HONOR";

    private static string ReadSerialNumber()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT SerialNumber FROM Win32_BIOS");
            using var results = searcher.Get();
            return results.Cast<ManagementObject>().Select(i => Convert.ToString(i["SerialNumber"]))
                .FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? "—";
        }
        catch { return "—"; }
    }
}
