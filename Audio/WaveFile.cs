using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace OtoShelf.Audio;

public readonly record struct WaveformPeak(float Minimum, float Maximum);

public sealed class WaveFile
{
    private const int MaximumPreviewBins = 8192;
    // 1段1秒表示（WaveformPanelの下限。表示範囲は重なり込みで最大1.8秒）でも
    // 表示ピクセル数を上回るよう524,288個とする。計算は最適化レビュー対応報告を参照。
    // 概要ピークへの集約が従来の全走査と一致するよう、8192の倍数に保つこと。
    private const int MaximumDetailedPreviewBins = 524_288;
    private const int MaximumFlacInitialCapacity = 16_777_216;
    private const int MaximumSamples = 256 * 1024 * 1024;

    private WaveFile(short channels, int sampleRate, short bitsPerSample, float[] samples, CancellationToken cancellationToken = default)
    {
        Channels = channels;
        SampleRate = sampleRate;
        BitsPerSample = bitsPerSample;
        Samples = samples;
        // サンプル走査は詳細ピーク生成の1回だけにし、概要ピークは詳細ピークから集約する。
        var detailedPeaks = CreatePreviewPeaks(samples, MaximumDetailedPreviewBins, cancellationToken);
        DetailedPreviewPeaks = detailedPeaks;
        PreviewPeaks = AggregatePreviewPeaks(detailedPeaks, MaximumPreviewBins);
    }

    public short Channels { get; }
    public int SampleRate { get; }
    public short BitsPerSample { get; }
    public float[] Samples { get; }
    public IReadOnlyList<WaveformPeak> PreviewPeaks { get; }
    public IReadOnlyList<WaveformPeak> DetailedPreviewPeaks { get; }
    public double DurationSeconds => (double)Samples.Length / SampleRate;

    public static WaveFile Load(string path) => Load(path, CancellationToken.None);

    /// <summary>
    /// 音声を読み込む。キャンセルされた場合はデコード途中で
    /// <see cref="OperationCanceledException"/> を投げて処理を止める。
    /// 呼び出し側はキャンセルを正常系として扱うこと。
    /// </summary>
    public static WaveFile Load(string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.Equals(Path.GetExtension(path), ".flac", StringComparison.OrdinalIgnoreCase))
            return LoadFlac(path, cancellationToken);

        using var stream = File.OpenRead(path);
        using var reader = new BinaryReader(stream);

        if (ReadAsciiFourCc(reader) != "RIFF")
            throw new InvalidDataException("WAVファイルではありません。");
        var riffSize = reader.ReadUInt32();
        if (riffSize < 4 || ReadAsciiFourCc(reader) != "WAVE")
            throw new InvalidDataException("WAVファイルではありません。");
        var riffEnd = 8L + riffSize;
        if (riffEnd > stream.Length)
            throw new InvalidDataException("WAVのRIFFサイズが不正です。");

        short audioFormat = 0;
        short channels = 0;
        int sampleRate = 0;
        int byteRate = 0;
        short bitsPerSample = 0;
        short blockAlign = 0;
        long dataOffset = -1;
        long dataLength = 0;

