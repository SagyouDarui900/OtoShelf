using System.Buffers.Binary;
using OtoShelf;
using OtoShelf.Audio;
using OtoShelf.Models;

namespace OtoShelf.Tests;

/// <summary>
/// AudioLibraryScanCoordinator（項目4-2 第5段階）のテスト。
/// 手計算の根拠: 最初の音源登録ではプロジェクトの主音源パスと歌詞が引き継がれ、
/// 2回目の登録は新規追加にならずメタデータだけが更新される。
/// アクティブ音源の除去では波形とアクティブパスが消える。
/// </summary>
[Collection("UI")]
public sealed class AudioLibraryScanCoordinatorTests
{
    private sealed class Harness : IDisposable
    {
        public required ProjectSession Session { get; init; }
        public required AudioLibraryScanCoordinator Coordinator { get; init; }
        public required List<string> Statuses { get; init; }
        public required List<string> ClearedWaves { get; init; }
        public required List<string> LoadedWithWave { get; init; }
        public required Form Host { get; init; }

        public void Dispose() => Host.Dispose();
    }

    private static Harness CreateHarness()
    {
        var session = new ProjectSession();
        var cutView = new AudioCutView(session);
        var listView = new AudioListView(session);
        var host = new Form();
        var statuses = new List<string>();
        var clearedWaves = new List<string>();
        var loadedWithWave = new List<string>();
        var playback = new PlaybackCoordinator(
            session,
            cutView,
            listView,
            host,
            statuses.Add,
            () => { },
            () => { },
            () => null,
            action => action(),
            () => { });
        var coordinator = new AudioLibraryScanCoordinator(
            session,
            playback,
            listView,
            host,
            new AudioLibraryScanCallbacks(
                SetStatus: statuses.Add,
                RefreshSelector: _ => { },
                RefreshSelectorWithFolder: (_, _) => { },
                ApplyFilter: () => { },
                SetActiveLyricSequence: session.SetActiveLyricSequence,
                ClearWave: clearedWaves.Add,
                LoadAudioSource: (_, _) => { },
                LoadAudioSourceWithWave: (path, _, afterLoad) =>
                {
                    loadedWithWave.Add(path);
                    afterLoad?.Invoke();
                },
                IsDisposed: () => host.IsDisposed));
        return new Harness
        {
            Session = session,
            Coordinator = coordinator,
            Statuses = statuses,
            ClearedWaves = clearedWaves,
            LoadedWithWave = loadedWithWave,
            Host = host
        };
    }

    [Fact]
    public void RegisterOrUpdateAudioSourceAddsFirstSourceAndUpdatesMetadata()
    {
        RunSta(() =>
        {
            using var harness = CreateHarness();
            var session = harness.Session;
            session.Project.Lyrics = "あいう";
            var path = WriteTemporaryWav(CreateWav16(new short[8000], 8000, channels: 1));
            try
            {
                var wave = WaveFile.Load(path);
                Assert.True(harness.Coordinator.RegisterOrUpdateAudioSource(path, wave));
                var source = Assert.Single(session.Project.AudioSources);
                Assert.Equal(path, session.Project.AudioFilePath);
                Assert.Equal("あいう", source.Lyrics);
                Assert.Equal(1.0, source.DurationSeconds);
                Assert.Equal(8000, source.SampleRate);
                Assert.Equal(16, source.BitsPerSample);
                Assert.Equal(1, source.Channels);
                Assert.True(source.IsSupported);
                Assert.True(session.IsDirty);

                // 同じパスの2回目は新規追加にならず、変更がなければ変更フラグも立たない。
                session.IsDirty = false;
                Assert.False(harness.Coordinator.RegisterOrUpdateAudioSource(path, wave));
                Assert.Single(session.Project.AudioSources);
                Assert.False(session.IsDirty);

                // メタデータが変われば更新され、変更フラグが立つ。
                source.DurationSeconds = 99.0;
                Assert.False(harness.Coordinator.RegisterOrUpdateAudioSource(path, wave));
                Assert.Equal(1.0, source.DurationSeconds);
                Assert.True(session.IsDirty);
            }
            finally
            {
                File.Delete(path);
            }
        });
    }

