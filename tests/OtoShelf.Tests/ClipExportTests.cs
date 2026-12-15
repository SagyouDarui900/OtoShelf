using System.Buffers.Binary;
using System.Runtime.InteropServices;
using NAudio.Wave;
using OtoShelf.Audio;
using OtoShelf.Models;

namespace OtoShelf.Tests;

/// <summary>
/// 切り出しWAVのつなぎ目対策（フェード、ゼロクロス吸着、出力形式、最小長）のテスト。
/// 期待値はすべて手計算である。
/// サンプルレート8000Hzでは、フェード2msは16フレーム、吸着の窓±2msは16フレームになる。
/// 16bit変換は従来どおり「/32768でfloat化 → ×32767をAwayFromZeroで丸め（-1は-32768）」である。
/// </summary>
public sealed class ClipExportTests
{
    private const int SampleRate = 8000;

    private static ClipExportOptions Options(int fadeMilliseconds = 0, bool snap = false, int bits = 16) =>
        new(fadeMilliseconds, snap, bits);

    // ---------- フェードの手計算 ----------

    [Theory]
    [InlineData(2, 8000, 8000, 16)]   // 2ms×8000Hz = 16フレーム
    [InlineData(10, 8000, 100, 50)]   // 要求80フレームはクリップ100フレームの半分50へ縮小
    [InlineData(2, 48000, 10, 5)]     // 要求96フレームはクリップ10フレームの半分5へ縮小
    [InlineData(0, 8000, 8000, 0)]
    [InlineData(2, 8000, 1, 0)]       // 1フレームのクリップでは半分が0
    public void FadeFramesAreClampedToHalfOfClip(int fadeMilliseconds, int sampleRate, long clipFrames, long expected) =>
        Assert.Equal(expected, AudioRangeExporter.ComputeFadeFrames(fadeMilliseconds, sampleRate, clipFrames));

    [Fact]
    public void FadeGainIsZeroAtEndsAndOneOutsideFadeRegion()
    {
        // クリップ100フレーム、フェード16フレーム。
        // ゲイン = 0.5 - 0.5cos(π×位置/16)。位置0→0、位置8→0.5-0.5cos(π/2)=0.5、位置16→1。
        Assert.Equal(0.0, AudioRangeExporter.ComputeFadeGain(0, 100, 16));
        Assert.Equal(0.5, AudioRangeExporter.ComputeFadeGain(8, 100, 16), precision: 12);
        Assert.Equal(1.0, AudioRangeExporter.ComputeFadeGain(16, 100, 16));
        Assert.Equal(1.0, AudioRangeExporter.ComputeFadeGain(50, 100, 16));
        // 終端側: 位置91は終端から8フレーム → 0.5、位置99は終端 → 0。
        Assert.Equal(0.5, AudioRangeExporter.ComputeFadeGain(91, 100, 16), precision: 12);
        Assert.Equal(0.0, AudioRangeExporter.ComputeFadeGain(99, 100, 16));
        // フェードなしでは全位置で1。
        Assert.Equal(1.0, AudioRangeExporter.ComputeFadeGain(0, 100, 0));
    }

    [Fact]
    public void FadeGainWithShrunkFadeMeetsInTheMiddle()
    {
        // クリップ10フレーム、フェード5フレーム（半分へ縮小された状態）。
        // 位置2: 0.5-0.5cos(2π/5) = 0.5-0.5×0.309017 = 0.345492。
        // 位置5: フェードイン区間外、終端から4フレーム → 0.5-0.5cos(4π/5) = 0.5+0.5×0.809017 = 0.904508。
        Assert.Equal(0.0, AudioRangeExporter.ComputeFadeGain(0, 10, 5));
        Assert.Equal(0.345492, AudioRangeExporter.ComputeFadeGain(2, 10, 5), precision: 6);
        Assert.Equal(0.904508, AudioRangeExporter.ComputeFadeGain(5, 10, 5), precision: 6);
        Assert.Equal(0.0, AudioRangeExporter.ComputeFadeGain(9, 10, 5));
    }

