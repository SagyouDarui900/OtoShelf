using System.Runtime.InteropServices;
using System.Threading;
using NAudio;
using NAudio.Wave;
using OtoShelf.Audio;

namespace OtoShelf;

/// <summary>
/// 音声再生（WaveOutEvent / WaveStream）のライフサイクル、シーク、終端監視を担う。
/// 再生位置の画面反映と、終端到達時の次曲判定はイベントで呼び出し側に返す。
/// </summary>
public sealed class AudioPlaybackController : IDisposable
{
    private readonly System.Windows.Forms.Timer playbackTimer = new() { Interval = 25 };
    // PlaybackStopped はNAudio側スレッドで発生し得るため、生成時の同期コンテキストへ戻して通知する。
    // 取得できない場合はタイマー側の判定で通知する。
    private readonly SynchronizationContext? uiContext = SynchronizationContext.Current;
    private readonly Func<string, WaveStream> openReader;
    private readonly Func<IWavePlayer> createPlayer;
    // エラー停止の原因は PlaybackStopped 発生スレッドで受け取り、UIスレッド側の終端通知で使う。
    private readonly object pendingErrorLock = new();
    private WaveStream? reader;
    private IWavePlayer? player;
    private EventHandler<StoppedEventArgs>? playerStoppedHandler;
    private Exception? pendingError;
    private int pendingErrorGeneration;
    private int playbackGeneration;
    private bool endSignaled;
    private bool disposed;

    public AudioPlaybackController()
        : this(AudioFileReaderFactory.Open, () => new WaveOutEvent())
    {
    }

    internal AudioPlaybackController(Func<string, WaveStream> openReader, Func<IWavePlayer> createPlayer)
    {
        this.openReader = openReader ?? throw new ArgumentNullException(nameof(openReader));
        this.createPlayer = createPlayer ?? throw new ArgumentNullException(nameof(createPlayer));
        playbackTimer.Tick += (_, _) => CheckPlayback();
    }

    /// <summary>再生位置（秒）が進んだときに発生する。</summary>
    public event Action<double>? PositionChanged;

    /// <summary>再生が終端（停止位置またはファイル終端）に達したときに発生する。</summary>
    public event Action? PlaybackEnded;

    /// <summary>デバイスエラー等で再生が異常停止したときに発生する。引数は停止の原因である。</summary>
    public event Action<Exception>? PlaybackFailed;

    /// <summary>
    /// 再生開始・停止・シークで発生し得る、再生エラーとして表示すべき例外かどうか。
    /// ObjectDisposedException は InvalidOperationException の派生として含まれる。
    /// </summary>
    internal static bool IsPlaybackException(Exception exception) =>
        exception is IOException
            or UnauthorizedAccessException
            or NotSupportedException
            or ArgumentException
            or ObjectDisposedException
            or InvalidOperationException
            or COMException
            or MmException
            // 破損 WAV の WaveFileReader は FormatException を投げる。再生エラー表示にする。
            or FormatException;

    public bool IsPlaying => player is not null;

    /// <summary>Audio List から再生中の音源パス。範囲再生中は null。</summary>
    public string? ListPlaybackPath { get; private set; }

    public double? CurrentPositionSeconds
    {
        get
        {
            if (reader is null)
                return null;

            try
            {
                return reader.CurrentTime.TotalSeconds;
            }
            catch (Exception ex) when (IsPlaybackException(ex))
            {
                // 画面反映用の読み取り失敗で未処理例外にしない。終端判定はタイマー側が行う。
                AppLog.Write(AppLogCategories.PlaybackPosition, ex);
                return null;
            }
        }
    }

    public void PlayRange(string sourcePath, double startSeconds, double endSeconds)
    {
        Stop();
        var safeStart = double.IsFinite(startSeconds) && startSeconds > 0 ? startSeconds : 0.0;
        var safeEnd = double.IsFinite(endSeconds) && endSeconds > safeStart ? endSeconds : safeStart;
        reader = openReader(sourcePath);
        try
        {
            reader.CurrentTime = TimeSpan.FromSeconds(Math.Min(safeStart, Math.Max(0.0, reader.TotalTime.TotalSeconds)));
            StartPlayer(ComputeEndPosition(safeEnd));
        }
        catch
        {
            // Open 後の失敗で reader/player を残すと、無音のまま再生中状態が残る。
            Stop();
            throw;
        }
    }

    /// <summary>Audio List の音源を再生し、実際に開始した位置（秒）を返す。</summary>
    public double PlayListSource(string sourcePath, double startSeconds)
    {
        Stop();
        reader = openReader(sourcePath);
        try
        {
            var duration = Math.Max(0.01, reader.TotalTime.TotalSeconds);
            var safeStart = double.IsFinite(startSeconds) ? startSeconds : 0.0;
            var clampedStart = Math.Clamp(safeStart, 0.0, Math.Max(0.0, duration - 0.02));
            if (clampedStart > 0)
                reader.CurrentTime = TimeSpan.FromSeconds(clampedStart);
            ListPlaybackPath = sourcePath;
            StartPlayer(reader.Length);
            return clampedStart;
        }
        catch
        {
            Stop();
            throw;
        }
    }

