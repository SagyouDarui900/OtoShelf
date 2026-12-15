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
    private readonly AudioCutView cutView;
    private readonly LyricTableView lyricView;
    private readonly AudioListView listView;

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

    private readonly PictureBox navIcon = new() { Dock = DockStyle.Top, Height = 82, SizeMode = PictureBoxSizeMode.CenterImage, BackColor = UiTheme.SurfaceElevated, Cursor = Cursors.Hand };

    private Bitmap? navWaveImage;
    private Bitmap? navWaveImageDisabled;

    private MainMenuBuilder? mainMenu;

    private readonly Label navFileLabel = new() { Text = "未選択", Dock = DockStyle.Top, Height = 24, TextAlign = ContentAlignment.MiddleCenter, ForeColor = UiTheme.TextMuted, BackColor = UiTheme.SurfacePanel, Font = UiTheme.CreateFont(-1f), AutoEllipsis = true, Cursor = Cursors.Hand };

    private readonly ToolTip uiToolTip = new();

    private readonly Button cutNavButton = new() { Text = "Audio Cut", Dock = DockStyle.Top, Height = 38, FlatStyle = FlatStyle.Flat, ForeColor = UiTheme.TextPrimary };

    private readonly Button lyricNavButton = new() { Text = "Lyric Table", Dock = DockStyle.Top, Height = 38, FlatStyle = FlatStyle.Flat, ForeColor = UiTheme.TextPrimary };

    private readonly Button audioListNavButton = new() { Text = "Audio List", Dock = DockStyle.Top, Height = 38, FlatStyle = FlatStyle.Flat, ForeColor = UiTheme.TextPrimary };

    private readonly Panel workArea = new() { Dock = DockStyle.Fill, BackColor = UiTheme.AppBackground };

    private Panel? navigationPanel;

    private Panel? statusPanel;

    private int activePageIndex;

    private readonly Label status = new() { AutoSize = true, Text = "プロジェクトを開くか、音源を追加してください（Ctrl+F）" };

    private readonly UndoRedoHistory<EditorState> editHistory = new(30);

    private readonly PlaybackCoordinator playbackCoordinator;

    private Point navDragStart;

    private bool navDragPending;

    private bool pendingShiftRegister;

    private CancellationTokenSource? audioLoadCancellation;

    private long audioLoadGeneration;

    // プロジェクト読み込みの再入防止ゲート。読み込み中は2回目の開始を止める。
    private readonly SingleFlightGate projectLoadGate = new();

    /// <summary>同時実行を1つに制限するゲート。取得できなかった呼び出しは実行しない。</summary>
    internal sealed class SingleFlightGate
    {
        private int running;

        public bool TryEnter() => Interlocked.CompareExchange(ref running, 1, 0) == 0;

        public void Exit() => Volatile.Write(ref running, 0);

        public bool IsRunning => Volatile.Read(ref running) == 1;
    }

    /// <summary>
    /// ゲートを取得できた場合だけ処理を実行し、完了後にゲートを解放する。
    /// 実行できなかった場合は false を返し、処理は走らない。
    /// </summary>
    internal static async Task<bool> TryRunProjectLoadExclusiveAsync(
        SingleFlightGate gate,
        Func<Task> operation)
    {
        ArgumentNullException.ThrowIfNull(gate);
        ArgumentNullException.ThrowIfNull(operation);
        if (!gate.TryEnter())
            return false;

        try
        {
            await operation();
            return true;
        }
        finally
        {
            gate.Exit();
        }
    }

    /// <summary>
    /// プロジェクトファイルを背景で読み込む。読み込み完了時に破棄済みであれば
    /// 結果を適用せず null を返す。読み込み例外はそのまま呼び出し側へ伝わる。
    /// </summary>
    internal static async Task<ProjectLoadResult?> LoadProjectInBackgroundAsync(
        string fileName,
        Func<string, ProjectLoadResult> load,
        Func<bool> isDisposed)
    {
        ArgumentNullException.ThrowIfNull(load);
        ArgumentNullException.ThrowIfNull(isDisposed);
        var result = await Task.Run(() => load(fileName));
        return isDisposed() ? null : result;
    }

    public MainForm()
    {
        UiTheme.SetBaseFontSize(appSettings.UiFontSize);
        navFileLabel.Font = UiTheme.CreateFont(-1f);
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

        listView.IsActivePageProvider = () => activePageIndex == 2;
        listView.PlaybackStateProvider = () => playbackCoordinator.State;
        listView.AudioLoadRequested += (path, afterLoad) => LoadAudioSource(path, afterLoad);
        listView.AudioLoadWithWaveRequested += (path, preloadedWave, afterLoad) => LoadAudioSource(path, preloadedWave, afterLoad);
        listView.UndoSnapshotRequested += PushUndo;
        listView.StatusMessage += message => SetStatus(message);
        listView.RegisterFolderRequested += () => RunObserved(RegisterAudioFolderAsync);
        listView.RescanRequested += () => RunObserved(RescanAudioFoldersAsync);
        listView.AudioSourcesRemoved += OnAudioSourcesRemoved;
        listView.AudioFolderUnregistered += OnAudioFolderUnregistered;
        listView.MatchedPhonemeOpenRequested += OpenMatchedPhoneme;
        listView.OpenSelectionRequested += source =>
        {
            var sourcePath = string.IsNullOrWhiteSpace(source.ResolvedPath) ? source.OriginalPath : source.ResolvedPath;
            if (!string.IsNullOrWhiteSpace(sourcePath))
                LoadAudioSource(sourcePath);
            ShowPage(0);
        };
        listView.LibraryPathsDropped += paths => RunObserved(() => HandleDroppedLibraryPathsAsync(paths));
        listView.CommitLyricEditRequested += () => cutView.CommitPendingLyricEdit();
        listView.AudioSourceSelectorRefreshRequested += RefreshAudioSourceSelector;
        listView.AudioSourceSelectorRefreshWithFolderRequested += RefreshAudioSourceSelectorWithFolder;
    }

    private void OpenMatchedPhoneme(AudioSourceInfo source, PhonemeEntry matchedPhoneme)
    {
        var sourcePath = string.IsNullOrWhiteSpace(source.ResolvedPath) ? source.OriginalPath : source.ResolvedPath;
        if (!string.IsNullOrWhiteSpace(sourcePath))
            LoadAudioSource(sourcePath);

        ShowPage(1);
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
            CreateNewCharacter: CreateNewCharacter,
            OpenWave: () => RunObserved(OpenWaveAsync),
            OpenProject: () => RunObserved(OpenProjectAsync),
            RecentProjectsProvider: () => appSettings.RecentProjectPaths,
            OpenRecentProject: path => RunObserved(() => OpenRecentProjectAsync(path)),
            ImportNativeProject: () => RunObserved(ImportNativeProjectAsync),
            SaveProject: SaveProject,
            ExportNativeProject: ExportNativeProject,
            ExportSelectedRange: ExportSelectedRange,
            Undo: Undo,
            Redo: Redo,
            EditSelected: EditSelected,
            DeleteSelected: DeleteSelected,
            OpenSettings: OpenSettingsDialog,
            OpenCharacterAnalytics: OpenCharacterAnalyticsDialog,
            CleanupClipCache: playbackCoordinator.CleanupClipCacheNow,
            ShowUsageHelp: ShowUsageHelp,
            OpenIssuesPage: OpenIssuesPage,
            ShowAbout: ShowAboutDialog));
        var menu = mainMenu.Menu;

        var content = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.AppBackground };
        var navigation = new Panel { Dock = DockStyle.Left, Width = ComputeNavDimensions(UiTheme.BaseFontSize).NavWidth, BackColor = UiTheme.NavBackground, Padding = new Padding(8) };
        navigationPanel = navigation;
        var work = workArea;
        work.Controls.Add(listView);
        work.Controls.Add(lyricView);
        work.Controls.Add(cutView);
        // タブ順序: ナビゲーションで画面を選び、次に表示中の作業画面へ進む。
        work.TabIndex = 1;
        cutView.TabIndex = 0;
        lyricView.TabIndex = 1;
        listView.TabIndex = 2;

        navIcon.MouseDown += OnNavIconMouseDown;
        navIcon.MouseMove += OnNavIconMouseMove;
        navIcon.MouseUp += (_, _) => navDragPending = false;
        navFileLabel.MouseDown += OnNavIconMouseDown;
        navFileLabel.MouseMove += OnNavIconMouseMove;
        navFileLabel.MouseUp += (_, _) => navDragPending = false;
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
        content.Controls.Add(work);
        content.Controls.Add(navigation);
        content.TabIndex = 0;

        var statusPanel = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = ComputeNavDimensions(UiTheme.BaseFontSize).StatusBarHeight,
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

        ApplyNavDimensions();

        Controls.Add(content);
        Controls.Add(statusPanel);
        Controls.Add(menu);
        MainMenuStrip = menu;

        ShowPage(0);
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

    private async Task RegisterAudioFolderAsync()
    {
        using var dialog = new FolderBrowserDialog { Description = "素材を含むフォルダーを選択してください" };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        var root = Path.GetFullPath(dialog.SelectedPath);
        if (!project.AudioFolders.Any(folder => SameAudioPath(folder, root)))
        {
            project.AudioFolders.Add(root);
            isDirty = true;
        }
        playbackCoordinator.ConfigureFolderWatchers();
        listView.RefreshAudioFolderTree(root);
        listView.RefreshAudioSourceList(activeAudioPath);
        await ScanAudioFoldersAsync([root]);
    }

    private void OnAudioSourcesRemoved(IReadOnlyList<AudioSourceInfo> removed)
    {
        var removedPaths = removed
            .Select(source => AudioPaths.Normalize(source.ResolvedPath))
            .Where(path => path.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var activeRemoved = activeAudioPath is not null
            && removedPaths.Contains(AudioPaths.Normalize(activeAudioPath));
        var lyricSequenceRemoved = lyricSequenceAudioPath is not null
            && removedPaths.Contains(AudioPaths.Normalize(lyricSequenceAudioPath));

        var playingPath = playbackCoordinator.State.Path;
        if (playingPath is not null && removedPaths.Contains(AudioPaths.Normalize(playingPath)))
            playbackCoordinator.Stop();

        if (activeRemoved)
        {
            // アクティブ音源が消えた場合は、欠落時と同じく波形を消して
            // 音素が保持されている旨を示す。
            var removedName = Path.GetFileName(activeAudioPath);
            wave = null;
            activeAudioPath = null;
            cutView.ClearWave($"音源を一覧から削除しました: {removedName}");
            listView.ClearPreview();
        }

        if (activeRemoved || lyricSequenceRemoved)
            SetActiveLyricSequence(activeAudioPath);

        RefreshAudioSourceSelectorWithFolder(activeAudioPath, listView.SelectedFolderPath);
        ApplyFilter();
        SetStatus(activeRemoved
            ? $"音源 {removed.Count} 件を一覧から削除しました。音素情報は保持されています。"
            : $"音源 {removed.Count} 件を一覧から削除しました。音素は保持されています。");
    }

    private void OnAudioFolderUnregistered(string folder)
    {
        // 監視対象を現在の登録フォルダーで再構成し、解除したフォルダーの
        // 変更で再スキャンが走らないようにする。
        playbackCoordinator.ConfigureFolderWatchers();
        RefreshAudioSourceSelectorWithFolder(activeAudioPath, listView.SelectedFolderPath);
        SetStatus($"フォルダーの登録を解除しました。登録済みの音源は一覧に残ります: {folder}");
    }

    private async Task RescanAudioFoldersAsync()
    {
        if (project.AudioFolders.Count == 0)
        {
            SetStatus("先に素材フォルダーを追加してください。");
            return;
        }

        await ScanAudioFoldersAsync(project.AudioFolders.ToArray());
    }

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

    private async Task ScanAudioFoldersAsync(IReadOnlyList<string> folders)
    {
        var scanProject = project;
        // 再スキャンではサムネイル生成失敗の記録を消し、再試行できるようにする。
        listView.ClearThumbnailFailures();
        var cancellation = playbackCoordinator.BeginFolderScan();
        SetStatus("素材フォルダーをスキャンしています…");

        try
        {
            var results = await playbackCoordinator.ScanFoldersAsync(folders, cancellation.Token);

            if (cancellation.IsCancellationRequested || !ReferenceEquals(scanProject, project) || IsDisposed)
                return;

            var discovered = results.SelectMany(result => result.Sources).ToArray();
            // 統合前に自動再リンクする。移動先が別音源として登録される前に
            // 既存音源へ結び付けるため、統合ループより前に行う。
            var autoRelink = AudioSourceAutoRelinker.TryAutoRelink(project, discovered);
            if (autoRelink.HasChanges)
            {
                isDirty = true;
                if (activeAudioPath is not null
                    && autoRelink.PathRemap.TryGetValue(Path.GetFullPath(activeAudioPath), out var remappedActivePath))
                {
                    activeAudioPath = remappedActivePath;
                }
            }
            listView.SetRelinkCandidateCounts(autoRelink.CandidateCounts);
            var addedCount = 0;
            var metadataChanged = false;
            var existingByPath = new Dictionary<string, AudioSourceInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (var source in project.AudioSources)
            {
                var key = AudioPaths.Normalize(source.ResolvedPath);
                if (key.Length > 0 && !existingByPath.ContainsKey(key))
                    existingByPath[key] = source;
            }

            foreach (var scannedSource in discovered)
            {
                var scannedKey = AudioPaths.Normalize(scannedSource.ResolvedPath);
                if (!existingByPath.TryGetValue(scannedKey, out var existing))
                {
                    project.AudioSources.Add(scannedSource);
                    if (scannedKey.Length > 0)
                        existingByPath[scannedKey] = scannedSource;
                    addedCount++;
                    continue;
                }

                metadataChanged |= existing.DurationSeconds != scannedSource.DurationSeconds
                    || existing.SampleRate != scannedSource.SampleRate
                    || existing.BitsPerSample != scannedSource.BitsPerSample
                    || existing.Channels != scannedSource.Channels
                    || existing.IsSupported != scannedSource.IsSupported
                    || existing.StatusMessage != scannedSource.StatusMessage;
                existing.DurationSeconds = scannedSource.DurationSeconds;
                existing.SampleRate = scannedSource.SampleRate;
                existing.BitsPerSample = scannedSource.BitsPerSample;
                existing.Channels = scannedSource.Channels;
                existing.IsSupported = scannedSource.IsSupported;
                existing.StatusMessage = scannedSource.StatusMessage;
            }

            if (addedCount > 0 || metadataChanged)
                isDirty = true;

            var selectedFolder = listView.SelectedFolderPath;
            if (!string.IsNullOrWhiteSpace(selectedFolder)
                && !string.Equals(selectedFolder, AudioListView.BookmarksFolderTag, StringComparison.Ordinal))
            {
                selectedFolder = project.AudioFolders.FirstOrDefault(folder => IsPathWithinFolder(selectedFolder, folder));
            }
            RefreshAudioSourceSelectorWithFolder(activeAudioPath, selectedFolder);
            var warningCount = results.Sum(result => result.Warnings.Count);
            SetStatus(warningCount == 0
                ? $"スキャン完了: {discovered.Length}件を確認、新規{addedCount}件"
                : $"スキャン完了: {discovered.Length}件を確認、新規{addedCount}件。警告{warningCount}件: {results.SelectMany(result => result.Warnings).First()}");
        }
        catch (OperationCanceledException)
        {
            if (playbackCoordinator.IsCurrentFolderScan(cancellation)
                && ReferenceEquals(scanProject, project) && !IsDisposed)
                SetStatus("素材フォルダーのスキャンをキャンセルしました。");
        }
        finally
        {
            playbackCoordinator.EndFolderScan(cancellation);
        }
    }

    private async Task HandleDroppedLibraryPathsAsync(string[] droppedPaths)
    {
        var foldersToScan = new List<string>();
        string? lastAddedFolder = null;
        string? lastLoadedFile = null;
        WaveFile? lastLoadedWave = null;
        var addedFiles = 0;

        foreach (var rawPath in droppedPaths)
        {
            if (string.IsNullOrWhiteSpace(rawPath))
                continue;

            var fullPath = Path.GetFullPath(rawPath);
            if (Directory.Exists(fullPath))
            {
                if (!project.AudioFolders.Any(folder => SameAudioPath(folder, fullPath)))
                {
                    project.AudioFolders.Add(fullPath);
                    isDirty = true;
                }
                foldersToScan.Add(fullPath);
                lastAddedFolder = fullPath;
                continue;
            }

            if (File.Exists(fullPath) && AudioFileFormats.IsSupportedExtension(Path.GetExtension(fullPath)))
            {
                try
                {
                    var loadedWave = await LoadWaveFileAsync(fullPath);
                    if (RegisterOrUpdateAudioSource(fullPath, loadedWave))
                        addedFiles++;
                    lastLoadedFile = fullPath;
                    lastLoadedWave = loadedWave;
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
                {
                    SetStatus(ErrorReporting.StatusText($"ドロップされた音声を読み込めませんでした: {Path.GetFileName(fullPath)}", ex));
                }
            }
        }

        if (foldersToScan.Count > 0)
        {
            playbackCoordinator.ConfigureFolderWatchers();
            listView.RefreshAudioFolderTree(lastAddedFolder);
            listView.RefreshAudioSourceList(lastLoadedFile ?? activeAudioPath);
            await ScanAudioFoldersAsync(foldersToScan);
        }
        else if (lastLoadedFile is not null)
        {
            RefreshAudioSourceSelector(lastLoadedFile);
            var droppedStatus = addedFiles > 0
                ? $"ドロップされた音声 {addedFiles} 件を追加しました。"
                : $"音源を選択しました: {Path.GetFileName(lastLoadedFile)}";
            if (lastLoadedWave is not null)
                LoadAudioSource(lastLoadedFile, lastLoadedWave, () => SetStatus(droppedStatus));
            else
                LoadAudioSource(lastLoadedFile, () => SetStatus(droppedStatus));
        }
    }

    private bool RegisterOrUpdateAudioSource(string fullPath, WaveFile loadedWave)
    {
        var existingSource = project.AudioSources.FirstOrDefault(source => SameAudioPath(source.ResolvedPath, fullPath));
        if (existingSource is null)
        {
            var isFirstSource = project.AudioSources.Count == 0;
            if (isFirstSource)
                project.AudioFilePath = fullPath;
            project.AudioSources.Add(new AudioSourceInfo
            {
                OriginalPath = fullPath,
                ResolvedPath = fullPath,
                FileName = Path.GetFileNameWithoutExtension(fullPath),
                Lyrics = isFirstSource ? project.Lyrics : string.Empty,
                DurationSeconds = loadedWave.DurationSeconds,
                SampleRate = loadedWave.SampleRate,
                BitsPerSample = loadedWave.BitsPerSample,
                Channels = loadedWave.Channels,
                IsSupported = true,
                StatusMessage = "利用可能"
            });
            isDirty = true;
            return true;
        }

        var metadataChanged = existingSource.DurationSeconds != loadedWave.DurationSeconds
            || existingSource.SampleRate != loadedWave.SampleRate
            || existingSource.BitsPerSample != loadedWave.BitsPerSample
            || existingSource.Channels != loadedWave.Channels
            || existingSource.IsSupported != true
            || existingSource.StatusMessage != "利用可能";
        existingSource.DurationSeconds = loadedWave.DurationSeconds;
        existingSource.SampleRate = loadedWave.SampleRate;
        existingSource.BitsPerSample = loadedWave.BitsPerSample;
        existingSource.Channels = loadedWave.Channels;
        existingSource.IsSupported = true;
        existingSource.StatusMessage = "利用可能";
        isDirty |= metadataChanged;
        return false;
    }

    private async Task OpenWaveAsync()
    {
        using var dialog = new OpenFileDialog { Filter = "歌唱音声 (*.wav;*.flac)|*.wav;*.flac|All files (*.*)|*.*" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        var capturedProject = project;
        var generation = ++audioLoadGeneration;
        audioLoadCancellation?.Cancel();
        audioLoadCancellation?.Dispose();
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
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            ErrorReporting.ShowError(this, "音声を読み込めませんでした", ex, "読み込みエラー");
            return;
        }

        if (generation != audioLoadGeneration || !ReferenceEquals(capturedProject, project) || IsDisposed)
            return;

        var fullPath = Path.GetFullPath(dialog.FileName);
        RegisterOrUpdateAudioSource(fullPath, loadedWave);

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

    private void ShowPage(int index)
    {
        if (index < 0 || index > 2 || index == activePageIndex)
            return;

        cutView.CommitPendingLyricEdit();
        activePageIndex = index;
        UpdateNavigationButtons();

        workArea.SuspendLayout();
        try
        {
            cutView.Visible = index == 0;
            lyricView.Visible = index == 1;
            listView.Visible = index == 2;
        }
        finally
        {
            workArea.ResumeLayout(performLayout: true);
        }

        playbackCoordinator.RefreshPlaybackPositionForPage(index);

        if (index == 0)
        {
            // 表示のたびにタイムラインを再構築し、再描画する。非表示中の変更と、
            // 非表示中にレイアウトが空のまま確定した場合の両方へ対応する。
            cutView.RefreshAudioCutTimeline(selectedPhonemeId ?? SelectedEntry?.Id);
            cutView.InvalidateWaveform();
        }
        else if (index == 1 && appSettings.GenerateTableOnTabSwitch && lyricView.PhonemeTableDirty)
        {
            lyricView.RefreshPhonemeTable(selectedPhonemeId ?? SelectedEntry?.Id);
        }
        else if (index == 2 && !string.Equals(listView.LastPreviewedAudioPath, activeAudioPath ?? string.Empty, StringComparison.OrdinalIgnoreCase))
        {
            listView.ShowActiveAudioPitchPreview();
        }
    }

    private void UpdateNavigationButtons()
    {
        UiControlHelpers.SetNavButtonActive(cutNavButton, activePageIndex == 0);
        UiControlHelpers.SetNavButtonActive(lyricNavButton, activePageIndex == 1);
        UiControlHelpers.SetNavButtonActive(audioListNavButton, activePageIndex == 2);
    }

    private void UpdateNavWavBadge()
    {
        navWaveImage ??= CreateNavWaveImage(enabled: true);
        navWaveImageDisabled ??= CreateNavWaveImage(enabled: false);

        var path = playbackCoordinator.GetNavDragFilePath();
        if (string.IsNullOrWhiteSpace(path))
        {
            if (!ReferenceEquals(navIcon.Image, navWaveImageDisabled))
                navIcon.Image = navWaveImageDisabled;
            if (!string.Equals(navFileLabel.Text, "未選択", StringComparison.Ordinal))
                navFileLabel.Text = "未選択";
            uiToolTip.SetToolTip(navIcon, "切り出し済みまたは開いている音声をDAWへドラッグできます");
            uiToolTip.SetToolTip(navFileLabel, string.Empty);
            return;
        }

        var fileName = Path.GetFileName(path);
        if (!ReferenceEquals(navIcon.Image, navWaveImage))
            navIcon.Image = navWaveImage;
        if (!string.Equals(navFileLabel.Text, fileName, StringComparison.Ordinal))
            navFileLabel.Text = fileName;
        var tip = $"DAWへドラッグ＆ドロップ: {fileName}";
        uiToolTip.SetToolTip(navIcon, tip);
        uiToolTip.SetToolTip(navFileLabel, tip);
    }

    internal readonly record struct NavDimensions(
        int NavWidth,
        int NavButtonHeight,
        int NavFileLabelHeight,
        int StatusBarHeight,
        int NavIconHeight);

    /// <summary>
    /// ナビゲーションとステータスバーの寸法をUIフォントサイズへ連動させる。
    /// 基準値はフォント9pt時の従来値（幅115、ボタン高さ38、ファイル名ラベル24、
    /// ステータスバー26、アイコン82）で、倍率（フォントサイズ / 9）を掛ける。
    /// </summary>
    internal static NavDimensions ComputeNavDimensions(double fontSize) => new(
        UiTheme.ScaleDimension(115, fontSize),
        UiTheme.ScaleDimension(38, fontSize),
        UiTheme.ScaleDimension(24, fontSize),
        UiTheme.ScaleDimension(26, fontSize),
        UiTheme.ScaleDimension(82, fontSize));

    private void ApplyNavDimensions()
    {
        var dimensions = ComputeNavDimensions(UiTheme.BaseFontSize);
        if (navigationPanel is not null)
            navigationPanel.Width = dimensions.NavWidth;
        cutNavButton.Height = dimensions.NavButtonHeight;
        lyricNavButton.Height = dimensions.NavButtonHeight;
        audioListNavButton.Height = dimensions.NavButtonHeight;
        navFileLabel.Height = dimensions.NavFileLabelHeight;
        if (statusPanel is not null)
            statusPanel.Height = dimensions.StatusBarHeight;

        // アイコン領域は、再生成されるビットマップが収まる高さにする。
        var layout = ComputeNavWaveImageLayout(UiTheme.BaseFontSize, MeasureNavWaveTextHeight());
        navIcon.Height = Math.Max(
            dimensions.NavIconHeight,
            layout.Height + UiTheme.ScaleDimension(6, UiTheme.BaseFontSize));
    }

    internal readonly record struct NavWaveImageLayout(
        int Width,
        int Height,
        int BarCenterY,
        int BarWidth,
        int BarGap,
        int TextTop,
        int TextHeight);

    /// <summary>
    /// ナビ画像の寸法をUIフォントサイズへ連動させる。基準値はフォント9pt時の従来値
    /// （幅96、バー中心30、バー幅4、間隔3、文字上端52、文字高さ20、下余白4）で、
    /// 倍率（フォントサイズ / 9）を掛ける。文字高さは実測値より小さくしないため、
    /// 基本サイズを大きくしても文字が領域を超えない。
    /// </summary>
    internal static NavWaveImageLayout ComputeNavWaveImageLayout(double fontSize, int measuredTextHeight)
    {
        var textHeight = Math.Max(
            UiTheme.ScaleDimension(20, fontSize),
            Math.Max(0, measuredTextHeight));
        var textTop = UiTheme.ScaleDimension(52, fontSize);
        return new NavWaveImageLayout(
            UiTheme.ScaleDimension(96, fontSize),
            textTop + textHeight + UiTheme.ScaleDimension(4, fontSize),
            UiTheme.ScaleDimension(30, fontSize),
            UiTheme.ScaleDimension(4, fontSize),
            UiTheme.ScaleDimension(3, fontSize),
            textTop,
            textHeight);
    }

    private static int MeasureNavWaveTextHeight()
    {
        using var font = UiTheme.CreateFont(1f, FontStyle.Bold);
        return TextRenderer.MeasureText(".wav", font).Height;
    }

    /// <summary>フォント変更時にナビ画像を作り直す。旧ビットマップは差し替え後に破棄する。</summary>
    private void RegenerateNavWaveImages()
    {
        var oldEnabled = navWaveImage;
        var oldDisabled = navWaveImageDisabled;
        navWaveImage = CreateNavWaveImage(enabled: true);
        navWaveImageDisabled = CreateNavWaveImage(enabled: false);
        UpdateNavWavBadge();
        oldEnabled?.Dispose();
        oldDisabled?.Dispose();
    }

    private static Bitmap CreateNavWaveImage(bool enabled)
    {
        using var font = UiTheme.CreateFont(1f, FontStyle.Bold);
        var layout = ComputeNavWaveImageLayout(
            UiTheme.BaseFontSize,
            TextRenderer.MeasureText(".wav", font).Height);
        var bitmap = new Bitmap(layout.Width, layout.Height);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.Clear(UiTheme.SurfaceElevated);
        graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

        var barColor = enabled ? UiTheme.TextPrimary : UiTheme.TextMuted;
        using var barBrush = new SolidBrush(barColor);
        int[] baseHeights = [10, 22, 34, 18, 40, 28, 44, 24, 36, 16, 30, 12];
        var totalWidth = baseHeights.Length * layout.BarWidth + (baseHeights.Length - 1) * layout.BarGap;
        var x = (bitmap.Width - totalWidth) / 2;
        foreach (var baseHeight in baseHeights)
        {
            var height = UiTheme.ScaleDimension(baseHeight, UiTheme.BaseFontSize);
            graphics.FillRectangle(barBrush, x, layout.BarCenterY - height / 2, layout.BarWidth, height);
            x += layout.BarWidth + layout.BarGap;
        }

        TextRenderer.DrawText(
            graphics,
            ".wav",
            font,
            new Rectangle(0, layout.TextTop, bitmap.Width, layout.TextHeight),
            barColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        return bitmap;
    }

    private void OnNavIconMouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left)
            return;

        navDragStart = e.Location;
        navDragPending = playbackCoordinator.GetNavDragFilePath() is not null;
    }

    private void OnNavIconMouseMove(object? sender, MouseEventArgs e)
    {
        if (!navDragPending || (e.Button & MouseButtons.Left) != MouseButtons.Left)
            return;

        if (Math.Abs(e.X - navDragStart.X) < SystemInformation.DragSize.Width
            && Math.Abs(e.Y - navDragStart.Y) < SystemInformation.DragSize.Height)
            return;

        navDragPending = false;
        var draggedEntry = SelectedEntry;
        if (draggedEntry is not null)
            playbackCoordinator.EnsureClipForDrag(draggedEntry);
        var path = playbackCoordinator.GetNavDragFilePath();
        if (path is null)
            return;

        var data = new DataObject(DataFormats.FileDrop, new[] { path });
        isInternalFileDrag = true;
        DragDropEffects effect;
        try
        {
            effect = DoDragDrop(data, DragDropEffects.Copy);
        }
        finally
        {
            isInternalFileDrag = false;
        }
        if (effect != DragDropEffects.None)
        {
            if (draggedEntry is not null && project.Phonemes.Contains(draggedEntry))
            {
                PushUndo();
                if (draggedEntry.UseCount < int.MaxValue)
                    draggedEntry.UseCount++;
                cutView.SetUseCount(draggedEntry.UseCount);
                MarkProjectDirty();
                ApplyFilter();
            }
            SetStatus($"DAWへ音声ファイルを渡しました: {Path.GetFileName(path)}");
        }
    }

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
            if (activePageIndex == 1 && (forcePreview || appSettings.AutoPlayOnTableSelect))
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
        if (!cutView.HasValidSelection() || !cutView.TryGetPitch(out var pitchMidi, out var pitchHz) || !cutView.TryGetCue(out var cueSeconds))
            return;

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
        var oldClipPath = entry.ExportedAudioPath;
        project.Phonemes.Remove(entry);
        project.LyricAssignments.RemoveAll(assignment => assignment.PhonemeEntryId == entry.Id);
        playbackCoordinator.RemoveCachedClip(entry.Id);
        playbackCoordinator.CleanupOldClipSafely(oldClipPath, appSettings.ResolveWaveOutputDirectory());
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
        Clone(project.Phonemes),
        CloneAssignments(project.LyricAssignments),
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

        if (SameAudioPath(state.LyricSequenceAudioPath, lyricSequenceAudioPath))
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

    private static List<PhonemeEntry> Clone(IEnumerable<PhonemeEntry> source) => source.Select(e => new PhonemeEntry
    {
        Id = e.Id,
        Label = e.Label,
        FileName = e.FileName,
        SourceAudioPath = e.SourceAudioPath,
        ExportedAudioPath = e.ExportedAudioPath,
        Pronunciation = e.Pronunciation,
        Consonant = e.Consonant,
        Vowel = e.Vowel,
        UseCount = e.UseCount,
        IsFavorite = e.IsFavorite,
        Memo = e.Memo,
        Kind = e.Kind,
        PreviousVowel = e.PreviousVowel,
        NextConsonant = e.NextConsonant,
        IsBreath = e.IsBreath,
        StartSeconds = e.StartSeconds,
        CueSeconds = e.CueSeconds,
        EndSeconds = e.EndSeconds,
        PitchHz = e.PitchHz,
        PitchMidi = e.PitchMidi,
        PitchSortValue = e.PitchSortValue,
        PitchLabel = e.PitchLabel,
        NativeMidicent = e.NativeMidicent,
        NativePreviousWord = e.NativePreviousWord,
        NativeNextWord = e.NativeNextWord,
        LyricPosition = e.LyricPosition
    }).ToList();

    private static List<LyricAssignment> CloneAssignments(IEnumerable<LyricAssignment> source) =>
        source.Select(assignment => new LyricAssignment
        {
            PhonemeEntryId = assignment.PhonemeEntryId,
            Position = assignment.Position,
            AudioSourcePath = assignment.AudioSourcePath
        }).ToList();

    private void ApplyFilter(Guid? exactPhonemeId = null, bool forcePopulateTable = false)
    {
        session.RebuildPhonemeIndexMap();
        var selectedEntryId = selectedPhonemeId ?? SelectedEntry?.Id;

        if (activePageIndex == 0 || exactPhonemeId is not null)
        {
            cutView.RefreshAudioCutTimeline(selectedEntryId);
        }
        // Audio Cut 非表示中の変更は、ShowPage(0) の常時再構築で表示へ反映する。

        if (activePageIndex == 1 || forcePopulateTable || exactPhonemeId is not null)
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
        using var dialog = new OpenFileDialog { Filter = "OtoShelf プロジェクト / 音素DB形式JSON (*.json;*.bak)|*.json;*.bak|すべてのファイル (*.*)|*.*" };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        await OpenProjectFromPathAsync(dialog.FileName);
    }

    private async Task OpenProjectFromPathAsync(string fileName)
    {
        // 読み込み中は2回目の開始を止める。ゲートは適用と音声読み込みまで含めて保持する。
        await TryRunProjectLoadExclusiveAsync(
            projectLoadGate,
            () => OpenProjectFromPathCoreAsync(fileName));
    }

    private async Task OpenProjectFromPathCoreAsync(string fileName)
    {
        ProjectLoadResult loadResult;
        try
        {
            // 読み込みは背景で行い、UIスレッドを塞がない。
            // 完了時にフォームが破棄済みなら結果を適用しない。
            var loadedResult = await LoadProjectInBackgroundAsync(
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
        else
            UpdateStatus();
        UpdateWindowTitle();
        if (listView.PitchPreviewVisible)
            listView.ShowActiveAudioPitchPreview();
    }

    private async Task ImportNativeProjectAsync()
    {
        using var dialog = new OpenFileDialog { Filter = "音素DB JSON (*.json)|*.json" };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        OnsoProject imported;
        try
        {
            imported = NativeProjectImporter.Import(dialog.FileName);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or NotSupportedException or ArgumentException)
        {
            ErrorReporting.ShowError(this, "音素DB形式JSONをインポートできませんでした", ex, "インポートエラー");
            return;
        }

        if (!ConfirmSaveChanges())
            return;

        playbackCoordinator.CancelFolderScan();
        playbackCoordinator.CancelClipGeneration();
        CancelPendingAudioLoad();
        playbackCoordinator.Stop();
        listView.CancelAudioPitchPreview();
        project = imported;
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

    private static bool SameAudioPath(string? left, string? right) => AudioPaths.Same(left, right);

    private static bool IsPathWithinFolder(string filePath, string folderPath) => AudioPaths.IsWithinFolder(filePath, folderPath);

    private void MarkProjectDirty()
    {
        isDirty = true;
        UpdateWindowTitle();
        session.RequestAutoSave();
    }

    private void OnAutoSaveCompleted()
    {
        UiControlHelpers.PostToUi(this, () =>
        {
            if (IsDisposed)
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
                    : SanitizeFileName(project.Name) + ".json"
            };
            if (dialog.ShowDialog(this) != DialogResult.OK)
                return false;
            targetPath = dialog.FileName;
        }

        try
        {
            var fullTargetPath = Path.GetFullPath(targetPath);
            if (!string.IsNullOrWhiteSpace(project.NativeSourceJsonPath)
                && string.Equals(
                    fullTargetPath,
                    Path.GetFullPath(project.NativeSourceJsonPath),
                    StringComparison.OrdinalIgnoreCase))
            {
                if (!silent)
                    MessageBox.Show(this, "インポート元の音素DB形式JSONは上書きできません。別の保存先を選択してください。", "上書き防止", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }

            // 背景の自動保存と書き込みが競合しないよう、先に保留分を書き切る。
            session.FlushAutoSave();
            project.Version = 2;
            if (string.IsNullOrWhiteSpace(project.Name))
                project.Name = Path.GetFileNameWithoutExtension(fullTargetPath);
            var json = JsonSerializer.Serialize(project, new JsonSerializerOptions { WriteIndented = true });
            ProjectFileStore.Save(fullTargetPath, json);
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
                : SanitizeFileName(project.Name) + "_native.json"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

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

        appSettings = dialog.ResultSettings;
        AppSettingsStore.Save(appSettings);
        ApplyUiFontSize();
        lyricView.SetAutoPlayChecked(appSettings.AutoPlayOnTableSelect);
        playbackCoordinator.ClearClipCache();
        lyricUnits = session.ParseLyrics(activeLyrics).ToList();
        lyricIndex = session.FindNextUnassignedLyricPosition();
        cutView.UpdateLyricProgress();
        ApplyFilter(forcePopulateTable: activePageIndex == 1);
        SetStatus("設定を保存しました。");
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
        ApplyNavDimensions();
        RegenerateNavWaveImages();
    }

    private void OpenCharacterAnalyticsDialog()
    {
        cutView.CommitPendingLyricEdit();
        using var dialog = new CharacterAnalyticsDialog(project);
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
                Bounds = ClampToWorkingArea(bounds);
                if (appSettings.WindowMaximized)
                    WindowState = FormWindowState.Maximized;
                return;
            }
        }

        // 既定サイズが作業領域を超える場合は収まる大きさにする。
        Width = Math.Min(Width, workingArea.Width);
        Height = Math.Min(Height, workingArea.Height);
    }

    private static Rectangle ClampToWorkingArea(Rectangle bounds)
    {
        var screen = Screen.FromRectangle(bounds);
        var area = screen.WorkingArea;
        var width = Math.Min(bounds.Width, area.Width);
        var height = Math.Min(bounds.Height, area.Height);
        var left = Math.Clamp(bounds.Left, area.Left, Math.Max(area.Left, area.Right - width));
        var top = Math.Clamp(bounds.Top, area.Top, Math.Max(area.Top, area.Bottom - height));
        return new Rectangle(left, top, width, height);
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
            AppLog.Write("settings", ex, "ウィンドウ状態を保存できませんでした");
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
            AppLog.Write("settings", ex, "最近使ったプロジェクトを保存できませんでした");
        }
    }

    private async Task OpenRecentProjectAsync(string path)
    {
        if (!File.Exists(path))
        {
            appSettings.RecentProjectPaths.RemoveAll(existing =>
                string.Equals(existing, path, StringComparison.OrdinalIgnoreCase));
            try
            {
                AppSettingsStore.Save(appSettings);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.Write("settings", ex, "最近使ったプロジェクトを保存できませんでした");
            }
            SetStatus($"プロジェクトファイルが見つからないため履歴から除きました: {Path.GetFileName(path)}");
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
        if (!ConfirmSaveChanges())
        {
            e.Cancel = true;
            return;
        }

        // 終了が確定した時点で自動保存を止める。保存確認で「いいえ」を選んだ後に
        // 背景保存が書き込む経路を、Dispose より前に閉じるためである。
        session.Dispose();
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
            uiToolTip.Dispose();
            navWaveImage?.Dispose();
            navWaveImageDisabled?.Dispose();
            navFileLabel.Font.Dispose();
            Font.Dispose();
        }

        base.Dispose(disposing);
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
        audioLoadCancellation?.Dispose();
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
            AppLog.Write("audio-load", ex);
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
        audioLoadCancellation?.Dispose();
        audioLoadCancellation = new CancellationTokenSource();
        var token = audioLoadCancellation.Token;

        bool IsStale() => token.IsCancellationRequested
            || generation != audioLoadGeneration
            || !ReferenceEquals(capturedProject, project)
            || IsDisposed;

        var selectedListPaths = listView.GetSelectedSourcePaths().ToArray();
        if (!selectedListPaths.Any(selectedPath => SameAudioPath(selectedPath, fullPath)))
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
                AppLog.Write("audio-load", ex);
                return new AudioLoadResult(false, false, ErrorReporting.Describe(ex), true);
            }

            wave = null;
            cutView.ClearWave($"音声を読み込めません: {Path.GetFileName(fullPath)}");
            ApplyFilter();
            SetStatus($"音声を読み込めませんでした。音素情報は保持されています。{ErrorReporting.Describe(ex)}");
            AppLog.Write("audio-load", ex);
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
        var source = project.AudioSources.FirstOrDefault(item => SameAudioPath(item.ResolvedPath, fullPath));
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

        var baseName = SanitizeFileName(entry?.Pronunciation ?? Path.GetFileNameWithoutExtension(sourcePath));
        using var dialog = new SaveFileDialog
        {
            Filter = "WAVファイル (*.wav)|*.wav",
            DefaultExt = "wav",
            AddExtension = true,
            FileName = baseName + ".wav"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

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

    private static string SanitizeFileName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars().ToHashSet();
        var sanitized = string.Concat(value.Select(character => invalid.Contains(character) ? '_' : character)).Trim();
        return string.IsNullOrWhiteSpace(sanitized) ? "phoneme" : sanitized;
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
        else if (e.Control && e.KeyCode == Keys.Enter)
            cutView.AddPhoneme();
        else if (e.KeyCode == Keys.Space && !textInputFocused)
        {
            e.Handled = true;
            if (playbackCoordinator.IsPlaying)
                playbackCoordinator.Stop();
            else if (activePageIndex == 2)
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
        if (IsTextInputFocused() || activePageIndex != 0 || wave is null)
            return;
        if (cutView.SelectionEnd > cutView.SelectionStart && Control.MouseButtons == MouseButtons.None)
            cutView.AddPhoneme();
    }

    private bool IsTextInputFocused() =>
        cutView.HasTextInputFocus || lyricView.HasTextInputFocus || listView.HasTextInputFocus;
}
