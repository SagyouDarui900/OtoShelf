using OtoShelf;
using OtoShelf.Audio;
using OtoShelf.Models;

namespace OtoShelf.Tests;

/// <summary>
/// AudioThumbnailCache（項目4-2 第2段階）の上限管理と失敗再試行条件のテスト。
/// 期待値は分離前の AudioListView の意味論（上限256件で最終アクセスが最も古いものを
/// 1件破棄する、失敗は更新日時とサイズの組が変われば再試行する）からの手計算に基づく。
/// </summary>
public sealed class AudioThumbnailCacheTests
{
    private static readonly DateTime BaseTime = new(2026, 12, 16, 0, 0, 0, DateTimeKind.Utc);

    private static WaveformPeak[] Peaks(float value) => [new WaveformPeak(-value, value)];

    private static string PathFor(int index) => $@"C:\music\file{index}.wav";

    [Fact]
    public void WaveformCacheEvictsOldestAtCapacity256()
    {
        var cache = new AudioThumbnailCache();
        for (var i = 0; i < AudioThumbnailCache.WaveformCapacity; i++)
            cache.StoreWaveform(PathFor(i), BaseTime, 100, Peaks(0.5f), BaseTime.AddSeconds(i));
        Assert.Equal(256, cache.WaveformCount);

        // 257件目を保存すると、最終アクセスが最も古い file0 が破棄される。
        cache.StoreWaveform(PathFor(256), BaseTime, 100, Peaks(0.5f), BaseTime.AddSeconds(256));
        Assert.Equal(256, cache.WaveformCount);
        Assert.False(cache.TryGetWaveform(PathFor(0), BaseTime, 100, BaseTime.AddSeconds(300), out _));
        Assert.True(cache.TryGetWaveform(PathFor(1), BaseTime, 100, BaseTime.AddSeconds(300), out _));
        Assert.True(cache.TryGetWaveform(PathFor(256), BaseTime, 100, BaseTime.AddSeconds(300), out _));

        // 既存パスへの再保存では他の件は破棄されない。
        cache.StoreWaveform(PathFor(1), BaseTime, 200, Peaks(0.25f), BaseTime.AddSeconds(301));
        Assert.Equal(256, cache.WaveformCount);
        Assert.True(cache.TryGetWaveform(PathFor(2), BaseTime, 100, BaseTime.AddSeconds(302), out _));
        Assert.True(cache.TryGetWaveform(PathFor(1), BaseTime, 200, BaseTime.AddSeconds(302), out var replaced));
        Assert.Equal(0.25f, replaced[0].Maximum);
    }

    [Fact]
    public void WaveformAccessTouchChangesEvictionOrder()
    {
        var cache = new AudioThumbnailCache();
        for (var i = 0; i < AudioThumbnailCache.WaveformCapacity; i++)
            cache.StoreWaveform(PathFor(i), BaseTime, 100, Peaks(0.5f), BaseTime.AddSeconds(i));

        // file0 を31秒後に参照するとアクセス時刻が更新され、破棄対象は file1 になる。
        Assert.True(cache.TryGetWaveform(PathFor(0), BaseTime, 100, BaseTime.AddSeconds(31), out _));
        cache.StoreWaveform(PathFor(256), BaseTime, 100, Peaks(0.5f), BaseTime.AddSeconds(256));
        Assert.True(cache.TryGetWaveform(PathFor(0), BaseTime, 100, BaseTime.AddSeconds(257), out _));
        Assert.False(cache.TryGetWaveform(PathFor(1), BaseTime, 100, BaseTime.AddSeconds(257), out _));

        // 30秒以内の参照ではアクセス時刻は更新されない。
        var cache2 = new AudioThumbnailCache();
        for (var i = 0; i < AudioThumbnailCache.WaveformCapacity; i++)
            cache2.StoreWaveform(PathFor(i), BaseTime, 100, Peaks(0.5f), BaseTime.AddSeconds(i));
        Assert.True(cache2.TryGetWaveform(PathFor(0), BaseTime, 100, BaseTime.AddSeconds(10), out _));
        cache2.StoreWaveform(PathFor(256), BaseTime, 100, Peaks(0.5f), BaseTime.AddSeconds(256));
        Assert.False(cache2.TryGetWaveform(PathFor(0), BaseTime, 100, BaseTime.AddSeconds(257), out _));
    }

