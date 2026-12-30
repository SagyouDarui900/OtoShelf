using System.Text.Json;
using OtoShelf.Audio;

namespace OtoShelf.Models;

public static class NativeProjectImporter
{
    private const long MaximumFileSize = 128 * 1024 * 1024;

    public static OnsoProject Import(string jsonPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jsonPath);
        var fullJsonPath = Path.GetFullPath(jsonPath);
        var fileInfo = new FileInfo(fullJsonPath);
        if (!fileInfo.Exists)
            throw new FileNotFoundException("音素DB形式のプロジェクトが見つかりません。", fullJsonPath);
        if (fileInfo.Length > MaximumFileSize)
            throw new InvalidDataException("プロジェクトファイルが大きすぎます。");

        var jsonBytes = File.ReadAllBytes(fullJsonPath);
        var jsonContent = jsonBytes.AsMemory();
        if (jsonContent.Span.StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }))
            jsonContent = jsonContent[3..];
        using var document = JsonDocument.Parse(jsonContent, new JsonDocumentOptions { MaxDepth = 64 });
        return Import(fullJsonPath, document.RootElement);
    }

    internal static OnsoProject Import(string fullJsonPath, JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("音素DB形式のプロジェクトのルートはJSONオブジェクトである必要があります。");

        var project = new OnsoProject
        {
            Name = GetOptionalString(root, "Name") ?? Path.GetFileNameWithoutExtension(fullJsonPath),
            NativeFormatVersion = GetOptionalString(root, "Version"),
            NativeSourceJsonPath = fullJsonPath,
            AudioFilePath = null,
            Lyrics = string.Empty
        };

        if (!root.TryGetProperty("SongData", out var songs) || songs.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("音素DB形式のプロジェクトにSongData配列がありません。");

        var sourceDirectory = Path.GetDirectoryName(fullJsonPath) ?? Environment.CurrentDirectory;
        var firstLyric = true;
        foreach (var song in songs.EnumerateArray())
        {
            if (song.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("SongDataの要素がオブジェクトではありません。");

            var originalPath = GetOptionalString(song, "Path") ?? string.Empty;
            var resolvedPath = ResolveAudioPath(originalPath, sourceDirectory);
            var lyric = GetOptionalString(song, "Lyric") ?? string.Empty;
            var playTimeMs = GetOptionalDouble(song, "PlayTime");
            var sampleRate = GetOptionalDouble(song, "SamplingRate");
            var source = new AudioSourceInfo
            {
                OriginalPath = originalPath,
                ResolvedPath = resolvedPath,
                FileName = string.IsNullOrEmpty(resolvedPath)
                    ? string.Empty
                    : Path.GetFileNameWithoutExtension(resolvedPath),
                Lyrics = lyric,
                DurationSeconds = playTimeMs is null ? null : ConvertMilliseconds(playTimeMs.Value, "PlayTime"),
                // 0 以下のサンプルレートは無視する（書き出し時は既定値 44100 になる）。
                SampleRate = sampleRate is > 0 ? sampleRate : null
            };
            project.AudioSources.Add(source);

            if (firstLyric)
            {
                project.AudioFilePath = string.IsNullOrEmpty(resolvedPath) ? null : resolvedPath;
                project.Lyrics = lyric;
                firstLyric = false;
            }

            if (!song.TryGetProperty("Children", out var children))
                continue;
            if (children.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("SongData.Childrenが配列ではありません。");

            var lyricMorae = JapaneseMoraParser.Parse(lyric);
            var childElements = children.EnumerateArray().ToArray();
            if (childElements.Any(child => child.ValueKind != JsonValueKind.Object))
                throw new InvalidDataException("Childrenの要素がオブジェクトではありません。");
            var canAssociateLyrics = lyricMorae.Count == childElements.Length
                && childElements.Select((child, index) =>
                {
                    var childName = GetOptionalString(child, "Name") ?? string.Empty;
                    var childMora = JapaneseMoraParser.Parse(childName).LastOrDefault();
                    return childMora is not null && childMora.Text == lyricMorae[index].Text;
                }).All(matches => matches);
            var childIndex = 0;
            foreach (var child in childElements)
            {
                if (child.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException("Childrenの要素がオブジェクトではありません。");

                var name = GetOptionalString(child, "Name") ?? string.Empty;
                var previousWord = GetOptionalString(child, "PrevWord") ?? string.Empty;
                var nextWord = GetOptionalString(child, "NextWord") ?? string.Empty;
                var startMs = GetOptionalDouble(child, "StartTime") ?? 0;
                var endMs = GetOptionalDouble(child, "EndTime") ?? startMs;
                var startSeconds = ConvertMilliseconds(startMs, "StartTime");
                var endSeconds = ConvertMilliseconds(endMs, "EndTime");
                if (endSeconds < startSeconds)
                    throw new InvalidDataException("音素の終了時刻が開始時刻より前です。");

                var nativeMidicent = GetOptionalDouble(child, "Midicent");
                var pitchMidi = nativeMidicent is >= 0 and <= 12700
                    ? nativeMidicent.Value / 100d
                    : (double?)null;
                double? pitchHz = pitchMidi is null
                    ? null
                    : 440d * Math.Pow(2, (pitchMidi.Value - 69) / 12d);
                var pitchLabel = GetOptionalString(child, "Pitch") ?? string.Empty;
                var isBreath = name.Equals("息", StringComparison.OrdinalIgnoreCase)
                    || name.Equals("br", StringComparison.OrdinalIgnoreCase);
                var pronunciation = isBreath ? "息" : name;
                var morae = JapaneseMoraParser.Parse(pronunciation);
                var finalMora = morae.LastOrDefault();
                var kind = isBreath
                    ? VoiceUnitKind.Other
                    : finalMora is null || finalMora.Vowel.Length == 0
                        ? previousWord.Length > 0 ? VoiceUnitKind.VC : VoiceUnitKind.Other
                        : finalMora.Consonant.Length == 0
                            ? VoiceUnitKind.V
                            : previousWord.Length > 0 ? VoiceUnitKind.VCV : VoiceUnitKind.CV;
                var favorite = GetOptionalBoolean(child, "Favorite");
                var entry = new PhonemeEntry
                {
                    Label = name,
                    Pronunciation = pronunciation,
                    FileName = source.FileName,
                    SourceAudioPath = resolvedPath,
                    ExportedAudioPath = ResolveAudioPath(GetOptionalString(child, "Path") ?? string.Empty, sourceDirectory),
                    Consonant = finalMora?.Consonant ?? string.Empty,
                    Vowel = finalMora?.Vowel ?? string.Empty,
                    Kind = kind,
                    PreviousVowel = previousWord,
                    NextConsonant = nextWord,
                    NativePreviousWord = previousWord,
                    NativeNextWord = nextWord,
                    IsBreath = isBreath,
                    IsFavorite = favorite,
                    UseCount = GetOptionalInt32(child, "UseCount") ?? 0,
                    Memo = GetOptionalString(child, "Memo") ?? string.Empty,
                    StartSeconds = startSeconds,
                    CueSeconds = startSeconds,
                    EndSeconds = endSeconds,
                    PitchLabel = pitchLabel,
                    NativeMidicent = nativeMidicent,
                    PitchMidi = pitchMidi,
                    PitchHz = pitchHz,
                    PitchSortValue = pitchMidi,
                    LyricPosition = canAssociateLyrics
                        ? childIndex
                        : null
                };
                project.Phonemes.Add(entry);
                if (entry.LyricPosition.HasValue)
                {
                    project.LyricAssignments.Add(new LyricAssignment
                    {
                        PhonemeEntryId = entry.Id,
                        Position = entry.LyricPosition.Value,
                        AudioSourcePath = resolvedPath
                    });
                }
                childIndex++;
            }
        }

        return project;
    }

    private static string ResolveAudioPath(string originalPath, string sourceDirectory)
    {
        if (string.IsNullOrWhiteSpace(originalPath))
            return string.Empty;

        try
        {
            return Path.GetFullPath(Path.IsPathFullyQualified(originalPath)
                ? originalPath
                : Path.Combine(sourceDirectory, originalPath));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new InvalidDataException($"音声ファイルのパスが不正です: {originalPath}", ex);
        }
    }

    private static double ConvertMilliseconds(double value, string propertyName)
    {
        if (!double.IsFinite(value) || value < 0)
            throw new InvalidDataException($"{propertyName}に不正な時刻が含まれています。");
        return value / 1000d;
    }

    private static string? GetOptionalString(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var value) || value.ValueKind == JsonValueKind.Null)
            return null;
        if (value.ValueKind == JsonValueKind.String)
            return value.GetString();
        if (value.ValueKind == JsonValueKind.Number)
            return value.GetRawText();
        throw new InvalidDataException($"{propertyName}は文字列である必要があります。");
    }

    private static double? GetOptionalDouble(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var value) || value.ValueKind == JsonValueKind.Null)
            return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) && double.IsFinite(number))
            return number;
        if (value.ValueKind == JsonValueKind.String
            && double.TryParse(value.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out number)
            && double.IsFinite(number))
            return number;
        throw new InvalidDataException($"{propertyName}が数値ではありません。");
    }

    private static int? GetOptionalInt32(JsonElement element, string propertyName)
    {
        var value = GetOptionalDouble(element, propertyName);
        if (value is null)
            return null;
        if (value < int.MinValue || value > int.MaxValue || value != Math.Truncate(value.Value))
            throw new InvalidDataException($"{propertyName}が整数の範囲外です。");
        return (int)value.Value;
    }

    private static bool GetOptionalBoolean(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var value) || value.ValueKind == JsonValueKind.Null)
            return false;
        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw new InvalidDataException($"{propertyName}は真偽値である必要があります。")
        };
    }
}
