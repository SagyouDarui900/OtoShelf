using OtoShelf.Models;

namespace OtoShelf;

/// <summary>
/// Audio List の3ペインスプリッタの状態制御。
/// AudioListView から分離した。希望比率の保持、ドラッグ位置の記録、
/// リサイズ時の再計算、プレビュー折りたたみ状態の適用を持つ。
/// 比率計算そのものは AudioListSplitterLayout の純粋関数を使う。
/// </summary>
internal sealed class AudioListSplitterController : IDisposable
{
    private readonly ProjectSession session;
    private readonly Func<bool> isActivePage;
    private readonly Action showPitchPreview;

    /// <summary>設定の保存先。null の場合は既定のユーザー設定ファイルへ保存する。テストでは一時ファイルを指定できる。</summary>
    private readonly string? settingsPath;

    private SplitContainer? outerSplitter;

    private SplitContainer? innerSplitter;

    private bool folderSplitterInitialized;

    private bool previewSplitterInitialized;

    private bool initializingSplitters;

    private bool applyingSplitterLayout;

    private double desiredFolderRatio = AudioListSplitterLayout.DefaultFolderRatio;

    private double desiredPreviewRatio = AudioListSplitterLayout.DefaultListRatio;

    private Panel? previewPane;

    private Control? pitchPreview;

    private Control? previewStatus;

    private Button? togglePreviewPaneButton;

    private Button? togglePitchGraphButton;

    private readonly System.Windows.Forms.Timer settingsSaveTimer = new() { Interval = 300 };

    private bool settingsSavePending;

    private bool disposed;

    public AudioListSplitterController(ProjectSession session, Func<bool> isActivePage, Action showPitchPreview, string? settingsPath = null)
    {
        this.session = session;
        this.isActivePage = isActivePage;
        this.showPitchPreview = showPitchPreview;
        this.settingsPath = settingsPath;
        settingsSaveTimer.Tick += (_, _) => FlushPendingSettingsSave();
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        FlushPendingSettingsSave();
        settingsSaveTimer.Dispose();
    }

    private void ScheduleSettingsSave()
    {
        // 破棄後に SplitterMoved が発火した場合、破棄済みタイマーへの
        // Stop()/Start() が ObjectDisposedException を投げるため、破棄済みなら何もしない。
        if (disposed)
            return;
        settingsSavePending = true;
        settingsSaveTimer.Stop();
        settingsSaveTimer.Start();
    }

    private void FlushPendingSettingsSave()
    {
        settingsSaveTimer.Stop();
        if (!settingsSavePending)
            return;
        settingsSavePending = false;
        SaveSettingsSafely();
    }

    /// <summary>保留中の設定保存タイマーを破棄する（終了処理で設定が別途一括保存される場合に使用）。</summary>
    internal void DiscardPendingSettingsSave()
    {
        // 破棄後に呼ばれた場合、破棄済みタイマーへの Stop() が
        // ObjectDisposedException を投げるため、破棄済みなら何もしない（D S-1）。
        if (disposed)
            return;
        settingsSaveTimer.Stop();
        settingsSavePending = false;
    }

    /// <summary>折りたたみ状態の適用で表示を切り替えるプレビュー側コントロールを接続する。</summary>
    public void AttachPreviewControls(
        Panel previewPane,
        Control pitchPreview,
        Control previewStatus,
        Button togglePreviewPaneButton,
        Button togglePitchGraphButton)
    {
        this.previewPane = previewPane;
        this.pitchPreview = pitchPreview;
        this.previewStatus = previewStatus;
        this.togglePreviewPaneButton = togglePreviewPaneButton;
        this.togglePitchGraphButton = togglePitchGraphButton;
    }

