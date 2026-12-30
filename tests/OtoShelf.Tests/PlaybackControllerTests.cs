using System.Runtime.InteropServices;
using NAudio;
using NAudio.Wave;
using OtoShelf.Audio;

namespace OtoShelf.Tests;

/// <summary>
/// 再生の例外時解放とエラー停止の区別（2-2）、シーク・ループ再開の例外処理（1-2）のテスト。
/// 期待値は手計算である。偽リーダーは8000Hz・16bit・モノラル（1秒=16000バイト、8000フレーム）である。
/// </summary>
public sealed class PlaybackControllerTests
{
    private const string SourcePath = @"C:\audio\song.wav";

    /// <summary>投稿をその場で実行する同期コンテキスト。PlaybackStopped の通知を即時に届ける。</summary>
    private sealed class InlineSynchronizationContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) => d(state);
        public override void Send(SendOrPostCallback d, object? state) => d(state);
    }

    /// <summary>投稿を保留し、PumpAll が呼ばれるまで実行しない同期コンテキスト。</summary>
    private sealed class HoldingSynchronizationContext : SynchronizationContext
    {
        private readonly Queue<(SendOrPostCallback Callback, object? State)> queue = new();

        public override void Post(SendOrPostCallback d, object? state)
        {
            lock (queue)
                queue.Enqueue((d, state));
        }

        public override void Send(SendOrPostCallback d, object? state) => d(state);

        public void PumpAll()
        {
            while (true)
            {
                (SendOrPostCallback Callback, object? State) item;
                lock (queue)
                {
                    if (queue.Count == 0)
                        return;
                    item = queue.Dequeue();
                }
                item.Callback(item.State);
            }
        }
    }

    private sealed class FakeWaveStream : WaveStream
    {
        private readonly byte[] data;
        private long position;

        public FakeWaveStream(int frames = 8000)
        {
            data = new byte[frames * 2];
        }

        public Exception? ThrowOnPositionGet { get; set; }
        public Exception? ThrowOnPositionSet { get; set; }
        public bool Disposed { get; private set; }

        public override WaveFormat WaveFormat { get; } = new(8000, 16, 1);

        public override long Length => data.Length;

        public override long Position
        {
            get => ThrowOnPositionGet is null ? position : throw ThrowOnPositionGet;
            set
            {
                if (ThrowOnPositionSet is not null)
                    throw ThrowOnPositionSet;
                position = Math.Clamp(value, 0, data.Length);
            }
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var available = (int)Math.Min(count, data.Length - position);
            if (available <= 0)
                return 0;
            Array.Copy(data, position, buffer, offset, available);
            position += available;
            return available;
        }

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }
    }

    private sealed class FakeWavePlayer : IWavePlayer
    {
        public PlaybackState PlaybackState { get; private set; } = PlaybackState.Stopped;
        public WaveFormat OutputWaveFormat { get; } = new(8000, 16, 1);
        public float Volume { get; set; } = 1f;
        public Exception? ThrowOnInit { get; set; }
        public Exception? ThrowOnPlay { get; set; }
        public int PlayCount { get; private set; }
        public bool Disposed { get; private set; }

        public event EventHandler<StoppedEventArgs>? PlaybackStopped;

        public void Init(IWaveProvider waveProvider)
        {
            if (ThrowOnInit is not null)
                throw ThrowOnInit;
        }

        public void Play()
        {
            if (ThrowOnPlay is not null)
                throw ThrowOnPlay;
            PlayCount++;
            PlaybackState = PlaybackState.Playing;
        }

        public void Pause() => PlaybackState = PlaybackState.Paused;

        public void Stop() => PlaybackState = PlaybackState.Stopped;

        public void Dispose() => Disposed = true;

        /// <summary>PlaybackStopped 通知付きで停止する（通常終端は exception なし）。</summary>
        public void RaiseStopped(Exception? exception = null)
        {
            PlaybackState = PlaybackState.Stopped;
            PlaybackStopped?.Invoke(this, new StoppedEventArgs(exception));
        }

        /// <summary>通知なしで停止状態だけにする（通知が届かない場合の再現）。</summary>
        public void StopWithoutNotification() => PlaybackState = PlaybackState.Stopped;
    }

    private sealed class Harness : IDisposable
    {
        private readonly SynchronizationContext? previousContext;

        public Harness(SynchronizationContext context)
        {
            previousContext = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(context);
            Controller = new AudioPlaybackController(_ => Reader, () => Player);
            Controller.PlaybackEnded += () => EndedCount++;
            Controller.PlaybackFailed += ex =>
            {
                FailedCount++;
                LastFailure = ex;
            };
            Controller.PositionChanged += _ => PositionChangedCount++;
        }

        public FakeWaveStream Reader { get; } = new();
        public FakeWavePlayer Player { get; } = new();
        public AudioPlaybackController Controller { get; }
        public int EndedCount { get; private set; }
        public int FailedCount { get; private set; }
        public int PositionChangedCount { get; private set; }
        public Exception? LastFailure { get; private set; }

        public void Dispose()
        {
            Controller.Dispose();
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }
    }

    // ---------- 2-2: Open 後の失敗で解放する ----------

    [Fact]
    public void PlayRangeReleasesReaderWhenInitialSeekFails()
    {
        using var harness = new Harness(new InlineSynchronizationContext());
        harness.Reader.ThrowOnPositionSet = new COMException("seek failed");

        Assert.Throws<COMException>(() => harness.Controller.PlayRange(SourcePath, 0.5, 1.0));

        Assert.True(harness.Reader.Disposed);
        Assert.False(harness.Controller.IsPlaying);
        Assert.Null(harness.Controller.ListPlaybackPath);
        Assert.Equal(0, harness.Player.PlayCount);
    }

    [Fact]
    public void PlayListSourceReleasesReaderAndPlayerWhenInitFails()
    {
        using var harness = new Harness(new InlineSynchronizationContext());
        harness.Player.ThrowOnInit = new MmException(MmResult.NoDriver, "waveOutOpen");

        Assert.Throws<MmException>(() => harness.Controller.PlayListSource(SourcePath, 0));

        Assert.True(harness.Reader.Disposed);
        Assert.True(harness.Player.Disposed);
        Assert.False(harness.Controller.IsPlaying);
        Assert.Null(harness.Controller.ListPlaybackPath);
    }

    [Fact]
    public void PlayListSourceReleasesReaderAndPlayerWhenPlayFails()
    {
        using var harness = new Harness(new InlineSynchronizationContext());
        harness.Player.ThrowOnPlay = new COMException("play failed");

        Assert.Throws<COMException>(() => harness.Controller.PlayListSource(SourcePath, 0));

        Assert.True(harness.Reader.Disposed);
        Assert.True(harness.Player.Disposed);
        Assert.False(harness.Controller.IsPlaying);
        Assert.Null(harness.Controller.ListPlaybackPath);
    }

    [Fact]
    public void PlayListSourceCanStartAgainAfterFailure()
    {
        var previousContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new InlineSynchronizationContext());
        try
        {
            var readers = new List<FakeWaveStream>();
            var players = new List<FakeWavePlayer>();
            using var controller = new AudioPlaybackController(
                _ =>
                {
                    var reader = new FakeWaveStream();
                    readers.Add(reader);
                    return reader;
                },
                () =>
                {
                    var player = new FakeWavePlayer();
                    if (players.Count == 0)
                        player.ThrowOnInit = new MmException(MmResult.NoDriver, "waveOutOpen");
                    players.Add(player);
                    return player;
                });

            Assert.Throws<MmException>(() => controller.PlayListSource(SourcePath, 0));
            Assert.False(controller.IsPlaying);

            var startedAt = controller.PlayListSource(SourcePath, 0.25);

            Assert.Equal(0.25, startedAt);
            Assert.True(controller.IsPlaying);
            Assert.Equal(SourcePath, controller.ListPlaybackPath);
            Assert.True(readers[0].Disposed);
            Assert.True(players[0].Disposed);
            Assert.False(readers[1].Disposed);
            Assert.Equal(1, players[1].PlayCount);
            // 開始位置0.25秒は 0.25×16000=4000バイトである。
            Assert.Equal(4000, readers[1].Position);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }
    }

    // ---------- 2-2: 終端判定とエラー停止の区別 ----------

    [Fact]
    public void NormalStopRaisesPlaybackEndedOnce()
    {
        using var harness = new Harness(new InlineSynchronizationContext());
        harness.Controller.PlayListSource(SourcePath, 0);

        harness.Player.RaiseStopped();
        harness.Player.RaiseStopped();
        harness.Controller.CheckPlayback();

        Assert.Equal(1, harness.EndedCount);
        Assert.Equal(0, harness.FailedCount);
    }

    [Fact]
    public void NaturalStopClearsIsPlayingWithoutWaitingForTimer()
    {
        using var harness = new Harness(new InlineSynchronizationContext());
        harness.Controller.PlayListSource(SourcePath, 0);

        Assert.True(harness.Controller.IsPlaying);

        harness.Player.RaiseStopped();

        // C-R11: 自然停止の通知時点で player が解放され、IsPlaying は false になる。
        // 25ms タイマーの CheckPlayback を待たない。
        Assert.False(harness.Controller.IsPlaying);
        Assert.Equal(1, harness.EndedCount);

        // タイマー処理が遅れて来ても二重に発火しない。
        harness.Controller.CheckPlayback();
        Assert.Equal(1, harness.EndedCount);
        Assert.False(harness.Controller.IsPlaying);
    }

    [Fact]
    public void ErrorStopRaisesPlaybackFailedInsteadOfEnded()
    {
        using var harness = new Harness(new InlineSynchronizationContext());
        harness.Controller.PlayListSource(SourcePath, 0);
        var deviceError = new MmException(MmResult.NoDriver, "waveOutWrite");

        harness.Player.RaiseStopped(deviceError);
        harness.Controller.CheckPlayback();

        Assert.Equal(1, harness.FailedCount);
        Assert.Same(deviceError, harness.LastFailure);
        Assert.Equal(0, harness.EndedCount);
    }

    [Fact]
    public void CheckPlaybackTreatsStoppedAtPositionZeroAsEnd()
    {
        using var harness = new Harness(new InlineSynchronizationContext());
        // 開始位置0、長さ1.0秒（8000フレーム）。位置0のまま通知なしで停止する。
        harness.Controller.PlayListSource(SourcePath, 0);
        harness.Player.StopWithoutNotification();

        harness.Controller.CheckPlayback();

        Assert.Equal(1, harness.EndedCount);
        Assert.Equal(0, harness.FailedCount);
        Assert.Equal(0, harness.PositionChangedCount);
    }

    [Fact]
    public void CheckPlaybackUsesPendingErrorBeforeNotificationIsProcessed()
    {
        var context = new HoldingSynchronizationContext();
        using var harness = new Harness(context);
        harness.Controller.PlayListSource(SourcePath, 0);
        var deviceError = new COMException("device removed");

        // 通知は保留される。タイマー経路が先に終端判定し、保持した原因でエラー停止になる。
        harness.Player.RaiseStopped(deviceError);
        harness.Controller.CheckPlayback();

        Assert.Equal(1, harness.FailedCount);
        Assert.Same(deviceError, harness.LastFailure);
        Assert.Equal(0, harness.EndedCount);

        // 遅れて届く通知で二重に発火しない。
        context.PumpAll();
        Assert.Equal(1, harness.FailedCount);
        Assert.Equal(0, harness.EndedCount);
    }

    [Fact]
    public void StopSuppressesLateEndNotification()
    {
        using var harness = new Harness(new InlineSynchronizationContext());
        harness.Controller.PlayListSource(SourcePath, 0);

        harness.Controller.Stop();
        harness.Player.RaiseStopped();

        Assert.Equal(0, harness.EndedCount);
        Assert.Equal(0, harness.FailedCount);
        Assert.True(harness.Reader.Disposed);
        Assert.True(harness.Player.Disposed);
        Assert.False(harness.Controller.IsPlaying);
    }

    [Fact]
    public void PlayRangeStartsAtRequestedPositionAndEndsNormally()
    {
        using var harness = new Harness(new InlineSynchronizationContext());

        harness.Controller.PlayRange(SourcePath, 0.25, 0.75);

        Assert.True(harness.Controller.IsPlaying);
        Assert.Null(harness.Controller.ListPlaybackPath);
        // 開始位置0.25秒は 0.25×16000=4000バイトである。
        Assert.Equal(4000, harness.Reader.Position);
        Assert.Equal(0.25, harness.Controller.CurrentPositionSeconds);

        harness.Player.RaiseStopped();
        Assert.Equal(1, harness.EndedCount);
        Assert.Equal(0, harness.FailedCount);
    }

    // ---------- 2-2: 終了時の動作判定（エラー時はループ・連続へ進まない） ----------

    // ---------- 1-2: シーク・ループ再開・位置読み取りの例外処理 ----------

    [Fact]
    public void TrySeekListSourceMovesPosition()
    {
        using var harness = new Harness(new InlineSynchronizationContext());
        harness.Controller.PlayListSource(SourcePath, 0);

        var moved = harness.Controller.TrySeekListSource(SourcePath, 0.5, out var clamped);

        Assert.True(moved);
        Assert.Equal(0.5, clamped);
        // 0.5秒は 0.5×16000=8000バイトである。
        Assert.Equal(8000, harness.Reader.Position);
        Assert.True(harness.Controller.IsPlaying);
    }

    [Fact]
    public void TrySeekListSourceReturnsFalseWhenSourceIsNotPlaying()
    {
        using var harness = new Harness(new InlineSynchronizationContext());

        var moved = harness.Controller.TrySeekListSource(SourcePath, 0.5, out var clamped);

        Assert.False(moved);
        Assert.Equal(0, clamped);
    }

    [Fact]
    public void TrySeekListSourceReleasesOnSeekFailure()
    {
        using var harness = new Harness(new InlineSynchronizationContext());
        harness.Controller.PlayListSource(SourcePath, 0);
        harness.Reader.ThrowOnPositionSet = new COMException("seek failed");

        Assert.Throws<COMException>(() => harness.Controller.TrySeekListSource(SourcePath, 0.5, out _));

        Assert.True(harness.Reader.Disposed);
        Assert.True(harness.Player.Disposed);
        Assert.False(harness.Controller.IsPlaying);
        Assert.Null(harness.Controller.ListPlaybackPath);
    }

    [Fact]
    public void RestartListPlaybackRewindsAndPlaysAgain()
    {
        using var harness = new Harness(new InlineSynchronizationContext());
        harness.Controller.PlayListSource(SourcePath, 0);
        harness.Controller.TrySeekListSource(SourcePath, 0.5, out _);
        harness.Player.StopWithoutNotification();

        harness.Controller.RestartListPlayback();

        Assert.Equal(0, harness.Reader.Position);
        Assert.Equal(PlaybackState.Playing, harness.Player.PlaybackState);
        // 開始時のPlayと再開時のPlayで計2回である。
        Assert.Equal(2, harness.Player.PlayCount);
    }

    [Fact]
    public void RestartListPlaybackReleasesOnRewindFailure()
    {
        using var harness = new Harness(new InlineSynchronizationContext());
        harness.Controller.PlayListSource(SourcePath, 0);
        harness.Reader.ThrowOnPositionSet = new COMException("rewind failed");

        Assert.Throws<COMException>(() => harness.Controller.RestartListPlayback());

        Assert.True(harness.Reader.Disposed);
        Assert.True(harness.Player.Disposed);
        Assert.False(harness.Controller.IsPlaying);
    }

    [Fact]
    public void CheckPlaybackSignalsFailureWhenPositionReadFails()
    {
        using var harness = new Harness(new InlineSynchronizationContext());
        harness.Controller.PlayListSource(SourcePath, 0);
        var readError = new COMException("read failed");
        harness.Reader.ThrowOnPositionGet = readError;

        harness.Controller.CheckPlayback();

        Assert.Equal(1, harness.FailedCount);
        Assert.Same(readError, harness.LastFailure);
        Assert.Equal(0, harness.EndedCount);
    }
    [Fact]
    public void PlaybackErrorReleasesPlayerEvenWhenFailedSubscriberThrows()
    {
        using var harness = new Harness(new InlineSynchronizationContext());
        harness.Controller.PlayListSource(SourcePath, 0);
        var readError = new COMException("read failed");
        harness.Controller.PlaybackFailed += _ => throw new InvalidOperationException("subscriber failed");
        harness.Reader.ThrowOnPositionGet = readError;

        // 購読側ハンドラが例外を投げても、player の解放は finally で行う（SignalEnd の C S-5 と同じ形）。
        Assert.Throws<InvalidOperationException>(() => harness.Controller.CheckPlayback());

        Assert.Equal(1, harness.FailedCount);
        Assert.Same(readError, harness.LastFailure);
        Assert.Equal(0, harness.EndedCount);
        Assert.False(harness.Controller.IsPlaying);
        Assert.True(harness.Player.Disposed);
    }

    [Fact]
    public void CurrentPositionSecondsReturnsNullWhenReadFails()
    {
        using var harness = new Harness(new InlineSynchronizationContext());
        harness.Controller.PlayListSource(SourcePath, 0.25);
        Assert.Equal(0.25, harness.Controller.CurrentPositionSeconds);

        harness.Reader.ThrowOnPositionGet = new COMException("read failed");

        Assert.Null(harness.Controller.CurrentPositionSeconds);
    }

    [Theory]
    [InlineData(typeof(IOException), true)]
    [InlineData(typeof(UnauthorizedAccessException), true)]
    [InlineData(typeof(NotSupportedException), true)]
    [InlineData(typeof(ArgumentException), true)]
    [InlineData(typeof(ArgumentOutOfRangeException), true)]
    [InlineData(typeof(InvalidOperationException), true)]
    [InlineData(typeof(ObjectDisposedException), true)]
    [InlineData(typeof(COMException), true)]
    [InlineData(typeof(MmException), true)]
    [InlineData(typeof(FormatException), true)]
    [InlineData(typeof(InvalidDataException), false)]
    [InlineData(typeof(OutOfMemoryException), false)]
    [InlineData(typeof(NullReferenceException), false)]
    public void IsPlaybackExceptionMatchesHandComputedTable(Type exceptionType, bool expected)
    {
        // ObjectDisposedException には引数なしコンストラクタがないため個別に生成する。
        var exception = exceptionType == typeof(MmException)
            ? new MmException(MmResult.NoDriver, "waveOutOpen")
            : exceptionType == typeof(ObjectDisposedException)
                ? new ObjectDisposedException("test")
                : (Exception)Activator.CreateInstance(exceptionType)!;

        Assert.Equal(expected, AudioPlaybackController.IsPlaybackException(exception));
    }

    // PlaybackEndAction の値: Stop=0、RestartLoop=1、AdvanceContinuous=2、StopWithError=3。
    [Theory]
    // エラー停止は設定によらずエラー表示で止める。
    [InlineData(true, true, true, true, 3)]
    [InlineData(true, true, false, true, 3)]
    [InlineData(true, false, false, false, 3)]
    // 通常終端: 連続再生がループより優先される。
    [InlineData(false, true, true, true, 2)]
    [InlineData(false, true, true, false, 2)]
    [InlineData(false, true, false, true, 1)]
    [InlineData(false, true, false, false, 0)]
    // 範囲再生（Audio List 再生でない）は連続・ループの対象にならない。
    [InlineData(false, false, true, true, 0)]
    [InlineData(false, false, false, true, 0)]
    public void DecidePlaybackEndActionMatchesHandComputedTable(
        bool failed, bool hasListPlaybackPath, bool continuousChecked, bool loopChecked, int expected) =>
        Assert.Equal(expected, (int)PlaybackCoordinator.DecidePlaybackEndAction(failed, hasListPlaybackPath, continuousChecked, loopChecked));
}