    [Fact]
    public void WaveformLookupRequiresMatchingFileState()
    {
        var cache = new AudioThumbnailCache();
        cache.StoreWaveform(PathFor(0), BaseTime, 100, Peaks(0.5f), BaseTime);
        Assert.True(cache.TryGetWaveform(PathFor(0), BaseTime, 100, BaseTime, out _));
        // 更新日時またはサイズが違えば一致しない。
        Assert.False(cache.TryGetWaveform(PathFor(0), BaseTime.AddSeconds(1), 100, BaseTime, out _));
        Assert.False(cache.TryGetWaveform(PathFor(0), BaseTime, 101, BaseTime, out _));
        // パスの大文字小文字は区別しない。
        Assert.True(cache.TryGetWaveform(@"c:\MUSIC\FILE0.WAV", BaseTime, 100, BaseTime, out _));
    }

    [Fact]
    public void FailureRetryDependsOnFileStateAndStoreClearsFailure()
    {
        var cache = new AudioThumbnailCache();
        cache.RecordFailure(PathFor(0), BaseTime, 100, "decode error");
        Assert.True(cache.IsFailureCurrent(PathFor(0), BaseTime, 100));
        Assert.False(cache.ShouldRetry(PathFor(0), BaseTime, 100));
        Assert.True(cache.TryGetCurrentError(PathFor(0), BaseTime, 100, out var error));
        Assert.Equal("decode error", error);

        // 更新日時またはサイズが変われば再試行する。
        Assert.False(cache.IsFailureCurrent(PathFor(0), BaseTime.AddSeconds(1), 100));
        Assert.True(cache.ShouldRetry(PathFor(0), BaseTime.AddSeconds(1), 100));
        Assert.True(cache.ShouldRetry(PathFor(0), BaseTime, 101));
        Assert.False(cache.TryGetCurrentError(PathFor(0), BaseTime, 101, out var staleError));
        Assert.Null(staleError);

        // 生成に成功して保存すると失敗記録は消える。
        cache.StoreWaveform(PathFor(0), BaseTime, 100, Peaks(0.5f), BaseTime);
        Assert.False(cache.IsFailureCurrent(PathFor(0), BaseTime, 100));
        Assert.Equal(0, cache.FailureCount);
    }