    [Fact]
    public async Task RescanWithoutFoldersReportsGuidance()
    {
        await RunStaAsync(async () =>
        {
            using var harness = CreateHarness();
            await harness.Coordinator.RescanAudioFoldersAsync();
            Assert.Equal(["先に素材フォルダーを追加してください。"], harness.Statuses);
        });
    }

    [Fact]
    public void RemovingActiveSourceClearsWaveAndActivePath()
    {
        RunSta(() =>
        {
            using var harness = CreateHarness();
            var session = harness.Session;
            var path = WriteTemporaryWav(CreateWav16(new short[8000], 8000, channels: 1));
            try
            {
                var wave = WaveFile.Load(path);
                harness.Coordinator.RegisterOrUpdateAudioSource(path, wave);
                var source = session.Project.AudioSources[0];
                session.Wave = wave;
                session.ActiveAudioPath = path;
                session.LyricSequenceAudioPath = path;

                var removed = session.RemoveAudioSources([source]);
                harness.Coordinator.OnAudioSourcesRemoved(removed);

                Assert.Null(session.Wave);
                Assert.Null(session.ActiveAudioPath);
                Assert.Single(harness.ClearedWaves);
                Assert.Contains("音源を一覧から削除しました", harness.ClearedWaves[0]);
                Assert.Contains(harness.Statuses, status => status.Contains("音源 1 件を一覧から削除しました"));
            }
            finally
            {
                File.Delete(path);
            }
        });
    }

    [Fact]
    public async Task DroppedWavFileIsRegisteredAndLoaded()
    {
        await RunStaAsync(async () =>
        {
            using var harness = CreateHarness();
            var path = WriteTemporaryWav(CreateWav16(new short[8000], 8000, channels: 1));
            try
            {
                await harness.Coordinator.HandleDroppedLibraryPathsAsync([path]);
                var source = Assert.Single(harness.Session.Project.AudioSources);
                Assert.Equal(path, source.ResolvedPath);
                Assert.Equal([path], harness.LoadedWithWave);
                Assert.Contains(harness.Statuses, status => status.Contains("ドロップされた音声 1 件を追加しました"));
            }
            finally
            {
                File.Delete(path);
            }
        });
    }

    private static string WriteTemporaryWav(byte[] bytes)
    {
        var path = Path.Combine(Path.GetTempPath(), $"otoshelf-scan-{Guid.NewGuid():N}.wav");
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static byte[] CreateWav16(short[] interleavedSamples, int sampleRate, int channels)
    {
        var dataLength = interleavedSamples.Length * sizeof(short);
        var bytes = new byte[44 + dataLength];
        var span = bytes.AsSpan();
        "RIFF"u8.CopyTo(span);
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..], (uint)(36 + dataLength));
        "WAVE"u8.CopyTo(span[8..]);
        "fmt "u8.CopyTo(span[12..]);
        BinaryPrimitives.WriteUInt32LittleEndian(span[16..], 16);
        BinaryPrimitives.WriteUInt16LittleEndian(span[20..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(span[22..], (ushort)channels);
        BinaryPrimitives.WriteInt32LittleEndian(span[24..], sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(span[28..], sampleRate * channels * sizeof(short));
        BinaryPrimitives.WriteUInt16LittleEndian(span[32..], (ushort)(channels * sizeof(short)));
        BinaryPrimitives.WriteUInt16LittleEndian(span[34..], 16);
        "data"u8.CopyTo(span[36..]);
        BinaryPrimitives.WriteUInt32LittleEndian(span[40..], (uint)dataLength);
        for (var i = 0; i < interleavedSamples.Length; i++)
            BinaryPrimitives.WriteInt16LittleEndian(span[(44 + i * sizeof(short))..], interleavedSamples[i]);
        return bytes;
    }

    private static void RunSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "The STA test thread did not finish within 30 seconds.");
        Assert.Null(failure);
    }

    private static async Task RunStaAsync(Func<Task> action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                // await の継続は UI スレッドの同期コンテキストへ戻るため、
                // GetResult で塞がずにメッセージを処理しながら完了を待つ。
                var task = action();
                var deadline = DateTime.UtcNow.AddSeconds(25);
                while (!task.IsCompleted && DateTime.UtcNow < deadline)
                {
                    Application.DoEvents();
                    Thread.Sleep(1);
                }
                task.GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "The STA test thread did not finish within 30 seconds.");
        Assert.Null(failure);
        await Task.CompletedTask;
    }
}
