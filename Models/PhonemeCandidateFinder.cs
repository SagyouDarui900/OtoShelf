using OnsoDb.Audio;

namespace OnsoDb.Models;

public static class PhonemeCandidateFinder
{
    public static IReadOnlyList<PhonemeCandidate> Find(
        IEnumerable<PhonemeEntry> entries,
        MoraContext context)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(context);

        var target = JapaneseMoraParser.NormalizePhoneme(context.Current.Text);
        var expectedKind = GetExpectedKind(context);
        return entries
            .Select(entry => Score(entry, target, context, expectedKind))
            .Where(candidate => candidate is not null)
            .Select(candidate => candidate!)
            .OrderByDescending(candidate => candidate.Score)
            .ThenBy(candidate => candidate.Entry.UseCount)
            .ThenBy(candidate => candidate.Entry.DurationSeconds)
            .ToList();
    }

    private static PhonemeCandidate? Score(
        PhonemeEntry entry,
        string target,
        MoraContext context,
        VoiceUnitKind expectedKind)
    {
        if (context.Current.IsBreath)
        {
            return entry.IsBreath || entry.Pronunciation.Equals("息", StringComparison.OrdinalIgnoreCase)
                ? new PhonemeCandidate(entry, 100, "ブレス")
                : null;
        }

        var pronunciation = JapaneseMoraParser.NormalizePhoneme(entry.Pronunciation);
        var label = JapaneseMoraParser.NormalizePhoneme(entry.Label);
        var exact = pronunciation == target || label == target;
        var suffix = pronunciation.EndsWith(target, StringComparison.Ordinal) || label.EndsWith(target, StringComparison.Ordinal);
        var equivalent = !exact && !suffix && (
            JapaneseMoraParser.ArePhoneticallyEquivalentKana(pronunciation, target)
            || JapaneseMoraParser.ArePhoneticallyEquivalentKana(label, target));
        var devoicedConsonantMatch = !exact && !suffix && !equivalent
            && context.Current.Vowel.Length == 0
            && context.Current.Consonant.Length > 0
            && entry.Vowel.Length == 0
            && MatchesConsonant(entry.Consonant, context.Current.Consonant);

        if (!exact && !suffix && !equivalent && !devoicedConsonantMatch)
            return null;

        int score;
        string primaryReason;
        if (exact)
        {
            score = 60;
            primaryReason = "発音一致";
        }
        else if (suffix)
        {
            score = 45;
            primaryReason = "末尾モーラ一致";
        }
        else if (devoicedConsonantMatch)
        {
            score = 50;
            primaryReason = "無声子音一致";
        }
        else
        {
            score = 35;
            primaryReason = "発音近似";
        }

        var reasons = new List<string> { primaryReason };
        if (entry.Kind == expectedKind)
        {
            score += 40;
            reasons.Add(expectedKind + "一致");
        }

        if (context.PreviousVowel.Length > 0 && MatchesVowel(entry.PreviousVowel, context.PreviousVowel))
        {
            score += 30;
            reasons.Add("前母音一致");
        }

        var directNextConsonantMatch = context.NextConsonant.Length > 0
            && MatchesConsonant(entry.NextConsonant, context.NextConsonant);
        if (directNextConsonantMatch)
        {
            score += 25;
            reasons.Add("次子音一致");
        }
        else if (target == "ん")
        {
            var expectedAllophone = JapaneseMoraParser.GetMoraicNasalAllophone(context.NextConsonant);
            var candidateAllophone = JapaneseMoraParser.GetMoraicNasalAllophone(entry.NextConsonant);
            if (expectedAllophone != MoraicNasalAllophone.None && expectedAllophone == candidateAllophone)
            {
                score += 20;
                reasons.Add($"ん調音点一致{JapaneseMoraParser.FormatNasalAllophoneLabel(expectedAllophone)}");
            }
        }

        if (entry.IsFavorite)
        {
            score += 5;
            reasons.Add("★お気に入り");
        }

        if (entry.UseCount > 0)
            score += Math.Min(entry.UseCount, 10);

        return new PhonemeCandidate(entry, score, string.Join("・", reasons));
    }

    private static VoiceUnitKind GetExpectedKind(MoraContext context)
    {
        if (context.Current.IsBreath)
            return VoiceUnitKind.Other;
        if (context.Current.Vowel.Length == 0)
            return context.PreviousVowel.Length > 0 ? VoiceUnitKind.VC : VoiceUnitKind.Other;
        if (context.Current.Consonant.Length == 0)
            return VoiceUnitKind.V;
        return context.PreviousVowel.Length > 0 ? VoiceUnitKind.VCV : VoiceUnitKind.CV;
    }

    private static bool MatchesVowel(string? stored, string expected) =>
        NormalizeVowel(stored) == NormalizeVowel(expected);

    private static bool MatchesConsonant(string? stored, string expected) =>
        NormalizeConsonant(stored) == NormalizeConsonant(expected);

    private static string NormalizeVowel(string? value)
    {
        var normalized = JapaneseMoraParser.NormalizePhoneme(value);
        if (normalized is "a" or "i" or "u" or "e" or "o")
            return normalized;
        var unit = JapaneseMoraParser.Parse(normalized).LastOrDefault();
        return unit is not null && unit.Vowel.Length > 0 ? unit.Vowel : normalized;
    }

    private static string NormalizeConsonant(string? value)
    {
        var normalized = JapaneseMoraParser.NormalizePhoneme(value);
        var unit = JapaneseMoraParser.Parse(normalized).LastOrDefault();
        return unit is not null && unit.Consonant.Length > 0 ? unit.Consonant.ToLowerInvariant() : normalized;
    }
}
