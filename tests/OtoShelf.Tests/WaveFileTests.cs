using System.Buffers.Binary;
using System.Text;
using OtoShelf.Audio;

namespace OtoShelf.Tests;

public sealed class WaveFileTests
{
    [Fact]
    public void LoadsPcmAndCalculatesDurationFromFrames()
    {
        var data = CreatePcmData(16384, 16384, -16384, -16384, 0, 0);
        var wave = LoadTemporaryWave(CreateWave(1, 2, 48000, 16, 4, 192000, data));

        Assert.Equal((short)2, wave.Channels);
        Assert.Equal(48000, wave.SampleRate);
        Assert.Equal((short)16, wave.BitsPerSample);
        Assert.Equal(3, wave.Samples.Length);
        Assert.Equal(3d / 48000, wave.DurationSeconds, 10);
        Assert.Equal(0.5f, wave.Samples[0], 5);
        Assert.Equal(-0.5f, wave.Samples[1], 5);
        Assert.Equal(0f, wave.Samples[2]);
    }

    [Fact]
    public void LoadsSigned24BitPcmSamples()
    {
        var data = CreatePcm24Data(0x7fffff, -8388608, 0);
        var wave = LoadTemporaryWave(CreateWave(1, 1, 48000, 24, 3, 144000, data));

        Assert.Equal((short)24, wave.BitsPerSample);
        Assert.Equal(1, wave.Channels);
        Assert.Equal(1f, wave.Samples[0], 5);
        Assert.Equal(-1f, wave.Samples[1], 5);
        Assert.Equal(0f, wave.Samples[2], 5);
    }

    [Fact]
    public void CreatesBoundedPreviewPeaksThatPreserveExtremes()
    {
        var samples = new short[16384];
        samples[0] = 32767;
        samples[1] = short.MinValue;
        var wave = LoadTemporaryWave(CreateWave(1, 1, 48000, 16, 2, 96000, CreatePcmData(samples)));

        Assert.Equal(8192, wave.PreviewPeaks.Count);
        Assert.Equal(samples.Length, wave.DetailedPreviewPeaks.Count);
        Assert.Equal(short.MinValue / 32768f, wave.PreviewPeaks[0].Minimum);
        Assert.Equal(32767 / 32768f, wave.PreviewPeaks[0].Maximum);
        Assert.Equal(32767 / 32768f, wave.DetailedPreviewPeaks[0].Maximum);
        Assert.Equal(short.MinValue / 32768f, wave.DetailedPreviewPeaks[1].Minimum);
        Assert.Equal(short.MinValue / 32768f, wave.DetailedPreviewPeaks[1].Maximum);
        Assert.Equal(0f, wave.PreviewPeaks[^1].Minimum);
        Assert.Equal(0f, wave.PreviewPeaks[^1].Maximum);
    }

    [Fact]
    public void RendersDetailedWaveformPeaksInTheWaveformPanel()
    {
        var samples = Enumerable.Range(0, 2048)
            .Select(index => (short)(Math.Sin(2 * Math.PI * index / 32) * 16000))
            .ToArray();
        var wave = LoadTemporaryWave(CreateWave(1, 1, 48000, 16, 2, 96000, CreatePcmData(samples)));
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var panel = new WaveformPanel { Size = new Size(320, 160) };
                panel.SetWave(wave);
                using var bitmap = new Bitmap(panel.Size.Width, panel.Size.Height);
                panel.DrawToBitmap(bitmap, new Rectangle(Point.Empty, panel.Size));

                var bluePixels = 0;
                for (var y = 0; y < bitmap.Height; y++)
                for (var x = 0; x < bitmap.Width; x++)
                {
                    var color = bitmap.GetPixel(x, y);
                    if (color.B > color.R + 20)
                        bluePixels++;
                }

                if (bluePixels == 0)
                    throw new InvalidOperationException("The waveform envelope was not rendered.");
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "The STA test thread did not finish within 30 seconds.");

