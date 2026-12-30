using OtoShelf.Audio;
using OtoShelf.Models;

namespace OtoShelf;

/// <summary>
/// 画面間で共有するプロジェクト状態。MainForm が所有し、各画面へ渡す。
/// プロジェクト・現在の音源・選択・歌詞進行など、複数画面が読み書きする状態を保持する。
/// </summary>
public sealed class ProjectSession : IDisposable
{
    public OnsoProject Project { get; set; } = new();
    public string? ProjectPath { get; set; }
    public WaveFile? Wave { get; set; }
    public string? ActiveAudioPath { get; set; }
    public Guid? SelectedPhonemeId { get; set; }
    private bool isDirty;

    /// <summary>
    /// 未保存の変更があるか。true に設定すると自動保存も要求する
    /// （設定経路によらず、変更が自動保存の対象から漏れないようにするため）。
    /// </summary>
    public bool IsDirty
    {
        get => isDirty;
        set
        {
            isDirty = value;
            if (value)
                RequestAutoSave();
        }
    }
    public AppSettings Settings { get; set; } = AppSettingsStore.Load();
    public List<MoraUnit> LyricUnits { get; set; } = new();
    public string ActiveLyrics { get; set; } = string.Empty;
    public string? LyricSequenceAudioPath { get; set; }
    public int LyricIndex { get; set; }
    public List<PhonemeEntry>? CandidateEntries { get; set; }
    public bool IsInternalFileDrag { get; set; }
    public Dictionary<Guid, int> PhonemeIndexMap { get; } = [];

    private DebouncedSaveCoordinator? autoSaveCoordinator;
    private SynchronizationContext? autoSaveContext;
    private readonly object autoSaveLock = new();
    private volatile bool disposed;

    /// <summary>自動保存が完了したときに発生する（背景スレッドから通知される場合がある）。</summary>
    public event Action? AutoSaveCompleted;

    /// <summary>自動保存が失敗したときに発生する。保留分は次の要求・フラッシュで再試行される。</summary>
    public event Action<Exception>? AutoSaveFailed;

    /// <summary>未保存の自動保存要求が残っているか。</summary>
    public bool HasPendingAutoSave => autoSaveCoordinator?.HasPendingSave ?? false;

    /// <summary>
    /// 自動保存を要求する。自動保存が無効、または保存先が未定の場合は何もしない。
    /// 連続した編集は合流され、最後の編集から約1秒後に背景で保存される。
    /// スナップショット（JSON文字列化）は生成時のスレッド文脈で確定し、
    /// ファイル書き込みとfsyncは背景で行う。
    /// </summary>
    public void RequestAutoSave()
    {
        // 破棄後の要求は無効化する（終了処理中の変更フラグ設定で再開しない）。
        if (disposed || !Settings.AutoSaveProject || string.IsNullOrWhiteSpace(ProjectPath))
            return;

        // スナップショット確定先の文脈は、UIスレッドからの要求で常に更新する
        // （最初の要求が背景スレッドから来ても、後続のUI要求で正しい文脈になる）。
        // UI 要求が一度も来なかった場合は autoSaveContext は null のままで、
        // 確定は呼び出しスレッドで行われる。
        if (SynchronizationContext.Current is { } currentContext)
            autoSaveContext = currentContext;

        try
        {
            GetOrCreateAutoSaveCoordinator()?.RequestSave();
        }
        catch (ObjectDisposedException)
        {
            // 破棄と競合した場合は要求を捨てる。
        }
    }

    /// <summary>
    /// 保留中の自動保存を書き切る。終了時・プロジェクト切替時・明示保存時に呼ぶ。
    /// 戻り値は保存できたかどうか（保留がなければtrue）。
    /// </summary>
    public async Task<bool> FlushAutoSaveAsync(CancellationToken cancellationToken = default)
    {
        // 破棄後は保留分も破棄されているため、書き切る対象はない。
        if (disposed || autoSaveCoordinator is null || !autoSaveCoordinator.HasPendingSave)
            return true;

        try
        {
            return await autoSaveCoordinator.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            return true;
        }
    }

