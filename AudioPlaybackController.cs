using NAudio.Wave;
using OnsoDb.Audio;

namespace OnsoDb;

/// <summary>
/// 音声再生（WaveOutEvent / WaveStream）のライフサイクル、シーク、終端監視を担う。
/// 再生位置の画面反映と、終端到達時の次曲判定はイベントで呼び出し側に返す。
/// </summary>
public sealed class AudioPlaybackController : IDisposable
{
    private readonly System.Windows.Forms.Timer playbackTimer = new() { Interval = 25 };
    private WaveStream? reader;
    private WaveOutEvent? player;
    private double stopAt = double.NaN;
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
        player = new WaveOutEvent();
        player.Init(reader);
        player.Play();
        playbackTimer.Start();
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
        player = new WaveOutEvent();
        player.Init(reader);
        player.Play();
        playbackTimer.Start();
        return clampedStart;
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
        return true;
    }

    /// <summary>Audio List 再生を先頭から再開する（ループ再生用）。</summary>
    public void RestartListPlayback()
    {
        if (reader is null)
            return;

        reader.Position = 0;
        if (player?.PlaybackState != PlaybackState.Playing)
            player?.Play();
    }

    public void Stop()
    {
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
        var reachedEnd = currentSeconds >= stopAt
            || (reader.Length > 0 && reader.Position >= reader.Length)
            || (ListPlaybackPath is not null
                && player?.PlaybackState == PlaybackState.Stopped
                && currentSeconds > 0);
        if (reachedEnd)
            PlaybackEnded?.Invoke();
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
}
