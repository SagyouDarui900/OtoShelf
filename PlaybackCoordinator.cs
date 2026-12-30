using OtoShelf.Audio;
using OtoShelf.Models;

namespace OtoShelf;

/// <summary>
/// 再生・クリップ生成・素材フォルダー監視の調整を担う。
/// AudioPlaybackController / PhonemeClipService / AudioLibraryWatcherService の
/// 公開APIは変えず、MainForm から移した調整コードをそのまま保持する。
/// 世代管理・キャンセル・UIスレッドでの結果適用の意味論は従来どおりである。
/// </summary>
internal sealed class PlaybackCoordinator : IDisposable
{
    private readonly ProjectSession session;
    private readonly AudioCutView cutView;
    private readonly AudioListView listView;
    private readonly IWin32Window ownerWindow;
    private readonly Action<string> setStatus;
    private readonly Action updateWindowTitle;
    private readonly Action updateNavWavBadge;
    private readonly Func<PhonemeEntry?> selectedEntryProvider;
    private readonly Action<Action> postToUi;

    private readonly AudioPlaybackController playback = new();
    private readonly PhonemeClipService clipService = new();
    private readonly AudioLibraryWatcherService libraryWatcher = new();
    // トークンの WaitHandle を取得しないため Dispose は不要。実行中タスクとの競合を避け、Cancel のみ行う。
    // CA2213: 上記の設計により Dispose しない。
#pragma warning disable CA2213
    private CancellationTokenSource? clipGenerationCancellation;
#pragma warning restore CA2213
    private int activePageIndex;
    private bool disposed;

    public PlaybackCoordinator(
        ProjectSession session,
        AudioCutView cutView,
        AudioListView listView,
        IWin32Window ownerWindow,
        Action<string> setStatus,
        Action updateWindowTitle,
        Action updateNavWavBadge,
        Func<PhonemeEntry?> selectedEntryProvider,
        Action<Action> postToUi,
        Action requestRescan)
    {
        this.session = session ?? throw new ArgumentNullException(nameof(session));
        this.cutView = cutView ?? throw new ArgumentNullException(nameof(cutView));
        this.listView = listView ?? throw new ArgumentNullException(nameof(listView));
        this.ownerWindow = ownerWindow ?? throw new ArgumentNullException(nameof(ownerWindow));
        this.setStatus = setStatus ?? throw new ArgumentNullException(nameof(setStatus));
        this.updateWindowTitle = updateWindowTitle ?? throw new ArgumentNullException(nameof(updateWindowTitle));
        this.updateNavWavBadge = updateNavWavBadge ?? throw new ArgumentNullException(nameof(updateNavWavBadge));
        this.selectedEntryProvider = selectedEntryProvider ?? throw new ArgumentNullException(nameof(selectedEntryProvider));
        this.postToUi = postToUi ?? throw new ArgumentNullException(nameof(postToUi));
        ArgumentNullException.ThrowIfNull(requestRescan);

        playback.PositionChanged += OnPlaybackPositionChanged;
        playback.PlaybackEnded += OnPlaybackEnded;
        playback.PlaybackFailed += OnPlaybackFailed;
        libraryWatcher.RescanRequested += () => requestRescan();
        libraryWatcher.WatcherError += message => setStatus(message);
    }

    public bool IsPlaying => playback.IsPlaying;

    public (string? Path, double? Position) State => (playback.ListPlaybackPath, playback.CurrentPositionSeconds);

    /// <summary>再生とクリップ生成に関わる画面イベントを購読する。</summary>
    public void AttachViews()
    {
        cutView.PlayRequested += PlaySelection;
        cutView.ClipGenerationRequested += RequestClipGeneration;
        listView.PlaySourceRequested += (source, startSeconds) => PlayListSource(source, startSeconds);
        listView.StopPlaybackRequested += Stop;
        listView.SeekRequested += SeekListPlayback;
        listView.PlayButtonClicked += ToggleListPlayback;
        listView.EscapePressed += HandleListEscape;
    }

    // ---- 素材フォルダー監視 ----

    public void ConfigureFolderWatchers()
    {
        foreach (var error in libraryWatcher.Configure(session.Project.AudioFolders))
            setStatus(error);
    }

