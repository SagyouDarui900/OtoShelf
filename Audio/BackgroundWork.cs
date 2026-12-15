namespace OtoShelf.Audio;

/// <summary>
/// 重い背景処理（F0輪郭、ピッチ推定、サムネイル生成、クリップ生成、音声読込、
/// フォルダースキャン）の共通実行口。全体の同時実行数を制限し、実行スレッドの
/// 優先度を BelowNormal に下げて、REAPER等の他アプリとの競合を抑える。
/// キャンセルの意味論は呼び出し側のトークンをそのまま作業へ渡すことで維持する。
/// </summary>
public static class BackgroundWork
{
    /// <summary>背景処理全体の同時実行上限。</summary>
    public const int MaxConcurrent = 3;

    private static readonly SemaphoreSlim Gate = new(MaxConcurrent, MaxConcurrent);

    /// <summary>
    /// 同期作業を背景で実行する。作業は同時実行上限と優先度低下の下で実行される。
    /// 作業がトークンを確認して投げた <see cref="OperationCanceledException"/> は
    /// そのまま呼び出し側へ伝わる。
    /// </summary>
    public static async Task<T> RunAsync<T>(Func<CancellationToken, T> work, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);

        await Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await Task.Run(() => RunWithLoweredPriority(work, cancellationToken), cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>結果のない同期作業を背景で実行する。</summary>
    public static async Task RunAsync(Action<CancellationToken> work, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);

        await Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await Task.Run(() => RunWithLoweredPriority(work, cancellationToken), cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>F0輪郭推定を背景で実行する（呼び出し側の付け替え用ラッパー）。</summary>
    public static Task<IReadOnlyList<PitchPoint>> RunPitchContourAsync(WaveFile wave, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(wave);
        return RunAsync(token => PitchEstimator.EstimatePitchContour(wave, token), cancellationToken);
    }

    /// <summary>単区間の音程推定を背景で実行する（呼び出し側の付け替え用ラッパー）。</summary>
    public static Task<double?> RunPitchEstimateAsync(WaveFile wave, double startSeconds, double endSeconds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(wave);
        return RunAsync(_ => PitchEstimator.EstimatePitchHz(wave, startSeconds, endSeconds), cancellationToken);
    }

    /// <summary>波形サムネイル生成を背景で実行する（呼び出し側の付け替え用ラッパー）。</summary>
    public static Task<WaveformPeak[]> RunThumbnailAsync(string path, int binCount = 128, CancellationToken cancellationToken = default) =>
        RunAsync(token => AudioWaveformThumbnail.Load(path, binCount, token), cancellationToken);

    /// <summary>音声読込を背景で実行し、キャンセルでデコード自体を止める。</summary>
    public static Task<WaveFile> RunWaveLoadAsync(string path, CancellationToken cancellationToken = default) =>
        RunAsync(token => WaveFile.Load(path, token), cancellationToken);

    private static T RunWithLoweredPriority<T>(Func<CancellationToken, T> work, CancellationToken cancellationToken)
    {
        var previousPriority = Thread.CurrentThread.Priority;
        Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
        try
        {
            return work(cancellationToken);
        }
        finally
        {
            // スレッドプールのスレッドは再利用されるため、優先度を元に戻す。
            Thread.CurrentThread.Priority = previousPriority;
        }
    }

    private static void RunWithLoweredPriority(Action<CancellationToken> work, CancellationToken cancellationToken)
    {
        var previousPriority = Thread.CurrentThread.Priority;
        Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
        try
        {
            work(cancellationToken);
        }
        finally
        {
            Thread.CurrentThread.Priority = previousPriority;
        }
    }
}
