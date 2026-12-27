using System.Globalization;
using System.Text;

namespace OtoShelf.Audio;

public sealed record MoraUnit(string Text, string Consonant, string Vowel, bool IsBreath = false);

public sealed record MoraContext(
    int Position,
    MoraUnit Current,
    string PreviousVowel,
    string NextConsonant,
    double? TargetPitchMidi = null);

public enum MoraicNasalAllophone
{
    None,
    BilabialM,
    AlveolarN,
    PalatalNy,
    VelarNg,
    NasalizedVowel,
    UvularN
}

public static class JapaneseMoraParser
{
    private static readonly HashSet<string> SmallKana =
    [
        "ゃ", "ゅ", "ょ", "ぁ", "ぃ", "ぅ", "ぇ", "ぉ", "ゎ", "ゕ", "ゖ"
    ];

    private static readonly Dictionary<char, string> Consonants = new()
    {
        ['か'] = "k", ['き'] = "k", ['く'] = "k", ['け'] = "k", ['こ'] = "k",
        ['が'] = "g", ['ぎ'] = "g", ['ぐ'] = "g", ['げ'] = "g", ['ご'] = "g",
        ['さ'] = "s", ['し'] = "sh", ['す'] = "s", ['せ'] = "s", ['そ'] = "s",
        ['ざ'] = "z", ['じ'] = "j", ['ず'] = "z", ['ぜ'] = "z", ['ぞ'] = "z",
        ['た'] = "t", ['ち'] = "ch", ['つ'] = "ts", ['て'] = "t", ['と'] = "t",
        ['だ'] = "d", ['ぢ'] = "j", ['づ'] = "z", ['で'] = "d", ['ど'] = "d",
        ['な'] = "n", ['に'] = "n", ['ぬ'] = "n", ['ね'] = "n", ['の'] = "n",
        ['は'] = "h", ['ひ'] = "h", ['ふ'] = "f", ['へ'] = "h", ['ほ'] = "h",
        ['ば'] = "b", ['び'] = "b", ['ぶ'] = "b", ['べ'] = "b", ['ぼ'] = "b",
        ['ぱ'] = "p", ['ぴ'] = "p", ['ぷ'] = "p", ['ぺ'] = "p", ['ぽ'] = "p",
        ['ま'] = "m", ['み'] = "m", ['む'] = "m", ['め'] = "m", ['も'] = "m",
        ['や'] = "y", ['ゆ'] = "y", ['よ'] = "y",
        ['ら'] = "r", ['り'] = "r", ['る'] = "r", ['れ'] = "r", ['ろ'] = "r",
        ['わ'] = "w", ['ゐ'] = "w", ['ゑ'] = "w", ['を'] = "w",
        ['ゔ'] = "v"
    };

    private static readonly Dictionary<char, string> Vowels = CreateVowelMap();

    private static readonly HashSet<string> ConsonantCodeSet = CreateConsonantCodeSet();

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, IReadOnlyList<string>> ExpandConsonantCache =
        new(StringComparer.Ordinal);

    private static HashSet<string> CreateConsonantCodeSet()
    {
        var set = new HashSet<string>(Consonants.Values, StringComparer.OrdinalIgnoreCase)
        {
            "n", "q", "dj", "dz"
        };
        return set;
    }

    public static IReadOnlyList<MoraUnit> Parse(string? lyrics) =>
        Parse(lyrics, includeAllCharacters: false);

    public static IReadOnlyList<MoraUnit> Parse(string? lyrics, bool includeAllCharacters) =>
        Parse(lyrics, includeAllCharacters, englishOverrides: null);

    /// <summary>
    /// 歌詞をモーラ列へ解析する。英単語は <see cref="EnglishKanaConverter"/> でカタカナ読みへ変換し、
    /// その仮名モーラ列として扱う。englishOverrides はプロジェクトの読み上書き辞書である。
    /// </summary>
    public static IReadOnlyList<MoraUnit> Parse(
        string? lyrics,
        bool includeAllCharacters,
        IReadOnlyDictionary<string, string>? englishOverrides) =>
        ParseCore(lyrics, includeAllCharacters, englishOverrides).Select(item => item.Unit).ToList();

    public static (int StartIndex, int Length)? FindMoraTextSpan(string? lyrics, int moraIndex, bool includeAllCharacters = false) =>
        FindMoraTextSpan(lyrics, moraIndex, includeAllCharacters, englishOverrides: null);