    public CancellationTokenSource BeginFolderScan() => libraryWatcher.BeginScan();

    public Task<IReadOnlyList<AudioFolderScanResult>> ScanFoldersAsync(
        IReadOnlyList<string> folders, CancellationToken cancellationToken) =>
        libraryWatcher.ScanAsync(folders, cancellationToken);

    public bool IsCurrentFolderScan(CancellationTokenSource cancellation) =>
        libraryWatcher.IsCurrentScan(cancellation);

    public void EndFolderScan(CancellationTokenSource cancellation) => libraryWatcher.EndScan(cancellation);

    public void CancelFolderScan() => libraryWatcher.CancelScan();

    public void StopFolderWatching() => libraryWatcher.StopWatching();

    public void DisposeFolderWatcher() => libraryWatcher.Dispose();

    // ---- 再生 ----

    public void PlaySelection()
    {
        var sourcePath = session.ActiveAudioPath ?? session.Project.AudioFilePath;
        if (sourcePath is null || !File.Exists(sourcePath) || cutView.SelectionEnd <= cutView.SelectionStart)
        {
            setStatus("再生する音声ファイルまたは範囲を選択してください。");
            return;
        }

        try
        {
            playback.PlayRange(sourcePath, cutView.SelectionStart, cutView.SelectionEnd);
        }
        catch (Exception ex) when (AudioPlaybackController.IsPlaybackException(ex))
        {
            Stop();
            ErrorReporting.ShowError(ownerWindow, "音声を再生できませんでした", ex, "再生エラー");
        }
    }

    public void PlayListSource(AudioSourceInfo? explicitSource = null, double startSeconds = 0.0)
    {
        var source = explicitSource
            ?? listView.SelectedItemSource
            ?? listView.SelectedLibrarySource;
        var sourcePath = source is null
            ? null
            : string.IsNullOrWhiteSpace(source.ResolvedPath) ? source.OriginalPath : source.ResolvedPath;
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
        {
            setStatus("再生できる音源を選択してください。");
            return;
        }

        try
        {
            var clampedStart = playback.PlayListSource(sourcePath, startSeconds);
            listView.SetPlayButtonPlaying(true);
            if (AudioPaths.Same(sourcePath, session.ActiveAudioPath) || AudioPaths.Same(sourcePath, listView.SelectedLibrarySource?.ResolvedPath))
                listView.SetPitchPlaybackPosition(clampedStart);
            setStatus($"再生中: {Path.GetFileName(sourcePath)}");
        }
        catch (Exception ex) when (AudioPlaybackController.IsPlaybackException(ex))
        {
            Stop();
            ErrorReporting.ShowError(ownerWindow, "音声を再生できませんでした", ex, "再生エラー");
        }
    }

    public void ToggleListPlayback()
    {
        if (playback.ListPlaybackPath is not null && playback.IsPlaying)
            Stop();
        else
            PlayListSource();
    }

    public void HandleListEscape()
    {
        if (playback.IsPlaying)
            Stop();
        else
            listView.FocusFolderTree();
    }

    public void SeekListPlayback(double targetSeconds)
    {
        var source = listView.SelectedLibrarySource
            ?? listView.SelectedItemSource;
        var sourcePath = source is null
            ? session.ActiveAudioPath
            : string.IsNullOrWhiteSpace(source.ResolvedPath) ? source.OriginalPath : source.ResolvedPath;
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
            return;

        try
        {
            if (playback.TrySeekListSource(sourcePath, targetSeconds, out var clamped))
            {
                listView.SetPitchPlaybackPosition(clamped);
                return;
            }
        }
        catch (Exception ex) when (AudioPlaybackController.IsPlaybackException(ex))
        {
            Stop();
            ErrorReporting.ShowError(ownerWindow, "音声を再生できませんでした", ex, "再生エラー");
            return;
        }

        PlayListSource(source, targetSeconds);
    }

    public void Stop()
    {
        playback.Stop();
        listView.SetPlayButtonPlaying(false);
        cutView.SetWaveformPlaybackPosition(null);
        listView.SetPitchPlaybackPosition(null);
    }

    /// <summary>指定パス以外を再生中の場合だけ停止する（音源ロード時の継続再生を保つ）。</summary>
    public void StopIfDifferent(string path)
    {
        if (!AudioPaths.Same(playback.ListPlaybackPath, path))
            Stop();
    }