    /// <summary>
    /// 保留中の自動保存を同期的に書き切る。UIスレッドから呼ぶ終了処理用。
    /// スナップショット確定と書き込みを呼び出しスレッド上で行い、
    /// 背景保存の完了待ちでUIスレッドが詰まらないようにする。
    /// </summary>
    public bool FlushAutoSave()
    {
        if (disposed || autoSaveCoordinator is null || !autoSaveCoordinator.HasPendingSave)
            return true;

        if (string.IsNullOrWhiteSpace(ProjectPath))
        {
            autoSaveCoordinator.MarkSatisfied();
            return true;
        }

        try
        {
            return autoSaveCoordinator.FlushSynchronously(() =>
            {
                var snapshot = CaptureProjectSnapshot();
                ProjectFileStore.Save(snapshot.Path, snapshot.Json);
            });
        }
        catch (ObjectDisposedException)
        {
            return true;
        }
    }

    /// <summary>
    /// 明示保存で書き終えたことを自動保存側へ知らせ、保留分を取り消す。
    /// </summary>
    public void MarkAutoSaveSatisfied() => autoSaveCoordinator?.MarkSatisfied();

    private DebouncedSaveCoordinator? GetOrCreateAutoSaveCoordinator()
    {
        lock (autoSaveLock)
        {
            if (disposed)
                return null;
            if (autoSaveCoordinator is not null)
                return autoSaveCoordinator;

            // Current が null（背景スレッドからの最初の要求）の場合に、
            // 既存の UI 文脈を null で上書きしない。
            if (SynchronizationContext.Current is { } currentContext)
                autoSaveContext = currentContext;
            var coordinator = new DebouncedSaveCoordinator(SaveProjectSnapshotAsync);
            coordinator.SaveCompleted += () => AutoSaveCompleted?.Invoke();
            coordinator.SaveFailed += ex => AutoSaveFailed?.Invoke(ex);
            autoSaveCoordinator = coordinator;
            return coordinator;
        }
    }

    /// <summary>
    /// 自動保存を停止し、保留中の保存を破棄する。破棄後の自動保存要求は無効になる。
    /// 保存確認で「いいえ」を選んだ後の背景保存による書き込みを止めるため、
    /// 終了経路で呼ぶ。
    /// </summary>
    public void Dispose()
    {
        DebouncedSaveCoordinator? coordinator;
        lock (autoSaveLock)
        {
            if (disposed)
                return;
            disposed = true;
            coordinator = autoSaveCoordinator;
        }

        coordinator?.Dispose();
    }

    // UIスレッドでのスナップショット確定を待つ上限。これを超えた場合は
    // 背景スレッドで確定せず、保存を次回へ繰り越す。
    private static readonly TimeSpan SnapshotCaptureTimeout = TimeSpan.FromMilliseconds(250);