    public static (int StartIndex, int Length)? FindMoraTextSpan(
        string? lyrics,
        int moraIndex,
        bool includeAllCharacters,
        IReadOnlyDictionary<string, string>? englishOverrides)
    {
        if (moraIndex < 0)
            return null;
        var parsed = ParseCore(lyrics, includeAllCharacters, englishOverrides);
        if (moraIndex >= parsed.Count)
            return null;
        return (parsed[moraIndex].StartIndex, parsed[moraIndex].Length);
    }

    private static List<(MoraUnit Unit, int StartIndex, int Length)> ParseCore(
        string? lyrics,
        bool includeAllCharacters,
        IReadOnlyDictionary<string, string>? englishOverrides)
    {
        var raw = lyrics ?? string.Empty;
        var rawElements = new List<(string Text, int StartIndex, int Length)>();
        var enumerator = StringInfo.GetTextElementEnumerator(raw);
        while (enumerator.MoveNext())
        {
            var text = enumerator.GetTextElement();
            rawElements.Add((text, enumerator.ElementIndex, text.Length));
        }

        var items = new List<(MoraUnit Unit, int StartIndex, int Length)>();
        for (var i = 0; i < rawElements.Count; i++)
        {
            var rawElement = rawElements[i];
            var element = ToHiragana(rawElement.Text.Normalize(NormalizationForm.FormC));

            // 英単語はカタカナ読みへ変換し、仮名モーラ列として扱う。
            // 単語から生じたモーラのテキスト範囲は単語全体を指す。
            // 独立した "br" だけをブレスとし、単語内部の "br" では発動しない。
            if (IsEnglishLetterElement(element))
            {
                var wordEnd = i;
                while (wordEnd + 1 < rawElements.Count
                       && (IsEnglishLetterElement(NormalizedElement(rawElements[wordEnd + 1].Text))
                           || (IsApostropheElement(NormalizedElement(rawElements[wordEnd + 1].Text))
                               && wordEnd + 2 < rawElements.Count
                               && IsEnglishLetterElement(NormalizedElement(rawElements[wordEnd + 2].Text)))))
                {
                    wordEnd++;
                }

                var wordStartIndex = rawElement.StartIndex;
                var wordLength = rawElements[wordEnd].StartIndex + rawElements[wordEnd].Length - wordStartIndex;
                var word = EnglishKanaConverter.NormalizeWord(raw.Substring(wordStartIndex, wordLength));
                if (word == "br")
                {
                    items.Add((new MoraUnit("息", string.Empty, string.Empty, true), wordStartIndex, wordLength));
                }
                else
                {
                    var kana = ToHiragana(EnglishKanaConverter.Convert(word, englishOverrides));
                    foreach (var unit in SplitKanaMorae(kana))
                        items.Add((unit, wordStartIndex, wordLength));
                }
                i = wordEnd;
                continue;
            }

            if (includeAllCharacters ? string.IsNullOrWhiteSpace(element) : IsSeparator(element))
                continue;

            if (element == "息")
            {
                items.Add((new MoraUnit("息", string.Empty, string.Empty, true), rawElement.StartIndex, rawElement.Length));
                continue;
            }

            if (element == "ぶ" && i + 2 < rawElements.Count
                && ToHiragana(rawElements[i + 1].Text.Normalize(NormalizationForm.FormC)) == "れ"
                && ToHiragana(rawElements[i + 2].Text.Normalize(NormalizationForm.FormC)) == "す")
            {
                var endRaw = rawElements[i + 2];
                items.Add((new MoraUnit("息", string.Empty, string.Empty, true), rawElement.StartIndex, endRaw.StartIndex + endRaw.Length - rawElement.StartIndex));
                i += 2;
                continue;
            }

            if (SmallKana.Contains(element) && items.Count > 0 && !items[^1].Unit.IsBreath
                && items[^1].Unit.Text is not ("っ" or "ん" or "ー"))
            {
                var previous = items[^1];
                items[^1] = (
                    CreateUnit(previous.Unit.Text + element),
                    previous.StartIndex,
                    rawElement.StartIndex + rawElement.Length - previous.StartIndex);
                continue;
            }

            items.Add((CreateUnit(element), rawElement.StartIndex, rawElement.Length));
        }

        var lastVowel = string.Empty;
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i].Unit.Text == "ー")
            {
                items[i] = (items[i].Unit with { Vowel = lastVowel }, items[i].StartIndex, items[i].Length);
            }
            else if (items[i].Unit.Vowel.Length > 0)
            {
                lastVowel = items[i].Unit.Vowel;
            }
        }

        return items;
    }

    public static IReadOnlyList<MoraContext> CreateContexts(IReadOnlyList<MoraUnit> units)
    {
        var count = units.Count;
        if (count == 0)
            return [];

        var nextConsonants = new string[count];
        var nextConsonant = string.Empty;
        for (var i = count - 1; i >= 0; i--)
        {
            nextConsonants[i] = nextConsonant;
            if (units[i].Consonant.Length > 0)
                nextConsonant = units[i].Consonant;
        }

        var contexts = new List<MoraContext>(count);
        var previousVowel = string.Empty;
        for (var i = 0; i < count; i++)
        {
            contexts.Add(new MoraContext(i, units[i], previousVowel, nextConsonants[i]));
            if (units[i].Vowel.Length > 0)
                previousVowel = units[i].Vowel;
        }

        return contexts;
    }

    public static string ToHiragana(string value)
    {
        var needsConversion = false;
        foreach (var character in value)
        {
            if (character is >= '\u30A1' and <= '\u30F6')
            {
                needsConversion = true;
                break;
            }
        }

        if (!needsConversion)
            return value;

        var builder = new StringBuilder(value.Length);
        foreach (var character in value)
        {
            builder.Append(character is >= '\u30A1' and <= '\u30F6'
                ? (char)(character - 0x60)
                : character);
        }

        return builder.ToString();
    }

    public static string NormalizePhoneme(string? value) =>
        ToHiragana((value ?? string.Empty).Trim().Normalize(NormalizationForm.FormC))
            .ToLowerInvariant();

    public static IReadOnlyList<string> GetConsonantVariants(string? value)
    {
        var morae = Parse(value);
        var last = morae.LastOrDefault();
        if (last is null)
            return [];
        if (last.Consonant.Length == 0)
            return last.Vowel.Length > 0 ? [last.Vowel] : [];

        return ExpandConsonantCode(last.Consonant);
    }

    public static IReadOnlyList<string> ExpandConsonantCode(string? consonant)
    {
        var normalized = NormalizePhoneme(consonant);
        if (normalized.Length == 0)
            return [];

        if (ExpandConsonantCache.TryGetValue(normalized, out var cached))
            return cached;

        IReadOnlyList<string> result;
        if (ConsonantCodeSet.Contains(normalized))
        {
            result = normalized switch
            {
                "sh" => ["sh", "s"],
                "ch" => ["ch", "t"],
                "ts" => ["ts", "t"],
                "f" => ["f", "h"],
                "j" => ["j", "dj", "z"],
                "dj" => ["dj", "j", "d", "z"],
                "z" => ["z", "dz"],
                "dz" => ["dz", "z", "d"],
                "N" or "n" => ["n"],
                "Q" or "q" => ["q"],
                _ => [normalized]
            };
        }
        else
        {
            result = GetConsonantVariants(normalized);
        }

        if (ExpandConsonantCache.Count > 512)
            ExpandConsonantCache.Clear();
        ExpandConsonantCache[normalized] = result;
        return result;
    }

    public static MoraicNasalAllophone GetMoraicNasalAllophone(string? nextConsonant, string? nextVowel = null)
    {
        var consonant = NormalizePhoneme(nextConsonant);
        var vowel = NormalizePhoneme(nextVowel);
        if (consonant.Length > 0)
        {
            var parsedNext = Parse(consonant).LastOrDefault();
            if (parsedNext is not null && parsedNext.Consonant.Length > 0)
            {
                consonant = parsedNext.Consonant.ToLowerInvariant();
                if (vowel.Length == 0 && parsedNext.Vowel.Length > 0)
                    vowel = parsedNext.Vowel;
            }
            else if (parsedNext is not null && parsedNext.Consonant.Length == 0 && parsedNext.Vowel.Length > 0)
            {
                consonant = string.Empty;
                vowel = parsedNext.Vowel;
            }
        }

        if (consonant.Length == 0)
            return vowel.Length > 0 ? MoraicNasalAllophone.NasalizedVowel : MoraicNasalAllophone.UvularN;

        return consonant switch
        {
            "m" or "b" or "p" => MoraicNasalAllophone.BilabialM,
            "ch" or "j" or "dj" or "sh" or "y" or "ny" => MoraicNasalAllophone.PalatalNy,
            "n" when vowel == "i" => MoraicNasalAllophone.PalatalNy,
            "t" or "d" or "n" or "r" or "ts" or "z" or "dz" => MoraicNasalAllophone.AlveolarN,
            "k" or "g" => MoraicNasalAllophone.VelarNg,
            "s" or "h" or "f" or "w" or "v" => MoraicNasalAllophone.NasalizedVowel,
            _ => MoraicNasalAllophone.UvularN
        };
    }

    public static string FormatNasalAllophoneLabel(MoraicNasalAllophone allophone) => allophone switch
    {
        MoraicNasalAllophone.BilabialM => "[m]",
        MoraicNasalAllophone.AlveolarN => "[n]",
        MoraicNasalAllophone.PalatalNy => "[ɲ]",
        MoraicNasalAllophone.VelarNg => "[ŋ]",
        MoraicNasalAllophone.NasalizedVowel => "[母音鼻音化]",
        MoraicNasalAllophone.UvularN => "[ɴ]",
        _ => string.Empty
    };

    public static bool IsVoicedConsonant(string? consonant)
    {
        var code = ExpandConsonantCode(consonant).FirstOrDefault()?.ToLowerInvariant();
        return code is "b" or "d" or "g" or "z" or "dz" or "j" or "dj" or "m" or "n" or "r" or "y" or "w" or "v";
    }

    public static bool IsDevoiceableConsonant(string? consonant)
    {
        var code = ExpandConsonantCode(consonant).FirstOrDefault()?.ToLowerInvariant();
        return code is "k" or "s" or "sh" or "t" or "ch" or "ts" or "h" or "f" or "p";
    }

    public static bool ArePhoneticallyEquivalentKana(string? left, string? right)
    {
        var a = NormalizePhoneme(left);
        var b = NormalizePhoneme(right);
        if (a.Length == 0 || b.Length == 0)
            return false;
        if (a == b)
            return true;

        return NormalizeEquivalentKana(a) == NormalizeEquivalentKana(b);
    }

    private static string NormalizeEquivalentKana(string value) => value switch
    {
        "を" => "お",
        "ぢ" => "じ",
        "づ" => "ず",
        "ぢゃ" => "じゃ",
        "ぢゅ" => "じゅ",
        "ぢょ" => "じょ",
        "ゐ" => "い",
        "ゑ" => "え",
        _ => value
    };

    /// <summary>
    /// ローマ字読みの生成上限（音素1件あたり）。通常の発音（1〜2モーラ、
    /// 組合せ最大でも数十通り）では上限に達しない。異常に長い発音文字列が
    /// 混入した場合の組合せ爆発（例: 3候補×10モーラ=59,049通り）を防ぐ。
    /// </summary>
    public const int MaxRomajiReadings = 64;

    public static IReadOnlyList<string> GetRomajiReadings(string? value)
    {
        var normalized = NormalizePhoneme(value);
        if (normalized.Length == 0)
            return [];
        if (normalized is "息" or "br")
            return ["br", "息"];

        var morae = Parse(normalized);
        if (morae.Count == 0)
            return [];

        var combinations = new List<string> { string.Empty };
        foreach (var mora in morae)
        {
            var parts = GetMoraRomajiParts(mora);
            if (parts.Count == 0)
                continue;

            var next = new List<string>(combinations.Count * parts.Count);
            foreach (var prefix in combinations)
            foreach (var part in parts)
                next.Add(prefix + part);

            // 決定的な打ち切り: 生成順（接頭辞の順×候補の順）を保ったまま
            // 重複を除去し、上限を超えた分を切り捨てる。組合せの相異なる件数は
            // モーラを増やすごとに減らないため、最終件数が上限以下の通常の
            // 発音では途中でも上限に達せず、結果は従来と一致する。
            combinations = TruncateRomajiCombinations(next);
        }

        return combinations;
    }

    private static List<string> TruncateRomajiCombinations(List<string> combinations)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>(Math.Min(combinations.Count, MaxRomajiReadings));
        foreach (var combination in combinations)
        {
            if (!seen.Add(combination))
                continue;
            result.Add(combination);
            if (result.Count >= MaxRomajiReadings)
                break;
        }

        return result;
    }

    private static IReadOnlyList<string> GetMoraRomajiParts(MoraUnit mora)
    {
        if (mora.IsBreath)
            return ["br"];
        if (mora.Text == "ん")
            return ["n", "nn"];
        if (mora.Text == "っ")
            return ["q", "ltu", "xtu"];
        if (mora.Text == "ー")
            return [mora.Vowel.Length > 0 ? mora.Vowel : "-"];
        if (mora.Vowel.Length == 0)
            return [mora.Consonant];
        if (mora.Consonant.Length == 0)
            return [mora.Vowel];

        var candidates = new List<string> { mora.Consonant + mora.Vowel };
        if (mora.Text == "を")
            candidates.Add("o");
        else if (mora.Text == "ぢ")
        {
            candidates.Add("di");
            candidates.Add("dji");
        }
        else if (mora.Text == "づ")
        {
            candidates.Add("du");
            candidates.Add("dzu");
        }
        else if (mora.Text == "ず")
        {
            candidates.Add("dzu");
        }
        if (mora.Text.Length > 1 && mora.Text[1] is 'ゃ' or 'ゅ' or 'ょ')
        {
            var yTail = mora.Text[1] switch { 'ゃ' => "ya", 'ゅ' => "yu", 'ょ' => "yo", _ => string.Empty };
            if (yTail.Length > 0)
            {
                candidates.Add(mora.Consonant + yTail);
                if (mora.Consonant == "sh")
                    candidates.Add("s" + yTail);
                else if (mora.Consonant == "ch")
                    candidates.Add("t" + yTail);
                else if (mora.Consonant == "j")
                {
                    candidates.Add("z" + yTail);
                    candidates.Add("dy" + yTail[1..]);
                }
            }
        }
        else
        {
            if (mora.Consonant == "sh" && mora.Vowel == "i")
                candidates.Add("si");
            else if (mora.Consonant == "ch" && mora.Vowel == "i")
                candidates.Add("ti");
            else if (mora.Consonant == "ts" && mora.Vowel == "u")
                candidates.Add("tu");
            else if (mora.Consonant == "f" && mora.Vowel == "u")
                candidates.Add("hu");
            else if (mora.Consonant == "j" && mora.Vowel == "i")
                candidates.Add("zi");
        }

        return candidates.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string NormalizedElement(string text) => ToHiragana(text.Normalize(NormalizationForm.FormC));

    private static bool IsEnglishLetterElement(string element) =>
        element.Length == 1 && EnglishKanaConverter.IsLetter(element[0]);

    private static bool IsApostropheElement(string element) =>
        element.Length == 1 && EnglishKanaConverter.IsApostrophe(element[0]);

    /// <summary>ひらがな化済みの仮名列をモーラ単位へ分ける（小書き仮名は直前のモーラへ結合する）。</summary>
    private static List<MoraUnit> SplitKanaMorae(string kana)
    {
        var units = new List<MoraUnit>();
        foreach (var character in kana)
        {
            var text = character.ToString();
            if (SmallKana.Contains(text) && units.Count > 0 && !units[^1].IsBreath
                && units[^1].Text is not ("っ" or "ん" or "ー"))
            {
                units[^1] = CreateUnit(units[^1].Text + text);
                continue;
            }
            units.Add(CreateUnit(text));
        }
        return units;
    }

    private static bool IsSeparator(string element)
    {
        if (element == "ー")
            return false;
        if (string.IsNullOrWhiteSpace(element))
            return true;
        if (element.Length == 0)
            return true;
        var category = CharUnicodeInfo.GetUnicodeCategory(element, 0);
        return category is UnicodeCategory.ConnectorPunctuation
            or UnicodeCategory.DashPunctuation
            or UnicodeCategory.OpenPunctuation
            or UnicodeCategory.ClosePunctuation
            or UnicodeCategory.InitialQuotePunctuation
            or UnicodeCategory.FinalQuotePunctuation
            or UnicodeCategory.OtherPunctuation
            or UnicodeCategory.MathSymbol
            or UnicodeCategory.CurrencySymbol
            or UnicodeCategory.ModifierSymbol
            or UnicodeCategory.OtherSymbol
            or UnicodeCategory.Control
            or UnicodeCategory.Format;
    }

    private static MoraUnit CreateUnit(string text)
    {
        if (text == "ん")
            return new MoraUnit(text, "N", string.Empty);
        if (text == "っ")
            return new MoraUnit(text, "Q", string.Empty);
        if (text == "ー")
            return new MoraUnit(text, string.Empty, string.Empty);

        var first = text[0];
        var last = text[^1];
        var consonant = Consonants.TryGetValue(first, out var mappedConsonant) ? mappedConsonant : string.Empty;
        var vowel = Vowels.TryGetValue(last, out var mappedVowel) ? mappedVowel : string.Empty;
        return new MoraUnit(text, consonant, vowel);
    }

    private static Dictionary<char, string> CreateVowelMap()
    {
        var result = new Dictionary<char, string>();
        AddVowel(result, "a", "あぁかがさざただなはばぱまやゃらわゎゕ");
        AddVowel(result, "i", "いぃきぎしじちぢにひびぴみりゐ");
        AddVowel(result, "u", "うぅくぐすずつづぬふぶぷむゆゅるゔ");
        AddVowel(result, "e", "えぇけげせぜてでねへべぺめれゑゖ");
        AddVowel(result, "o", "おぉこごそぞとどのほぼぽもよょろを");
        return result;
    }

    private static void AddVowel(Dictionary<char, string> map, string vowel, string characters)
    {
        foreach (var character in characters)
            map[character] = vowel;
    }
}
