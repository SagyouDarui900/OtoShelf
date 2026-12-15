using OtoShelf.Audio;

namespace OtoShelf.Models;

public enum PhoneticAttributeFilter
{
    All,
    VoicedConsonant,
    VoicelessConsonant,
    DevoicedOnly,
    NasalAllophone,
    VowelOnly,
    Breath
}

public sealed record PhonemeFilterCriteria(
    string FileName = "",
    string Vowel = "",
    string Consonant = "",
    string PreviousVowel = "",
    string NextConsonant = "",
    string FreeText = "",
    bool ExactMatch = false,
    bool ShowAllWhenEmpty = true,
    PhoneticAttributeFilter PhoneticAttribute = PhoneticAttributeFilter.All)
{
    public bool IsAllEmpty =>
        string.IsNullOrWhiteSpace(FileName)
        && string.IsNullOrWhiteSpace(Vowel)
        && string.IsNullOrWhiteSpace(Consonant)
        && string.IsNullOrWhiteSpace(PreviousVowel)
        && string.IsNullOrWhiteSpace(NextConsonant)
        && string.IsNullOrWhiteSpace(FreeText)
        && PhoneticAttribute == PhoneticAttributeFilter.All;
}

/// <summary>
/// 検索条件を1回だけ前処理した形。トークン分割とフリー検索トークンの
/// 正規化を検索1回につき1回だけ行い、全件走査では保持値との比較のみを行う。
/// </summary>
public sealed class PreparedPhonemeFilter
{
    internal PreparedPhonemeFilter(PhonemeFilterCriteria criteria)
    {
        Criteria = criteria;
        FileNameTokens = PhonemeSearch.SplitOrTokens(criteria.FileName);
        VowelTokens = PhonemeSearch.SplitOrTokens(criteria.Vowel);
        ConsonantTokens = PhonemeSearch.SplitOrTokens(criteria.Consonant);
        PreviousVowelTokens = PhonemeSearch.SplitOrTokens(criteria.PreviousVowel);
        NextConsonantTokens = PhonemeSearch.SplitOrTokens(criteria.NextConsonant);
        FreeTextTokens = PhonemeSearch.SplitOrTokens(criteria.FreeText)
            .Select(token => new FreeTextToken(token, JapaneseMoraParser.NormalizePhoneme(token)))
            .ToArray();
    }

    public PhonemeFilterCriteria Criteria { get; }

    internal IReadOnlyList<string> FileNameTokens { get; }
    internal IReadOnlyList<string> VowelTokens { get; }
    internal IReadOnlyList<string> ConsonantTokens { get; }
    internal IReadOnlyList<string> PreviousVowelTokens { get; }
    internal IReadOnlyList<string> NextConsonantTokens { get; }
    internal IReadOnlyList<FreeTextToken> FreeTextTokens { get; }

    internal readonly record struct FreeTextToken(string Raw, string Normalized);
}

public static class PhonemeSearch
{
    public static PreparedPhonemeFilter Prepare(PhonemeFilterCriteria criteria)
    {
        ArgumentNullException.ThrowIfNull(criteria);
        return new PreparedPhonemeFilter(criteria);
    }

    public static bool Matches(PhonemeEntry entry, PhonemeFilterCriteria criteria) =>
        Matches(entry, Prepare(criteria));

    public static bool Matches(PhonemeEntry entry, PreparedPhonemeFilter prepared)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(prepared);

        var criteria = prepared.Criteria;
        var exactMatch = criteria.ExactMatch;

        if (!MatchesAnyToken(prepared.FileNameTokens, token =>
                (entry.FileName ?? string.Empty).Contains(token, StringComparison.OrdinalIgnoreCase)))
            return false;

        if (!MatchesAnyToken(prepared.VowelTokens, token =>
                MatchesField(entry.Vowel, token, exactMatch)))
            return false;

        if (!MatchesAnyToken(prepared.ConsonantTokens, token => MatchesConsonant(entry, token, exactMatch)))
            return false;

        if (!MatchesAnyToken(prepared.PreviousVowelTokens, token =>
                MatchesField(entry.PreviousVowel, token, exactMatch)))
            return false;

        if (!MatchesAnyToken(prepared.NextConsonantTokens, token =>
                MatchesConsonantValue(entry.NextConsonant, entry.NextConsonantExpansions, token, exactMatch)))
            return false;

        if (!MatchesAnyToken(prepared.FreeTextTokens, token => MatchesFreeText(entry, token, exactMatch)))
            return false;

        if (!MatchesPhoneticAttribute(entry, criteria.PhoneticAttribute))
            return false;

