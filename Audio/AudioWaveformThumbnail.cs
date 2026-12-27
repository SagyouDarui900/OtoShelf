using NAudio.Wave.SampleProviders;

namespace OtoShelf.Audio;

public static class AudioWaveformThumbnail
{
    public static WaveformPeak[] Load(
        string path,
        int binCount = 128,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (binCount < 1)
            throw new ArgumentOutOfRangeException(nameof(binCount));

        using var reader = AudioFileReaderFactory.Open(path);
        var channelCount = reader.WaveFormat.Channels;
        var sampleRate = reader.WaveFormat.SampleRate;
        if (channelCount is < 1 or > 2 || sampleRate <= 0)
            throw new NotSupportedException("波形サムネイルはモノラルまたはステレオ音声に対応しています。");

        var estimatedFrames = Math.Max(1L, (long)Math.Ceiling(reader.TotalTime.TotalSeconds * sampleRate));
        var minimums = Enumerable.Repeat(float.MaxValue, binCount).ToArray();
        var maximums = Enumerable.Repeat(float.MinValue, binCount).ToArray();
        var sampleProvider = new WaveToSampleProvider(reader);
        var buffer = new float[8192 * channelCount];
        long framesRead = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var samplesRead = sampleProvider.Read(buffer, 0, buffer.Length);
            if (samplesRead == 0)
                break;
            if (samplesRead % channelCount != 0)
                throw new InvalidDataException("波形サムネイルの音声フレームが不完全です。");

            var framesInBuffer = samplesRead / channelCount;
            for (var frame = 0; frame < framesInBuffer; frame++)
            {
                var frameMinimum = float.MaxValue;
                var frameMaximum = float.MinValue;
                for (var channel = 0; channel < channelCount; channel++)
                {
                    var rawSample = buffer[frame * channelCount + channel];
                    var sample = float.IsFinite(rawSample) ? rawSample : 0f;
                    frameMinimum = Math.Min(frameMinimum, sample);
                    frameMaximum = Math.Max(frameMaximum, sample);
                }
                var frameIndex = framesRead + frame;
                var bin = (int)Math.Min(binCount - 1L, frameIndex * binCount / estimatedFrames);
                minimums[bin] = Math.Min(minimums[bin], frameMinimum);
                maximums[bin] = Math.Max(maximums[bin], frameMaximum);
            }

            framesRead += framesInBuffer;
        }

        if (framesRead == 0)
            throw new InvalidDataException("音声にサンプルがありません。");

        var peaks = new WaveformPeak[binCount];
        for (var bin = 0; bin < binCount; bin++)
        {
            peaks[bin] = minimums[bin] == float.MaxValue
                ? new WaveformPeak(0, 0)
                : new WaveformPeak(minimums[bin], maximums[bin]);
        }

        return peaks;
    }
}