    /// <summary>
    /// 終了位置でストリームを打ち切るプロバイダを挟んで再生を開始する。
    /// 音声は終了位置を超えて供給されないため、UIタイマーの遅れによる超過再生が起きない。
    /// </summary>
    private void StartPlayer(long endPosition)
    {
        var generation = ++playbackGeneration;
        endSignaled = false;
        lock (pendingErrorLock)
        {
            pendingError = null;
            pendingErrorGeneration = generation;
        }
        player = createPlayer();
        playerStoppedHandler = (_, args) => OnPlayerStopped(generation, args.Exception);
        player.PlaybackStopped += playerStoppedHandler;
        player.Init(new EndLimitedWaveProvider(reader!, endPosition));
        player.Play();
        playbackTimer.Start();
    }

    private long ComputeEndPosition(double endSeconds)
    {
        var format = reader!.WaveFormat;
        var blockAlign = Math.Max(1, format.BlockAlign);
        var startPosition = Math.Min(reader.Position, reader.Length);
        if (!double.IsFinite(endSeconds) || endSeconds <= 0)
            return startPosition;

        var rawEndPosition = endSeconds * format.AverageBytesPerSecond;
        if (rawEndPosition >= reader.Length)
            return reader.Length;

        var endPosition = (long)rawEndPosition;
        endPosition -= endPosition % blockAlign;
        return Math.Clamp(endPosition, startPosition, reader.Length);
    }

    private void OnPlayerStopped(int generation, Exception? error)
    {
        // エラー停止の原因を保持する。通知の投稿が遅れた場合はタイマー経路がこの原因を使う。
        if (error is not null)
        {
            lock (pendingErrorLock)
            {
                pendingError = error;
                pendingErrorGeneration = generation;
            }
        }

        if (uiContext is null || disposed)
            return;

        try
        {
            uiContext.Post(_ => SignalEnd(generation), null);
        }
        catch (InvalidOperationException ex)
        {
            AppLog.Write(AppLogCategories.PlaybackStopPost, ex);
        }
    }

    private void SignalEnd(int generation)
    {
        // 停止・再開をまたいだ古い通知と、タイマー経路との二重通知を防ぐ。
        if (generation != playbackGeneration || endSignaled || reader is null)
            return;

        endSignaled = true;
        Exception? error;
        lock (pendingErrorLock)
        {
            error = pendingErrorGeneration == generation ? pendingError : null;
            pendingError = null;
        }

        // デバイスエラー停止は通常終端と区別する。エラー時はループ・連続再生へ進ませない。
        // 購読側ハンドラが例外を投げても、player の解放は finally で行う（C S-5）。
        try
        {
            if (error is not null)
                PlaybackFailed?.Invoke(error);
            else
                PlaybackEnded?.Invoke();
        }
        finally
        {
            ReleasePlayerAfterEnd(generation);
        }
    }

    /// <summary>
    /// 自然停止の通知後に player を解放し、IsPlaying を速やかに false にする。
    /// reader は残す（Stop() での解放と、終端通知のガードのため）。
    /// イベント処理でループ再開された場合（endSignaled が false に戻っている）や、
    /// 停止・再開で世代が進んだ場合は解放しない。再開には player が要るためである。
    /// 呼び出し側が Stop() を呼んだ場合は player は既に null で何もしないため、
    /// Stop() との二重解放にはならない。
    /// </summary>
    private void ReleasePlayerAfterEnd(int generation)
    {
        if (!endSignaled || generation != playbackGeneration)
            return;

        var oldPlayer = player;
        var oldStoppedHandler = playerStoppedHandler;
        player = null;
        playerStoppedHandler = null;
        if (oldPlayer is not null && oldStoppedHandler is not null)
            oldPlayer.PlaybackStopped -= oldStoppedHandler;

        try
        {
            oldPlayer?.Stop();
        }
        catch (Exception ex) when (IsPlaybackException(ex))
        {
            AppLog.Write(AppLogCategories.PlaybackStop, ex);
        }
        try
        {
            oldPlayer?.Dispose();
        }
        catch (Exception ex) when (IsPlaybackException(ex))
        {
            AppLog.Write(AppLogCategories.PlaybackStop, ex);
        }
    }

    /// <summary>再生中の例外をエラー停止として通知する（タイマーの位置読み取り失敗等）。</summary>
    private void SignalPlaybackError(int generation, Exception error)
    {
        if (generation != playbackGeneration || endSignaled || reader is null)
            return;

        endSignaled = true;

        // 購読側ハンドラが例外を投げても、player の解放は finally で行う（SignalEnd の C S-5 と同じ形）。
        try
        {
            PlaybackFailed?.Invoke(error);
        }
        finally
        {
            ReleasePlayerAfterEnd(generation);
        }
    }