    [Fact]
    public void ExportAppliesFadeToBothEnds()
    {
        // 一定値16384（float 0.5）の8000フレーム。フェード2ms=16フレーム。
        // 位置0: ゲイン0 → 0。位置8: ゲイン0.5 → 0.25×32767=8191.75 → 8192。
        // 位置16: ゲイン1 → 0.5×32767=16383.5 → 16384。終端も対称。
        var samples = Enumerable.Repeat((short)16384, SampleRate).ToArray();
        var sourcePath = WriteTemporaryWav(CreateWav16(samples, SampleRate, channels: 1));
        var destinationPath = TemporaryPath();
        try
        {
            AudioRangeExporter.Export(sourcePath, destinationPath, 0, 1.0, Options(fadeMilliseconds: 2));
            var exported = ReadPcm16(destinationPath);

            Assert.Equal(SampleRate, exported.Length);
            Assert.Equal(0, exported[0]);
            Assert.Equal(8192, exported[8]);
            Assert.Equal(16384, exported[16]);
            Assert.Equal(16384, exported[4000]);
            Assert.Equal(8192, exported[7991]);
            Assert.Equal(0, exported[7999]);
        }
        finally
        {
            File.Delete(sourcePath);
            File.Delete(destinationPath);
        }
    }

    [Fact]
    public void ExportWithoutFadeMatchesLegacyBytes()
    {
        var samples = Enumerable.Range(0, SampleRate).Select(i => (short)(i % 13 * 1500 - 9000)).ToArray();
        var sourcePath = WriteTemporaryWav(CreateWav16(samples, SampleRate, channels: 1));
        var legacyPath = TemporaryPath();
        var optionsPath = TemporaryPath();
        try
        {
            AudioRangeExporter.ExportPcm16(sourcePath, legacyPath, 0.1, 0.6);
            AudioRangeExporter.Export(sourcePath, optionsPath, 0.1, 0.6, Options());

            Assert.Equal(File.ReadAllBytes(legacyPath), File.ReadAllBytes(optionsPath));
        }
        finally
        {
            File.Delete(sourcePath);
            File.Delete(legacyPath);
            File.Delete(optionsPath);
        }
    }

    // ---------- ゼロクロス吸着の手計算 ----------

    [Fact]
    public void FindSnappedBoundaryFindsNearestSignChange()
    {
        // フレーム0〜99が+1、100以降が-1。符号変化の境界は100だけである。
        var sums = Enumerable.Range(0, 800).Select(i => i < 100 ? 1.0 : -1.0).ToArray();

        // 目標96: 距離4の100が最も近い。
        Assert.Equal(100, AudioRangeExporter.FindSnappedBoundary(sums, 0, 96, 16, 800, preferHigher: false));
        // 目標120: 窓104〜136に境界はない。
        Assert.Null(AudioRangeExporter.FindSnappedBoundary(sums, 0, 120, 16, 800, preferHigher: true));
        // 目標104（終了側）: 距離4の100が最も近い。
        Assert.Equal(100, AudioRangeExporter.FindSnappedBoundary(sums, 0, 104, 16, 800, preferHigher: true));
        // 目標100そのものが境界。
        Assert.Equal(100, AudioRangeExporter.FindSnappedBoundary(sums, 0, 100, 16, 800, preferHigher: false));
    }

    [Fact]
    public void FindSnappedBoundaryBreaksTiesTowardExpandingTheClip()
    {
        // 境界は90（+→-）と110（-→+）。目標100からは両方とも距離10。
        var sums = Enumerable.Range(0, 800).Select(i => i < 90 ? 1.0 : i < 110 ? -1.0 : 1.0).ToArray();

        Assert.Equal(90, AudioRangeExporter.FindSnappedBoundary(sums, 0, 100, 16, 800, preferHigher: false));
        Assert.Equal(110, AudioRangeExporter.FindSnappedBoundary(sums, 0, 100, 16, 800, preferHigher: true));
    }

    [Fact]
    public void FindSnappedBoundaryTreatsZeroValuedFrameAsCrossing()
    {
        var sums = Enumerable.Repeat(1.0, 800).ToArray();
        sums[100] = 0.0;

        Assert.Equal(100, AudioRangeExporter.FindSnappedBoundary(sums, 0, 100, 16, 800, preferHigher: false));
        Assert.Equal(100, AudioRangeExporter.FindSnappedBoundary(sums, 0, 98, 16, 800, preferHigher: false));
    }

