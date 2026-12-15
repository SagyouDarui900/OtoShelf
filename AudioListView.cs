using System.Collections.Concurrent;
using System.Globalization;
using OtoShelf.Audio;
using OtoShelf.Models;

namespace OtoShelf;

/// <summary>
/// Audio List 画面。素材フォルダー・素材一覧・ピッチプレビューの UI と処理を持つ。
/// 音声ロードや再生、プロジェクト保存はイベントで MainForm に依頼する。
/// </summary>
public sealed class AudioListView : UserControl
{
    public const string BookmarksFolderTag = "onso-db://bookmarks";

    private readonly ProjectSession session;

    public event Action<string, Action?>? AudioLoadRequested;
    public event Action<string, WaveFile, Action?>? AudioLoadWithWaveRequested;
    public event Action<AudioSourceInfo, double>? PlaySourceRequested;
    public event Action? StopPlaybackRequested;
    public event Action<double>? SeekRequested;
    public event Action? PlayButtonClicked;
    public event Action? EscapePressed;
    public event Action? UndoSnapshotRequested;
    public event Action<string>? StatusMessage;
    public event Action? RegisterFolderRequested;
    public event Action? RescanRequested;
    /// <summary>音源を一覧から除去した後に発生する（引数は除去した音源）。</summary>
    public event Action<IReadOnlyList<AudioSourceInfo>>? AudioSourcesRemoved;
    /// <summary>フォルダー登録を解除した後に発生する（引数は解除したフォルダー）。</summary>
    public event Action<string>? AudioFolderUnregistered;
    public event Action<AudioSourceInfo, PhonemeEntry>? MatchedPhonemeOpenRequested;
    public event Action<AudioSourceInfo>? OpenSelectionRequested;
    public event Action<string[]>? LibraryPathsDropped;
    public event Action? CommitLyricEditRequested;
    public event Action<string?>? AudioSourceSelectorRefreshRequested;
    public event Action<string?, string?>? AudioSourceSelectorRefreshWithFolderRequested;

    public Func<bool>? IsActivePageProvider { get; set; }
    public Func<(string? Path, double? Position)>? PlaybackStateProvider { get; set; }

    private IWin32Window OwnerWindow => (IWin32Window?)FindForm() ?? this;

    public AudioSourceInfo? SelectedLibrarySource => selectedLibrarySource;

    public AudioSourceInfo? SelectedItemSource =>
        audioListView.SelectedItems.Count > 0 ? audioListView.SelectedItems[0].Tag as AudioSourceInfo : null;

    public string? LastPreviewedAudioPath => lastPreviewedAudioPath;
    public string? SelectedFolderPath => selectedAudioFolderPath;

    private readonly ToolTip toolTip = new();

    public void ResetPreviewedPath() => lastPreviewedAudioPath = null;
    public bool PitchPreviewVisible => audioPitchPreview.Visible;
    public bool ContinuousChecked => audioListContinuousBox.Checked;
    public bool LoopChecked => audioListLoopBox.Checked;

    public bool HasTextInputFocus => audioLibrarySearch.Focused || audioSourceTags.Focused || audioSourceMemo.Focused;

    public AudioListView(ProjectSession session)
    {
        this.session = session;
        Dock = DockStyle.Fill;
        BackColor = UiTheme.AppBackground;
        BuildUi();
        UiControlHelpers.EnableDoubleBuffering(audioListView);
        UiControlHelpers.EnableDoubleBuffering(audioFolderTree);
    }

    public void SetPlayButtonPlaying(bool playing)
    {
        if (audioListPlayButton is not null)
            audioListPlayButton.Text = playing ? "■ 停止" : "▶ 再生";
    }

    public void SetPitchPlaybackPosition(double? seconds) => audioPitchPreview.SetPlaybackPosition(seconds);

    /// <summary>ピッチプレビューの振幅倍率を更新する（Audio Cut側の振幅ズームと連動）。</summary>
    public void SetPitchPreviewAmplitudeScale(double scale) => audioPitchPreview.AmplitudeScale = scale;

    public List<string> GetSelectedSourcePaths() => audioListView.SelectedItems
        .Cast<ListViewItem>()
        .Select(item => item.Tag as AudioSourceInfo)
        .Where(source => source is not null)
        .Select(source => source!.ResolvedPath)
        .Where(path => !string.IsNullOrWhiteSpace(path))
        .Select(path => path!)
        .ToList();

    public void ClearPreview()
    {
        lastPreviewedAudioPath = null;
        audioPitchPreview.SetPreview(null, null);
        audioPreviewTitle.Text = "音源未選択";
        audioPreviewStatus.Text = "音源を追加してください。";
    }

    public void FocusFolderTree() => audioFolderTree.Focus();

    private void RunObserved(Func<Task> operation)
    {
        Task task;
        try
        {
            task = operation();
        }
        catch (Exception ex)
        {
            StatusMessage?.Invoke(ErrorReporting.StatusText("処理に失敗しました", ex));
            return;
        }

        _ = task.ContinueWith(
            completedTask =>
            {
                if (completedTask.Exception?.GetBaseException() is { } error)
                    UiControlHelpers.PostToUi(this, () => StatusMessage?.Invoke(ErrorReporting.StatusText("処理に失敗しました", error)));
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            CancelAudioPitchPreview();
            thumbnailGeneration++;
            thumbnailGenerationCancellation?.Cancel();
            thumbnailGenerationCancellation?.Dispose();
            thumbnailGenerationCancellation = null;
            audioSearchDebounceTimer.Dispose();
            toolTip.Dispose();
            waveformThumbnailPen.Dispose();
            waveformThumbnailCenterPen.Dispose();
        }

        base.Dispose(disposing);
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        ApplyColumnWidths(Font.Size);
        ApplyScaledDimensions();
    }

    /// <summary>
    /// 固定寸法をUIフォントサイズへ連動させる。基準値はフォント9pt時の従来値
    /// （プレビューヘッダー高さ30、状態ラベル高さ26、素材情報パネル高さ142、
    /// その行高さ30・32とラベル列幅72）である。
    /// </summary>
    private void ApplyScaledDimensions()
    {
        var fontSize = Font.Size;
        if (previewHeaderPanel is not null)
            previewHeaderPanel.Height = UiTheme.ScaleDimension(30, fontSize);
        audioPreviewStatus.Height = UiTheme.ScaleDimension(26, fontSize);
        if (sourcePropertiesPanel is not null)
        {
            sourcePropertiesPanel.Height = UiTheme.ScaleDimension(142, fontSize);
            if (sourcePropertiesPanel.RowStyles.Count >= 3)
            {
                sourcePropertiesPanel.RowStyles[0].Height = UiTheme.ScaleDimension(30, fontSize);
                sourcePropertiesPanel.RowStyles[2].Height = UiTheme.ScaleDimension(32, fontSize);
            }
            if (sourcePropertiesPanel.ColumnStyles.Count >= 1)
                sourcePropertiesPanel.ColumnStyles[0].Width = UiTheme.ScaleDimension(72, fontSize);
        }
    }

    private void BuildUi()
    {
        ConfigureAudioListView();
        ConfigureSearchAndDrag();
        ConfigureFolderTree();
        var folderPanel = BuildFolderPanel();
        var sourceListPanel = BuildSourceListPanel();
        var preview = BuildPreviewPanel();

        // 3ペインは入れ子の SplitContainer で配置する。
        // 外側: 左=フォルダー、右=内側。内側: 左=一覧、右=プレビュー。
        // リサイズ時の位置は、保持した希望比率から再計算する（ApplyDesiredFolderDistance /
        // ApplyDesiredPreviewDistance）。最小サイズで寄せられた表示位置は希望比率を上書きしないため、
        // ウィンドウを大きく戻すと希望位置へ復帰する。FixedPanel.Panel1 は、再計算までの間に
        // SplitContainer 自身が位置を比例変更しないようにするための設定である。
        var innerSplitter = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            SplitterWidth = AudioListSplitterWidth,
            FixedPanel = FixedPanel.Panel1,
            BackColor = UiTheme.GridLine
        };
        innerSplitter.Panel1.Controls.Add(sourceListPanel);
        innerSplitter.Panel2.Controls.Add(preview);

        var outerSplitter = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            SplitterWidth = AudioListSplitterWidth,
            FixedPanel = FixedPanel.Panel1,
            BackColor = UiTheme.GridLine
        };
        outerSplitter.Panel1.Controls.Add(folderPanel);
        outerSplitter.Panel2.Controls.Add(innerSplitter);

        audioListOuterSplitter = outerSplitter;
        audioListInnerSplitter = innerSplitter;
        Controls.Add(outerSplitter);

        // タブ移動順を画面上の操作順に合わせる（フォルダー→一覧→プレビュー）。
        outerSplitter.TabIndex = 0;
        outerSplitter.Panel1.TabIndex = 0;
        outerSplitter.Panel2.TabIndex = 1;
        innerSplitter.TabIndex = 0;
        innerSplitter.Panel1.TabIndex = 0;
        innerSplitter.Panel2.TabIndex = 1;
        folderPanel.TabIndex = 0;
        sourceListPanel.TabIndex = 0;
        preview.TabIndex = 0;
        outerSplitter.AccessibleName = "フォルダー表示幅の調整";
        innerSplitter.AccessibleName = "プレビュー表示幅の調整";

        // 最小サイズと初期位置は、実サイズが決まってから設定する。
        // 小さいサイズで最小値を設定すると SplitContainer が例外を投げるため、
        // AudioCutView と同じく SizeChanged で初期化する。
        outerSplitter.SizeChanged += (_, _) => OnOuterSplitterSizeChanged();
        innerSplitter.SizeChanged += (_, _) => OnInnerSplitterSizeChanged();
        outerSplitter.SplitterMoved += OnFolderSplitterMoved;
        innerSplitter.SplitterMoved += OnPreviewSplitterMoved;

