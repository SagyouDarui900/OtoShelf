using OtoShelf.Audio;

namespace OtoShelf.Models;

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
        // 母音・子音の正規化はParseを伴うため、検索1回の中で同じ文字列への
        // 繰り返しをメモ化する。相異なる値は母音5種・子音20種程度に限られる。
        var normalization = new NormalizationMemo();
        return entries
            .Select(entry => Score(entry, target, context, expectedKind, normalization))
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
        VoiceUnitKind expectedKind,
        NormalizationMemo normalization)
    {
        if (context.Current.IsBreath)
        {
            return entry.IsBreath || entry.Pronunciation.Equals("息", StringComparison.OrdinalIgnoreCase)
                ? new PhonemeCandidate(entry, 100, "ブレス")
                : null;
        }

        // 検索用に保持済みの正規化値を使う（NormalizePhonemeの再計算を避ける）。
        // 保持値は元フィールドの現在値と照合して再計算されるため、従来の
        // 都度正規化と結果は一致する。
        var pronunciation = entry.NormalizedPronunciation;
        var label = entry.NormalizedLabel;
        var exact = pronunciation == target || label == target;
        var suffix = target.Length > 0
            && (pronunciation.EndsWith(target, StringComparison.Ordinal) || label.EndsWith(target, StringComparison.Ordinal));
        var equivalent = !exact && !suffix && (
            JapaneseMoraParser.ArePhoneticallyEquivalentKana(pronunciation, target)
            || JapaneseMoraParser.ArePhoneticallyEquivalentKana(label, target));
        var devoicedConsonantMatch = !exact && !suffix && !equivalent
            && context.Current.Vowel.Length == 0
            && context.Current.Consonant.Length > 0
            && entry.Vowel.Length == 0
            && normalization.MatchesConsonant(entry.Consonant, context.Current.Consonant);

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

        if (context.PreviousVowel.Length > 0 && normalization.MatchesVowel(entry.PreviousVowel, context.PreviousVowel))
        {
            score += 30;
            reasons.Add("前母音一致");
        }

        var directNextConsonantMatch = context.NextConsonant.Length > 0
            && normalization.MatchesConsonant(entry.NextConsonant, context.NextConsonant);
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

        // 目標ピッチが設定されている場合は、ピッチが近い音素ほど高く評価する。
        // ピッチシフト量が小さい素材ほど音質が保たれるためである。
        // 目標ピッチ未設定時は従来スコアと完全一致する。
        if (context.TargetPitchMidi is { } targetPitch && double.IsFinite(targetPitch))
        {
            if (entry.PitchMidi is { } entryPitch && double.IsFinite(entryPitch))
            {
                var cents = (entryPitch - targetPitch) * 100.0;
                score += PitchFitScore(cents);
                reasons.Add(FormatPitchDifference(cents));
            }
            else
            {
                reasons.Add("ピッチ未推定");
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

    /// <summary>
    /// 目標ピッチとのセント差（符号付き）に対する加点。差の絶対値で段階的に決まる。
    /// 25セント以内+50、50以内+46、100以内+40、150以内+34、200以内+28、
    /// 300以内+18、400以内+10、500以内+4、500超は+0。
    /// </summary>
    private static int PitchFitScore(double centsDifference)
    {
        var absolute = Math.Abs(centsDifference);
        return absolute switch
        {
            <= 25 => 50,
            <= 50 => 46,
            <= 100 => 40,
            <= 150 => 34,
            <= 200 => 28,
            <= 300 => 18,
            <= 400 => 10,
            <= 500 => 4,
            _ => 0
        };
    }

    private static string FormatPitchDifference(double centsDifference)
    {
        var clamped = Math.Clamp(Math.Round(centsDifference), -999_999, 999_999);
        var rounded = (int)clamped;
        var sign = rounded >= 0 ? "+" : "-";
        return $"ピッチ差{sign}{Math.Abs(rounded)}セント";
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

    /// <summary>
    /// 母音・子音の正規化結果を文字列ごとにメモ化する。
    /// 正規化の計算内容は従来と同一であり、同じ入力への繰り返し計算だけを除く。
    /// </summary>
    private sealed class NormalizationMemo
    {
        private readonly Dictionary<string, string> vowels = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> consonants = new(StringComparer.Ordinal);

        public bool MatchesVowel(string? stored, string expected) =>
            NormalizeVowel(stored) == NormalizeVowel(expected);

        public bool MatchesConsonant(string? stored, string expected) =>
            NormalizeConsonant(stored) == NormalizeConsonant(expected);

        private string NormalizeVowel(string? value)
        {
            var key = value ?? string.Empty;
            if (vowels.TryGetValue(key, out var cached))
                return cached;

            var normalized = JapaneseMoraParser.NormalizePhoneme(value);
            string result;
            if (normalized is "a" or "i" or "u" or "e" or "o")
            {
                result = normalized;
            }
            else
            {
                var unit = JapaneseMoraParser.Parse(normalized).LastOrDefault();
                result = unit is not null && unit.Vowel.Length > 0 ? unit.Vowel : normalized;
            }

            vowels[key] = result;
            return result;
        }

        private string NormalizeConsonant(string? value)
        {
            var key = value ?? string.Empty;
            if (consonants.TryGetValue(key, out var cached))
                return cached;

            var normalized = JapaneseMoraParser.NormalizePhoneme(value);
            var unit = JapaneseMoraParser.Parse(normalized).LastOrDefault();
            var result = unit is not null && unit.Consonant.Length > 0
                ? unit.Consonant.ToLowerInvariant()
                : normalized;
            consonants[key] = result;
            return result;
        }
    }
}
