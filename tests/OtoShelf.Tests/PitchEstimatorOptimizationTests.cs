using System.Buffers.Binary;
using System.Text;
using OtoShelf.Audio;

namespace OtoShelf.Tests;

/// <summary>
/// PitchEstimator最適化（16kHz程度への間引き、自己相関の積和からのYIN差分導出、
/// Hann窓キャッシュ、ArrayPool化）後の等価性確認。
/// 旧実装との厳密一致は保証されないため、既知周波数の合成信号に対する
/// 許容誤差（セント単位）で判定する。1200セント = 1オクターブ。
/// </summary>
public sealed class PitchEstimatorOptimizationTests
{
    // 純音に対する許容誤差。既存テストの ±3Hz（440Hzで約12セント）や1%（約17セント）より緩い。
    private const double PureToneToleranceCents = 30;
    // 倍音・ノイズを含む信号に対する許容誤差。
    private const double NoisyToneToleranceCents = 50;

    [Theory]
    [InlineData(44100, 82.41)]
    [InlineData(44100, 110)]
    [InlineData(44100, 220)]
    [InlineData(44100, 440)]
    [InlineData(44100, 880)]
    [InlineData(48000, 82.41)]
    [InlineData(48000, 440)]
    [InlineData(48000, 880)]
    [InlineData(8000, 200)]
    [InlineData(96000, 440)]
    public void EstimatesPureToneWithinTolerance(int sampleRate, double expectedHz)
    {
        var wave = LoadTemporaryWave(CreateToneWave(sampleRate, 0.4, index => Math.Sin(2 * Math.PI * expectedHz * index / sampleRate)));

        var pitch = PitchEstimator.EstimatePitchHz(wave, 0, wave.DurationSeconds);

        Assert.NotNull(pitch);
        AssertWithinCents(expectedHz, pitch.Value, PureToneToleranceCents);
    }

    [Fact]
    public void EstimatesFundamentalWithStrongSecondHarmonic()
    {
        const int sampleRate = 48000;
        const double expectedHz = 180;
        var wave = LoadTemporaryWave(CreateToneWave(sampleRate, 0.4, index =>
        {
            var time = index / (double)sampleRate;
            return 0.18 * Math.Sin(2 * Math.PI * expectedHz * time)
                + 0.9 * Math.Sin(2 * Math.PI * expectedHz * 2 * time)
                + 0.45 * Math.Sin(2 * Math.PI * expectedHz * 3 * time);
        }));

        var pitch = PitchEstimator.EstimatePitchHz(wave, 0, wave.DurationSeconds);

        Assert.NotNull(pitch);
        AssertWithinCents(expectedHz, pitch.Value, NoisyToneToleranceCents);
    }

    [Fact]
    public void EstimatesToneWithEnvelopeAndNoise()
    {
        const int sampleRate = 44100;
        const double expectedHz = 220;
        var random = new Random(20261215);
        var noise = Enumerable.Range(0, (int)(sampleRate * 0.4)).Select(_ => random.NextDouble() * 2 - 1).ToArray();
        var wave = LoadTemporaryWave(CreateToneWave(sampleRate, 0.4, index =>
        {
            var time = index / (double)sampleRate;
            var envelope = 0.65 + 0.3 * Math.Sin(2 * Math.PI * 3 * time);
            var tone = Math.Sin(2 * Math.PI * expectedHz * time)
                + 0.4 * Math.Sin(2 * Math.PI * expectedHz * 2 * time);
            return (tone + 0.25 * noise[index]) * envelope;
        }));

        var pitch = PitchEstimator.EstimatePitchHz(wave, 0, wave.DurationSeconds);

        Assert.NotNull(pitch);
        AssertWithinCents(expectedHz, pitch.Value, NoisyToneToleranceCents);
    }