        ApplyAudioListPreviewCollapseState();
        TryInitializeSplitters();
    }

    internal const int AudioListSplitterWidth = 4;
    internal const int FolderPaneMinSize = 160;
    internal const int ListPaneMinSize = 320;
    internal const int PreviewPaneMinSize = 240;

    // 従来の TableLayoutPanel の比率（23/42/35）から導いた初期比率。
    // フォルダーは全体の 23%、一覧は内側（42+35）のうち 42/77。
    internal const double DefaultFolderRatio = 23.0 / 100.0;
    internal const double DefaultListRatio = 42.0 / 77.0;

    /// <summary>
    /// SplitterDistance の候補を有効範囲へ寄せる。
    /// 有効範囲は [panel1MinSize, totalSize - splitterWidth - panel2MinSize]。
    /// 全体が小さく上限が下限を下回る場合は panel1MinSize を優先し、
    /// Panel2 側が最小値を下回ることを許容する（呼び出し側は十分な幅がある場合だけ適用する）。
    /// </summary>
    internal static int ClampSplitterDistance(
        int desiredDistance,
        int totalSize,
        int splitterWidth,
        int panel1MinSize,
        int panel2MinSize)
    {
        var effectiveSplitterWidth = Math.Max(0, splitterWidth);
        var effectivePanel1MinSize = Math.Max(0, panel1MinSize);
        var effectivePanel2MinSize = Math.Max(0, panel2MinSize);
        var maxDistance = totalSize - effectiveSplitterWidth - effectivePanel2MinSize;
        if (maxDistance < effectivePanel1MinSize)
            return effectivePanel1MinSize;
        return Math.Clamp(desiredDistance, effectivePanel1MinSize, maxDistance);
    }

    /// <summary>
    /// 位置から希望比率を求める。比率はスプリッター幅を除いた利用可能幅に対する
    /// Panel1 幅の割合で、[0, 1] へ寄せる。利用可能幅が無い場合は 0 を返す。
    /// </summary>
    internal static double RatioFromDistance(int distance, int totalSize, int splitterWidth)
    {
        var available = totalSize - Math.Max(0, splitterWidth);
        if (available <= 0)
            return 0.0;
        return Math.Clamp(distance / (double)available, 0.0, 1.0);
    }

    /// <summary>
    /// 希望比率から希望位置（クランプ前）を求める。
    /// 利用可能幅へ比率を掛け、四捨五入（AwayFromZero）する。
    /// 保存するのはこの希望位置であり、クランプ後の表示位置ではない。
    /// </summary>
    internal static int DesiredDistanceFromRatio(double desiredRatio, int totalSize, int splitterWidth) =>
        (int)Math.Round(
            Math.Max(0, totalSize - Math.Max(0, splitterWidth)) * Math.Clamp(desiredRatio, 0.0, 1.0),
            MidpointRounding.AwayFromZero);

    /// <summary>希望比率から表示位置（クランプ後）を求める。</summary>
    internal static int DisplayDistanceFromRatio(
        double desiredRatio,
        int totalSize,
        int splitterWidth,
        int panel1MinSize,
        int panel2MinSize) =>
        ClampSplitterDistance(
            DesiredDistanceFromRatio(desiredRatio, totalSize, splitterWidth),
            totalSize,
            splitterWidth,
            panel1MinSize,
            panel2MinSize);

    /// <summary>
    /// 初期化時の希望比率。保存値があれば現在の全体幅に対する比率へ換算し、
    /// 無ければ既定比率を使う。保存値は希望位置（絶対値）として保存されているため、
    /// ウィンドウサイズが保存時と同じ場合は元の比率がそのまま復元される。
    /// </summary>
    internal static double InitialDesiredRatio(
        int? savedDistance,
        int totalSize,
        int splitterWidth,
        double defaultRatio) =>
        savedDistance is { } saved
            ? RatioFromDistance(saved, totalSize, splitterWidth)
            : Math.Clamp(defaultRatio, 0.0, 1.0);

    /// <summary>
    /// 保存値または既定比率から初期表示位置を返す。
    /// 希望比率を経由するため、保存値が有効範囲の外にある場合も
    /// クランプ結果は保存値を直接クランプした場合と一致する。
    /// </summary>
    internal static int ResolveSplitterDistance(
        int? savedDistance,
        int totalSize,
        int splitterWidth,
        int panel1MinSize,
        int panel2MinSize,
        double defaultPanel1Ratio) =>
        DisplayDistanceFromRatio(
            InitialDesiredRatio(savedDistance, totalSize, splitterWidth, defaultPanel1Ratio),
            totalSize,
            splitterWidth,
            panel1MinSize,
            panel2MinSize);

    /// <summary>
    /// 外側 SplitContainer の Panel2（内側全体）の最小幅。
    /// プレビュー折りたたみ時は一覧分だけ、展開時は一覧+スプリッター+プレビュー分。
    /// </summary>
    internal static int OuterPanel2MinSize(bool previewCollapsed) =>
        previewCollapsed
            ? ListPaneMinSize
            : ListPaneMinSize + AudioListSplitterWidth + PreviewPaneMinSize;

    // 列ごとの基準幅（フォント9pt時）。列の追加順に並ぶ。
    private readonly List<int> columnBaseWidths = [];

    // 手で幅を変えた列。フォント変更時に上書きしない。
    private readonly HashSet<ColumnHeader> userResizedColumns = [];

    private bool applyingColumnWidths;

    private Panel? previewHeaderPanel;

    private TableLayoutPanel? sourcePropertiesPanel;

    /// <summary>列幅をUIフォントサイズへ連動させる。計算は UiTheme.ComputeScaledColumnWidth による。</summary>
    internal static int ComputeScaledColumnWidth(int baseWidth, double fontSize) =>
        UiTheme.ComputeScaledColumnWidth(baseWidth, fontSize);

    private void AddAudioListColumn(string text, int baseWidth)
    {
        columnBaseWidths.Add(baseWidth);
        audioListView.Columns.Add(text, ComputeScaledColumnWidth(baseWidth, Font.Size));
    }

    private void ApplyColumnWidths(double fontSize)
    {
        applyingColumnWidths = true;
        try
        {
            for (var index = 0; index < audioListView.Columns.Count && index < columnBaseWidths.Count; index++)
            {
                var column = audioListView.Columns[index];
                if (userResizedColumns.Contains(column))
                    continue;
                column.Width = ComputeScaledColumnWidth(columnBaseWidths[index], fontSize);
            }
        }
        finally
        {
            applyingColumnWidths = false;
        }
    }

    private void OnAudioListColumnWidthChanged(object? sender, ColumnWidthChangedEventArgs e)
    {
        // 手で変えた列幅はフォント変更時に上書きしない。
        // 計算値と一致する変更は自前の適用として扱い、手動変更に数えない。
        if (applyingColumnWidths || e.ColumnIndex < 0 || e.ColumnIndex >= audioListView.Columns.Count)
            return;
        var column = audioListView.Columns[e.ColumnIndex];
        if (e.ColumnIndex < columnBaseWidths.Count
            && column.Width == ComputeScaledColumnWidth(columnBaseWidths[e.ColumnIndex], Font.Size))
            return;
        userResizedColumns.Add(column);
    }

    private void ConfigureAudioListView()
    {
        audioListView.BackColor = UiTheme.GridBackground;
        audioListView.ForeColor = UiTheme.TextPrimary;
        audioListView.OwnerDraw = true;
        AddAudioListColumn("素材名", 160);
        AddAudioListColumn("形式", 48);
        AddAudioListColumn("長さ", 60);
        AddAudioListColumn("Hz", 55);
        AddAudioListColumn("bit", 38);
        AddAudioListColumn("ch", 34);
        AddAudioListColumn("音素", 44);
        AddAudioListColumn("★", 30);
        AddAudioListColumn("状態", 170);
        AddAudioListColumn("一致音素", 96);
        AddAudioListColumn("波形", 125);
        audioListView.ColumnWidthChanged += OnAudioListColumnWidthChanged;
        ApplyColumnWidths(Font.Size);
        audioListView.DrawColumnHeader += (_, e) =>
        {
            using var bg = new SolidBrush(UiTheme.GridHeaderBackground);
            using var border = new Pen(UiTheme.GridLine);
            e.Graphics.FillRectangle(bg, e.Bounds);
            e.Graphics.DrawLine(border, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            e.Graphics.DrawLine(border, e.Bounds.Right - 1, e.Bounds.Top + 3, e.Bounds.Right - 1, e.Bounds.Bottom - 4);
            TextRenderer.DrawText(
                e.Graphics,
                e.Header?.Text ?? string.Empty,
                audioListView.Font,
                Rectangle.Inflate(e.Bounds, -4, 0),
                UiTheme.TextPrimary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        };
        audioListView.DrawItem += (_, e) =>
        {
            if (audioListView.View != View.Details)
                e.DrawDefault = true;
        };
        audioListView.DrawSubItem += (_, e) =>
        {
            var isSelected = e.Item?.Selected == true;
            var rowBg = isSelected
                ? UiTheme.GetSelectionBackground(audioListView.Focused)
                : e.ItemIndex % 2 == 1
                    ? UiTheme.GridAlternateRow
                    : UiTheme.GridBackground;
            using (var bgBrush = new SolidBrush(rowBg))
                e.Graphics.FillRectangle(bgBrush, e.Bounds);
            using (var linePen = new Pen(Color.FromArgb(40, UiTheme.GridLine)))
                e.Graphics.DrawLine(linePen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);

            if (e.ColumnIndex == 10)
            {
                DrawAudioWaveformThumbnail(e);
            }
            else
            {
                TextRenderer.DrawText(
                    e.Graphics,
                    e.SubItem?.Text ?? string.Empty,
                    audioListView.Font,
                    Rectangle.Inflate(e.Bounds, -4, 0),
                    UiTheme.TextPrimary,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }

            // キーボード操作時のフォーカス行を判別できるよう、フォーカス矩形を描く。
            // 列ごとに描画されるため、上辺と下辺は各列で描き、左辺は先頭列、
            // 右辺は末尾列で描いて1行分の矩形にする。
            if ((e.ItemState & ListViewItemStates.Focused) != 0 && audioListView.Focused)
            {
                using var focusPen = new Pen(UiTheme.FocusBorderColor) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash };
                var bounds = e.Bounds;
                e.Graphics.DrawLine(focusPen, bounds.Left, bounds.Top, bounds.Right - 1, bounds.Top);
                e.Graphics.DrawLine(focusPen, bounds.Left, bounds.Bottom - 1, bounds.Right - 1, bounds.Bottom - 1);
                if (e.ColumnIndex == 0)
                    e.Graphics.DrawLine(focusPen, bounds.Left, bounds.Top, bounds.Left, bounds.Bottom - 1);
                if (e.ColumnIndex == audioListView.Columns.Count - 1)
                    e.Graphics.DrawLine(focusPen, bounds.Right - 1, bounds.Top, bounds.Right - 1, bounds.Bottom - 1);
            }
        };
        // フォーカスの有無で選択色とフォーカス矩形が変わるため、変化時に再描画する。
        audioListView.GotFocus += (_, _) => audioListView.Invalidate();
        audioListView.LostFocus += (_, _) => audioListView.Invalidate();
        audioListView.SelectedIndexChanged += (_, _) => SelectAudioListSource();
        audioListView.ColumnClick += (_, e) => SortAudioList(e.Column);
        audioListView.DoubleClick += (_, _) => OpenMatchedPhoneme();
        audioListView.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.Handled = e.SuppressKeyPress = true;
                OpenAudioListSelection();
            }
            else if (e.KeyCode == Keys.Escape)
            {
                e.Handled = e.SuppressKeyPress = true;
                EscapePressed?.Invoke();
            }
            else if (e.KeyCode == Keys.Delete)
            {
                e.Handled = e.SuppressKeyPress = true;
                RemoveSelectedAudioSources();
            }
        };
        ConfigureAudioListContextMenu();
    }

    private void ConfigureSearchAndDrag()
    {
        audioSearchDebounceTimer.Tick += (_, _) =>
        {
            audioSearchDebounceTimer.Stop();
            RefreshAudioSourceList(session.ActiveAudioPath);
        };
        audioLibrarySearch.TextChanged += (_, _) =>
        {
            if (suppressAudioSearchEvents)
                return;
            audioSearchDebounceTimer.Stop();
            audioSearchDebounceTimer.Start();
        };
        toolTip.SetToolTip(audioLibrarySearch, "スペース: AND / ||: OR / -語句: 除外検索（ファイル・タグ・音素）");
        audioListView.ItemDrag += (_, e) =>
        {
            if (e.Item is not ListViewItem item || item.Tag is not AudioSourceInfo source
                || string.IsNullOrWhiteSpace(source.ResolvedPath) || !File.Exists(source.ResolvedPath))
                return;

            var data = new DataObject(DataFormats.FileDrop, new[] { source.ResolvedPath });
            session.IsInternalFileDrag = true;
            try
            {
                if (DoDragDrop(data, DragDropEffects.Copy) == DragDropEffects.Copy)
                    StatusMessage?.Invoke($"DAWへ音声ファイルを渡しました: {Path.GetFileName(source.ResolvedPath)}");
            }
            finally
            {
                session.IsInternalFileDrag = false;
            }
        };
        AttachLibraryDropTargets(audioFolderTree, audioListView, this);
        audioPitchPreview.SeekRequested += (_, seconds) => SeekRequested?.Invoke(seconds);
    }

    private void ConfigureFolderTree()
    {
        audioFolderTree.DrawNode += (_, e) =>
        {
            if (e.Node is null)
                return;
            var selected = (e.State & TreeNodeStates.Selected) != 0;
            using (var bg = new SolidBrush(selected
                ? UiTheme.GetSelectionBackground(audioFolderTree.Focused)
                : UiTheme.GridBackground))
                e.Graphics.FillRectangle(bg, e.Bounds);
            TextRenderer.DrawText(
                e.Graphics,
                e.Node.Text,
                e.Node.NodeFont ?? audioFolderTree.Font,
                e.Bounds,
                UiTheme.TextPrimary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            if ((e.State & TreeNodeStates.Focused) != 0 && audioFolderTree.Focused)
                ControlPaint.DrawFocusRectangle(e.Graphics, e.Bounds);
        };
        // フォーカスの有無で選択色とフォーカス矩形が変わるため、変化時に再描画する。
        audioFolderTree.GotFocus += (_, _) => audioFolderTree.Invalidate();
        audioFolderTree.LostFocus += (_, _) => audioFolderTree.Invalidate();
        audioFolderTree.BeforeExpand += ExpandAudioFolderNode;
        audioFolderTree.AfterSelect += (_, e) =>
        {
            if (suppressAudioFolderSelection || e.Node is not TreeNode node)
                return;
            selectedAudioFolderPath = node.Tag as string;
            RefreshAudioSourceList(session.ActiveAudioPath);
        };
        audioFolderTree.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.Handled = e.SuppressKeyPress = true;
                if (audioListView.Items.Count > 0 && audioListView.SelectedItems.Count == 0)
                    audioListView.Items[0].Selected = true;
                audioListView.Focus();
            }
        };
        ConfigureFolderTreeContextMenu();
    }

    private void ConfigureAudioListContextMenu()
    {
        var menu = new ContextMenuStrip();
        var removeItem = new ToolStripMenuItem("音源を一覧から削除");
        removeItem.Click += (_, _) => RemoveSelectedAudioSources();
        menu.Items.Add(removeItem);
        menu.Opening += (_, _) => removeItem.Enabled = audioListView.SelectedItems.Count > 0;
        audioListView.ContextMenuStrip = menu;
        audioListView.MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Right)
                return;
            var item = audioListView.GetItemAt(e.X, e.Y);
            if (item is not null && !item.Selected)
            {
                foreach (ListViewItem selected in audioListView.SelectedItems)
                    selected.Selected = false;
                item.Selected = true;
                item.Focused = true;
            }
        };
    }

    private void ConfigureFolderTreeContextMenu()
    {
        var menu = new ContextMenuStrip();
        var unregisterItem = new ToolStripMenuItem("フォルダー登録を解除");
        unregisterItem.Click += (_, _) => UnregisterSelectedAudioFolder();
        menu.Items.Add(unregisterItem);
        menu.Opening += (_, _) =>
            unregisterItem.Enabled = session.IsRegisteredAudioFolder(audioFolderTree.SelectedNode?.Tag as string);
        audioFolderTree.ContextMenuStrip = menu;
        audioFolderTree.MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Right)
                return;
            var node = audioFolderTree.GetNodeAt(e.Location);
            if (node is not null)
                audioFolderTree.SelectedNode = node;
        };
    }

    /// <summary>
    /// 選択中の音源を確認のうえで一覧から除去する。音素は欠落として保持する。
    /// 除去は Undo の対象にしないため、確認ダイアログでその旨を示す。
    /// </summary>
    private void RemoveSelectedAudioSources()
    {
        var selected = audioListView.SelectedItems.Cast<ListViewItem>()
            .Select(item => item.Tag as AudioSourceInfo)
            .Where(source => source is not null)
            .Select(source => source!)
            .Distinct()
            .ToArray();
        if (selected.Length == 0)
        {
            StatusMessage?.Invoke("削除する音源を一覧から選択してください。");
            return;
        }

        var phonemeCount = selected.Sum(source => session.CountPhonemesForAudioSource(source));
        var firstName = AudioSourceDisplayName(selected[0]);
        var targetText = selected.Length == 1
            ? $"音源「{firstName}」を一覧から削除しますか？"
            : $"音源 {selected.Length} 件（先頭: {firstName}）を一覧から削除しますか？";
        var result = MessageBox.Show(
            OwnerWindow,
            $"{targetText}\n"
            + $"関連する音素 {phonemeCount} 件は削除されず、欠落として保持されます。同じ音源を再び追加すると、音素との関連が戻ります。\n"
            + "音声ファイル自体は削除されません。この操作は元に戻す（Undo）では戻せません。",
            "音源を一覧から削除",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2);
        if (result != DialogResult.Yes)
            return;

        var removed = session.RemoveAudioSources(selected);
        if (removed.Count == 0)
            return;

        if (AudioSourcesRemoved is not null)
        {
            AudioSourcesRemoved.Invoke(removed);
        }
        else
        {
            RefreshAudioSourceList(session.ActiveAudioPath);
            StatusMessage?.Invoke($"音源 {removed.Count} 件を一覧から削除しました。音素は保持されています。");
        }
    }

    /// <summary>
    /// 選択中の登録フォルダーを確認のうえで解除する。登録済みの音源は残る。
    /// </summary>
    private void UnregisterSelectedAudioFolder()
    {
        var folder = audioFolderTree.SelectedNode?.Tag as string;
        if (!session.IsRegisteredAudioFolder(folder))
        {
            StatusMessage?.Invoke("登録を解除するフォルダーをツリーから選択してください。");
            return;
        }

        var result = MessageBox.Show(
            OwnerWindow,
            $"フォルダー「{folder}」の登録を解除しますか？\n"
            + "監視と再スキャンの対象から外れます。登録済みの音源は一覧に残り、個別に削除できます。\n"
            + "音声ファイル自体は削除されません。",
            "フォルダー登録を解除",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2);
        if (result != DialogResult.Yes)
            return;

        if (!session.UnregisterAudioFolder(folder!))
            return;

        if (AudioFolderUnregistered is not null)
        {
            AudioFolderUnregistered.Invoke(folder!);
        }
        else
        {
            RefreshAudioFolderTree(null);
            RefreshAudioSourceList(session.ActiveAudioPath);
            StatusMessage?.Invoke($"フォルダーの登録を解除しました: {folder}");
        }
    }

    private static string AudioSourceDisplayName(AudioSourceInfo source)
    {
        if (!string.IsNullOrWhiteSpace(source.FileName))
            return source.FileName;
        var path = string.IsNullOrWhiteSpace(source.ResolvedPath) ? source.OriginalPath : source.ResolvedPath;
        var name = Path.GetFileName(path);
        return string.IsNullOrWhiteSpace(name) ? path : name;
    }

    private Panel BuildFolderPanel()
    {
        var folderToolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            BackColor = UiTheme.SurfacePanel,
            Padding = new Padding(4)
        };
        var addFolderButton = new Button { Text = "フォルダー追加", AutoSize = true };
        var rescanButton = new Button { Text = "再スキャン", AutoSize = true };
        var bookmarkButton = new Button { Text = "★ お気に入り", AutoSize = true };
        var bulkEditButton = new Button { Text = "複数素材を編集", AutoSize = true };
        addFolderButton.Click += (_, _) => RegisterFolderRequested?.Invoke();
        rescanButton.Click += (_, _) => RescanRequested?.Invoke();
        bookmarkButton.Click += (_, _) => ToggleAudioBookmark();
        bulkEditButton.Click += (_, _) => EditSelectedSourcesInBulk();
        var relinkButton = new Button { Text = "音源を再リンク", AutoSize = true };
        relinkButton.Click += (_, _) => RunObserved(RelinkSelectedAudioSourceAsync);
        var removeSourceButton = new Button { Text = "音源を一覧から削除", AutoSize = true };
        removeSourceButton.Click += (_, _) => RemoveSelectedAudioSources();
        var unregisterFolderButton = new Button { Text = "フォルダー登録を解除", AutoSize = true };
        unregisterFolderButton.Click += (_, _) => UnregisterSelectedAudioFolder();
        UiControlHelpers.StyleButton(addFolderButton, primary: true);
        UiControlHelpers.StyleButton(rescanButton);
        UiControlHelpers.StyleButton(bookmarkButton);
        UiControlHelpers.StyleButton(bulkEditButton);
        UiControlHelpers.StyleButton(relinkButton);
        UiControlHelpers.StyleButton(removeSourceButton);
        UiControlHelpers.StyleButton(unregisterFolderButton);
        folderToolbar.Controls.Add(addFolderButton);
        folderToolbar.Controls.Add(rescanButton);
        folderToolbar.Controls.Add(bookmarkButton);
        folderToolbar.Controls.Add(bulkEditButton);
        folderToolbar.Controls.Add(relinkButton);
        folderToolbar.Controls.Add(removeSourceButton);
        folderToolbar.Controls.Add(unregisterFolderButton);

        var folderPanel = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.AppBackground };
        folderPanel.Controls.Add(audioFolderTree);
        folderPanel.Controls.Add(folderToolbar);

        folderToolbar.TabIndex = 0;
        audioFolderTree.TabIndex = 1;
        audioFolderTree.AccessibleName = "素材フォルダー";
        addFolderButton.TabIndex = 0;
        rescanButton.TabIndex = 1;
        bookmarkButton.TabIndex = 2;
        bookmarkButton.AccessibleName = "選択素材のお気に入り切り替え";
        bulkEditButton.TabIndex = 3;
        relinkButton.TabIndex = 4;
        removeSourceButton.TabIndex = 5;
        removeSourceButton.AccessibleName = "選択した音源を一覧から削除";
        unregisterFolderButton.TabIndex = 6;
        unregisterFolderButton.AccessibleName = "選択したフォルダーの登録を解除";
        return folderPanel;
    }

    private Panel BuildSourceListPanel()
    {
        var sourceListPanel = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.AppBackground };
        var searchToolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            BackColor = UiTheme.SurfacePanel,
            Padding = new Padding(4)
        };
        searchToolbar.Controls.Add(new Label
        {
            Text = "素材・音素検索",
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            Padding = new Padding(0, 6, 0, 0)
        });
        UiControlHelpers.StyleInput(audioLibrarySearch);
        searchToolbar.Controls.Add(audioLibrarySearch);
        var openPhonemeButton = new Button { Text = "一致音素を開く", AutoSize = true };
        UiControlHelpers.StyleButton(openPhonemeButton, primary: true);
        openPhonemeButton.Click += (_, _) => OpenMatchedPhoneme();
        searchToolbar.Controls.Add(openPhonemeButton);
        var clearSearchButton = new Button { Text = "クリア", AutoSize = true };
        UiControlHelpers.StyleButton(clearSearchButton);
        clearSearchButton.Click += (_, _) =>
        {
            suppressAudioSearchEvents = true;
            try
            {
                audioLibrarySearch.Clear();
            }
            finally
            {
                suppressAudioSearchEvents = false;
            }

            RefreshAudioSourceList(session.ActiveAudioPath);
        };
        searchToolbar.Controls.Add(clearSearchButton);
        audioListPlayButton = new Button { Text = "▶ 再生", AutoSize = true };
        UiControlHelpers.StyleButton(audioListPlayButton);
        audioListPlayButton.Click += (_, _) =>
        {
            PlayButtonClicked?.Invoke();
        };
        searchToolbar.Controls.Add(audioListPlayButton);

        audioListAutoPlayBox.ForeColor = UiTheme.TextPrimary;
        audioListLoopBox.ForeColor = UiTheme.TextPrimary;
        audioListContinuousBox.ForeColor = UiTheme.TextPrimary;
        audioListAutoPlayBox.Checked = session.Settings.AutoPlayAudioListOnSelect;
        audioListLoopBox.Checked = session.Settings.LoopAudioListPlayback;
        audioListContinuousBox.Checked = session.Settings.ContinuousAudioListPlayback;
        audioListAutoPlayBox.CheckedChanged += (_, _) => PersistAudioListPlaybackSettings();
        audioListLoopBox.CheckedChanged += (_, _) => PersistAudioListPlaybackSettings();
        audioListContinuousBox.CheckedChanged += (_, _) => PersistAudioListPlaybackSettings();
        searchToolbar.Controls.Add(audioListAutoPlayBox);
        searchToolbar.Controls.Add(audioListLoopBox);
        searchToolbar.Controls.Add(audioListContinuousBox);

        togglePreviewPaneButton = new Button { Text = "ピッチ詳細 ◀", AutoSize = true };
        UiControlHelpers.StyleButton(togglePreviewPaneButton);
        togglePreviewPaneButton.Click += (_, _) => ToggleAudioPreviewPane();
        searchToolbar.Controls.Add(togglePreviewPaneButton);
        sourceListPanel.Controls.Add(audioListView);
        sourceListPanel.Controls.Add(searchToolbar);

        searchToolbar.TabIndex = 0;
        audioListView.TabIndex = 1;
        audioListView.AccessibleName = "素材一覧";
        audioLibrarySearch.TabIndex = 0;
        audioLibrarySearch.AccessibleName = "素材・音素検索";
        openPhonemeButton.TabIndex = 1;
        clearSearchButton.TabIndex = 2;
        audioListPlayButton.TabIndex = 3;
        audioListPlayButton.AccessibleName = "選択した音源を再生または停止";
        audioListAutoPlayBox.TabIndex = 4;
        audioListLoopBox.TabIndex = 5;
        audioListContinuousBox.TabIndex = 6;
        togglePreviewPaneButton.TabIndex = 7;
        return sourceListPanel;
    }

    private Panel BuildPreviewPanel()
    {
        var preview = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.AppBackground, Padding = new Padding(8) };
        var previewHeader = new Panel { Dock = DockStyle.Top, Height = UiTheme.ScaleDimension(30, Font.Size), BackColor = UiTheme.AppBackground };
        previewHeaderPanel = previewHeader;
        togglePitchGraphButton = new Button { Text = "▼ ピッチグラフ", Dock = DockStyle.Right, AutoSize = true };
        UiControlHelpers.StyleButton(togglePitchGraphButton);
        togglePitchGraphButton.Click += (_, _) => ToggleAudioPitchGraph();
        previewHeader.Controls.Add(audioPreviewTitle);
        previewHeader.Controls.Add(togglePitchGraphButton);
        preview.Controls.Add(audioPitchPreview);
        preview.Controls.Add(audioPreviewStatus);
        preview.Controls.Add(previewHeader);
        audioPreviewPane = preview;
        var sourceProperties = new TableLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = UiTheme.ScaleDimension(142, Font.Size),
            ColumnCount = 2,
            RowCount = 3,
            BackColor = UiTheme.SurfacePanel,
            Padding = new Padding(6)
        };
        sourcePropertiesPanel = sourceProperties;
        sourceProperties.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 72));
        sourceProperties.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        sourceProperties.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        sourceProperties.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        sourceProperties.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        sourceProperties.Controls.Add(new Label
        {
            Text = "タグ",
            ForeColor = UiTheme.TextMuted,
            TextAlign = ContentAlignment.MiddleLeft,
            Dock = DockStyle.Fill
        }, 0, 0);
        UiControlHelpers.StyleInput(audioSourceTags);
        sourceProperties.Controls.Add(audioSourceTags, 1, 0);
        sourceProperties.Controls.Add(new Label
        {
            Text = "メモ",
            ForeColor = UiTheme.TextMuted,
            TextAlign = ContentAlignment.TopLeft,
            Dock = DockStyle.Fill
        }, 0, 1);
        UiControlHelpers.StyleInput(audioSourceMemo);
        sourceProperties.Controls.Add(audioSourceMemo, 1, 1);
        var savePropertiesButton = new Button { Text = "素材情報を保存", AutoSize = true, Anchor = AnchorStyles.Right };
        UiControlHelpers.StyleButton(savePropertiesButton, primary: true);
        savePropertiesButton.Click += (_, _) => SaveSelectedAudioSourceProperties();
        sourceProperties.Controls.Add(savePropertiesButton, 1, 2);
        preview.Controls.Add(sourceProperties);

        audioPitchPreview.AmplitudeScale = session.Settings.WaveformAmplitudeScale;

        previewHeader.TabIndex = 0;
        togglePitchGraphButton.TabIndex = 0;
        togglePitchGraphButton.AccessibleName = "ピッチグラフの表示切り替え";
        audioPitchPreview.TabIndex = 1;
        audioPitchPreview.AccessibleName = "ピッチプレビュー";
        sourceProperties.TabIndex = 2;
        audioSourceTags.TabIndex = 0;
        audioSourceTags.AccessibleName = "タグ";
        audioSourceMemo.TabIndex = 1;
        audioSourceMemo.AccessibleName = "メモ";
        savePropertiesButton.TabIndex = 2;
        ApplyScaledDimensions();
        return preview;
    }

    private readonly ListView audioListView = new()
    {
        Dock = DockStyle.Fill,
        View = View.Details,
        FullRowSelect = true,
        MultiSelect = true,
        HideSelection = false,
        ShowItemToolTips = true,
        BorderStyle = BorderStyle.None
    };

    private readonly TextBox audioLibrarySearch = new() { Width = 150 };

    private readonly TextBox audioSourceTags = new() { Dock = DockStyle.Fill };

    private readonly TextBox audioSourceMemo = new() { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical };

    private readonly TreeView audioFolderTree = new()
    {
        Dock = DockStyle.Fill,
        HideSelection = false,
        ShowNodeToolTips = true,
        FullRowSelect = true,
        BorderStyle = BorderStyle.None,
        DrawMode = TreeViewDrawMode.OwnerDrawText,
        BackColor = UiTheme.GridBackground,
        ForeColor = UiTheme.TextPrimary,
        LineColor = UiTheme.GridLine
    };

    private readonly AudioPitchPreviewPanel audioPitchPreview = new() { Dock = DockStyle.Fill };

    private readonly Label audioPreviewTitle = new() { Dock = DockStyle.Fill, ForeColor = Color.White, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };

    private readonly Label audioPreviewStatus = new() { Dock = DockStyle.Top, Height = 26, ForeColor = Color.Gainsboro, AutoEllipsis = true };

    private SplitContainer? audioListOuterSplitter;

    private SplitContainer? audioListInnerSplitter;

    private bool folderSplitterInitialized;

    private bool previewSplitterInitialized;

    private bool initializingSplitters;

    private bool applyingSplitterLayout;

    private double desiredFolderRatio = DefaultFolderRatio;

    private double desiredPreviewRatio = DefaultListRatio;

    private Panel? audioPreviewPane;

    private Button? togglePreviewPaneButton;

    private Button? togglePitchGraphButton;

    private Button? audioListPlayButton;

    private readonly CheckBox audioListAutoPlayBox = new() { Text = "自動再生", AutoSize = true };

    private readonly CheckBox audioListLoopBox = new() { Text = "ループ", AutoSize = true };

    private readonly CheckBox audioListContinuousBox = new() { Text = "連続再生", AutoSize = true };

    private string? lastPreviewedAudioPath;

    private bool suppressAudioListSelection;

    private bool suppressAudioFolderSelection;

    private int audioListSortColumn;

    private bool audioListSortAscending = true;

    private string? selectedAudioFolderPath;

    private AudioSourceInfo? selectedLibrarySource;

    // 欠落音源の再リンク候補数（旧パスの完全パス -> 候補数）。
    // 自動再リンク（AudioSourceAutoRelinker）の結果をコーディネーターが
    // SetRelinkCandidateCounts で渡し、欠落表示へ候補数を出すために使う。
    private readonly Dictionary<string, int> relinkCandidateCounts =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 欠落音源の再リンク候補数を設定し、一覧の欠落表示へ反映する。
    /// キーは欠落音源の旧パス（完全パス）。null の場合は候補数表示を消す。
    /// </summary>
    public void SetRelinkCandidateCounts(IReadOnlyDictionary<string, int>? counts)
    {
        relinkCandidateCounts.Clear();
        if (counts is not null)
        {
            foreach (var pair in counts)
                relinkCandidateCounts[pair.Key] = pair.Value;
        }

        RefreshAudioSourceList(session.ActiveAudioPath);
    }

    private int? GetRelinkCandidateCount(AudioSourceInfo source)
    {
        var path = string.IsNullOrWhiteSpace(source.ResolvedPath) ? source.OriginalPath : source.ResolvedPath;
        if (string.IsNullOrWhiteSpace(path))
            return null;
        string key;
        try
        {
            key = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            AppLog.Write("AudioListView.GetRelinkCandidateCount", ex);
            key = path;
        }

        return relinkCandidateCounts.TryGetValue(key, out var count) ? count : null;
    }

    private CancellationTokenSource? pitchPreviewCancellation;

    private long pitchPreviewGeneration;

    private readonly Dictionary<string, (DateTime LastWriteUtc, DateTime LastAccessUtc, IReadOnlyList<PitchPoint> Contour)> pitchContourCache =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, (DateTime LastWriteUtc, long Length, DateTime LastAccessUtc, WaveformPeak[] Peaks)> audioWaveformCache =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly ThumbnailFailureCache audioWaveformFailures = new();

    private readonly ConcurrentDictionary<string, long> pendingAudioWaveforms =
        new(StringComparer.OrdinalIgnoreCase);


    private readonly System.Windows.Forms.Timer audioSearchDebounceTimer = new() { Interval = 200 };

    private bool suppressAudioSearchEvents;

    private CancellationTokenSource? thumbnailGenerationCancellation;

    private long thumbnailGeneration;

    private sealed record ThumbnailFileState(string NormalizedPath, bool Exists, DateTime LastWriteUtc, long Length, bool StatFailed);

    private readonly Dictionary<string, ThumbnailFileState> thumbnailFileStates =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly HashSet<string> pendingThumbnailStateRefreshes = new(StringComparer.OrdinalIgnoreCase);

    // サムネイル完了時の対象行を引くための索引（照合キー→行リスト）。
    // 一覧の再構築時とサムネイル状態の更新時に作り直す。
    private Dictionary<string, List<ListViewItem>> thumbnailItemIndex = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// サムネイル照合のキー。状態がある場合は正規化パス、ない場合は解決済みパスそのもの。
    /// 解決済みパスが空の場合は対象外として null を返す。
    /// </summary>
    internal static string? ThumbnailIndexKey(string? resolvedPath, string? stateNormalizedPath) =>
        string.IsNullOrWhiteSpace(resolvedPath) ? null : stateNormalizedPath ?? resolvedPath;

    /// <summary>従来の全件走査と同じ判定で、行が照合対象のパスに一致するかどうか。</summary>
    internal static bool ThumbnailPathMatches(string? resolvedPath, string? stateNormalizedPath, string queryPath) =>
        ThumbnailIndexKey(resolvedPath, stateNormalizedPath) is { } key
        && string.Equals(key, queryPath, StringComparison.OrdinalIgnoreCase);

    /// <summary>照合キーから行リストへの索引を作る。キーが null の行は含めない。</summary>
    internal static Dictionary<string, List<TItem>> BuildThumbnailIndex<TItem>(
        IEnumerable<(TItem Item, string? IndexKey)> entries)
    {
        var index = new Dictionary<string, List<TItem>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (item, key) in entries)
        {
            if (key is null)
                continue;
            if (!index.TryGetValue(key, out var items))
            {
                items = [];
                index[key] = items;
            }

            items.Add(item);
        }

        return index;
    }

    /// <summary>索引から照合対象の行リストを引く。該当がなければ空を返す。</summary>
    internal static IReadOnlyList<TItem> LookupThumbnailIndex<TItem>(
        IReadOnlyDictionary<string, List<TItem>> index,
        string queryPath) =>
        index.TryGetValue(queryPath, out var items) ? items : [];

    private string? ThumbnailIndexKeyForItem(ListViewItem item)
    {
        if (item.Tag is not AudioSourceInfo source)
            return null;
        var stateNormalizedPath = !string.IsNullOrWhiteSpace(source.ResolvedPath)
            && thumbnailFileStates.TryGetValue(source.ResolvedPath, out var state)
            ? state.NormalizedPath
            : null;
        return ThumbnailIndexKey(source.ResolvedPath, stateNormalizedPath);
    }

    private void RebuildThumbnailItemIndex() =>
        thumbnailItemIndex = BuildThumbnailIndex(
            audioListView.Items.Cast<ListViewItem>()
                .Select(item => (item, ThumbnailIndexKeyForItem(item))));

    private FolderCountContext? activeFolderCountContext;

    private sealed class FolderCountContext
    {
        public required string[] NormalizedSourcePaths { get; init; }
        public required int BookmarkCount { get; init; }
        private readonly Dictionary<string, (string Full, string Prefix)> folderNorms = new(StringComparer.OrdinalIgnoreCase);

        public int CountFor(string? folderTag)
        {
            if (string.IsNullOrWhiteSpace(folderTag))
                return NormalizedSourcePaths.Length;
            if (string.Equals(folderTag, BookmarksFolderTag, StringComparison.Ordinal))
                return BookmarkCount;

            if (!folderNorms.TryGetValue(folderTag, out var norm))
            {
                string full;
                try
                {
                    full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folderTag));
                }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
                {
                    AppLog.Write("AudioListView.FolderCountContext", ex);
                    full = folderTag;
                }

                var prefix = Path.EndsInDirectorySeparator(full) ? full : full + Path.DirectorySeparatorChar;
                norm = (full, prefix);
                folderNorms[folderTag] = norm;
            }

            var count = 0;
            foreach (var path in NormalizedSourcePaths)
            {
                if (path.Length == 0)
                    continue;
                if (string.Equals(path, norm.Full, StringComparison.OrdinalIgnoreCase)
                    || path.StartsWith(norm.Prefix, StringComparison.OrdinalIgnoreCase))
                    count++;
            }

            return count;
        }
    }

    private FolderCountContext BuildFolderCountContext()
    {
        var sources = session.Project.AudioSources;
        var paths = new string[sources.Count];
        var bookmarks = 0;
        for (var i = 0; i < sources.Count; i++)
        {
            if (sources[i].IsBookmarked)
                bookmarks++;
            var raw = string.IsNullOrWhiteSpace(sources[i].ResolvedPath) ? sources[i].OriginalPath : sources[i].ResolvedPath;
            if (string.IsNullOrWhiteSpace(raw))
            {
                paths[i] = string.Empty;
                continue;
            }

            try
            {
                paths[i] = Path.GetFullPath(raw);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                AppLog.Write("AudioListView.BuildFolderCountContext", ex);
                paths[i] = raw;
            }
        }

        return new FolderCountContext { NormalizedSourcePaths = paths, BookmarkCount = bookmarks };
    }

    private void ToggleAudioPreviewPane()
    {
        session.Settings.CollapseAudioPreviewPane = !session.Settings.CollapseAudioPreviewPane;
        AppSettingsStore.Save(session.Settings);
        ApplyAudioListPreviewCollapseState();
        if (!session.Settings.CollapseAudioPreviewPane && (IsActivePageProvider?.Invoke() ?? false))
            ShowActiveAudioPitchPreview();
    }

    private void ToggleAudioPitchGraph()
    {
        session.Settings.CollapseAudioPitchGraph = !session.Settings.CollapseAudioPitchGraph;
        AppSettingsStore.Save(session.Settings);
        ApplyAudioListPreviewCollapseState();
        if (!session.Settings.CollapseAudioPitchGraph && !session.Settings.CollapseAudioPreviewPane && (IsActivePageProvider?.Invoke() ?? false))
            ShowActiveAudioPitchPreview();
    }

    internal void ApplyAudioListPreviewCollapseState()
    {
        var collapsed = session.Settings.CollapseAudioPreviewPane;
        if (audioPreviewPane is not null)
            audioPreviewPane.Visible = !collapsed;

        if (audioListInnerSplitter is not null)
        {
            if (collapsed)
            {
                // 希望比率は保持したまま折りたたむ。展開時に現在の幅で再計算する。
                if (!audioListInnerSplitter.Panel2Collapsed)
                    audioListInnerSplitter.Panel2Collapsed = true;

                // 折りたたみ時は外側 Panel2 の最小幅を一覧分だけに下げる。
                // 最小値を下げる操作は現在の幅によらず安全である。
                // 下げた後は、展開時の最小値で寄せられていたフォルダー位置を希望比率へ戻す。
                if (folderSplitterInitialized && audioListOuterSplitter is not null)
                {
                    audioListOuterSplitter.Panel2MinSize = ListPaneMinSize;
                    ApplyDesiredFolderDistance();
                }
            }
            else
            {
                var wasCollapsed = audioListInnerSplitter.Panel2Collapsed;
                if (wasCollapsed)
                    audioListInnerSplitter.Panel2Collapsed = false;
                EnsureOuterSplitterForExpandedPreview();
                TryInitializeSplitters();
                if (wasCollapsed)
                    ApplyDesiredPreviewDistance();
            }
        }

        audioPitchPreview.Visible = !session.Settings.CollapseAudioPreviewPane && !session.Settings.CollapseAudioPitchGraph;
        audioPreviewStatus.Visible = !session.Settings.CollapseAudioPreviewPane;

        if (togglePreviewPaneButton is not null)
            togglePreviewPaneButton.Text = session.Settings.CollapseAudioPreviewPane ? "ピッチ詳細 ◀" : "ピッチ詳細 ▶";
        if (togglePitchGraphButton is not null)
            togglePitchGraphButton.Text = session.Settings.CollapseAudioPitchGraph ? "▶ ピッチグラフ" : "▼ ピッチグラフ";
    }

    private void EnsureOuterSplitterForExpandedPreview()
    {
        if (audioListOuterSplitter is null || !folderSplitterInitialized)
            return;

        var panel2MinSize = OuterPanel2MinSize(previewCollapsed: false);
        if (audioListOuterSplitter.Panel2MinSize == panel2MinSize)
            return;
        if (audioListOuterSplitter.Width < FolderPaneMinSize + AudioListSplitterWidth + panel2MinSize)
            return;

        var target = DisplayDistanceFromRatio(
            desiredFolderRatio,
            audioListOuterSplitter.Width,
            AudioListSplitterWidth,
            FolderPaneMinSize,
            panel2MinSize);
        applyingSplitterLayout = true;
        try
        {
            // 最小値を上げる前に希望比率の表示位置へ寄せる。
            // 寄せた位置は旧最小値の範囲内にも入る。希望比率自体は変えない。
            audioListOuterSplitter.SplitterDistance = target;
            audioListOuterSplitter.Panel2MinSize = panel2MinSize;
        }
        finally
        {
            applyingSplitterLayout = false;
        }
    }

    private void OnOuterSplitterSizeChanged()
    {
        if (!folderSplitterInitialized)
        {
            TryInitializeSplitters();
            return;
        }

        ApplyDesiredFolderDistance();
    }

    private void OnInnerSplitterSizeChanged()
    {
        if (!previewSplitterInitialized)
        {
            TryInitializeSplitters();
            return;
        }

        ApplyDesiredPreviewDistance();
    }

    /// <summary>
    /// 希望比率からフォルダーの表示位置を再計算する。
    /// 設定へは希望位置（クランプ前）を記録し、表示位置では上書きしない。
    /// ファイルへの保存はドラッグ時と終了時の既存経路が行う。
    /// </summary>
    private void ApplyDesiredFolderDistance()
    {
        if (audioListOuterSplitter is null || !folderSplitterInitialized)
            return;
        if (audioListOuterSplitter.Width
            < audioListOuterSplitter.Panel1MinSize + AudioListSplitterWidth + audioListOuterSplitter.Panel2MinSize)
            return;

        var display = DisplayDistanceFromRatio(
            desiredFolderRatio,
            audioListOuterSplitter.Width,
            AudioListSplitterWidth,
            audioListOuterSplitter.Panel1MinSize,
            audioListOuterSplitter.Panel2MinSize);
        session.Settings.AudioListFolderSplitterDistance = DesiredDistanceFromRatio(
            desiredFolderRatio,
            audioListOuterSplitter.Width,
            AudioListSplitterWidth);
        if (display == audioListOuterSplitter.SplitterDistance)
            return;

        applyingSplitterLayout = true;
        try
        {
            audioListOuterSplitter.SplitterDistance = display;
        }
        finally
        {
            applyingSplitterLayout = false;
        }
    }

    /// <summary>
    /// 希望比率から一覧の表示位置を再計算する。
    /// 設定へは希望位置（クランプ前）を記録し、表示位置では上書きしない。
    /// </summary>
    private void ApplyDesiredPreviewDistance()
    {
        if (audioListInnerSplitter is null || !previewSplitterInitialized
            || audioListInnerSplitter.Panel2Collapsed)
            return;
        if (audioListInnerSplitter.Width
            < audioListInnerSplitter.Panel1MinSize + AudioListSplitterWidth + audioListInnerSplitter.Panel2MinSize)
            return;

        var display = DisplayDistanceFromRatio(
            desiredPreviewRatio,
            audioListInnerSplitter.Width,
            AudioListSplitterWidth,
            audioListInnerSplitter.Panel1MinSize,
            audioListInnerSplitter.Panel2MinSize);
        session.Settings.AudioListPreviewSplitterDistance = DesiredDistanceFromRatio(
            desiredPreviewRatio,
            audioListInnerSplitter.Width,
            AudioListSplitterWidth);
        if (display == audioListInnerSplitter.SplitterDistance)
            return;

        applyingSplitterLayout = true;
        try
        {
            audioListInnerSplitter.SplitterDistance = display;
        }
        finally
        {
            applyingSplitterLayout = false;
        }
    }

    private void TryInitializeSplitters()
    {
        if (initializingSplitters)
            return;

        initializingSplitters = true;
        try
        {
            TryInitializeFolderSplitter();
            TryInitializePreviewSplitter();
        }
        finally
        {
            initializingSplitters = false;
        }
    }

    private void TryInitializeFolderSplitter()
    {
        if (folderSplitterInitialized || audioListOuterSplitter is null)
            return;

        var panel2MinSize = OuterPanel2MinSize(session.Settings.CollapseAudioPreviewPane);
        if (audioListOuterSplitter.Width < FolderPaneMinSize + AudioListSplitterWidth + panel2MinSize)
            return;

        desiredFolderRatio = InitialDesiredRatio(
            session.Settings.AudioListFolderSplitterDistance,
            audioListOuterSplitter.Width,
            AudioListSplitterWidth,
            DefaultFolderRatio);
        var target = DisplayDistanceFromRatio(
            desiredFolderRatio,
            audioListOuterSplitter.Width,
            AudioListSplitterWidth,
            FolderPaneMinSize,
            panel2MinSize);
        applyingSplitterLayout = true;
        try
        {
            // 既定の最小値で位置を設定してから最小値を上げる。
            // 目標位置は新しい最小値の範囲内にあるため、どちらの順序でも例外にならない。
            audioListOuterSplitter.SplitterDistance = target;
            audioListOuterSplitter.Panel1MinSize = FolderPaneMinSize;
            audioListOuterSplitter.Panel2MinSize = panel2MinSize;
        }
        finally
        {
            applyingSplitterLayout = false;
        }

        folderSplitterInitialized = true;
    }

    private void TryInitializePreviewSplitter()
    {
        if (previewSplitterInitialized || !folderSplitterInitialized
            || audioListInnerSplitter is null || audioListInnerSplitter.Panel2Collapsed)
            return;

        // 外側の位置設定直後は内側の幅が未確定の場合があるため、レイアウトを確定させる。
        audioListOuterSplitter?.PerformLayout();
        if (audioListInnerSplitter.Width < ListPaneMinSize + AudioListSplitterWidth + PreviewPaneMinSize)
            return;

        desiredPreviewRatio = InitialDesiredRatio(
            session.Settings.AudioListPreviewSplitterDistance,
            audioListInnerSplitter.Width,
            AudioListSplitterWidth,
            DefaultListRatio);
        var target = DisplayDistanceFromRatio(
            desiredPreviewRatio,
            audioListInnerSplitter.Width,
            AudioListSplitterWidth,
            ListPaneMinSize,
            PreviewPaneMinSize);
        applyingSplitterLayout = true;
        try
        {
            audioListInnerSplitter.SplitterDistance = target;
            audioListInnerSplitter.Panel1MinSize = ListPaneMinSize;
            audioListInnerSplitter.Panel2MinSize = PreviewPaneMinSize;
        }
        finally
        {
            applyingSplitterLayout = false;
        }

        previewSplitterInitialized = true;
    }

    private void OnFolderSplitterMoved(object? sender, SplitterEventArgs e)
    {
        if (applyingSplitterLayout || !folderSplitterInitialized || audioListOuterSplitter is null)
            return;

        RecordFolderSplitterDistance(audioListOuterSplitter.SplitterDistance, audioListOuterSplitter.Width);
        AppSettingsStore.Save(session.Settings);
    }

    private void OnPreviewSplitterMoved(object? sender, SplitterEventArgs e)
    {
        if (applyingSplitterLayout || !previewSplitterInitialized || audioListInnerSplitter is null
            || audioListInnerSplitter.Panel2Collapsed)
            return;

        RecordPreviewSplitterDistance(audioListInnerSplitter.SplitterDistance, audioListInnerSplitter.Width);
        AppSettingsStore.Save(session.Settings);
    }

    /// <summary>
    /// ドラッグで決まった希望位置を記録する。希望比率を現在の全体幅から求め、
    /// 設定へは希望位置（ドラッグ位置そのもの）を保存する。
    /// ドラッグ位置は最小値の範囲内にあるため、希望位置と表示位置は一致する。
    /// </summary>
    internal void RecordFolderSplitterDistance(int distance, int totalSize)
    {
        desiredFolderRatio = RatioFromDistance(distance, totalSize, AudioListSplitterWidth);
        session.Settings.AudioListFolderSplitterDistance = distance;
    }

    internal void RecordPreviewSplitterDistance(int distance, int totalSize)
    {
        desiredPreviewRatio = RatioFromDistance(distance, totalSize, AudioListSplitterWidth);
        session.Settings.AudioListPreviewSplitterDistance = distance;
    }

    public void RefreshAudioFolderTree(string? selectedPath)
    {
        suppressAudioFolderSelection = true;
        activeFolderCountContext = BuildFolderCountContext();
        audioFolderTree.BeginUpdate();
        try
        {
            audioFolderTree.Nodes.Clear();
            var allNode = new TreeNode(FormatFolderNodeText("すべての音源", null)) { Name = "すべての音源" };
            var bookmarksNode = new TreeNode(FormatFolderNodeText("★ お気に入り", BookmarksFolderTag))
            {
                Name = "★ お気に入り",
                Tag = BookmarksFolderTag
            };
            audioFolderTree.Nodes.Add(allNode);
            audioFolderTree.Nodes.Add(bookmarksNode);
            TreeNode? selectedNode = null;
            if (string.Equals(selectedPath, BookmarksFolderTag, StringComparison.Ordinal))
                selectedNode = bookmarksNode;
            foreach (var folder in session.Project.AudioFolders
                         .Distinct(StringComparer.OrdinalIgnoreCase)
                         .OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
            {
                var node = CreateAudioFolderNode(folder);
                audioFolderTree.Nodes.Add(node);
                if (!string.IsNullOrWhiteSpace(selectedPath) && AudioPaths.Same(folder, selectedPath))
                    selectedNode = node;
            }

            selectedAudioFolderPath = selectedNode?.Tag as string;
            audioFolderTree.SelectedNode = selectedNode ?? allNode;
        }
        finally
        {
            audioFolderTree.EndUpdate();
            activeFolderCountContext = null;
            suppressAudioFolderSelection = false;
        }
    }

    private TreeNode CreateAudioFolderNode(string path)
    {
        var trimmedPath = Path.TrimEndingDirectorySeparator(path);
        var name = Path.GetFileName(trimmedPath);
        var baseName = string.IsNullOrWhiteSpace(name) ? path : name;
        var node = new TreeNode(FormatFolderNodeText(baseName, path))
        {
            Name = baseName,
            Tag = path,
            ToolTipText = path
        };
        if (Directory.Exists(path))
            node.Nodes.Add(new TreeNode());
        return node;
    }

    private void ExpandAudioFolderNode(object? sender, TreeViewCancelEventArgs e)
    {
        if (e.Node is not TreeNode node || node.Tag is not string path
            || node.Nodes.Count != 1 || node.Nodes[0].Tag is not null)
            return;

        node.Nodes.Clear();
        activeFolderCountContext ??= BuildFolderCountContext();
        try
        {
            foreach (var childPath in Directory.EnumerateDirectories(path).OrderBy(child => child, StringComparer.OrdinalIgnoreCase))
                node.Nodes.Add(CreateAudioFolderNode(childPath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusMessage?.Invoke(ErrorReporting.StatusText("サブフォルダーを表示できませんでした", ex));
        }
        finally
        {
            activeFolderCountContext = null;
        }
    }

    private void UpdateAudioFolderTreeCounts()
    {
        if (audioFolderTree.Nodes.Count == 0)
            return;

        activeFolderCountContext = BuildFolderCountContext();
        audioFolderTree.BeginUpdate();
        try
        {
            UpdateFolderNodesRecursive(audioFolderTree.Nodes);
        }
        finally
        {
            audioFolderTree.EndUpdate();
            activeFolderCountContext = null;
        }
    }

    private void UpdateFolderNodesRecursive(TreeNodeCollection nodes)
    {
        foreach (TreeNode node in nodes)
        {
            if (node.Nodes.Count == 1 && node.Nodes[0].Tag is null && string.IsNullOrEmpty(node.Nodes[0].Text))
            {
                if (!string.IsNullOrEmpty(node.Name))
                    node.Text = FormatFolderNodeText(node.Name, node.Tag as string);
                continue;
            }

            if (!string.IsNullOrEmpty(node.Name))
                node.Text = FormatFolderNodeText(node.Name, node.Tag as string);
            if (node.Nodes.Count > 0)
                UpdateFolderNodesRecursive(node.Nodes);
        }
    }

    private string FormatFolderNodeText(string baseName, string? folderTag)
    {
        var context = activeFolderCountContext ?? BuildFolderCountContext();
        return $"{baseName} ({context.CountFor(folderTag)})";
    }

    public void SelectAudioListPaths(IReadOnlyCollection<string> selectedPaths)
    {
        var normalizedSelectedPaths = selectedPaths
            .Select(AudioPaths.Normalize)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        suppressAudioListSelection = true;
        audioListView.BeginUpdate();
        try
        {
            foreach (ListViewItem item in audioListView.Items)
            {
                var isSelected = item.Tag is AudioSourceInfo source
                    && normalizedSelectedPaths.Contains(AudioPaths.Normalize(source.ResolvedPath));
                item.Selected = isSelected;
                item.Focused = isSelected;
                if (isSelected)
                    item.EnsureVisible();
            }
        }
        finally
        {
            audioListView.EndUpdate();
            suppressAudioListSelection = false;
        }

        selectedLibrarySource = audioListView.SelectedItems.Count > 0
            ? audioListView.SelectedItems[0].Tag as AudioSourceInfo
            : null;
        DisplayAudioSourceProperties(selectedLibrarySource);
        UpdateAudioFolderTreeCounts();
    }

    public void RefreshAudioSourceList(string? selectedPath)
    {
        audioSearchDebounceTimer.Stop();
        CancelThumbnailGeneration();
        suppressAudioListSelection = true;
        audioListView.BeginUpdate();
        try
        {
            audioListView.Items.Clear();
            var normalizedPathCache = new Dictionary<string, string>(StringComparer.Ordinal);
            string NormalizePath(string path)
            {
                if (!normalizedPathCache.TryGetValue(path, out var normalized))
                {
                    normalized = Path.GetFullPath(path);
                    normalizedPathCache[path] = normalized;
                }

                return normalized;
            }

            var phonemesByPath = new Dictionary<string, List<PhonemeEntry>>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in session.Project.Phonemes)
            {
                if (string.IsNullOrWhiteSpace(entry.SourceAudioPath))
                    continue;
                var key = NormalizePath(entry.SourceAudioPath);
                if (!phonemesByPath.TryGetValue(key, out var list))
                {
                    list = [];
                    phonemesByPath[key] = list;
                }

                list.Add(entry);
            }

            var query = audioLibrarySearch.Text;
            var preparedQuery = AudioSourceSearch.PrepareQuery(query);
            var phonemeSearchTexts = new Dictionary<PhonemeEntry, string>();
            var phonemeSpecificTexts = new Dictionary<PhonemeEntry, string>();
            string PhonemeText(PhonemeEntry entry)
            {
                if (!phonemeSearchTexts.TryGetValue(entry, out var text))
                {
                    text = AudioSourceSearch.GetPhonemeSearchText(entry);
                    phonemeSearchTexts[entry] = text;
                }

                return text;
            }

            string PhonemeSpecificText(PhonemeEntry entry)
            {
                if (!phonemeSpecificTexts.TryGetValue(entry, out var text))
                {
                    text = AudioSourceSearch.GetPhonemeSpecificSearchText(entry);
                    phonemeSpecificTexts[entry] = text;
                }

                return text;
            }

            foreach (var source in session.Project.AudioSources.Where(IsInSelectedAudioFolder))
            {
                var exists = !string.IsNullOrWhiteSpace(source.ResolvedPath) && File.Exists(source.ResolvedPath);
                RefreshThumbnailFileState(source, exists);
                var sourceSearchText = AudioSourceSearch.BuildSourceSearchText(source, exists);
                var sourceMatches = AudioSourceSearch.Matches(source, null, preparedQuery, exists, sourceSearchText);
                var sourcePhonemes = new[] { source.ResolvedPath, source.OriginalPath }
                    .Where(path => !string.IsNullOrWhiteSpace(path))
                    .Select(path => NormalizePath(path!))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Where(phonemesByPath.ContainsKey)
                    .SelectMany(path => phonemesByPath[path])
                    .DistinctBy(entry => entry.Id);
                List<PhonemeEntry> matchingPhonemes = string.IsNullOrWhiteSpace(query)
                    ? []
                    : sourcePhonemes
                        .Where(entry => AudioSourceSearch.Matches(
                            source, entry, preparedQuery, exists, sourceSearchText, PhonemeText(entry)))
                        .ToList();
                var matchingPhonemeDetails = matchingPhonemes
                    .Where(entry => AudioSourceSearch.ContainsPhonemeSearchTerm(entry, preparedQuery, PhonemeSpecificText(entry)))
                    .ToList();
                if (!sourceMatches && matchingPhonemes.Count == 0)
                    continue;

                var name = Path.GetFileName(source.ResolvedPath);
                if (string.IsNullOrWhiteSpace(name))
                    name = string.IsNullOrWhiteSpace(source.FileName) ? source.OriginalPath : source.FileName;
                IEnumerable<PhonemeEntry?> resultPhonemes = matchingPhonemeDetails.Count > 0
                    ? matchingPhonemeDetails
                    : sourceMatches
                    ? new PhonemeEntry?[] { null }
                    : matchingPhonemes;
                foreach (var matchedPhoneme in resultPhonemes)
                {
                    var item = new ListViewItem(name)
                    {
                        Tag = source,
                        ToolTipText = source.ResolvedPath
                    };
                    item.SubItems.Add(Path.GetExtension(source.ResolvedPath).TrimStart('.').ToUpperInvariant());
                    item.SubItems.Add(source.DurationSeconds is { } seconds ? $"{seconds:0.0}s" : "—");
                    item.SubItems.Add(source.SampleRate is { } sampleRate ? $"{sampleRate:0}" : "—");
                    item.SubItems.Add(source.BitsPerSample?.ToString() ?? "—");
                    item.SubItems.Add(source.Channels?.ToString() ?? "—");
                    var pathKey = string.IsNullOrWhiteSpace(source.ResolvedPath) ? string.Empty : NormalizePath(source.ResolvedPath);
                    item.SubItems.Add(phonemesByPath.TryGetValue(pathKey, out var pathPhonemes) ? pathPhonemes.Count.ToString() : "0");
                    item.SubItems.Add(source.IsBookmarked ? "★" : string.Empty);
                    item.SubItems.Add(GetAudioSourceStatus(source, exists));
                    var phonemeSubItem = item.SubItems.Add(matchedPhoneme is null
                        ? string.Empty
                        : $"{matchedPhoneme.Pronunciation} ({matchedPhoneme.Kind})");
                    phonemeSubItem.Tag = matchedPhoneme;
                    item.SubItems.Add(string.Empty);
                    if (matchedPhoneme is not null)
                        item.ToolTipText += $"\n一致音素: {matchedPhoneme.Pronunciation} / {matchedPhoneme.Kind}";
                    ApplyWaveformErrorTooltip(item, source);
                    if (!exists && GetRelinkCandidateCount(source) is { } candidateCount)
                    {
                        item.ToolTipText += candidateCount == 0
                            ? "\n再リンク候補: なし（登録フォルダー内に同名・同条件のファイルがありません）"
                            : $"\n再リンク候補: {candidateCount}件（「音源を再リンク」で選択できます）";
                    }
                    var isSelected = !string.IsNullOrWhiteSpace(selectedPath)
                        && AudioPaths.Same(source.ResolvedPath, selectedPath);
                    audioListView.Items.Add(item);
                    if (isSelected)
                    {
                        item.Selected = true;
                        item.Focused = true;
                    }
                }
            }
            audioListView.ListViewItemSorter = new AudioSourceListComparer(audioListSortColumn, audioListSortAscending);
        }
        finally
        {
            audioListView.EndUpdate();
            suppressAudioListSelection = false;
        }

        RebuildThumbnailItemIndex();
        selectedLibrarySource = audioListView.SelectedItems.Count > 0
            ? audioListView.SelectedItems[0].Tag as AudioSourceInfo
            : null;
        DisplayAudioSourceProperties(selectedLibrarySource);
        UpdateAudioFolderTreeCounts();
    }

    private void RefreshThumbnailFileState(AudioSourceInfo source, bool exists)
    {
        if (string.IsNullOrWhiteSpace(source.ResolvedPath))
            return;

        try
        {
            var normalized = Path.GetFullPath(source.ResolvedPath);
            var lastWriteUtc = default(DateTime);
            var length = 0L;
            if (exists)
            {
                var info = new FileInfo(normalized);
                lastWriteUtc = info.LastWriteTimeUtc;
                length = info.Length;
            }

            thumbnailFileStates[source.ResolvedPath] = new ThumbnailFileState(normalized, exists, lastWriteUtc, length, StatFailed: false);
            if (exists)
            {
                if (audioWaveformCache.TryGetValue(normalized, out var cached)
                    && (cached.LastWriteUtc != lastWriteUtc || cached.Length != length))
                    audioWaveformCache.Remove(normalized);
                audioWaveformFailures.RemoveIfStale(normalized, lastWriteUtc, length);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            AppLog.Write("AudioListView.UpdateThumbnailFileState", ex);
            thumbnailFileStates[source.ResolvedPath] = new ThumbnailFileState(source.ResolvedPath, Exists: false, default, 0, StatFailed: true);
        }
    }

    private void ApplyWaveformErrorTooltip(ListViewItem item, AudioSourceInfo source)
    {
        if (string.IsNullOrWhiteSpace(source.ResolvedPath)
            || !thumbnailFileStates.TryGetValue(source.ResolvedPath, out var state)
            || !state.Exists
            || !audioWaveformFailures.TryGetCurrentError(state.NormalizedPath, state.LastWriteUtc, state.Length, out var error))
        {
            SetWaveformErrorTooltip(item, null);
            return;
        }

        SetWaveformErrorTooltip(item, error);
    }

    private void SortAudioList(int column)
    {
        if (audioListSortColumn == column)
            audioListSortAscending = !audioListSortAscending;
        else
        {
            audioListSortColumn = column;
            audioListSortAscending = true;
        }

        audioListView.ListViewItemSorter = new AudioSourceListComparer(audioListSortColumn, audioListSortAscending);
        audioListView.Sort();
    }

    private void DrawAudioWaveformThumbnail(DrawListViewSubItemEventArgs e)
    {
        if (e.Item!.Tag is not AudioSourceInfo source || string.IsNullOrWhiteSpace(source.ResolvedPath))
        {
            DrawWaveformPlaceholder(e, "—", Color.Silver);
            return;
        }

        if (!thumbnailFileStates.TryGetValue(source.ResolvedPath, out var state))
        {
            DrawWaveformPlaceholder(e, "…", Color.Gainsboro);
            if (pendingThumbnailStateRefreshes.Add(source.ResolvedPath))
            {
                UiControlHelpers.PostToUi(this, () =>
                {
                    pendingThumbnailStateRefreshes.Remove(source.ResolvedPath);
                    var exists = File.Exists(source.ResolvedPath);
                    RefreshThumbnailFileState(source, exists);
                    RebuildThumbnailItemIndex();
                    InvalidateThumbnailRows(source.ResolvedPath);
                });
            }

            return;
        }

        if (state.StatFailed)
        {
            DrawWaveformPlaceholder(e, "!", Color.OrangeRed);
            return;
        }

        if (!state.Exists)
        {
            DrawWaveformPlaceholder(e, "音源なし", Color.Silver);
            return;
        }

        var path = state.NormalizedPath;
        var lastWriteUtc = state.LastWriteUtc;
        var length = state.Length;
        if (audioWaveformCache.TryGetValue(path, out var cached)
            && cached.LastWriteUtc == lastWriteUtc
            && cached.Length == length)
        {
            if (DateTime.UtcNow - cached.LastAccessUtc > TimeSpan.FromSeconds(30))
                audioWaveformCache[path] = (cached.LastWriteUtc, cached.Length, DateTime.UtcNow, cached.Peaks);
            DrawWaveformPeaks(e, cached.Peaks);
            return;
        }

        if (audioWaveformFailures.IsFailureCurrent(path, lastWriteUtc, length))
        {
            DrawWaveformPlaceholder(e, "!", Color.OrangeRed);
            return;
        }

        DrawWaveformPlaceholder(e, "…", Color.Gainsboro);
        RequestAudioWaveformThumbnail(path, lastWriteUtc, length);
    }

    private static void SetWaveformErrorTooltip(ListViewItem item, string? error)
    {
        const string marker = "\n波形エラー:";
        var tooltip = item.ToolTipText;
        var markerIndex = tooltip.IndexOf(marker, StringComparison.Ordinal);
        if (markerIndex >= 0)
            tooltip = tooltip[..markerIndex];
        item.ToolTipText = error is null ? tooltip : $"{tooltip}{marker} {error}";
    }

    private static void DrawWaveformPlaceholder(DrawListViewSubItemEventArgs e, string text, Color color)
    {
        using var brush = new SolidBrush(color);
        using var format = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center
        };
        e.Graphics.DrawString(text, e.Item!.ListView!.Font, brush, e.Bounds, format);
    }

    // サムネイル描画用ペン。描画のたびに生成せずフィールドで保持し、Dispose で破棄する。
    private readonly Pen waveformThumbnailPen = new(UiTheme.ThumbnailWaveformColor);
    private readonly Pen waveformThumbnailCenterPen = new(UiTheme.ThumbnailCenterLineColor);

    private void DrawWaveformPeaks(DrawListViewSubItemEventArgs e, IReadOnlyList<WaveformPeak> peaks)
    {
        if (peaks.Count == 0 || e.Bounds.Width < 4 || e.Bounds.Height < 4)
            return;

        var center = e.Bounds.Top + e.Bounds.Height / 2;
        var amplitude = Math.Max(1, e.Bounds.Height / 2 - 3);
        e.Graphics.DrawLine(waveformThumbnailCenterPen, e.Bounds.Left + 2, center, e.Bounds.Right - 2, center);
        var drawableWidth = Math.Max(1, e.Bounds.Width - 4);
        for (var index = 0; index < peaks.Count; index++)
        {
            var x = e.Bounds.Left + 2 + index * drawableWidth / peaks.Count;
            var maximum = Math.Clamp(peaks[index].Maximum, -1f, 1f);
            var minimum = Math.Clamp(peaks[index].Minimum, -1f, 1f);
            var top = center - (int)Math.Round(maximum * amplitude);
            var bottom = center - (int)Math.Round(minimum * amplitude);
            e.Graphics.DrawLine(waveformThumbnailPen, x, top, x, bottom);
        }
    }

    private void CancelThumbnailGeneration()
    {
        thumbnailGeneration++;
        thumbnailGenerationCancellation?.Cancel();
        thumbnailGenerationCancellation?.Dispose();
        thumbnailGenerationCancellation = new CancellationTokenSource();
        pendingAudioWaveforms.Clear();
    }

    /// <summary>再スキャン時に生成失敗の記録を消し、サムネイルを再試行できるようにする。</summary>
    public void ClearThumbnailFailures()
    {
        audioWaveformFailures.Clear();
        audioListView.Invalidate();
    }

    private void RequestAudioWaveformThumbnail(string path, DateTime expectedLastWriteUtc, long expectedLength)
    {
        var generation = thumbnailGeneration;
        if (!pendingAudioWaveforms.TryAdd(path, generation))
            return;

        var token = thumbnailGenerationCancellation?.Token ?? CancellationToken.None;
        _ = LoadAudioWaveformThumbnailAsync(path, expectedLastWriteUtc, expectedLength, generation, token);
    }

    private async Task LoadAudioWaveformThumbnailAsync(
        string path,
        DateTime expectedLastWriteUtc,
        long expectedLength,
        long generation,
        CancellationToken token)
    {
        WaveformPeak[]? peaks = null;
        string? error = null;
        var stillCurrent = false;
        try
        {
            peaks = await BackgroundWork.RunThumbnailAsync(path, 128, token).ConfigureAwait(false);

            try
            {
                stillCurrent = IsThumbnailFileCurrent(path, expectedLastWriteUtc, expectedLength);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                error = ErrorReporting.Describe(ex);
                stillCurrent = false;
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            error = ErrorReporting.Describe(ex);
            try
            {
                stillCurrent = IsThumbnailFileCurrent(path, expectedLastWriteUtc, expectedLength);
            }
            catch (Exception statEx) when (statEx is IOException or UnauthorizedAccessException or ArgumentException)
            {
                AppLog.Write("AudioListView.LoadAudioWaveformThumbnailAsync", statEx);
                stillCurrent = false;
            }
        }

        UiControlHelpers.PostToUi(this, () =>
        {
            if (generation != thumbnailGeneration)
                return;

            if (pendingAudioWaveforms.TryGetValue(path, out var pendingGeneration) && pendingGeneration == generation)
                pendingAudioWaveforms.TryRemove(path, out _);

            if (peaks is not null && stillCurrent)
            {
                if (audioWaveformCache.Count >= 256 && !audioWaveformCache.ContainsKey(path))
                {
                    var oldest = audioWaveformCache.MinBy(item => item.Value.LastAccessUtc);
                    audioWaveformCache.Remove(oldest.Key);
                }
                audioWaveformCache[path] = (expectedLastWriteUtc, expectedLength, DateTime.UtcNow, peaks);
                audioWaveformFailures.Remove(path);
            }
            else if (error is not null && stillCurrent)
            {
                audioWaveformFailures.RecordFailure(path, expectedLastWriteUtc, expectedLength, error);
            }
            else if (!stillCurrent)
            {
                RefreshThumbnailStatesForPath(path);
            }

            UpdateWaveformTooltipsForPath(path);
            InvalidateThumbnailRows(path);
        });
    }

    private static bool IsThumbnailFileCurrent(string path, DateTime expectedLastWriteUtc, long expectedLength)
    {
        var info = new FileInfo(path);
        return info.Exists && info.LastWriteTimeUtc == expectedLastWriteUtc && info.Length == expectedLength;
    }

    private void RefreshThumbnailStatesForPath(string normalizedPath)
    {
        // 表示外の音源も対象とするため、表示行だけの索引では代替できず走査のままにする。
        foreach (var source in session.Project.AudioSources)
        {
            if (string.IsNullOrWhiteSpace(source.ResolvedPath))
                continue;
            if (!thumbnailFileStates.TryGetValue(source.ResolvedPath, out var state)
                || !string.Equals(state.NormalizedPath, normalizedPath, StringComparison.OrdinalIgnoreCase))
                continue;

            RefreshThumbnailFileState(source, File.Exists(source.ResolvedPath));
        }

        RebuildThumbnailItemIndex();
    }

    private void UpdateWaveformTooltipsForPath(string normalizedPath)
    {
        foreach (var item in LookupThumbnailIndex(thumbnailItemIndex, normalizedPath))
        {
            if (item.Tag is AudioSourceInfo source
                && !string.IsNullOrWhiteSpace(source.ResolvedPath)
                && thumbnailFileStates.TryGetValue(source.ResolvedPath, out var state)
                && string.Equals(state.NormalizedPath, normalizedPath, StringComparison.OrdinalIgnoreCase))
            {
                ApplyWaveformErrorTooltip(item, source);
            }
        }
    }

    private void InvalidateThumbnailRows(string path)
    {
        var invalidated = false;
        foreach (var item in LookupThumbnailIndex(thumbnailItemIndex, path))
        {
            var bounds = item.Bounds;
            if (bounds.Width > 0 && bounds.Height > 0)
            {
                audioListView.Invalidate(bounds);
                invalidated = true;
            }
        }

        if (!invalidated)
            audioListView.Invalidate();
    }

    private sealed class AudioSourceListComparer(int column, bool ascending) : System.Collections.IComparer
    {
        public int Compare(object? left, object? right)
        {
            if (left is not ListViewItem leftItem || right is not ListViewItem rightItem)
                return 0;

            var result = column switch
            {
                0 => CompareText(leftItem.Text, rightItem.Text),
                1 => CompareText(leftItem.SubItems[1].Text, rightItem.SubItems[1].Text),
                2 => Nullable.Compare(
                    (leftItem.Tag as AudioSourceInfo)?.DurationSeconds,
                    (rightItem.Tag as AudioSourceInfo)?.DurationSeconds),
                3 => Nullable.Compare(
                    (leftItem.Tag as AudioSourceInfo)?.SampleRate,
                    (rightItem.Tag as AudioSourceInfo)?.SampleRate),
                4 => Nullable.Compare(
                    (leftItem.Tag as AudioSourceInfo)?.BitsPerSample,
                    (rightItem.Tag as AudioSourceInfo)?.BitsPerSample),
                5 => Nullable.Compare(
                    (leftItem.Tag as AudioSourceInfo)?.Channels,
                    (rightItem.Tag as AudioSourceInfo)?.Channels),
                6 => CompareInteger(leftItem.SubItems[6].Text, rightItem.SubItems[6].Text),
                7 => CompareBoolean(
                    (leftItem.Tag as AudioSourceInfo)?.IsBookmarked ?? false,
                    (rightItem.Tag as AudioSourceInfo)?.IsBookmarked ?? false),
                8 => CompareText(leftItem.SubItems[8].Text, rightItem.SubItems[8].Text),
                9 => CompareText(leftItem.SubItems[9].Text, rightItem.SubItems[9].Text),
                _ => 0
            };

            if (result == 0)
                result = CompareText(leftItem.Text, rightItem.Text);
            return ascending ? result : -result;
        }

        private static int CompareText(string left, string right) =>
            StringComparer.CurrentCultureIgnoreCase.Compare(left, right);

        private static int CompareInteger(string left, string right) =>
            int.TryParse(left, NumberStyles.Integer, CultureInfo.CurrentCulture, out var leftNumber)
            && int.TryParse(right, NumberStyles.Integer, CultureInfo.CurrentCulture, out var rightNumber)
                ? leftNumber.CompareTo(rightNumber)
                : CompareText(left, right);

        private static int CompareBoolean(bool left, bool right) => left.CompareTo(right);
    }

    private bool IsInSelectedAudioFolder(AudioSourceInfo source) =>
        string.IsNullOrWhiteSpace(selectedAudioFolderPath)
            ? true
            : string.Equals(selectedAudioFolderPath, BookmarksFolderTag, StringComparison.Ordinal)
                ? source.IsBookmarked
                : AudioPaths.IsWithinFolder(source.ResolvedPath, selectedAudioFolderPath);

    private string GetAudioSourceStatus(AudioSourceInfo source, bool exists)
    {
        if (!exists)
        {
            // 自動再リンクで決められなかった欠落音源は、候補数を表示して
            // 手動再リンクで選べることを分かる形にする。
            return GetRelinkCandidateCount(source) switch
            {
                null => "音源が見つかりません",
                0 => "音源が見つかりません（候補なし）",
                var count => $"音源が見つかりません（候補{count}件）"
            };
        }
        if (source.IsSupported == false)
            return source.StatusMessage ?? "非対応形式";
        return source.StatusMessage ?? "利用可能";
    }

    private void ToggleAudioBookmark()
    {
        var selected = audioListView.SelectedItems.Cast<ListViewItem>()
            .Where(item => item.Tag is AudioSourceInfo)
            .ToArray();
        if (selected.Length == 0)
        {
            StatusMessage?.Invoke("お気に入りにする音源を選択してください。");
            return;
        }

        var shouldBookmark = selected.Any(item => item.Tag is AudioSourceInfo source && !source.IsBookmarked);
        UndoSnapshotRequested?.Invoke();
        foreach (var item in selected)
        {
            var source = (AudioSourceInfo)item.Tag!;
            source.IsBookmarked = shouldBookmark;
            item.SubItems[7].Text = shouldBookmark ? "★" : string.Empty;
        }
        session.IsDirty = true;
        UpdateAudioFolderTreeCounts();
        if (string.Equals(selectedAudioFolderPath, BookmarksFolderTag, StringComparison.Ordinal) && !shouldBookmark)
            RefreshAudioSourceList(session.ActiveAudioPath);
        StatusMessage?.Invoke(shouldBookmark
            ? $"選択した{selected.Length}件をお気に入りに登録しました。"
            : $"選択した{selected.Length}件のお気に入りを解除しました。");
    }

    private async Task RelinkSelectedAudioSourceAsync()
    {
        if (audioListView.SelectedItems.Count == 0
            || audioListView.SelectedItems[0].Tag is not AudioSourceInfo source)
        {
            StatusMessage?.Invoke("再リンクする音源を一覧から選択してください。");
            return;
        }

        string? replacementPath = null;
        if (!File.Exists(source.ResolvedPath) && session.Project.AudioFolders.Count > 0)
        {
            var projectAtStart = session.Project;
            var searchFolders = session.Project.AudioFolders.ToArray();
            StatusMessage?.Invoke("登録済みフォルダーから同名・同条件の候補を検索しています…");
            var ownerForm = FindForm();
            if (ownerForm is not null)
                ownerForm.UseWaitCursor = true;
            (List<AudioSourceInfo> Sources, List<string> Warnings) scanResult;
            try
            {
                scanResult = await Task.Run(() =>
                {
                    var sources = new List<AudioSourceInfo>();
                    var warnings = new List<string>();
                    foreach (var folder in searchFolders)
                    {
                        if (!Directory.Exists(folder))
                        {
                            warnings.Add($"素材フォルダーが見つかりません: {folder}");
                            continue;
                        }
                        try
                        {
                            var result = AudioLibraryScanner.Scan(folder);
                            sources.AddRange(result.Sources);
                            warnings.AddRange(result.Warnings);
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                        {
                            warnings.Add($"素材フォルダーを検索できません: {folder}（{ErrorReporting.Describe(ex)}）");
                        }
                    }
                    return (sources, warnings);
                });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                ErrorReporting.ShowError(OwnerWindow, "登録済みフォルダーを検索できませんでした", ex, "候補検索エラー");
                return;
            }
            finally
            {
                if (ownerForm is not null)
                    ownerForm.UseWaitCursor = false;
            }

            if (!ReferenceEquals(projectAtStart, session.Project) || !session.Project.AudioSources.Contains(source))
            {
                StatusMessage?.Invoke("プロジェクトまたは選択素材が変更されたため、再リンク候補を破棄しました。");
                return;
            }

            if (scanResult.Warnings.Count > 0)
            {
                var displayedWarnings = scanResult.Warnings.Take(5).ToList();
                if (scanResult.Warnings.Count > displayedWarnings.Count)
                    displayedWarnings.Add($"ほか {scanResult.Warnings.Count - displayedWarnings.Count} 件");
                MessageBox.Show(
                    this,
                    $"一部の素材フォルダーを検索できませんでした。\n{string.Join(Environment.NewLine, displayedWarnings)}",
                    "候補検索の警告",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }

            IReadOnlyList<AudioSourceInfo> candidates;
            try
            {
                candidates = AudioSourceRelinker.FindCandidates(session.Project, source, scanResult.Sources);
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException)
            {
                ErrorReporting.ShowError(OwnerWindow, "再リンク候補を判定できませんでした", ex, "候補判定エラー");
                return;
            }
            if (candidates.Count > 0)
            {
                var result = ShowAudioSourceCandidateDialog(candidates, out var selectedCandidate);
                if (result == DialogResult.Cancel)
                    return;
                if (result == DialogResult.OK)
                    replacementPath = selectedCandidate?.ResolvedPath;
            }
        }

        if (replacementPath is null)
        {
            using var dialog = new OpenFileDialog
            {
                Filter = "対応音声ファイル (*.wav;*.flac)|*.wav;*.flac",
                Title = "再リンク先の音声ファイルを選択",
                FileName = source.FileName
                    + (Path.GetExtension(source.ResolvedPath) is { Length: > 0 } extension ? extension : ".wav")
            };
            if (dialog.ShowDialog(this) != DialogResult.OK)
                return;
            replacementPath = dialog.FileName;
        }

        WaveFile replacementWave;
        try
        {
            replacementWave = await BackgroundWork.RunWaveLoadAsync(replacementPath);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            ErrorReporting.ShowError(OwnerWindow, "対応する音声ファイルとして読み込めませんでした", ex, "再リンクエラー");
            return;
        }

        try
        {
            if (!AudioSourceRelinker.Relink(session.Project, source, replacementPath))
            {
                StatusMessage?.Invoke("同じファイルが選択されました。変更はありません。");
                return;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or ArgumentException or NotSupportedException)
        {
            ErrorReporting.ShowError(OwnerWindow, "再リンクできませんでした", ex, "再リンクエラー", MessageBoxIcon.Warning);
            return;
        }

        source.DurationSeconds = replacementWave.DurationSeconds;
        source.SampleRate = replacementWave.SampleRate;
        source.BitsPerSample = replacementWave.BitsPerSample;
        source.Channels = replacementWave.Channels;
        source.IsSupported = true;
        source.StatusMessage = "利用可能";
        session.IsDirty = true;

        var newPath = source.ResolvedPath;
        var containingFolder = session.Project.AudioFolders.FirstOrDefault(folder => AudioPaths.IsWithinFolder(newPath, folder));
        if (AudioSourceSelectorRefreshWithFolderRequested is not null)
        {
            AudioSourceSelectorRefreshWithFolderRequested.Invoke(newPath, containingFolder);
        }
        else
        {
            AudioSourceSelectorRefreshRequested?.Invoke(newPath);
            RefreshAudioFolderTree(containingFolder);
            RefreshAudioSourceList(newPath);
        }
        AudioLoadWithWaveRequested?.Invoke(newPath, replacementWave, () =>
        {
            _ = ShowAudioPitchPreview(source);
            StatusMessage?.Invoke($"音源を再リンクしました。音素・歌詞との関連は保持されています: {source.FileName}");
        });
    }

    private DialogResult ShowAudioSourceCandidateDialog(
        IReadOnlyList<AudioSourceInfo> candidates,
        out AudioSourceInfo? selectedCandidate)
    {
        AudioSourceInfo? selected = null;
        using var dialog = new Form
        {
            Text = "再リンク候補（確認して選択）",
            Width = UiTheme.ScaleDimension(820, UiTheme.BaseFontSize),
            Height = UiTheme.ScaleDimension(420, UiTheme.BaseFontSize),
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.Sizable,
            MinimizeBox = false,
            MaximizeBox = false,
            BackColor = UiTheme.AppBackground,
            ForeColor = UiTheme.TextPrimary,
            Font = UiTheme.CreateFont()
        };
        UiControlHelpers.ApplyAppIcon(dialog);
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(10),
            BackColor = UiTheme.AppBackground
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, UiTheme.ScaleDimension(40, UiTheme.BaseFontSize)));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, UiTheme.ScaleDimension(42, UiTheme.BaseFontSize)));
        var instructions = new Label
        {
            Text = "候補はファイル名・長さ・サンプルレート・チャンネル数で絞り込んでいます。選択した候補だけを明示的に再リンクします。",
            Dock = DockStyle.Fill,
            ForeColor = UiTheme.TextMuted,
            TextAlign = ContentAlignment.MiddleLeft
        };
        var list = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            MultiSelect = false,
            HideSelection = false,
            BackColor = UiTheme.GridBackground,
            ForeColor = UiTheme.TextPrimary,
            BorderStyle = BorderStyle.FixedSingle
        };
        list.Columns.Add("素材名", ComputeScaledColumnWidth(150, UiTheme.BaseFontSize));
        list.Columns.Add("長さ", ComputeScaledColumnWidth(75, UiTheme.BaseFontSize));
        list.Columns.Add("Hz", ComputeScaledColumnWidth(75, UiTheme.BaseFontSize));
        list.Columns.Add("ch", ComputeScaledColumnWidth(45, UiTheme.BaseFontSize));
        list.Columns.Add("パス", ComputeScaledColumnWidth(410, UiTheme.BaseFontSize));
        foreach (var candidate in candidates)
        {
            var item = new ListViewItem(candidate.FileName) { Tag = candidate };
            item.SubItems.Add(candidate.DurationSeconds is { } duration ? $"{duration:0.000}s" : "—");
            item.SubItems.Add(candidate.SampleRate?.ToString("0") ?? "—");
            item.SubItems.Add(candidate.Channels?.ToString() ?? "—");
            item.SubItems.Add(candidate.ResolvedPath);
            list.Items.Add(item);
        }

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            BackColor = UiTheme.AppBackground
        };
        var cancel = new Button { Text = "キャンセル", AutoSize = true, DialogResult = DialogResult.Cancel };
        var browse = new Button { Text = "別のファイルを選ぶ…", AutoSize = true, DialogResult = DialogResult.Retry };
        var useCandidate = new Button { Text = "選択候補を再リンク", AutoSize = true };
        UiControlHelpers.StyleButton(cancel);
        UiControlHelpers.StyleButton(browse);
        UiControlHelpers.StyleButton(useCandidate, primary: true);
        useCandidate.Click += (_, _) =>
        {
            if (list.SelectedItems.Count == 0 || list.SelectedItems[0].Tag is not AudioSourceInfo candidate)
            {
                MessageBox.Show(dialog, "候補を選択してください。", "候補未選択", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            selected = candidate;
            dialog.DialogResult = DialogResult.OK;
            dialog.Close();
        };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(browse);
        buttons.Controls.Add(useCandidate);
        list.TabIndex = 0;
        list.AccessibleName = "再リンク候補";
        buttons.TabIndex = 1;
        useCandidate.TabIndex = 0;
        browse.TabIndex = 1;
        cancel.TabIndex = 2;
        layout.Controls.Add(instructions, 0, 0);
        layout.Controls.Add(list, 0, 1);
        layout.Controls.Add(buttons, 0, 2);
        dialog.Controls.Add(layout);
        dialog.AcceptButton = useCandidate;
        dialog.CancelButton = cancel;
        var result = dialog.ShowDialog(this);
        selectedCandidate = selected;
        return result;
    }

    private void DisplayAudioSourceProperties(AudioSourceInfo? source)
    {
        audioSourceTags.Text = source is null ? string.Empty : string.Join(", ", source.Tags);
        audioSourceMemo.Text = source?.Memo ?? string.Empty;
        audioSourceTags.Enabled = source is not null;
        audioSourceMemo.Enabled = source is not null;
    }

    private void SaveSelectedAudioSourceProperties()
    {
        var source = selectedLibrarySource;
        if (source is null)
        {
            StatusMessage?.Invoke("タグ・メモを編集する音源を選択してください。");
            return;
        }

        var tags = ParseAudioSourceTags(audioSourceTags.Text);
        var memo = audioSourceMemo.Text.Trim();
        var changed = !(source.Tags ?? []).SequenceEqual(tags, StringComparer.Ordinal)
            || !string.Equals(source.Memo, memo, StringComparison.Ordinal);
        if (!changed)
        {
            StatusMessage?.Invoke($"素材情報に変更はありません: {source.FileName}");
            return;
        }

        UndoSnapshotRequested?.Invoke();
        source.Tags = tags;
        source.Memo = memo;
        session.IsDirty = true;
        var sourcePath = source.ResolvedPath;
        RefreshAudioSourceList(sourcePath);
        StatusMessage?.Invoke($"タグ・メモを保存しました: {source.FileName}");
    }

    private static List<string> ParseAudioSourceTags(string value) =>
        value.Split([',', '、', ';', '；'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    private void EditSelectedSourcesInBulk()
    {
        var selectedItems = audioListView.SelectedItems.Cast<ListViewItem>()
            .Where(item => item.Tag is AudioSourceInfo)
            .ToArray();
        if (selectedItems.Length == 0)
        {
            StatusMessage?.Invoke("一括編集する音源を選択してください。");
            return;
        }

        using var dialog = new Form
        {
            Text = $"素材情報の一括編集（{selectedItems.Length}件）",
            Width = UiTheme.ScaleDimension(480, UiTheme.BaseFontSize),
            Height = UiTheme.ScaleDimension(300, UiTheme.BaseFontSize),
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false,
            MaximizeBox = false,
            BackColor = UiTheme.AppBackground,
            ForeColor = UiTheme.TextPrimary,
            Font = UiTheme.CreateFont()
        };
        UiControlHelpers.ApplyAppIcon(dialog);
        var applyTags = new CheckBox { Text = "タグを置き換える", AutoSize = true, ForeColor = UiTheme.TextPrimary };
        var tagsInput = new TextBox { Dock = DockStyle.Fill };
        var applyMemo = new CheckBox { Text = "メモを置き換える", AutoSize = true, ForeColor = UiTheme.TextPrimary };
        var memoInput = new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical };
        UiControlHelpers.StyleInput(tagsInput);
        UiControlHelpers.StyleInput(memoInput);
        var fields = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Padding = new Padding(12),
            BackColor = UiTheme.AppBackground
        };
        fields.RowStyles.Add(new RowStyle(SizeType.Absolute, UiTheme.ScaleDimension(26, UiTheme.BaseFontSize)));
        fields.RowStyles.Add(new RowStyle(SizeType.Absolute, UiTheme.ScaleDimension(34, UiTheme.BaseFontSize)));
        fields.RowStyles.Add(new RowStyle(SizeType.Absolute, UiTheme.ScaleDimension(26, UiTheme.BaseFontSize)));
        fields.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        fields.Controls.Add(applyTags, 0, 0);
        fields.Controls.Add(tagsInput, 0, 1);
        fields.Controls.Add(applyMemo, 0, 2);
        fields.Controls.Add(memoInput, 0, 3);
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = UiTheme.ScaleDimension(42, UiTheme.BaseFontSize),
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(8),
            BackColor = UiTheme.SurfacePanel
        };
        var apply = new Button { Text = "適用", DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = "キャンセル", DialogResult = DialogResult.Cancel, AutoSize = true };
        UiControlHelpers.StyleButton(apply, primary: true);
        UiControlHelpers.StyleButton(cancel);
        buttons.Controls.Add(apply);
        buttons.Controls.Add(cancel);
        fields.TabIndex = 0;
        applyTags.TabIndex = 0;
        tagsInput.TabIndex = 1;
        tagsInput.AccessibleName = "タグ";
        applyMemo.TabIndex = 2;
        memoInput.TabIndex = 3;
        memoInput.AccessibleName = "メモ";
        buttons.TabIndex = 1;
        apply.TabIndex = 0;
        cancel.TabIndex = 1;
        dialog.Controls.Add(fields);
        dialog.Controls.Add(buttons);
        dialog.AcceptButton = apply;
        dialog.CancelButton = cancel;
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        if (!applyTags.Checked && !applyMemo.Checked)
        {
            StatusMessage?.Invoke("一括編集する項目にチェックを入れてください。");
            return;
        }

        var tags = applyTags.Checked ? ParseAudioSourceTags(tagsInput.Text) : null;
        var memo = applyMemo.Checked ? memoInput.Text.Trim() : null;
        var changed = selectedItems.Any(item =>
        {
            var source = (AudioSourceInfo)item.Tag!;
            return (tags is not null && !(source.Tags ?? []).SequenceEqual(tags, StringComparer.Ordinal))
                || (memo is not null && !string.Equals(source.Memo, memo, StringComparison.Ordinal));
        });
        if (!changed)
        {
            StatusMessage?.Invoke("素材情報に変更はありません。");
            return;
        }

        UndoSnapshotRequested?.Invoke();
        foreach (var item in selectedItems)
        {
            var source = (AudioSourceInfo)item.Tag!;
            if (tags is not null)
                source.Tags = [.. tags];
            if (memo is not null)
                source.Memo = memo;
        }

        session.IsDirty = true;
        var selectedPaths = selectedItems
            .Select(item => ((AudioSourceInfo)item.Tag!).ResolvedPath)
            .ToArray();
        var selectedPath = selectedPaths.FirstOrDefault(path => AudioPaths.Same(path, session.ActiveAudioPath))
            ?? selectedPaths[0];
        RefreshAudioSourceList(selectedPath);
        SelectAudioListPaths(selectedPaths);
        StatusMessage?.Invoke($"選択した{selectedItems.Length}件の素材情報を更新しました。");
    }

    public void UpdateAudioSourceListMetadata(AudioSourceInfo source)
    {
        var item = audioListView.Items.Cast<ListViewItem>()
            .FirstOrDefault(candidate => ReferenceEquals(candidate.Tag, source));
        if (item is null)
            return;

        item.SubItems[2].Text = source.DurationSeconds is { } seconds
            ? $"{seconds:0.0}s"
            : "—";
        item.SubItems[3].Text = source.SampleRate is { } sampleRate ? $"{sampleRate:0}" : "—";
        item.SubItems[4].Text = source.BitsPerSample?.ToString() ?? "—";
        item.SubItems[5].Text = source.Channels?.ToString() ?? "—";
        var exists = !string.IsNullOrWhiteSpace(source.ResolvedPath) && File.Exists(source.ResolvedPath);
        item.SubItems[8].Text = GetAudioSourceStatus(source, exists);
        RefreshThumbnailFileState(source, exists);
        ApplyWaveformErrorTooltip(item, source);
        if (item.Bounds.Width > 0 && item.Bounds.Height > 0)
            audioListView.Invalidate(item.Bounds);
    }

    private void SelectAudioListSource()
    {
        if (suppressAudioListSelection || audioListView.SelectedItems.Count == 0
            || audioListView.SelectedItems[0].Tag is not AudioSourceInfo source)
            return;

        CommitLyricEditRequested?.Invoke();
        selectedLibrarySource = source;
        DisplayAudioSourceProperties(source);
        if (string.IsNullOrWhiteSpace(source.ResolvedPath) || !File.Exists(source.ResolvedPath))
        {
            CancelAudioPitchPreview();
            audioPreviewTitle.Text = source.FileName;
            audioPreviewStatus.Text = "音源ファイルが見つからないため、プレビューできません。";
            audioPitchPreview.SetPreview(null, null);
            return;
        }

        session.SelectedPhonemeId = null;
        AudioLoadRequested?.Invoke(source.ResolvedPath, () =>
        {
            if (!ReferenceEquals(selectedLibrarySource, source))
                return;

            _ = ShowAudioPitchPreview(source);
            if (audioListAutoPlayBox.Checked && (IsActivePageProvider?.Invoke() ?? false))
                PlaySourceRequested?.Invoke(source, 0.0);
        });
    }

    private void OpenAudioListSelection()
    {
        if (audioListView.SelectedItems.Count == 0
            || audioListView.SelectedItems[0] is not ListViewItem item
            || item.Tag is not AudioSourceInfo source)
        {
            return;
        }

        if (item.SubItems.Count > 9 && item.SubItems[9].Tag is PhonemeEntry)
        {
            OpenMatchedPhoneme();
            return;
        }

        OpenSelectionRequested?.Invoke(source);
    }

    private void OpenMatchedPhoneme()
    {
        if (audioListView.SelectedItems.Count == 0
            || audioListView.SelectedItems[0] is not ListViewItem item
            || item.Tag is not AudioSourceInfo source
            || item.SubItems.Count <= 9
            || item.SubItems[9].Tag is not PhonemeEntry matchedPhoneme)
        {
            StatusMessage?.Invoke("一致音素のある検索結果を選択してください。");
            return;
        }

        MatchedPhonemeOpenRequested?.Invoke(source, matchedPhoneme);
    }

    public void ShowActiveAudioPitchPreview()
    {
        if (string.IsNullOrWhiteSpace(session.ActiveAudioPath))
        {
            audioPreviewTitle.Text = "音源未選択";
            audioPreviewStatus.Text = "音源を追加してください。";
            audioPitchPreview.SetPreview(null, null);
            return;
        }

        var source = session.Project.AudioSources.FirstOrDefault(item => AudioPaths.Same(item.ResolvedPath, session.ActiveAudioPath));
        if (source is null)
        {
            audioPreviewTitle.Text = Path.GetFileName(session.ActiveAudioPath);
            audioPreviewStatus.Text = "プロジェクト内の素材情報がありません。";
            audioPitchPreview.SetPreview(null, null);
            return;
        }

        if (session.Wave is null || !AudioPaths.Same(session.ActiveAudioPath, source.ResolvedPath))
        {
            AudioLoadRequested?.Invoke(source.ResolvedPath, () =>
            {
                lastPreviewedAudioPath = session.ActiveAudioPath ?? string.Empty;
                _ = ShowAudioPitchPreview(source);
            });
            return;
        }

        lastPreviewedAudioPath = session.ActiveAudioPath ?? string.Empty;
        _ = ShowAudioPitchPreview(source);
    }

    private async Task ShowAudioPitchPreview(AudioSourceInfo source)
    {
        try
        {
            await ShowAudioPitchPreviewCore(source);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (!IsDisposed && !Disposing)
                audioPreviewStatus.Text = ErrorReporting.StatusText("ピッチカーブを表示できませんでした", ex);
        }
    }

    private async Task ShowAudioPitchPreviewCore(AudioSourceInfo source)
    {
        if (session.Settings.CollapseAudioPreviewPane || session.Settings.CollapseAudioPitchGraph)
        {
            CancelAudioPitchPreview();
            audioPreviewTitle.Text = Path.GetFileName(source.ResolvedPath);
            audioPreviewStatus.Text = "ピッチグラフは折りたたまれています。";
            audioPitchPreview.SetPreview(null, null);
            return;
        }

        CancelAudioPitchPreview();
        pitchPreviewCancellation = new CancellationTokenSource();
        var cancellationToken = pitchPreviewCancellation.Token;
        var generation = pitchPreviewGeneration;
        var sourcePath = source.ResolvedPath;
        var sourceWave = session.Wave;
        audioPreviewTitle.Text = Path.GetFileName(sourcePath);

        if (sourceWave is null || string.IsNullOrWhiteSpace(session.ActiveAudioPath)
            || !AudioPaths.Same(session.ActiveAudioPath, sourcePath))
        {
            audioPreviewStatus.Text = "音源を読み込めません。";
            audioPitchPreview.SetPreview(null, null);
            return;
        }

        DateTime lastWriteUtc;
        try
        {
            lastWriteUtc = File.GetLastWriteTimeUtc(sourcePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            audioPreviewStatus.Text = ErrorReporting.StatusText("音源の更新日時を確認できません", ex);
            audioPitchPreview.SetPreview(sourceWave, []);
            return;
        }

        if (pitchContourCache.TryGetValue(sourcePath, out var cached)
            && cached.LastWriteUtc == lastWriteUtc)
        {
            pitchContourCache[sourcePath] = (cached.LastWriteUtc, DateTime.UtcNow, cached.Contour);
            audioPitchPreview.SetPreview(sourceWave, cached.Contour);
            SyncPitchPreviewPlaybackPosition(sourcePath);
            audioPreviewStatus.Text = $"F0カーブ: {cached.Contour.Count} voiced frames。音源をDAWへドラッグできます。";
            return;
        }

        audioPitchPreview.SetPreview(sourceWave, []);
        SyncPitchPreviewPlaybackPosition(sourcePath);
        audioPreviewStatus.Text = "ピッチカーブを解析中…";
        try
        {
            var contour = await BackgroundWork.RunPitchContourAsync(sourceWave, cancellationToken);
            if (cancellationToken.IsCancellationRequested || generation != pitchPreviewGeneration)
                return;

            if (pitchContourCache.Count >= 256 && !pitchContourCache.ContainsKey(sourcePath))
            {
                var oldest = pitchContourCache.MinBy(item => item.Value.LastAccessUtc);
                pitchContourCache.Remove(oldest.Key);
            }
            pitchContourCache[sourcePath] = (lastWriteUtc, DateTime.UtcNow, contour);
            audioPitchPreview.SetPreview(sourceWave, contour);
            SyncPitchPreviewPlaybackPosition(sourcePath);
            audioPreviewStatus.Text = contour.Count == 0
                ? "有声音と判定できるピッチ区間がありません。"
                : $"F0カーブ: {contour.Count} voiced frames。音源をDAWへドラッグできます。";
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    public void CancelAudioPitchPreview()
    {
        pitchPreviewGeneration++;
        pitchPreviewCancellation?.Cancel();
        pitchPreviewCancellation?.Dispose();
        pitchPreviewCancellation = null;
    }

    private void AttachLibraryDropTargets(params Control[] targets)
    {
        foreach (var target in targets)
        {
            target.AllowDrop = true;
            target.DragEnter += (_, e) =>
            {
                if (!session.IsInternalFileDrag && e.Data?.GetDataPresent(DataFormats.FileDrop) == true)
                    e.Effect = DragDropEffects.Copy;
                else
                    e.Effect = DragDropEffects.None;
            };
            target.DragDrop += (_, e) =>
            {
                if (session.IsInternalFileDrag || e.Data?.GetData(DataFormats.FileDrop) is not string[] droppedPaths || droppedPaths.Length == 0)
                    return;
                LibraryPathsDropped?.Invoke(droppedPaths);
            };
        }
    }

    public void AdvanceAudioListPlayback(bool wrapAround)
    {
        if (audioListView.Items.Count == 0)
        {
            StopPlaybackRequested?.Invoke();
            return;
        }

        var currentIndex = -1;
        if (audioListView.SelectedItems.Count > 0)
            currentIndex = audioListView.SelectedItems[0].Index;
        else if (!string.IsNullOrWhiteSpace((PlaybackStateProvider?.Invoke().Path)))
        {
            var normalizedPlaybackPath = AudioPaths.Normalize(PlaybackStateProvider?.Invoke().Path);
            for (var i = 0; i < audioListView.Items.Count; i++)
            {
                if (audioListView.Items[i].Tag is AudioSourceInfo candidate
                    && AudioPaths.SameAsNormalized(candidate.ResolvedPath, normalizedPlaybackPath))
                {
                    currentIndex = i;
                    break;
                }
            }
        }

        var total = audioListView.Items.Count;
        var limit = wrapAround ? total : Math.Max(0, total - 1 - currentIndex);
        for (var offset = 1; offset <= limit; offset++)
        {
            var nextIndex = (currentIndex + offset + total) % total;
            if (audioListView.Items[nextIndex].Tag is AudioSourceInfo nextSource
                && !string.IsNullOrWhiteSpace(nextSource.ResolvedPath)
                && File.Exists(nextSource.ResolvedPath))
            {
                SelectAudioListPaths([nextSource.ResolvedPath]);
                selectedLibrarySource = nextSource;
                DisplayAudioSourceProperties(nextSource);
                PlaySourceRequested?.Invoke(nextSource, 0.0);
                if (!session.Settings.CollapseAudioPreviewPane && (IsActivePageProvider?.Invoke() ?? false))
                {
                    AudioLoadRequested?.Invoke(nextSource.ResolvedPath, () =>
                    {
                        if (ReferenceEquals(selectedLibrarySource, nextSource))
                            _ = ShowAudioPitchPreview(nextSource);
                    });
                }
                return;
            }
        }

        StopPlaybackRequested?.Invoke();
    }

    private void PersistAudioListPlaybackSettings()
    {
        session.Settings.AutoPlayAudioListOnSelect = audioListAutoPlayBox.Checked;
        session.Settings.LoopAudioListPlayback = audioListLoopBox.Checked;
        session.Settings.ContinuousAudioListPlayback = audioListContinuousBox.Checked;
        AppSettingsStore.Save(session.Settings);
    }

    private void SyncPitchPreviewPlaybackPosition(string sourcePath)
    {
        var playbackState = PlaybackStateProvider?.Invoke();
        if (playbackState?.Path is not null
            && playbackState.Value.Position is { } positionSeconds
            && AudioPaths.Same(playbackState.Value.Path, sourcePath))
        {
            audioPitchPreview.SetPlaybackPosition(positionSeconds);
        }
    }
}
