using System.Collections.Concurrent;
using OtoShelf.Audio;
using OtoShelf.Models;

namespace OtoShelf;

/// <summary>
/// Audio List の波形サムネイルとピッチ輪郭のキャッシュ。
/// AudioListView から分離した。辞書と上限管理（各256件、最終アクセスが最も古いものを破棄）、
/// 失敗キャッシュとの連携、ファイル状態、生成の保留管理を持つ。
/// サムネイルの生成自体は呼び出し側がコールバックで接続する。
/// </summary>
/// <summary>
/// 生成キャンセル用の CancellationTokenSource を所有するため IDisposable である。
/// 破棄は AudioListView が行う（AudioListView.Dispose から Dispose を呼ぶ）。
/// </summary>
internal sealed class AudioThumbnailCache : IDisposable
{
    public const int WaveformCapacity = 256;

    public const int PitchContourCapacity = 256;

    private readonly Dictionary<string, (DateTime LastWriteUtc, long Length, DateTime LastAccessUtc, WaveformPeak[] Peaks)> waveformCache =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, (DateTime LastWriteUtc, DateTime LastAccessUtc, IReadOnlyList<PitchPoint> Contour)> pitchContourCache =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly ThumbnailFailureCache failures = new();

    private readonly ConcurrentDictionary<string, long> pendingWaveforms =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, ThumbnailFileState> fileStates =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly HashSet<string> pendingStateRefreshes = new(StringComparer.OrdinalIgnoreCase);

    // 生成キャンセル用の CancellationTokenSource。所有者はこのキャッシュである。
    // トークンの使い方は ThrowIfCancellationRequested と BackgroundWork の
    // Gate.WaitAsync（Cancel を先に発行すれば待機は解ける）のみで、WaitHandle の
    // 取得や Register はない。そのため Cancel を先に発行した後の Dispose は、
    // 実行中の生成タスクのトークン状態の読み取りを壊さない。
    private CancellationTokenSource? generationCancellation;

    private bool generationDisposed;

    private bool disposed;

    private long generation;

    public int WaveformCount => waveformCache.Count;

    public int PitchContourCount => pitchContourCache.Count;

    public int FailureCount => failures.Count;

    public long Generation => generation;

    public CancellationToken GenerationToken => generationCancellation?.Token ?? CancellationToken.None;

    /// <summary>生成の世代を進め、進行中の生成をキャンセルして保留を消す。</summary>
    public void CancelGeneration()
    {
        generation++;
        // 旧インスタンスはここで破棄する。このキャッシュには旧インスタンスを破棄する
        // 完了側の経路（AudioLibraryWatcherService の EndScan に相当するもの）がなく、
        // 破棄しなければ世代が進むたびに未破棄のまま残る。Cancel を先に発行しているため、
        // 旧トークンを持つ生成タスクは次の確認で止まり、Gate の待機も解ける。
        // トークンの使い方は状態の読み取りのみのため、Dispose 後の読み取りも壊れない。
        var previousCancellation = generationCancellation;
        generationCancellation = new CancellationTokenSource();
        previousCancellation?.Cancel();
        previousCancellation?.Dispose();
        pendingWaveforms.Clear();
    }

    /// <summary>破棄時用。世代を進めて生成をキャンセルし、新しい保留を受け付けない。Dispose と同じ処理である。</summary>
    public void DisposeGeneration()
    {
        generationDisposed = true;
        generation++;
        var previousCancellation = generationCancellation;
        generationCancellation = null;
        previousCancellation?.Cancel();
        previousCancellation?.Dispose();
    }

    /// <summary>所有する CancellationTokenSource を破棄する。所有者（AudioListView）が呼ぶ。</summary>
    public void Dispose()
    {
        if (disposed)
            return;

        disposed = true;
        DisposeGeneration();
    }

