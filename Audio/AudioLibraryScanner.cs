using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using OtoShelf.Models;

namespace OtoShelf.Audio;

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

    private const int MetadataCacheLimit = 8192;

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, CachedMetadata> MetadataCache =
        new(StringComparer.OrdinalIgnoreCase);

    // 挿入順の追跡。上限超過時に古い半分だけを除くために使う
    // （ConcurrentDictionary 自体の列挙順は挿入順ではない）。
    private static readonly System.Collections.Concurrent.ConcurrentQueue<string> MetadataCacheOrder = new();

    private static void TrimMetadataCache()
    {
        if (MetadataCache.Count <= MetadataCacheLimit)
            return;

        // 全消去による再読み込みの崖を避け、古い半分だけを除く。
        while (MetadataCache.Count > MetadataCacheLimit / 2
            && MetadataCacheOrder.TryDequeue(out var oldest))
        {
            MetadataCache.TryRemove(oldest, out _);
        }

        // 上書きと追い出しの競合でキューに載らないエントリが残った場合の保険。
        // 件数が上限の半分以下になるまで、列挙したキーから除く。
        if (MetadataCache.Count > MetadataCacheLimit / 2)
        {
            foreach (var key in MetadataCache.Keys)
            {
                if (MetadataCache.Count <= MetadataCacheLimit / 2)
                    break;
                MetadataCache.TryRemove(key, out _);
            }
            // 辞書から除いたキーがキューに残ると、キューだけが伸び続ける。
            // 辞書に残っているキーだけを載せ直す。
            RebuildMetadataCacheOrder();
        }
    }

    /// <summary>辞書に残っているキーだけをキューに載せ直す（除去済みキーの残留を消す）。</summary>
    private static void RebuildMetadataCacheOrder()
    {
        var surviving = new List<string>();
        while (MetadataCacheOrder.TryDequeue(out var key))
        {
            if (MetadataCache.ContainsKey(key))
                surviving.Add(key);
        }
        foreach (var key in surviving)
            MetadataCacheOrder.Enqueue(key);
    }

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

                    var read = ReadSource(path, cancellationToken);
                    if (read.Source is not null)
                        sources.Add(read.Source);
                    if (read.Warning is not null)
                        warnings.Add(read.Warning);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.Write(AppLogCategories.AudioLibraryScannerScan, ex);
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
                        AppLog.Write(AppLogCategories.AudioLibraryScannerScan, ex);
                        warnings.Add($"サブフォルダーを確認できません: {child}（{ErrorReporting.Describe(ex)}）");
                        continue;
                    }
                    directories.Push(child);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.Write(AppLogCategories.AudioLibraryScannerScan, ex);
                warnings.Add($"サブフォルダーを列挙できません: {directory}（{ErrorReporting.Describe(ex)}）");
            }
        }

        return new AudioFolderScanResult(
            sources.OrderBy(source => source.ResolvedPath, StringComparer.OrdinalIgnoreCase).ToArray(),
            warnings);
    }

    private sealed record SourceReadResult(AudioSourceInfo? Source, string? Warning);

    private static SourceReadResult ReadSource(string path, CancellationToken cancellationToken)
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
            AppLog.Write(AppLogCategories.AudioLibraryScannerTryGetFileState, ex);
            statSucceeded = false;
        }

        if (statSucceeded
            && MetadataCache.TryGetValue(fullPath, out var cached)
            && cached.LastWriteUtc == lastWriteUtc
            && cached.Length == length)
        {
            return new SourceReadResult(new AudioSourceInfo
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
            }, null);
        }

        var source = new AudioSourceInfo
        {
            OriginalPath = fullPath,
            ResolvedPath = fullPath,
            FileName = Path.GetFileNameWithoutExtension(fullPath),
            StatusMessage = "未検証"
        };

        var readSucceeded = false;
        var deferredForRetry = false;
        var vanished = false;
        try
        {
            AudioFileReadRetry.Execute(
                () =>
                {
                    ReadSourceMetadata(fullPath, source);
                    return true;
                },
                cancellationToken);
            readSucceeded = true;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            // 列挙後に消えたファイル。次回スキャンでは列挙されないため、今回は含めない。
            vanished = true;
        }
        catch (Exception ex) when (AudioFileReadRetry.IsRetryable(ex))
        {
            // 再試行しても開けない（他アプリが書き出し中など）。存在するファイルとして
            // 扱い、対応可否は未確定のまま次回スキャンへ回す。欠落とは判定しない。
            deferredForRetry = true;
            source.IsSupported = null;
            source.StatusMessage = "ファイル使用中のため次回スキャンで再確認";
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            source.IsSupported = false;
            source.StatusMessage = $"読み込み不可: {ErrorReporting.Describe(ex)}";
        }

        if (vanished)
            return new SourceReadResult(null, null);

        if (deferredForRetry)
        {
            return new SourceReadResult(source, $"ファイルが使用中のため次回スキャンで再確認します: {fullPath}");
        }

        if (readSucceeded && statSucceeded)
        {
            var metadata = new CachedMetadata(
                lastWriteUtc,
                length,
                source.DurationSeconds,
                source.SampleRate,
                source.BitsPerSample,
                source.Channels,
                source.IsSupported,
                source.StatusMessage);
            if (MetadataCache.TryAdd(fullPath, metadata))
                MetadataCacheOrder.Enqueue(fullPath);
            else
                MetadataCache[fullPath] = metadata;
            TrimMetadataCache();
        }

        return new SourceReadResult(source, null);
    }

    private static void ReadSourceMetadata(string fullPath, AudioSourceInfo source)
    {
        // 再試行時に前回の部分的な設定が残らないよう、読み取り前に初期化する。
        source.DurationSeconds = null;
        source.SampleRate = null;
        source.BitsPerSample = null;
        source.Channels = null;
        source.IsSupported = null;
        source.StatusMessage = "未検証";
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
                var supportedFormat = ((format.Encoding == WaveFormatEncoding.Pcm && format.BitsPerSample is 8 or 16 or 24)
                        || (format.Encoding == WaveFormatEncoding.IeeeFloat && format.BitsPerSample == 32))
                    && format.Channels is 1 or 2;
                var headerIsValid = format.SampleRate > 0
                    && expectedBlockAlign > 0
                    && format.BlockAlign == expectedBlockAlign
                    && format.AverageBytesPerSecond == (long)format.SampleRate * expectedBlockAlign
                    && reader.Length > 0
                    && reader.Length % expectedBlockAlign == 0;
                source.IsSupported = supportedFormat && headerIsValid;
                source.StatusMessage = source.IsSupported.Value
                    ? "利用可能"
                    : supportedFormat ? "WAVヘッダー不正" : "非対応形式";
            }

        }
    }
}

