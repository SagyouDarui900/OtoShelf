using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using OnsoDb.Models;

namespace OnsoDb.Audio;

public sealed record AudioFolderScanResult(
    IReadOnlyList<AudioSourceInfo> Sources,
    IReadOnlyList<string> Warnings);

public static class AudioLibraryScanner
{
    private sealed record CachedMetadata(
        DateTime LastWriteUtc,
        long Length,
        double? DurationSeconds,
        double? SampleRate,
        int? BitsPerSample,
        int? Channels,
        bool? IsSupported,
        string? StatusMessage);

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, CachedMetadata> MetadataCache =
        new(StringComparer.OrdinalIgnoreCase);

    public static AudioFolderScanResult Scan(string rootPath, CancellationToken cancellationToken = default)
    {
        var root = Path.GetFullPath(rootPath);
        if (!Directory.Exists(root))
            throw new DirectoryNotFoundException($"素材フォルダーが見つかりません: {root}");

        var sources = new List<AudioSourceInfo>();
        var warnings = new List<string>();
        var directories = new Stack<string>();
        directories.Push(root);

        while (directories.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var directory = directories.Pop();
            try
            {
                foreach (var path in Directory.EnumerateFiles(directory))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!AudioFileFormats.IsSupportedExtension(Path.GetExtension(path)))
                        continue;

                    sources.Add(ReadSource(path));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                warnings.Add($"ファイルを列挙できません: {directory}（{ErrorReporting.Describe(ex)}）");
            }

            try
            {
                foreach (var child in Directory.EnumerateDirectories(directory))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) != 0)
                            continue;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        warnings.Add($"サブフォルダーを確認できません: {child}（{ErrorReporting.Describe(ex)}）");
                        continue;
                    }
                    directories.Push(child);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                warnings.Add($"サブフォルダーを列挙できません: {directory}（{ErrorReporting.Describe(ex)}）");
            }
        }

        return new AudioFolderScanResult(
            sources.OrderBy(source => source.ResolvedPath, StringComparer.OrdinalIgnoreCase).ToArray(),
            warnings);
    }

    private static AudioSourceInfo ReadSource(string path)
    {
        var fullPath = Path.GetFullPath(path);

        DateTime lastWriteUtc = default;
        long length = -1;
        var statSucceeded = false;
        try
        {
            var info = new FileInfo(fullPath);
            lastWriteUtc = info.LastWriteTimeUtc;
            length = info.Length;
            statSucceeded = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            statSucceeded = false;
        }

        if (statSucceeded
            && MetadataCache.TryGetValue(fullPath, out var cached)
            && cached.LastWriteUtc == lastWriteUtc
            && cached.Length == length)
        {
            return new AudioSourceInfo
            {
                OriginalPath = fullPath,
                ResolvedPath = fullPath,
                FileName = Path.GetFileNameWithoutExtension(fullPath),
                DurationSeconds = cached.DurationSeconds,
                SampleRate = cached.SampleRate,
                BitsPerSample = cached.BitsPerSample,
                Channels = cached.Channels,
                IsSupported = cached.IsSupported,
                StatusMessage = cached.StatusMessage
            };
        }

        var source = new AudioSourceInfo
        {
            OriginalPath = fullPath,
            ResolvedPath = fullPath,
            FileName = Path.GetFileNameWithoutExtension(fullPath),
            StatusMessage = "未検証"
        };

        var readSucceeded = false;
        try
        {
            if (string.Equals(Path.GetExtension(fullPath), ".flac", StringComparison.OrdinalIgnoreCase))
            {
                var metadata = FlacMetadata.Read(fullPath);
                using var reader = AudioFileReaderFactory.Open(fullPath);
                var sampleProvider = new WaveToSampleProvider(reader);
                var sampleProbe = new float[Math.Max(1, (int)metadata.Channels)];
                var samplesRead = sampleProvider.Read(sampleProbe, 0, sampleProbe.Length);
                var decodable = samplesRead == sampleProbe.Length
                    && reader.WaveFormat.SampleRate == metadata.SampleRate
                    && reader.WaveFormat.Channels == metadata.Channels;
                source.DurationSeconds = metadata.TotalSamples > 0
                    ? (double)metadata.TotalSamples / metadata.SampleRate
                    : reader.TotalTime.TotalSeconds;
                source.SampleRate = metadata.SampleRate;
                source.BitsPerSample = metadata.BitsPerSample;
                source.Channels = metadata.Channels;
                source.IsSupported = decodable && metadata.Channels is 1 or 2;
                source.StatusMessage = source.IsSupported.Value ? "利用可能" : "非対応形式";
            }
            else
            {
                using var reader = new WaveFileReader(fullPath);
                var format = reader.WaveFormat;
                if (format.AverageBytesPerSecond <= 0)
                    throw new InvalidDataException("WAVの平均データ速度が不正です。");

                source.DurationSeconds = (double)reader.Length / format.AverageBytesPerSecond;
                source.SampleRate = format.SampleRate;
                source.BitsPerSample = format.BitsPerSample;
                source.Channels = format.Channels;
                var expectedBlockAlign = format.Channels * (format.BitsPerSample / 8);
                var supportedPcmFormat = format.Encoding == WaveFormatEncoding.Pcm
                    && format.BitsPerSample is 8 or 16 or 24
                    && format.Channels is 1 or 2;
                var headerIsValid = format.SampleRate > 0
                    && expectedBlockAlign > 0
                    && format.BlockAlign == expectedBlockAlign
                    && format.AverageBytesPerSecond == (long)format.SampleRate * expectedBlockAlign
                    && reader.Length > 0
                    && reader.Length % expectedBlockAlign == 0;
                source.IsSupported = supportedPcmFormat && headerIsValid;
                source.StatusMessage = source.IsSupported.Value
                    ? "利用可能"
                    : supportedPcmFormat ? "WAVヘッダー不正" : "非対応形式";
            }

            readSucceeded = true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            source.IsSupported = false;
            source.StatusMessage = $"読み込み不可: {ErrorReporting.Describe(ex)}";
        }

        if (readSucceeded && statSucceeded)
        {
            if (MetadataCache.Count > 8192)
                MetadataCache.Clear();
            MetadataCache[fullPath] = new CachedMetadata(
                lastWriteUtc,
                length,
                source.DurationSeconds,
                source.SampleRate,
                source.BitsPerSample,
                source.Channels,
                source.IsSupported,
                source.StatusMessage);
        }

        return source;
    }
}
