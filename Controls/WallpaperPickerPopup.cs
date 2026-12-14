using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace HonorMagicBookHelper;

/// <summary>
/// The row of pictures behind a wallpaper row: the five Windows itself keeps as recent
/// images, each drawn as a thumbnail, plus a tile that opens the file dialog.
///
/// A menu could not carry them: a popup menu item holds text and one icon, and the whole
/// point of this row is that a file name says nothing about how the picture looks. So the
/// picker is a small borderless window of painted tiles - the same shape as the "recent
/// images" row of the Windows background page, which is where the five come from.
///
/// It closes when it loses focus or the Escape key is pressed, the way a menu does; the
/// choice is reported through a callback rather than a dialog result, because a modal window
/// would disable the panel underneath and then never see the click that should dismiss it.
/// </summary>
internal sealed class WallpaperPickerPopup : Form
{
    /// <summary>
    /// Reported when the person asked for a file that is not in the list. A file path can
    /// never start with a NUL character, so the marker cannot collide with a real one.
    /// </summary>
    internal const string Browse = "\0browse";

    private readonly float _scale;
    private readonly string? _selected;
    private readonly Action<string> _chosen;
    private readonly List<WallpaperTile> _tiles = [];

    private WallpaperPickerPopup(
        IReadOnlyList<string> recent, string? selected, float scale, Action<string> chosen)
    {
        _scale = scale;
        _selected = selected;
        _chosen = chosen;

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        // The panel itself may be docked above other windows; the picker has to sit on top of
        // the card it belongs to, not behind it.
        TopMost = true;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        SetStyle(ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer, true);
        BackColor = AppTheme.Card;
        KeyPreview = true;

        var padding = Scale(Metrics.WallpaperPopupPadding);
        Padding = new Padding(padding);
        var tileWidth = Scale(Metrics.WallpaperTileWidth);
        var tileHeight = Scale(Metrics.WallpaperTileHeight);
        var gap = Scale(Metrics.WallpaperTileGap);
        var count = recent.Count + 1;
        ClientSize = new Size(
            count * tileWidth + (count - 1) * gap + padding * 2,
            tileHeight + padding * 2);

        for (var index = 0; index < recent.Count; index++)
        {
            var path = recent[index];
            var tile = new WallpaperTile { Path = path };
            tile.Location = new Point(padding + index * (tileWidth + gap), padding);
            Add(tile);
        }

        var browse = new WallpaperTile { Path = Browse, Caption = L.T("Обзор…", "Browse…", "浏览…") };
        browse.Location = new Point(padding + recent.Count * (tileWidth + gap), padding);
        Add(browse);

        void Add(WallpaperTile tile)
        {
            tile.Size = new Size(tileWidth, tileHeight);
            tile.Selected = string.Equals(tile.Path, _selected, StringComparison.OrdinalIgnoreCase);
            tile.Click += (_, _) => Choose(tile.Path!);
            _tiles.Add(tile);
            Controls.Add(tile);
        }

        // The painted edge is part of the window: without it the card colour of the popup
        // meets the card colour of the page and the row of tiles looks pasted on.
        Paint += (_, paint) => FlatPaint.DrawBorder(
            paint.Graphics,
            Size,
            Scale(Metrics.Radius),
            AppTheme.Separator);
    }

    private int Scale(int designPoints) => (int)Math.Round(designPoints * _scale);

    /// <summary>
    /// Opens the picker under <paramref name="anchor"/> and reports one choice: a file path,
    /// or <see cref="Browse"/>. Nothing is reported when it is dismissed.
    /// </summary>
    internal static void Open(
        Control anchor, IReadOnlyList<string> recent, string? selected, Action<string> chosen)
    {
        var form = anchor.FindForm();
        if (form is null)
            return;

        var popup = new WallpaperPickerPopup(recent, selected, ScaleOf(anchor), chosen);
        // Owned rather than free-standing: the picker then closes with the panel it belongs
        // to, including the rebuild that a language or theme change performs.
        popup.Owner = form;
        popup.ShowAt(anchor);
        _ = popup.LoadThumbnailsAsync();
    }

    private static float ScaleOf(Control anchor)
    {
        // The popup opens on the screen the row is on, which is not necessarily the one the
        // panel's handle was created on: asking the panel for its dots per inch would size
        // the radius, the offset and the edge clamp for the wrong monitor. The process is
        // per-monitor aware, so the monitor itself is the only correct source.
        return WindowDpi.ScaleOf(Screen.FromControl(anchor)) ?? 1F;
    }

    private void ShowAt(Control anchor)
    {
        var topLeft = anchor.PointToScreen(Point.Empty);
        var x = topLeft.X;
        var y = topLeft.Y + anchor.Height + Scale(Metrics.WallpaperPopupOffset);

        // Kept inside the work area of the screen the row is on: a docked panel sits at the
        // bottom edge, where a picker below the row would hang off the screen.
        var screen = Screen.FromControl(anchor);
        var area = screen.WorkingArea;
        if (y + Height > area.Bottom)
            y = topLeft.Y - Height - Scale(Metrics.WallpaperPopupOffset);
        x = Math.Clamp(x, area.Left, Math.Max(area.Left, area.Right - Width));
        y = Math.Clamp(y, area.Top, Math.Max(area.Top, area.Bottom - Height));

        // Rounded like a control: a square popup over a card with rounded controls reads as a
        // dialog rather than as part of the row.
        using (var path = FlatPaint.RoundedRect(new Rectangle(0, 0, Width, Height), Scale(Metrics.Radius)))
            Region = new Region(path);

        Location = new Point(x, y);
        Show();
    }

