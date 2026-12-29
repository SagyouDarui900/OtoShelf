using OtoShelf.Models;

namespace OtoShelf;

/// <summary>MainNavigationController が MainForm 側へ依頼する処理。</summary>
internal sealed record MainNavigationCallbacks(
    Action CommitLyricEdit,
    Action<int> RefreshPlaybackPositionForPage,
    Action RefreshCutPage,
    Action RefreshLyricPageIfNeeded,
    Action RefreshListPageIfNeeded,
    Func<string?> NavDragFilePath,
    Func<PhonemeEntry?> SelectedEntry,
    Action<PhonemeEntry> EnsureClipForDrag,
    Func<PhonemeEntry, bool> PhonemeExists,
    Action PushUndo,
    Action<int> SetUseCount,
    Action MarkProjectDirty,
    Action ApplyFilter,
    Action<string> SetStatus,
    Action<bool> SetInternalDrag,
    Func<string?>? CustomIconPathProvider = null,
    Action? SetCustomIconRequested = null,
    Action? ResetCustomIconRequested = null);

/// <summary>
/// 画面切り替えナビゲーションと WAV ドラッグ用バッジの制御。
/// MainForm から分離した。ページ固有の再表示や再生連携はコールバックで依頼する。
/// </summary>
internal sealed class MainNavigationController : IDisposable
{
    private readonly Control workArea;
    private readonly Control[] pages;
    private readonly MainNavigationCallbacks callbacks;

    private readonly PictureBox navIcon = new() { Dock = DockStyle.Top, Height = 82, SizeMode = PictureBoxSizeMode.CenterImage, BackColor = UiTheme.SurfaceElevated, Cursor = Cursors.Hand };

    private Bitmap? navWaveImage;
    private Bitmap? navWaveImageDisabled;
    private string? cachedCustomIconPath;
    private Bitmap? customIconImage;
    private Bitmap? customIconImageDisabled;

    private readonly ContextMenuStrip navIconMenu = new();

    private readonly Label navFileLabel = new() { Text = "未選択", Dock = DockStyle.Top, Height = 24, TextAlign = ContentAlignment.MiddleCenter, ForeColor = UiTheme.TextMuted, BackColor = UiTheme.SurfacePanel, Font = UiTheme.CreateFont(-1f), AutoEllipsis = true, Cursor = Cursors.Hand };

    private readonly ToolTip uiToolTip = new();

    private readonly Button cutNavButton = new() { Text = "Audio Cut", Dock = DockStyle.Top, Height = 38, FlatStyle = FlatStyle.Flat, ForeColor = UiTheme.TextPrimary };

    private readonly Button lyricNavButton = new() { Text = "Lyric Table", Dock = DockStyle.Top, Height = 38, FlatStyle = FlatStyle.Flat, ForeColor = UiTheme.TextPrimary };

    private readonly Button audioListNavButton = new() { Text = "Audio List", Dock = DockStyle.Top, Height = 38, FlatStyle = FlatStyle.Flat, ForeColor = UiTheme.TextPrimary };

    private Panel? navigationPanel;

    private int activePageIndex;

    private Point navDragStart;

    private bool navDragPending;

    public MainNavigationController(
        Control workArea,
        Control cutPage,
        Control lyricPage,
        Control listPage,
        MainNavigationCallbacks callbacks)
    {
        this.workArea = workArea;
        pages = [cutPage, lyricPage, listPage];
        this.callbacks = callbacks;
    }

    public int ActivePageIndex => activePageIndex;