        while (stream.Position + 8 <= riffEnd)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var chunkId = ReadAsciiFourCc(reader);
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
                if (format is not (1 or 3))
                    throw new NotSupportedException("現在はPCM形式または32bit IEEE float形式のWAVのみ対応しています。");
                audioFormat = (short)format;
                if (channels is < 1 or > 2 || sampleRate <= 0 || byteRate <= 0)
                    throw new InvalidDataException("WAVのfmtチャンクに不正な値があります。");
                stream.Position += chunkSize - 16;
            }
            else if (chunkId == "data")
            {
                if (chunkSize > int.MaxValue)
                    throw new InvalidDataException("WAVのdataチャンクが2GBを超えているため読み込めません。");
                // dataチャンク全体をbyte[]へ読まず、位置と長さだけを記録して変換時にストリームから読む。
                // 複数のdataチャンクがある場合は従来どおり最後のものを採用する。
                dataOffset = stream.Position;
                dataLength = chunkSize;
                stream.Position += chunkSize;
            }
            else
            {
                stream.Position += chunkSize;
            }

            if ((chunkSize & 1) != 0 && stream.Position < riffEnd)
                stream.Position++;
        }

        if (channels is < 1 or > 2 || sampleRate <= 0 || dataOffset < 0)
            throw new InvalidDataException("WAVのフォーマット情報が不足しています。");
        if (audioFormat == 1 && bitsPerSample is not (8 or 16 or 24))
            throw new NotSupportedException("現在は8bit、16bit、24bit PCM WAVのみ対応しています。");
        if (audioFormat == 3 && bitsPerSample != 32)
            throw new NotSupportedException("現在は32bit IEEE float WAVのみ対応しています。");

        var bytesPerSample = bitsPerSample / 8;
        var frameSize = bytesPerSample * channels;
        if (blockAlign != frameSize || byteRate != (long)sampleRate * frameSize || dataLength == 0 || dataLength % frameSize != 0)
            throw new InvalidDataException("WAVのブロックサイズまたは音声データが不正です。");
        var frameCount = dataLength / frameSize;
        if (frameCount > MaximumSamples)
            throw new InvalidDataException("WAV音声が長すぎるため読み込めません。");
        var samples = new float[(int)frameCount];
        ConvertDataChunk(stream, dataOffset, dataLength, audioFormat, channels, bitsPerSample, bytesPerSample, frameSize, samples, cancellationToken);

        return new WaveFile(channels, sampleRate, bitsPerSample, samples, cancellationToken);
    }

    /// <summary>
    /// dataチャンクを固定長バッファで順に読み、モノラルfloat列へ変換する。
    /// dataチャンク全体のbyte[]は保持しない。変換式とエラー挙動は従来の全読込方式と同じ。
    /// </summary>
    private static void ConvertDataChunk(
        Stream stream,
        long dataOffset,
        long dataLength,
        short audioFormat,
        short channels,
        short bitsPerSample,
        int bytesPerSample,
        int frameSize,
        float[] samples,
        CancellationToken cancellationToken)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        try
        {
            stream.Position = dataOffset;
            var framesPerChunk = buffer.Length / frameSize;
            var remaining = dataLength;
            var frameIndex = 0;
            while (remaining > 0)
            {
                // 64KiB単位の読込ごとにキャンセルを確認し、デコードを実際に止める。
                cancellationToken.ThrowIfCancellationRequested();
                var byteCount = (int)Math.Min(remaining, (long)framesPerChunk * frameSize);
                try
                {
                    stream.ReadExactly(buffer.AsSpan(0, byteCount));
                }
                catch (EndOfStreamException)
                {
                    throw new InvalidDataException("WAVのdataチャンクが途中で終わっているため読み込めません。");
                }

                var framesInChunk = byteCount / frameSize;
                for (var frame = 0; frame < framesInChunk; frame++)
                {
                    var sum = 0f;
                    for (var channel = 0; channel < channels; channel++)
                    {
                        var offset = frame * frameSize + channel * bytesPerSample;
                        var value = (audioFormat, bitsPerSample) switch
                        {
                            (1, 8) => (buffer[offset] - 128) / 128f,
                            (1, 16) => BinaryPrimitives.ReadInt16LittleEndian(buffer.AsSpan(offset, 2)) / 32768f,
                            (1, 24) => ReadInt24LittleEndian(buffer.AsSpan(offset, 3)) / 8388608f,
                            (3, 32) => BinaryPrimitives.ReadSingleLittleEndian(buffer.AsSpan(offset, 4)),
                            _ => throw new NotSupportedException()
                        };
                        sum += float.IsFinite(value) ? value : 0f;
                    }
                    samples[frameIndex++] = sum / channels;
                }

                remaining -= byteCount;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static string ReadAsciiFourCc(BinaryReader reader)
    {
        var bytes = reader.ReadBytes(4);
        if (bytes.Length != 4)
            throw new InvalidDataException("WAVヘッダーが途中で終わっています。");
        return Encoding.ASCII.GetString(bytes);
    }

    private static WaveFile LoadFlac(string path, CancellationToken cancellationToken)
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
            var logicalBufferLength = 8192 * channelCount;
            var buffer = ArrayPool<float>.Shared.Rent(logicalBufferLength);
            var samples = new List<float>(EstimateFlacInitialCapacity(metadata.TotalSamples, path));
            try
            {
                while (true)
                {
                    // デコード読込ごとにキャンセルを確認する（1回あたり最大8192フレーム）。
                    cancellationToken.ThrowIfCancellationRequested();
                    var samplesRead = sampleProvider.Read(buffer, 0, logicalBufferLength);
                    if (samplesRead == 0)
                        break;
                    if (samplesRead % channelCount != 0)
                        throw new InvalidDataException("FLACのデコード結果が不完全な音声フレームで終わっています。");

                    var framesRead = samplesRead / channelCount;
                    if (samples.Count + framesRead > MaximumSamples)
                        throw new InvalidDataException("FLAC音声が長すぎるため読み込めません。");

                    for (var index = 0; index < samplesRead; index += channelCount)
                    {
                        var sum = 0f;
                        for (var channel = 0; channel < channelCount; channel++)
                        {
                            var value = buffer[index + channel];
                            sum += float.IsFinite(value) ? value : 0f;
                        }
                        samples.Add(sum / channelCount);
                    }
                }
            }
            finally
            {
                ArrayPool<float>.Shared.Return(buffer, clearArray: true);
            }

            if (samples.Count == 0)
                throw new InvalidDataException("FLACに音声サンプルがありません。");

            return new WaveFile(metadata.Channels, metadata.SampleRate, metadata.BitsPerSample, samples.ToArray(), cancellationToken);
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

    private static WaveformPeak[] CreatePreviewPeaks(float[] samples, int maximumBinCount, CancellationToken cancellationToken = default)
    {
        var binCount = Math.Min(maximumBinCount, samples.Length);
        var peaks = new WaveformPeak[binCount];
        for (var bin = 0; bin < binCount; bin++)
        {
            if ((bin & 0x3FF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            var start = (int)((long)bin * samples.Length / binCount);
            var end = (int)((long)(bin + 1) * samples.Length / binCount);
            var minimum = float.MaxValue;
            var maximum = float.MinValue;
            for (var index = start; index < end; index++)
            {
                var sample = float.IsFinite(samples[index]) ? samples[index] : 0f;
                minimum = Math.Min(minimum, sample);
                maximum = Math.Max(maximum, sample);
            }
            peaks[bin] = minimum == float.MaxValue
                ? new WaveformPeak(0f, 0f)
                : new WaveformPeak(minimum, maximum);
        }

        return peaks;
    }

    /// <summary>
    /// 詳細ピークから概要ピークを集約する。詳細ピークの上限が概要ピーク上限の倍数であり、
    /// サンプル数が詳細上限未満の場合は詳細ピークがサンプル単位になるため、
    /// 集約結果は従来のサンプル全走査による概要ピークと一致する。
    /// </summary>
    private static WaveformPeak[] AggregatePreviewPeaks(WaveformPeak[] detailedPeaks, int maximumBinCount)
    {
        var binCount = Math.Min(maximumBinCount, detailedPeaks.Length);
        var peaks = new WaveformPeak[binCount];
        for (var bin = 0; bin < binCount; bin++)
        {
            var start = (int)((long)bin * detailedPeaks.Length / binCount);
            var end = (int)((long)(bin + 1) * detailedPeaks.Length / binCount);
            var minimum = float.MaxValue;
            var maximum = float.MinValue;
            for (var index = start; index < end; index++)
            {
                minimum = Math.Min(minimum, detailedPeaks[index].Minimum);
                maximum = Math.Max(maximum, detailedPeaks[index].Maximum);
            }
            peaks[bin] = new WaveformPeak(minimum, maximum);
        }

        return peaks;
    }
}