    [Fact]
    public void FindSnappedBoundaryHonoursSumsStartOffset()
    {
        // 配列はフレーム80〜119を表し、境界はフレーム100（添字20）にある。
        var sums = Enumerable.Range(80, 40).Select(i => i < 100 ? 1.0 : -1.0).ToArray();

        Assert.Equal(100, AudioRangeExporter.FindSnappedBoundary(sums, 80, 96, 16, 800, preferHigher: false));
    }

    [Fact]
    public void ExportSnapsStartToZeroCrossing()
    {
        // フレーム0〜99が+1000、100以降が-1000。開始96→100へ吸着、終了120は窓内に境界がなく不変。
        // 結果は100〜120の20フレームで全て-1000（変換後も-1000: -1000/32768×32767=-999.97→-1000）。
        var samples = Enumerable.Range(0, 800).Select(i => (short)(i < 100 ? 1000 : -1000)).ToArray();
        var sourcePath = WriteTemporaryWav(CreateWav16(samples, SampleRate, channels: 1));
        var destinationPath = TemporaryPath();
        try
        {
            AudioRangeExporter.Export(sourcePath, destinationPath, 96 / (double)SampleRate, 120 / (double)SampleRate, Options(snap: true));
            var exported = ReadPcm16(destinationPath);

            Assert.Equal(20, exported.Length);
            Assert.All(exported, value => Assert.Equal(-1000, value));
        }
        finally
        {
            File.Delete(sourcePath);
            File.Delete(destinationPath);
        }
    }

    [Fact]
    public void ExportRevertsSnapWhenEndWouldNotExceedStart()
    {
        // 開始96→100、終了104→100となり終了≦開始のため両方とも吸着しない。
        // 結果は96〜104の8フレーム: +1000×4、-1000×4。
        var samples = Enumerable.Range(0, 800).Select(i => (short)(i < 100 ? 1000 : -1000)).ToArray();
        var sourcePath = WriteTemporaryWav(CreateWav16(samples, SampleRate, channels: 1));
        var destinationPath = TemporaryPath();
        try
        {
            AudioRangeExporter.Export(sourcePath, destinationPath, 96 / (double)SampleRate, 104 / (double)SampleRate, Options(snap: true));
            var exported = ReadPcm16(destinationPath);

            Assert.Equal(8, exported.Length);
            Assert.Equal([1000, 1000, 1000, 1000, -1000, -1000, -1000, -1000], exported.Select(v => (int)v).ToArray());
        }
        finally
        {
            File.Delete(sourcePath);
            File.Delete(destinationPath);
        }
    }

    [Fact]
    public void ExportSnapsStartToZeroValuedFrame()
    {
        // フレーム50だけ0、他は+1000。開始48→50へ吸着、終了80は窓64〜96に境界がなく不変。
        // 結果は50〜80の30フレームで、先頭が0、残りが1000。
        var samples = Enumerable.Repeat((short)1000, 200).ToArray();
        samples[50] = 0;
        var sourcePath = WriteTemporaryWav(CreateWav16(samples, SampleRate, channels: 1));
        var destinationPath = TemporaryPath();
        try
        {
            AudioRangeExporter.Export(sourcePath, destinationPath, 48 / (double)SampleRate, 80 / (double)SampleRate, Options(snap: true));
            var exported = ReadPcm16(destinationPath);

            Assert.Equal(30, exported.Length);
            Assert.Equal(0, exported[0]);
            Assert.All(exported.Skip(1), value => Assert.Equal(1000, value));
        }
        finally
        {
            File.Delete(sourcePath);
            File.Delete(destinationPath);
        }
    }