        return true;
    }

    public static bool MatchesPhoneticAttribute(PhonemeEntry entry, PhoneticAttributeFilter filter)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (filter == PhoneticAttributeFilter.All)
            return true;

        var normalized = entry.NormalizedPronunciation;
        return filter switch
        {
            PhoneticAttributeFilter.Breath => entry.IsBreath || normalized is "息" or "br",
            PhoneticAttributeFilter.NasalAllophone => normalized == "ん",
            PhoneticAttributeFilter.VoicedConsonant => !entry.IsBreath && entry.IsVoicedConsonantCached,
            PhoneticAttributeFilter.DevoicedOnly => !entry.IsBreath
                && string.IsNullOrWhiteSpace(entry.Vowel)
                && entry.IsDevoiceableConsonantCached,
            PhoneticAttributeFilter.VoicelessConsonant => !entry.IsBreath
                && entry.IsDevoiceableConsonantCached,
            PhoneticAttributeFilter.VowelOnly => !entry.IsBreath
                && normalized != "ん"
                && string.IsNullOrWhiteSpace(entry.Consonant)
                && !string.IsNullOrWhiteSpace(entry.Vowel),
            _ => true
        };
    }

    public static string FormatPhoneticBadge(PhonemeEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var normalized = entry.NormalizedPronunciation;
        if (entry.IsBreath || normalized is "息" or "br")
            return "息";

        if (normalized == "ん")
        {
            var tag = entry.NasalAllophoneLabelCached;
            return string.IsNullOrEmpty(tag) ? "ん" : $"ん{tag}";
        }

        if (normalized == "を")
            return "母音[o]";

        if (entry.IsVoicedConsonantCached)
            return "有声";

        if (entry.IsDevoiceableConsonantCached)
            return string.IsNullOrWhiteSpace(entry.Vowel) ? "無声化" : "無声";

        if (!string.IsNullOrWhiteSpace(entry.Vowel))
            return "母音";

        return string.Empty;
    }

    public static IReadOnlyList<string> SplitOrTokens(string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
            return [];

        return query
            .Split(["||"], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
    }

    private static bool MatchesAnyToken<T>(IReadOnlyList<T> tokens, Func<T, bool> predicate)
    {
        if (tokens.Count == 0)
            return true;

        for (var i = 0; i < tokens.Count; i++)
        {
            if (predicate(tokens[i]))
                return true;
        }

        return false;
    }

    private static bool MatchesConsonant(PhonemeEntry entry, string token, bool exactMatch)
    {
        if (MatchesConsonantValue(entry.Consonant, entry.ConsonantExpansions, token, exactMatch))
            return true;

        var variants = entry.PronunciationConsonantVariants;
        for (var i = 0; i < variants.Count; i++)
        {
            if (MatchesField(variants[i], token, exactMatch))
                return true;
        }

        return false;
    }

    private static bool MatchesConsonantValue(
        string? consonant,
        IReadOnlyList<string> expansions,
        string token,
        bool exactMatch)
    {
        if (MatchesField(consonant, token, exactMatch))
            return true;

        for (var i = 0; i < expansions.Count; i++)
        {
            if (MatchesField(expansions[i], token, exactMatch))
                return true;
        }

        return false;
    }

    private static bool MatchesFreeText(PhonemeEntry entry, PreparedPhonemeFilter.FreeTextToken token, bool exactMatch)
    {
        var rawToken = token.Raw;
        var normalizedToken = token.Normalized;
        if (MatchesField(entry.Pronunciation, rawToken, exactMatch)
            || (!string.IsNullOrEmpty(normalizedToken)
                && MatchesField(entry.NormalizedPronunciation, normalizedToken, exactMatch))
            || MatchesField(entry.Vowel, rawToken, exactMatch)
            || MatchesConsonant(entry, rawToken, exactMatch))
        {
            return true;
        }

        var romajiReadings = entry.RomajiReadings;
        for (var i = 0; i < romajiReadings.Count; i++)
        {
            if (MatchesField(romajiReadings[i], rawToken, exactMatch))
                return true;
        }

        if (!exactMatch)
        {
            return MatchesField(entry.PreviousVowel, rawToken, exactMatch: false)
                || MatchesField(entry.NextConsonant, rawToken, exactMatch: false)
                || MatchesField(entry.Memo, rawToken, exactMatch: false);
        }

        return false;
    }

    private static bool MatchesField(string? value, string token, bool exactMatch)
    {
        if (string.IsNullOrEmpty(value))
            return false;

        return exactMatch
            ? value.Equals(token, StringComparison.OrdinalIgnoreCase)
            : value.Contains(token, StringComparison.OrdinalIgnoreCase);
    }
}