    /// <summary>
    /// 指定音源を Audio List 再生中の場合に再生位置を移動し、移動後の位置を返す。
    /// 再生中でない場合は false を返す。
    /// </summary>
    public bool TrySeekListSource(string sourcePath, double targetSeconds, out double clampedSeconds)
    {
        clampedSeconds = 0;
        if (ListPlaybackPath is null || reader is null || player is null
            || !AudioPaths.Same(ListPlaybackPath, sourcePath))
        {
            return false;
        }

        try
        {
            var safeTarget = double.IsFinite(targetSeconds) ? targetSeconds : 0.0;
            clampedSeconds = Math.Clamp(safeTarget, 0.0, Math.Max(0.0, reader.TotalTime.TotalSeconds - 0.02));
            reader.CurrentTime = TimeSpan.FromSeconds(clampedSeconds);
        }
        catch (Exception ex) when (IsPlaybackException(ex))
        {
            // MediaFoundation のシーク失敗等で未処理例外にしない。解放して呼び出し側で表示する。
            Stop();
            throw;
        }

        endSignaled = false;
        return true;
    }

    /// <summary>Audio List 再生を先頭から再開する（ループ再生用）。</summary>
    public void RestartListPlayback()
    {
        if (reader is null)
            return;

        try
        {
            // 先頭へ戻すと打ち切りプロバイダが再び供給するため、ループ再生は従来どおり継続する。
            endSignaled = false;
            reader.Position = 0;
            if (player?.PlaybackState != PlaybackState.Playing)
                player?.Play();
        }
        catch (Exception ex) when (IsPlaybackException(ex))
        {
            Stop();
            throw;
        }
    }

    public void Stop()
    {
        playbackGeneration++;
        playbackTimer.Stop();
        ListPlaybackPath = null;
        lock (pendingErrorLock)
            pendingError = null;

        var oldPlayer = player;
        var oldStoppedHandler = playerStoppedHandler;
        player = null;
        playerStoppedHandler = null;
        var oldReader = reader;
        reader = null;

        if (oldPlayer is not null && oldStoppedHandler is not null)
            oldPlayer.PlaybackStopped -= oldStoppedHandler;

        // 停止・解放の失敗で、呼び出し側が処理中の例外を上書きしない。
        try
        {
            oldPlayer?.Stop();
        }
        catch (Exception ex) when (IsPlaybackException(ex))
        {
            AppLog.Write(AppLogCategories.PlaybackStop, ex);
        }
        try
        {
            oldPlayer?.Dispose();
        }
        catch (Exception ex) when (IsPlaybackException(ex))
        {
            AppLog.Write(AppLogCategories.PlaybackStop, ex);
        }
        try
        {
            oldReader?.Dispose();
        }
        catch (Exception ex) when (IsPlaybackException(ex))
        {
            AppLog.Write(AppLogCategories.PlaybackStop, ex);
        }
    }

    internal void CheckPlayback()
    {
        if (reader is null)
            return;

        // 終端通知済みの場合は player が既に解放されており、位置の反映は要らない。
        if (endSignaled)
            return;

        double currentSeconds;
        bool stopped;
        try
        {
            currentSeconds = reader.CurrentTime.TotalSeconds;
            stopped = player?.PlaybackState == PlaybackState.Stopped;
        }
        catch (Exception ex) when (IsPlaybackException(ex))
        {
            // 位置読み取りの失敗はエラー停止として扱い、タイマー経路で未処理例外にしない。
            SignalPlaybackError(playbackGeneration, ex);
            return;
        }

        // 終了位置での打ち切りはプロバイダ側が行うため、ここでは再生が実際に止まったことを終了とみなす。
        // 読み取り位置（バッファ先読み分を含む）だけで判定すると、末尾の音声を切り落とす場合がある。
        // 位置で条件付けると、位置0のまま停止した場合に再生中状態が残るため、停止状態だけで判定する。
        if (stopped)
            SignalEnd(playbackGeneration);
        else
            PositionChanged?.Invoke(currentSeconds);
    }

    public void Dispose()
    {
        if (disposed)
            return;

        disposed = true;
        Stop();
        playbackTimer.Dispose();
    }

    /// <summary>
    /// 終了バイト位置を超えて音声を供給しないプロバイダ。
    /// 残量は読み取りのたびにストリーム位置から計算するため、
    /// シークや先頭への巻き戻し（ループ再生）にもそのまま追従する。
    /// バイト列自体は変換せず、フレーム境界で打ち切る。
    /// </summary>
    private sealed class EndLimitedWaveProvider : IWaveProvider
    {
        private readonly WaveStream source;
        private readonly long endPosition;

        public EndLimitedWaveProvider(WaveStream source, long endPosition)
        {
            this.source = source;
            this.endPosition = endPosition;
        }

        public WaveFormat WaveFormat => source.WaveFormat;

        public int Read(byte[] buffer, int offset, int count)
        {
            var remaining = endPosition - source.Position;
            if (remaining <= 0)
                return 0;

            var blockAlign = Math.Max(1, WaveFormat.BlockAlign);
            var alignedRemaining = remaining - remaining % blockAlign;
            if (alignedRemaining <= 0)
                return 0;

            if (count > alignedRemaining)
                count = (int)alignedRemaining;
            return source.Read(buffer, offset, count);
        }
    }
}
