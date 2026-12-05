using System.Drawing.Drawing2D;

namespace HonorPCHelper;

/// <summary>
/// Всплывающая карточка в правом нижнем углу - замена шарику <see cref="NotifyIcon"/>.
///
/// Шарик оболочки (Shell_NotifyIcon с NIF_INFO) в Windows 11 превращается в
/// системное уведомление, но второе сообщение не заменяет первое: оболочка
/// держит очередь и показывает следующее только после того, как истечёт
/// время предыдущего. Клавиши микрофона и камеры нажимают подряд, и вторая
/// карточка опаздывала на несколько секунд. Своё окно решает это иначе:
/// карточка одна, новое сообщение переписывает её текст, возвращает
/// прозрачность и продлевает показ.
///
/// Окно не забирает фокус (WS_EX_NOACTIVATE) и не попадает ни в панель задач,
/// ни в список Alt+Tab, поэтому печать в активном приложении не сбивается.
/// </summary>
internal sealed class NotificationOverlay : Form
{
    private const int CardWidth = 352;
    private const int CardPadding = 16;
    private const int TitleGap = 6;
    private const int ScreenMargin = 16;
    private const int HoldMilliseconds = 3_000;
    private const int FadeIntervalMilliseconds = 15;
    private const double FadeStep = 0.12;
    private const double ShownOpacity = 0.97;

    // WS_EX_NOACTIVATE и WS_EX_TOOLWINDOW: окно не активируется и не мозолит
    // глаза в переключателе задач.
    private const int WsExNoActivate = 0x08000000;
    private const int WsExToolWindow = 0x00000080;

    private static NotificationOverlay? _current;

    private readonly Font _titleFont;
    private readonly Label _titleLabel;
    private readonly Label _textLabel;
    private readonly System.Windows.Forms.Timer _holdTimer;
    private readonly System.Windows.Forms.Timer _fadeTimer;

    /// <summary>
    /// Показывает карточку, заменяя предыдущую. false - карточку создать не
    /// удалось, и вызывающий откатывается на шарик оболочки.
    /// </summary>
    internal static bool TryPresent(string title, string text)
    {
        try
        {
            var overlay = _current;
            if (overlay is null || overlay.IsDisposed)
                _current = overlay = new NotificationOverlay();

            overlay.Present(title, text);
            return true;
        }
        catch (Exception exception)
        {
            AppLog.Error("Notification overlay failed", exception);
            _current = null;
            return false;
        }
    }

    /// <summary>Закрывает карточку при выходе из приложения.</summary>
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

    private NotificationOverlay()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        BackColor = Color.FromArgb(32, 32, 32);
        ForeColor = Color.White;
        Size = new Size(CardWidth, 96);

        var baseFont = SystemFonts.MessageBoxFont ?? SystemFonts.DefaultFont;
        _titleFont = new Font(baseFont, FontStyle.Bold);

        _titleLabel = CreateLabel(_titleFont, Color.White);
        _textLabel = CreateLabel(baseFont, Color.FromArgb(212, 212, 212));
        Controls.Add(_titleLabel);
        Controls.Add(_textLabel);

        _holdTimer = new System.Windows.Forms.Timer { Interval = HoldMilliseconds };
        _holdTimer.Tick += OnHoldTimerTick;
        _fadeTimer = new System.Windows.Forms.Timer { Interval = FadeIntervalMilliseconds };
        _fadeTimer.Tick += OnFadeTimerTick;

        // Карточка не должна перехватывать мышь: по ней можно закрыть её
        // раньше срока, но она не мешает работать под собой.
        Click += OnCardClick;
        _titleLabel.Click += OnCardClick;
        _textLabel.Click += OnCardClick;
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= WsExNoActivate | WsExToolWindow;
            return parameters;
        }
    }

    private static Label CreateLabel(Font font, Color color) => new()
    {
        AutoSize = false,
        Font = font,
        ForeColor = color,
        BackColor = Color.Transparent,
        UseCompatibleTextRendering = false,
        TextAlign = ContentAlignment.TopLeft
    };

    private void Present(string title, string text)
    {
        _holdTimer.Stop();
        _fadeTimer.Stop();
        Opacity = ShownOpacity;

        _titleLabel.Text = title;
        _textLabel.Text = text;
        LayoutCard();

        if (!Visible)
            Show();

        PositionCard();
        _holdTimer.Start();
    }

    // Высота считается по фактическому переносу строк: тексты на трёх языках
    // занимают разное число строк, а карточка не должна обрезать последнюю.
    private void LayoutCard()
    {
        var inner = CardWidth - 2 * CardPadding;
        var flags = TextFormatFlags.WordBreak | TextFormatFlags.NoPadding;

        var titleHeight = TextRenderer.MeasureText(
            _titleLabel.Text, _titleFont, new Size(inner, int.MaxValue), flags).Height;
        var textHeight = TextRenderer.MeasureText(
            _textLabel.Text, _textLabel.Font, new Size(inner, int.MaxValue), flags).Height;

        _titleLabel.Bounds = new Rectangle(CardPadding, CardPadding, inner, titleHeight);
        _textLabel.Bounds = new Rectangle(
            CardPadding, CardPadding + titleHeight + TitleGap, inner, textHeight);

        ClientSize = new Size(CardWidth, CardPadding + titleHeight + TitleGap + textHeight + CardPadding);
        ApplyRoundedRegion();
    }

    private void ApplyRoundedRegion()
    {
        const int radius = 12;
        using var path = new GraphicsPath();
        var width = ClientSize.Width;
        var height = ClientSize.Height;
        var diameter = radius * 2;

        path.AddArc(0, 0, diameter, diameter, 180, 90);
        path.AddArc(width - diameter - 1, 0, diameter, diameter, 270, 90);
        path.AddArc(width - diameter - 1, height - diameter - 1, diameter, diameter, 0, 90);
        path.AddArc(0, height - diameter - 1, diameter, diameter, 90, 90);
        path.CloseFigure();

        var previous = Region;
        Region = new Region(path);
        previous?.Dispose();
    }

    // Карточка появляется на том мониторе, где сейчас курсор: подсказка
    // относится к действию, которое пользователь делает прямо здесь.
    private void PositionCard()
    {
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        Location = new Point(
            area.Right - Width - ScreenMargin,
            area.Bottom - Height - ScreenMargin);
    }

    private void OnHoldTimerTick(object? sender, EventArgs eventArgs)
    {
        _holdTimer.Stop();
        _fadeTimer.Start();
    }

    private void OnFadeTimerTick(object? sender, EventArgs eventArgs)
    {
        var next = Opacity - FadeStep;
        if (next > 0)
        {
            Opacity = next;
            return;
        }

        _fadeTimer.Stop();
        Hide();
        Opacity = ShownOpacity;
    }

    private void OnCardClick(object? sender, EventArgs eventArgs) => Dismiss();

    private void Dismiss()
    {
        _holdTimer.Stop();
        _fadeTimer.Stop();
        Hide();
        Opacity = ShownOpacity;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _holdTimer.Tick -= OnHoldTimerTick;
            _fadeTimer.Tick -= OnFadeTimerTick;
            _holdTimer.Dispose();
            _fadeTimer.Dispose();
            _titleLabel.Dispose();
            _textLabel.Dispose();
            _titleFont.Dispose();
        }

        base.Dispose(disposing);
    }
}
