namespace OtoShelf.Models;

public static class AudioSourceRelinker
{
    public static bool Relink(OnsoProject project, AudioSourceInfo source, string replacementPath)
    {
        if (!project.AudioSources.Contains(source))
            throw new InvalidOperationException("音源はこのプロジェクトに登録されていません。");

        if (string.IsNullOrWhiteSpace(replacementPath))
            throw new ArgumentException("再リンク先のパスが空です。", nameof(replacementPath));
        var oldPaths = new[] { source.ResolvedPath, source.OriginalPath }
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(path => Path.GetFullPath(path!))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var newPath = Path.GetFullPath(replacementPath);
        if (SamePath(source.ResolvedPath, newPath))
            return false;
        if (project.AudioSources.Any(other => !ReferenceEquals(other, source) && SamePath(other.ResolvedPath, newPath)))
            throw new InvalidOperationException("選択した音声ファイルは、すでに別の音源として登録されています。");

        if (oldPaths.Length > 0)
        {
            foreach (var phoneme in project.Phonemes.Where(entry => oldPaths.Any(oldPath => SamePath(entry.SourceAudioPath, oldPath))))
                phoneme.SourceAudioPath = newPath;
            foreach (var assignment in project.LyricAssignments.Where(item => oldPaths.Any(oldPath => SamePath(item.AudioSourcePath, oldPath))))
                assignment.AudioSourcePath = newPath;
            if (oldPaths.Any(oldPath => SamePath(project.AudioFilePath, oldPath)))
                project.AudioFilePath = newPath;
        }

        source.ResolvedPath = newPath;
        source.FileName = Path.GetFileNameWithoutExtension(newPath);
        return true;
    }

    public static IReadOnlyList<AudioSourceInfo> FindCandidates(
        OnsoProject project,
        AudioSourceInfo missingSource,
        IEnumerable<AudioSourceInfo> availableSources)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(missingSource);
        ArgumentNullException.ThrowIfNull(availableSources);
        if (!project.AudioSources.Contains(missingSource))
            throw new InvalidOperationException("音源はこのプロジェクトに登録されていません。");

        var otherSourcePaths = project.AudioSources
            .Where(source => !ReferenceEquals(source, missingSource))
            .Select(source => source.ResolvedPath)
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(path => Path.GetFullPath(path!))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var expectedName = missingSource.FileName;
        if (string.IsNullOrWhiteSpace(expectedName))
        {
            var originalPath = string.IsNullOrWhiteSpace(missingSource.ResolvedPath)
                ? missingSource.OriginalPath
                : missingSource.ResolvedPath;
            expectedName = Path.GetFileNameWithoutExtension(originalPath);
        }

        return availableSources
            .Where(candidate => !string.IsNullOrWhiteSpace(candidate.ResolvedPath))
            .DistinctBy(candidate => Path.GetFullPath(candidate.ResolvedPath), StringComparer.OrdinalIgnoreCase)
            .Where(candidate => candidate.IsSupported == true
                && File.Exists(candidate.ResolvedPath)
                && string.Equals(candidate.FileName, expectedName, StringComparison.OrdinalIgnoreCase))
            .Where(candidate => !otherSourcePaths.Contains(Path.GetFullPath(candidate.ResolvedPath!)))
            .Where(candidate => MetadataMatches(missingSource, candidate))
            .OrderBy(candidate => DurationDifference(missingSource, candidate))
            .ThenBy(candidate => candidate.ResolvedPath, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static bool MetadataMatches(AudioSourceInfo expected, AudioSourceInfo candidate)
    {
        if (expected.DurationSeconds is { } expectedDuration
            && candidate.DurationSeconds is { } candidateDuration
            && Math.Abs(expectedDuration - candidateDuration) > Math.Max(0.05, expectedDuration * 0.001))
            return false;
        if (expected.SampleRate.HasValue && candidate.SampleRate.HasValue
            && expected.SampleRate != candidate.SampleRate)
            return false;
        if (expected.Channels.HasValue && candidate.Channels.HasValue
            && expected.Channels != candidate.Channels)
            return false;
        return true;
    }

    private static double DurationDifference(AudioSourceInfo expected, AudioSourceInfo candidate) =>
        expected.DurationSeconds is { } expectedDuration && candidate.DurationSeconds is { } candidateDuration
            ? Math.Abs(expectedDuration - candidateDuration)
            : double.MaxValue;

    private static bool SamePath(string? left, string? right) =>
        string.Equals(
            string.IsNullOrWhiteSpace(left) ? string.Empty : Path.GetFullPath(left),
            string.IsNullOrWhiteSpace(right) ? string.Empty : Path.GetFullPath(right),
            StringComparison.OrdinalIgnoreCase);
}