    [Fact]
    public void RefreshFileStateRemovesStaleCacheAndFailure()
    {
        var directory = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), "otoshelf-thumbnail-cache-" + Guid.NewGuid().ToString("N")));
        try
        {
            var filePath = Path.Combine(directory.FullName, "a.wav");
            File.WriteAllBytes(filePath, [1, 2, 3]);
            var source = new AudioSourceInfo { ResolvedPath = filePath, OriginalPath = filePath };
            var cache = new AudioThumbnailCache();
            cache.RefreshFileState(source, exists: true);
            Assert.True(cache.TryGetFileState(filePath, out var state));
            Assert.True(state.Exists);
            Assert.Equal(3, state.Length);

            cache.StoreWaveform(state.NormalizedPath, state.LastWriteUtc, state.Length, Peaks(0.5f), BaseTime);
            cache.RecordFailure(state.NormalizedPath, state.LastWriteUtc, state.Length, "decode error");
            // 保存で失敗が消えるため、失敗の陳腐化確認用に再度記録する。
            cache.RecordFailure(state.NormalizedPath, state.LastWriteUtc, state.Length, "decode error");
            Assert.Equal(1, cache.FailureCount);

            // サイズが変わると、状態の再取得で波形キャッシュと失敗記録が取り除かれる。
            File.WriteAllBytes(filePath, [1, 2, 3, 4]);
            cache.RefreshFileState(source, exists: true);
            Assert.True(cache.TryGetFileState(filePath, out var updated));
            Assert.Equal(4, updated.Length);
            Assert.False(cache.TryGetWaveform(updated.NormalizedPath, state.LastWriteUtc, state.Length, BaseTime, out _));
            Assert.Equal(0, cache.FailureCount);
            Assert.True(cache.ShouldRetry(updated.NormalizedPath, updated.LastWriteUtc, updated.Length));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void PitchContourCacheEvictsOldestAtCapacity256()
    {
        var cache = new AudioThumbnailCache();
        IReadOnlyList<PitchPoint> contour = [new PitchPoint(0.0, 440.0)];
        for (var i = 0; i < AudioThumbnailCache.PitchContourCapacity; i++)
            cache.StorePitchContour(PathFor(i), BaseTime, contour, BaseTime.AddSeconds(i));
        Assert.Equal(256, cache.PitchContourCount);

        cache.StorePitchContour(PathFor(256), BaseTime, contour, BaseTime.AddSeconds(256));
        Assert.Equal(256, cache.PitchContourCount);
        Assert.False(cache.TryGetPitchContour(PathFor(0), BaseTime, BaseTime.AddSeconds(300), out _));
        Assert.True(cache.TryGetPitchContour(PathFor(256), BaseTime, BaseTime.AddSeconds(300), out var found));
        Assert.Equal(440.0, found[0].FrequencyHz);

        // 更新日時が違えば一致しない。
        Assert.False(cache.TryGetPitchContour(PathFor(256), BaseTime.AddSeconds(1), BaseTime.AddSeconds(300), out _));
    }

    [Fact]
    public void RequestWaveformRunsCallbackOncePerPendingPath()
    {
        var cache = new AudioThumbnailCache();
        var started = new List<(long Generation, CancellationToken Token)>();
        Task Start(long generation, CancellationToken token)
        {
            started.Add((generation, token));
            return Task.CompletedTask;
        }

        cache.RequestWaveform(PathFor(0), BaseTime, 100, Start);
        cache.RequestWaveform(PathFor(0), BaseTime, 100, Start);
        Assert.Single(started);
        Assert.Equal(cache.Generation, started[0].Generation);

        // 世代が一致する完了で保留が消え、再要求できる。
        cache.CompletePending(PathFor(0), started[0].Generation + 1);
        cache.RequestWaveform(PathFor(0), BaseTime, 100, Start);
        Assert.Single(started);
        cache.CompletePending(PathFor(0), started[0].Generation);
        cache.RequestWaveform(PathFor(0), BaseTime, 100, Start);
        Assert.Equal(2, started.Count);

        // 世代を進めると保留が消え、古い世代の完了は新しい保留へ影響しない。
        var generationBefore = cache.Generation;
        cache.CancelGeneration();
        Assert.Equal(generationBefore + 1, cache.Generation);
        cache.RequestWaveform(PathFor(0), BaseTime, 100, Start);
        Assert.Equal(3, started.Count);
        cache.CompletePending(PathFor(0), generationBefore);
        cache.RequestWaveform(PathFor(0), BaseTime, 100, Start);
        Assert.Equal(3, started.Count);
    }

    [Fact]
    public void IndexKeyForUsesFileStateWhenAvailable()
    {
        var cache = new AudioThumbnailCache();
        Assert.Null(cache.IndexKeyFor(null));
        Assert.Null(cache.IndexKeyFor("  "));
        // 状態がない場合は解決済みパスそのものがキーになる。
        Assert.Equal(@"C:\music\a.wav", cache.IndexKeyFor(@"C:\music\a.wav"));

        var directory = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), "otoshelf-thumbnail-index-" + Guid.NewGuid().ToString("N")));
        try
        {
            var filePath = Path.Combine(directory.FullName, "a.wav");
            File.WriteAllBytes(filePath, [1]);
            var unnormalized = Path.Combine(directory.FullName, "..", Path.GetFileName(directory.FullName), "a.wav");
            var source = new AudioSourceInfo { ResolvedPath = unnormalized, OriginalPath = unnormalized };
            cache.RefreshFileState(source, exists: true);
            // 状態がある場合は正規化パスがキーになる。
            Assert.Equal(Path.GetFullPath(filePath), cache.IndexKeyFor(unnormalized));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
