using OnsoDb.Audio;
using OnsoDb.Models;

namespace OnsoDb;

/// <summary>
/// 画面間で共有するプロジェクト状態。MainForm が所有し、各画面へ渡す。
/// プロジェクト・現在の音源・選択・歌詞進行など、複数画面が読み書きする状態を保持する。
/// </summary>
public sealed class ProjectSession
{
    public OnsoProject Project { get; set; } = new();
    public string? ProjectPath { get; set; }
    public WaveFile? Wave { get; set; }
    public string? ActiveAudioPath { get; set; }
    public Guid? SelectedPhonemeId { get; set; }
    public bool IsDirty { get; set; }
    public AppSettings Settings { get; set; } = AppSettingsStore.Load();
    public List<MoraUnit> LyricUnits { get; set; } = new();
    public string ActiveLyrics { get; set; } = string.Empty;
    public string? LyricSequenceAudioPath { get; set; }
    public int LyricIndex { get; set; }
    public List<PhonemeEntry>? CandidateEntries { get; set; }
    public bool IsInternalFileDrag { get; set; }
    public Dictionary<Guid, int> PhonemeIndexMap { get; } = [];

    public void RebuildPhonemeIndexMap()
    {
        PhonemeIndexMap.Clear();
        for (var i = 0; i < Project.Phonemes.Count; i++)
            PhonemeIndexMap[Project.Phonemes[i].Id] = i;
    }

    public int GetPhonemeSequenceIndex(PhonemeEntry entry)
    {
        if (PhonemeIndexMap.TryGetValue(entry.Id, out var index))
            return index;
        var fallback = Project.Phonemes.IndexOf(entry);
        return fallback >= 0 ? fallback : 0;
    }

    public int FindNextUnassignedLyricPosition()
    {
        var sourcePath = LyricSequenceAudioPath ?? string.Empty;
        var matchingAssignments = Project.LyricAssignments
            .Where(assignment => AudioPaths.Same(assignment.AudioSourcePath, sourcePath))
            .ToList();
        var assigned = matchingAssignments.Select(assignment => assignment.Position).ToHashSet();
        if (Project.LyricAssignments.Count == 0)
        {
            foreach (var entry in Project.Phonemes.Where(entry =>
                         entry.LyricPosition.HasValue
                         && (string.IsNullOrWhiteSpace(entry.SourceAudioPath)
                             || AudioPaths.Same(entry.SourceAudioPath, sourcePath)))
                    )
            {
                assigned.Add(entry.LyricPosition!.Value);
            }
        }

        for (var index = 0; index < LyricUnits.Count; index++)
        {
            if (!assigned.Contains(index))
                return index;
        }

        return LyricUnits.Count;
    }

    public void AssignLyricPosition(PhonemeEntry entry, int position)
    {
        entry.LyricPosition = position;
        if (!Project.LyricAssignments.Any(assignment =>
                assignment.PhonemeEntryId == entry.Id
                && assignment.Position == position
                && AudioPaths.Same(assignment.AudioSourcePath, LyricSequenceAudioPath)))
        {
            Project.LyricAssignments.Add(new LyricAssignment
            {
                PhonemeEntryId = entry.Id,
                Position = position,
                AudioSourcePath = LyricSequenceAudioPath ?? string.Empty
            });
        }
    }

    private AudioSourceInfo? FindSourceByPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;

