using OnsoDb.Models;

namespace OnsoDb.Audio;

public static class PhonemeClipGenerator
{
    public static string? GenerateClip(
        PhonemeEntry entry,
        int sequenceNumber,
        double? sourceDurationSeconds,
        string outputRootDirectory,
        int marginMilliseconds,
        string? projectFolderName = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputRootDirectory);

        var sourcePath = entry.SourceAudioPath;
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
            return null;
        if (!double.IsFinite(entry.StartSeconds) || !double.IsFinite(entry.EndSeconds) || entry.EndSeconds <= entry.StartSeconds)
            return null;

        var marginSeconds = Math.Max(0, marginMilliseconds) / 1000.0;
        var maxDuration = sourceDurationSeconds is { } d && double.IsFinite(d) && d > 0
            ? d
            : entry.EndSeconds + marginSeconds;
        var clipStart = Math.Max(0, entry.StartSeconds - marginSeconds);
        var clipEnd = Math.Min(maxDuration, entry.EndSeconds + marginSeconds);
        if (clipEnd <= clipStart)
            return null;

        var sourceFolderName = SanitizeSegment(
            string.IsNullOrWhiteSpace(entry.FileName)
                ? Path.GetFileNameWithoutExtension(sourcePath)
                : entry.FileName,
            "audio");
        var rootDirectory = Path.GetFullPath(outputRootDirectory);
        var destinationDirectory = string.IsNullOrWhiteSpace(projectFolderName)
            ? Path.Combine(rootDirectory, sourceFolderName)
            : Path.Combine(rootDirectory, SanitizeSegment(projectFolderName, "default"), sourceFolderName);
        var fileName = BuildClipFileName(entry, sequenceNumber);
        var destinationPath = Path.Combine(destinationDirectory, fileName);

        if (string.Equals(Path.GetFullPath(sourcePath), destinationPath, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("切り出しWAVの出力先が元音声ファイルと重複しています。");

        AudioRangeExporter.ExportPcm16(sourcePath, destinationPath, clipStart, clipEnd);
        return destinationPath;
    }

    public static string BuildClipFileName(PhonemeEntry entry, int sequenceNumber)
    {
        var pronunciation = SanitizeSegment(
            string.IsNullOrWhiteSpace(entry.Pronunciation) ? entry.Label : entry.Pronunciation,
            "phoneme");
        var note = SanitizeSegment(WaveformTimelineLayout.FormatNoteName(entry), string.Empty);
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
        if (string.IsNullOrWhiteSpace(outputRootDirectory) || string.IsNullOrWhiteSpace(entry.SourceAudioPath))
            return null;

        var sourceFolderName = SanitizeSegment(
            string.IsNullOrWhiteSpace(entry.FileName)
                ? Path.GetFileNameWithoutExtension(entry.SourceAudioPath)
                : entry.FileName,
            "audio");
        var rootDirectory = Path.GetFullPath(outputRootDirectory);
        var destinationDirectory = string.IsNullOrWhiteSpace(projectFolderName)
            ? Path.Combine(rootDirectory, sourceFolderName)
            : Path.Combine(rootDirectory, SanitizeSegment(projectFolderName, "default"), sourceFolderName);
        return Path.Combine(destinationDirectory, BuildClipFileName(entry, sequenceNumber));
    }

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
        foreach (var file in Directory.EnumerateFiles(projectRoot, "*.wav", SearchOption.AllDirectories))
        {
            var fullFile = Path.GetFullPath(file);
            if (expectedPaths.Contains(fullFile))
                continue;

            File.Delete(fullFile);
            deletedCount++;
        }

        PruneEmptyDirectories(projectRoot, fullRoot);
        return deletedCount;
    }

    private static bool IsSubPath(string candidatePath, string baseDirectory)
    {
        var fullCandidate = Path.TrimEndingDirectorySeparator(Path.GetFullPath(candidatePath));
        var fullBase = Path.TrimEndingDirectorySeparator(Path.GetFullPath(baseDirectory));
        if (string.Equals(fullCandidate, fullBase, StringComparison.OrdinalIgnoreCase))
            return false;

        var prefix = Path.EndsInDirectorySeparator(fullBase)
            ? fullBase
            : fullBase + Path.DirectorySeparatorChar;
        return fullCandidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private static void PruneEmptyDirectories(string? directory, string stopAtRoot)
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

            Directory.Delete(fullDir);
            directory = Path.GetDirectoryName(fullDir);
        }
    }

    private static string SanitizeSegment(string? value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
            return fallback;

        var invalid = Path.GetInvalidFileNameChars().ToHashSet();
        var sanitized = string.Concat(value.Trim().Select(ch => invalid.Contains(ch) ? '_' : ch));
        return string.IsNullOrWhiteSpace(sanitized) ? fallback : sanitized;
    }
}
