using OnsoDb.Audio;

namespace OnsoDb.Models;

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

public static class PhonemeSearch
{
    public static bool Matches(PhonemeEntry entry, PhonemeFilterCriteria criteria)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(criteria);

        if (!MatchesAnyOrToken(criteria.FileName, token =>
                entry.FileName.Contains(token, StringComparison.OrdinalIgnoreCase)))
            return false;

        if (!MatchesAnyOrToken(criteria.Vowel, token =>
                MatchesField(entry.Vowel, token, criteria.ExactMatch)))
            return false;

        if (!MatchesAnyOrToken(criteria.Consonant, token => MatchesConsonant(entry, token, criteria.ExactMatch)))
            return false;

        if (!MatchesAnyOrToken(criteria.PreviousVowel, token =>
                MatchesField(entry.PreviousVowel, token, criteria.ExactMatch)))
            return false;

        if (!MatchesAnyOrToken(criteria.NextConsonant, token =>
                MatchesConsonantValue(entry.NextConsonant, token, criteria.ExactMatch)))
            return false;

        if (!MatchesAnyOrToken(criteria.FreeText, token => MatchesFreeText(entry, token, criteria.ExactMatch)))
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

        var normalized = JapaneseMoraParser.NormalizePhoneme(entry.Pronunciation);
        return filter switch
        {
            PhoneticAttributeFilter.Breath => entry.IsBreath || normalized is "息" or "br",
            PhoneticAttributeFilter.NasalAllophone => normalized == "ん",
            PhoneticAttributeFilter.VoicedConsonant => !entry.IsBreath && JapaneseMoraParser.IsVoicedConsonant(entry.Consonant),
            PhoneticAttributeFilter.DevoicedOnly => !entry.IsBreath
                && string.IsNullOrWhiteSpace(entry.Vowel)
                && JapaneseMoraParser.IsDevoiceableConsonant(entry.Consonant),
            PhoneticAttributeFilter.VoicelessConsonant => !entry.IsBreath
                && JapaneseMoraParser.IsDevoiceableConsonant(entry.Consonant),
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
        var normalized = JapaneseMoraParser.NormalizePhoneme(entry.Pronunciation);
        if (entry.IsBreath || normalized is "息" or "br")
            return "息";

        if (normalized == "ん")
        {
            var allophone = JapaneseMoraParser.GetMoraicNasalAllophone(entry.NextConsonant);
            var tag = JapaneseMoraParser.FormatNasalAllophoneLabel(allophone);
            return string.IsNullOrEmpty(tag) ? "ん" : $"ん{tag}";
        }

        if (normalized == "を")
            return "母音[o]";

        if (JapaneseMoraParser.IsVoicedConsonant(entry.Consonant))
            return "有声";

        if (JapaneseMoraParser.IsDevoiceableConsonant(entry.Consonant))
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

    private static bool MatchesAnyOrToken(string? query, Func<string, bool> predicate)
    {
        var tokens = SplitOrTokens(query);
        if (tokens.Count == 0)
            return true;

        return tokens.Any(predicate);
    }

    private static bool MatchesConsonant(PhonemeEntry entry, string token, bool exactMatch)
    {
        if (MatchesConsonantValue(entry.Consonant, token, exactMatch))
            return true;

        var variants = JapaneseMoraParser.GetConsonantVariants(entry.Pronunciation);
        return variants.Any(variant => MatchesField(variant, token, exactMatch));
    }

    private static bool MatchesConsonantValue(string? consonant, string token, bool exactMatch)
    {
        if (MatchesField(consonant, token, exactMatch))
            return true;

        var variants = JapaneseMoraParser.ExpandConsonantCode(consonant);
        return variants.Any(variant => MatchesField(variant, token, exactMatch));
    }

    private static bool MatchesFreeText(PhonemeEntry entry, string token, bool exactMatch)
    {
        var normalizedToken = JapaneseMoraParser.NormalizePhoneme(token);
        if (MatchesField(entry.Pronunciation, token, exactMatch)
            || (!string.IsNullOrEmpty(normalizedToken)
                && MatchesField(JapaneseMoraParser.NormalizePhoneme(entry.Pronunciation), normalizedToken, exactMatch))
            || MatchesField(entry.Vowel, token, exactMatch)
            || MatchesConsonant(entry, token, exactMatch))
        {
            return true;
        }

        var romajiReadings = JapaneseMoraParser.GetRomajiReadings(entry.Pronunciation);
        if (romajiReadings.Any(reading => MatchesField(reading, token, exactMatch)))
            return true;

        if (!exactMatch)
        {
            return MatchesField(entry.PreviousVowel, token, exactMatch: false)
                || MatchesField(entry.NextConsonant, token, exactMatch: false)
                || MatchesField(entry.Memo, token, exactMatch: false);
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
