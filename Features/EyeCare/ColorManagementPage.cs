namespace HonorMagicBookHelper;

/// <summary>
/// Colour management: the thirteen calibrated colour modes PC Manager offers plus the panel's
/// own gamut. Every mode is a pair of actions - the hardware LUT is rewritten and the Windows
/// colour profile is switched with it - and the page only claims a result when the driver
/// accepted the table and read it back.
///
/// The page is not registered at all when the panel measurement or the Intel 3D LUT is
/// missing, because without either the modes cannot be reproduced.
/// </summary>
internal sealed class ColorManagementPage : ControlPanelPage
{
    private static readonly (EyeCareColorSpace Space, PanelIcon Icon)[] ModeOrder =
    [
        (EyeCareColorSpace.Native, PanelIcon.Display),
        (EyeCareColorSpace.Srgb, PanelIcon.Backlight),
        (EyeCareColorSpace.P3, PanelIcon.BacklightLow),
        (EyeCareColorSpace.CinemaD65, PanelIcon.BacklightHigh),
        (EyeCareColorSpace.CinemaDci, PanelIcon.BacklightHigh),
        (EyeCareColorSpace.GraphicDesign, PanelIcon.Palette),
        (EyeCareColorSpace.Hdtv, PanelIcon.Display),
        (EyeCareColorSpace.Sdtv, PanelIcon.Display),
        (EyeCareColorSpace.Sdtv9300, PanelIcon.Display),
        (EyeCareColorSpace.SdtvPal, PanelIcon.Display),
        (EyeCareColorSpace.PhotographyPrinting, PanelIcon.Palette),
        (EyeCareColorSpace.GamePro, PanelIcon.Bolt),
        (EyeCareColorSpace.MagicP3, PanelIcon.Palette),
        (EyeCareColorSpace.MagicVivid, PanelIcon.Palette)
    ];

    private readonly EyeCareService _eyeCare;
    private readonly List<(EyeCareColorSpace Space, RadioButton Button)> _buttons = [];
    private readonly Label _status;
    private bool _updating;

    internal ColorManagementPage(ControlPanelForm owner) : base(owner)
    {
        _eyeCare = owner.EyeCare;

        BuildHeader(
            L.T("Управление цветом", "Colour management", "色彩管理"),
            L.T("Какое пространство должен воспроизводить экран. Переключаются сразу таблица в драйвере и профиль Windows.",
                "Which space the screen should reproduce. The driver table and the Windows profile switch together.",
                "选择屏幕要复现的色域。驱动里的查表和 Windows 色彩配置会一起切换。"));

        var card = CreateSection(
            L.T("Режим", "Mode", "色彩模式"),
            L.T("Тринадцать калиброванных режимов и родной охват панели; каждому соответствует свой ICC-профиль.",
                "The thirteen calibrated modes and the panel's own gamut, each paired with its ICC profile.",
                "13 种校准模式与屏幕原生色域，每项对应一个 ICC 文件。"),
            out var status, PanelIcon.Palette);
        _status = status;

        var grid = new TableLayoutPanel
        {
            ColumnCount = 2,
            RowCount = (ModeOrder.Length + 1) / 2,
            AutoSize = false,
            Height = Owner.Scale(Metrics.RowHeight) * ((ModeOrder.Length + 1) / 2)
                     + Owner.Scale(Metrics.Space8) * ((ModeOrder.Length + 1) / 2 - 1),
            BackColor = AppTheme.Card,
            Margin = new Padding(0, 0, 0, Owner.Scale(Metrics.Space8)),
            Padding = Padding.Empty
        };
        for (var column = 0; column < 2; column++)
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        var rows = (ModeOrder.Length + 1) / 2;
        for (var row = 0; row < rows; row++)
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100F / rows));

        for (var index = 0; index < ModeOrder.Length; index++)
        {
            var (space, icon) = ModeOrder[index];
            var button = CreateChoice(ColorModeController.ModeName(space), null, null, icon);
            button.Dock = DockStyle.Fill;
            button.Margin = new Padding(
                0,
                0,
                index % 2 == 0 ? Owner.Scale(Metrics.ChoiceGap) : 0,
                RowGap(index));

            var value = space;
            button.CheckedChanged += (_, _) =>
            {
                if (_updating || !button.Checked)
                    return;

                ShowOutcome(_eyeCare.SetColorSpace(value));
            };

            _buttons.Add((space, button));
            grid.Controls.Add(button, index % 2, index / 2);
        }

        card.Controls.Add(grid);

        var note = new Label
        {
            Text = L.T(
                "Открыть «Родной» возвращает панель к заводской таблице и прежний профиль Windows.",
                "Going back to Native restores the factory table and the previous Windows profile.",
                "切回「原生」会把出厂查表和原来的 Windows 色彩配置一并还原。"),
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Muted,
            BackColor = AppTheme.Card,
            AutoSize = false,
            Height = LineHeight(AppTheme.LegendFont) * 2,
            Margin = new Padding(0, 0, 0, Owner.Scale(Metrics.Space4))
        };
        card.Controls.Add(note);
    }

    private int RowGap(int index) =>
        index / 2 == (ModeOrder.Length - 1) / 2 ? 0 : Owner.Scale(Metrics.Space8);

    internal override void RefreshState()
    {
        if (IsDisposed)
            return;

        _updating = true;
        try
        {
            var space = HardwareSettings.EyeCareColorSpace;
            foreach (var (value, button) in _buttons)
                button.Checked = value == space;
        }
        finally
        {
            _updating = false;
        }
    }

    private void ShowOutcome(EyeCareOutcome outcome)
    {
        if (outcome.Error is { } error)
        {
            SetStatus(_status, error, AppTheme.Warning);
            return;
        }

        SetStatus(_status, outcome.Applied
            ? L.T("Режим применён.", "Mode applied.", "已切换到该模式。")
            : L.T("Родной режим восстановлен.", "Native mode restored.", "已恢复原生模式。"),
            outcome.Applied ? AppTheme.Accent : AppTheme.Muted);
    }
}
