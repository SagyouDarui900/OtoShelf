using System.Globalization;
using OtoShelf.Audio;
using OtoShelf.Models;

namespace OtoShelf;

/// <summary>
/// Audio Cut 画面。波形・歌詞入力・音素登録の UI と処理を持つ。
/// プロジェクト保存や画面横断の更新はイベントで MainForm に依頼する。
/// </summary>
public sealed class AudioCutView : UserControl
{
    private readonly ProjectSession session;

    public event Action? UndoSnapshotRequested;
    public event Action? UndoRequested;
    public event Action? RedoRequested;
    public event Action? ProjectDirty;
    public event Action? FilterRefreshRequested;
    public event Action? AudioSourceListRefreshRequested;
    public event Action<PhonemeEntry>? ClipGenerationRequested;
    public event Action? PlayRequested;
    public event Action? StatusRefreshRequested;
    public event Action<string>? StatusMessage;
    public event Action? NavBadgeRefreshRequested;
    public event Action<Guid?>? GridSelectionSyncRequested;
    public event Action<string>? AudioSourceSelected;
    public event Action<string, Action?>? AudioLoadRequested;
    public event Action<string>? LyricCommitted;
    public event Action? EntryEditRequested;
    public event Action? EntryDeleteRequested;
    /// <summary>振幅倍率が変わったときに発生する。ピッチプレビューへの反映は MainForm 側で配線する。</summary>
    public event Action<double>? AmplitudeScaleChanged;

    public Func<PhonemeEntry?>? SelectedEntryProvider { get; set; }

    private IWin32Window OwnerWindow => (IWin32Window?)FindForm() ?? this;

    public double SelectionStart => waveform.SelectionStart;
    public double SelectionEnd => waveform.SelectionEnd;
    /// <summary>波形の振幅倍率。ピッチプレビューとの同期用に公開する。</summary>
    public double AmplitudeScale => waveform.AmplitudeScale;
    /// <summary>波形の振幅倍率を設定する（設定への保存と表示更新は変更イベント経由で行う）。</summary>
    public void SetAmplitudeScale(double value) => waveform.AmplitudeScale = value;

    /// <summary>
    /// スプリッターの表示位置を、希望位置と利用可能高さから計算する。
    /// 表示位置は希望位置を最小サイズの範囲へ寄せた値であり、希望位置自体は変えない。
    /// そのため、ウィンドウを小さくして寄せられた表示位置は、大きくしたときに希望位置へ復帰する。
    /// </summary>
    public static int ComputeSplitterDistance(int desiredDistance, int availableHeight, int panel1MinSize, int panel2MinSize)
    {
        var maxDistance = Math.Max(panel1MinSize, availableHeight - panel2MinSize);
        return Math.Clamp(desiredDistance, panel1MinSize, maxDistance);
    }

    /// <summary>
    /// Panel1（歌詞入力欄とツールバー）の最小高さ。ツールバーが折り返して
    /// 高くなっても歌詞入力欄が最低高さを保てるよう、実寸から求める。
    /// </summary>
    public static int ComputePanel1MinSize(int toolbarHeight, int headerHeight, int lyricMinHeight, int verticalPadding) =>
        Math.Max(96, toolbarHeight + headerHeight + lyricMinHeight + verticalPadding);
    public string LabelText => labelBox.Text;
    public string PrevText => prevBox.Text;
    public string NextText => nextBox.Text;
    public string MemoText => memoBox.Text;
    public int UseCountValue => decimal.ToInt32(useCountBox.Value);
    public VoiceUnitKind SelectedKind => ParseKind();
    public bool HasTextInputFocus => lyricInputBox.Focused || labelBox.Focused || prevBox.Focused || nextBox.Focused
        || pitchBox.Focused || cueBox.Focused || memoBox.Focused || useCountBox.Focused || kindBox.Focused;

    public AudioCutView(ProjectSession session)
    {
        this.session = session;
        Dock = DockStyle.Fill;
        BackColor = UiTheme.AppBackground;
        DoubleBuffered = true;
        kindBox.Items.AddRange(Enum.GetNames<VoiceUnitKind>());
        kindBox.SelectedItem = VoiceUnitKind.CV.ToString();
        BuildUi();
        waveform.RowDurationSeconds = session.Settings.WaveformRowDurationSeconds;
        waveform.AmplitudeScale = session.Settings.WaveformAmplitudeScale;
        UpdateZoomLabels();
    }

