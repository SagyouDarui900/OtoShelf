using System.Buffers.Binary;
using System.Runtime.InteropServices;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace OnsoDb.Audio;

public readonly record struct WaveformPeak(float Minimum, float Maximum);

public sealed class WaveFile
{
    private const int MaximumPreviewBins = 8192;
    private const int MaximumDetailedPreviewBins = 1_048_576;
    private const int MaximumFlacInitialCapacity = 16_777_216;

    private WaveFile(short channels, int sampleRate, short bitsPerSample, float[] samples)
    {
        Channels = channels;
        SampleRate = sampleRate;
        BitsPerSample = bitsPerSample;
        Samples = samples;
        PreviewPeaks = CreatePreviewPeaks(samples, MaximumPreviewBins);
        DetailedPreviewPeaks = CreatePreviewPeaks(samples, MaximumDetailedPreviewBins);
    }

    public short Channels { get; }
    public int SampleRate { get; }
    public short BitsPerSample { get; }
    public float[] Samples { get; }
    public IReadOnlyList<WaveformPeak> PreviewPeaks { get; }
    public IReadOnlyList<WaveformPeak> DetailedPreviewPeaks { get; }
    public double DurationSeconds => (double)Samples.Length / SampleRate;

    public static WaveFile Load(string path)
    {
        if (string.Equals(Path.GetExtension(path), ".flac", StringComparison.OrdinalIgnoreCase))
            return LoadFlac(path);

        using var stream = File.OpenRead(path);
        using var reader = new BinaryReader(stream);

        if (new string(reader.ReadChars(4)) != "RIFF")
            throw new InvalidDataException("WAVファイルではありません。");
        var riffSize = reader.ReadUInt32();
        if (riffSize < 4 || new string(reader.ReadChars(4)) != "WAVE")
            throw new InvalidDataException("WAVファイルではありません。");
        var riffEnd = 8L + riffSize;
        if (riffEnd > stream.Length)
            throw new InvalidDataException("WAVのRIFFサイズが不正です。");

        short channels = 0;
        int sampleRate = 0;
        int byteRate = 0;
        short bitsPerSample = 0;
        short blockAlign = 0;
        byte[]? data = null;

        while (stream.Position + 8 <= riffEnd)
        {
            var chunkId = new string(reader.ReadChars(4));
            var chunkSize = reader.ReadUInt32();
            if (chunkSize > riffEnd - stream.Position)
                throw new InvalidDataException("WAVチャンクのサイズが不正です。");

            if (chunkId == "fmt ")
            {
                if (chunkSize < 16)
                    throw new InvalidDataException("WAVのfmtチャンクが不正です。");
                var format = reader.ReadUInt16();
                channels = reader.ReadInt16();
                sampleRate = reader.ReadInt32();
                byteRate = reader.ReadInt32();
                blockAlign = reader.ReadInt16();
                bitsPerSample = reader.ReadInt16();
                if (format != 1)
                    throw new NotSupportedException("現在はPCM形式のWAVのみ対応しています。");
                if (channels is < 1 or > 2 || sampleRate <= 0 || byteRate <= 0)
                    throw new InvalidDataException("WAVのfmtチャンクに不正な値があります。");
                stream.Position += chunkSize - 16;
            }
            else if (chunkId == "data")
            {
                if (chunkSize > int.MaxValue)
                    throw new InvalidDataException("WAVのdataチャンクが2GBを超えているため読み込めません。");
                data = reader.ReadBytes((int)chunkSize);
                if (data.Length != chunkSize)
                    throw new InvalidDataException("WAVのdataチャンクが途中で終わっているため読み込めません。");
            }
            else
            {
                stream.Position += chunkSize;
            }

            if ((chunkSize & 1) != 0 && stream.Position < riffEnd)
                stream.Position++;
        }

        if (channels is < 1 or > 2 || sampleRate <= 0 || data is null)
            throw new InvalidDataException("WAVのフォーマット情報が不足しています。");
        if (bitsPerSample is not (8 or 16 or 24))
            throw new NotSupportedException("現在は8bit、16bit、24bit PCM WAVのみ対応しています。");

        var bytesPerSample = bitsPerSample / 8;
        var frameSize = bytesPerSample * channels;
        if (blockAlign != frameSize || byteRate != (long)sampleRate * frameSize || data.Length == 0 || data.Length % frameSize != 0)
            throw new InvalidDataException("WAVのブロックサイズまたは音声データが不正です。");
        var frameCount = data.Length / frameSize;
        var samples = new float[frameCount];
        for (var frame = 0; frame < frameCount; frame++)
        {
            var sum = 0f;
            for (var channel = 0; channel < channels; channel++)
            {
                var offset = frame * frameSize + channel * bytesPerSample;
                sum += bitsPerSample switch
                {
                    8 => (data[offset] - 128) / 128f,
                    16 => BinaryPrimitives.ReadInt16LittleEndian(data.AsSpan(offset, 2)) / 32768f,
                    24 => ReadInt24LittleEndian(data.AsSpan(offset, 3)) / 8388608f,
                    _ => throw new NotSupportedException()
                };
            }
            samples[frame] = sum / channels;
        }

        return new WaveFile(channels, sampleRate, bitsPerSample, samples);
    }

