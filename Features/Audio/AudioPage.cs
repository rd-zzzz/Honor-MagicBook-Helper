namespace HonorMagicBookHelper;

/// <summary>
/// The two halves of PC Manager's smart audio page that can be reproduced here: the speaker
/// presets and the microphone pickup modes. Both are settings the driver already understands -
/// the window writes them, reads them back, and shows what the driver reports rather than
/// claiming an effect it cannot measure.
///
/// Each card is built only when its store exists, so a machine with one of them still gets a
/// usable page and a machine with neither never sees the page at all.
/// </summary>
internal sealed class AudioPage : ControlPanelPage
{
    private readonly List<(AudioProfile Profile, RadioButton Button)> _profiles = [];
    private readonly List<(MicrophoneScene Scene, RadioButton Button)> _scenes = [];
    private Label? _speakerStatus;
    private Label? _microphoneStatus;
    private bool _updating;
    private bool _busy;

    internal AudioPage(ControlPanelForm owner) : base(owner)
    {
        BuildHeader(
            L.T("Звук", "Audio", "音频"),
            L.T("Как должен звучать динамик и как микрофон должен слышать. Это те же настройки, что переключает Центр управления HONOR.",
                "How the speakers should sound and how the microphone should listen. These are the same settings HONOR PC Manager switches.",
                "选择扬声器的声音风格与麦克风的拾音方式。这与荣耀电脑管家切换的是同一组设置。"));

        if (NahimicAudio.IsAvailable)
            BuildSpeakerCard();

        if (MicrophoneSceneController.IsAvailable)
            BuildMicrophoneCard();
    }

    private void BuildSpeakerCard()
    {
        var card = CreateSection(
            L.T("Воспроизведение", "Speaker playback", "扬声器播放效果"),
            L.T("Динамический подстраивается под содержимое, остальные четыре задают характер звучания.",
                "Dynamic follows the content, the other four set the character of the sound.",
                "「动态」会根据内容自动调整，其余四档固定声音风格。"),
            out var status, PanelIcon.Speaker);
        _speakerStatus = status;

        var profiles = NahimicAudio.Profiles;
        var rows = (profiles.Length + 1) / 2;
        var grid = new TableLayoutPanel
        {
            ColumnCount = 2,
            RowCount = rows,
            AutoSize = false,
            Height = Owner.Scale(Metrics.RowHeight) * rows + Owner.Scale(Metrics.Space8) * (rows - 1),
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
                    _ = ApplyProfileAsync(profile);
            };

            _profiles.Add((profile, button));
            grid.Controls.Add(button, index % 2, index / 2);
        }

        card.Controls.Add(grid);
        card.Controls.Add(Note(L.T(
            "Переключается профиль Nahimic для приложений без своей настройки; системная громкость и устройство вывода не меняются.",
            "This switches the Nahimic profile used by applications without their own setting; system volume and the output device are not touched.",
            "这里切换的是没有单独设置的应用所用的 Nahimic 配置；系统音量和输出设备不受影响。")));
    }

    private void BuildMicrophoneCard()
    {
        var card = CreateSection(
            L.T("Микрофон", "Microphone", "麦克风拾音"),
            L.T("Что именно слышит микрофон. Режимы обрабатывает APO захвата, поэтому они действуют для всех приложений сразу.",
                "What the microphone listens to. The capture APO does the processing, so the mode applies to every application at once.",
                "选择麦克风拾取的范围。处理由采集 APO 完成，所以对所有应用同时生效。"),
            out var status, PanelIcon.Microphone);
        _microphoneStatus = status;

        var buttons = new List<RadioButton>();
        foreach (var scene in new[] { MicrophoneScene.Single, MicrophoneScene.Group, MicrophoneScene.Ambient })
        {
            var button = CreateChoice(MicrophoneSceneController.Name(scene), null, null, null);
            var value = scene;
            button.CheckedChanged += (_, _) =>
            {
                if (!_updating && button.Checked)
                    ApplyMicrophone(value);
            };

            _scenes.Add((scene, button));
            buttons.Add(button);
        }

        card.Controls.Add(CreateChoiceGroup(buttons));
        card.Controls.Add(Note(L.T(
            "Значение хранится в хранилище эффектов устройства вывода: его же читает APO.",
            "The value is kept in the effects store of the capture device, which is the one the APO reads.",
            "该值存在采集设备的音频效果存储里，APO 读的正是这里。")));
    }

    private Label Note(string text) => new()
    {
        Text = text,
        Font = AppTheme.LegendFont,
        ForeColor = AppTheme.Muted,
        BackColor = AppTheme.Card,
        AutoSize = false,
        Height = LineHeight(AppTheme.LegendFont) * 2,
        Margin = new Padding(0, 0, 0, Owner.Scale(Metrics.Space4))
    };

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
            var profile = AudioController.Current;
            foreach (var (value, button) in _profiles)
                button.Checked = profile == value;

            var scene = AudioController.Microphone;
            foreach (var (value, button) in _scenes)
                button.Checked = scene == value;
        }
        finally
        {
            _updating = false;
        }
    }

    private void ApplyMicrophone(MicrophoneScene scene)
    {
        // No privileged task here: the effects store of an endpoint takes a user-mode write.
        if (MicrophoneSceneController.Write(scene))
        {
            if (_microphoneStatus is not null)
                SetApplied(_microphoneStatus);
        }
        else if (_microphoneStatus is not null)
        {
            SetStatus(_microphoneStatus, L.T(
                "Драйвер не принял режим микрофона.",
                "The driver did not accept the microphone mode.",
                "驱动没有接受麦克风拾音模式。"), AppTheme.Warning);
        }

        RefreshState();
    }

    private async Task ApplyProfileAsync(AudioProfile profile)
    {
        if (_busy)
        {
            RefreshState();
            return;
        }

        _busy = true;
        var status = _speakerStatus;
        if (status is not null)
            SetBusy(status, L.T("Применяется…", "Applying…", "正在应用…"));
        foreach (var (_, button) in _profiles)
            button.Enabled = false;

        var (outcome, error) = await AudioController.ApplyAsync(profile);
        _busy = false;

        if (IsDisposed)
            return;

        foreach (var (_, button) in _profiles)
            button.Enabled = true;

        if (status is not null)
        {
            if (outcome == HardwareApplyOutcome.Applied)
                SetApplied(status);
            else
                SetStatus(status, DescribeOutcome(outcome, error),
                    outcome == HardwareApplyOutcome.Declined ? null : AppTheme.Warning);
        }

        RefreshState();
    }
}