    public void RefreshPlaybackPositionForPage(int pageIndex)
    {
        activePageIndex = pageIndex;
        if (playback.CurrentPositionSeconds is not { } currentSeconds)
            return;

        if (pageIndex == 0
            && (playback.ListPlaybackPath is null || AudioPaths.Same(playback.ListPlaybackPath, session.ActiveAudioPath)))
        {
            cutView.SetWaveformPlaybackPosition(currentSeconds);
        }
        else if (pageIndex == 2
            && playback.ListPlaybackPath is not null
            && (AudioPaths.Same(playback.ListPlaybackPath, session.ActiveAudioPath)
                || AudioPaths.Same(playback.ListPlaybackPath, listView.SelectedLibrarySource?.ResolvedPath)))
        {
            listView.SetPitchPlaybackPosition(currentSeconds);
        }
    }

    private void OnPlaybackPositionChanged(double currentSeconds)
    {
        if (activePageIndex == 0
            && (playback.ListPlaybackPath is null || AudioPaths.Same(playback.ListPlaybackPath, session.ActiveAudioPath)))
            cutView.SetWaveformPlaybackPosition(currentSeconds);
        if (activePageIndex == 2
            && playback.ListPlaybackPath is not null
            && (AudioPaths.Same(playback.ListPlaybackPath, session.ActiveAudioPath)
                || AudioPaths.Same(playback.ListPlaybackPath, listView.SelectedLibrarySource?.ResolvedPath)))
        {
            listView.SetPitchPlaybackPosition(currentSeconds);
        }
    }

    private void OnPlaybackEnded() => HandlePlaybackEnd(error: null);

    private void OnPlaybackFailed(Exception exception) => HandlePlaybackEnd(exception);

    private void HandlePlaybackEnd(Exception? error)
    {
        switch (DecidePlaybackEndAction(
            failed: error is not null,
            hasListPlaybackPath: playback.ListPlaybackPath is not null,
            continuousChecked: listView.ContinuousChecked,
            loopChecked: listView.LoopChecked))
        {
            case PlaybackEndAction.AdvanceContinuous:
                listView.AdvanceAudioListPlayback(wrapAround: listView.LoopChecked);
                return;
            case PlaybackEndAction.RestartLoop:
                try
                {
                    playback.RestartListPlayback();
                    listView.SetPitchPlaybackPosition(0);
                }
                catch (Exception ex) when (AudioPlaybackController.IsPlaybackException(ex))
                {
                    Stop();
                    ErrorReporting.ShowError(ownerWindow, "音声を再生できませんでした", ex, "再生エラー");
                }
                return;
            case PlaybackEndAction.StopWithError:
                Stop();
                ErrorReporting.ShowError(ownerWindow, "音声の再生中にエラーが発生しました", error!, "再生エラー");
                return;
            default:
                Stop();
                return;
        }
    }

    internal enum PlaybackEndAction
    {
        Stop,
        RestartLoop,
        AdvanceContinuous,
        StopWithError
    }

    /// <summary>
    /// 再生終了時の動作を決める。エラー停止ではループ再生・連続再生へ進まず、エラー表示で止める。
    /// 範囲再生（Audio List 再生でない）では連続・ループの対象にならない。
    /// </summary>
    internal static PlaybackEndAction DecidePlaybackEndAction(
        bool failed, bool hasListPlaybackPath, bool continuousChecked, bool loopChecked)
    {
        if (failed)
            return PlaybackEndAction.StopWithError;
        if (!hasListPlaybackPath)
            return PlaybackEndAction.Stop;
        if (continuousChecked)
            return PlaybackEndAction.AdvanceContinuous;
        if (loopChecked)
            return PlaybackEndAction.RestartLoop;
        return PlaybackEndAction.Stop;
    }

    // ---- クリップ生成 ----