    /// <summary>
    /// 3ペインの入れ子 SplitContainer を作り、イベントを配線して初期状態を適用する。
    /// 外側: 左=フォルダー、右=内側。内側: 左=一覧、右=プレビュー。
    /// リサイズ時の位置は、保持した希望比率から再計算する。最小サイズで寄せられた
    /// 表示位置は希望比率を上書きしないため、ウィンドウを大きく戻すと希望位置へ復帰する。
    /// FixedPanel.Panel1 は、再計算までの間に SplitContainer 自身が位置を比例変更しない
    /// ようにするための設定である。最小サイズと初期位置は、実サイズが決まってから設定する。
    /// 小さいサイズで最小値を設定すると SplitContainer が例外を投げるため、
    /// AudioCutView と同じく SizeChanged で初期化する。
    /// </summary>
    public SplitContainer CreateSplitters(Control folderPanel, Control sourceListPanel, Control previewPanel)
    {
        var inner = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            SplitterWidth = AudioListSplitterLayout.AudioListSplitterWidth,
            FixedPanel = FixedPanel.Panel1,
            BackColor = UiTheme.GridLine
        };
        inner.Panel1.Controls.Add(sourceListPanel);
        inner.Panel2.Controls.Add(previewPanel);

        var outer = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            SplitterWidth = AudioListSplitterLayout.AudioListSplitterWidth,
            FixedPanel = FixedPanel.Panel1,
            BackColor = UiTheme.GridLine
        };
        outer.Panel1.Controls.Add(folderPanel);
        outer.Panel2.Controls.Add(inner);

        outerSplitter = outer;
        innerSplitter = inner;

        // タブ移動順を画面上の操作順に合わせる（フォルダー→一覧→プレビュー）。
        outer.TabIndex = 0;
        outer.Panel1.TabIndex = 0;
        outer.Panel2.TabIndex = 1;
        inner.TabIndex = 0;
        inner.Panel1.TabIndex = 0;
        inner.Panel2.TabIndex = 1;
        outer.AccessibleName = "フォルダー表示幅の調整";
        inner.AccessibleName = "プレビュー表示幅の調整";

        outer.SizeChanged += (_, _) => OnOuterSplitterSizeChanged();
        inner.SizeChanged += (_, _) => OnInnerSplitterSizeChanged();
        outer.SplitterMoved += OnFolderSplitterMoved;
        inner.SplitterMoved += OnPreviewSplitterMoved;

        ApplyCollapseState();
        TryInitializeSplitters();
        return outer;
    }

    public void TogglePreviewPane()
    {
        session.Settings.CollapseAudioPreviewPane = !session.Settings.CollapseAudioPreviewPane;
        SaveSettingsSafely();
        ApplyCollapseState();
        if (!session.Settings.CollapseAudioPreviewPane && isActivePage())
            showPitchPreview();
    }

    public void TogglePitchGraph()
    {
        session.Settings.CollapseAudioPitchGraph = !session.Settings.CollapseAudioPitchGraph;
        SaveSettingsSafely();
        ApplyCollapseState();
        if (!session.Settings.CollapseAudioPitchGraph && !session.Settings.CollapseAudioPreviewPane && isActivePage())
            showPitchPreview();
    }

    private void SaveSettingsSafely()
    {
        try
        {
            AppSettingsStore.Save(session.Settings, settingsPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            AppLog.Write(AppLogCategories.Settings, ex, "スプリッター設定を保存できませんでした");
        }
    }

    public void ApplyCollapseState()
    {
        var collapsed = session.Settings.CollapseAudioPreviewPane;
        if (previewPane is not null)
            previewPane.Visible = !collapsed;

        if (innerSplitter is not null)
        {
            if (collapsed)
            {
                // 希望比率は保持したまま折りたたむ。展開時に現在の幅で再計算する。
                if (!innerSplitter.Panel2Collapsed)
                    innerSplitter.Panel2Collapsed = true;

                // 折りたたみ時は外側 Panel2 の最小幅を一覧分だけに下げる。
                // 最小値を下げる操作は現在の幅によらず安全である。
                // 下げた後は、展開時の最小値で寄せられていたフォルダー位置を希望比率へ戻す。
                if (folderSplitterInitialized && outerSplitter is not null)
                {
                    outerSplitter.Panel2MinSize = AudioListSplitterLayout.ScaledPaneMinSizes(UiTheme.BaseFontSize).List;
                    ApplyDesiredFolderDistance();
                }
            }
            else
            {
                var wasCollapsed = innerSplitter.Panel2Collapsed;
                if (wasCollapsed)
                    innerSplitter.Panel2Collapsed = false;
                EnsureOuterSplitterForExpandedPreview();
                TryInitializeSplitters();
                if (wasCollapsed)
                {
                    // 折りたたみ中にフォントが変わっていた場合、内側の最小幅をここで更新する。
                    RefreshPaneMinSizes();
                    ApplyDesiredPreviewDistance();
                }
            }
        }

        if (pitchPreview is not null)
            pitchPreview.Visible = !session.Settings.CollapseAudioPreviewPane && !session.Settings.CollapseAudioPitchGraph;
        if (previewStatus is not null)
            previewStatus.Visible = !session.Settings.CollapseAudioPreviewPane;

        if (togglePreviewPaneButton is not null)
            togglePreviewPaneButton.Text = session.Settings.CollapseAudioPreviewPane ? "ピッチ詳細 ◀" : "ピッチ詳細 ▶";
        if (togglePitchGraphButton is not null)
            togglePitchGraphButton.Text = session.Settings.CollapseAudioPitchGraph ? "▶ ピッチグラフ" : "▼ ピッチグラフ";
    }

    /// <summary>
    /// UIフォントサイズの変更に合わせてペインの最小幅を更新する。
    /// 幅が足りない場合は何もしない。リサイズ時と展開時に再び呼ばれ、
    /// 幅が足りるようになった時点で更新される。希望比率は変えない。
    /// </summary>
    public void RefreshPaneMinSizes()
    {
        var (folderMinSize, listMinSize, previewMinSize) =
            AudioListSplitterLayout.ScaledPaneMinSizes(UiTheme.BaseFontSize);

        if (outerSplitter is not null && folderSplitterInitialized)
        {
            var panel2MinSize = AudioListSplitterLayout.OuterPanel2MinSize(
                session.Settings.CollapseAudioPreviewPane, UiTheme.BaseFontSize);
            if (outerSplitter.Width >= folderMinSize + AudioListSplitterLayout.AudioListSplitterWidth + panel2MinSize
                && (outerSplitter.Panel1MinSize != folderMinSize || outerSplitter.Panel2MinSize != panel2MinSize))
            {
                applyingSplitterLayout = true;
                try
                {
                    // 最小値を下げる場合は先に下げ、上げる場合は表示位置を先に寄せる。
                    if (folderMinSize < outerSplitter.Panel1MinSize)
                        outerSplitter.Panel1MinSize = folderMinSize;
                    if (panel2MinSize < outerSplitter.Panel2MinSize)
                        outerSplitter.Panel2MinSize = panel2MinSize;
                    outerSplitter.SplitterDistance = AudioListSplitterLayout.DisplayDistanceFromRatio(
                        desiredFolderRatio,
                        outerSplitter.Width,
                        AudioListSplitterLayout.AudioListSplitterWidth,
                        folderMinSize,
                        panel2MinSize);
                    outerSplitter.Panel1MinSize = folderMinSize;
                    outerSplitter.Panel2MinSize = panel2MinSize;
                }
                finally
                {
                    applyingSplitterLayout = false;
                }
            }
        }

        if (innerSplitter is not null && previewSplitterInitialized && !innerSplitter.Panel2Collapsed)
        {
            if (innerSplitter.Width >= listMinSize + AudioListSplitterLayout.AudioListSplitterWidth + previewMinSize
                && (innerSplitter.Panel1MinSize != listMinSize || innerSplitter.Panel2MinSize != previewMinSize))
            {
                applyingSplitterLayout = true;
                try
                {
                    if (listMinSize < innerSplitter.Panel1MinSize)
                        innerSplitter.Panel1MinSize = listMinSize;
                    if (previewMinSize < innerSplitter.Panel2MinSize)
                        innerSplitter.Panel2MinSize = previewMinSize;
                    innerSplitter.SplitterDistance = AudioListSplitterLayout.DisplayDistanceFromRatio(
                        desiredPreviewRatio,
                        innerSplitter.Width,
                        AudioListSplitterLayout.AudioListSplitterWidth,
                        listMinSize,
                        previewMinSize);
                    innerSplitter.Panel1MinSize = listMinSize;
                    innerSplitter.Panel2MinSize = previewMinSize;
                }
                finally
                {
                    applyingSplitterLayout = false;
                }
            }
        }
    }

    private void EnsureOuterSplitterForExpandedPreview()
    {
        if (outerSplitter is null || !folderSplitterInitialized)
            return;

        var folderMinSize = AudioListSplitterLayout.ScaledPaneMinSizes(UiTheme.BaseFontSize).Folder;
        var panel2MinSize = AudioListSplitterLayout.OuterPanel2MinSize(previewCollapsed: false, UiTheme.BaseFontSize);
        if (outerSplitter.Panel2MinSize == panel2MinSize)
            return;
        if (outerSplitter.Width < folderMinSize + AudioListSplitterLayout.AudioListSplitterWidth + panel2MinSize)
            return;

        var target = AudioListSplitterLayout.DisplayDistanceFromRatio(
            desiredFolderRatio,
            outerSplitter.Width,
            AudioListSplitterLayout.AudioListSplitterWidth,
            folderMinSize,
            panel2MinSize);
        applyingSplitterLayout = true;
        try
        {
            // 最小値を上げる前に希望比率の表示位置へ寄せる。
            // 寄せた位置は旧最小値の範囲内にも入る。希望比率自体は変えない。
            outerSplitter.SplitterDistance = target;
            outerSplitter.Panel2MinSize = panel2MinSize;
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

        // フォント変更時に幅不足で見送った最小幅の更新を、幅が足りるようになった時点で反映する。
        RefreshPaneMinSizes();
        ApplyDesiredFolderDistance();
    }

    private void OnInnerSplitterSizeChanged()
    {
        if (!previewSplitterInitialized)
        {
            TryInitializeSplitters();
            return;
        }

        RefreshPaneMinSizes();
        ApplyDesiredPreviewDistance();
    }

    /// <summary>
    /// 希望比率からフォルダーの表示位置を再計算する。
    /// 設定へは希望位置（クランプ前）を記録し、表示位置では上書きしない。
    /// ファイルへの保存はドラッグ時と終了時の既存経路が行う。
    /// </summary>
    private void ApplyDesiredFolderDistance()
    {
        if (outerSplitter is null || !folderSplitterInitialized)
            return;
        if (outerSplitter.Width
            < outerSplitter.Panel1MinSize + AudioListSplitterLayout.AudioListSplitterWidth + outerSplitter.Panel2MinSize)
            return;

        var display = AudioListSplitterLayout.DisplayDistanceFromRatio(
            desiredFolderRatio,
            outerSplitter.Width,
            AudioListSplitterLayout.AudioListSplitterWidth,
            outerSplitter.Panel1MinSize,
            outerSplitter.Panel2MinSize);
        session.Settings.AudioListFolderSplitterDistance = AudioListSplitterLayout.DesiredDistanceFromRatio(
            desiredFolderRatio,
            outerSplitter.Width,
            AudioListSplitterLayout.AudioListSplitterWidth);
        if (display == outerSplitter.SplitterDistance)
            return;

        applyingSplitterLayout = true;
        try
        {
            outerSplitter.SplitterDistance = display;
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
        if (innerSplitter is null || !previewSplitterInitialized
            || innerSplitter.Panel2Collapsed)
            return;
        if (innerSplitter.Width
            < innerSplitter.Panel1MinSize + AudioListSplitterLayout.AudioListSplitterWidth + innerSplitter.Panel2MinSize)
            return;

        var display = AudioListSplitterLayout.DisplayDistanceFromRatio(
            desiredPreviewRatio,
            innerSplitter.Width,
            AudioListSplitterLayout.AudioListSplitterWidth,
            innerSplitter.Panel1MinSize,
            innerSplitter.Panel2MinSize);
        session.Settings.AudioListPreviewSplitterDistance = AudioListSplitterLayout.DesiredDistanceFromRatio(
            desiredPreviewRatio,
            innerSplitter.Width,
            AudioListSplitterLayout.AudioListSplitterWidth);
        if (display == innerSplitter.SplitterDistance)
            return;

        applyingSplitterLayout = true;
        try
        {
            innerSplitter.SplitterDistance = display;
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
        if (folderSplitterInitialized || outerSplitter is null)
            return;

        var folderMinSize = AudioListSplitterLayout.ScaledPaneMinSizes(UiTheme.BaseFontSize).Folder;
        var panel2MinSize = AudioListSplitterLayout.OuterPanel2MinSize(session.Settings.CollapseAudioPreviewPane, UiTheme.BaseFontSize);
        if (outerSplitter.Width < folderMinSize + AudioListSplitterLayout.AudioListSplitterWidth + panel2MinSize)
            return;

        desiredFolderRatio = AudioListSplitterLayout.InitialDesiredRatio(
            session.Settings.AudioListFolderSplitterDistance,
            outerSplitter.Width,
            AudioListSplitterLayout.AudioListSplitterWidth,
            AudioListSplitterLayout.DefaultFolderRatio);
        var target = AudioListSplitterLayout.DisplayDistanceFromRatio(
            desiredFolderRatio,
            outerSplitter.Width,
            AudioListSplitterLayout.AudioListSplitterWidth,
            folderMinSize,
            panel2MinSize);
        applyingSplitterLayout = true;
        try
        {
            // 既定の最小値で位置を設定してから最小値を上げる。
            // 目標位置は新しい最小値の範囲内にあるため、どちらの順序でも例外にならない。
            outerSplitter.SplitterDistance = target;
            outerSplitter.Panel1MinSize = folderMinSize;
            outerSplitter.Panel2MinSize = panel2MinSize;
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
            || innerSplitter is null || innerSplitter.Panel2Collapsed)
            return;

        // 外側の位置設定直後は内側の幅が未確定の場合があるため、レイアウトを確定させる。
        outerSplitter?.PerformLayout();
        var (_, listMinSize, previewMinSize) = AudioListSplitterLayout.ScaledPaneMinSizes(UiTheme.BaseFontSize);
        if (innerSplitter.Width < listMinSize + AudioListSplitterLayout.AudioListSplitterWidth + previewMinSize)
            return;

        desiredPreviewRatio = AudioListSplitterLayout.InitialDesiredRatio(
            session.Settings.AudioListPreviewSplitterDistance,
            innerSplitter.Width,
            AudioListSplitterLayout.AudioListSplitterWidth,
            AudioListSplitterLayout.DefaultListRatio);
        var target = AudioListSplitterLayout.DisplayDistanceFromRatio(
            desiredPreviewRatio,
            innerSplitter.Width,
            AudioListSplitterLayout.AudioListSplitterWidth,
            listMinSize,
            previewMinSize);
        applyingSplitterLayout = true;
        try
        {
            innerSplitter.SplitterDistance = target;
            innerSplitter.Panel1MinSize = listMinSize;
            innerSplitter.Panel2MinSize = previewMinSize;
        }
        finally
        {
            applyingSplitterLayout = false;
        }

        previewSplitterInitialized = true;
    }

    private void OnFolderSplitterMoved(object? sender, SplitterEventArgs e)
    {
        if (applyingSplitterLayout || !folderSplitterInitialized || outerSplitter is null)
            return;

        RecordFolderDistance(outerSplitter.SplitterDistance, outerSplitter.Width);
        ScheduleSettingsSave();
    }

    private void OnPreviewSplitterMoved(object? sender, SplitterEventArgs e)
    {
        if (applyingSplitterLayout || !previewSplitterInitialized || innerSplitter is null
            || innerSplitter.Panel2Collapsed)
            return;

        RecordPreviewDistance(innerSplitter.SplitterDistance, innerSplitter.Width);
        ScheduleSettingsSave();
    }

    /// <summary>
    /// ドラッグで決まった希望位置を記録する。希望比率を現在の全体幅から求め、
    /// 設定へは希望位置（ドラッグ位置そのもの）を保存する。
    /// ドラッグ位置は最小値の範囲内にあるため、希望位置と表示位置は一致する。
    /// </summary>
    internal void RecordFolderDistance(int distance, int totalSize)
    {
        desiredFolderRatio = AudioListSplitterLayout.RatioFromDistance(distance, totalSize, AudioListSplitterLayout.AudioListSplitterWidth);
        session.Settings.AudioListFolderSplitterDistance = distance;
    }

    internal void RecordPreviewDistance(int distance, int totalSize)
    {
        desiredPreviewRatio = AudioListSplitterLayout.RatioFromDistance(distance, totalSize, AudioListSplitterLayout.AudioListSplitterWidth);
        session.Settings.AudioListPreviewSplitterDistance = distance;
    }
}
