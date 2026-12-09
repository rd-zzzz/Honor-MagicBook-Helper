namespace HonorMagicBookHelper;

/// <summary>
/// Speaker presets: the five profiles PC Manager offers on its smart audio page. Each one is a
/// Nahimic audio profile; the page shows which one the driver reports and nothing more - the
/// numbers are not ours to compute, and the effect lives in the APO, not in this window.
///
/// The page is not registered when the Nahimic settings key is missing, because then there is
/// nothing to switch.
/// </summary>
internal sealed class AudioPage : ControlPanelPage
{
    private readonly List<(AudioProfile Profile, RadioButton Button)> _buttons = [];
    private readonly Label _status;
    private bool _updating;
    private bool _busy;

    internal AudioPage(ControlPanelForm owner) : base(owner)
    {
        BuildHeader(
            L.T("Звук", "Audio", "音频"),
            L.T("Каким должен звучать динамик. Режимы — это звуковые профили Nahimic, те же, что переключает Центр управления HONOR.",
                "How the speakers should sound. The modes are Nahimic audio profiles, the same ones HONOR PC Manager switches.",
                "选择扬声器的声音风格。这些档位就是 Nahimic 的音频配置，与荣耀电脑管家切换的是同一组。"));

        var card = CreateSection(
            L.T("Воспроизведение", "Speaker playback", "扬声器播放效果"),
            L.T("Динамический подстраивается под содержимое, остальные четыре задают характер звучания.",
                "Dynamic follows the content, the other four set the character of the sound.",
                "「动态」会根据内容自动调整，其余四档固定声音风格。"),
            out var status, PanelIcon.Speaker);
        _status = status;

        var profiles = NahimicAudio.Profiles;
        var rows = (profiles.Length + 1) / 2;
        var grid = new TableLayoutPanel
        {
            ColumnCount = 2,
            RowCount = rows,
            AutoSize = false,
            Height = Owner.Scale(Metrics.RowHeight) * rows
                     + Owner.Scale(Metrics.Space8) * (rows - 1),
            BackColor = AppTheme.Card,
            Margin = new Padding(0, 0, 0, Owner.Scale(Metrics.Space8)),
            Padding = Padding.Empty
        };
        for (var column = 0; column < 2; column++)
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        for (var row = 0; row < rows; row++)
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100F / rows));

        for (var index = 0; index < profiles.Length; index++)
        {
            var profile = profiles[index];
            var button = CreateChoice(NahimicAudio.Name(profile), null, null, IconFor(profile));
            button.Dock = DockStyle.Fill;
            button.Margin = new Padding(
                0,
                0,
                index % 2 == 0 ? Owner.Scale(Metrics.ChoiceGap) : 0,
                index / 2 == rows - 1 ? 0 : Owner.Scale(Metrics.Space8));

            button.CheckedChanged += (_, _) =>
            {
                if (!_updating && button.Checked)
                    _ = ApplyAsync(profile);
            };

            _buttons.Add((profile, button));
            grid.Controls.Add(button, index % 2, index / 2);
        }

        card.Controls.Add(grid);

        var note = new Label
        {
            Text = L.T(
                "Переключается профиль Nahimic для приложений без своей настройки; системная громкость и устройство вывода не меняются.",
                "This switches the Nahimic profile used by applications without their own setting; system volume and the output device are not touched.",
                "这里切换的是没有单独设置的应用所用的 Nahimic 配置；系统音量和输出设备不受影响。"),
            Font = AppTheme.LegendFont,
            ForeColor = AppTheme.Muted,
            BackColor = AppTheme.Card,
            AutoSize = false,
            Height = LineHeight(AppTheme.LegendFont) * 2,
            Margin = new Padding(0, 0, 0, Owner.Scale(Metrics.Space4))
        };
        card.Controls.Add(note);
    }

    private static PanelIcon IconFor(AudioProfile profile) => profile switch
    {
        AudioProfile.Movie => PanelIcon.Display,
        AudioProfile.Music => PanelIcon.Speaker,
        AudioProfile.Game => PanelIcon.Bolt,
        AudioProfile.Call => PanelIcon.Gear,
        _ => PanelIcon.Sun
    };

    internal override void RefreshState()
    {
        if (IsDisposed)
            return;

        _updating = true;
        try
        {
            var current = AudioController.Current;
            foreach (var (profile, button) in _buttons)
                button.Checked = current == profile;
        }
        finally
        {
            _updating = false;
        }
    }

    private async Task ApplyAsync(AudioProfile profile)
    {
        if (_busy)
        {
            RefreshState();
            return;
        }

        _busy = true;
        SetBusy(_status, L.T("Применяется…", "Applying…", "正在应用…"));
        foreach (var (_, button) in _buttons)
            button.Enabled = false;

        var (outcome, error) = await AudioController.ApplyAsync(profile);
        _busy = false;

        if (IsDisposed)
            return;

        foreach (var (_, button) in _buttons)
            button.Enabled = true;

        if (outcome == HardwareApplyOutcome.Applied)
        {
            SetApplied(_status);
            RefreshState();
            return;
        }

        SetStatus(_status, DescribeOutcome(outcome, error),
            outcome == HardwareApplyOutcome.Declined ? null : AppTheme.Warning);
        RefreshState();
    }
}
