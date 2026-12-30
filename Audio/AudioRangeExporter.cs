using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using OtoShelf.Models;

namespace OtoShelf.Audio;

/// <summary>
/// 切り出しWAVの書き出し条件。フェード長（ミリ秒）、ゼロクロス吸着の有無、
/// 出力形式（16/24はPCM、32はIEEE float）を持つ。
/// </summary>
public sealed record ClipExportOptions(int FadeMilliseconds, bool SnapToZeroCrossing, int OutputBits)
{
    /// <summary>従来動作（フェードなし、吸着なし、16bit PCM）。</summary>
    public static ClipExportOptions Legacy { get; } = new(0, false, 16);

    public static ClipExportOptions FromSettings(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return new ClipExportOptions(settings.ClipFadeMilliseconds, settings.ClipSnapToZeroCrossing, settings.ClipOutputBits);
    }

    internal int NormalizedFadeMilliseconds => Math.Clamp(FadeMilliseconds, AppSettings.MinClipFadeMilliseconds, AppSettings.MaxClipFadeMilliseconds);

    internal int NormalizedOutputBits => OutputBits is 24 or 32 ? OutputBits : AppSettings.DefaultClipOutputBits;
}

public static class AudioRangeExporter
{
    private const int BufferFrames = 16 * 1024;
    /// <summary>書き出しで対応するチャンネル数の上限。通常のマルチチャンネル（32ch まで）に余裕を持たせた値。</summary>
    private const int MaxSupportedChannels = 64;
    private const int EndToleranceFrames = 8192;

    /// <summary>ゼロクロス吸着で境界を動かせる最大幅（秒）。</summary>
    internal const double ZeroCrossingSnapWindowSeconds = 0.002;

    public static void ExportPcm16(string sourcePath, string destinationPath, double startSeconds, double endSeconds) =>
        Export(sourcePath, destinationPath, startSeconds, endSeconds, ClipExportOptions.Legacy);