        var normalizedTarget = AudioPaths.Normalize(path);
        var byNormalizedPath = new Dictionary<string, AudioSourceInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in Project.AudioSources)
        {
            var key = AudioPaths.Normalize(item.ResolvedPath);
            if (key.Length > 0 && !byNormalizedPath.ContainsKey(key))
                byNormalizedPath[key] = item;
        }

        return byNormalizedPath.TryGetValue(normalizedTarget, out var source) ? source : null;
    }

    /// <summary>現在の音源に対する歌詞シーケンスの状態を切り替える（表示更新は呼び出し側）。</summary>
    public void SetActiveLyricSequence(string? sourcePath)
    {
        LyricSequenceAudioPath = string.IsNullOrWhiteSpace(sourcePath) ? null : Path.GetFullPath(sourcePath);
        var source = FindSourceByPath(LyricSequenceAudioPath);
        var isPrimarySource = LyricSequenceAudioPath is null
            || (!string.IsNullOrWhiteSpace(Project.AudioFilePath)
                && AudioPaths.Same(LyricSequenceAudioPath, Project.AudioFilePath));
        ActiveLyrics = source is null || (isPrimarySource && string.IsNullOrEmpty(source.Lyrics))
            ? Project.Lyrics
            : source.Lyrics;
        LyricUnits = JapaneseMoraParser.Parse(ActiveLyrics, Settings.RegisterAllCharacters).ToList();
        LyricIndex = FindNextUnassignedLyricPosition();
        CandidateEntries = null;
    }

    /// <summary>歌詞テキストをプロジェクトへ保存する（表示更新は呼び出し側）。</summary>
    public void SaveCurrentLyrics(string value)
    {
        ActiveLyrics = value;
        LyricUnits = JapaneseMoraParser.Parse(ActiveLyrics, Settings.RegisterAllCharacters).ToList();
        var sequencePath = LyricSequenceAudioPath ?? string.Empty;
        var maxPosition = LyricUnits.Count;

        foreach (var entry in Project.Phonemes.Where(entry =>
                     entry.LyricPosition.HasValue
                     && entry.LyricPosition.Value >= maxPosition
                     && (string.IsNullOrWhiteSpace(entry.SourceAudioPath)
                         || AudioPaths.Same(entry.SourceAudioPath, sequencePath))))
        {
            entry.LyricPosition = null;
        }

        var removedAssignments = Project.LyricAssignments
            .Where(assignment => AudioPaths.Same(assignment.AudioSourcePath, sequencePath) && assignment.Position >= maxPosition)
            .ToList();
        Project.LyricAssignments.RemoveAll(assignment =>
            AudioPaths.Same(assignment.AudioSourcePath, sequencePath) && assignment.Position >= maxPosition);
        foreach (var entryId in removedAssignments.Select(assignment => assignment.PhonemeEntryId).Distinct())
        {
            var entry = Project.Phonemes.FirstOrDefault(item => item.Id == entryId);
            if (entry is not null)
                entry.LyricPosition = Project.LyricAssignments
                    .FirstOrDefault(assignment => assignment.PhonemeEntryId == entryId)
                    ?.Position;
        }

        var source = FindSourceByPath(LyricSequenceAudioPath);
        if (source is not null)
            source.Lyrics = value;
        if (LyricSequenceAudioPath is null
            || (!string.IsNullOrWhiteSpace(Project.AudioFilePath)
                && AudioPaths.Same(LyricSequenceAudioPath, Project.AudioFilePath)))
            Project.Lyrics = value;

        LyricIndex = FindNextUnassignedLyricPosition();
        CandidateEntries = null;
    }
}

public static class AudioPaths
{
    public static string Normalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return string.Empty;

        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }

    public static bool SameNormalized(string? normalizedLeft, string? normalizedRight) =>
        string.Equals(normalizedLeft ?? string.Empty, normalizedRight ?? string.Empty, StringComparison.OrdinalIgnoreCase);

    public static bool Same(string? left, string? right) =>
        string.Equals(
            string.IsNullOrWhiteSpace(left) ? string.Empty : Path.GetFullPath(left),
            string.IsNullOrWhiteSpace(right) ? string.Empty : Path.GetFullPath(right),
            StringComparison.OrdinalIgnoreCase);

    public static bool IsWithinFolder(string filePath, string folderPath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || string.IsNullOrWhiteSpace(folderPath))
            return false;
        var fullFilePath = Path.GetFullPath(filePath);
        var fullFolderPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folderPath));
        var folderPrefix = Path.EndsInDirectorySeparator(fullFolderPath)
            ? fullFolderPath
            : fullFolderPath + Path.DirectorySeparatorChar;
        return string.Equals(fullFilePath, fullFolderPath, StringComparison.OrdinalIgnoreCase)
            || fullFilePath.StartsWith(folderPrefix, StringComparison.OrdinalIgnoreCase);
    }
}

public sealed record AudioSourceEditorState(
    AudioSourceInfo Source,
    bool IsBookmarked,
    List<string> Tags,
    string Memo,
    string Lyrics);

public sealed record EditorState(
    List<PhonemeEntry> Phonemes,
    List<LyricAssignment> Assignments,
    string ProjectLyrics,
    string ActiveLyrics,
    string? LyricSequenceAudioPath,
    int LyricIndex,
    List<AudioSourceEditorState> AudioSources,
    List<string> SelectedAudioSourcePaths,
    Guid? SelectedPhonemeId);
