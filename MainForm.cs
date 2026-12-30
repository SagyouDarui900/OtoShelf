using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using NAudio.Wave;
using OtoShelf.Audio;
using OtoShelf.Models;

namespace OtoShelf;

/// <summary>
/// アプリケーションの調整役。メニュー・ナビゲーション・ステータス表示と、
/// 3画面（AudioCutView / LyricTableView / AudioListView）および
/// 再生・監視・クリップ生成サービスの連携を担う。
/// </summary>
public sealed class MainForm : Form
{
    private readonly ProjectSession session = new();
    // CA2213: Controls ツリーへ追加した子コントロールは親の base.Dispose が破棄するため、明示的な Dispose は不要である。
#pragma warning disable CA2213
    private readonly AudioCutView cutView;
    private readonly LyricTableView lyricView;
    private readonly AudioListView listView;
#pragma warning restore CA2213

    private OnsoProject project { get => session.Project; set => session.Project = value; }
    private string? projectPath { get => session.ProjectPath; set => session.ProjectPath = value; }
    private WaveFile? wave { get => session.Wave; set => session.Wave = value; }
    private string? activeAudioPath { get => session.ActiveAudioPath; set => session.ActiveAudioPath = value; }
    private Guid? selectedPhonemeId { get => session.SelectedPhonemeId; set => session.SelectedPhonemeId = value; }
    private bool isDirty { get => session.IsDirty; set => session.IsDirty = value; }
    private AppSettings appSettings { get => session.Settings; set => session.Settings = value; }
    private List<MoraUnit> lyricUnits { get => session.LyricUnits; set => session.LyricUnits = value; }
    private string activeLyrics { get => session.ActiveLyrics; set => session.ActiveLyrics = value; }
    private string? lyricSequenceAudioPath { get => session.LyricSequenceAudioPath; set => session.LyricSequenceAudioPath = value; }
    private int lyricIndex { get => session.LyricIndex; set => session.LyricIndex = value; }
    private List<PhonemeEntry>? candidateEntries { get => session.CandidateEntries; set => session.CandidateEntries = value; }
    private bool isInternalFileDrag { get => session.IsInternalFileDrag; set => session.IsInternalFileDrag = value; }

    private MainMenuBuilder? mainMenu;

    // CA2213: Controls ツリーへ追加した子コントロールは親の base.Dispose が破棄するため、明示的な Dispose は不要である。
#pragma warning disable CA2213
    private readonly Panel workArea = new() { Dock = DockStyle.Fill, BackColor = UiTheme.AppBackground };

    private Panel? statusPanel;

    private readonly Label status = new() { AutoSize = true, Text = "プロジェクトを開くか、音源を追加してください（Ctrl+F）" };
#pragma warning restore CA2213

    private readonly UndoRedoHistory<EditorState> editHistory = new(100);

    // CA2213: Dispose() 自体は呼ばないが、Dispose 内で DisposeFolderWatcher・Stop・DisposePlaybackAndClips を呼んでおり、PlaybackCoordinator.Dispose() と同じ解放を行っている。
#pragma warning disable CA2213
    private readonly PlaybackCoordinator playbackCoordinator;
#pragma warning restore CA2213

    private readonly MainNavigationController navigation;

    private readonly AudioLibraryScanCoordinator scanCoordinator;

    private bool pendingShiftRegister;

    private bool startupLauncherShown;

    private bool restartConfirmed;

    // トークンの WaitHandle を取得しないため Dispose は不要。実行中タスクとの競合を避け、Cancel のみ行う。
    // CA2213: 上記の設計により Dispose しない。
#pragma warning disable CA2213
    private CancellationTokenSource? audioLoadCancellation;
#pragma warning restore CA2213

    private long audioLoadGeneration;

    // プロジェクト読み込みの再入防止ゲート。読み込み中は2回目の開始を止める。
    private readonly SingleFlightGate projectLoadGate = new();

    public MainForm()
    {
        UiTheme.ApplyTheme(UiTheme.ParseMode(appSettings.UiThemeMode));
        UiTheme.SetBaseFontSize(appSettings.UiFontSize);
        cutView = new AudioCutView(session);
        lyricView = new LyricTableView(session) { Visible = false };
        listView = new AudioListView(session) { Visible = false };
        playbackCoordinator = new PlaybackCoordinator(
            session,
            cutView,
            listView,
            this,
            SetStatus,
            UpdateWindowTitle,
            UpdateNavWavBadge,
            () => SelectedEntry,
            action => UiControlHelpers.PostToUi(this, action),
            () => RunObserved(RescanAudioFoldersAsync));
        navigation = new MainNavigationController(
            workArea,
            cutView,
            lyricView,
            listView,
            new MainNavigationCallbacks(
                CommitLyricEdit: () => cutView.CommitPendingLyricEdit(),
                RefreshPlaybackPositionForPage: playbackCoordinator.RefreshPlaybackPositionForPage,
                RefreshCutPage: () =>
                {
                    cutView.RefreshAudioCutTimeline(selectedPhonemeId ?? SelectedEntry?.Id);
                    cutView.InvalidateWaveform();
                },
                RefreshLyricPageIfNeeded: () =>
                {
                    if (appSettings.GenerateTableOnTabSwitch && lyricView.PhonemeTableDirty)
                        lyricView.RefreshPhonemeTable(selectedPhonemeId ?? SelectedEntry?.Id);
                },
                RefreshListPageIfNeeded: () =>
                {
                    if (!string.Equals(listView.LastPreviewedAudioPath, activeAudioPath ?? string.Empty, StringComparison.OrdinalIgnoreCase))
                        listView.ShowActiveAudioPitchPreview();
                },
                NavDragFilePath: playbackCoordinator.GetNavDragFilePath,
                SelectedEntry: () => SelectedEntry,
                EnsureClipForDrag: playbackCoordinator.EnsureClipForDrag,
                PhonemeExists: entry => project.Phonemes.Contains(entry),
                PushUndo: PushUndo,
                SetUseCount: cutView.SetUseCount,
                MarkProjectDirty: MarkProjectDirty,
                ApplyFilter: () => ApplyFilter(),
                SetStatus: SetStatus,
                SetInternalDrag: value => isInternalFileDrag = value,
                CustomIconPathProvider: () => project.IconImagePath,
                CustomIconDataProvider: () => project.IconImageBase64,
                SetCustomIconRequested: SelectCustomIconImage,
                ResetCustomIconRequested: ResetCustomIconImage));
        scanCoordinator = new AudioLibraryScanCoordinator(
            session,
            playbackCoordinator,
            listView,
            this,
            new AudioLibraryScanCallbacks(
                SetStatus: SetStatus,
                RefreshSelector: RefreshAudioSourceSelector,
                RefreshSelectorWithFolder: RefreshAudioSourceSelectorWithFolder,
                ApplyFilter: () => ApplyFilter(),
                SetActiveLyricSequence: SetActiveLyricSequence,
                ClearWave: cutView.ClearWave,
                LoadAudioSource: (path, afterLoad) => LoadAudioSource(path, afterLoad),
                LoadAudioSourceWithWave: (path, preloadedWave, afterLoad) => LoadAudioSource(path, preloadedWave, afterLoad),
                IsDisposed: () => IsDisposed));
        WireViews();

        DoubleBuffered = true;
        Text = "OtoShelf";
        UiControlHelpers.ApplyAppIcon(this);
        Width = 1400; Height = 850; KeyPreview = true; MinimumSize = new Size(1000, 650);
        Font = UiTheme.CreateFont();
        RestoreWindowState();
        session.AutoSaveCompleted += OnAutoSaveCompleted;
        session.AutoSaveFailed += OnAutoSaveFailed;
        BuildUi();
        RefreshAudioSourceSelector(null);
        UpdateWindowTitle();
        KeyDown += OnKeyDown;
        KeyUp += OnKeyUp;
        FormClosing += OnFormClosing;
        Shown += (_, _) => OnFirstShown();
    }