    [Fact]
    public void ExportSnapsByChannelSumForStereo()
    {
        // 左は常時+1000、右はフレーム100で+1000→-3000。チャンネル和は+2000→-2000となり境界は100。
        // 開始96→100へ吸着し、結果は20フレーム。先頭フレームは左1000、右-3000。
        var interleaved = new short[800 * 2];
        for (var frame = 0; frame < 800; frame++)
        {
            interleaved[frame * 2] = 1000;
            interleaved[frame * 2 + 1] = (short)(frame < 100 ? 1000 : -3000);
        }
        var sourcePath = WriteTemporaryWav(CreateWav16(interleaved, SampleRate, channels: 2));
        var destinationPath = TemporaryPath();
        try
        {
            AudioRangeExporter.Export(sourcePath, destinationPath, 96 / (double)SampleRate, 120 / (double)SampleRate, Options(snap: true));
            var exported = ReadPcm16(destinationPath);

            Assert.Equal(40, exported.Length);
            Assert.Equal(1000, exported[0]);
            Assert.Equal(-3000, exported[1]);
        }
        finally
        {
            File.Delete(sourcePath);
            File.Delete(destinationPath);
        }
    }

    [Fact]
    public void ExportWithSnapButNoCrossingMatchesLegacyBytes()
    {
        // 常時正の信号には窓内にゼロクロスがないため、吸着有効でも従来出力と一致する。
        var samples = Enumerable.Repeat((short)1000, SampleRate).ToArray();
        var sourcePath = WriteTemporaryWav(CreateWav16(samples, SampleRate, channels: 1));
        var legacyPath = TemporaryPath();
        var snapPath = TemporaryPath();
        try
        {
            AudioRangeExporter.ExportPcm16(sourcePath, legacyPath, 0.1, 0.6);
            AudioRangeExporter.Export(sourcePath, snapPath, 0.1, 0.6, Options(snap: true));

            Assert.Equal(File.ReadAllBytes(legacyPath), File.ReadAllBytes(snapPath));
        }
        finally
        {
            File.Delete(sourcePath);
            File.Delete(legacyPath);
            File.Delete(snapPath);
        }
    }

    // ---------- 出力形式 ----------

    [Fact]
    public void Export24BitWritesPcm24HeaderAndSamples()
    {
        // 変換: ×8388607をAwayFromZeroで丸め（-1は-8388608）。
        // 16384→0.5→4194304=0x400000、-16384→-0.5→-4194304=0xC00000、
        // 32767→32767/32768×8388607=8388351.00003→8388351=0x7FFEFF、-32768→-8388608=0x800000、0→0。
        short[] samples = [16384, -16384, 32767, -32768, 0];
        var sourcePath = WriteTemporaryWav(CreateWav16(samples, SampleRate, channels: 1));
        var destinationPath = TemporaryPath();
        try
        {
            AudioRangeExporter.Export(sourcePath, destinationPath, 0, samples.Length / (double)SampleRate, Options(bits: 24));
            var wav = ParseWav(destinationPath);

            Assert.Equal(1, wav.AudioFormat);
            Assert.Equal(1, wav.Channels);
            Assert.Equal(SampleRate, wav.SampleRate);
            Assert.Equal(SampleRate * 3, wav.ByteRate);
            Assert.Equal(3, wav.BlockAlign);
            Assert.Equal(24, wav.BitsPerSample);
            Assert.Equal(
                [0x00, 0x00, 0x40, 0x00, 0x00, 0xC0, 0xFF, 0xFE, 0x7F, 0x00, 0x00, 0x80, 0x00, 0x00, 0x00],
                wav.Data.Select(b => (int)b).ToArray());
        }
        finally
        {
            File.Delete(sourcePath);
            File.Delete(destinationPath);
        }
    }