        Assert.Null(failure);
    }

    [Fact]
    public void CreatesWaveformThumbnailFromAudioFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"onsoDB-thumbnail-{Guid.NewGuid():N}.wav");
        File.WriteAllBytes(
            path,
            CreateWave(1, 1, 48000, 16, 2, 96000, CreatePcmData(32767, -16384, -8192, 8192)));
        try
        {
            var peaks = AudioWaveformThumbnail.Load(path, binCount: 2);

            Assert.Equal(2, peaks.Length);
            Assert.InRange(peaks[0].Minimum, -0.5f, -0.49f);
            Assert.InRange(peaks[0].Maximum, 0.99f, 1f);
            Assert.InRange(peaks[1].Minimum, -0.25f, -0.24f);
            Assert.InRange(peaks[1].Maximum, 0.24f, 0.25f);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ScansNestedWavFilesAndReportsMetadataAndUnsupportedFormats()
    {
        var root = Path.Combine(Path.GetTempPath(), $"onsoDB-library-{Guid.NewGuid():N}");
        var nested = Path.Combine(root, "nested");
        Directory.CreateDirectory(nested);
        try
        {
            File.WriteAllBytes(
                Path.Combine(root, "voice.wav"),
                CreateWave(1, 1, 48000, 16, 2, 96000, CreatePcmData(0, 0)));
            File.WriteAllBytes(
                Path.Combine(root, "voice24.wav"),
                CreateWave(1, 1, 48000, 24, 3, 144000, new byte[6]));
            File.WriteAllBytes(
                Path.Combine(nested, "unsupported.wav"),
                CreateWave(1, 1, 48000, 32, 4, 192000, new byte[] { 0, 0, 0, 0 }));
            File.WriteAllText(Path.Combine(root, "notes.txt"), "not audio");

            var result = AudioLibraryScanner.Scan(root);

            Assert.Equal(3, result.Sources.Count);
            var supported = Assert.Single(result.Sources.Where(source => source.FileName == "voice"));
            Assert.True(supported.IsSupported);
            Assert.Equal(48000, supported.SampleRate);
            Assert.Equal(16, supported.BitsPerSample);
            Assert.Equal(1, supported.Channels);
            Assert.NotNull(supported.DurationSeconds);
            Assert.Equal(2d / 48000, supported.DurationSeconds.Value, 10);

            var supported24Bit = Assert.Single(result.Sources.Where(source => source.FileName == "voice24"));
            Assert.True(supported24Bit.IsSupported);
            Assert.Equal(24, supported24Bit.BitsPerSample);

            var unsupported = Assert.Single(result.Sources.Where(source => source.FileName == "unsupported"));
            Assert.False(unsupported.IsSupported);
            Assert.Equal("非対応形式", unsupported.StatusMessage);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void RejectsDataThatEndsInPartialAudioFrame()
    {
        var wav = CreateWave(1, 2, 48000, 16, 4, 192000, new byte[] { 0, 0, 0 });

        Assert.Throws<InvalidDataException>(() => LoadTemporaryWave(wav));
    }

    [Fact]
    public void RejectsInconsistentBlockAlignment()
    {
        var wav = CreateWave(1, 2, 48000, 16, 2, 96000, new byte[] { 0, 0, 0, 0 });

        Assert.Throws<InvalidDataException>(() => LoadTemporaryWave(wav));
    }

    [Fact]
    public void RejectsCompressedWavFormat()
    {
        var wav = CreateWave(3, 1, 48000, 16, 2, 96000, new byte[] { 0, 0 });

        Assert.Throws<NotSupportedException>(() => LoadTemporaryWave(wav));
    }

    [Fact]
    public void RejectsWavExceedingMaximumSamples()
    {
        // 上限（256Mフレーム）を超える data チャンクをヘッダーで宣言する。
        // 上限検査は音声データの読み込みより前に走るため、実データは不要で、
        // SetLength で長さだけを伸ばしたファイルで検証できる。
        const int sampleRate = 48000;
        const long frameCount = 256L * 1024 * 1024 + 1;
        var path = Path.Combine(Path.GetTempPath(), $"onsoDB-{Guid.NewGuid():N}.wav");
        try
        {
            using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
            using (var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true))
            {
                // 8bit モノラルは 1 フレーム 1 バイト。riffSize はファイル長 - 8。
                writer.Write(Encoding.ASCII.GetBytes("RIFF"));
                writer.Write((uint)(36 + frameCount));
                writer.Write(Encoding.ASCII.GetBytes("WAVE"));
                writer.Write(Encoding.ASCII.GetBytes("fmt "));
                writer.Write(16u);
                writer.Write((ushort)1);
                writer.Write((ushort)1);
                writer.Write(sampleRate);
                writer.Write(sampleRate);
                writer.Write((ushort)1);
                writer.Write((ushort)8);
                writer.Write(Encoding.ASCII.GetBytes("data"));
                writer.Write((uint)frameCount);
            }
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Write))
                stream.SetLength(44 + frameCount);

            Assert.Throws<InvalidDataException>(() => WaveFile.Load(path));
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void EstimatesPitchOf440HzTone()
    {
        const int sampleRate = 44100;
        var samples = Enumerable.Range(0, sampleRate / 10)
            .Select(i => (short)(Math.Sin(2 * Math.PI * 440 * i / sampleRate) * 24000))
            .ToArray();
        var wave = LoadTemporaryWave(CreateWave(1, 1, sampleRate, 16, 2, sampleRate * 2, CreatePcmData(samples)));

        var pitch = PitchEstimator.EstimatePitchHz(wave, 0, wave.DurationSeconds);

        Assert.NotNull(pitch);
        Assert.InRange(pitch.Value, 438, 442);
    }

    [Fact]
    [Trait("Category", "RealAudio")]
    public void DecodesOptionalFlacAndExportsItsSelectedRange()
    {
        var flacPath = Environment.GetEnvironmentVariable("ONSO_TEST_FLAC_FILE");
        if (string.IsNullOrWhiteSpace(flacPath))
            return;

        var wave = WaveFile.Load(flacPath);
        Assert.InRange(wave.Channels, (short)1, (short)2);
        Assert.True(wave.SampleRate > 0);
        Assert.InRange(wave.BitsPerSample, (short)4, (short)32);
        Assert.NotEmpty(wave.Samples);

        var source = AudioLibraryScanner.Scan(Path.GetDirectoryName(Path.GetFullPath(flacPath))!)
            .Sources
            .Single(candidate => string.Equals(candidate.ResolvedPath, Path.GetFullPath(flacPath), StringComparison.OrdinalIgnoreCase));
        Assert.True(source.IsSupported);

        var outputDirectory = Path.Combine(Path.GetTempPath(), $"onsoDB-flac-{Guid.NewGuid():N}");
        Directory.CreateDirectory(outputDirectory);
        var outputPath = Path.Combine(outputDirectory, "range.wav");
        try
        {
            var start = Math.Min(0.1, wave.DurationSeconds / 4);
            var end = Math.Min(wave.DurationSeconds, Math.Max(start + 0.02, wave.DurationSeconds * 0.8));
            AudioRangeExporter.ExportPcm16(flacPath, outputPath, start, end);

            var exported = WaveFile.Load(outputPath);
            Assert.InRange(Math.Abs(exported.DurationSeconds - (end - start)), 0, 1d / wave.SampleRate);
        }
        finally
        {
            Directory.Delete(outputDirectory, recursive: true);
        }
    }

    [Fact]
    public void DoesNotEstimatePitchFromSilence()
    {
        const int sampleRate = 44100;
        var wave = LoadTemporaryWave(CreateWave(1, 1, sampleRate, 16, 2, sampleRate * 2, CreatePcmData(new short[sampleRate / 10])));

        Assert.Null(PitchEstimator.EstimatePitchHz(wave, 0, wave.DurationSeconds));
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

    private static byte[] CreatePcmData(params short[] samples)
    {
        var bytes = new byte[samples.Length * sizeof(short)];
        for (var i = 0; i < samples.Length; i++)
            BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * sizeof(short), sizeof(short)), samples[i]);
        return bytes;
    }

    private static byte[] CreatePcm24Data(params int[] samples)
    {
        var bytes = new byte[samples.Length * 3];
        for (var i = 0; i < samples.Length; i++)
        {
            var sample = unchecked((uint)samples[i]);
            bytes[i * 3] = (byte)sample;
            bytes[i * 3 + 1] = (byte)(sample >> 8);
            bytes[i * 3 + 2] = (byte)(sample >> 16);
        }
        return bytes;
    }

    private static byte[] CreateWave(
        ushort format,
        ushort channels,
        int sampleRate,
        ushort bitsPerSample,
        ushort blockAlign,
        int byteRate,
        byte[] data)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true))
        {
            writer.Write(Encoding.ASCII.GetBytes("RIFF"));
            writer.Write(0u);
            writer.Write(Encoding.ASCII.GetBytes("WAVE"));
            writer.Write(Encoding.ASCII.GetBytes("fmt "));
            writer.Write(16u);
            writer.Write(format);
            writer.Write(channels);
            writer.Write(sampleRate);
            writer.Write(byteRate);
            writer.Write(blockAlign);
            writer.Write(bitsPerSample);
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
}
