using OtoShelf.Audio;
using OtoShelf.Models;

namespace OtoShelf;

/// <summary>AudioLibraryScanCoordinator が MainForm 側へ依頼する処理。</summary>
internal sealed record AudioLibraryScanCallbacks(
    Action<string> SetStatus,
    Action<string?> RefreshSelector,
    Action<string?, string?> RefreshSelectorWithFolder,
    Action ApplyFilter,
    Action<string?> SetActiveLyricSequence,
    Action<string> ClearWave,
    Action<string, Action?> LoadAudioSource,
    Action<string, WaveFile, Action?> LoadAudioSourceWithWave,
    Func<bool> IsDisposed);

/// <summary>
/// 素材フォルダーの登録・スキャン・ドロップ取り込みと、音源の除去・
/// フォルダー登録解除への対応を担う。MainForm から分離した。
/// プロジェクト状態は ProjectSession を直接読み書きし、画面の再表示や
/// 音声読み込みはコールバックで依頼する。
/// </summary>
internal sealed class AudioLibraryScanCoordinator
{
    private readonly ProjectSession session;
    private readonly PlaybackCoordinator playbackCoordinator;
    private readonly AudioListView listView;
    private readonly IWin32Window owner;
    private readonly AudioLibraryScanCallbacks callbacks;

    public AudioLibraryScanCoordinator(
        ProjectSession session,
        PlaybackCoordinator playbackCoordinator,
        AudioListView listView,
        IWin32Window owner,
        AudioLibraryScanCallbacks callbacks)
    {
        this.session = session;
        this.playbackCoordinator = playbackCoordinator;
        this.listView = listView;
        this.owner = owner;
        this.callbacks = callbacks;
    }