    [Fact]
    public void Export32BitWritesIeeeFloatHeaderAndSamples()
    {
        // float値は /32768 の正確な二進小数としてそのまま書かれる。
        short[] samples = [16384, -16384, 32767, -32768, 0];
        var sourcePath = WriteTemporaryWav(CreateWav16(samples, SampleRate, channels: 1));
        var destinationPath = TemporaryPath();
        try
        {
            AudioRangeExporter.Export(sourcePath, destinationPath, 0, samples.Length / (double)SampleRate, Options(bits: 32));
            var wav = ParseWav(destinationPath);

            Assert.Equal(3, wav.AudioFormat);
            Assert.Equal(1, wav.Channels);
            Assert.Equal(SampleRate, wav.SampleRate);
            Assert.Equal(SampleRate * 4, wav.ByteRate);
            Assert.Equal(4, wav.BlockAlign);
            Assert.Equal(32, wav.BitsPerSample);
            Assert.Equal(20, wav.Data.Length);
            var values = Enumerable.Range(0, 5)
                .Select(i => BitConverter.ToSingle(wav.Data, i * sizeof(float)))
                .ToArray();
            Assert.Equal([0.5f, -0.5f, 32767 / 32768f, -1f, 0f], values);
        }
        finally
        {
            File.Delete(sourcePath);
            File.Delete(destinationPath);
        }
    }

    [Fact]
    public void ExportWithUnknownBitsFallsBackTo16Bit()
    {
        var options = new ClipExportOptions(99, false, 12);
        Assert.Equal(10, options.NormalizedFadeMilliseconds);
        Assert.Equal(16, options.NormalizedOutputBits);
        Assert.Equal(24, new ClipExportOptions(0, false, 24).NormalizedOutputBits);
        Assert.Equal(32, new ClipExportOptions(0, false, 32).NormalizedOutputBits);
        Assert.Equal(0, new ClipExportOptions(-5, false, 16).NormalizedFadeMilliseconds);
    }

    // ---------- 最小長 ----------

    [Fact]
    public void ExportRejectsSubFrameRangeWithClearMessage()
    {
        var sourcePath = WriteTemporaryWav(CreateWav16(new short[SampleRate], SampleRate, channels: 1));
        var destinationPath = TemporaryPath();
        try
        {
            // 終了0.4フレーム分は丸めて0フレームとなり、1フレーム未満である。
            var ex = Assert.Throws<ArgumentOutOfRangeException>(() =>
                AudioRangeExporter.Export(sourcePath, destinationPath, 0, 0.4 / SampleRate, Options()));
            Assert.Contains("1フレーム未満", ex.Message);
            Assert.False(File.Exists(destinationPath));

            // 開始100.2フレーム、終了100.4フレームは両方100へ丸まり、1フレーム未満である。
            ex = Assert.Throws<ArgumentOutOfRangeException>(() =>
                AudioRangeExporter.Export(sourcePath, destinationPath, 100.2 / SampleRate, 100.4 / SampleRate, Options()));
            Assert.Contains("1フレーム未満", ex.Message);

            // 終端ちょうどから始まる範囲は従来の文言のままである。
            ex = Assert.Throws<ArgumentOutOfRangeException>(() =>
                AudioRangeExporter.Export(sourcePath, destinationPath, 1.0, 1.001, Options()));
            Assert.Contains("音声の長さを超えています", ex.Message);
            Assert.DoesNotContain("1フレーム未満", ex.Message);
        }
        finally
        {
            File.Delete(sourcePath);
            File.Delete(destinationPath);
        }
    }

    [Fact]
    public void ExportAcceptsExactlyOneFrame()
    {
        var samples = Enumerable.Repeat((short)16384, SampleRate).ToArray();
        var sourcePath = WriteTemporaryWav(CreateWav16(samples, SampleRate, channels: 1));
        var destinationPath = TemporaryPath();
        try
        {
            // 1フレームちょうどは書き出せる。フェードは半分が0フレームのため掛からない。
            AudioRangeExporter.Export(sourcePath, destinationPath, 0, 1 / (double)SampleRate, Options(fadeMilliseconds: 2, snap: true));
            var exported = ReadPcm16(destinationPath);

            Assert.Single(exported);
            Assert.Equal(16384, exported[0]);
        }
        finally
        {
            File.Delete(sourcePath);
            File.Delete(destinationPath);
        }
    }

    // ---------- 設定の往復とクランプ ----------