    public Panel BuildNavigationPanel()
    {
        var navigation = new Panel { Dock = DockStyle.Left, Width = MainNavigationLayout.ComputeNavDimensions(UiTheme.BaseFontSize).NavWidth, BackColor = UiTheme.NavBackground, Padding = new Padding(8) };
        navigationPanel = navigation;

        navIcon.MouseDown += OnNavIconMouseDown;
        navIcon.MouseMove += OnNavIconMouseMove;
        navIcon.MouseUp += (_, _) => navDragPending = false;
        navFileLabel.MouseDown += OnNavIconMouseDown;
        navFileLabel.MouseMove += OnNavIconMouseMove;
        navFileLabel.MouseUp += (_, _) => navDragPending = false;
        ConfigureNavIconContextMenu();
        lyricNavButton.Click += (_, _) => ShowPage(1);
        cutNavButton.Click += (_, _) => ShowPage(0);
        audioListNavButton.Click += (_, _) => ShowPage(2);
        UiControlHelpers.StyleNavButton(cutNavButton);
        UiControlHelpers.StyleNavButton(lyricNavButton);
        UiControlHelpers.StyleNavButton(audioListNavButton);
        navigation.TabIndex = 0;
        cutNavButton.TabIndex = 0;
        lyricNavButton.TabIndex = 1;
        audioListNavButton.TabIndex = 2;
        cutNavButton.AccessibleName = "Audio Cut画面";
        lyricNavButton.AccessibleName = "Lyric Table画面";
        audioListNavButton.AccessibleName = "Audio List画面";
        navIcon.AccessibleName = "切り出し音声のドラッグ用アイコン";
        navIcon.AccessibleDescription = "切り出し済みまたは開いている音声ファイルをDAWへドラッグできます。";
        navFileLabel.AccessibleName = "選択中の音声ファイル名";
        navigation.Controls.Add(audioListNavButton);
        navigation.Controls.Add(lyricNavButton);
        navigation.Controls.Add(cutNavButton);
        navigation.Controls.Add(navFileLabel);
        navigation.Controls.Add(navIcon);
        return navigation;
    }

    private void ConfigureNavIconContextMenu()
    {
        if (callbacks.SetCustomIconRequested is null && callbacks.ResetCustomIconRequested is null)
            return;

        var setIconItem = new ToolStripMenuItem("アイコン画像を設定…");
        setIconItem.Click += (_, _) => callbacks.SetCustomIconRequested?.Invoke();
        var resetIconItem = new ToolStripMenuItem("アイコン画像をリセット");
        resetIconItem.Click += (_, _) => callbacks.ResetCustomIconRequested?.Invoke();
        navIconMenu.Items.Add(setIconItem);
        navIconMenu.Items.Add(resetIconItem);
        navIconMenu.Opening += (_, _) =>
        {
            setIconItem.Enabled = callbacks.SetCustomIconRequested is not null;
            resetIconItem.Enabled = callbacks.ResetCustomIconRequested is not null
                && !string.IsNullOrWhiteSpace(callbacks.CustomIconPathProvider?.Invoke());
        };
        navIcon.ContextMenuStrip = navIconMenu;
        navFileLabel.ContextMenuStrip = navIconMenu;
    }

    public void Dispose()
    {
        navIconMenu.Dispose();
        uiToolTip.Dispose();
        navWaveImage?.Dispose();
        navWaveImageDisabled?.Dispose();
        customIconImage?.Dispose();
        customIconImageDisabled?.Dispose();
        navFileLabel.Font.Dispose();
    }

    public void ShowPage(int index)
    {
        if (index < 0 || index > 2 || index == activePageIndex)
            return;

        callbacks.CommitLyricEdit();
        activePageIndex = index;
        UpdateNavigationButtons();

        // 切り替え中の途中描画（背景露出や空テーブル表示）を抑止する。
        // 可視切替とレイアウト確定を描画停止中に終えてから、ページ固有の
        // 再表示を行う。Refresh* を描画停止・レイアウト中断中に呼ぶと、
        // 再バインドなどが止まることがあるため、ここでは呼ばない。
        UiControlHelpers.SuspendDrawing(workArea);
        workArea.SuspendLayout();
        try
        {
            pages[index].Visible = true;
            for (var i = 0; i < pages.Length; i++)
            {
                if (i != index && pages[i].Visible)
                    pages[i].Visible = false;
            }
        }
        finally
        {
            workArea.ResumeLayout(performLayout: true);
            UiControlHelpers.ResumeDrawing(workArea);
        }

        callbacks.RefreshPlaybackPositionForPage(index);
        if (index == 0)
        {
            callbacks.RefreshCutPage();
        }
        else if (index == 1)
        {
            callbacks.RefreshLyricPageIfNeeded();
        }
        else if (index == 2)
        {
            callbacks.RefreshListPageIfNeeded();
        }
    }

