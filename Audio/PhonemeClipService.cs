using System.Runtime.InteropServices;

namespace OtoShelf.Audio;

/// <summary>
/// UIスレッドで確定させた、クリップ生成に必要な不変の入力。
/// ワーカースレッドはこのスナップショットだけを使う。
/// </summary>
public sealed record PhonemeClipSnapshot(
    Guid EntryId,
    PhonemeClipRequest Request,
    int SequenceIndex,
    double? SourceDurationSeconds,
    string OutputRoot,
    string? ProjectFolder,
    int MarginMilliseconds,
    ClipExportOptions ExportOptions,
    string Signature,
    string? PreviousExportedAudioPath);

public sealed record PhonemeClipResult(
    string? ClipPath,
    string? PreviousClipPath,
    string? ErrorMessage,
    bool FromCache);

/// <summary>
/// 切り出しWAVの生成とキャッシュを管理する。
/// キャッシュへのアクセスはすべて内部のロックで保護し、
/// 生成処理自体はキャッシュのロックの外で実行する。
/// 生成はセマフォで直列化し、同一出力先への同時書き込みを避ける。
/// </summary>
public sealed class PhonemeClipService : IDisposable
{
    private readonly Dictionary<Guid, (string Signature, string ClipPath)> cache = [];
    private readonly object cacheLock = new();
    // CA2213: AvailableWaitHandle を取得しておらず、実行中の GenerateAsync の Release と競合するため破棄しない（Dispose のコメントを参照）。
#pragma warning disable CA2213
    private readonly SemaphoreSlim generationGate = new(1, 1);
#pragma warning restore CA2213
    private long cacheEpoch;
    private volatile bool disposed;

    /// <summary>
    /// Signature が一致するキャッシュだけを返す。パラメータ変更後に
    /// 無効化が呼ばれていない経路でも、古いクリップを返さない。
    /// </summary>
    public string? TryGetCachedClip(Guid entryId, string signature)
    {
        lock (cacheLock)
        {
            return cache.TryGetValue(entryId, out var cached)
                && string.Equals(cached.Signature, signature, StringComparison.Ordinal)
                && File.Exists(cached.ClipPath)
                ? cached.ClipPath
                : null;
        }
    }

    public void Remove(Guid entryId)
    {
        lock (cacheLock)
        {
            cacheEpoch++;
            cache.Remove(entryId);
        }
    }

    public void Clear()
    {
        lock (cacheLock)
        {
            cacheEpoch++;
            cache.Clear();
        }
    }

    public async Task<PhonemeClipResult> GenerateAsync(PhonemeClipSnapshot snapshot, CancellationToken cancellationToken)
    {
        if (disposed)
            return new PhonemeClipResult(null, null, null, FromCache: false);

        if (TryGetCachedClip(snapshot) is { } cachedPath)
            return new PhonemeClipResult(cachedPath, null, null, FromCache: true);

        await generationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (disposed)
                return new PhonemeClipResult(null, null, null, FromCache: false);

            if (TryGetCachedClip(snapshot) is { } doubleCheckedPath)
                return new PhonemeClipResult(doubleCheckedPath, null, null, FromCache: true);

            // デコードと書き出しは背景処理の共通口で実行し、UIスレッドを止めない。
            // 生成用セマフォは生成完了まで保持されるため直列化は維持され、
            // 全体の同時実行上限と優先度低下も適用される。
            // 完了通知は呼び出し側がUIへ戻して処理する既存経路のままである。
            return await BackgroundWork.RunAsync(token => GenerateCore(snapshot, token), cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            generationGate.Release();
        }
    }

    /// <summary>
    /// ドラッグ開始時などの同期経路。生成中（セマフォが使用中）の場合は
    /// UIスレッドを止めないよう、生成せずに null を返す。
    /// 選択時の非同期生成が完了していればキャッシュから返る。
    /// </summary>
    public PhonemeClipResult? GenerateSynchronously(PhonemeClipSnapshot snapshot)
    {
        if (disposed)
            return null;

        if (TryGetCachedClip(snapshot) is { } cachedPath)
            return new PhonemeClipResult(cachedPath, null, null, FromCache: true);

        if (!generationGate.Wait(0))
            return null;

        try
        {
            if (disposed)
                return null;

            if (TryGetCachedClip(snapshot) is { } doubleCheckedPath)
                return new PhonemeClipResult(doubleCheckedPath, null, null, FromCache: true);

            return GenerateCore(snapshot, CancellationToken.None);
        }
        finally
        {
            generationGate.Release();
        }
    }

    private PhonemeClipResult GenerateCore(PhonemeClipSnapshot snapshot, CancellationToken cancellationToken)
    {
        string? previousClipPath;
        long startEpoch;
        lock (cacheLock)
        {
            startEpoch = cacheEpoch;
            previousClipPath = cache.TryGetValue(snapshot.EntryId, out var previousCached)
                ? previousCached.ClipPath
                : snapshot.PreviousExportedAudioPath;
        }

        cancellationToken.ThrowIfCancellationRequested();
        string? generatedPath;
        try
        {
            generatedPath = PhonemeClipGenerator.GenerateClip(
                snapshot.Request,
                snapshot.SequenceIndex,
                snapshot.SourceDurationSeconds,
                snapshot.OutputRoot,
                snapshot.MarginMilliseconds,
                snapshot.ProjectFolder,
                snapshot.ExportOptions);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or ArgumentException or InvalidOperationException or COMException)
        {
            AppLog.Write(AppLogCategories.ClipGeneration, ex);
            return new PhonemeClipResult(null, null, ErrorReporting.Describe(ex), FromCache: false);
        }

        if (generatedPath is null)
            return new PhonemeClipResult(null, null, null, FromCache: false);

        lock (cacheLock)
        {
            if (!disposed && cacheEpoch == startEpoch)
                cache[snapshot.EntryId] = (snapshot.Signature, generatedPath);
        }

        return new PhonemeClipResult(generatedPath, previousClipPath, null, FromCache: false);
    }

    private string? TryGetCachedClip(PhonemeClipSnapshot snapshot)
    {
        lock (cacheLock)
        {
            return cache.TryGetValue(snapshot.EntryId, out var cached)
                && string.Equals(cached.Signature, snapshot.Signature, StringComparison.Ordinal)
                && File.Exists(cached.ClipPath)
                ? cached.ClipPath
                : null;
        }
    }

    public void Dispose()
    {
        if (disposed)
            return;

        disposed = true;
        // generationGate は AvailableWaitHandle を取得していないため破棄不要である。
        // 実行中の GenerateAsync の Release と競合して ObjectDisposedException に
        // ならないよう、セマフォ自体は破棄しない。
    }
}