    [Fact]
    public void ClipSettingsRoundTripThroughSettingsStore()
    {
        var directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        try
        {
            var path = Path.Combine(directory.FullName, "settings.json");
            var settings = new AppSettings
            {
                ClipFadeMilliseconds = 7,
                ClipSnapToZeroCrossing = false,
                ClipOutputBits = 24
            };
            AppSettingsStore.Save(settings, path);
            var loaded = AppSettingsStore.Load(path);

            Assert.Equal(7, loaded.ClipFadeMilliseconds);
            Assert.False(loaded.ClipSnapToZeroCrossing);
            Assert.Equal(24, loaded.ClipOutputBits);
            Assert.Equal(new ClipExportOptions(7, false, 24), ClipExportOptions.FromSettings(loaded));
        }
        finally
        {
            Directory.Delete(directory.FullName, recursive: true);
        }
    }

    [Fact]
    public void OldSettingsJsonWithoutClipFieldsLoadsDefaults()
    {
        var directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        try
        {
            var path = Path.Combine(directory.FullName, "settings.json");
            File.WriteAllText(path, "{}");
            var loaded = AppSettingsStore.Load(path);

            Assert.Equal(2, loaded.ClipFadeMilliseconds);
            Assert.True(loaded.ClipSnapToZeroCrossing);
            Assert.Equal(16, loaded.ClipOutputBits);
        }
        finally
        {
            Directory.Delete(directory.FullName, recursive: true);
        }
    }

    [Fact]
    public void OutOfRangeClipSettingsAreClampedOnLoad()
    {
        var directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        try
        {
            var path = Path.Combine(directory.FullName, "settings.json");
            File.WriteAllText(path, """{"ClipFadeMilliseconds":99,"ClipOutputBits":12}""");
            var loaded = AppSettingsStore.Load(path);
            Assert.Equal(10, loaded.ClipFadeMilliseconds);
            Assert.Equal(16, loaded.ClipOutputBits);

            File.WriteAllText(path, """{"ClipFadeMilliseconds":-3,"ClipOutputBits":32}""");
            loaded = AppSettingsStore.Load(path);
            Assert.Equal(0, loaded.ClipFadeMilliseconds);
            Assert.Equal(32, loaded.ClipOutputBits);
        }
        finally
        {
            Directory.Delete(directory.FullName, recursive: true);
        }
    }

    [Fact]
    public void SettingsCloneKeepsClipSettings()
    {
        var settings = new AppSettings
        {
            ClipFadeMilliseconds = 5,
            ClipSnapToZeroCrossing = false,
            ClipOutputBits = 32
        };

        var clone = settings.Clone();

        Assert.Equal(5, clone.ClipFadeMilliseconds);
        Assert.False(clone.ClipSnapToZeroCrossing);
        Assert.Equal(32, clone.ClipOutputBits);
    }

    // ---------- ゼロクロス探索の例外時の継続（1-2） ----------

    /// <summary>位置設定で例外を投げられる偽リーダー（8000Hz・16bit・モノラル）。</summary>
    private sealed class FakeWaveStream : WaveStream
    {
        private readonly byte[] data = new byte[800 * 2];
        private long position;

        public Exception? ThrowOnPositionSet { get; set; }

        public override WaveFormat WaveFormat { get; } = new(SampleRate, 16, 1);

        public override long Length => data.Length;

        public override long Position
        {
            get => position;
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
    }

    /// <summary>固定のサンプル列を返し、例外注入もできる偽サンプルプロバイダ。</summary>
    private sealed class FakeSampleProvider : ISampleProvider
    {
        private readonly float[] samples;
        private int index;

        public FakeSampleProvider(params float[] samples)
        {
            this.samples = samples;
        }

        public Exception? ThrowOnRead { get; set; }

        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, 1);

        public int Read(float[] buffer, int offset, int count)
        {
            if (ThrowOnRead is not null)
                throw ThrowOnRead;
            var available = Math.Min(count, samples.Length - index);
            if (available <= 0)
                return 0;
            Array.Copy(samples, index, buffer, offset, available);
            index += available;
            return available;
        }
    }

    [Fact]
    public void TryReadFrameSumsReadsChannelSums()
    {
        // モノラル4フレーム: 和はサンプルそのものである。
        using var reader = new FakeWaveStream();
        var provider = new FakeSampleProvider(1f, -1f, 0.5f, 0f);

        var sums = AudioRangeExporter.TryReadFrameSums(reader, provider, fromFrame: 0, frameCount: 4, SampleRate, channels: 1);

        Assert.Equal([1.0, -1.0, 0.5, 0.0], sums);
    }

