using System.Buffers;
using System.Buffers.Binary;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace OtoShelf.Audio;

public static class AudioRangeExporter
{
    private const int OutputBitsPerSample = 16;
    private const int BufferFrames = 16 * 1024;
    private const int EndToleranceFrames = 8192;

    public static void ExportPcm16(string sourcePath, string destinationPath, double startSeconds, double endSeconds)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        if (!double.IsFinite(startSeconds) || !double.IsFinite(endSeconds) || startSeconds < 0 || endSeconds <= startSeconds)
            throw new ArgumentOutOfRangeException(nameof(startSeconds), "書き出し範囲の開始・終了時刻が不正です。");

        var fullSourcePath = Path.GetFullPath(sourcePath);
        var fullDestinationPath = Path.GetFullPath(destinationPath);
        if (string.Equals(fullSourcePath, fullDestinationPath, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("元の音声ファイルには上書きできません。");
        if (!File.Exists(fullSourcePath))
            throw new FileNotFoundException("書き出し元の音声ファイルが見つかりません。", fullSourcePath);

        var outputDirectory = Path.GetDirectoryName(fullDestinationPath)
            ?? throw new ArgumentException("保存先フォルダーを判定できません。", nameof(destinationPath));
        Directory.CreateDirectory(outputDirectory);
        var temporaryPath = Path.Combine(outputDirectory, $".{Path.GetFileName(fullDestinationPath)}.{Guid.NewGuid():N}.tmp");

        try
        {
            WriteRange(fullSourcePath, temporaryPath, startSeconds, endSeconds);
            File.Move(temporaryPath, fullDestinationPath, true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
        }
    }

    private static void WriteRange(string sourcePath, string destinationPath, double startSeconds, double endSeconds)
    {
        using var reader = AudioFileReaderFactory.Open(sourcePath);
        var sampleProvider = new WaveToSampleProvider(reader);
        var sampleRate = reader.WaveFormat.SampleRate;
        var channels = reader.WaveFormat.Channels;
        if (sampleRate <= 0 || channels <= 0)
            throw new InvalidDataException("音声ファイルのサンプルレートまたはチャンネル数が不正です。");

        var firstFrame = (long)Math.Round(startSeconds * sampleRate, MidpointRounding.AwayFromZero);
        var lastFrame = (long)Math.Round(endSeconds * sampleRate, MidpointRounding.AwayFromZero);
        var totalFrames = (long)Math.Floor(reader.TotalTime.TotalSeconds * sampleRate);
        if (firstFrame < 0 || lastFrame <= firstFrame)
            throw new ArgumentOutOfRangeException(nameof(endSeconds), "書き出し範囲が音声の長さを超えています。");
        if (lastFrame > totalFrames)
        {
            if (lastFrame - totalFrames > EndToleranceFrames)
                throw new ArgumentOutOfRangeException(nameof(endSeconds), "書き出し範囲が音声の長さを超えています。");
            lastFrame = totalFrames;
            if (lastFrame <= firstFrame)
                throw new ArgumentOutOfRangeException(nameof(endSeconds), "書き出し範囲が音声の長さを超えています。");
        }

        var format = WaveFormat.CreateCustomFormat(
            WaveFormatEncoding.Pcm,
            sampleRate,
            channels,
            sampleRate * channels * (OutputBitsPerSample / 8),
            channels * (OutputBitsPerSample / 8),
            OutputBitsPerSample);
        var samplesRemaining = checked((lastFrame - firstFrame) * channels);
        // ステレオでは131,072バイト級のLOH割り当てになるため、プールから借りる。
        // 借りた配列は要求より大きい場合があるため、使用長は論理長で制限する。
        var logicalSampleCount = BufferFrames * channels;
        var sampleBuffer = ArrayPool<float>.Shared.Rent(logicalSampleCount);
        var byteBuffer = ArrayPool<byte>.Shared.Rent(logicalSampleCount * sizeof(short));
        try
        {
            reader.CurrentTime = TimeSpan.FromSeconds((double)firstFrame / sampleRate);
            using var writer = new WaveFileWriter(destinationPath, format);
            while (samplesRemaining > 0)
            {
                var requestedSamples = (int)Math.Min(logicalSampleCount, samplesRemaining);
                var samplesRead = sampleProvider.Read(sampleBuffer, 0, requestedSamples);
                if (samplesRead == 0)
                {
                    var remainingFrames = samplesRemaining / channels;
                    if (remainingFrames <= EndToleranceFrames)
                        break;
                    throw new EndOfStreamException("音声の終端が指定範囲より前に到達しました。");
                }

                for (var i = 0; i < samplesRead; i++)
                {
                    var sample = Math.Clamp(sampleBuffer[i], -1f, 1f);
                    var pcm = sample <= -1f
                        ? short.MinValue
                        : (short)Math.Round(sample * short.MaxValue, MidpointRounding.AwayFromZero);
                    BinaryPrimitives.WriteInt16LittleEndian(byteBuffer.AsSpan(i * sizeof(short), sizeof(short)), pcm);
                }

                writer.Write(byteBuffer, 0, samplesRead * sizeof(short));
                samplesRemaining -= samplesRead;
            }
        }
        finally
        {
            ArrayPool<float>.Shared.Return(sampleBuffer, clearArray: true);
            ArrayPool<byte>.Shared.Return(byteBuffer, clearArray: true);
        }
    }
}