    /// <summary>
    /// 波形サムネイルの生成を要求する。同じパスが保留中の場合は何もしない。
    /// 生成の開始は startGeneration コールバックが行う。
    /// </summary>
    public void RequestWaveform(
        string path,
        DateTime expectedLastWriteUtc,
        long expectedLength,
        Func<long, CancellationToken, Task> startGeneration)
    {
        ArgumentNullException.ThrowIfNull(startGeneration);
        if (generationDisposed)
            return;
        var currentGeneration = generation;
        if (!pendingWaveforms.TryAdd(path, currentGeneration))
            return;

        Task? generationTask;
        try
        {
            generationTask = startGeneration(currentGeneration, GenerationToken);
        }
        catch (Exception ex)
        {
            // 同期例外はここで捕捉し、保留を取り除いて再試行できるようにする。
            AppLog.Write(AppLogCategories.AudioThumbnailCacheRequestWaveform, ex, $"波形サムネイルの生成を開始できませんでした: {path}");
            pendingWaveforms.TryRemove(path, out _);
            return;
        }
        if (generationTask is null)
        {
            pendingWaveforms.TryRemove(path, out _);
            return;
        }
        // fire-and-forget の Task の例外は継続で観測し、ログへ落とす。
        _ = generationTask.ContinueWith(
            task => AppLog.Write(AppLogCategories.AudioThumbnailCacheRequestWaveform, task.Exception, $"波形サムネイルの生成に失敗しました: {path}"),
            TaskContinuationOptions.OnlyOnFaulted);
    }

    /// <summary>保留中の生成が完了したことを記録する。世代が一致する場合だけ保留を取り除く。</summary>
    public void CompletePending(string path, long completedGeneration)
    {
        if (pendingWaveforms.TryGetValue(path, out var pendingGeneration) && pendingGeneration == completedGeneration)
            pendingWaveforms.TryRemove(path, out _);
    }

    /// <summary>ファイル状態の再取得を保留として記録する。既に保留中の場合は false を返す。</summary>
    public bool TryBeginStateRefresh(string resolvedPath) => pendingStateRefreshes.Add(resolvedPath);

    public void EndStateRefresh(string resolvedPath) => pendingStateRefreshes.Remove(resolvedPath);

    public bool TryGetFileState(string resolvedPath, out ThumbnailFileState state) =>
        fileStates.TryGetValue(resolvedPath, out state!);

    /// <summary>
    /// 音源のファイル状態を記録する。状態が変わった場合は波形キャッシュと
    /// 失敗記録のうち古くなったものを取り除く。
    /// </summary>
    public void RefreshFileState(AudioSourceInfo source, bool exists)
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

