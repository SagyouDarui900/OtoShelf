using System.Text.Json;
using OtoShelf.Audio;

namespace OtoShelf.Models;

public static class NativeProjectExporter
{
    private static readonly JsonSerializerOptions IndentedJsonOptions = new() { WriteIndented = true };

    public static void Export(OnsoProject project, string destinationPath)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);

        var fullDestination = Path.GetFullPath(destinationPath);
        if (!string.IsNullOrWhiteSpace(project.NativeSourceJsonPath)
            && string.Equals(
                fullDestination,
                Path.GetFullPath(project.NativeSourceJsonPath),
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("インポート元の音素DB形式JSONファイルには上書き書き出しできません。別名で保存してください。");
        }

        var destinationDirectory = Path.GetDirectoryName(fullDestination) ?? string.Empty;
        var songs = BuildSongList(project, destinationDirectory);

        var payload = new
        {
            Version = string.IsNullOrWhiteSpace(project.NativeFormatVersion) ? "1.3.1" : project.NativeFormatVersion,
            Name = string.IsNullOrWhiteSpace(project.Name)
                ? Path.GetFileNameWithoutExtension(fullDestination)
                : project.Name,
            SongData = songs
        };

        var json = JsonSerializer.Serialize(payload, IndentedJsonOptions);
        ProjectFileStore.Save(fullDestination, json);
    }

    private static List<object> BuildSongList(OnsoProject project, string destinationDirectory)
    {
        var sources = project.AudioSources.ToList();
        if (sources.Count == 0 && !string.IsNullOrWhiteSpace(project.AudioFilePath))
        {
            sources.Add(new AudioSourceInfo
            {
                OriginalPath = project.AudioFilePath,
                ResolvedPath = project.AudioFilePath,
                FileName = Path.GetFileNameWithoutExtension(project.AudioFilePath),
                Lyrics = project.Lyrics
            });
        }

        var assignedSourcePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var songs = new List<object>();

        foreach (var source in sources)
        {
            var sourcePath = string.IsNullOrWhiteSpace(source.ResolvedPath) ? source.OriginalPath : source.ResolvedPath;
            var normalizedSource = NormalizePath(sourcePath);
            if (!string.IsNullOrEmpty(normalizedSource))
                assignedSourcePaths.Add(normalizedSource);

            var children = project.Phonemes
                .Where(entry => string.Equals(NormalizePath(entry.SourceAudioPath), normalizedSource, StringComparison.OrdinalIgnoreCase))
                .OrderBy(entry => entry.StartSeconds)
                .Select(entry => BuildChild(entry, destinationDirectory))
                .ToList();

            var lyric = !string.IsNullOrEmpty(source.Lyrics)
                ? source.Lyrics
                : string.Equals(normalizedSource, NormalizePath(project.AudioFilePath), StringComparison.OrdinalIgnoreCase)
                    ? project.Lyrics
                    : string.Empty;

            songs.Add(new
            {
                Path = ToRelativeOrOriginalPath(sourcePath, destinationDirectory),
                PlayTime = (source.DurationSeconds ?? 0) * 1000.0,
                SamplingRate = source.SampleRate ?? 44100.0,
                Lyric = lyric,
                Children = children
            });
        }

        var orphanGroups = project.Phonemes
            .Where(entry => !assignedSourcePaths.Contains(NormalizePath(entry.SourceAudioPath)))
            .GroupBy(entry => NormalizePath(entry.SourceAudioPath), StringComparer.OrdinalIgnoreCase);
        foreach (var group in orphanGroups)
        {
            var firstPath = group.First().SourceAudioPath;
            songs.Add(new
            {
                Path = ToRelativeOrOriginalPath(firstPath, destinationDirectory),
                PlayTime = 0.0,
                SamplingRate = 44100.0,
                Lyric = string.Empty,
                Children = group.OrderBy(entry => entry.StartSeconds).Select(entry => BuildChild(entry, destinationDirectory)).ToList()
            });
        }

        return songs;
    }

    private static object BuildChild(PhonemeEntry entry, string destinationDirectory)
    {
        var midicent = entry.NativeMidicent
            ?? (entry.PitchMidi is { } midi && double.IsFinite(midi) ? Math.Round(midi * 100.0, MidpointRounding.AwayFromZero) : 0.0);
        var pitchLabel = WaveformTimelineLayout.FormatNoteName(entry);

        return new
        {
            Name = string.IsNullOrWhiteSpace(entry.Pronunciation) ? entry.Label : entry.Pronunciation,
            Pitch = pitchLabel,
            Midicent = midicent,
            Path = string.IsNullOrWhiteSpace(entry.ExportedAudioPath)
                ? string.Empty
                : ToRelativeOrOriginalPath(entry.ExportedAudioPath, destinationDirectory),
            PrevWord = string.IsNullOrWhiteSpace(entry.PreviousVowel) ? entry.NativePreviousWord : entry.PreviousVowel,
            NextWord = string.IsNullOrWhiteSpace(entry.NextConsonant) ? entry.NativeNextWord : entry.NextConsonant,
            Favorite = entry.IsFavorite,
            UseCount = entry.UseCount,
            Memo = entry.Memo,
            StartTime = entry.StartSeconds * 1000.0,
            EndTime = entry.EndSeconds * 1000.0
        };
    }

    private static string NormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return string.Empty;
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            // 不正パスは元の文字列のまま通す。書き出し全体を止めない。
            return path;
        }
    }

    private static string ToRelativeOrOriginalPath(string path, string baseDirectory)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(baseDirectory))
            return path;

        try
        {
            return Path.GetRelativePath(baseDirectory, Path.GetFullPath(path));
        }
        catch (Exception ex) when (ex is ArgumentException or PathTooLongException)
        {
            AppLog.Write(AppLogCategories.NativeProjectExporterMakeRelativePath, ex);
            return path;
        }
    }
}
