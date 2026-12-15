using System.Globalization;
using OtoShelf.Models;

namespace OtoShelf.Audio;

/// <summary>
/// 音源検索クエリを1回だけ分割した形。検索文字列の組み立てと
/// File.Exists の繰り返しを避けるため、一覧再構築では音源・音素ごとに
/// 検索文字列を1回だけ作って使い回す。
/// </summary>
public sealed class PreparedAudioSourceQuery
{
    internal PreparedAudioSourceQuery(string? query)
    {
        Branches = AudioSourceSearch.SplitOrBranches(query);
    }

    internal IReadOnlyList<string[]> Branches { get; }

    public bool IsEmpty => Branches.Count == 0;
}

public static class AudioSourceSearch
{
    public static PreparedAudioSourceQuery PrepareQuery(string? query) => new(query);

    public static bool Matches(AudioSourceInfo source, string query)
        => Matches(source, null, query);

    public static bool Matches(AudioSourceInfo source, PhonemeEntry? phoneme, string query)
    {
        var prepared = PrepareQuery(query);
        if (prepared.IsEmpty)
            return true;

        var searchText = BuildSearchText(source, phoneme);
        return prepared.Branches.Any(branch => MatchesBranch(searchText, branch));
    }

    public static bool Matches(AudioSourceInfo source, PreparedAudioSourceQuery prepared, bool sourceExists)
    {
        ArgumentNullException.ThrowIfNull(prepared);
        if (prepared.IsEmpty)
            return true;

        var searchText = BuildSourceSearchText(source, sourceExists);
        return prepared.Branches.Any(branch => MatchesBranch(searchText, branch));
    }

    public static bool Matches(
        AudioSourceInfo source,
        PhonemeEntry? phoneme,
        PreparedAudioSourceQuery prepared,
        bool sourceExists,
        string? prebuiltSourceSearchText = null,
        string? prebuiltPhonemeSearchText = null)
    {
        ArgumentNullException.ThrowIfNull(prepared);
        if (prepared.IsEmpty)
            return true;

        var sourceText = prebuiltSourceSearchText ?? BuildSourceSearchText(source, sourceExists);
        var searchText = phoneme is null
            ? sourceText
            : $"{sourceText} {prebuiltPhonemeSearchText ?? GetPhonemeSearchText(phoneme)}";
        return prepared.Branches.Any(branch => MatchesBranch(searchText, branch));
    }

    public static bool ContainsPhonemeSearchTerm(PhonemeEntry phoneme, string query)
    {
        var prepared = PrepareQuery(query);
        if (prepared.IsEmpty)
            return false;

        return ContainsPhonemeSearchTerm(phoneme, prepared, null);
    }

    public static bool ContainsPhonemeSearchTerm(
        PhonemeEntry phoneme,
        PreparedAudioSourceQuery prepared,
        string? prebuiltPhonemeSpecificSearchText)
    {
        ArgumentNullException.ThrowIfNull(prepared);
        if (prepared.IsEmpty)
            return false;

        var phonemeText = prebuiltPhonemeSpecificSearchText ?? GetPhonemeSpecificSearchText(phoneme);
        return prepared.Branches.Any(terms => terms
            .Where(term => !IsExclusionTerm(term))
            .Any(term => phonemeText.Contains(term, StringComparison.CurrentCultureIgnoreCase)));
    }

    public static string BuildSourceSearchText(AudioSourceInfo source, bool sourceExists) =>
        string.Join(" ", new[]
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
            !sourceExists ? "音源が見つかりません missing" : source.StatusMessage
        });

    public static string GetPhonemeSearchText(PhonemeEntry phoneme) => string.Join(" ", new[]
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

    public static string GetPhonemeSpecificSearchText(PhonemeEntry phoneme) => string.Join(" ", new[]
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

    internal static List<string[]> SplitOrBranches(string? query)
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
        var sourceText = BuildSourceSearchText(source, exists);
        return phoneme is null
            ? sourceText
            : $"{sourceText} {GetPhonemeSearchText(phoneme)}";
    }
}
