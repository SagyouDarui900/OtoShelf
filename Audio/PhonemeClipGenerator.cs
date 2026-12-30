using OtoShelf.Models;

namespace OtoShelf.Audio;

public sealed record PhonemeClipRequest(string SourceAudioPath, double StartSeconds, double EndSeconds, string FileName, string Pronunciation, string Label, string NoteName);

public static class PhonemeClipGenerator
{
    public static string? GenerateClip(
        PhonemeEntry entry,
        int sequenceNumber,
        double? sourceDurationSeconds,
        string outputRootDirectory,
        int marginMilliseconds,
        string? projectFolderName = null,
        ClipExportOptions? exportOptions = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return GenerateClip(ToRequest(entry), sequenceNumber, sourceDurationSeconds, outputRootDirectory, marginMilliseconds, projectFolderName, exportOptions);
    }

    public static string? GenerateClip(
        PhonemeClipRequest request,
        int sequenceNumber,
        double? sourceDurationSeconds,
        string outputRootDirectory,
        int marginMilliseconds,
        string? projectFolderName = null,
        ClipExportOptions? exportOptions = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputRootDirectory);

        var sourcePath = request.SourceAudioPath;
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
            return null;
        if (!double.IsFinite(request.StartSeconds) || !double.IsFinite(request.EndSeconds) || request.EndSeconds <= request.StartSeconds)
            return null;

        var marginSeconds = Math.Max(0, marginMilliseconds) / 1000.0;
        var maxDuration = sourceDurationSeconds is { } d && double.IsFinite(d) && d > 0
            ? d
            : request.EndSeconds + marginSeconds;
        var clipStart = Math.Max(0, request.StartSeconds - marginSeconds);
        var clipEnd = Math.Min(maxDuration, request.EndSeconds + marginSeconds);
        if (clipEnd <= clipStart)
            return null;

        var sourceFolderName = SanitizeSegment(
            string.IsNullOrWhiteSpace(request.FileName)
                ? Path.GetFileNameWithoutExtension(sourcePath)
                : request.FileName,
            "audio");
        var rootDirectory = Path.GetFullPath(outputRootDirectory);
        var destinationDirectory = string.IsNullOrWhiteSpace(projectFolderName)
            ? Path.Combine(rootDirectory, sourceFolderName)
            : Path.Combine(rootDirectory, SanitizeSegment(projectFolderName, "default"), sourceFolderName);
        var fileName = BuildClipFileName(request, sequenceNumber);
        var destinationPath = Path.GetFullPath(Path.Combine(destinationDirectory, fileName));
        if (!IsSubPath(destinationPath, rootDirectory))
            return null;

        if (string.Equals(Path.GetFullPath(sourcePath), destinationPath, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("切り出しWAVの出力先が元音声ファイルと重複しています。");

        AudioRangeExporter.Export(sourcePath, destinationPath, clipStart, clipEnd, exportOptions ?? ClipExportOptions.Legacy);
        return destinationPath;
    }

    public static string BuildClipFileName(PhonemeEntry entry, int sequenceNumber)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return BuildClipFileName(ToRequest(entry), sequenceNumber);
    }

    public static string BuildClipFileName(PhonemeClipRequest request, int sequenceNumber)
    {
        ArgumentNullException.ThrowIfNull(request);
        var pronunciation = SanitizeSegment(
            string.IsNullOrWhiteSpace(request.Pronunciation) ? request.Label : request.Pronunciation,
            "phoneme");
        var note = SanitizeSegment(request.NoteName, string.Empty);
        var stem = string.IsNullOrEmpty(note)
            ? $"{pronunciation}_{sequenceNumber}"
            : $"{pronunciation}_{note}_{sequenceNumber}";
        return stem + ".wav";
    }

    public static string? ResolveExpectedClipPath(
        PhonemeEntry entry,
        int sequenceNumber,
        string outputRootDirectory,
        string? projectFolderName = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return ResolveExpectedClipPath(ToRequest(entry), sequenceNumber, outputRootDirectory, projectFolderName);
    }

    public static string? ResolveExpectedClipPath(
        PhonemeClipRequest request,
        int sequenceNumber,
        string outputRootDirectory,
        string? projectFolderName = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(outputRootDirectory) || string.IsNullOrWhiteSpace(request.SourceAudioPath))
            return null;

