using System.Globalization;
using OnsoDb.Models;

namespace OnsoDb.Audio;

public static class AudioSourceSearch
{
    public static bool Matches(AudioSourceInfo source, string query)
        => Matches(source, null, query);

    public static bool Matches(AudioSourceInfo source, PhonemeEntry? phoneme, string query)
    {
        var branches = SplitOrBranches(query);
        if (branches.Count == 0)
            return true;

        var searchText = BuildSearchText(source, phoneme);
        return branches.Any(branch => MatchesBranch(searchText, branch));
    }

    public static bool ContainsPhonemeSearchTerm(PhonemeEntry phoneme, string query)
    {
        var branches = SplitOrBranches(query);
        if (branches.Count == 0)
            return false;

        var phonemeText = GetPhonemeSpecificSearchText(phoneme);
        return branches.Any(terms => terms
            .Where(term => !IsExclusionTerm(term))
            .Any(term => phonemeText.Contains(term, StringComparison.CurrentCultureIgnoreCase)));
    }

    private static List<string[]> SplitOrBranches(string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
            return [];

        return query
            .Split(["||"], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(branch => branch.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Where(terms => terms.Length > 0)
            .ToList();
    }

    private static bool MatchesBranch(string searchText, string[] terms)
    {
        foreach (var term in terms)
        {
            if (IsExclusionTerm(term))
            {
                if (searchText.Contains(term[1..], StringComparison.CurrentCultureIgnoreCase))
                    return false;
            }
            else if (!searchText.Contains(term, StringComparison.CurrentCultureIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsExclusionTerm(string term) =>
        term.Length > 1 && term[0] == '-';

    private static string BuildSearchText(AudioSourceInfo source, PhonemeEntry? phoneme)
    {
        var exists = !string.IsNullOrWhiteSpace(source.ResolvedPath) && File.Exists(source.ResolvedPath);
        var sourceText = string.Join(" ", new[]
        {
            source.FileName,
            Path.GetFileName(source.ResolvedPath),
            source.OriginalPath,
            source.ResolvedPath,
            source.Lyrics,
            string.Join(" ", source.Tags ?? []),
            source.Memo,
            Path.GetExtension(source.ResolvedPath),
            source.DurationSeconds?.ToString(CultureInfo.CurrentCulture),
            source.SampleRate?.ToString(CultureInfo.CurrentCulture),
            source.BitsPerSample?.ToString(CultureInfo.CurrentCulture),
            source.Channels?.ToString(CultureInfo.CurrentCulture),
            source.IsBookmarked ? "お気に入り bookmark favorite" : string.Empty,
            !exists ? "音源が見つかりません missing" : source.StatusMessage
        });
        return phoneme is null
            ? sourceText
            : $"{sourceText} {GetPhonemeSearchText(phoneme)}";
    }

    private static string GetPhonemeSearchText(PhonemeEntry phoneme) => string.Join(" ", new[]
    {
        phoneme.Label,
        phoneme.FileName,
        phoneme.SourceAudioPath,
        phoneme.ExportedAudioPath,
        phoneme.Pronunciation,
        phoneme.Consonant,
        phoneme.Vowel,
        phoneme.Kind.ToString(),
        phoneme.PreviousVowel,
        phoneme.NextConsonant,
        phoneme.Memo,
        phoneme.IsBreath ? "息 ブレス breath" : string.Empty,
        phoneme.IsFavorite ? "お気に入り favorite" : string.Empty,
        phoneme.UseCount.ToString(CultureInfo.CurrentCulture),
        phoneme.StartSeconds.ToString(CultureInfo.CurrentCulture),
        phoneme.CueSeconds.ToString(CultureInfo.CurrentCulture),
        phoneme.EndSeconds.ToString(CultureInfo.CurrentCulture),
        phoneme.PitchHz?.ToString(CultureInfo.CurrentCulture),
        phoneme.PitchMidi?.ToString(CultureInfo.CurrentCulture),
        phoneme.NativePreviousWord,
        phoneme.NativeNextWord
    });

    private static string GetPhonemeSpecificSearchText(PhonemeEntry phoneme) => string.Join(" ", new[]
    {
        phoneme.Label,
        phoneme.Pronunciation,
        phoneme.Consonant,
        phoneme.Vowel,
        phoneme.Kind.ToString(),
        phoneme.PreviousVowel,
        phoneme.NextConsonant,
        phoneme.Memo,
        phoneme.IsBreath ? "息 ブレス breath" : string.Empty,
        phoneme.IsFavorite ? "お気に入り favorite" : string.Empty,
        phoneme.UseCount.ToString(CultureInfo.CurrentCulture),
        phoneme.StartSeconds.ToString(CultureInfo.CurrentCulture),
        phoneme.CueSeconds.ToString(CultureInfo.CurrentCulture),
        phoneme.EndSeconds.ToString(CultureInfo.CurrentCulture),
        phoneme.PitchHz?.ToString(CultureInfo.CurrentCulture),
        phoneme.PitchMidi?.ToString(CultureInfo.CurrentCulture),
        phoneme.NativePreviousWord,
        phoneme.NativeNextWord
    });
}