    [Fact]
    public void EstimatesPitchOfSubRange()
    {
        const int sampleRate = 44100;
        var wave = LoadTemporaryWave(CreateToneWave(sampleRate, 1.0, index =>
        {
            var frequency = index < sampleRate / 2 ? 220 : 330;
            return Math.Sin(2 * Math.PI * frequency * index / sampleRate);
        }));

        var firstHalf = PitchEstimator.EstimatePitchHz(wave, 0.05, 0.45);
        var secondHalf = PitchEstimator.EstimatePitchHz(wave, 0.55, 0.95);

        Assert.NotNull(firstHalf);
        Assert.NotNull(secondHalf);
        AssertWithinCents(220, firstHalf.Value, PureToneToleranceCents);
        AssertWithinCents(330, secondHalf.Value, PureToneToleranceCents);
    }

    [Fact]
    public void DoesNotEstimatePitchFromSilence()
    {
        var wave = LoadTemporaryWave(CreateToneWave(44100, 0.4, _ => 0));

        Assert.Null(PitchEstimator.EstimatePitchHz(wave, 0, wave.DurationSeconds));
        Assert.Empty(PitchEstimator.EstimatePitchContour(wave));
    }

    [Fact]
    public void DoesNotEstimatePitchFromWhiteNoise()
    {
        const int sampleRate = 44100;
        var random = new Random(12345);
        var noise = Enumerable.Range(0, (int)(sampleRate * 0.4)).Select(_ => random.NextDouble() * 2 - 1).ToArray();
        var wave = LoadTemporaryWave(CreateToneWave(sampleRate, 0.4, index => noise[index]));

        Assert.Null(PitchEstimator.EstimatePitchHz(wave, 0, wave.DurationSeconds));
    }

    [Fact]
    public void EstimatesPitchContourWithinTolerance()
    {
        const int sampleRate = 44100;
        const double expectedHz = 220;
        var wave = LoadTemporaryWave(CreateToneWave(sampleRate, 0.5, index =>
            Math.Sin(2 * Math.PI * expectedHz * index / sampleRate)));

        var contour = PitchEstimator.EstimatePitchContour(wave);

        Assert.NotEmpty(contour);
        Assert.All(contour, point =>
        {
            Assert.InRange(point.TimeSeconds, 0, wave.DurationSeconds);
            AssertWithinCents(expectedHz, point.FrequencyHz, PureToneToleranceCents);
        });
    }

    private static void AssertWithinCents(double expectedHz, double actualHz, double toleranceCents)
    {
        var cents = Math.Abs(1200 * Math.Log2(actualHz / expectedHz));
        Assert.True(cents <= toleranceCents, $"Expected {expectedHz} Hz ± {toleranceCents} cents, got {actualHz} Hz ({cents:F1} cents).");
    }

    private static byte[] CreateToneWave(int sampleRate, double durationSeconds, Func<int, double> sampleAt)
    {
        var sampleCount = (int)(sampleRate * durationSeconds);
        var data = new byte[sampleCount * sizeof(short)];
        for (var i = 0; i < sampleCount; i++)
        {
            var value = Math.Clamp(sampleAt(i), -1, 1);
            BinaryPrimitives.WriteInt16LittleEndian(
                data.AsSpan(i * sizeof(short), sizeof(short)),
                (short)(value * 24000));
        }

        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true))
        {
            writer.Write(Encoding.ASCII.GetBytes("RIFF"));
            writer.Write(0u);
            writer.Write(Encoding.ASCII.GetBytes("WAVE"));
            writer.Write(Encoding.ASCII.GetBytes("fmt "));
            writer.Write(16u);
            writer.Write((ushort)1);
            writer.Write((ushort)1);
            writer.Write(sampleRate);
            writer.Write(sampleRate * sizeof(short));
            writer.Write((ushort)sizeof(short));
            writer.Write((ushort)16);
            writer.Write(Encoding.ASCII.GetBytes("data"));
            writer.Write((uint)data.Length);
            writer.Write(data);
            if ((data.Length & 1) != 0)
                writer.Write((byte)0);
        }

        var result = stream.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(4, sizeof(uint)), (uint)(result.Length - 8));
        return result;
    }

    private static WaveFile LoadTemporaryWave(byte[] bytes)
    {
        var path = Path.Combine(Path.GetTempPath(), $"onsoDB-{Guid.NewGuid():N}.wav");
        try
        {
            File.WriteAllBytes(path, bytes);
            return WaveFile.Load(path);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}