    private Action? applyCutSplitterLayout;

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        ApplyScaledDimensions();
    }

    /// <summary>
    /// 固定寸法をUIフォントサイズへ連動させる。基準値はフォント9pt時の値
    /// （音声ファイルラベル高さ28・幅148）である。
    /// 歌詞ヘッダーの高さは TableLayoutPanel の内容（クイックボタンの高さ）から
    /// 自動で決まるため、MinimumSize は設定しない。MinimumSize は下限であり、
    /// 従来の 36px は固定値ではなかったが、余裕 0 の寸法で見切れを招いていた。
    /// </summary>
    private void ApplyScaledDimensions()
    {
        var fontSize = Font.Size;
        audioFileLabel.Height = UiTheme.ScaleDimension(28, fontSize);
        audioFileLabel.Width = UiTheme.ScaleDimension(148, fontSize);
        // 入力欄幅もUIフォントサイズへ連動させる（基準値はフォント9pt時の従来値）。
        audioSourceSelector.Width = UiTheme.ScaleDimension(190, fontSize);
        labelBox.Width = UiTheme.ScaleDimension(76, fontSize);
        kindBox.Width = UiTheme.ScaleDimension(64, fontSize);
        prevBox.Width = UiTheme.ScaleDimension(44, fontSize);
        nextBox.Width = UiTheme.ScaleDimension(44, fontSize);
        pitchBox.Width = UiTheme.ScaleDimension(50, fontSize);
        cueBox.Width = UiTheme.ScaleDimension(58, fontSize);
        useCountBox.Width = UiTheme.ScaleDimension(52, fontSize);
        memoBox.Width = UiTheme.ScaleDimension(96, fontSize);
        ApplyZoomButtonSizes();
        // ヘッダー高さと歌詞欄の最低高さが変わるため、最小高さを再計算する。
        applyCutSplitterLayout?.Invoke();
    }

    /// <summary>
    /// ズームボタンの幅・高さをUIフォントサイズへ連動させる（基準28×23px）。
    /// 記号だけの小ボタンであるため、汎用ボタンの最小寸法より優先して固定する。
    /// </summary>
    private void ApplyZoomButtonSizes()
    {
        var width = UiTheme.ScaleDimension(28, Font.Size);
        var height = UiTheme.ScaleDimension(24, Font.Size);
        foreach (var button in new[] { rowZoomOutButton, rowZoomInButton, amplitudeZoomOutButton, amplitudeZoomInButton })
        {
            button.Padding = Padding.Empty;
            button.TextAlign = ContentAlignment.MiddleCenter;
            button.Anchor = AnchorStyles.Left;
            button.Margin = new Padding(2, 0, 2, 0);
            button.MinimumSize = new Size(width, height);
            button.Size = new Size(width, height);
        }
    }

    private void BuildUi()
    {
        var cutLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, BackColor = UiTheme.AppBackground };
        cutLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        cutLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        cutLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var header = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            BackColor = UiTheme.SurfacePanel,
            Padding = new Padding(4, 2, 4, 2)
        };
        UiControlHelpers.StyleInput(audioSourceSelector);
        audioSourceSelector.SelectedIndexChanged += (_, _) => SelectAudioSource();
        audioFileLabel.Width = 148;
        audioFileLabel.ForeColor = UiTheme.TextMuted;
        UiControlHelpers.StyleButton(rowZoomOutButton);
        UiControlHelpers.StyleButton(rowZoomInButton);
        UiControlHelpers.StyleButton(amplitudeZoomOutButton);
        UiControlHelpers.StyleButton(amplitudeZoomInButton);
        ApplyZoomButtonSizes();
        rowZoomOutButton.Click += (_, _) => waveform.ZoomOut();
        rowZoomInButton.Click += (_, _) => waveform.ZoomIn();
        amplitudeZoomOutButton.Click += (_, _) => waveform.ZoomAmplitudeOut();
        amplitudeZoomInButton.Click += (_, _) => waveform.ZoomAmplitudeIn();
        audioSourceSelector.Anchor = AnchorStyles.Left;
        audioSourceSelector.Margin = new Padding(2, 0, 4, 0);
        audioFileLabel.Anchor = AnchorStyles.Left;
        audioFileLabel.Margin = new Padding(2, 0, 6, 0);
        lyricProgress.Anchor = AnchorStyles.Left;
        lyricProgress.Margin = new Padding(2, 0, 8, 0);
        lyricProgress.Padding = Padding.Empty;
        rowDurationLabel.Anchor = AnchorStyles.Left;
        rowDurationLabel.Margin = new Padding(2, 0, 2, 0);
        rowDurationLabel.Padding = Padding.Empty;
        amplitudeLabel.Anchor = AnchorStyles.Left;
        amplitudeLabel.Margin = new Padding(2, 0, 2, 0);
        amplitudeLabel.Padding = Padding.Empty;
        header.Controls.Add(audioSourceSelector);
        header.Controls.Add(audioFileLabel);
        header.Controls.Add(lyricProgress);
        header.Controls.Add(new Label { Text = "横ズーム", AutoSize = true, ForeColor = UiTheme.TextMuted, Anchor = AnchorStyles.Left, Margin = new Padding(6, 0, 2, 0), Padding = Padding.Empty, TextAlign = ContentAlignment.MiddleLeft });
        header.Controls.Add(rowZoomOutButton);
        header.Controls.Add(rowDurationLabel);
        header.Controls.Add(rowZoomInButton);
        header.Controls.Add(new Label { Text = "振幅", AutoSize = true, ForeColor = UiTheme.TextMuted, Anchor = AnchorStyles.Left, Margin = new Padding(8, 0, 2, 0), Padding = Padding.Empty, TextAlign = ContentAlignment.MiddleLeft });
        header.Controls.Add(amplitudeZoomOutButton);
        header.Controls.Add(amplitudeLabel);
        header.Controls.Add(amplitudeZoomInButton);

        var lyricPanel = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.SurfacePanel, Padding = new Padding(4, 2, 4, 2) };
        // Panel では Dock=Right の子の高さが親の AutoSize 高さへ寄与せず、
        // クイックボタンの下端が切れていた。TableLayoutPanel（2 列 1 行）に変え、
        // 行の高さを内容から自動で決めることでボタンの 4 辺を表示する。
        var lyricHeader = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 1,
            Padding = new Padding(0, 0, 0, 2),
            BackColor = UiTheme.SurfacePanel
        };
        lyricHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        lyricHeader.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        lyricHeader.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        lyricHeader.Controls.Add(new Label
        {
            Text = "歌詞（ひらがな・カタカナ / 「息」「br」対応）",
            Dock = DockStyle.Fill,
            ForeColor = UiTheme.TextMuted,
            TextAlign = ContentAlignment.MiddleLeft
        }, 0, 0);
        var lyricQuickButtons = new FlowLayoutPanel
        {
            Dock = DockStyle.None,
            Anchor = AnchorStyles.Right,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            BackColor = UiTheme.SurfacePanel,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        UiControlHelpers.AddQuickLyricButton(lyricQuickButtons, "+ 息", OnQuickBreathClicked);
        UiControlHelpers.AddQuickLyricButton(lyricQuickButtons, "→ わ", () => ApplyQuickLyricReplacement("わ"));
        UiControlHelpers.AddQuickLyricButton(lyricQuickButtons, "→ お", () => ApplyQuickLyricReplacement("お"));
        UiControlHelpers.AddQuickLyricButton(lyricQuickButtons, "→ を", () => ApplyQuickLyricReplacement("を"));
        UiControlHelpers.AddQuickLyricButton(lyricQuickButtons, "Del", () => ApplyQuickLyricReplacement(string.Empty));
        lyricHeader.Controls.Add(lyricQuickButtons, 1, 0);
        lyricInputBox.TextChanged += (_, _) => OnLyricInputChanged();
        lyricInputBox.Leave += (_, _) =>
        {
            hasSavedLyricSelection = true;
            savedLyricSelectionStart = lyricInputBox.SelectionStart;
            savedLyricSelectionLength = lyricInputBox.SelectionLength;
            CommitPendingLyricEdit();
        };
        lyricInputBox.Enter += (_, _) => hasSavedLyricSelection = false;
        lyricPanel.Controls.Add(lyricInputBox);
        lyricPanel.Controls.Add(lyricHeader);

        var cutToolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            BackColor = UiTheme.SurfacePanel,
            Padding = new Padding(2, 2, 2, 2),
            Margin = Padding.Empty
        };
        UiControlHelpers.AddButton(cutToolbar, "再生 (Space)", () => PlayRequested?.Invoke());
        UiControlHelpers.AddButton(cutToolbar, "登録 (Shift)", AddPhoneme, primary: true);
        UiControlHelpers.AddButton(cutToolbar, "更新", () => EntryEditRequested?.Invoke());
        UiControlHelpers.AddButton(cutToolbar, "削除", () => EntryDeleteRequested?.Invoke());
        UiControlHelpers.AddButton(cutToolbar, "★", ToggleFavorite);
        UiControlHelpers.AddButton(cutToolbar, "音程推定", FillPitchEstimate);
        UiControlHelpers.AddButton(cutToolbar, "Undo", () => UndoRequested?.Invoke());
        UiControlHelpers.AddButton(cutToolbar, "Redo", () => RedoRequested?.Invoke());
        UiControlHelpers.StyleInput(labelBox);
        UiControlHelpers.StyleInput(kindBox);
        UiControlHelpers.StyleInput(prevBox);
        UiControlHelpers.StyleInput(nextBox);
        UiControlHelpers.StyleInput(pitchBox);
        UiControlHelpers.StyleInput(cueBox);
        UiControlHelpers.StyleInput(useCountBox);
        UiControlHelpers.StyleInput(memoBox);
        UiControlHelpers.AddLabeledControl(cutToolbar, "発音", labelBox);
        UiControlHelpers.AddLabeledControl(cutToolbar, "種別", kindBox);
        UiControlHelpers.AddLabeledControl(cutToolbar, "前母音", prevBox);
        UiControlHelpers.AddLabeledControl(cutToolbar, "次子音", nextBox);
        UiControlHelpers.AddLabeledControl(cutToolbar, "音程", pitchBox);
        UiControlHelpers.AddLabeledControl(cutToolbar, "cue(s)", cueBox);
        UiControlHelpers.AddLabeledControl(cutToolbar, "回数", useCountBox);
        UiControlHelpers.AddLabeledControl(cutToolbar, "メモ", memoBox);

        var cutTopArea = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.SurfacePanel };
        cutTopArea.Controls.Add(lyricPanel);
        cutTopArea.Controls.Add(cutToolbar);

        var cutSplitContainer = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            BackColor = UiTheme.GridLine,
            SplitterWidth = 4,
            FixedPanel = FixedPanel.Panel1
        };
        // ユーザーがドラッグした希望位置を保持する。初期値は保存値、無ければ118。
        // リサイズ時は表示位置ではなく希望位置を基準に再計算するため、
        // ウィンドウを小さくして最小サイズで寄せられた位置は、大きくしたときに希望位置へ復帰する。
        var desiredSplitterDistance = session.Settings.AudioCutSplitterDistance ?? 118;
        var splitterInitialized = false;
        var suppressSplitterMoved = false;
        // ツールバーの折り返しで高さが変わるため、Panel1 の最小高さは実寸から求める。
        // 希望位置（desiredSplitterDistance）は書き換えず、表示位置だけを最小値で押し上げる。
        void ApplyCutSplitterLayout()
        {
            const int desiredPanel2Min = 160;
            var available = cutSplitContainer.Height - cutSplitContainer.SplitterWidth;
            if (available < 96 + desiredPanel2Min)
                return;

            var requiredPanel1Min = ComputePanel1MinSize(
                cutToolbar.Height,
                lyricHeader.Height,
                UiTheme.ScaleDimension(40, Font.Size),
                lyricPanel.Padding.Vertical);
            var effectivePanel1Min = Math.Min(requiredPanel1Min, available - desiredPanel2Min);

            // プログラムによる位置設定では希望位置を上書きしない。
            suppressSplitterMoved = true;
            try
            {
                if (cutSplitContainer.Panel2MinSize != desiredPanel2Min)
                    cutSplitContainer.Panel2MinSize = desiredPanel2Min;
                // 最小値を下げる場合は先に下げ、上げる場合は表示位置を先に寄せる
                // （SplitterDistance のクランプと競合しない順序にする）。
                if (effectivePanel1Min < cutSplitContainer.Panel1MinSize)
                    cutSplitContainer.Panel1MinSize = effectivePanel1Min;

                var displayDistance = ComputeSplitterDistance(desiredSplitterDistance, available, effectivePanel1Min, desiredPanel2Min);
                if (cutSplitContainer.SplitterDistance != displayDistance)
                    cutSplitContainer.SplitterDistance = displayDistance;
                if (cutSplitContainer.Panel1MinSize != effectivePanel1Min)
                    cutSplitContainer.Panel1MinSize = effectivePanel1Min;
                splitterInitialized = true;
            }
            finally
            {
                suppressSplitterMoved = false;
            }
        }

        applyCutSplitterLayout = ApplyCutSplitterLayout;
        cutSplitContainer.SizeChanged += (_, _) => ApplyCutSplitterLayout();
        cutSplitContainer.HandleCreated += (_, _) => UiControlHelpers.PostToUi(cutSplitContainer, ApplyCutSplitterLayout);
        cutToolbar.SizeChanged += (_, _) => ApplyCutSplitterLayout();
        lyricHeader.SizeChanged += (_, _) => ApplyCutSplitterLayout();
        cutSplitContainer.SplitterMoved += (_, _) =>
        {
            if (!splitterInitialized || suppressSplitterMoved)
                return;

            desiredSplitterDistance = cutSplitContainer.SplitterDistance;
            session.Settings.AudioCutSplitterDistance = desiredSplitterDistance;
        };
        cutSplitContainer.Panel1.Controls.Add(cutTopArea);
        waveform.Dock = DockStyle.Fill;
        cutSplitContainer.Panel2.Controls.Add(waveform);

        cutLayout.Controls.Add(header, 0, 0);
        cutLayout.Controls.Add(cutSplitContainer, 0, 1);
        Controls.Add(cutLayout);
        cueBox.TextChanged += (_, _) =>
        {
            if (!suppressCueBoxChange)
                cueBoxModifiedByUser = true;
        };
        waveform.SelectionChanged += (_, _) =>
        {
            if (suppressWaveformSelection)
                return;
            if (waveform.SelectionEnd <= waveform.SelectionStart && session.SelectedPhonemeId.HasValue)
            {
                session.SelectedPhonemeId = null;
                waveform.SelectPhoneme(null);
                GridSelectionSyncRequested?.Invoke(null);
                NavBadgeRefreshRequested?.Invoke();
            }
            pitchBox.Clear();
            SetCueBoxValue(waveform.SelectionStart, userModified: false);
            StatusRefreshRequested?.Invoke();
        };
        waveform.SelectionPlayRequested += (_, _) => PlayRequested?.Invoke();
        waveform.PhonemeSelected += (_, args) => OnWaveformPhonemeSelected(args.Entry);
        waveform.PhonemePlayRequested += (_, args) =>
        {
            OnWaveformPhonemeSelected(args.Entry);
            PlayRequested?.Invoke();
        };
        waveform.PhonemeBoundaryEdited += (_, args) => OnWaveformBoundaryEdited(args);
        waveform.RowDurationChanged += (_, _) =>
        {
            session.Settings.WaveformRowDurationSeconds = waveform.RowDurationSeconds;
            UpdateZoomLabels();
        };
        waveform.AmplitudeScaleChanged += (_, _) =>
        {
            session.Settings.WaveformAmplitudeScale = waveform.AmplitudeScale;
            UpdateZoomLabels();
            AmplitudeScaleChanged?.Invoke(waveform.AmplitudeScale);
        };
        ApplyTabOrderAndAccessibleNames(header, lyricPanel, lyricHeader, lyricQuickButtons, cutTopArea, cutToolbar, cutSplitContainer, cutLayout);
        ApplyScaledDimensions();

    }

    /// <summary>
    /// タブ順序を操作順（音源選択 → 歌詞 → ツールバー → 波形）に整え、
    /// アイコンのみのボタンと入力欄へ読み上げ用の名前を付ける。
    /// </summary>
    private void ApplyTabOrderAndAccessibleNames(
        FlowLayoutPanel header,
        Panel lyricPanel,
        TableLayoutPanel lyricHeader,
        FlowLayoutPanel lyricQuickButtons,
        Panel cutTopArea,
        FlowLayoutPanel cutToolbar,
        SplitContainer cutSplitContainer,
        TableLayoutPanel cutLayout)
    {
        cutLayout.TabIndex = 0;
        header.TabIndex = 0;
        cutSplitContainer.TabIndex = 1;
        cutSplitContainer.Panel1.TabIndex = 0;
        cutSplitContainer.Panel2.TabIndex = 1;
        cutTopArea.TabIndex = 0;
        lyricPanel.TabIndex = 0;
        cutToolbar.TabIndex = 1;
        lyricHeader.TabIndex = 0;
        lyricQuickButtons.TabIndex = 0;
        lyricInputBox.TabIndex = 1;
        waveform.TabIndex = 0;

        audioSourceSelector.TabIndex = 0;
        rowZoomOutButton.TabIndex = 1;
        rowZoomInButton.TabIndex = 2;
        amplitudeZoomOutButton.TabIndex = 3;
        amplitudeZoomInButton.TabIndex = 4;
        audioFileLabel.TabStop = false;
        lyricProgress.TabStop = false;
        rowDurationLabel.TabStop = false;
        amplitudeLabel.TabStop = false;

        audioSourceSelector.AccessibleName = "音源選択";
        rowZoomOutButton.AccessibleName = "横ズーム縮小（1段幅を広げる）";
        rowZoomInButton.AccessibleName = "横ズーム拡大（1段幅を狭める）";
        amplitudeZoomOutButton.AccessibleName = "振幅ズーム縮小";
        amplitudeZoomInButton.AccessibleName = "振幅ズーム拡大";
        rowDurationLabel.AccessibleName = "1段の時間幅";
        amplitudeLabel.AccessibleName = "振幅倍率";
        lyricInputBox.AccessibleName = "歌詞入力";
        labelBox.AccessibleName = "発音";
        kindBox.AccessibleName = "種別";
        prevBox.AccessibleName = "前母音";
        nextBox.AccessibleName = "次子音";
        pitchBox.AccessibleName = "音程（MIDIノート番号）";
        cueBox.AccessibleName = "cue位置（秒）";
        useCountBox.AccessibleName = "使用回数";
        memoBox.AccessibleName = "メモ";

        var quickButtonNames = new[]
        {
            "歌詞に息を挿入",
            "現在のモーラをわに置換",
            "現在のモーラをおに置換",
            "現在のモーラををに置換",
            "現在のモーラを削除"
        };
        var quickButtons = lyricQuickButtons.Controls.OfType<Button>().ToList();
        for (var index = 0; index < quickButtons.Count; index++)
        {
            quickButtons[index].TabIndex = index;
            if (index < quickButtonNames.Length)
                quickButtons[index].AccessibleName = quickButtonNames[index];
        }

        var toolbarButtonNames = new Dictionary<string, string>
        {
            ["再生 (Space)"] = "選択範囲を再生",
            ["登録 (Shift)"] = "音素を登録",
            ["更新"] = "選択音素を更新",
            ["削除"] = "選択音素を削除",
            ["★"] = "お気に入り切り替え",
            ["音程推定"] = "選択範囲の音程を推定",
            ["Undo"] = "元に戻す",
            ["Redo"] = "やり直し"
        };
        var toolbarTabIndex = 0;
        foreach (Control control in cutToolbar.Controls)
        {
            if (control is Label)
            {
                control.TabStop = false;
                continue;
            }

            control.TabIndex = toolbarTabIndex++;
            if (control is Button button && toolbarButtonNames.TryGetValue(button.Text, out var accessibleName))
                button.AccessibleName = accessibleName;
        }
    }

    public void SetWave(WaveFile wave)
    {
        waveform.SetWave(wave);
        audioFileLabel.Text = $"{wave.DurationSeconds:0.0}s / {wave.SampleRate / 1000.0:0.#}kHz / {wave.BitsPerSample}bit";
    }

    public void ClearWave(string labelText)
    {
        waveform.ClearWave();
        audioFileLabel.Text = labelText;
    }

    public void SetWaveformPlaybackPosition(double? seconds) => waveform.SetPlaybackPosition(seconds);

    public void InvalidateWaveform() => waveform.Invalidate();

    public void ClearEntryBoxes()
    {
        pitchBox.Clear();
        SetCueBoxValue(0, userModified: false);
        memoBox.Clear();
        useCountBox.Value = 0;
    }

    public void SetUseCount(int value) =>
        useCountBox.Value = Math.Clamp(value, (int)useCountBox.Minimum, (int)useCountBox.Maximum);

    public void SyncEntryBoxesFromGrid(PhonemeEntry entry)
    {
        memoBox.Text = entry.Memo;
        SetUseCount(entry.UseCount);
    }

    protected override void Dispose(bool disposing)
    {
        // 子コントロール破棄中の描画が破棄済みフォントを参照しないよう、
        // 参照だけ先に保持し、破棄は base.Dispose の後で行う。
        var lyricFont = disposing ? lyricInputBox.Font : null;
        base.Dispose(disposing);
        lyricFont?.Dispose();
    }

    private readonly WaveformPanel waveform = new() { Dock = DockStyle.Fill };

    private readonly TextBox labelBox = new() { Width = 76 };

    private readonly ComboBox kindBox = new() { Width = 64, DropDownStyle = ComboBoxStyle.DropDownList };

    private readonly TextBox prevBox = new() { Width = 44 };

    private readonly TextBox nextBox = new() { Width = 44 };

    private readonly TextBox pitchBox = new() { Width = 50 };

    private readonly TextBox cueBox = new() { Width = 58 };

    private readonly TextBox memoBox = new() { Width = 96 };

    private readonly NumericUpDown useCountBox = new() { Width = 52, Minimum = 0, Maximum = int.MaxValue };

    private readonly TextBox lyricInputBox = new() { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true, BackColor = UiTheme.InputBackground, ForeColor = UiTheme.TextPrimary, BorderStyle = BorderStyle.FixedSingle, Font = UiTheme.CreateFont(1f) };

    private readonly Button rowZoomOutButton = new() { Text = "−", Width = 28, AutoSize = false };

    private readonly Button rowZoomInButton = new() { Text = "＋", Width = 28, AutoSize = false };

    private readonly Label rowDurationLabel = new() { AutoSize = true, ForeColor = UiTheme.TextPrimary, Padding = new Padding(2, 6, 2, 0), Text = "1行＝5.0秒" };

    private readonly Button amplitudeZoomOutButton = new() { Text = "−", Width = 28, AutoSize = false };

    private readonly Button amplitudeZoomInButton = new() { Text = "＋", Width = 28, AutoSize = false };

    private readonly Label amplitudeLabel = new() { AutoSize = true, ForeColor = UiTheme.TextPrimary, Padding = new Padding(2, 6, 2, 0), Text = "振幅×1.0" };

    private readonly ComboBox audioSourceSelector = new() { Width = 190, DropDownStyle = ComboBoxStyle.DropDownList };

    private readonly Label lyricProgress = new() { AutoSize = true, Text = "歌詞: 未登録" };

    private readonly Label audioFileLabel = new() { Text = "音声ファイル未選択", AutoEllipsis = true, Width = 300, Height = 28, TextAlign = ContentAlignment.MiddleLeft };

    private bool suppressWaveformSelection;

    private bool suppressLyricInputChange;

    private bool hasPendingLyricEdit;

    private bool hasSavedLyricSelection;

    private int savedLyricSelectionStart;

    private int savedLyricSelectionLength;

    private bool cueBoxModifiedByUser;

    private bool suppressCueBoxChange;

    private bool suppressAudioSourceSelection;

    private sealed record AudioSourceChoice(AudioSourceInfo Source, string DisplayName);

    private void OnLyricInputChanged()
    {
        if (suppressLyricInputChange)
            return;

        hasPendingLyricEdit = true;
        session.LyricUnits = session.ParseLyrics(lyricInputBox.Text).ToList();
        session.LyricIndex = session.FindNextUnassignedLyricPosition();
        UpdateLyricProgress();
    }

    private void OnQuickBreathClicked()
    {
        if (session.Wave is not null && waveform.SelectionEnd > waveform.SelectionStart)
        {
            InsertBreath();
            return;
        }

        CommitPendingLyricEdit();
        var span = session.FindLyricMoraSpan(lyricInputBox.Text, session.LyricIndex);
        UndoSnapshotRequested?.Invoke();
        var updatedText = span is { } target
            ? lyricInputBox.Text.Insert(target.StartIndex, "息")
            : lyricInputBox.Text + "息";
        LyricCommitted?.Invoke(updatedText);
        ProjectDirty?.Invoke();
        StatusMessage?.Invoke("歌詞に「息」を挿入しました。");
    }

    private void ApplyQuickLyricReplacement(string replacement)
    {
        CommitPendingLyricEdit();
        var currentText = lyricInputBox.Text;
        string updatedText;

        var useBoxSelection = lyricInputBox.Focused || hasSavedLyricSelection;
        var selStart = Math.Clamp(lyricInputBox.Focused ? lyricInputBox.SelectionStart : savedLyricSelectionStart, 0, currentText.Length);
        var selLength = Math.Clamp(lyricInputBox.Focused ? lyricInputBox.SelectionLength : savedLyricSelectionLength, 0, currentText.Length - selStart);
        hasSavedLyricSelection = false;

        if (useBoxSelection && selLength > 0)
        {
            updatedText = currentText.Remove(selStart, selLength).Insert(selStart, replacement);
        }
        else if (useBoxSelection && currentText.Length > 0)
        {
            var (elemStart, elemLength) = FindTextElementSpan(currentText, selStart, preferPrevious: replacement.Length == 0 && selStart > 0);
            if (elemLength == 0)
                return;
            updatedText = currentText.Remove(elemStart, elemLength).Insert(elemStart, replacement);
        }
        else
        {
            var span = session.FindLyricMoraSpan(currentText, session.LyricIndex);
            if (span is not { } target)
            {
                if (replacement.Length == 0)
                    return;
                updatedText = currentText + replacement;
            }
            else
            {
                updatedText = currentText.Remove(target.StartIndex, target.Length).Insert(target.StartIndex, replacement);
            }
        }

        if (string.Equals(updatedText, currentText, StringComparison.Ordinal))
            return;

        UndoSnapshotRequested?.Invoke();
        LyricCommitted?.Invoke(updatedText);
        ProjectDirty?.Invoke();
        StatusMessage?.Invoke(replacement.Length == 0
            ? "歌詞の該当文字を削除しました。"
            : $"歌詞を「{replacement}」へ更新しました。");
    }

    private static (int Start, int Length) FindTextElementSpan(string text, int caret, bool preferPrevious)
    {
        if (text.Length == 0)
            return (0, 0);

        var enumerator = StringInfo.GetTextElementEnumerator(text);
        var lastStart = 0;
        var lastLength = 0;
        while (enumerator.MoveNext())
        {
            var elemStart = enumerator.ElementIndex;
            var elemLength = enumerator.GetTextElement().Length;
            if (preferPrevious && elemStart + elemLength >= caret && elemStart < caret)
                return (elemStart, elemLength);
            if (!preferPrevious && elemStart <= caret && caret < elemStart + elemLength)
                return (elemStart, elemLength);
            lastStart = elemStart;
            lastLength = elemLength;
        }

        return (lastStart, lastLength);
    }

    public void CommitPendingLyricEdit()
    {
        if (!hasPendingLyricEdit)
            return;

        hasPendingLyricEdit = false;
        var newLyrics = lyricInputBox.Text.Trim();
        if (string.Equals(newLyrics, session.ActiveLyrics, StringComparison.Ordinal))
            return;

        UndoSnapshotRequested?.Invoke();
        LyricCommitted?.Invoke(newLyrics);
        ProjectDirty?.Invoke();
    }

    private void UpdateZoomLabels()
    {
        rowDurationLabel.Text = $"1行＝{waveform.RowDurationSeconds.ToString("0.0#", CultureInfo.InvariantCulture)}秒";
        amplitudeLabel.Text = $"振幅×{waveform.AmplitudeScale.ToString("0.0#", CultureInfo.InvariantCulture)}";
        rowZoomInButton.Enabled = waveform.RowDurationSeconds > AppSettings.MinWaveformRowDurationSeconds + 1e-9;
        rowZoomOutButton.Enabled = waveform.RowDurationSeconds < AppSettings.MaxWaveformRowDurationSeconds - 1e-9;
        amplitudeZoomInButton.Enabled = waveform.AmplitudeScale < AppSettings.MaxWaveformAmplitudeScale - 1e-9;
        amplitudeZoomOutButton.Enabled = waveform.AmplitudeScale > AppSettings.MinWaveformAmplitudeScale + 1e-9;
    }

    public void UpdateLyricProgress()
    {
        if (session.LyricUnits.Count == 0)
        {
            labelBox.Clear();
            lyricProgress.Text = "歌詞: 未登録";
            return;
        }

        if (session.LyricIndex >= session.LyricUnits.Count)
        {
            labelBox.Clear();
            lyricProgress.Text = $"歌詞: 完了 ({session.LyricUnits.Count}/{session.LyricUnits.Count}モーラ)";
            return;
        }

        var current = session.LyricUnits[session.LyricIndex];
        labelBox.Text = current.Text;
        var hint = string.Empty;
        if (current.Text == "ん")
        {
            var nextUnit = session.LyricIndex + 1 < session.LyricUnits.Count ? session.LyricUnits[session.LyricIndex + 1] : null;
            var allophone = JapaneseMoraParser.GetMoraicNasalAllophone(nextUnit?.Consonant, nextUnit?.Vowel);
            var tag = JapaneseMoraParser.FormatNasalAllophoneLabel(allophone);
            if (!string.IsNullOrEmpty(tag))
                hint = $" {tag}";
        }
        else if (JapaneseMoraParser.IsVoicedConsonant(current.Consonant))
        {
            hint = " (有声)";
        }
        lyricProgress.Text = $"歌詞 {session.LyricIndex + 1}/{session.LyricUnits.Count}モーラ: {current.Text}{hint}";
    }

    public void AddPhoneme()
    {
        CommitPendingLyricEdit();
        if (session.LyricIndex < session.LyricUnits.Count && session.LyricUnits[session.LyricIndex].IsBreath)
        {
            InsertBreath();
            return;
        }
        if (!HasValidSelection())
            return;
        if (!TryGetPitch(out var pitchMidi, out var pitchHz))
            return;
        if (!TryGetCue(out var cueSeconds))
            return;

        UndoSnapshotRequested?.Invoke();
        var label = string.IsNullOrWhiteSpace(labelBox.Text) ? "(未設定)" : labelBox.Text.Trim();
        session.Project.Phonemes.Add(new PhonemeEntry
        {
            Label = label,
            Pronunciation = label,
            FileName = session.ActiveAudioPath is null ? string.Empty : Path.GetFileNameWithoutExtension(session.ActiveAudioPath),
            SourceAudioPath = session.ActiveAudioPath ?? session.Project.AudioFilePath ?? string.Empty,
            Consonant = ExtractConsonant(label),
            Vowel = ExtractVowel(label),
            Kind = ParseKind(),
            PreviousVowel = prevBox.Text.Trim(),
            NextConsonant = nextBox.Text.Trim(),
            LyricPosition = session.LyricIndex < session.LyricUnits.Count ? session.LyricIndex : null,
            StartSeconds = waveform.SelectionStart,
            CueSeconds = cueSeconds,
            EndSeconds = waveform.SelectionEnd,
            PitchHz = pitchHz,
            PitchMidi = pitchMidi,
            PitchSortValue = pitchMidi
        });
        if (session.LyricIndex < session.LyricUnits.Count)
        {
            session.AssignLyricPosition(session.Project.Phonemes[^1], session.LyricIndex);
            session.LyricIndex = session.FindNextUnassignedLyricPosition();
        }
        session.SelectedPhonemeId = null;
        UpdateLyricProgress();
        session.CandidateEntries = null;
        ProjectDirty?.Invoke();
        FilterRefreshRequested?.Invoke();
        AudioSourceListRefreshRequested?.Invoke();
    }

    private void ToggleFavorite()
    {
        var entry = SelectedEntryProvider?.Invoke();
        if (entry is null)
        {
            MessageBox.Show(OwnerWindow, "お気に入りにする音素を一覧から選択してください。", "音素未選択", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        UndoSnapshotRequested?.Invoke();
        entry.IsFavorite = !entry.IsFavorite;
        ProjectDirty?.Invoke();
        FilterRefreshRequested?.Invoke();
    }

    private void InsertBreath()
    {
        CommitPendingLyricEdit();
        if (!HasValidSelection())
            return;

        UndoSnapshotRequested?.Invoke();
        var breath = new PhonemeEntry
        {
            Label = "br",
            Pronunciation = "息",
            IsBreath = true,
            Kind = VoiceUnitKind.Other,
            FileName = session.ActiveAudioPath is null ? string.Empty : Path.GetFileNameWithoutExtension(session.ActiveAudioPath),
            SourceAudioPath = session.ActiveAudioPath ?? session.Project.AudioFilePath ?? string.Empty,
            LyricPosition = session.LyricIndex < session.LyricUnits.Count && session.LyricUnits[session.LyricIndex].IsBreath ? session.LyricIndex : null,
            StartSeconds = waveform.SelectionStart,
            CueSeconds = waveform.SelectionStart,
            EndSeconds = waveform.SelectionEnd
        };
        session.Project.Phonemes.Add(breath);
        if (session.LyricIndex < session.LyricUnits.Count && session.LyricUnits[session.LyricIndex].IsBreath)
        {
            session.AssignLyricPosition(breath, session.LyricIndex);
            session.LyricIndex = session.FindNextUnassignedLyricPosition();
        }
        session.SelectedPhonemeId = null;
        UpdateLyricProgress();
        session.CandidateEntries = null;
        ProjectDirty?.Invoke();
        FilterRefreshRequested?.Invoke();
        AudioSourceListRefreshRequested?.Invoke();
    }

    public bool HasValidSelection()
    {
        if (session.Wave is null || waveform.SelectionEnd <= waveform.SelectionStart)
        {
            MessageBox.Show(OwnerWindow, "音声を開き、波形上で範囲を選択してください。", "範囲未選択", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }

        return true;
    }

    public bool TryGetPitch(out double? midi, out double? hertz)
    {
        midi = null;
        hertz = null;
        if (!string.IsNullOrWhiteSpace(pitchBox.Text))
        {
            if (!double.TryParse(pitchBox.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var enteredMidi)
                || !double.IsFinite(enteredMidi)
                || enteredMidi is < 0 or > 127)
            {
                MessageBox.Show(OwnerWindow, "音程は0～127のMIDIノート番号で入力してください。", "音程の入力エラー", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                pitchBox.Focus();
                return false;
            }

            midi = enteredMidi;
            hertz = 440 * Math.Pow(2, (enteredMidi - 69) / 12);
            return true;
        }

        hertz = EstimatePitchHz();
        if (hertz.HasValue)
            midi = 69 + 12 * Math.Log2(hertz.Value / 440);
        return true;
    }

    private void SetCueBoxValue(double seconds, bool userModified)
    {
        suppressCueBoxChange = true;
        try
        {
            cueBox.Text = seconds.ToString("0.000", CultureInfo.CurrentCulture);
            cueBoxModifiedByUser = userModified;
        }
        finally
        {
            suppressCueBoxChange = false;
        }
    }

    public bool TryGetCue(out double cueSeconds)
    {
        if (!cueBoxModifiedByUser)
        {
            cueSeconds = waveform.SelectionStart;
            return true;
        }

        const double roundingTolerance = 0.001;
        if (!double.TryParse(cueBox.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var enteredCue)
            || !double.IsFinite(enteredCue)
            || enteredCue < waveform.SelectionStart - roundingTolerance
            || enteredCue > waveform.SelectionEnd + roundingTolerance)
        {
            MessageBox.Show(OwnerWindow, "cueは選択範囲の開始から終了までの秒数で入力してください。", "cueの入力エラー", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            cueBox.Focus();
            cueSeconds = 0;
            return false;
        }

        cueSeconds = Math.Clamp(enteredCue, waveform.SelectionStart, waveform.SelectionEnd);
        return true;
    }

    private double? EstimatePitchHz() => session.Wave is null
        ? null
        : PitchEstimator.EstimatePitchHz(session.Wave, waveform.SelectionStart, waveform.SelectionEnd);

    private int pitchEstimateGeneration;

    private void FillPitchEstimate()
    {
        if (!HasValidSelection() || session.Wave is null)
            return;

        var wave = session.Wave;
        var start = waveform.SelectionStart;
        var end = waveform.SelectionEnd;
        var generation = ++pitchEstimateGeneration;
        StatusMessage?.Invoke("音程を推定しています…");
        _ = FillPitchEstimateAsync(wave, start, end, generation);
    }

    private async Task FillPitchEstimateAsync(WaveFile wave, double start, double end, int generation)
    {
        double? pitchHz;
        try
        {
            pitchHz = await BackgroundWork.RunPitchEstimateAsync(wave, start, end);
        }
        catch (Exception ex)
        {
            if (generation == pitchEstimateGeneration && !IsDisposed)
                StatusMessage?.Invoke(ErrorReporting.StatusText("音程推定に失敗しました", ex));
            return;
        }

        // 推定中に選択範囲や音源が変わっていたら、古い結果を適用しない。
        if (generation != pitchEstimateGeneration || IsDisposed
            || !ReferenceEquals(session.Wave, wave)
            || waveform.SelectionStart != start || waveform.SelectionEnd != end)
            return;

        if (pitchHz is null)
        {
            pitchBox.Clear();
            StatusMessage?.Invoke("選択範囲から有効な音程を推定できませんでした。");
            return;
        }

        var midi = 69 + 12 * Math.Log2(pitchHz.Value / 440d);
        pitchBox.Text = midi.ToString("0.##", CultureInfo.CurrentCulture);
        StatusMessage?.Invoke($"推定音程: MIDI {midi:0.##} / {pitchHz.Value:0.0} Hz（必要なら修正してください）");
    }

    private VoiceUnitKind ParseKind() => Enum.TryParse<VoiceUnitKind>(kindBox.SelectedItem?.ToString(), out var value) ? value : VoiceUnitKind.CV;

    public static string ExtractVowel(string text) => JapaneseMoraParser.Parse(text).LastOrDefault(unit => unit.Vowel.Length > 0)?.Vowel ?? string.Empty;

    public static string ExtractConsonant(string text) => JapaneseMoraParser.Parse(text).LastOrDefault(unit => unit.Consonant.Length > 0)?.Consonant ?? string.Empty;

    private void OnWaveformPhonemeSelected(PhonemeEntry entry)
    {
        session.SelectedPhonemeId = entry.Id;
        GridSelectionSyncRequested?.Invoke(entry.Id);
        LoadPhonemeEntry(entry);
        ClipGenerationRequested?.Invoke(entry);
        NavBadgeRefreshRequested?.Invoke();
        StatusMessage?.Invoke($"音素選択: {WaveformTimelineLayout.FormatBarLabel(entry)} ({entry.StartSeconds:0.000}s - {entry.EndSeconds:0.000}s)");
    }

    private void OnWaveformBoundaryEdited(PhonemeBoundaryEditedEventArgs args)
    {
        var entry = session.Project.Phonemes.FirstOrDefault(candidate => candidate.Id == args.Entry.Id);
        if (entry is null)
            return;

        UndoSnapshotRequested?.Invoke();
        entry.StartSeconds = args.NewStartSeconds;
        entry.EndSeconds = args.NewEndSeconds;
        entry.CueSeconds = Math.Clamp(entry.CueSeconds, entry.StartSeconds, entry.EndSeconds);
        session.SelectedPhonemeId = entry.Id;
        ProjectDirty?.Invoke();
        session.CandidateEntries = null;
        LoadPhonemeEntry(entry);
        ClipGenerationRequested?.Invoke(entry);
        FilterRefreshRequested?.Invoke();
        StatusMessage?.Invoke($"音素「{entry.Pronunciation}」の範囲を更新しました: {entry.StartSeconds:0.000}s - {entry.EndSeconds:0.000}s");
    }

    public void LoadPhonemeEntry(PhonemeEntry entry, bool scrollToPhoneme = false, Action? afterSelectionApplied = null)
    {
        labelBox.Text = entry.Pronunciation;
        kindBox.SelectedItem = entry.Kind.ToString();
        prevBox.Text = entry.PreviousVowel;
        nextBox.Text = entry.NextConsonant;
        pitchBox.Text = entry.PitchMidi?.ToString("0.##", CultureInfo.CurrentCulture) ?? string.Empty;
        SetCueBoxValue(entry.CueSeconds, userModified: Math.Abs(entry.CueSeconds - entry.StartSeconds) > 0.0005);
        memoBox.Text = entry.Memo;
        useCountBox.Value = Math.Clamp(entry.UseCount, (int)useCountBox.Minimum, (int)useCountBox.Maximum);

        var entryId = entry.Id;
        void ApplySelection()
        {
            if (session.SelectedPhonemeId != entryId)
                return;

            suppressWaveformSelection = true;
            try
            {
                waveform.SetSelection(entry.StartSeconds, entry.EndSeconds);
            }
            finally
            {
                suppressWaveformSelection = false;
            }
            waveform.SelectPhoneme(entryId, scrollToPhoneme);
            StatusRefreshRequested?.Invoke();
            afterSelectionApplied?.Invoke();
        }

        if (!string.IsNullOrWhiteSpace(entry.SourceAudioPath))
            AudioLoadRequested?.Invoke(entry.SourceAudioPath, ApplySelection);
        else
            ApplySelection();
    }

    public void RefreshAudioCutTimeline(Guid? selectedEntryId)
    {
        var normalizedActivePath = AudioPaths.Normalize(session.ActiveAudioPath);
        var timelineEntries = string.IsNullOrWhiteSpace(session.ActiveAudioPath)
            ? []
            : session.Project.Phonemes
                .Where(entry => AudioPaths.SameAsNormalized(entry.SourceAudioPath, normalizedActivePath))
                .OrderBy(entry => entry.StartSeconds)
                .ThenBy(entry => entry.EndSeconds)
                .ToList();

        var validSelection = selectedEntryId is { } id && timelineEntries.Any(entry => entry.Id == id)
            ? selectedEntryId
            : null;
        waveform.SetPhonemes(timelineEntries, validSelection);
    }

    private void SelectAudioSource()
    {
        if (suppressAudioSourceSelection || audioSourceSelector.SelectedItem is not AudioSourceChoice choice
            || string.IsNullOrWhiteSpace(choice.Source.ResolvedPath))
            return;

        CommitPendingLyricEdit();
        AudioSourceSelected?.Invoke(choice.Source.ResolvedPath);
    }

    public void SetLyricInputText(string value)
    {
        hasPendingLyricEdit = false;
        suppressLyricInputChange = true;
        try
        {
            lyricInputBox.Text = value;
        }
        finally
        {
            suppressLyricInputChange = false;
        }
    }

    public void RefreshAudioSourceSelector(string? selectedPath)
    {
        suppressAudioSourceSelection = true;
        try
        {
            var choices = session.Project.AudioSources.Select(source =>
            {
                var fileName = Path.GetFileName(source.ResolvedPath);
                var displayName = string.IsNullOrWhiteSpace(fileName)
                    ? string.IsNullOrWhiteSpace(source.FileName) ? source.OriginalPath : source.FileName
                    : fileName;
                return new AudioSourceChoice(source, displayName);
            }).ToList();
            audioSourceSelector.DisplayMember = nameof(AudioSourceChoice.DisplayName);
            audioSourceSelector.DataSource = choices;
            var normalizedSelectedPath = AudioPaths.Normalize(selectedPath);
            audioSourceSelector.SelectedItem = string.IsNullOrWhiteSpace(selectedPath)
                ? null
                : choices.FirstOrDefault(choice => AudioPaths.SameAsNormalized(choice.Source.ResolvedPath, normalizedSelectedPath));
        }
        finally
        {
            suppressAudioSourceSelection = false;
        }

    }

    public void SelectAudioSourceItem(string? selectedPath)
    {
        suppressAudioSourceSelection = true;
        try
        {
            var choices = audioSourceSelector.Items.Cast<AudioSourceChoice>();
            var normalizedSelectedPath = AudioPaths.Normalize(selectedPath);
            audioSourceSelector.SelectedItem = string.IsNullOrWhiteSpace(selectedPath)
                ? null
                : choices.FirstOrDefault(choice => AudioPaths.SameAsNormalized(choice.Source.ResolvedPath, normalizedSelectedPath));
        }
        finally
        {
            suppressAudioSourceSelection = false;
        }

    }
}