    private void UpdateNavigationButtons()
    {
        UiControlHelpers.SetNavButtonActive(cutNavButton, activePageIndex == 0);
        UiControlHelpers.SetNavButtonActive(lyricNavButton, activePageIndex == 1);
        UiControlHelpers.SetNavButtonActive(audioListNavButton, activePageIndex == 2);
    }

    public void UpdateBadge()
    {
        EnsureBadgeImages();

        var activeEnabled = customIconImage ?? navWaveImage!;
        var activeDisabled = customIconImageDisabled ?? navWaveImageDisabled!;
        var path = callbacks.NavDragFilePath();
        if (string.IsNullOrWhiteSpace(path))
        {
            if (!ReferenceEquals(navIcon.Image, activeDisabled))
                navIcon.Image = activeDisabled;
            if (!string.Equals(navFileLabel.Text, "未選択", StringComparison.Ordinal))
                navFileLabel.Text = "未選択";
            uiToolTip.SetToolTip(navIcon, "切り出し済みまたは開いている音声をDAWへドラッグできます（右クリックでアイコン画像を設定）");
            uiToolTip.SetToolTip(navFileLabel, string.Empty);
            return;
        }

        var fileName = Path.GetFileName(path);
        if (!ReferenceEquals(navIcon.Image, activeEnabled))
            navIcon.Image = activeEnabled;
        if (!string.Equals(navFileLabel.Text, fileName, StringComparison.Ordinal))
            navFileLabel.Text = fileName;
        var tip = $"DAWへドラッグ＆ドロップ: {fileName}（右クリックでアイコン画像を設定）";
        uiToolTip.SetToolTip(navIcon, tip);
        uiToolTip.SetToolTip(navFileLabel, tip);
    }

    private void EnsureBadgeImages()
    {
        navWaveImage ??= NavWaveImageFactory.Create(enabled: true);
        navWaveImageDisabled ??= NavWaveImageFactory.Create(enabled: false);

        var iconPath = callbacks.CustomIconPathProvider?.Invoke();
        if (string.Equals(cachedCustomIconPath, iconPath, StringComparison.OrdinalIgnoreCase))
            return;

        cachedCustomIconPath = iconPath;
        var oldCustomEnabled = customIconImage;
        var oldCustomDisabled = customIconImageDisabled;
        customIconImage = null;
        customIconImageDisabled = null;

        if (!string.IsNullOrWhiteSpace(iconPath) && File.Exists(iconPath))
        {
            try
            {
                using var loaded = WicImageLoader.LoadBitmap(iconPath);
                customIconImage = NavWaveImageFactory.CreateFromImage(loaded, enabled: true);
                customIconImageDisabled = NavWaveImageFactory.CreateFromImage(loaded, enabled: false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException or ArgumentException or System.Runtime.InteropServices.COMException)
            {
                AppLog.Write(AppLogCategories.NavCustomIcon, ex, iconPath);
            }
        }

        // 先に参照を切り替えるため破棄は後で行う。
        if (ReferenceEquals(navIcon.Image, oldCustomEnabled) || ReferenceEquals(navIcon.Image, oldCustomDisabled))
            navIcon.Image = null;
        oldCustomEnabled?.Dispose();
        oldCustomDisabled?.Dispose();
    }

    public void ApplyDimensions(Panel? statusPanel)
    {
        var dimensions = MainNavigationLayout.ComputeNavDimensions(UiTheme.BaseFontSize);
        if (navigationPanel is not null)
            navigationPanel.Width = dimensions.NavWidth;
        cutNavButton.Height = dimensions.NavButtonHeight;
        lyricNavButton.Height = dimensions.NavButtonHeight;
        audioListNavButton.Height = dimensions.NavButtonHeight;
        navFileLabel.Height = dimensions.NavFileLabelHeight;
        if (statusPanel is not null)
            statusPanel.Height = dimensions.StatusBarHeight;

        // アイコン領域は、再生成されるビットマップが収まる高さにする。
        var layout = MainNavigationLayout.ComputeNavWaveImageLayout(UiTheme.BaseFontSize, NavWaveImageFactory.MeasureTextHeight());
        navIcon.Height = Math.Max(
            dimensions.NavIconHeight,
            layout.Height + UiTheme.ScaleDimension(6, UiTheme.BaseFontSize));
    }

    /// <summary>読み込み済みビットマップからカスタムアイコンを設定し、二重デコードを避ける。</summary>
    public void SetCustomIcon(string iconPath, Bitmap loadedBitmap)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(iconPath);
        ArgumentNullException.ThrowIfNull(loadedBitmap);

        var newCustomEnabled = NavWaveImageFactory.CreateFromImage(loadedBitmap, enabled: true);
        Bitmap newCustomDisabled;
        try
        {
            newCustomDisabled = NavWaveImageFactory.CreateFromImage(loadedBitmap, enabled: false);
        }
        catch
        {
            newCustomEnabled.Dispose();
            throw;
        }

        var oldCustomEnabled = customIconImage;
        var oldCustomDisabled = customIconImageDisabled;
        cachedCustomIconPath = iconPath;
        customIconImage = newCustomEnabled;
        customIconImageDisabled = newCustomDisabled;
        UpdateBadge();
        oldCustomEnabled?.Dispose();
        oldCustomDisabled?.Dispose();
    }