    private static WaveFile LoadFlac(string path)
    {
        var metadata = FlacMetadata.Read(path);
        if (metadata.Channels is < 1 or > 2)
            throw new NotSupportedException("現在はモノラルまたはステレオ音声のみ対応しています。");

        try
        {
            using var reader = AudioFileReaderFactory.Open(path);
            if (reader.WaveFormat.SampleRate != metadata.SampleRate
                || reader.WaveFormat.Channels != metadata.Channels)
                throw new InvalidDataException("FLACのヘッダーとデコードされた音声形式が一致しません。");

            var sampleProvider = new WaveToSampleProvider(reader);
            var channelCount = reader.WaveFormat.Channels;
            var buffer = new float[8192 * channelCount];
            var samples = new List<float>(EstimateFlacInitialCapacity(metadata.TotalSamples, path));
            while (true)
            {
                var samplesRead = sampleProvider.Read(buffer, 0, buffer.Length);
                if (samplesRead == 0)
                    break;
                if (samplesRead % channelCount != 0)
                    throw new InvalidDataException("FLACのデコード結果が不完全な音声フレームで終わっています。");

                for (var index = 0; index < samplesRead; index += channelCount)
                {
                    var sum = 0f;
                    for (var channel = 0; channel < channelCount; channel++)
                        sum += buffer[index + channel];
                    samples.Add(sum / channelCount);
                }
            }

            if (samples.Count == 0)
                throw new InvalidDataException("FLACに音声サンプルがありません。");

            return new WaveFile(metadata.Channels, metadata.SampleRate, metadata.BitsPerSample, samples.ToArray());
        }
        catch (COMException ex)
        {
            throw new NotSupportedException("このWindows環境ではFLAC音声をデコードできません。", ex);
        }
    }

    private static int EstimateFlacInitialCapacity(ulong totalSamples, string path)
    {
        if (totalSamples == 0)
            return 0;

        // TotalSamples はフレーム数（モノラル化後の samples の要素数と一致する）で、0 は不明を表す。
        // 初期容量はファイルサイズ（1フレーム=1バイト換算）と固定上限でも抑える。高圧縮な無音区間では
        // 実フレーム数がファイルサイズを超える場合があるが、不足分は List が拡張するため結果は変わらない。
        // 異常な TotalSamples による巨大確保を防ぐための上限である。
        var fileLength = new FileInfo(path).Length;
        var byFileSize = fileLength <= 0 ? 0UL : (ulong)fileLength;
        var capped = Math.Min(totalSamples, byFileSize);
        return capped > MaximumFlacInitialCapacity ? MaximumFlacInitialCapacity : (int)capped;
    }

    private static int ReadInt24LittleEndian(ReadOnlySpan<byte> bytes)
    {
        var value = bytes[0] | (bytes[1] << 8) | (bytes[2] << 16);
        return (value & 0x800000) == 0 ? value : value | unchecked((int)0xff000000);
    }

    private static WaveformPeak[] CreatePreviewPeaks(float[] samples, int maximumBinCount)
    {
        var binCount = Math.Min(maximumBinCount, samples.Length);
        var peaks = new WaveformPeak[binCount];
        for (var bin = 0; bin < binCount; bin++)
        {
            var start = (int)((long)bin * samples.Length / binCount);
            var end = (int)((long)(bin + 1) * samples.Length / binCount);
            var minimum = float.MaxValue;
            var maximum = float.MinValue;
            for (var index = start; index < end; index++)
            {
                minimum = Math.Min(minimum, samples[index]);
                maximum = Math.Max(maximum, samples[index]);
            }
            peaks[bin] = new WaveformPeak(minimum, maximum);
        }

        return peaks;
    }
}
