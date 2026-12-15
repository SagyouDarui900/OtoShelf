using System.Threading;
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
    private WaveStream? reader;
    private WaveOutEvent? player;
    private double stopAt = double.NaN;
    private int playbackGeneration;
    private bool endSignaled;
    private bool disposed;

    public AudioPlaybackController()
    {
        playbackTimer.Tick += (_, _) => CheckPlayback();
    }

    /// <summary>再生位置（秒）が進んだときに発生する。</summary>
    public event Action<double>? PositionChanged;

    /// <summary>再生が終端（停止位置またはファイル終端）に達したときに発生する。</summary>
    public event Action? PlaybackEnded;

    public bool IsPlaying => player is not null;

    /// <summary>Audio List から再生中の音源パス。範囲再生中は null。</summary>
    public string? ListPlaybackPath { get; private set; }

    public double? CurrentPositionSeconds => reader?.CurrentTime.TotalSeconds;

    public void PlayRange(string sourcePath, double startSeconds, double endSeconds)
    {
        Stop();
        reader = AudioFileReaderFactory.Open(sourcePath);
        reader.CurrentTime = TimeSpan.FromSeconds(startSeconds);
        stopAt = endSeconds;
        StartPlayer(ComputeEndPosition(endSeconds));
    }

    /// <summary>Audio List の音源を再生し、実際に開始した位置（秒）を返す。</summary>
    public double PlayListSource(string sourcePath, double startSeconds)
    {
        Stop();
        reader = AudioFileReaderFactory.Open(sourcePath);
        var duration = Math.Max(0.01, reader.TotalTime.TotalSeconds);
        var clampedStart = Math.Clamp(startSeconds, 0.0, Math.Max(0.0, duration - 0.02));
        if (clampedStart > 0)
            reader.CurrentTime = TimeSpan.FromSeconds(clampedStart);
        stopAt = duration;
        ListPlaybackPath = sourcePath;
        StartPlayer(reader.Length);
        return clampedStart;
    }

    /// <summary>
    /// 終了位置でストリームを打ち切るプロバイダを挟んで再生を開始する。
    /// 音声は終了位置を超えて供給されないため、UIタイマーの遅れによる超過再生が起きない。
    /// </summary>
    private void StartPlayer(long endPosition)
    {
        var generation = ++playbackGeneration;
        endSignaled = false;
        player = new WaveOutEvent();
        player.PlaybackStopped += (_, _) => OnPlayerStopped(generation);
        player.Init(new EndLimitedWaveProvider(reader!, endPosition));
        player.Play();
        playbackTimer.Start();
    }

    private long ComputeEndPosition(double endSeconds)
    {
        var format = reader!.WaveFormat;
        var blockAlign = Math.Max(1, format.BlockAlign);
        var endPosition = (long)(endSeconds * format.AverageBytesPerSecond);
        endPosition -= endPosition % blockAlign;
        var startPosition = Math.Min(reader.Position, reader.Length);
        return Math.Clamp(endPosition, startPosition, reader.Length);
    }

    private void OnPlayerStopped(int generation)
    {
        if (uiContext is null)
            return;

        uiContext.Post(_ => SignalEnd(generation), null);
    }

    private void SignalEnd(int generation)
    {
        // 停止・再開をまたいだ古い通知と、タイマー経路との二重通知を防ぐ。
        if (generation != playbackGeneration || endSignaled || reader is null)
            return;

        endSignaled = true;
        PlaybackEnded?.Invoke();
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

        clampedSeconds = Math.Clamp(targetSeconds, 0.0, Math.Max(0.0, reader.TotalTime.TotalSeconds - 0.02));
        reader.CurrentTime = TimeSpan.FromSeconds(clampedSeconds);
        endSignaled = false;
        return true;
    }

    /// <summary>Audio List 再生を先頭から再開する（ループ再生用）。</summary>
    public void RestartListPlayback()
    {
        if (reader is null)
            return;

        // 先頭へ戻すと打ち切りプロバイダが再び供給するため、ループ再生は従来どおり継続する。
        endSignaled = false;
        reader.Position = 0;
        if (player?.PlaybackState != PlaybackState.Playing)
            player?.Play();
    }

    public void Stop()
    {
        playbackGeneration++;
        playbackTimer.Stop();
        stopAt = double.NaN;
        ListPlaybackPath = null;
        player?.Stop();
        player?.Dispose();
        player = null;
        reader?.Dispose();
        reader = null;
    }

    private void CheckPlayback()
    {
        if (reader is null)
            return;

        var currentSeconds = reader.CurrentTime.TotalSeconds;
        // 終了位置での打ち切りはプロバイダ側が行うため、ここでは再生が実際に止まったことを終了とみなす。
        // 読み取り位置（バッファ先読み分を含む）だけで判定すると、末尾の音声を切り落とす場合がある。
        var reachedEnd = player?.PlaybackState == PlaybackState.Stopped
            && (currentSeconds > 0 || currentSeconds >= stopAt);
        if (reachedEnd)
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