            fileStates[source.ResolvedPath] = new ThumbnailFileState(normalized, exists, lastWriteUtc, length, StatFailed: false);
            if (exists)
            {
                if (waveformCache.TryGetValue(normalized, out var cached)
                    && (cached.LastWriteUtc != lastWriteUtc || cached.Length != length))
                    waveformCache.Remove(normalized);
                failures.RemoveIfStale(normalized, lastWriteUtc, length);
            }
            else
            {
                waveformCache.Remove(normalized);
                failures.Remove(normalized);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            AppLog.Write(AppLogCategories.AudioListViewUpdateThumbnailFileState, ex);
            fileStates[source.ResolvedPath] = new ThumbnailFileState(source.ResolvedPath, Exists: false, default, 0, StatFailed: true);
        }
    }

    /// <summary>正規化パスに一致する音源のファイル状態を再取得する。表示外の音源も対象とする。</summary>
    public void RefreshFileStatesForPath(string normalizedPath, IEnumerable<AudioSourceInfo> sources)
    {
        foreach (var source in sources)
        {
            if (string.IsNullOrWhiteSpace(source.ResolvedPath))
                continue;
            if (!fileStates.TryGetValue(source.ResolvedPath, out var state)
                || !string.Equals(state.NormalizedPath, normalizedPath, StringComparison.OrdinalIgnoreCase))
                continue;

            RefreshFileState(source, File.Exists(source.ResolvedPath));
        }
    }

    /// <summary>
    /// ファイル状態に一致する波形ピークを返す。最終アクセスが30秒より古い場合は
    /// アクセス時刻を更新する（上限破棄の順序のため）。
    /// </summary>
    public bool TryGetWaveform(string path, DateTime lastWriteUtc, long length, out WaveformPeak[] peaks) =>
        TryGetWaveform(path, lastWriteUtc, length, DateTime.UtcNow, out peaks);

    internal bool TryGetWaveform(string path, DateTime lastWriteUtc, long length, DateTime nowUtc, out WaveformPeak[] peaks)
    {
        if (waveformCache.TryGetValue(path, out var cached)
            && cached.LastWriteUtc == lastWriteUtc
            && cached.Length == length)
        {
            if (nowUtc - cached.LastAccessUtc > TimeSpan.FromSeconds(30))
                waveformCache[path] = (cached.LastWriteUtc, cached.Length, nowUtc, cached.Peaks);
            peaks = cached.Peaks;
            return true;
        }

        peaks = [];
        return false;
    }

    /// <summary>
    /// 波形ピークを保存する。上限256件で新しいパスを保存する場合は、
    /// 最終アクセスが最も古いものを1件破棄する。保存に成功したパスの失敗記録は消す。
    /// </summary>
    public void StoreWaveform(string path, DateTime lastWriteUtc, long length, WaveformPeak[] peaks) =>
        StoreWaveform(path, lastWriteUtc, length, peaks, DateTime.UtcNow);

    internal void StoreWaveform(string path, DateTime lastWriteUtc, long length, WaveformPeak[] peaks, DateTime nowUtc)
    {
        if (waveformCache.Count >= WaveformCapacity && !waveformCache.ContainsKey(path))
        {
            var oldest = waveformCache.MinBy(item => item.Value.LastAccessUtc);
            waveformCache.Remove(oldest.Key);
        }
        waveformCache[path] = (lastWriteUtc, length, nowUtc, peaks);
        failures.Remove(path);
    }

    /// <summary>記録済みの失敗が現在のファイル状態でも有効か（再試行しないか）。</summary>
    public bool IsFailureCurrent(string path, DateTime lastWriteUtc, long length) =>
        failures.IsFailureCurrent(path, lastWriteUtc, length);

    /// <summary>現在のファイル状態でサムネイル生成を再試行すべきか。</summary>
    public bool ShouldRetry(string path, DateTime lastWriteUtc, long length) =>
        failures.ShouldRetry(path, lastWriteUtc, length);

    public bool TryGetCurrentError(string path, DateTime lastWriteUtc, long length, out string? error) =>
        failures.TryGetCurrentError(path, lastWriteUtc, length, out error);

    public void RecordFailure(string path, DateTime lastWriteUtc, long length, string error) =>
        failures.RecordFailure(path, lastWriteUtc, length, error);

    /// <summary>再スキャン時に生成失敗の記録を全件消し、サムネイルを再試行できるようにする。</summary>
    public void ClearFailures() => failures.Clear();

    /// <summary>更新日時に一致するピッチ輪郭を返し、アクセス時刻を更新する。</summary>
    public bool TryGetPitchContour(string path, DateTime lastWriteUtc, out IReadOnlyList<PitchPoint> contour) =>
        TryGetPitchContour(path, lastWriteUtc, DateTime.UtcNow, out contour);

    internal bool TryGetPitchContour(string path, DateTime lastWriteUtc, DateTime nowUtc, out IReadOnlyList<PitchPoint> contour)
    {
        if (pitchContourCache.TryGetValue(path, out var cached)
            && cached.LastWriteUtc == lastWriteUtc)
        {
            pitchContourCache[path] = (cached.LastWriteUtc, nowUtc, cached.Contour);
            contour = cached.Contour;
            return true;
        }

        contour = [];
        return false;
    }

    /// <summary>
    /// ピッチ輪郭を保存する。上限256件で新しいパスを保存する場合は、
    /// 最終アクセスが最も古いものを1件破棄する。
    /// </summary>
    public void StorePitchContour(string path, DateTime lastWriteUtc, IReadOnlyList<PitchPoint> contour) =>
        StorePitchContour(path, lastWriteUtc, contour, DateTime.UtcNow);

    internal void StorePitchContour(string path, DateTime lastWriteUtc, IReadOnlyList<PitchPoint> contour, DateTime nowUtc)
    {
        if (pitchContourCache.Count >= PitchContourCapacity && !pitchContourCache.ContainsKey(path))
        {
            var oldest = pitchContourCache.MinBy(item => item.Value.LastAccessUtc);
            pitchContourCache.Remove(oldest.Key);
        }
        pitchContourCache[path] = (lastWriteUtc, nowUtc, contour);
    }

    /// <summary>ファイルが生成開始時点の状態のままか。</summary>
    public static bool IsThumbnailFileCurrent(string path, DateTime expectedLastWriteUtc, long expectedLength)
    {
        var info = new FileInfo(path);
        return info.Exists && info.LastWriteTimeUtc == expectedLastWriteUtc && info.Length == expectedLength;
    }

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

    /// <summary>音源の解決済みパスに対する照合キー。ファイル状態があれば正規化パスを使う。</summary>
    public string? IndexKeyFor(string? resolvedPath)
    {
        var stateNormalizedPath = !string.IsNullOrWhiteSpace(resolvedPath)
            && fileStates.TryGetValue(resolvedPath, out var state)
            ? state.NormalizedPath
            : null;
        return ThumbnailIndexKey(resolvedPath, stateNormalizedPath);
    }

    public sealed record ThumbnailFileState(string NormalizedPath, bool Exists, DateTime LastWriteUtc, long Length, bool StatFailed);
}
