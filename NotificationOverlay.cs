using System.Drawing.Drawing2D;

namespace HonorPCHelper;

/// <summary>
/// Всплывающая карточка по центру экрана - замена шарику <see cref="NotifyIcon"/>.
///
/// Шарик оболочки (Shell_NotifyIcon с NIF_INFO) в Windows 11 превращается в
/// системное уведомление, но второе сообщение не заменяет первое: оболочка
/// держит очередь и показывает следующее только после того, как истечёт
/// время предыдущего. Клавиши микрофона и камеры нажимают подряд, и вторая
/// карточка опаздывала на несколько секунд. Своё окно решает это иначе:
/// карточка одна, новое сообщение переписывает её текст, возвращает
/// прозрачность и продлевает показ.
///
/// Место и полупрозрачность повторяют экранную индикацию HONOR: реакция на
/// функциональную клавишу видна по центру по горизонтали и ближе к низу
/// экрана, там же, где её показывал прежний OSD. Текст - одна короткая строка,
/// как у него же, поэтому ширина считается по надписи.
///
/// Окно не забирает фокус (WS_EX_NOACTIVATE) и не попадает ни в панель задач,
/// ни в список Alt+Tab, поэтому печать в активном приложении не сбивается.
/// </summary>
internal sealed class NotificationOverlay : Form
{
    private const int MaxCardWidth = 460;
    private const int CardPadding = 22;
    // Надпись крупнее системной: карточку читают боковым зрением и с расстояния,
    // а не разглядывают в упор.
    private const float TitleFontScale = 1.35f;
    // Положение по вертикали повторяет прежнюю индикацию HONOR: по центру
    // по горизонтали, но заметно ниже середины - ближе к нижней части экрана,
    // где её видят боковым зрением и она не закрывает содержимое окна.
    private const double VerticalBias = 0.86;
    private const int HoldMilliseconds = 3_000;
    private const int FadeIntervalMilliseconds = 15;
    private const double FadeStep = 0.10;
    // Полупрозрачность как у прежней индикации HONOR: карточка читается, но
    // сквозь неё видно содержимое окна под ней.
    private const double ShownOpacity = 0.90;

    // WS_EX_NOACTIVATE и WS_EX_TOOLWINDOW: окно не активируется и не мозолит
    // глаза в переключателе задач.
    private const int WsExNoActivate = 0x08000000;
    private const int WsExToolWindow = 0x00000080;

    private static NotificationOverlay? _current;

    private readonly Font _titleFont;
    private readonly Label _titleLabel;
    private readonly System.Windows.Forms.Timer _holdTimer;
    private readonly System.Windows.Forms.Timer _fadeTimer;

    /// <summary>
    /// Показывает карточку, заменяя предыдущую. false - карточку создать не
    /// удалось, и вызывающий откатывается на шарик оболочки.
    /// </summary>
    internal static bool TryPresent(string title)
    {
        NotificationOverlay? overlay = null;
        try
        {
            overlay = _current;
            if (overlay is null || overlay.IsDisposed)
                _current = overlay = new NotificationOverlay();

            overlay.Present(title);
            return true;
        }
        catch (Exception exception)
        {
            AppLog.Error("Notification overlay failed", exception);
            // Show() мог успеть создать окно до исключения - иначе оно осталось
            // бы висеть на экране без ссылки.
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
        Size = new Size(MaxCardWidth, 56);

        var baseFont = SystemFonts.MessageBoxFont ?? SystemFonts.DefaultFont;
        _titleFont = new Font(baseFont.FontFamily, baseFont.Size * TitleFontScale, FontStyle.Bold);

        _titleLabel = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(MaxCardWidth - 2 * CardPadding, 0),
            Font = _titleFont,
            ForeColor = Color.White,
            BackColor = Color.Transparent,
            UseCompatibleTextRendering = false,
            TextAlign = ContentAlignment.MiddleLeft
        };
        Controls.Add(_titleLabel);

        _holdTimer = new System.Windows.Forms.Timer { Interval = HoldMilliseconds };
        _holdTimer.Tick += OnHoldTimerTick;
        _fadeTimer = new System.Windows.Forms.Timer { Interval = FadeIntervalMilliseconds };
        _fadeTimer.Tick += OnFadeTimerTick;

        // Карточка не должна перехватывать мышь: по ней можно закрыть её
        // раньше срока, но она не мешает работать под собой.
        Click += OnCardClick;
        _titleLabel.Click += OnCardClick;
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

    private void Present(string title)
    {
        _holdTimer.Stop();
        _fadeTimer.Stop();
        Opacity = ShownOpacity;

        _titleLabel.Text = title;
        LayoutCard();

        if (!Visible)
            Show();

        PositionCard();
        _holdTimer.Start();
    }

    // Размер карточки считает сам Label: PreferredSize учитывает и перенос по
    // границе MaximumSize, и настоящие метрики шрифта. Ручной MeasureText
    // расходился с отрисовкой на смешанных строках (кириллица с латиницей,
    // иероглифы с «Hz») и обрезал хвост.
    private void LayoutCard()
    {
        _titleLabel.Location = new Point(CardPadding, CardPadding);
        var content = _titleLabel.PreferredSize;

        ClientSize = new Size(
            Math.Min(MaxCardWidth, content.Width + 2 * CardPadding),
            content.Height + 2 * CardPadding);
        ApplyRoundedRegion();
    }

    private void ApplyRoundedRegion()
    {
        var radius = Math.Min(ClientSize.Height / 2, 12);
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

    // Карточка появляется по центру того монитора, где сейчас курсор, но ниже
    // середины: подсказка относится к действию, которое пользователь делает
    // прямо здесь.
    private void PositionCard()
    {
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        var top = area.Top + (int)Math.Round(area.Height * VerticalBias) - Height / 2;
        Location = new Point(
            area.Left + (area.Width - Width) / 2,
            Math.Clamp(top, area.Top, area.Bottom - Height));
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
            _titleFont.Dispose();
        }

        base.Dispose(disposing);
    }
}