    private async Task SaveProjectSnapshotAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(ProjectPath))
            return;

        // プロジェクトの変更はUIスレッドで行われるため、スナップショット確定は
        // 生成時の文脈（UIスレッド）へ戻して行い、書き込みだけを背景へ回す。
        // UIスレッドが塞がっていて上限時間内に確定できない場合は、背景スレッドで
        // 確定せずに繰り越し例外でスキップする（保留が維持され、次回の
        // デバウンスまたはフラッシュで再試行される。終了時・明示保存時は
        // 同期フラッシュが呼び出しスレッド上で確定して書き切る）。
        var context = autoSaveContext;
        (string Path, string Json) snapshot;
        if (context is not null && !ReferenceEquals(SynchronizationContext.Current, context))
        {
            var completion = new TaskCompletionSource<(string Path, string Json)>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var abandoned = 0;
            try
            {
                context.Post(_ =>
                {
                    // 上限時間を超えてスキップ済みの場合は、遅れて実行されても
                    // 文字列化を行わない。
                    if (Volatile.Read(ref abandoned) != 0)
                        return;
                    try
                    {
                        completion.TrySetResult(CaptureProjectSnapshot());
                    }
                    catch (Exception ex)
                    {
                        completion.TrySetException(ex);
                    }
                }, null);
            }
            catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException)
            {
                // UI側の文脈が既に使えない場合は、保存失敗ではなく保留として扱う。
                throw new SaveSnapshotDeferredException(
                    "UIスレッドへスナップショット確定を投稿できないため、保存を次回へ繰り越しました。", ex);
            }

            var finished = await Task.WhenAny(
                    completion.Task,
                    Task.Delay(SnapshotCaptureTimeout, cancellationToken))
                .ConfigureAwait(false);
            if (!ReferenceEquals(finished, completion.Task))
            {
                Interlocked.Exchange(ref abandoned, 1);
                cancellationToken.ThrowIfCancellationRequested();
                throw new SaveSnapshotDeferredException(
                    "UIスレッドでのスナップショット確定が時間内に終わらなかったため、保存を次回へ繰り越しました。");
            }

            snapshot = await completion.Task.ConfigureAwait(false);
        }
        else
        {
            snapshot = CaptureProjectSnapshot();
        }

        await Task.Run(() => ProjectFileStore.Save(snapshot.Path, snapshot.Json), cancellationToken)
            .ConfigureAwait(false);
    }

    private (string Path, string Json) CaptureProjectSnapshot()
    {
        var targetPath = ProjectPath
            ?? throw new InvalidOperationException("プロジェクトの保存先が決まっていません。");
        var fullTargetPath = Path.GetFullPath(targetPath);
        if (!string.IsNullOrWhiteSpace(Project.NativeSourceJsonPath)
            && string.Equals(
                fullTargetPath,
                Path.GetFullPath(Project.NativeSourceJsonPath),
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("インポート元の音素DB形式JSONは上書きできません。");
        }

        // ライブモデルは書き換えず、保存用の DTO へ渡すだけにする（B S-1）。
        // 手動保存（ProjectFileService.SaveProjectFile）と同じ JSON になる。
        var json = ProjectFileService.BuildProjectJson(Project, fullTargetPath);
        return (fullTargetPath, json);
    }

    public void RebuildPhonemeIndexMap()
    {
        PhonemeIndexMap.Clear();
        for (var i = 0; i < Project.Phonemes.Count; i++)
            PhonemeIndexMap[Project.Phonemes[i].Id] = i;
    }

    public int GetPhonemeSequenceIndex(PhonemeEntry entry)
    {
        if (PhonemeIndexMap.TryGetValue(entry.Id, out var index))
            return index;
        var fallback = Project.Phonemes.IndexOf(entry);
        return fallback;
    }

    public int FindNextUnassignedLyricPosition()
    {
        var normalizedSourcePath = AudioPaths.Normalize(LyricSequenceAudioPath);
        var matchingAssignments = Project.LyricAssignments
            .Where(assignment => AudioPaths.SameAsNormalized(assignment.AudioSourcePath, normalizedSourcePath))
            .ToList();
        var assigned = matchingAssignments.Select(assignment => assignment.Position).ToHashSet();
        if (Project.LyricAssignments.Count == 0)
        {
            foreach (var entry in Project.Phonemes.Where(entry =>
                         entry.LyricPosition.HasValue
                         && (string.IsNullOrWhiteSpace(entry.SourceAudioPath)
                             || AudioPaths.SameAsNormalized(entry.SourceAudioPath, normalizedSourcePath)))
                    )
            {
                assigned.Add(entry.LyricPosition!.Value);
            }
        }

        for (var index = 0; index < LyricUnits.Count; index++)
        {
            if (!assigned.Contains(index))
                return index;
        }

        return LyricUnits.Count;
    }

    public void AssignLyricPosition(PhonemeEntry entry, int position)
    {
        entry.LyricPosition = position;
        var normalizedSequencePath = AudioPaths.Normalize(LyricSequenceAudioPath);
        if (!Project.LyricAssignments.Any(assignment =>
                assignment.PhonemeEntryId == entry.Id
                && assignment.Position == position
                && AudioPaths.SameAsNormalized(assignment.AudioSourcePath, normalizedSequencePath)))
        {
            Project.LyricAssignments.Add(new LyricAssignment
            {
                PhonemeEntryId = entry.Id,
                Position = position,
                AudioSourcePath = LyricSequenceAudioPath ?? string.Empty
            });
        }
    }

    /// <summary>
    /// 音源を一覧から除去する。音素と歌詞割当は除去せず、欠落として保持する
    /// （同じ音源を再び追加すると、パスの一致で音素との関連が戻る）。
    /// 除去した音源を返し、変更フラグを立てる（自動保存の対象になる）。
    /// </summary>
    public IReadOnlyList<AudioSourceInfo> RemoveAudioSources(IEnumerable<AudioSourceInfo> sources)
    {
        var removed = new List<AudioSourceInfo>();
        foreach (var source in sources)
        {
            if (Project.AudioSources.Remove(source))
                removed.Add(source);
        }

        if (removed.Count > 0)
            IsDirty = true;
        return removed;
    }

    /// <summary>
    /// フォルダーの登録を解除する。登録済みの音源は除去しない。
    /// 解除できたら変更フラグを立てる（自動保存の対象になる）。
    /// 監視と再スキャンの対象更新は呼び出し側が行う。
    /// </summary>
    public bool UnregisterAudioFolder(string folder)
    {
        var registered = Project.AudioFolders.FirstOrDefault(item => AudioPaths.Same(item, folder));
        if (registered is null)
            return false;

        Project.AudioFolders.Remove(registered);
        IsDirty = true;
        return true;
    }

    /// <summary>指定フォルダーが登録済みか。</summary>
    public bool IsRegisteredAudioFolder(string? folder) =>
        !string.IsNullOrWhiteSpace(folder)
        && Project.AudioFolders.Any(item => AudioPaths.Same(item, folder));

    /// <summary>
    /// 音源に関連する音素の件数。パスが一致する音素に加え、
    /// 主音源（プロジェクトの音声ファイル）についてはパス未設定の音素も数える。
    /// </summary>
    public int CountPhonemesForAudioSource(AudioSourceInfo source)
    {
        var normalizedSourcePath = AudioPaths.Normalize(source.ResolvedPath);
        var isPrimarySource = !string.IsNullOrWhiteSpace(Project.AudioFilePath)
            && AudioPaths.SameAsNormalized(Project.AudioFilePath, normalizedSourcePath);
        return Project.Phonemes.Count(entry =>
            AudioPaths.SameAsNormalized(entry.SourceAudioPath, normalizedSourcePath)
            || (isPrimarySource && string.IsNullOrWhiteSpace(entry.SourceAudioPath)));
    }

    private AudioSourceInfo? FindSourceByPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;

        var normalizedTarget = AudioPaths.Normalize(path);
        if (normalizedTarget.Length == 0)
            return null;

        // 辞書を毎回構築せず、正規化キャッシュを使った1回走査で最初の一致を返す
        // （重複キーでは辞書版も先に登録された項目を返すため結果は一致する）。
        foreach (var item in Project.AudioSources)
        {
            if (AudioPaths.SameNormalized(AudioPaths.Normalize(item.ResolvedPath), normalizedTarget))
                return item;
        }

        return null;
    }

    /// <summary>プロジェクトの英語読み上書きを適用して歌詞をモーラ列へ解析する。</summary>
    public IReadOnlyList<MoraUnit> ParseLyrics(string? lyrics) =>
        JapaneseMoraParser.Parse(lyrics, Settings.RegisterAllCharacters, Project.EnglishReadingOverrides);

    /// <summary>プロジェクトの英語読み上書きを適用して、指定モーラの歌詞テキスト範囲を返す。</summary>
    public (int StartIndex, int Length)? FindLyricMoraSpan(string? lyrics, int moraIndex) =>
        JapaneseMoraParser.FindMoraTextSpan(lyrics, moraIndex, Settings.RegisterAllCharacters, Project.EnglishReadingOverrides);

    /// <summary>
    /// 英語の読み上書きを差し替え、モーラ列と割当範囲を現在の歌詞へ合わせて更新する。
    /// 変更フラグを立てる（表示更新は呼び出し側）。
    /// </summary>
    public void ApplyEnglishReadingOverrides(Dictionary<string, string> overrides)
    {
        Project.EnglishReadingOverrides = EnglishKanaConverter.NormalizeOverrides(overrides);
        SaveCurrentLyrics(ActiveLyrics);
        IsDirty = true;
    }

    /// <summary>現在の音源に対する歌詞シーケンスの状態を切り替える（表示更新は呼び出し側）。</summary>
    public void SetActiveLyricSequence(string? sourcePath)
    {
        LyricSequenceAudioPath = string.IsNullOrWhiteSpace(sourcePath) ? null : Path.GetFullPath(sourcePath);
        var source = FindSourceByPath(LyricSequenceAudioPath);
        var isPrimarySource = LyricSequenceAudioPath is null
            || (!string.IsNullOrWhiteSpace(Project.AudioFilePath)
                && AudioPaths.Same(LyricSequenceAudioPath, Project.AudioFilePath));
        ActiveLyrics = source is null || (isPrimarySource && string.IsNullOrEmpty(source.Lyrics))
            ? Project.Lyrics
            : source.Lyrics;
        LyricUnits = ParseLyrics(ActiveLyrics).ToList();
        LyricIndex = FindNextUnassignedLyricPosition();
        CandidateEntries = null;
    }

    /// <summary>歌詞テキストをプロジェクトへ保存する（表示更新は呼び出し側）。</summary>
    public void SaveCurrentLyrics(string value)
    {
        ActiveLyrics = value;
        LyricUnits = ParseLyrics(ActiveLyrics).ToList();
        var normalizedSequencePath = AudioPaths.Normalize(LyricSequenceAudioPath);
        var maxPosition = LyricUnits.Count;

        // 目標ピッチはモーラ位置で対応するため、モーラ数に合わせて長さを調整する。
        // 歌詞の変更で位置がずれる場合がある（位置対応は仕様として許容する）。
        var pitchSource = FindSourceByPath(LyricSequenceAudioPath);
        if (pitchSource is not null)
            ResizeTargetPitches(pitchSource.TargetPitches, maxPosition);
        if (pitchSource is null || IsPrimaryLyricSequence())
            ResizeTargetPitches(Project.TargetPitches, maxPosition);

        foreach (var entry in Project.Phonemes.Where(entry =>
                     entry.LyricPosition.HasValue
                     && entry.LyricPosition.Value >= maxPosition
                     && (string.IsNullOrWhiteSpace(entry.SourceAudioPath)
                         || AudioPaths.SameAsNormalized(entry.SourceAudioPath, normalizedSequencePath))))
        {
            entry.LyricPosition = null;
        }

        var removedAssignments = Project.LyricAssignments
            .Where(assignment => AudioPaths.SameAsNormalized(assignment.AudioSourcePath, normalizedSequencePath) && assignment.Position >= maxPosition)
            .ToList();
        Project.LyricAssignments.RemoveAll(assignment =>
            AudioPaths.SameAsNormalized(assignment.AudioSourcePath, normalizedSequencePath) && assignment.Position >= maxPosition);
        foreach (var entryId in removedAssignments.Select(assignment => assignment.PhonemeEntryId).Distinct())
        {
            var entry = Project.Phonemes.FirstOrDefault(item => item.Id == entryId);
            if (entry is not null)
                entry.LyricPosition = Project.LyricAssignments
                    .FirstOrDefault(assignment => assignment.PhonemeEntryId == entryId)
                    ?.Position;
        }

        var source = FindSourceByPath(LyricSequenceAudioPath);
        if (source is not null)
            source.Lyrics = value;
        if (LyricSequenceAudioPath is null
            || (!string.IsNullOrWhiteSpace(Project.AudioFilePath)
                && AudioPaths.Same(LyricSequenceAudioPath, Project.AudioFilePath)))
            Project.Lyrics = value;

        LyricIndex = FindNextUnassignedLyricPosition();
        CandidateEntries = null;
    }

    /// <summary>現在の歌詞シーケンスの指定モーラ位置の目標ピッチ（MIDIノート番号）。未設定はnull。</summary>
    public double? GetTargetPitch(int position)
    {
        if (position < 0)
            return null;

        var source = FindSourceByPath(LyricSequenceAudioPath);
        if (source is not null
            && position < source.TargetPitches.Count
            && source.TargetPitches[position] is { } sourcePitch)
            return sourcePitch;

        if (source is null || IsPrimaryLyricSequence())
            return position < Project.TargetPitches.Count ? Project.TargetPitches[position] : null;

        return null;
    }

    /// <summary>
    /// 現在の歌詞シーケンスの指定モーラ位置へ目標ピッチを設定する（nullで解除）。
    /// 歌詞テキストと同じ保存先へ書き、変更フラグを立てる。
    /// </summary>
    public void SetTargetPitch(int position, double? pitchMidi)
    {
        if (position < 0 || position >= LyricUnits.Count)
            return;
        if (pitchMidi is { } value && !double.IsFinite(value))
            return;

        var source = FindSourceByPath(LyricSequenceAudioPath);
        if (source is not null)
        {
            ResizeTargetPitches(source.TargetPitches, LyricUnits.Count);
            source.TargetPitches[position] = pitchMidi;
        }

        if (source is null || IsPrimaryLyricSequence())
        {
            ResizeTargetPitches(Project.TargetPitches, LyricUnits.Count);
            Project.TargetPitches[position] = pitchMidi;
        }

        IsDirty = true;
    }

    private bool IsPrimaryLyricSequence() =>
        LyricSequenceAudioPath is null
        || (!string.IsNullOrWhiteSpace(Project.AudioFilePath)
            && AudioPaths.Same(LyricSequenceAudioPath, Project.AudioFilePath));

    private static void ResizeTargetPitches(List<double?> targetPitches, int count)
    {
        while (targetPitches.Count > count)
            targetPitches.RemoveAt(targetPitches.Count - 1);
        while (targetPitches.Count < count)
            targetPitches.Add(null);
    }
}

