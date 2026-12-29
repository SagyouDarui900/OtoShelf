namespace OtoShelf.Audio;

/// <summary>背景処理の実行レーン。Interactive はユーザー操作直結の処理、Background は裏側の処理に使う。</summary>
public enum BackgroundWorkLane
{
    /// <summary>ユーザー操作直結: 音声読込・ピッチ推定・再生準備など。</summary>
    Interactive,

    /// <summary>裏側の処理: サムネイル生成・フォルダースキャンなど。</summary>
    Background,
}

/// <summary>
/// 重い背景処理（F0輪郭、ピッチ推定、サムネイル生成、クリップ生成、音声読込、
/// フォルダースキャン）の共通実行口。レーンごとに同時実行数を制限し、実行スレッドの
/// 優先度を BelowNormal に下げて、REAPER等の他アプリとの競合を抑える。
/// キャンセルの意味論は呼び出し側のトークンをそのまま作業へ渡すことで維持する。
/// </summary>
public static class BackgroundWork
{
    /// <summary>Interactive レーンの同時実行上限。ユーザー操作は通常1件ずつだが、音声読込とピッチ推定のように別操作が重なる場合に2件目を待たせないため2とする。</summary>
    public const int MaxInteractiveConcurrent = 2;

    /// <summary>Background レーンの同時実行上限。裏側の処理はサムネイル生成とフォルダースキャンの2系統のため、1系統がもう1系統を塞がないよう2とする。</summary>
    public const int MaxBackgroundConcurrent = 2;

    /// <summary>両レーン合計の同時実行上限（参考値）。既存の呼び出し・テストとの互換のため残す。</summary>
    public const int MaxConcurrent = MaxInteractiveConcurrent + MaxBackgroundConcurrent;

    private static readonly SemaphoreSlim InteractiveGate = new(MaxInteractiveConcurrent, MaxInteractiveConcurrent);
    private static readonly SemaphoreSlim BackgroundGate = new(MaxBackgroundConcurrent, MaxBackgroundConcurrent);

    private static SemaphoreSlim GateFor(BackgroundWorkLane lane) =>
        lane == BackgroundWorkLane.Background ? BackgroundGate : InteractiveGate;

    /// <summary>
    /// 同期作業を背景で実行する。作業はレーンの同時実行上限と優先度低下の下で実行される。
    /// 作業がトークンを確認して投げた <see cref="OperationCanceledException"/> は
    /// そのまま呼び出し側へ伝わる。レーンを省略した場合は Interactive になる。
    /// </summary>
    public static async Task<T> RunAsync<T>(Func<CancellationToken, T> work, CancellationToken cancellationToken = default, BackgroundWorkLane lane = BackgroundWorkLane.Interactive)
    {
        ArgumentNullException.ThrowIfNull(work);

        var gate = GateFor(lane);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await Task.Run(() => RunWithLoweredPriority(work, cancellationToken), cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>結果のない同期作業を背景で実行する。レーンを省略した場合は Interactive になる。</summary>
    public static async Task RunAsync(Action<CancellationToken> work, CancellationToken cancellationToken = default, BackgroundWorkLane lane = BackgroundWorkLane.Interactive)
    {
        ArgumentNullException.ThrowIfNull(work);

        var gate = GateFor(lane);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await Task.Run(() => RunWithLoweredPriority(work, cancellationToken), cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>F0輪郭推定を背景で実行する（呼び出し側の付け替え用ラッパー）。Interactive レーンで実行する。</summary>
    public static Task<IReadOnlyList<PitchPoint>> RunPitchContourAsync(WaveFile wave, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(wave);
        return RunAsync(token => PitchEstimator.EstimatePitchContour(wave, token), cancellationToken);
    }

    /// <summary>単区間の音程推定を背景で実行する（呼び出し側の付け替え用ラッパー）。Interactive レーンで実行する。</summary>
    public static Task<double?> RunPitchEstimateAsync(WaveFile wave, double startSeconds, double endSeconds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(wave);
        return RunAsync(token => PitchEstimator.EstimatePitchHz(wave, startSeconds, endSeconds, token), cancellationToken);
    }

    /// <summary>波形サムネイル生成を背景で実行する（呼び出し側の付け替え用ラッパー）。既定で Background レーンで実行する。</summary>
    public static Task<WaveformPeak[]> RunThumbnailAsync(string path, int binCount = 128, CancellationToken cancellationToken = default, BackgroundWorkLane lane = BackgroundWorkLane.Background) =>
        RunAsync(token => AudioWaveformThumbnail.Load(path, binCount, token), cancellationToken, lane);

    /// <summary>音声読込を背景で実行し、キャンセルでデコード自体を止める。Interactive レーンで実行する。</summary>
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