    private void WireViews()
    {
        playbackCoordinator.AttachViews();
        cutView.SelectedEntryProvider = () => SelectedEntry;
        cutView.UndoSnapshotRequested += PushUndo;
        cutView.UndoRequested += Undo;
        cutView.RedoRequested += Redo;
        cutView.ProjectDirty += MarkProjectDirty;
        cutView.FilterRefreshRequested += () => ApplyFilter();
        cutView.AudioSourceListRefreshRequested += () => listView.RefreshAudioSourceList(activeAudioPath);
        cutView.StatusRefreshRequested += UpdateStatus;
        cutView.StatusMessage += message => SetStatus(message);
        cutView.NavBadgeRefreshRequested += UpdateNavWavBadge;
        cutView.GridSelectionSyncRequested += entryId => lyricView.SyncGridSelection(entryId);
        cutView.AudioSourceSelected += path => LoadAudioSource(path);
        cutView.AudioLoadRequested += (path, afterLoad) => LoadAudioSource(path, afterLoad);
        cutView.LyricCommitted += SaveCurrentLyrics;
        cutView.EntryEditRequested += EditSelected;
        cutView.EntryDeleteRequested += DeleteSelected;
        cutView.AmplitudeScaleChanged += scale => listView.SetPitchPreviewAmplitudeScale(scale);

        lyricView.SelectedEntryProvider = () => SelectedEntry;
        lyricView.CaptureStateProvider = CaptureEditorState;
        lyricView.ApplyFilterRequested += force => ApplyFilter(forcePopulateTable: force);
        lyricView.EntrySelected += LoadSelected;
        lyricView.EntryPreviewRequested += entry => LoadSelected(entry, forcePreview: true);
        lyricView.PushUndoStateRequested += state => editHistory.Push(state);
        lyricView.UndoSnapshotRequested += PushUndo;
        lyricView.ProjectDirty += MarkProjectDirty;
        lyricView.StatusMessage += message => SetStatus(message);
        lyricView.CommitLyricEditRequested += () => cutView.CommitPendingLyricEdit();
        lyricView.LyricProgressRefreshRequested += () => cutView.UpdateLyricProgress();
        lyricView.GridEntryEdited += entry =>
        {
            if (selectedPhonemeId == entry.Id)
                cutView.SyncEntryBoxesFromGrid(entry);
            MarkProjectDirty();
            cutView.InvalidateWaveform();
        };

        listView.IsActivePageProvider = () => navigation.ActivePageIndex == 2;
        listView.PlaybackStateProvider = () => playbackCoordinator.State;
        listView.AudioLoadRequested += (path, afterLoad) => LoadAudioSource(path, afterLoad);
        listView.AudioLoadWithWaveRequested += (path, preloadedWave, afterLoad) => LoadAudioSource(path, preloadedWave, afterLoad);
        listView.UndoSnapshotRequested += PushUndo;
        listView.StatusMessage += message => SetStatus(message);
        listView.RegisterFolderRequested += () => RunObserved(scanCoordinator.RegisterAudioFolderAsync);
        listView.RescanRequested += () => RunObserved(scanCoordinator.RescanAudioFoldersAsync);
        listView.AudioSourcesRemoved += scanCoordinator.OnAudioSourcesRemoved;
        listView.AudioFolderUnregistered += scanCoordinator.OnAudioFolderUnregistered;
        listView.MatchedPhonemeOpenRequested += OpenMatchedPhoneme;
        listView.OpenSelectionRequested += source =>
        {
            var sourcePath = string.IsNullOrWhiteSpace(source.ResolvedPath) ? source.OriginalPath : source.ResolvedPath;
            if (!string.IsNullOrWhiteSpace(sourcePath))
                LoadAudioSource(sourcePath);
            navigation.ShowPage(0);
        };
        listView.LibraryPathsDropped += paths => RunObserved(() => scanCoordinator.HandleDroppedLibraryPathsAsync(paths));
        listView.CommitLyricEditRequested += () => cutView.CommitPendingLyricEdit();
        listView.AudioSourceSelectorRefreshRequested += RefreshAudioSourceSelector;
        listView.AudioSourceSelectorRefreshWithFolderRequested += RefreshAudioSourceSelectorWithFolder;
    }

    private void OpenMatchedPhoneme(AudioSourceInfo source, PhonemeEntry matchedPhoneme)
    {
        var sourcePath = string.IsNullOrWhiteSpace(source.ResolvedPath) ? source.OriginalPath : source.ResolvedPath;
        if (!string.IsNullOrWhiteSpace(sourcePath))
            LoadAudioSource(sourcePath);

        navigation.ShowPage(1);
        candidateEntries = null;
        lyricView.ClearFilterInputs();
        selectedPhonemeId = matchedPhoneme.Id;
        ApplyFilter(matchedPhoneme.Id);
        lyricView.SelectRow(matchedPhoneme.Id);
        SetStatus($"音素「{matchedPhoneme.Pronunciation}」を音素一覧で選択しました。");
    }

    private void BuildUi()
    {
        BackColor = UiTheme.AppBackground;
        ForeColor = UiTheme.TextPrimary;

        mainMenu = new MainMenuBuilder(new MainMenuActions(
            ShowProjectLauncher: () => RunObserved(ShowProjectLauncherAsync),
            CreateNewCharacter: CreateNewCharacter,
            OpenWave: () => RunObserved(OpenWaveAsync),
            OpenProject: () => RunObserved(OpenProjectAsync),
            RecentProjectsProvider: () => appSettings.RecentProjectPaths,
            OpenRecentProject: path => RunObserved(() => OpenRecentProjectAsync(path)),
            ImportNativeProject: () => RunObserved(ImportNativeProjectAsync),
            SaveProject: SaveProject,
            ExportNativeProject: ExportNativeProject,
            ExportSelectedRange: ExportSelectedRange,
            OpenProjectFolder: OpenProjectFolder,
            CanOpenProjectFolder: CanOpenProjectFolder,
            Undo: Undo,
            Redo: Redo,
            EditSelected: EditSelected,
            DeleteSelected: DeleteSelected,
            OpenSettings: OpenSettingsDialog,
            OpenCharacterAnalytics: OpenCharacterAnalyticsDialog,
            CleanupClipCache: playbackCoordinator.CleanupClipCacheNow,
            ShowUsageHelp: ShowUsageHelp,
            OpenIssuesPage: OpenIssuesPage,
            ShowAbout: ShowAboutDialog,
            RestartApp: RestartApp,
            ExitApp: Close));
        var menu = mainMenu.Menu;

        var content = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.AppBackground };
        var navigationPanel = navigation.BuildNavigationPanel();
        var work = workArea;
        UiControlHelpers.EnableDoubleBuffering(work);
        work.Controls.Add(listView);
        work.Controls.Add(lyricView);
        work.Controls.Add(cutView);
        // タブ順序: ナビゲーションで画面を選び、次に表示中の作業画面へ進む。
        work.TabIndex = 1;
        cutView.TabIndex = 0;
        lyricView.TabIndex = 1;
        listView.TabIndex = 2;

        content.Controls.Add(work);
        content.Controls.Add(navigationPanel);
        content.TabIndex = 0;