/// <summary>
/// 音声ファイルの読み取り再試行。他アプリ（REAPERの書き出し等）がファイルを
/// 使用中の場合は短い間隔で再試行し、それでも開けなければ呼び出し側が
/// 次回スキャンへ回す。ファイルが消えた場合（NotFound系）は再試行しない。
/// </summary>
public static class AudioFileReadRetry
{
    public const int MaxAttempts = 3;

    public static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(500);

    /// <summary>再試行の対象になる例外か（使用中を示すI/Oエラーで、消滅や破損終端ではない）。</summary>
    public static bool IsRetryable(Exception exception) =>
        exception is IOException and not (FileNotFoundException or DirectoryNotFoundException or EndOfStreamException or PathTooLongException or DriveNotFoundException);

    public static T Execute<T>(
        Func<T> attempt,
        CancellationToken cancellationToken = default,
        int maxAttempts = MaxAttempts,
        TimeSpan? retryDelay = null,
        Action<TimeSpan>? sleep = null)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        if (maxAttempts < 1)
            throw new ArgumentOutOfRangeException(nameof(maxAttempts));

        var delay = retryDelay ?? RetryDelay;
        var sleepAction = sleep ?? (duration => Thread.Sleep(duration));
        for (var attemptIndex = 1; ; attemptIndex++)
        {
            try
            {
                return attempt();
            }
            catch (Exception ex) when (IsRetryable(ex) && attemptIndex < maxAttempts)
            {
                cancellationToken.ThrowIfCancellationRequested();
                sleepAction(delay);
                cancellationToken.ThrowIfCancellationRequested();
            }
        }
    }
}