    /// <summary>
    /// Decodes the thumbnails one after another on a background task: five pictures are about
    /// 0.65 s of work and about 40 MB each while decoding, so they cannot arrive all at once
    /// on the UI thread either.
    /// </summary>
    private async Task LoadThumbnailsAsync()
    {
        foreach (var tile in _tiles.ToArray())
        {
            if (tile.Path is null || tile.Path == Browse)
                continue;

            var picture = await Task.Run(() => WallpaperThumbnails.Get(tile.Path));
            if (IsDisposed || tile.IsDisposed)
                return;
            tile.Preview = picture;
        }
    }

    private void Choose(string path)
    {
        Close();
        _chosen(path);
    }

    protected override void OnDeactivate(EventArgs eventArgs)
    {
        base.OnDeactivate(eventArgs);
        Close();
    }

    protected override void OnKeyDown(KeyEventArgs eventArgs)
    {
        if (eventArgs.KeyCode == Keys.Escape)
        {
            Close();
            eventArgs.Handled = true;
            return;
        }

        // Enter on a focused tile picks it, so the picker is usable without the pointer.
        if (eventArgs.KeyCode == Keys.Enter && ActiveControl is WallpaperTile focused)
        {
            Choose(focused.Path!);
            eventArgs.Handled = true;
            return;
        }

        base.OnKeyDown(eventArgs);
    }

    /// <summary>
    /// One picture of the row: the thumbnail, rounded and cropped, and an accent ring while it
    /// is the picture already chosen. The browse tile draws the folder icon and its caption
    /// instead, because there is no picture to show.
    /// </summary>
    private sealed class WallpaperTile : Button
    {
        private bool _hovered;
        private Image? _preview;

        internal WallpaperTile()
        {
            SetStyle(
                ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
                    | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw,
                true);
            FlatStyle = FlatStyle.Flat;
            UseVisualStyleBackColor = false;
            BackColor = AppTheme.Surface;
            ForeColor = AppTheme.Foreground;
            Font = AppTheme.BaseFont;
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        /// <summary>The file the tile stands for, or <see cref="Browse"/> for the last one.</summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        internal string? Path { get; init; }

        /// <summary>The word under the icon of the browse tile.</summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        internal string? Caption { get; init; }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        internal bool Selected { get; set; }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        internal Image? Preview
        {
            get => _preview;
            set
            {
                _preview = value;
                Invalidate();
            }
        }

        protected override void OnMouseEnter(EventArgs eventArgs)
        {
            _hovered = true;
            Invalidate();
            base.OnMouseEnter(eventArgs);
        }

        protected override void OnMouseLeave(EventArgs eventArgs)
        {
            _hovered = false;
            Invalidate();
            base.OnMouseLeave(eventArgs);
        }

        protected override void OnPaint(PaintEventArgs paint)
        {
            var graphics = paint.Graphics;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var radius = Metrics.Scale(this, Metrics.RadiusSmall);
            var bounds = new Rectangle(0, 0, Width, Height);

            graphics.Clear(AppTheme.Card);
            using (var path = FlatPaint.RoundedRect(bounds, radius))
            {
                using var fill = new SolidBrush(_hovered ? AppTheme.Hover(AppTheme.Surface) : AppTheme.Surface);
                graphics.FillPath(fill, path);
                if (Preview is { } preview)
                {
                    var state = graphics.Save();
                    graphics.SetClip(path);
                    graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    graphics.DrawImage(preview, bounds);
                    graphics.Restore(state);
                }
            }

            // The last tile is the way out of the list, not a picture: it carries the folder
            // icon and its caption. A picture tile whose file could not be decoded stays
            // blank on its surface, which reads as "no preview" rather than as this one.
            if (Caption is { Length: > 0 } caption)
            {
                var iconSize = Metrics.Scale(this, Metrics.IconTile);
                var gap = Metrics.Scale(this, Metrics.Space4);
                var block = iconSize + gap + Font.Height;
                var top = Math.Max(0, (Height - block) / 2);
                PanelIcons.Draw(
                    graphics,
                    PanelIcon.Open,
                    new Rectangle((Width - iconSize) / 2, top, iconSize, iconSize),
                    AppTheme.Muted);
                TextRenderer.DrawText(
                    graphics,
                    caption,
                    Font,
                    new Rectangle(0, top + iconSize + gap, Width, Font.Height),
                    AppTheme.Muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
                        | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }

            if (Selected)
                FlatPaint.DrawBorder(graphics, Size, radius, AppTheme.Accent, Metrics.Scale(this, 2));
            else if (_hovered)
                FlatPaint.DrawBorder(graphics, Size, radius, AppTheme.Separator);

            if (Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(graphics, Rectangle.Inflate(bounds, -2, -2), ForeColor, AppTheme.Surface);
        }
    }
}