public static class AudioPaths
{
    // ルート付きパスは現在の作業フォルダーに依存しないため、正規化結果を
    // キャッシュできる。相対パスは作業フォルダーの変化で結果が変わり得るため
    // キャッシュしない。プロジェクト内のパスは絶対パス化済みが大半である。
    private const int NormalizeCacheLimit = 8192;

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> NormalizeCache =
        new(StringComparer.Ordinal);

    // 挿入順の追跡。上限超過時に古い半分だけを除くために使う
    // （ConcurrentDictionary 自体の列挙順は挿入順ではない）。
    private static readonly System.Collections.Concurrent.ConcurrentQueue<string> NormalizeCacheOrder = new();

    private static void TrimNormalizeCache()
    {
        if (NormalizeCache.Count <= NormalizeCacheLimit)
            return;

        // 全消去による再計算の崖を避け、古い半分だけを除く。
        while (NormalizeCache.Count > NormalizeCacheLimit / 2
            && NormalizeCacheOrder.TryDequeue(out var oldest))
        {
            NormalizeCache.TryRemove(oldest, out _);
        }
    }

    public static string Normalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return string.Empty;

        var cacheable = Path.IsPathRooted(path);
        if (cacheable && NormalizeCache.TryGetValue(path, out var cached))
            return cached;