    /// <summary>フォントやテーマ変更時にナビ画像を作り直す。旧ビットマップは差し替え後に破棄する。</summary>
    public void RegenerateImages()
    {
        var oldEnabled = navWaveImage;
        var oldDisabled = navWaveImageDisabled;
        var oldCustomEnabled = customIconImage;
        var oldCustomDisabled = customIconImageDisabled;
        navWaveImage = NavWaveImageFactory.Create(enabled: true);
        navWaveImageDisabled = NavWaveImageFactory.Create(enabled: false);
        customIconImage = null;
        customIconImageDisabled = null;
        cachedCustomIconPath = null;
        UpdateBadge();
        oldEnabled?.Dispose();
        oldDisabled?.Dispose();
        oldCustomEnabled?.Dispose();
        oldCustomDisabled?.Dispose();
    }

    private void OnNavIconMouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left)
            return;

        navDragStart = e.Location;
        navDragPending = callbacks.NavDragFilePath() is not null;
    }

    private void OnNavIconMouseMove(object? sender, MouseEventArgs e)
    {
        if (!navDragPending || (e.Button & MouseButtons.Left) != MouseButtons.Left)
            return;

        if (Math.Abs(e.X - navDragStart.X) < SystemInformation.DragSize.Width
            && Math.Abs(e.Y - navDragStart.Y) < SystemInformation.DragSize.Height)
            return;

        navDragPending = false;
        var draggedEntry = callbacks.SelectedEntry();
        if (draggedEntry is not null)
            callbacks.EnsureClipForDrag(draggedEntry);
        var path = callbacks.NavDragFilePath();
        if (path is null)
            return;

        var data = new DataObject(DataFormats.FileDrop, new[] { path });
        callbacks.SetInternalDrag(true);
        DragDropEffects effect;
        try
        {
            effect = navIcon.DoDragDrop(data, DragDropEffects.Copy);
        }
        finally
        {
            callbacks.SetInternalDrag(false);
        }
        if (effect != DragDropEffects.None)
        {
            if (draggedEntry is not null && callbacks.PhonemeExists(draggedEntry))
            {
                callbacks.PushUndo();
                if (draggedEntry.UseCount < int.MaxValue)
                    draggedEntry.UseCount++;
                callbacks.SetUseCount(draggedEntry.UseCount);
                callbacks.MarkProjectDirty();
                callbacks.ApplyFilter();
            }
            callbacks.SetStatus($"DAWへ音声ファイルを渡しました: {Path.GetFileName(path)}");
        }
    }
}