    public async Task RegisterAudioFolderAsync()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "素材を含むフォルダーを選択してください",
            InitialDirectory = UiControlHelpers.GetDialogInitialDirectory(session.Settings, DialogDirectoryKind.Audio) ?? string.Empty
        };
        if (dialog.ShowDialog(owner) != DialogResult.OK)
            return;
        UiControlHelpers.RememberDialogDirectoryAndSave(session.Settings, DialogDirectoryKind.Audio, dialog.SelectedPath);

        var root = Path.GetFullPath(dialog.SelectedPath);
        if (!session.Project.AudioFolders.Any(folder => AudioPaths.Same(folder, root)))
        {
            session.Project.AudioFolders.Add(root);
            session.IsDirty = true;
        }
        playbackCoordinator.ConfigureFolderWatchers();
        listView.RefreshAudioFolderTree(root);
        listView.RefreshAudioSourceList(session.ActiveAudioPath);
        await ScanAudioFoldersAsync([root]);
    }

    public void OnAudioSourcesRemoved(IReadOnlyList<AudioSourceInfo> removed)
    {
        var removedPaths = removed
            .Select(source => AudioPaths.Normalize(source.ResolvedPath))
            .Where(path => path.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var activeRemoved = session.ActiveAudioPath is not null
            && removedPaths.Contains(AudioPaths.Normalize(session.ActiveAudioPath));
        var lyricSequenceRemoved = session.LyricSequenceAudioPath is not null
            && removedPaths.Contains(AudioPaths.Normalize(session.LyricSequenceAudioPath));

        var playingPath = playbackCoordinator.State.Path;
        if (playingPath is not null && removedPaths.Contains(AudioPaths.Normalize(playingPath)))
            playbackCoordinator.Stop();

        if (activeRemoved)
        {
            // アクティブ音源が消えた場合は、欠落時と同じく波形を消して
            // 音素が保持されている旨を示す。
            var removedName = Path.GetFileName(session.ActiveAudioPath);
            session.Wave = null;
            session.ActiveAudioPath = null;
            callbacks.ClearWave($"音源を一覧から削除しました: {removedName}");
            listView.ClearPreview();
        }

        if (activeRemoved || lyricSequenceRemoved)
            callbacks.SetActiveLyricSequence(session.ActiveAudioPath);

        callbacks.RefreshSelectorWithFolder(session.ActiveAudioPath, listView.SelectedFolderPath);
        callbacks.ApplyFilter();
        callbacks.SetStatus(activeRemoved
            ? $"音源 {removed.Count} 件を一覧から削除しました。音素情報は保持されています。"
            : $"音源 {removed.Count} 件を一覧から削除しました。音素は保持されています。");
    }

    public void OnAudioFolderUnregistered(string folder)
    {
        // 監視対象を現在の登録フォルダーで再構成し、解除したフォルダーの
        // 変更で再スキャンが走らないようにする。
        playbackCoordinator.ConfigureFolderWatchers();
        callbacks.RefreshSelectorWithFolder(session.ActiveAudioPath, listView.SelectedFolderPath);
        callbacks.SetStatus($"フォルダーの登録を解除しました。登録済みの音源は一覧に残ります: {folder}");
    }

    public async Task RescanAudioFoldersAsync()
    {
        if (session.Project.AudioFolders.Count == 0)
        {
            callbacks.SetStatus("先に素材フォルダーを追加してください。");
            return;
        }

        await ScanAudioFoldersAsync(session.Project.AudioFolders.ToArray());
    }

    private async Task ScanAudioFoldersAsync(IReadOnlyList<string> folders)
    {
        var scanProject = session.Project;
        // 再スキャンではサムネイル生成失敗の記録を消し、再試行できるようにする。
        listView.ClearThumbnailFailures();
        var cancellation = playbackCoordinator.BeginFolderScan();
        callbacks.SetStatus("素材フォルダーをスキャンしています…");

        try
        {
            var results = await playbackCoordinator.ScanFoldersAsync(folders, cancellation.Token);

            if (cancellation.IsCancellationRequested || !ReferenceEquals(scanProject, session.Project) || callbacks.IsDisposed())
                return;

            var discovered = results.SelectMany(result => result.Sources).ToArray();
            // 統合前に自動再リンクする。移動先が別音源として登録される前に
            // 既存音源へ結び付けるため、統合ループより前に行う。
            var autoRelink = AudioSourceAutoRelinker.TryAutoRelink(session.Project, discovered);
            if (autoRelink.HasChanges)
            {
                session.IsDirty = true;
                if (session.ActiveAudioPath is not null
                    && autoRelink.PathRemap.TryGetValue(AudioPaths.Normalize(session.ActiveAudioPath), out var remappedActivePath))
                {
                    session.ActiveAudioPath = remappedActivePath;
                    callbacks.SetActiveLyricSequence(remappedActivePath);
                }
            }
            listView.SetRelinkCandidateCounts(autoRelink.CandidateCounts);
            var addedCount = 0;
            var metadataChanged = false;
            var existingByPath = new Dictionary<string, AudioSourceInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (var source in session.Project.AudioSources)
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
                    session.Project.AudioSources.Add(scannedSource);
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
                session.IsDirty = true;

            var selectedFolder = listView.SelectedFolderPath;
            if (!string.IsNullOrWhiteSpace(selectedFolder)
                && !string.Equals(selectedFolder, AudioListView.BookmarksFolderTag, StringComparison.Ordinal))
            {
                selectedFolder = session.Project.AudioFolders.FirstOrDefault(folder => AudioPaths.IsWithinFolder(selectedFolder, folder));
            }
            callbacks.RefreshSelectorWithFolder(session.ActiveAudioPath, selectedFolder);
            var warningCount = results.Sum(result => result.Warnings.Count);
            callbacks.SetStatus(warningCount == 0
                ? $"スキャン完了: {discovered.Length}件を確認、新規{addedCount}件"
                : $"スキャン完了: {discovered.Length}件を確認、新規{addedCount}件。警告{warningCount}件: {results.SelectMany(result => result.Warnings).First()}");
        }
        catch (OperationCanceledException)
        {
            if (playbackCoordinator.IsCurrentFolderScan(cancellation)
                && ReferenceEquals(scanProject, session.Project) && !callbacks.IsDisposed())
                callbacks.SetStatus("素材フォルダーのスキャンをキャンセルしました。");
        }
        finally
        {
            playbackCoordinator.EndFolderScan(cancellation);
        }
    }

    public async Task HandleDroppedLibraryPathsAsync(string[] droppedPaths)
    {
        var foldersToScan = new List<string>();
        string? lastAddedFolder = null;
        string? lastLoadedFile = null;
        WaveFile? lastLoadedWave = null;
        var addedFiles = 0;

        var capturedProject = session.Project;
        foreach (var rawPath in droppedPaths)
        {
            if (string.IsNullOrWhiteSpace(rawPath) || !ReferenceEquals(capturedProject, session.Project) || callbacks.IsDisposed())
                continue;

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(rawPath);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                callbacks.SetStatus(ErrorReporting.StatusText($"ドロップされたパスが無効です: {rawPath}", ex));
                continue;
            }
            if (Directory.Exists(fullPath))
            {
                if (!session.Project.AudioFolders.Any(folder => AudioPaths.Same(folder, fullPath)))
                {
                    session.Project.AudioFolders.Add(fullPath);
                    session.IsDirty = true;
                }
                foldersToScan.Add(fullPath);
                lastAddedFolder = fullPath;
                continue;
            }

            if (File.Exists(fullPath) && AudioFileFormats.IsSupportedExtension(Path.GetExtension(fullPath)))
            {
                try
                {
                    var loadedWave = await BackgroundWork.RunWaveLoadAsync(fullPath);
                    if (!ReferenceEquals(capturedProject, session.Project) || callbacks.IsDisposed())
                        return;
                    if (RegisterOrUpdateAudioSource(fullPath, loadedWave))
                        addedFiles++;
                    lastLoadedFile = fullPath;
                    lastLoadedWave = loadedWave;
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or ArgumentException or System.Runtime.InteropServices.COMException)
                {
                    callbacks.SetStatus(ErrorReporting.StatusText($"ドロップされた音声を読み込めませんでした: {Path.GetFileName(fullPath)}", ex));
                }
            }
        }

        if (foldersToScan.Count > 0)
        {
            playbackCoordinator.ConfigureFolderWatchers();
            listView.RefreshAudioFolderTree(lastAddedFolder);
            listView.RefreshAudioSourceList(lastLoadedFile ?? session.ActiveAudioPath);
            await ScanAudioFoldersAsync(foldersToScan);
        }
        else if (lastLoadedFile is not null)
        {
            callbacks.RefreshSelector(lastLoadedFile);
            var droppedStatus = addedFiles > 0
                ? $"ドロップされた音声 {addedFiles} 件を追加しました。"
                : $"音源を選択しました: {Path.GetFileName(lastLoadedFile)}";
            if (lastLoadedWave is not null)
                callbacks.LoadAudioSourceWithWave(lastLoadedFile, lastLoadedWave, () => callbacks.SetStatus(droppedStatus));
            else
                callbacks.LoadAudioSource(lastLoadedFile, () => callbacks.SetStatus(droppedStatus));
        }
    }

    public bool RegisterOrUpdateAudioSource(string fullPath, WaveFile loadedWave)
    {
        var existingSource = session.Project.AudioSources.FirstOrDefault(source => AudioPaths.Same(source.ResolvedPath, fullPath));
        if (existingSource is null)
        {
            var isFirstSource = session.Project.AudioSources.Count == 0;
            if (isFirstSource)
                session.Project.AudioFilePath = fullPath;
            session.Project.AudioSources.Add(new AudioSourceInfo
            {
                OriginalPath = fullPath,
                ResolvedPath = fullPath,
                FileName = Path.GetFileNameWithoutExtension(fullPath),
                Lyrics = isFirstSource ? session.Project.Lyrics : string.Empty,
                DurationSeconds = loadedWave.DurationSeconds,
                SampleRate = loadedWave.SampleRate,
                BitsPerSample = loadedWave.BitsPerSample,
                Channels = loadedWave.Channels,
                IsSupported = true,
                StatusMessage = "利用可能"
            });
            session.IsDirty = true;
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
        session.IsDirty |= metadataChanged;
        return false;
    }
}