        var statusPanel = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = MainNavigationLayout.ComputeNavDimensions(UiTheme.BaseFontSize).StatusBarHeight,
            BackColor = UiTheme.SurfaceElevated,
            Padding = new Padding(8, 0, 8, 0)
        };
        this.statusPanel = statusPanel;
        status.Dock = DockStyle.Fill;
        status.AutoSize = false;
        // 長い文は折り返して2行目が読めなくなるため、末尾を省略する。
        status.AutoEllipsis = true;
        status.ForeColor = UiTheme.TextPrimary;
        status.TextAlign = ContentAlignment.MiddleLeft;
        statusPanel.Controls.Add(status);
        statusPanel.TabIndex = 1;

        navigation.ApplyDimensions(statusPanel);

        Controls.Add(content);
        Controls.Add(statusPanel);
        Controls.Add(menu);
        MainMenuStrip = menu;

        navigation.ShowPage(0);
        UpdateNavWavBadge();
    }

    private void RefreshAudioSourceSelector(string? selectedPath)
    {
        cutView.RefreshAudioSourceSelector(selectedPath);
        listView.RefreshAudioFolderTree(null);
        listView.RefreshAudioSourceList(selectedPath);
    }

    private void RefreshAudioSourceSelectorWithFolder(string? selectedPath, string? folderPath)
    {
        cutView.RefreshAudioSourceSelector(selectedPath);
        listView.RefreshAudioFolderTree(folderPath);
        listView.RefreshAudioSourceList(selectedPath);
    }

    private void SelectAudioSourceControls(string? selectedPath, IReadOnlyCollection<string>? selectedListPaths = null)
    {
        cutView.SelectAudioSourceItem(selectedPath);
        listView.SelectAudioListPaths(selectedListPaths ?? (string.IsNullOrWhiteSpace(selectedPath) ? [] : [selectedPath]));
    }

    private Task RescanAudioFoldersAsync() => scanCoordinator.RescanAudioFoldersAsync();

    private void RunObserved(Func<Task> operation)
    {
        Task task;
        try
        {
            task = operation();
        }
        catch (Exception ex)
        {
            SetStatus(ErrorReporting.StatusText("処理に失敗しました", ex));
            return;
        }

        _ = task.ContinueWith(
            completedTask =>
            {
                if (completedTask.Exception?.GetBaseException() is { } error)
                    UiControlHelpers.PostToUi(this, () => SetStatus(ErrorReporting.StatusText("処理に失敗しました", error)));
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private async Task OpenWaveAsync()
    {
        using var dialog = new OpenFileDialog
        {
            Filter = "歌唱音声 (*.wav;*.flac)|*.wav;*.flac|All files (*.*)|*.*",
            InitialDirectory = UiControlHelpers.GetDialogInitialDirectory(appSettings, DialogDirectoryKind.Audio)
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        UiControlHelpers.RememberDialogDirectoryAndSave(appSettings, DialogDirectoryKind.Audio, dialog.FileName);

        var capturedProject = project;
        var generation = ++audioLoadGeneration;
        audioLoadCancellation?.Cancel();
        audioLoadCancellation = new CancellationTokenSource();
        var token = audioLoadCancellation.Token;

        WaveFile loadedWave;
        try
        {
            SetStatus($"音声を読み込んでいます: {Path.GetFileName(dialog.FileName)}");
            loadedWave = await LoadWaveFileAsync(dialog.FileName, token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or ArgumentException or COMException)
        {
            ErrorReporting.ShowError(this, "音声を読み込めませんでした", ex, "読み込みエラー");
            return;
        }

        if (generation != audioLoadGeneration || !ReferenceEquals(capturedProject, project) || IsDisposed)
            return;

        var fullPath = Path.GetFullPath(dialog.FileName);
        scanCoordinator.RegisterOrUpdateAudioSource(fullPath, loadedWave);

        listView.CancelAudioPitchPreview();
        playbackCoordinator.Stop();
        wave = loadedWave;
        activeAudioPath = fullPath;
        selectedPhonemeId = null;
        SetActiveLyricSequence(activeAudioPath);
        RefreshAudioSourceSelector(activeAudioPath);
        cutView.SetWave(loadedWave);
        candidateEntries = null;
        cutView.ClearEntryBoxes();
        listView.ResetPreviewedPath();
        ApplyFilter();
        UpdateStatus();
        if (listView.PitchPreviewVisible)
            listView.ShowActiveAudioPitchPreview();
    }

    private void OnFirstShown()
    {
        if (startupLauncherShown || IsDisposed || !Application.MessageLoop || !appSettings.ShowProjectLauncherOnStartup || projectPath is not null)
            return;

        startupLauncherShown = true;
        UiControlHelpers.PostToUi(this, () => RunObserved(ShowProjectLauncherAsync));
    }

    private async Task ShowProjectLauncherAsync()
    {
        if (IsDisposed || projectPath is not null)
            return;

        using var dialog = new ProjectLauncherDialog(
            appSettings.RecentProjectPaths,
            appSettings.ShowProjectLauncherOnStartup);
        var result = dialog.ShowDialog(this);
        if (appSettings.ShowProjectLauncherOnStartup != dialog.ShowOnStartup)
        {
            appSettings.ShowProjectLauncherOnStartup = dialog.ShowOnStartup;
            try
            {
                AppSettingsStore.Save(appSettings);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
            {
                AppLog.Write(AppLogCategories.Settings, ex, "起動時メニュー設定を保存できませんでした");
            }
        }

        if (result != DialogResult.OK)
            return;

        switch (dialog.SelectedAction)
        {
            case ProjectLauncherAction.OpenRecent when !string.IsNullOrWhiteSpace(dialog.SelectedProjectPath):
                await OpenRecentProjectAsync(dialog.SelectedProjectPath);
                break;
            case ProjectLauncherAction.BrowseProject:
                await OpenProjectAsync();
                break;
            case ProjectLauncherAction.CreateNew:
                CreateNewCharacter();
                break;
        }
    }

    private void RestartApp()
    {
        if (!ConfirmSaveChanges())
            return;

        restartConfirmed = true;
        try
        {
            Application.Restart();
        }
        catch (Exception ex)
        {
            restartConfirmed = false;
            ErrorReporting.ShowError(this, "アプリを再起動できませんでした", ex, "再起動エラー");
        }
    }

    private void CreateNewCharacter()
    {
        if (!ConfirmSaveChanges())
            return;

        playbackCoordinator.CancelFolderScan();
        playbackCoordinator.CancelClipGeneration();
        CancelPendingAudioLoad();
        playbackCoordinator.Stop();
        listView.CancelAudioPitchPreview();
        project = new OnsoProject();
        // 前プロジェクトの自動保存の未完了世代・失敗状態を持ち越さない。
        session.MarkAutoSaveSatisfied();
        playbackCoordinator.ConfigureFolderWatchers();
        projectPath = null;
        activeAudioPath = null;
        selectedPhonemeId = null;
        wave = null;
        editHistory.Clear();
        playbackCoordinator.ClearClipCache();
        listView.ResetPreviewedPath();
        candidateEntries = null;
        SetActiveLyricSequence(null);
        RefreshAudioSourceSelector(null);
        cutView.ClearWave("音声ファイル未選択");
        listView.ClearPreview();
        isDirty = false;
        ApplyFilter();
        SetStatus("新しいキャラクターのプロジェクトを作成しました。音源を追加してください。");
    }

    private void SelectCustomIconImage()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "アイコン画像を選択",
            Filter = "画像ファイル (*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif;*.tif;*.tiff)|*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif;*.tif;*.tiff|すべてのファイル (*.*)|*.*",
            InitialDirectory = UiControlHelpers.GetDialogInitialDirectory(appSettings, DialogDirectoryKind.Icon)
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        UiControlHelpers.RememberDialogDirectoryAndSave(appSettings, DialogDirectoryKind.Icon, dialog.FileName);

        // バグ A の修正: モデルを先に更新してから SetCustomIcon を呼ぶ。
        // 逆の順序では SetCustomIcon 直後の UpdateBadge が旧パスを見て渡した画像を破棄する。
        var previousBase64 = project.IconImageBase64;
        var previousPath = project.IconImagePath;
        try
        {
            var fullPath = Path.GetFullPath(dialog.FileName);
            using var loaded = WicImageLoader.LoadBitmap(fullPath);
            using var resized = WicImageLoader.ResizeToMaxDimension(loaded);
            var base64 = WicImageLoader.EncodePngBase64(resized);
            project.IconImageBase64 = base64;
            project.IconImagePath = null;
            navigation.SetCustomIcon(
                MainNavigationController.ComputeCustomIconKey(base64, null),
                resized);
            MarkProjectDirty();
            SetStatus($"アイコン画像を設定しました: {Path.GetFileName(fullPath)}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException or ArgumentException or COMException or ExternalException)
        {
            // 失敗時はモデルを旧値へ戻し、表示も旧アイコンへ戻す。
            project.IconImageBase64 = previousBase64;
            project.IconImagePath = previousPath;
            navigation.UpdateBadge();
            AppLog.Write(AppLogCategories.CustomIconLoad, ex, dialog.FileName);
            var message = ex is COMException
                ? "画像をデコードできませんでした。WebP の場合は Microsoft Store の「WebP 画像拡張機能」が導入されているか確認してください。"
                : ErrorReporting.Describe(ex);
            MessageBox.Show(this, $"アイコン画像を読み込めませんでした。\n{message}\n\n詳細はログに記録しました: {AppLog.CurrentLogPath}", "画像エラー", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ResetCustomIconImage()
    {
        if (string.IsNullOrWhiteSpace(project.IconImageBase64) && string.IsNullOrWhiteSpace(project.IconImagePath))
            return;

        project.IconImageBase64 = null;
        project.IconImagePath = null;
        MarkProjectDirty();
        navigation.RegenerateImages();
        SetStatus("アイコン画像を既定の波形表示に戻しました。");
    }

    private void UpdateNavWavBadge() => navigation.UpdateBadge();

    private PhonemeEntry? SelectedEntry =>
        lyricView.SelectedGridEntry
        ?? (selectedPhonemeId is { } id
            ? project.Phonemes.FirstOrDefault(entry => entry.Id == id)
            : null);

    private void LoadSelected(PhonemeEntry entry) => LoadSelected(entry, forcePreview: false);

    /// <summary>
    /// 選択音素を読み込む。forcePreview の場合は行選択試聴の設定にかかわらず試聴する。
    /// 高速に選択を切り替えた場合は、最後の選択だけが再生される
    /// （LoadPhonemeEntry 側で現在の選択と一致する場合だけ適用されるため）。
    /// </summary>
    private void LoadSelected(PhonemeEntry entry, bool forcePreview)
    {
        selectedPhonemeId = entry.Id;
        cutView.LoadPhonemeEntry(entry, scrollToPhoneme: true, afterSelectionApplied: () =>
        {
            if (navigation.ActivePageIndex == 1 && (forcePreview || appSettings.AutoPlayOnTableSelect))
                playbackCoordinator.PlaySelection();
        });
        playbackCoordinator.RequestClipGeneration(entry);
        UpdateNavWavBadge();
    }

    private void EditSelected()
    {
        var entry = SelectedEntry;
        if (entry is null)
        {
            MessageBox.Show(this, "更新する音素を一覧から選択してください。", "音素未選択", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (!cutView.HasValidSelection())
        {
            SetStatus("波形の選択範囲が正しくないため、音素を更新できませんでした。");
            return;
        }
        if (!cutView.TryGetPitch(out var pitchMidi, out var pitchHz))
        {
            SetStatus("音程が正しくないため、音素を更新できませんでした。");
            return;
        }
        if (!cutView.TryGetCue(out var cueSeconds))
        {
            SetStatus("キューが正しくないため、音素を更新できませんでした。");
            return;
        }

        PushUndo();
        entry.Label = entry.Pronunciation = cutView.LabelText.Trim();
        entry.Kind = cutView.SelectedKind;
        entry.PreviousVowel = cutView.PrevText.Trim();
        entry.NextConsonant = cutView.NextText.Trim();
        entry.StartSeconds = cutView.SelectionStart;
        entry.CueSeconds = cueSeconds;
        entry.EndSeconds = cutView.SelectionEnd;
        entry.Vowel = AudioCutView.ExtractVowel(entry.Pronunciation);
        entry.Consonant = AudioCutView.ExtractConsonant(entry.Pronunciation);
        entry.PitchHz = pitchHz;
        entry.PitchMidi = pitchMidi;
        entry.PitchSortValue = pitchMidi;
        entry.Memo = cutView.MemoText.Trim();
        entry.UseCount = cutView.UseCountValue;
        entry.SourceAudioPath = activeAudioPath ?? entry.SourceAudioPath;
        entry.FileName = activeAudioPath is null ? entry.FileName : Path.GetFileNameWithoutExtension(activeAudioPath);
        playbackCoordinator.RequestClipGeneration(entry);
        MarkProjectDirty();
        candidateEntries = null;
        ApplyFilter();
        listView.RefreshAudioSourceList(activeAudioPath);
    }

    private void DeleteSelected()
    {
        var entry = SelectedEntry;
        if (entry is null)
            return;

        PushUndo();
        project.Phonemes.Remove(entry);
        project.LyricAssignments.RemoveAll(assignment => assignment.PhonemeEntryId == entry.Id);
        playbackCoordinator.RemoveCachedClip(entry.Id);
        // Undo 時の ExportedAudioPath 欠落を防ぐため、管理下 WAV の削除は保存時/キャッシュ整理時に委ねる。
        if (selectedPhonemeId == entry.Id)
            selectedPhonemeId = null;
        candidateEntries = null;
        MarkProjectDirty();
        ApplyFilter();
        listView.RefreshAudioSourceList(activeAudioPath);
    }

    private void PushUndo()
    {
        editHistory.Push(CaptureEditorState());
    }

    private void Undo()
    {
        if (!editHistory.TryUndo(CaptureEditorState(), out var previous))
            return;

        RestoreEditorState(previous);
    }

    private void Redo()
    {
        if (!editHistory.TryRedo(CaptureEditorState(), out var next))
            return;

        RestoreEditorState(next);
    }

    private EditorState CaptureEditorState() => new(
        EditorStateCloning.ClonePhonemes(project.Phonemes),
        EditorStateCloning.CloneLyricAssignments(project.LyricAssignments),
        project.Lyrics,
        activeLyrics,
        lyricSequenceAudioPath,
        lyricIndex,
        project.AudioSources.Select(source => new AudioSourceEditorState(
            source,
            source.IsBookmarked,
            [.. (source.Tags ?? [])],
            source.Memo,
            source.Lyrics)).ToList(),
        listView.GetSelectedSourcePaths(),
        SelectedEntry?.Id);

    private void RestoreEditorState(EditorState state)
    {
        project.Phonemes = state.Phonemes;
        project.LyricAssignments = state.Assignments;
        project.Lyrics = state.ProjectLyrics;
        foreach (var sourceState in state.AudioSources)
        {
            if (!project.AudioSources.Contains(sourceState.Source))
                continue;
            sourceState.Source.IsBookmarked = sourceState.IsBookmarked;
            sourceState.Source.Tags = [.. sourceState.Tags];
            sourceState.Source.Memo = sourceState.Memo;
            sourceState.Source.Lyrics = sourceState.Lyrics;
        }

        if (AudioPaths.Same(state.LyricSequenceAudioPath, lyricSequenceAudioPath))
        {
            activeLyrics = state.ActiveLyrics;
            lyricUnits = session.ParseLyrics(activeLyrics).ToList();
            lyricIndex = Math.Clamp(state.LyricIndex, 0, lyricUnits.Count);
            cutView.SetLyricInputText(activeLyrics);
            cutView.UpdateLyricProgress();
        }
        else
        {
            SetActiveLyricSequence(activeAudioPath);
        }

        selectedPhonemeId = state.SelectedPhonemeId;
        candidateEntries = null;
        isDirty = true;
        ApplyFilter();
        lyricView.SyncGridSelection(state.SelectedPhonemeId);
        listView.RefreshAudioSourceList(activeAudioPath);
        listView.SelectAudioListPaths(state.SelectedAudioSourcePaths);
    }

    private void ApplyFilter(Guid? exactPhonemeId = null, bool forcePopulateTable = false)
    {
        session.RebuildPhonemeIndexMap();
        var selectedEntryId = selectedPhonemeId ?? SelectedEntry?.Id;

        if (navigation.ActivePageIndex == 0 || exactPhonemeId is not null)
        {
            cutView.RefreshAudioCutTimeline(selectedEntryId);
        }
        // Audio Cut 非表示中の変更は、表示切り替え時の常時再構築で表示へ反映する。

        if (navigation.ActivePageIndex == 1 || forcePopulateTable || exactPhonemeId is not null)
        {
            lyricView.RefreshPhonemeTable(selectedEntryId, exactPhonemeId, forcePopulateTable);
        }
        else
        {
            lyricView.PhonemeTableDirty = true;
            SetStatus($"登録音素: {project.Phonemes.Count} 件");
        }

        UpdateNavWavBadge();
        UpdateWindowTitle();
    }

    private void RebuildPhonemeIndexMap() => session.RebuildPhonemeIndexMap();

    private async Task OpenProjectAsync()
    {
        using var dialog = new OpenFileDialog
        {
            Filter = "OtoShelf プロジェクト / 音素DB形式JSON (*.json;*.bak)|*.json;*.bak|すべてのファイル (*.*)|*.*",
            InitialDirectory = UiControlHelpers.GetDialogInitialDirectory(appSettings, DialogDirectoryKind.Project)
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        UiControlHelpers.RememberDialogDirectoryAndSave(appSettings, DialogDirectoryKind.Project, dialog.FileName);

        await OpenProjectFromPathAsync(dialog.FileName);
    }

    private async Task OpenProjectFromPathAsync(string fileName)
    {
        // 読み込み中は2回目の開始を止める。ゲートは適用と音声読み込みまで含めて保持する。
        var started = await ProjectLoadGate.TryRunProjectLoadExclusiveAsync(
            projectLoadGate,
            () => OpenProjectFromPathCoreAsync(fileName));
        if (!started)
            SetStatus("読み込み中のため、プロジェクトを開けませんでした。読み込みが終わってからもう一度試してください。");
    }

    private async Task OpenProjectFromPathCoreAsync(string fileName)
    {
        ProjectLoadResult loadResult;
        try
        {
            // 読み込みは背景で行い、UIスレッドを塞がない。
            // 完了時にフォームが破棄済みなら結果を適用しない。
            var loadedResult = await ProjectLoadGate.LoadProjectInBackgroundAsync(
                fileName,
                ProjectFileStore.Load,
                () => IsDisposed);
            if (loadedResult is null)
                return;
            loadResult = loadedResult;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or NotSupportedException or ArgumentException)
        {
            if (!IsDisposed)
                ErrorReporting.ShowError(this, "プロジェクトを読み込めませんでした", ex, "読み込みエラー");
            return;
        }

        if (IsDisposed)
            return;
        if (!ConfirmSaveChanges())
            return;

        var loaded = loadResult.Project;
        var audioPath = loaded.AudioFilePath ?? string.Empty;

        playbackCoordinator.CancelFolderScan();
        playbackCoordinator.CancelClipGeneration();
        CancelPendingAudioLoad();
        playbackCoordinator.Stop();
        listView.CancelAudioPitchPreview();
        project = loaded;
        session.MarkAutoSaveSatisfied();
        listView.SetRelinkCandidateCounts(null);
        playbackCoordinator.ConfigureFolderWatchers();
        projectPath = loadResult.ImportedFromNativeJson ? null : Path.GetFullPath(fileName);
        if (projectPath is not null)
            RememberRecentProject(projectPath);
        editHistory.Clear();
        playbackCoordinator.ClearClipCache();
        listView.ResetPreviewedPath();
        candidateEntries = null;
        selectedPhonemeId = null;
        activeAudioPath = string.IsNullOrEmpty(audioPath) ? null : audioPath;
        SetActiveLyricSequence(activeAudioPath);
        RefreshAudioSourceSelector(activeAudioPath);

        // 欠落音源の自動再リンク（登録フォルダーをスキャンして候補が1件のときだけ結び付ける）。
        // スキャンは背景で、再リンクの適用はUIスレッドで行う。
        AutoRelinkResult autoRelink;
        if (project.AudioSources.Any(AudioSourceAutoRelinker.IsMissing))
        {
            var (availableSources, scanWarnings) = await BackgroundWork.RunAsync(
                token => AudioSourceAutoRelinker.ScanAvailableSources(project, token));
            if (!ReferenceEquals(project, loaded) || IsDisposed)
                return;
            autoRelink = AudioSourceAutoRelinker.TryAutoRelink(project, availableSources, scanWarnings);
        }
        else
        {
            autoRelink = AudioSourceAutoRelinker.TryAutoRelink(project, []);
        }
        if (!ReferenceEquals(project, loaded) || IsDisposed)
            return;
        if (autoRelink.HasChanges)
        {
            if (!string.IsNullOrEmpty(audioPath)
                && autoRelink.PathRemap.TryGetValue(Path.GetFullPath(audioPath), out var remappedAudioPath))
            {
                audioPath = remappedAudioPath;
                activeAudioPath = remappedAudioPath;
                SetActiveLyricSequence(activeAudioPath);
                RefreshAudioSourceSelector(activeAudioPath);
            }
        }
        listView.SetRelinkCandidateCounts(autoRelink.CandidateCounts);

        string? audioLoadError = null;
        var audioLoaded = false;
        if (string.IsNullOrEmpty(audioPath))
        {
            wave = null;
            cutView.ClearWave("音声ファイル未設定");
        }
        else
        {
            wave = null;
            var result = await LoadAudioSourceAsync(audioPath);
            if (result.Stale)
                return;

            audioLoaded = result.Success;
            audioLoadError = result.ErrorMessage;
            if (!result.Success)
            {
                cutView.ClearWave(result.FileMissing
                    ? $"音声ファイルが見つかりません: {Path.GetFileName(audioPath)}"
                    : $"音声を読み込めません: {Path.GetFileName(audioPath)}");
            }
        }

        isDirty = loadResult.ImportedFromNativeJson || autoRelink.HasChanges;
        ApplyFilter();
        if (!audioLoaded && !string.IsNullOrEmpty(audioPath))
            SetStatus(audioLoadError is null
                ? "音声ファイルが見つかりません。音素データは保持されています。"
                : $"音声を読み込めませんでした。音素データは保持されています。{audioLoadError}");
        else if (loadResult.ImportedFromNativeJson)
            SetStatus($"音素DB形式JSONを読み込みました（{project.AudioSources.Count}音声 / {project.Phonemes.Count}音素）。元ファイルは変更しません。");
        else if (loadResult.IconSkipped)
            SetStatus("プロジェクトのアイコン画像を読み込めませんでした（UNCパスまたはプロジェクト外への相対パスのため）。アイコン画像を再設定してください。");
        else
            UpdateStatus();
        UpdateWindowTitle();
        if (listView.PitchPreviewVisible)
            listView.ShowActiveAudioPitchPreview();
    }

    private async Task ImportNativeProjectAsync()
    {
        using var dialog = new OpenFileDialog
        {
            Filter = "音素DB JSON (*.json)|*.json",
            InitialDirectory = UiControlHelpers.GetDialogInitialDirectory(appSettings, DialogDirectoryKind.Project)
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        UiControlHelpers.RememberDialogDirectoryAndSave(appSettings, DialogDirectoryKind.Project, dialog.FileName);

        // プロジェクトを開く処理と同じゲートで排他制御し、読み込み・適用の途中で
        // 別のプロジェクト差し替えが割り込まないようにする。
        var started = await ProjectLoadGate.TryRunProjectLoadExclusiveAsync(
            projectLoadGate,
            () => ImportNativeProjectCoreAsync(dialog.FileName));
        if (!started)
            SetStatus("読み込み中のため、インポートできませんでした。読み込みが終わってからもう一度試してください。");
    }

    private async Task ImportNativeProjectCoreAsync(string fileName)
    {
        OnsoProject imported;
        try
        {
            var loaded = await ProjectLoadGate.LoadProjectInBackgroundAsync(
                fileName,
                path => new ProjectLoadResult(NativeProjectImporter.Import(path), ImportedFromNativeJson: true),
                () => IsDisposed);
            if (loaded is null)
                return;
            imported = loaded.Project;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or NotSupportedException or ArgumentException)
        {
            if (!IsDisposed)
                ErrorReporting.ShowError(this, "音素DB形式JSONをインポートできませんでした", ex, "インポートエラー");
            return;
        }

        if (IsDisposed || !ConfirmSaveChanges())
            return;

        playbackCoordinator.CancelFolderScan();
        playbackCoordinator.CancelClipGeneration();
        CancelPendingAudioLoad();
        playbackCoordinator.Stop();
        listView.CancelAudioPitchPreview();
        project = imported;
        // 前プロジェクトの自動保存の未完了世代・失敗状態を持ち越さない。
        session.MarkAutoSaveSatisfied();
        playbackCoordinator.ConfigureFolderWatchers();
        projectPath = null;
        editHistory.Clear();
        playbackCoordinator.ClearClipCache();
        listView.ResetPreviewedPath();
        candidateEntries = null;
        selectedPhonemeId = null;

        activeAudioPath = string.IsNullOrWhiteSpace(project.AudioFilePath) ? null : project.AudioFilePath;
        SetActiveLyricSequence(activeAudioPath);
        RefreshAudioSourceSelector(activeAudioPath);

        string? audioLoadError = null;
        if (string.IsNullOrWhiteSpace(activeAudioPath))
        {
            wave = null;
            cutView.ClearWave("音声ファイル未設定");
        }
        else
        {
            wave = null;
            var result = await LoadAudioSourceAsync(activeAudioPath);
            if (result.Stale)
                return;

            audioLoadError = result.ErrorMessage;
            if (!result.Success)
                cutView.ClearWave($"音声を利用できません: {Path.GetFileName(activeAudioPath)}");
        }

        isDirty = true;
        ApplyFilter();
        SetStatus(audioLoadError is null
            ? $"音素DB形式JSONを読み込みました（{project.AudioSources.Count}音声 / {project.Phonemes.Count}音素）。元ファイルは変更していません。"
            : $"音素DB形式JSONを読み込みました。音声を読み込めません: {audioLoadError}");
        UpdateWindowTitle();
        if (listView.PitchPreviewVisible)
            listView.ShowActiveAudioPitchPreview();
    }

    private void SetActiveLyricSequence(string? sourcePath)
    {
        session.SetActiveLyricSequence(sourcePath);
        cutView.SetLyricInputText(session.ActiveLyrics);
        cutView.UpdateLyricProgress();
    }

    private void SaveCurrentLyrics(string value)
    {
        session.SaveCurrentLyrics(value);
        cutView.SetLyricInputText(session.ActiveLyrics);
        cutView.UpdateLyricProgress();
    }

    private void MarkProjectDirty()
    {
        isDirty = true;
        UpdateWindowTitle();
        session.RequestAutoSave();
    }

    private void OnAutoSaveCompleted()
    {
        var capturedProject = project;
        var capturedProjectPath = projectPath;
        UiControlHelpers.PostToUi(this, () =>
        {
            if (IsDisposed || !ReferenceEquals(capturedProject, project) || !string.Equals(capturedProjectPath, projectPath, StringComparison.OrdinalIgnoreCase))
                return;
            if (!session.HasPendingAutoSave)
                isDirty = false;
            UpdateWindowTitle();
            SetStatus("自動保存しました");
        });
    }

    private void OnAutoSaveFailed(Exception error)
    {
        UiControlHelpers.PostToUi(this, () =>
        {
            if (!IsDisposed)
                SetStatus(ErrorReporting.StatusText("自動保存に失敗しました", error));
        });
    }

    private void SaveProject() => TrySaveProject();

    private bool TrySaveProject(bool silent = false)
    {
        cutView.CommitPendingLyricEdit();
        var targetPath = projectPath;
        if (targetPath is null)
        {
            if (silent)
                return false;

            using var dialog = new SaveFileDialog
            {
                Filter = "OtoShelf キャラクタープロジェクト (*.json)|*.json",
                DefaultExt = "json",
                FileName = string.IsNullOrWhiteSpace(project.Name)
                    ? "キャラクター.json"
                    : FileNameSanitizer.Sanitize(project.Name) + ".json",
                InitialDirectory = UiControlHelpers.GetDialogInitialDirectory(appSettings, DialogDirectoryKind.Project)
            };
            if (dialog.ShowDialog(this) != DialogResult.OK)
                return false;
            UiControlHelpers.RememberDialogDirectoryAndSave(appSettings, DialogDirectoryKind.Project, dialog.FileName);
            targetPath = dialog.FileName;
        }

        try
        {
            var fullTargetPath = Path.GetFullPath(targetPath);
            if (ProjectFileService.IsNativeSourceOverwrite(project, fullTargetPath))
            {
                if (!silent)
                    MessageBox.Show(this, "インポート元の音素DB形式JSONは上書きできません。別の保存先を選択してください。", "上書き防止", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }

            ProjectFileService.SaveProjectFile(session, fullTargetPath);
            projectPath = fullTargetPath;
            RememberRecentProject(fullTargetPath);
            playbackCoordinator.CleanupProjectStaleClipsSafely();
            session.MarkAutoSaveSatisfied();
            isDirty = false;
            UpdateWindowTitle();
            SetStatus(silent ? "自動保存しました" : "保存しました");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            if (silent)
                SetStatus(ErrorReporting.StatusText("自動保存に失敗しました", ex));
            else
                ErrorReporting.ShowError(this, "プロジェクトを保存できませんでした", ex, "保存エラー");
            return false;
        }
    }

    /// <summary>保存済みプロジェクトのフォルダーをエクスプローラーで開く。未保存の場合は状態表示で案内する。</summary>
    private void OpenProjectFolder()
    {
        if (!CanOpenProjectFolder())
        {
            SetStatus("プロジェクトが保存されていないため、フォルダーを開けません。");
            return;
        }

        try
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(projectPath!))!;
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{directory}\"") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            ErrorReporting.ShowError(this, "フォルダーを開けませんでした", ex, "フォルダーを開くエラー");
        }
    }

    private bool CanOpenProjectFolder() =>
        !string.IsNullOrWhiteSpace(projectPath)
        && Directory.Exists(Path.GetDirectoryName(projectPath) ?? string.Empty);

    private void ExportNativeProject()
    {
        cutView.CommitPendingLyricEdit();
        using var dialog = new SaveFileDialog
        {
            Filter = "音素DB形式JSON (*.json)|*.json",
            DefaultExt = "json",
            AddExtension = true,
            FileName = string.IsNullOrWhiteSpace(project.Name)
                ? "project_native.json"
                : FileNameSanitizer.Sanitize(project.Name) + "_native.json",
            InitialDirectory = UiControlHelpers.GetDialogInitialDirectory(appSettings, DialogDirectoryKind.Export)
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        UiControlHelpers.RememberDialogDirectoryAndSave(appSettings, DialogDirectoryKind.Export, dialog.FileName);

        try
        {
            NativeProjectExporter.Export(project, dialog.FileName);
            SetStatus($"音素DB形式JSONで書き出しました: {dialog.FileName}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidOperationException)
        {
            ErrorReporting.ShowError(this, "音素DB形式JSONで書き出せませんでした", ex, "書き出しエラー");
        }
    }

    private void OpenSettingsDialog()
    {
        cutView.CommitPendingLyricEdit();
        using var dialog = new SettingsDialog(appSettings);
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        var previousTheme = UiTheme.CurrentMode;
        appSettings = dialog.ResultSettings;
        var nextTheme = UiTheme.ParseMode(appSettings.UiThemeMode);
        try
        {
            AppSettingsStore.Save(appSettings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            ErrorReporting.ShowError(this, "設定ファイルを保存できませんでした", ex, "保存エラー");
        }
        ApplyUiFontSize();
        lyricView.SetAutoPlayChecked(appSettings.AutoPlayOnTableSelect);
        playbackCoordinator.ClearClipCache();
        lyricUnits = session.ParseLyrics(activeLyrics).ToList();
        lyricIndex = session.FindNextUnassignedLyricPosition();
        cutView.UpdateLyricProgress();
        ApplyFilter(forcePopulateTable: navigation.ActivePageIndex == 1);
        if (previousTheme != nextTheme)
        {
            SetStatus("設定を保存しました。カラーテーマは次回起動時に反映されます。");
            var restartChoice = MessageBox.Show(
                this,
                "カラーテーマを反映するにはアプリを再起動する必要があります。\n今すぐ再起動しますか？",
                "再起動の確認",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (restartChoice == DialogResult.Yes)
                RestartApp();
        }
        else
        {
            SetStatus("設定を保存しました。");
        }
    }

    private void ApplyUiFontSize()
    {
        var previousSize = UiTheme.SetBaseFontSize(appSettings.UiFontSize);
        var delta = UiTheme.BaseFontSize - previousSize;
        if (Math.Abs(delta) < 0.01f)
            return;

        // フォームの Font を新しい基本サイズへ再代入してから delta を適用すると、
        // ルートへ delta がもう一度加算され、継承コントロールが二重に拡大・縮小される
        // （9→14 で19pt、14→9 で6pt）。再代入はせず、delta 適用へ一本化する。
        // 旧フォントの破棄は ApplyUiFontSizeDelta 側で行われる。
        UiControlHelpers.ApplyUiFontSizeDelta(this, delta);
        navigation.ApplyDimensions(statusPanel);
        navigation.RegenerateImages();
    }

    private void OpenCharacterAnalyticsDialog()
    {
        cutView.CommitPendingLyricEdit();
        using var dialog = new CharacterAnalyticsDialog(project, appSettings);
        dialog.ShowDialog(this);
    }

    private void ShowUsageHelp()
    {
        using var dialog = new HelpDialog();
        dialog.ShowDialog(this);
    }

    private void ShowAboutDialog()
    {
        using var dialog = new AboutDialog();
        dialog.ShowDialog(this);
    }

    private void OpenIssuesPage()
    {
        try
        {
            System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo(ErrorReporting.RepositoryIssuesUrl) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ErrorReporting.ShowError(this, "ブラウザを開けませんでした", ex);
        }
    }

    private void RestoreWindowState()
    {
        var workingArea = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, Width, Height);
        if (appSettings.WindowWidth is { } savedWidth && appSettings.WindowHeight is { } savedHeight
            && appSettings.WindowLeft is { } savedLeft && appSettings.WindowTop is { } savedTop)
        {
            var bounds = new Rectangle(savedLeft, savedTop, savedWidth, savedHeight);
            // 保存位置がどの画面の作業領域とも重ならない場合は既定位置へ戻す。
            var visible = Screen.AllScreens.Any(screen => screen.WorkingArea.IntersectsWith(bounds));
            if (visible)
            {
                StartPosition = FormStartPosition.Manual;
                Bounds = WindowBounds.ClampToWorkingArea(bounds, Screen.FromRectangle(bounds).WorkingArea);
                if (appSettings.WindowMaximized)
                    WindowState = FormWindowState.Maximized;
                return;
            }
        }

        // 既定サイズが作業領域を超える場合は収まる大きさにする。
        Width = Math.Min(Width, workingArea.Width);
        Height = Math.Min(Height, workingArea.Height);
    }

    private void SaveWindowState()
    {
        var bounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        appSettings.WindowLeft = bounds.Left;
        appSettings.WindowTop = bounds.Top;
        appSettings.WindowWidth = bounds.Width;
        appSettings.WindowHeight = bounds.Height;
        appSettings.WindowMaximized = WindowState == FormWindowState.Maximized;
        try
        {
            AppSettingsStore.Save(appSettings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Write(AppLogCategories.Settings, ex, "ウィンドウ状態を保存できませんでした");
        }
    }

    private void RememberRecentProject(string path)
    {
        appSettings.RememberRecentProject(path);
        try
        {
            AppSettingsStore.Save(appSettings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Write(AppLogCategories.Settings, ex, "最近使ったプロジェクトを保存できませんでした");
        }
    }

    private async Task OpenRecentProjectAsync(string path)
    {
        if (!File.Exists(path))
        {
            var remove = MessageBox.Show(
                this,
                $"プロジェクトファイルが見つかりません:\n{path}\n\n外付けドライブやネットワークが一時的に切断されている場合は「いいえ」を選んでください。\n履歴から削除しますか？",
                "プロジェクトが見つかりません",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2);
            if (remove == DialogResult.Yes)
            {
                appSettings.RecentProjectPaths.RemoveAll(existing =>
                    string.Equals(existing, path, StringComparison.OrdinalIgnoreCase));
                try
                {
                    AppSettingsStore.Save(appSettings);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    AppLog.Write(AppLogCategories.Settings, ex, "最近使ったプロジェクトを保存できませんでした");
                }
                SetStatus($"履歴から削除しました: {Path.GetFileName(path)}");
            }
            else
            {
                SetStatus($"プロジェクトファイルが見つかりません: {Path.GetFileName(path)}");
            }
            return;
        }

        await OpenProjectFromPathAsync(path);
    }

    private bool ConfirmSaveChanges()
    {
        cutView.CommitPendingLyricEdit();
        if (session.HasPendingAutoSave && session.FlushAutoSave())
            isDirty = false;
        if (!isDirty)
            return true;

        var result = MessageBox.Show(this, "変更を保存しますか？", "未保存の変更", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);
        return result switch
        {
            DialogResult.Yes => TrySaveProject(),
            DialogResult.No => true,
            _ => false
        };
    }

    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (!restartConfirmed && !ConfirmSaveChanges())
        {
            e.Cancel = true;
            return;
        }
        restartConfirmed = false;

        // 終了が確定した時点で自動保存を止める。保存確認で「いいえ」を選んだ後に
        // 背景保存が書き込む経路を、Dispose より前に閉じるためである。
        session.Dispose();
        listView.DiscardPendingSplitterSettingsSave();
        SaveWindowState();
        playbackCoordinator.CancelFolderScan();
        CancelPendingAudioLoad();
        playbackCoordinator.StopFolderWatching();
        playbackCoordinator.Stop();
        listView.CancelAudioPitchPreview();
        playbackCoordinator.CancelClipGeneration();
    }

    protected override void Dispose(bool disposing)
    {
        // 子コントロールが共有するフォントのため、参照だけ先に保持し、
        // 破棄は base.Dispose の後で行う。
        var formFont = disposing ? Font : null;
        if (disposing)
        {
            session.Dispose();
            playbackCoordinator.CancelFolderScan();
            CancelPendingAudioLoad();
            playbackCoordinator.DisposeFolderWatcher();
            playbackCoordinator.Stop();
            listView.CancelAudioPitchPreview();
            playbackCoordinator.CancelClipGeneration();
            playbackCoordinator.DisposePlaybackAndClips();
            navigation.Dispose();
            mainMenu?.Dispose();
        }

        base.Dispose(disposing);
        formFont?.Dispose();
    }

    private void SetStatus(string message)
    {
        if (!string.Equals(status.Text, message, StringComparison.Ordinal))
            status.Text = message;
    }

    private void UpdateWindowTitle()
    {
        var projectName = !string.IsNullOrWhiteSpace(project.Name)
            ? project.Name
            : projectPath is not null
                ? Path.GetFileNameWithoutExtension(projectPath)
                : string.Empty;
        var dirtyMark = isDirty ? "*" : string.Empty;
        var audioPart = string.IsNullOrWhiteSpace(activeAudioPath)
            ? string.Empty
            : $" [{Path.GetFileName(activeAudioPath)}]";
        var title = string.IsNullOrWhiteSpace(projectName)
            ? $"OtoShelf{dirtyMark}{audioPart}"
            : $"OtoShelf - {projectName}{dirtyMark}{audioPart}";
        if (!string.Equals(Text, title, StringComparison.Ordinal))
            Text = title;
    }

    private void UpdateStatus()
    {
        SetStatus(wave is null
            ? project.AudioSources.Count == 0
                ? "プロジェクトを開くか、音源を追加してください（Ctrl+F）"
                : "音源を選択してください"
            : $"選択範囲: {cutView.SelectionStart:0.000}s - {cutView.SelectionEnd:0.000}s / {wave.DurationSeconds:0.000}s");
        UpdateWindowTitle();
    }

    private sealed record AudioLoadResult(bool Success, bool FileMissing, string? ErrorMessage, bool Stale);

    private void CancelPendingAudioLoad()
    {
        audioLoadGeneration++;
        audioLoadCancellation?.Cancel();
        audioLoadCancellation = null;
    }

    private static Task<WaveFile> LoadWaveFileAsync(string path, CancellationToken cancellationToken = default) =>
        BackgroundWork.RunWaveLoadAsync(path, cancellationToken);

    private void LoadAudioSource(string path, Action? afterLoad = null) =>
        _ = LoadAudioSourceAsync(path, null, afterLoad);

    private void LoadAudioSource(string path, WaveFile preloadedWave, Action? afterLoad = null) =>
        _ = LoadAudioSourceAsync(path, preloadedWave, afterLoad);

    private async Task<AudioLoadResult> LoadAudioSourceAsync(string path, WaveFile? preloadedWave = null, Action? afterLoad = null)
    {
        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            SetStatus($"音声を読み込めませんでした。音素情報は保持されています。{ErrorReporting.Describe(ex)}");
            AppLog.Write(AppLogCategories.AudioLoad, ex);
            return new AudioLoadResult(false, false, ErrorReporting.Describe(ex), false);
        }
        if (preloadedWave is null && wave is not null && string.Equals(fullPath, activeAudioPath, StringComparison.OrdinalIgnoreCase))
        {
            afterLoad?.Invoke();
            return new AudioLoadResult(true, false, null, false);
        }

        var capturedProject = project;
        var generation = ++audioLoadGeneration;
        audioLoadCancellation?.Cancel();
        audioLoadCancellation = new CancellationTokenSource();
        var token = audioLoadCancellation.Token;

        bool IsStale() => token.IsCancellationRequested
            || generation != audioLoadGeneration
            || !ReferenceEquals(capturedProject, project)
            || IsDisposed;

        var selectedListPaths = listView.GetSelectedSourcePaths().ToArray();
        if (!selectedListPaths.Any(selectedPath => AudioPaths.Same(selectedPath, fullPath)))
            selectedListPaths = [fullPath];

        listView.CancelAudioPitchPreview();
        playbackCoordinator.StopIfDifferent(fullPath);
        listView.ResetPreviewedPath();
        activeAudioPath = fullPath;
        SetActiveLyricSequence(fullPath);
        SelectAudioSourceControls(fullPath, selectedListPaths);
        candidateEntries = null;
        if (!File.Exists(fullPath))
        {
            wave = null;
            cutView.ClearWave($"音声ファイルが見つかりません: {Path.GetFileName(fullPath)}");
            ApplyFilter();
            SetStatus("音声ファイルが見つかりません。音素情報は保持されています。");
            afterLoad?.Invoke();
            return new AudioLoadResult(false, true, null, false);
        }

        SetStatus($"音声を読み込んでいます: {Path.GetFileName(fullPath)}");
        WaveFile loadedWave;
        try
        {
            loadedWave = preloadedWave ?? await LoadWaveFileAsync(fullPath, token);
        }
        catch (OperationCanceledException)
        {
            return new AudioLoadResult(false, false, null, true);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or ArgumentException or COMException)
        {
            if (IsStale())
            {
                AppLog.Write(AppLogCategories.AudioLoad, ex);
                return new AudioLoadResult(false, false, ErrorReporting.Describe(ex), true);
            }

            wave = null;
            cutView.ClearWave($"音声を読み込めません: {Path.GetFileName(fullPath)}");
            ApplyFilter();
            SetStatus($"音声を読み込めませんでした。音素情報は保持されています。{ErrorReporting.Describe(ex)}");
            AppLog.Write(AppLogCategories.AudioLoad, ex);
            afterLoad?.Invoke();
            return new AudioLoadResult(false, false, ErrorReporting.Describe(ex), false);
        }

        if (IsStale())
            return new AudioLoadResult(false, false, null, true);

        ApplyLoadedAudio(fullPath, loadedWave);
        afterLoad?.Invoke();
        return new AudioLoadResult(true, false, null, false);
    }

    private void ApplyLoadedAudio(string fullPath, WaveFile loadedWave)
    {
        wave = loadedWave;
        var source = project.AudioSources.FirstOrDefault(item => AudioPaths.Same(item.ResolvedPath, fullPath));
        if (source is not null)
        {
            var metadataChanged = source.DurationSeconds != wave.DurationSeconds
                || source.SampleRate != wave.SampleRate
                || source.BitsPerSample != wave.BitsPerSample
                || source.Channels != wave.Channels
                || source.IsSupported != true
                || source.StatusMessage != "利用可能";
            source.DurationSeconds = wave.DurationSeconds;
            source.SampleRate = wave.SampleRate;
            source.BitsPerSample = wave.BitsPerSample;
            source.Channels = wave.Channels;
            source.IsSupported = true;
            source.StatusMessage = "利用可能";
            isDirty |= metadataChanged;
            listView.UpdateAudioSourceListMetadata(source);
        }
        cutView.SetWave(loadedWave);
        ApplyFilter();
        UpdateStatus();
    }

    private void ExportSelectedRange()
    {
        var entry = SelectedEntry;
        var sourcePath = entry?.SourceAudioPath;
        if (string.IsNullOrWhiteSpace(sourcePath))
            sourcePath = activeAudioPath ?? project.AudioFilePath;
        var start = entry?.StartSeconds ?? cutView.SelectionStart;
        var end = entry?.EndSeconds ?? cutView.SelectionEnd;
        if (string.IsNullOrWhiteSpace(sourcePath) || end <= start)
        {
            MessageBox.Show(this, "書き出す音声ファイルと範囲を選択してください。", "範囲未選択", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var baseName = FileNameSanitizer.Sanitize(entry?.Pronunciation ?? Path.GetFileNameWithoutExtension(sourcePath));
        using var dialog = new SaveFileDialog
        {
            Filter = "WAVファイル (*.wav)|*.wav",
            DefaultExt = "wav",
            AddExtension = true,
            FileName = baseName + ".wav",
            InitialDirectory = UiControlHelpers.GetDialogInitialDirectory(appSettings, DialogDirectoryKind.Export)
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        UiControlHelpers.RememberDialogDirectoryAndSave(appSettings, DialogDirectoryKind.Export, dialog.FileName);

        try
        {
            AudioRangeExporter.Export(sourcePath, dialog.FileName, start, end, ClipExportOptions.FromSettings(appSettings));
            if (entry is not null)
            {
                entry.ExportedAudioPath = Path.GetFullPath(dialog.FileName);
                isDirty = true;
            }
            SetStatus($"WAVを書き出しました。REAPER等へ読み込めます: {dialog.FileName}");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or ArgumentException or InvalidOperationException or COMException)
        {
            ErrorReporting.ShowError(this, "WAVを書き出せませんでした", ex, "書き出しエラー");
        }
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        var textInputFocused = IsTextInputFocused();
        if (e.KeyCode == Keys.ShiftKey)
        {
            if (!textInputFocused && !e.Control && !e.Alt)
                pendingShiftRegister = true;
            return;
        }

        pendingShiftRegister = false;
        if (e.Control && e.KeyCode == Keys.F)
            RunObserved(OpenWaveAsync);
        else if (e.Control && e.KeyCode == Keys.S)
            SaveProject();
        else if (e.Control && e.KeyCode == Keys.G)
            RunObserved(OpenProjectAsync);
        else if (e.Control && e.KeyCode == Keys.Z && !textInputFocused)
            Undo();
        else if (e.Control && e.KeyCode == Keys.Y && !textInputFocused)
            Redo();
        else if (e.Control && e.KeyCode == Keys.Enter && navigation.ActivePageIndex == 0)
            cutView.AddPhoneme();
        else if (e.KeyCode == Keys.Space && !textInputFocused)
        {
            e.Handled = true;
            if (playbackCoordinator.IsPlaying)
                playbackCoordinator.Stop();
            else if (navigation.ActivePageIndex == 2)
                playbackCoordinator.PlayListSource();
            else
                playbackCoordinator.PlaySelection();
        }
        else if (e.KeyCode == Keys.Escape)
            playbackCoordinator.Stop();
    }

    private void OnKeyUp(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode != Keys.ShiftKey || !pendingShiftRegister)
            return;

        pendingShiftRegister = false;
        if (IsTextInputFocused() || navigation.ActivePageIndex != 0 || wave is null)
            return;
        if (cutView.SelectionEnd > cutView.SelectionStart && Control.MouseButtons == MouseButtons.None)
            cutView.AddPhoneme();
    }

    private bool IsTextInputFocused() =>
        cutView.HasTextInputFocus || lyricView.HasTextInputFocus || listView.HasTextInputFocus;
}