    public string? GetNavDragFilePath()
    {
        var entry = selectedEntryProvider();
        if (entry is not null)
        {
            if (clipService.TryGetCachedClip(entry.Id, BuildClipSnapshot(entry).Signature) is { } cachedClipPath)
                return cachedClipPath;
            if (!string.IsNullOrWhiteSpace(entry.ExportedAudioPath) && File.Exists(entry.ExportedAudioPath))
                return entry.ExportedAudioPath;
        }
        if (!string.IsNullOrWhiteSpace(session.ActiveAudioPath) && File.Exists(session.ActiveAudioPath))
            return session.ActiveAudioPath;
        return null;
    }

    public void RequestClipGeneration(PhonemeEntry entry)
    {
        if (!session.Settings.AutoGeneratePhonemeWav)
            return;

        var snapshot = BuildClipSnapshot(entry);
        clipGenerationCancellation?.Cancel();
        clipGenerationCancellation = new CancellationTokenSource();
        var token = clipGenerationCancellation.Token;

        _ = RunClipGenerationAsync(snapshot, session.Project, token);
    }

    public void EnsureClipForDrag(PhonemeEntry entry)
    {
        if (!session.Settings.AutoGeneratePhonemeWav)
            return;

        var snapshot = BuildClipSnapshot(entry);
        var result = clipService.GenerateSynchronously(snapshot);
        if (result is null)
            return;

        if (result.ErrorMessage is not null)
        {
            setStatus($"音素WAVの自動生成をスキップしました: {result.ErrorMessage}");
            return;
        }

        ApplyGeneratedClip(session.Project, snapshot, result);
    }

    public void CancelClipGeneration()
    {
        clipGenerationCancellation?.Cancel();
        clipGenerationCancellation = null;
    }

    public void RemoveCachedClip(Guid entryId) => clipService.Remove(entryId);

    public void ClearClipCache() => clipService.Clear();

    public void CleanupProjectStaleClipsSafely()
    {
        if (!session.Settings.OrganizeClipsByProject)
            return;

        try
        {
            PhonemeClipGenerator.CleanupStaleProjectClips(
                session.Settings.ResolveWaveOutputDirectory(),
                GetActiveProjectFolderName(),
                session.Project.Phonemes,
                session.Project.AudioSources.SelectMany(s => new[] { s.ResolvedPath, s.OriginalPath }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            setStatus(ErrorReporting.StatusText("切り出しWAVキャッシュの整理をスキップしました", ex));
        }
    }

    public void CleanupClipCacheNow()
    {
        if (!session.Settings.OrganizeClipsByProject)
        {
            setStatus("他プロジェクトとの混在を防ぐため、「プロジェクトごとにフォルダーを分ける」が有効な場合のみ自動一括整理を実行します。");
            return;
        }

        try
        {
            var removed = PhonemeClipGenerator.CleanupStaleProjectClips(
                session.Settings.ResolveWaveOutputDirectory(),
                GetActiveProjectFolderName(),
                session.Project.Phonemes,
                session.Project.AudioSources.SelectMany(s => new[] { s.ResolvedPath, s.OriginalPath }));
            clipService.Clear();
            setStatus($"不要な切り出しWAVキャッシュを {removed} 件削除しました。");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            ErrorReporting.ShowError(ownerWindow, "切り出しWAVキャッシュの整理に失敗しました", ex, "整理エラー", MessageBoxIcon.Warning);
        }
    }

    private PhonemeClipSnapshot BuildClipSnapshot(PhonemeEntry entry)
    {
        var sequenceIndex = session.GetPhonemeSequenceIndex(entry);
        var outputRoot = session.Settings.ResolveWaveOutputDirectory();
        var projectFolder = session.Settings.OrganizeClipsByProject ? GetActiveProjectFolderName() : null;
        var sourceInfo = session.Project.AudioSources.FirstOrDefault(s => AudioPaths.Same(s.ResolvedPath, entry.SourceAudioPath));
        var duration = sourceInfo?.DurationSeconds
            ?? (AudioPaths.Same(entry.SourceAudioPath, session.ActiveAudioPath) ? session.Wave?.DurationSeconds : null);
        var request = new PhonemeClipRequest(
            entry.SourceAudioPath,
            entry.StartSeconds,
            entry.EndSeconds,
            entry.FileName,
            entry.Pronunciation,
            entry.Label,
            WaveformTimelineLayout.FormatNoteName(entry));
        var exportOptions = ClipExportOptions.FromSettings(session.Settings);
        var signature = string.Join('\0',
            entry.SourceAudioPath,
            entry.FileName,
            entry.Pronunciation,
            entry.Label,
            request.NoteName,
            entry.StartSeconds.ToString("R"),
            entry.EndSeconds.ToString("R"),
            session.Settings.ClipMarginMilliseconds,
            exportOptions.NormalizedFadeMilliseconds,
            exportOptions.SnapToZeroCrossing,
            exportOptions.NormalizedOutputBits,
            outputRoot,
            projectFolder ?? string.Empty,
            sequenceIndex);
        return new PhonemeClipSnapshot(
            entry.Id,
            request,
            sequenceIndex,
            duration,
            outputRoot,
            projectFolder,
            session.Settings.ClipMarginMilliseconds,
            exportOptions,
            signature,
            entry.ExportedAudioPath);
    }

    private async Task RunClipGenerationAsync(
        PhonemeClipSnapshot snapshot,
        OnsoProject capturedProject,
        CancellationToken token)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            var result = await clipService.GenerateAsync(snapshot, token);
            if (token.IsCancellationRequested)
                return;

            if (result.ErrorMessage is not null)
            {
                postToUi(() => setStatus($"音素WAVの自動生成をスキップしました: {result.ErrorMessage}"));
                return;
            }

            if (result.ClipPath is null)
                return;

            postToUi(() => ApplyGeneratedClip(capturedProject, snapshot, result));
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            postToUi(() => setStatus(ErrorReporting.StatusText("音素WAVの自動生成をスキップしました", ex)));
        }
    }