        var sourceFolderName = SanitizeSegment(
            string.IsNullOrWhiteSpace(request.FileName)
                ? Path.GetFileNameWithoutExtension(request.SourceAudioPath)
                : request.FileName,
            "audio");
        var rootDirectory = Path.GetFullPath(outputRootDirectory);
        var destinationDirectory = string.IsNullOrWhiteSpace(projectFolderName)
            ? Path.Combine(rootDirectory, sourceFolderName)
            : Path.Combine(rootDirectory, SanitizeSegment(projectFolderName, "default"), sourceFolderName);
        var destinationPath = Path.GetFullPath(Path.Combine(destinationDirectory, BuildClipFileName(request, sequenceNumber)));
        return IsSubPath(destinationPath, rootDirectory) ? destinationPath : null;
    }

    private static PhonemeClipRequest ToRequest(PhonemeEntry entry) => new(
        entry.SourceAudioPath,
        entry.StartSeconds,
        entry.EndSeconds,
        entry.FileName,
        entry.Pronunciation,
        entry.Label,
        WaveformTimelineLayout.FormatNoteName(entry));

    public static bool DeleteClipIfManaged(
        string? clipPath,
        string outputRootDirectory,
        IEnumerable<string?>? protectedPaths = null)
    {
        if (string.IsNullOrWhiteSpace(clipPath) || string.IsNullOrWhiteSpace(outputRootDirectory))
            return false;

        var fullClipPath = Path.GetFullPath(clipPath);
        var fullRoot = Path.GetFullPath(outputRootDirectory);
        if (!IsSubPath(fullClipPath, fullRoot))
            return false;

        if (protectedPaths is not null)
        {
            var normalizedProtected = protectedPaths
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .Select(path => Path.GetFullPath(path!))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (normalizedProtected.Contains(fullClipPath))
                return false;
        }

        if (!File.Exists(fullClipPath))
            return false;

        // シンボリックリンクやジャンクション自体は削除しない。File.Delete は
        // リンク自体を削除しリンク先は削除しないため実害は小さいが、CleanupStaleProjectClips
        // と同じ安全基準に揃える。ファイルが存在しない場合と同じく false を返す。
        if ((File.GetAttributes(fullClipPath) & FileAttributes.ReparsePoint) != 0)
            return false;

        File.Delete(fullClipPath);
        PruneEmptyDirectories(Path.GetDirectoryName(fullClipPath), fullRoot);
        return true;
    }

    public static int CleanupStaleProjectClips(
        string outputRootDirectory,
        string? projectFolderName,
        IReadOnlyList<PhonemeEntry> currentEntries,
        IEnumerable<string?>? sourceAudioPaths = null)
    {
        if (string.IsNullOrWhiteSpace(outputRootDirectory) || string.IsNullOrWhiteSpace(projectFolderName))
            return 0;

        var fullRoot = Path.GetFullPath(outputRootDirectory);
        var projectRoot = Path.Combine(fullRoot, SanitizeSegment(projectFolderName, "default"));
        if (!Directory.Exists(projectRoot) || !IsSubPath(projectRoot, fullRoot))
            return 0;

        var expectedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < currentEntries.Count; i++)
        {
            var entry = currentEntries[i];
            if (!string.IsNullOrWhiteSpace(entry.ExportedAudioPath))
                expectedPaths.Add(Path.GetFullPath(entry.ExportedAudioPath));

            var expected = ResolveExpectedClipPath(entry, i, fullRoot, projectFolderName);
            if (!string.IsNullOrWhiteSpace(expected))
                expectedPaths.Add(expected);
        }

        if (sourceAudioPaths is not null)
        {
            foreach (var sourcePath in sourceAudioPaths)
            {
                if (!string.IsNullOrWhiteSpace(sourcePath))
                    expectedPaths.Add(Path.GetFullPath(sourcePath));
            }
        }

        var deletedCount = 0;
        var directories = new Stack<string>();
        directories.Push(projectRoot);
        while (directories.Count > 0)
        {
            var currentDirectory = directories.Pop();
            IEnumerable<string> files;
            try
            {
                // EnumerateFiles は遅延評価のため、ToArray で即時評価して列挙中の例外もこの try で捕捉する。
                files = Directory.EnumerateFiles(currentDirectory, "*.wav").ToArray();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                AppLog.Write(AppLogCategories.ClipCleanup, ex, $"フォルダーを列挙できませんでした: {currentDirectory}");
                continue;
            }

            foreach (var file in files)
            {
                try
                {
                    if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                        continue;

                    var fullFile = Path.GetFullPath(file);
                    if (!IsSubPath(fullFile, fullRoot) || expectedPaths.Contains(fullFile))
                        continue;

                    File.Delete(fullFile);
                    deletedCount++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    AppLog.Write(AppLogCategories.ClipCleanup, ex, $"不要クリップの削除をスキップしました: {file}");
                }
            }

            try
            {
                foreach (var childDirectory in Directory.EnumerateDirectories(currentDirectory))
                {
                    try
                    {
                        if ((File.GetAttributes(childDirectory) & FileAttributes.ReparsePoint) != 0)
                            continue;
                        directories.Push(childDirectory);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        AppLog.Write(AppLogCategories.ClipCleanup, ex, $"サブフォルダーを確認できませんでした: {childDirectory}");
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.Write(AppLogCategories.ClipCleanup, ex, $"サブフォルダーを列挙できませんでした: {currentDirectory}");
            }
        }

        PruneEmptyDirectories(projectRoot, fullRoot);
        return deletedCount;
    }

    private static bool IsSubPath(string candidatePath, string baseDirectory)
    {
        // リンク経由の脱出を防ぐため、解決済みパスで比較する。リンク自体は拒否しない。
        var fullCandidate = Path.TrimEndingDirectorySeparator(Path.GetFullPath(ResolveLinkTargetOrOriginal(candidatePath)));
        var fullBase = Path.TrimEndingDirectorySeparator(Path.GetFullPath(ResolveLinkTargetOrOriginal(baseDirectory)));
        if (string.Equals(fullCandidate, fullBase, StringComparison.OrdinalIgnoreCase))
            return false;

        var prefix = Path.EndsInDirectorySeparator(fullBase)
            ? fullBase
            : fullBase + Path.DirectorySeparatorChar;
        return fullCandidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private static void PruneEmptyDirectories(string? directory, string stopAtRoot)
    {
        try
        {
            PruneEmptyDirectoriesCore(directory, stopAtRoot);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            AppLog.Write(AppLogCategories.ClipCleanup, ex, $"空フォルダーの整理をスキップしました: {directory}");
        }
    }

    private static void PruneEmptyDirectoriesCore(string? directory, string stopAtRoot)
    {
        var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(stopAtRoot));
        while (!string.IsNullOrWhiteSpace(directory))
        {
            var fullDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
            if (string.Equals(fullDir, fullRoot, StringComparison.OrdinalIgnoreCase)
                || !IsSubPath(fullDir, fullRoot))
            {
                break;
            }

            if (!Directory.Exists(fullDir) || Directory.EnumerateFileSystemEntries(fullDir).Any())
                break;

            // ジャンクションやシンボリックリンク自体は削除しない。Directory.Delete は
            // 空のジャンクション自体を削除しリンク先は削除しないため実害は小さいが、
            // DeleteClipIfManaged と同じ安全基準に揃える。
            if ((File.GetAttributes(fullDir) & FileAttributes.ReparsePoint) != 0)
                break;

            Directory.Delete(fullDir);
            directory = Path.GetDirectoryName(fullDir);
        }
    }

    /// <summary>
    /// シンボリックリンク／ジャンクションを解決したパスを返す。解決できない
    /// 場合（存在しないパス、リンクでないパス等）は元のパスを返す。
    /// 存在しないパスは、存在する祖先フォルダーまで遡って解決し、残りを結合する。
    /// </summary>
    private static string ResolveLinkTargetOrOriginal(string path)
    {
        try
        {
            // File.ResolveLinkTarget はファイルリンク用で、ディレクトリの
            // ジャンクション／シンボリックリンクは解決できない場合があるため、
            // ディレクトリの場合は Directory.ResolveLinkTarget を使う（B S-3）。
            // 解決できなかった場合は下の catch で元のパスへフォールバックする。
            var resolved = Directory.Exists(path)
                ? Directory.ResolveLinkTarget(path, returnFinalTarget: true)
                : File.ResolveLinkTarget(path, returnFinalTarget: true);
            if (resolved is not null)
                return resolved.FullName;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
        }

        var directory = Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(directory) || string.Equals(directory, path, StringComparison.OrdinalIgnoreCase))
            return path;

        var resolvedDirectory = ResolveLinkTargetOrOriginal(directory);
        if (string.Equals(resolvedDirectory, directory, StringComparison.OrdinalIgnoreCase))
            return path;
        return Path.Combine(resolvedDirectory, Path.GetFileName(path));
    }

    private static readonly HashSet<char> InvalidSegmentChars = CreateInvalidSegmentChars();

    private static HashSet<char> CreateInvalidSegmentChars()
    {
        var invalid = Path.GetInvalidFileNameChars().ToHashSet();
        invalid.Add('/');
        invalid.Add('\\');
        return invalid;
    }

    private static string SanitizeSegment(string? value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
            return fallback;

        var sanitized = string.Concat(value.Trim().Select(ch => InvalidSegmentChars.Contains(ch) ? '_' : ch));
        sanitized = sanitized.Trim().TrimEnd('.', ' ');
        if (string.IsNullOrWhiteSpace(sanitized) || sanitized.All(ch => ch == '.'))
            return fallback;

        var dotIndex = sanitized.IndexOf('.');
        var baseName = (dotIndex >= 0 ? sanitized[..dotIndex] : sanitized).TrimEnd('.', ' ');
        if (IsReservedDeviceName(baseName))
        {
            sanitized = dotIndex >= 0
                ? baseName + "_" + sanitized[dotIndex..]
                : sanitized + "_";
        }

        return sanitized;
    }

    private static bool IsReservedDeviceName(string baseName)
    {
        if (baseName.Equals("CON", StringComparison.OrdinalIgnoreCase)
            || baseName.Equals("PRN", StringComparison.OrdinalIgnoreCase)
            || baseName.Equals("AUX", StringComparison.OrdinalIgnoreCase)
            || baseName.Equals("NUL", StringComparison.OrdinalIgnoreCase)
            || baseName.Equals("CONIN$", StringComparison.OrdinalIgnoreCase)
            || baseName.Equals("CONOUT$", StringComparison.OrdinalIgnoreCase))
            return true;

        return baseName.Length == 4
            && (baseName.StartsWith("COM", StringComparison.OrdinalIgnoreCase)
                || baseName.StartsWith("LPT", StringComparison.OrdinalIgnoreCase))
            && baseName[3] is >= '1' and <= '9';
    }
}