    public static void Export(string sourcePath, string destinationPath, double startSeconds, double endSeconds, ClipExportOptions options)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        ArgumentNullException.ThrowIfNull(options);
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
            WriteRange(fullSourcePath, temporaryPath, startSeconds, endSeconds, options);
            File.Move(temporaryPath, fullDestinationPath, true);
        }
        finally
        {
            try
            {
                if (File.Exists(temporaryPath))
                    File.Delete(temporaryPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.Write(AppLogCategories.ClipExportCleanup, ex, $"一時ファイルを削除できませんでした: {temporaryPath}");
            }
        }
    }

    private static void WriteRange(string sourcePath, string destinationPath, double startSeconds, double endSeconds, ClipExportOptions options)
    {
        using var reader = AudioFileReaderFactory.Open(sourcePath);
        var sampleProvider = new WaveToSampleProvider(reader);
        var sampleRate = reader.WaveFormat.SampleRate;
        var channels = reader.WaveFormat.Channels;
        if (sampleRate <= 0 || channels <= 0)
            throw new InvalidDataException("音声ファイルのサンプルレートまたはチャンネル数が不正です。");
        if (channels > MaxSupportedChannels)
            throw new InvalidDataException("音声ファイルのチャンネル数が対応範囲外です。");
        // チャンネル数・サンプルレートが病的な値だと、バイトレート計算（int）の checked が
        // OverflowException になる。long で先に範囲を確認する。
        if ((long)sampleRate * channels * 4 > int.MaxValue)
            throw new InvalidDataException("音声ファイルのサンプルレートまたはチャンネル数が対応範囲外です。");

        var firstFrame = (long)Math.Round(startSeconds * sampleRate, MidpointRounding.AwayFromZero);
        var lastFrame = (long)Math.Round(endSeconds * sampleRate, MidpointRounding.AwayFromZero);
        var totalFrames = (long)Math.Floor(reader.TotalTime.TotalSeconds * sampleRate);
        if (firstFrame < 0 || firstFrame >= totalFrames)
            throw new ArgumentOutOfRangeException(nameof(endSeconds), "書き出し範囲が音声の長さを超えています。");
        if (lastFrame <= firstFrame)
            throw new ArgumentOutOfRangeException(nameof(endSeconds), "切り出し範囲が1フレーム未満です。範囲を広げてください。");
        if (lastFrame > totalFrames)
        {
            if (lastFrame - totalFrames > EndToleranceFrames)
                throw new ArgumentOutOfRangeException(nameof(endSeconds), "書き出し範囲が音声の長さを超えています。");
            lastFrame = totalFrames;
            if (lastFrame <= firstFrame)
                throw new ArgumentOutOfRangeException(nameof(endSeconds), "書き出し範囲が音声の長さを超えています。");
        }

        if (options.SnapToZeroCrossing)
            (firstFrame, lastFrame) = SnapBoundariesToZeroCrossings(reader, sampleProvider, firstFrame, lastFrame, totalFrames, sampleRate, channels);

        var clipFrames = lastFrame - firstFrame;
        var fadeFrames = ComputeFadeFrames(options.NormalizedFadeMilliseconds, sampleRate, clipFrames);
        var outputBits = options.NormalizedOutputBits;
        var bytesPerSample = outputBits / 8;
        var format = outputBits == 32
            ? WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels)
            : WaveFormat.CreateCustomFormat(
                WaveFormatEncoding.Pcm,
                sampleRate,
                channels,
                checked(sampleRate * channels * bytesPerSample),
                checked(channels * bytesPerSample),
                outputBits);
        var samplesRemaining = checked(clipFrames * channels);
        // ステレオでは131,072バイト級のLOH割り当てになるため、プールから借りる。
        // 借りた配列は要求より大きい場合があるため、使用長は論理長で制限する。
        var logicalSampleCount = BufferFrames * channels;
        var sampleBuffer = ArrayPool<float>.Shared.Rent(logicalSampleCount);
        var byteBuffer = ArrayPool<byte>.Shared.Rent(logicalSampleCount * bytesPerSample);
        try
        {
            SeekToFrame(reader, sampleProvider, firstFrame, channels);
            using var writer = new WaveFileWriter(destinationPath, format);
            var frameIndex = 0L;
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

                if (samplesRead % channels != 0)
                    throw new InvalidDataException("音声のデコード結果が不完全なフレームで終わっています。");

                for (var i = 0; i < samplesRead; i++)
                {
                    var gain = ComputeFadeGain(frameIndex + i / channels, clipFrames, fadeFrames);
                    var raw = float.IsFinite(sampleBuffer[i]) ? sampleBuffer[i] : 0f;
                    var sample = gain >= 1.0 ? raw : (float)(raw * gain);
                    WriteSample(byteBuffer, i * bytesPerSample, sample, outputBits);
                }

                writer.Write(byteBuffer, 0, samplesRead * bytesPerSample);
                samplesRemaining -= samplesRead;
                frameIndex += samplesRead / channels;
            }
        }
        finally
        {
            ArrayPool<float>.Shared.Return(sampleBuffer, clearArray: true);
            ArrayPool<byte>.Shared.Return(byteBuffer, clearArray: true);
        }
    }

    private static void WriteSample(byte[] buffer, int offset, float sample, int outputBits)
    {
        switch (outputBits)
        {
            case 24:
            {
                var clamped = Math.Clamp(sample, -1f, 1f);
                var pcm = clamped <= -1f
                    ? -8388608
                    : (int)Math.Round(clamped * 8388607.0, MidpointRounding.AwayFromZero);
                buffer[offset] = (byte)(pcm & 0xFF);
                buffer[offset + 1] = (byte)((pcm >> 8) & 0xFF);
                buffer[offset + 2] = (byte)((pcm >> 16) & 0xFF);
                break;
            }
            case 32:
                BinaryPrimitives.WriteSingleLittleEndian(
                    buffer.AsSpan(offset, sizeof(float)),
                    float.IsFinite(sample) ? sample : 0f);
                break;
            default:
            {
                var clamped = Math.Clamp(sample, -1f, 1f);
                var pcm = clamped <= -1f
                    ? short.MinValue
                    : (short)Math.Round(clamped * short.MaxValue, MidpointRounding.AwayFromZero);
                BinaryPrimitives.WriteInt16LittleEndian(buffer.AsSpan(offset, sizeof(short)), pcm);
                break;
            }
        }
    }

    /// <summary>
    /// フェード長（フレーム）。設定値をフレーム換算し、クリップ長の半分を超えないようにする。
    /// </summary>
    internal static long ComputeFadeFrames(int fadeMilliseconds, int sampleRate, long clipFrames)
    {
        if (fadeMilliseconds <= 0 || sampleRate <= 0 || clipFrames <= 0)
            return 0;
        var requested = (long)Math.Round(fadeMilliseconds / 1000.0 * sampleRate, MidpointRounding.AwayFromZero);
        return Math.Min(requested, clipFrames / 2);
    }

    /// <summary>
    /// クリップ内フレーム位置に対する raised cosine フェードのゲイン（0〜1）。
    /// 先頭フレームと末尾フレームは0、フェード区間外は1になる。
    /// </summary>
    internal static double ComputeFadeGain(long frameIndex, long clipFrames, long fadeFrames)
    {
        if (fadeFrames <= 0 || clipFrames <= 0)
            return 1.0;

        var gain = 1.0;
        if (frameIndex < fadeFrames)
            gain = Math.Min(gain, 0.5 - 0.5 * Math.Cos(Math.PI * frameIndex / fadeFrames));
        var fromEnd = clipFrames - 1 - frameIndex;
        if (fromEnd < fadeFrames)
            gain = Math.Min(gain, 0.5 - 0.5 * Math.Cos(Math.PI * fromEnd / fadeFrames));
        return gain;
    }

    /// <summary>
    /// 開始・終了フレームを±2ms以内の最も近いゼロクロスへ寄せる。
    /// 吸着後に終了≦開始になる場合は両方とも吸着しない。
    /// 境界周辺の読み込みに失敗した境界は吸着しない（長い範囲でも読み込みは境界周辺だけである）。
    /// </summary>
    private static (long FirstFrame, long LastFrame) SnapBoundariesToZeroCrossings(
        WaveStream reader,
        ISampleProvider sampleProvider,
        long firstFrame,
        long lastFrame,
        long totalFrames,
        int sampleRate,
        int channels)
    {
        var windowFrames = (long)Math.Round(ZeroCrossingSnapWindowSeconds * sampleRate, MidpointRounding.AwayFromZero);
        if (windowFrames <= 0)
            return (firstFrame, lastFrame);

        var snappedFirst = SnapBoundary(reader, sampleProvider, firstFrame, windowFrames, totalFrames, sampleRate, channels, preferHigher: false);
        var snappedLast = SnapBoundary(reader, sampleProvider, lastFrame, windowFrames, totalFrames, sampleRate, channels, preferHigher: true);
        return snappedLast > snappedFirst ? (snappedFirst, snappedLast) : (firstFrame, lastFrame);
    }

    internal static long SnapBoundary(
        WaveStream reader,
        ISampleProvider sampleProvider,
        long targetFrame,
        long windowFrames,
        long totalFrames,
        int sampleRate,
        int channels,
        bool preferHigher)
    {
        // 候補フレームの符号変化判定には1つ前のフレームも要るため、窓の1フレーム前から読む。
        var readFrom = Math.Max(0, targetFrame - windowFrames - 1);
        var candidateMax = Math.Min(targetFrame + windowFrames, totalFrames - 1);
        var frameCount = candidateMax - readFrom + 1;
        if (frameCount <= 0)
            return targetFrame;

        var sums = TryReadFrameSums(reader, sampleProvider, readFrom, frameCount, sampleRate, channels);
        if (sums is null)
            return targetFrame;

        return FindSnappedBoundary(sums, readFrom, targetFrame, windowFrames, totalFrames, preferHigher) ?? targetFrame;
    }

    /// <summary>
    /// 指定フレームへシークする。CurrentTime 経由のシークは秒の浮動小数点変換で
    /// 1フレームずれる場合があるため、バイト位置でシークし、到達位置を読み戻す。
    /// 目標より手前に着いた場合は差分を読み捨てて合わせ、行き過ぎた場合は例外にする。
    /// </summary>
    private static void SeekToFrame(WaveStream reader, ISampleProvider sampleProvider, long frame, int channels)
    {
        var blockAlign = Math.Max(1, reader.WaveFormat.BlockAlign);
        reader.Position = checked(frame * blockAlign);
        var actualFrame = reader.Position / blockAlign;
        if (actualFrame > frame)
            throw new InvalidDataException("音声のシーク位置が指定範囲を超えました。");
        if (actualFrame == frame)
            return;

        var discardSamples = checked((frame - actualFrame) * channels);
        var buffer = ArrayPool<float>.Shared.Rent((int)Math.Min(discardSamples, BufferFrames * channels));
        try
        {
            while (discardSamples > 0)
            {
                var count = sampleProvider.Read(buffer, 0, (int)Math.Min(buffer.Length, discardSamples));
                if (count == 0)
                    throw new EndOfStreamException("音声の終端が指定範囲より前に到達しました。");
                discardSamples -= count;
            }
        }
        finally
        {
            ArrayPool<float>.Shared.Return(buffer, clearArray: true);
        }
    }

    internal static double[]? TryReadFrameSums(
        WaveStream reader,
        ISampleProvider sampleProvider,
        long fromFrame,
        long frameCount,
        int sampleRate,
        int channels)
    {
        if (frameCount > int.MaxValue / Math.Max(1, channels))
            return null;

        var sampleCount = (int)(frameCount * channels);
        var buffer = ArrayPool<float>.Shared.Rent(sampleCount);
        try
        {
            SeekToFrame(reader, sampleProvider, fromFrame, channels);
            var read = 0;
            while (read < sampleCount)
            {
                var count = sampleProvider.Read(buffer, read, sampleCount - read);
                if (count == 0)
                    return null;
                read += count;
            }

            var sums = new double[frameCount];
            for (var frame = 0; frame < frameCount; frame++)
            {
                var sum = 0.0;
                for (var channel = 0; channel < channels; channel++)
                    sum += buffer[frame * channels + channel];
                sums[frame] = sum;
            }
            return sums;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or InvalidOperationException or COMException)
        {
            // FLAC 等の読み取り失敗はスナップ省略として扱い、書き出し自体は継続する。
            AppLog.Write(AppLogCategories.ClipZeroCrossing, ex);
            return null;
        }
        finally
        {
            ArrayPool<float>.Shared.Return(buffer, clearArray: true);
        }
    }

    /// <summary>
    /// チャンネル和の列から、目標フレームに最も近いゼロクロス境界を探す。
    /// ゼロクロス境界は、フレーム値が0の位置、または直前フレームと符号が変わる位置である。
    /// 同距離の候補が2つある場合は、preferHigher が真なら大きい側、偽なら小さい側を選ぶ
    /// （クリップを広げる側を優先する）。候補がなければ null を返す。
    /// </summary>
    internal static long? FindSnappedBoundary(
        IReadOnlyList<double> frameSums,
        long sumsStartFrame,
        long targetFrame,
        long windowFrames,
        long totalFrames,
        bool preferHigher)
    {
        for (var distance = 0L; distance <= windowFrames; distance++)
        {
            var lower = targetFrame - distance;
            var higher = targetFrame + distance;
            var first = preferHigher ? higher : lower;
            var second = preferHigher ? lower : higher;
            if (IsZeroCrossingBoundary(frameSums, sumsStartFrame, first, totalFrames))
                return first;
            if (second != first && IsZeroCrossingBoundary(frameSums, sumsStartFrame, second, totalFrames))
                return second;
        }

        return null;
    }

    private static bool IsZeroCrossingBoundary(IReadOnlyList<double> frameSums, long sumsStartFrame, long frame, long totalFrames)
    {
        if (frame < 0 || frame >= totalFrames)
            return false;
        var index = frame - sumsStartFrame;
        if (index < 0 || index >= frameSums.Count)
            return false;
        if (frameSums[(int)index] == 0.0)
            return true;
        if (index == 0)
            return false;
        var previous = frameSums[(int)index - 1];
        return previous != 0.0 && Math.Sign(previous) != Math.Sign(frameSums[(int)index]);
    }
}