    private void ApplyGeneratedClip(OnsoProject capturedProject, PhonemeClipSnapshot snapshot, PhonemeClipResult result)
    {
        if (result.ClipPath is null || !ReferenceEquals(capturedProject, session.Project))
            return;

        var entry = session.Project.Phonemes.FirstOrDefault(candidate => candidate.Id == snapshot.EntryId);
        if (entry is null)
            return;

        if (!string.Equals(BuildClipSnapshot(entry).Signature, snapshot.Signature, StringComparison.Ordinal))
        {
            RequestClipGeneration(entry);
            return;
        }

        if (!string.Equals(entry.ExportedAudioPath, result.ClipPath, StringComparison.OrdinalIgnoreCase))
        {
            entry.ExportedAudioPath = result.ClipPath;
            session.IsDirty = true;
            updateWindowTitle();
        }
        if (!string.IsNullOrWhiteSpace(result.PreviousClipPath)
            && !AudioPaths.Same(result.PreviousClipPath, result.ClipPath))
        {
            CleanupOldClipSafely(result.PreviousClipPath, snapshot.OutputRoot);
        }

        if (session.SelectedPhonemeId == entry.Id)
            updateNavWavBadge();
    }

    public void CleanupOldClipSafely(string? clipPath, string outputRoot)
    {
        if (string.IsNullOrWhiteSpace(clipPath))
            return;

        try
        {
            var protectedPaths = session.Project.Phonemes
                .Select(entry => entry.ExportedAudioPath)
                .Concat(session.Project.AudioSources.SelectMany(s => new[] { s.ResolvedPath, s.OriginalPath }));
            PhonemeClipGenerator.DeleteClipIfManaged(clipPath, outputRoot, protectedPaths);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            setStatus(ErrorReporting.StatusText("古い切り出しWAVの削除をスキップしました", ex));
        }
    }

    private string GetActiveProjectFolderName()
    {
        if (!string.IsNullOrWhiteSpace(session.Project.Name))
            return session.Project.Name;
        if (!string.IsNullOrWhiteSpace(session.ProjectPath))
            return Path.GetFileNameWithoutExtension(session.ProjectPath);
        if (!string.IsNullOrWhiteSpace(session.Project.NativeSourceJsonPath))
            return Path.GetFileNameWithoutExtension(session.Project.NativeSourceJsonPath);
        return "default";
    }

    public void DisposePlaybackAndClips()
    {
        CancelClipGeneration();
        clipService.Dispose();
        playback.Dispose();
    }

    public void Dispose()
    {
        if (disposed)
            return;

        disposed = true;
        DisposeFolderWatcher();
        Stop();
        DisposePlaybackAndClips();
    }
}