        string normalized;
        try
        {
            normalized = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }

        if (cacheable)
        {
            if (NormalizeCache.TryAdd(path, normalized))
                NormalizeCacheOrder.Enqueue(path);
            TrimNormalizeCache();
        }

        return normalized;
    }

    public static bool SameNormalized(string? normalizedLeft, string? normalizedRight) =>
        string.Equals(normalizedLeft ?? string.Empty, normalizedRight ?? string.Empty, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 正規化済みの対象パスとの比較。対象側の正規化を繰り返さないため、
    /// 全件走査では対象を1回だけ正規化してこのメソッドを使う。
    /// </summary>
    public static bool SameAsNormalized(string? path, string normalizedTarget) =>
        SameNormalized(Normalize(path), normalizedTarget);

    public static bool Same(string? left, string? right) =>
        SameNormalized(Normalize(left), Normalize(right));

    public static bool IsWithinFolder(string filePath, string folderPath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || string.IsNullOrWhiteSpace(folderPath))
            return false;
        string fullFilePath;
        string fullFolderPath;
        try
        {
            fullFilePath = Path.GetFullPath(filePath);
            fullFolderPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folderPath));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
        var folderPrefix = Path.EndsInDirectorySeparator(fullFolderPath)
            ? fullFolderPath
            : fullFolderPath + Path.DirectorySeparatorChar;
        return string.Equals(fullFilePath, fullFolderPath, StringComparison.OrdinalIgnoreCase)
            || fullFilePath.StartsWith(folderPrefix, StringComparison.OrdinalIgnoreCase);
    }
}

public sealed record AudioSourceEditorState(
    AudioSourceInfo Source,
    bool IsBookmarked,
    List<string> Tags,
    string Memo,
    string Lyrics);

public sealed record EditorState(
    List<PhonemeEntry> Phonemes,
    List<LyricAssignment> Assignments,
    string ProjectLyrics,
    string ActiveLyrics,
    string? LyricSequenceAudioPath,
    int LyricIndex,
    List<AudioSourceEditorState> AudioSources,
    List<string> SelectedAudioSourcePaths,
    Guid? SelectedPhonemeId);