    [Fact]
    public void TryReadFrameSumsReturnsNullWhenSampleReadThrowsComException()
    {
        using var reader = new FakeWaveStream();
        var provider = new FakeSampleProvider(1f) { ThrowOnRead = new COMException("MF read failed") };

        var sums = AudioRangeExporter.TryReadFrameSums(reader, provider, fromFrame: 0, frameCount: 4, SampleRate, channels: 1);

        Assert.Null(sums);
    }

    [Fact]
    public void TryReadFrameSumsReturnsNullWhenSeekThrowsComException()
    {
        using var reader = new FakeWaveStream { ThrowOnPositionSet = new COMException("MF seek failed") };
        var provider = new FakeSampleProvider(1f, -1f, 0.5f, 0f);

        var sums = AudioRangeExporter.TryReadFrameSums(reader, provider, fromFrame: 0, frameCount: 4, SampleRate, channels: 1);

        Assert.Null(sums);
    }

    [Fact]
    public void SnapBoundaryReturnsTargetWhenReadThrowsComException()
    {
        // 目標100、窓16フレーム。読み取り失敗時は吸着せず目標をそのまま返す。
        using var reader = new FakeWaveStream { ThrowOnPositionSet = new COMException("MF seek failed") };
        var provider = new FakeSampleProvider(1f);

        var snapped = AudioRangeExporter.SnapBoundary(reader, provider, targetFrame: 100, windowFrames: 16, totalFrames: 800, SampleRate, channels: 1, preferHigher: false);

        Assert.Equal(100, snapped);
    }

    [Fact]
    public void TryReadFrameSumsPropagatesExceptionsOutsideTheCatchFilter()
    {
        using var reader = new FakeWaveStream();
        var provider = new FakeSampleProvider(1f) { ThrowOnRead = new FormatException("unexpected") };

        Assert.Throws<FormatException>(() =>
            AudioRangeExporter.TryReadFrameSums(reader, provider, fromFrame: 0, frameCount: 4, SampleRate, channels: 1));
    }

    // ---------- ヘルパー ----------

    private static string TemporaryPath() => Path.Combine(Path.GetTempPath(), $"otoshelf-clip-{Guid.NewGuid():N}.wav");

    private static string WriteTemporaryWav(byte[] bytes)
    {
        var path = TemporaryPath();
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

    private sealed record WavInfo(int AudioFormat, int Channels, int SampleRate, int ByteRate, int BlockAlign, int BitsPerSample, byte[] Data);

    private static WavInfo ParseWav(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var offset = 12;
        WavInfo? result = null;
        var audioFormat = 0;
        var channels = 0;
        var sampleRate = 0;
        var byteRate = 0;
        var blockAlign = 0;
        var bits = 0;
        while (offset + 8 <= bytes.Length)
        {
            var chunkId = System.Text.Encoding.ASCII.GetString(bytes, offset, 4);
            var chunkSize = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset + 4));
            if (chunkId == "fmt ")
            {
                audioFormat = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(offset + 8));
                channels = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(offset + 10));
                sampleRate = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset + 12));
                byteRate = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset + 16));
                blockAlign = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(offset + 20));
                bits = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(offset + 22));
            }
            else if (chunkId == "data")
            {
                result = new WavInfo(audioFormat, channels, sampleRate, byteRate, blockAlign, bits,
                    bytes.AsSpan(offset + 8, (int)chunkSize).ToArray());
                break;
            }

            offset += 8 + (int)chunkSize + ((chunkSize & 1) != 0 ? 1 : 0);
        }

        return result ?? throw new InvalidDataException("dataチャンクが見つからない。");
    }

    private static short[] ReadPcm16(string path)
    {
        var data = ParseWav(path).Data;
        var result = new short[data.Length / sizeof(short)];
        for (var i = 0; i < result.Length; i++)
            result[i] = BinaryPrimitives.ReadInt16LittleEndian(data.AsSpan(i * sizeof(short)));
        return result;
    }
}
