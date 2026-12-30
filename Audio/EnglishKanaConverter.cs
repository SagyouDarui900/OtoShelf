using System.Runtime.CompilerServices;
using System.Text;

namespace OtoShelf.Audio;

/// <summary>
/// 英単語をカタカナ読みへ変換する。
/// 優先順位は「プロジェクトの上書き辞書 → 内蔵辞書 → 規則変換」である。
/// 規則変換は英字の並びから音素列を作り、日本語の音素体系へ寄せてカタカナ化する
/// （l→r、v→b、th→s/z、子音連続と語末子音への母音補充、語末rの長音化など）。
/// </summary>
public static class EnglishKanaConverter
{
    /// <summary>
    /// 英単語をカタカナ読みへ変換する。上書き辞書のキーは小文字化した単語を想定するが、
    /// 大文字小文字を区別しない照合も行う。上書きに仮名以外の文字が混ざる場合は仮名だけを使う。
    /// </summary>
    public static string Convert(string? word, IReadOnlyDictionary<string, string>? overrides = null)
    {
        var normalized = NormalizeWord(word);
        if (normalized.Length == 0)
            return string.Empty;

        if (overrides is not null && TryGetOverride(overrides, normalized, out var overrideReading))
            return overrideReading;
        if (BuiltInDictionary.TryGetValue(normalized, out var dictionaryReading))
            return dictionaryReading;
        return ConvertByRules(normalized);
    }

    /// <summary>単語を辞書照合用の形（全角→半角、小文字、アポストロフィ除去、英字のみ）へ正規化する。</summary>
    public static string NormalizeWord(string? word)
    {
        if (string.IsNullOrEmpty(word))
            return string.Empty;

        var builder = new StringBuilder(word.Length);
        foreach (var character in word)
        {
            var ascii = ToAsciiLetter(character);
            if (ascii is >= 'a' and <= 'z')
                builder.Append(ascii);
        }
        return builder.ToString();
    }

    /// <summary>
    /// テキスト中の英単語を出現順に重複なく抽出する（小文字化済み）。
    /// 英字の連続を単語とし、英字に挟まれたアポストロフィは単語の一部として扱う。
    /// </summary>
    public static IReadOnlyList<string> ExtractWords(string? text)
    {
        var words = new List<string>();
        if (string.IsNullOrEmpty(text))
            return words;

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var i = 0;
        while (i < text.Length)
        {
            if (!IsLetter(text[i]))
            {
                i++;
                continue;
            }

            var start = i;
            i++;
            while (i < text.Length && (IsLetter(text[i]) || (IsApostrophe(text[i]) && i + 1 < text.Length && IsLetter(text[i + 1]))))
                i++;

            var normalized = NormalizeWord(text[start..i]);
            if (normalized.Length > 0 && seen.Add(normalized))
                words.Add(normalized);
        }
        return words;
    }

    /// <summary>上書き辞書を保存用に正規化する（キー小文字化、空の読みを除去、仮名だけを残す）。</summary>
    public static Dictionary<string, string> NormalizeOverrides(IReadOnlyDictionary<string, string>? overrides)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (overrides is null)
            return result;

        foreach (var (word, reading) in overrides)
        {
            var key = NormalizeWord(word);
            var sanitized = SanitizeReading(reading);
            if (key.Length > 0 && sanitized.Length > 0)
                result[key] = sanitized;
        }
        return result;
    }

    /// <summary>読み文字列から仮名（ひらがな・カタカナ・長音符）だけを取り出す。</summary>
    public static string SanitizeReading(string? reading)
    {
        if (string.IsNullOrEmpty(reading))
            return string.Empty;

        var builder = new StringBuilder(reading.Length);
        foreach (var character in reading)
        {
            if (character is >= '\u3041' and <= '\u3096' or >= '\u30A1' and <= '\u30FA' or '\u30FC')
                builder.Append(character);
        }
        return builder.ToString();
    }

    internal static bool IsLetter(char character) => ToAsciiLetter(character) is >= 'a' and <= 'z';

    internal static bool IsApostrophe(char character) => character is '\'' or '\u2019' or '\u02BC';

    private static char ToAsciiLetter(char character) => character switch
    {
        >= 'A' and <= 'Z' => (char)(character - 'A' + 'a'),
        >= 'a' and <= 'z' => character,
        >= '\uFF21' and <= '\uFF3A' => (char)(character - '\uFF21' + 'a'),
        >= '\uFF41' and <= '\uFF5A' => (char)(character - '\uFF41' + 'a'),
        _ => '\0'
    };

    /// <summary>
    /// 上書き辞書の正規化済みキー版のキャッシュ。辞書インスタンスをキーにし、
    /// インスタンスが破棄されれば一緒に破棄される。
    /// 前提: 上書き辞書は読み込み時・適用時に <see cref="NormalizeOverrides"/>
    /// で作り直され、インプレースで変更されない（現行の全経路で確認済み）。
    /// </summary>
    private static readonly ConditionalWeakTable<IReadOnlyDictionary<string, string>, Dictionary<string, string>> NormalizedOverrideCache = new();

    private static bool TryGetOverride(IReadOnlyDictionary<string, string> overrides, string normalizedWord, out string reading)
    {
        // 呼び出しごとに辞書を線形走査しない。正規化済みキーの辞書を別に持ち、
        // 大文字小文字を区別しない照合は正規化で吸収する（NormalizeOverrides がキーを小文字化する）。
        var normalized = GetNormalizedOverrides(overrides);
        if (normalized.TryGetValue(normalizedWord, out var direct))
        {
            reading = SanitizeReading(direct);
            if (reading.Length > 0)
                return true;
        }

        reading = string.Empty;
        return false;
    }

    private static Dictionary<string, string> GetNormalizedOverrides(IReadOnlyDictionary<string, string> overrides) =>
        NormalizedOverrideCache.GetValue(overrides, static key => NormalizeOverrides(key));

    // ---------- 規則変換 ----------

    private readonly record struct Phoneme(string Code, bool IsVowel, bool Long)
    {
        public static Phoneme Consonant(string code) => new(code, false, false);
        public static Phoneme Vowel(string code, bool isLong = false) => new(code, true, isLong);
    }

    private static readonly HashSet<string> VoicedThWords = new(StringComparer.Ordinal)
    {
        "the", "this", "that", "they", "them", "there", "then", "than", "their", "these", "those",
        "with", "other", "another", "together", "weather", "whether", "either", "neither",
        "rather", "further", "father", "mother", "brother", "clothes"
    };

    internal static string ConvertByRules(string word)
    {
        var tokens = Tokenize(word);
        ApplyNasalAssimilation(tokens);
        ApplyFinalGeminate(tokens);
        return Render(tokens);
    }

    private static List<Phoneme> Tokenize(string word)
    {
        var tokens = new List<Phoneme>();
        var hasVowelLetter = word.Any(IsVowelLetter);

        bool LastIsVowel() => tokens.Count > 0 && tokens[^1].IsVowel;
        void AddC(string code) => tokens.Add(Phoneme.Consonant(code));
        void AddV(string code, bool isLong = false) => tokens.Add(Phoneme.Vowel(code, isLong));
        bool Starts(string pattern, int index) =>
            index + pattern.Length <= word.Length && word.AsSpan(index, pattern.Length).SequenceEqual(pattern.AsSpan());

        var i = 0;
        while (i < word.Length)
        {
            // 複数文字のまとまりを先に処理する。
            if (Starts("tion", i) || Starts("sion", i)) { AddC("sh"); AddV("o"); AddC("N"); i += 4; continue; }
            if (Starts("cian", i)) { AddC("sh"); AddV("a"); AddC("N"); i += 4; continue; }
            if (Starts("ture", i)) { AddC("ch"); AddV("a", true); i += 4; continue; }
            if (Starts("ough", i) || Starts("augh", i)) { AddV("o", true); i += 4; continue; }
            if (Starts("eigh", i)) { AddV("e"); AddV("i"); i += 4; continue; }
            if (Starts("igh", i)) { AddV("a"); AddV("i"); i += 3; continue; }
            if (Starts("dge", i)) { AddC("Q"); AddC("j"); i += 3; continue; }
            if (Starts("tch", i)) { AddC("Q"); AddC("ch"); i += 3; continue; }
            if (Starts("sch", i)) { AddC("s"); AddC("k"); i += 3; continue; }
            if (Starts("eau", i)) { AddV("o", true); i += 3; continue; }
            if (Starts("ng", i))
            {
                AddC("N");
                AddC(NgSecondPhoneme(word, i));
                i += 2;
                continue;
            }
            if (Starts("th", i)) { AddC(VoicedThWords.Contains(word) ? "z" : "s"); i += 2; continue; }
            if (Starts("sh", i)) { AddC("sh"); i += 2; continue; }
            if (Starts("ch", i)) { AddC("ch"); i += 2; continue; }
            if (Starts("ph", i)) { AddC("f"); i += 2; continue; }
            if (Starts("ck", i)) { if (LastIsVowel()) AddC("Q"); AddC("k"); i += 2; continue; }
            if (Starts("qu", i)) { AddC("kw"); i += 2; continue; }
            if (Starts("kn", i) && i == 0) { AddC("n"); i += 2; continue; }
            if (Starts("wr", i) && i == 0) { AddC("r"); i += 2; continue; }
            if (Starts("wh", i)) { AddC("w"); i += 2; continue; }
            if (Starts("gh", i)) { if (i == 0) AddC("g"); i += 2; continue; }
            if (Starts("mb", i) && i + 2 == word.Length) { AddC("m"); i += 2; continue; }
            if (Starts("mn", i) && i + 2 == word.Length) { AddC("m"); i += 2; continue; }
            if (Starts("ee", i) || Starts("ea", i)) { AddV("i", true); i += 2; continue; }
            if (Starts("oo", i)) { AddV("u", true); i += 2; continue; }
            if (Starts("ai", i) || Starts("ay", i) || Starts("ei", i) || Starts("ey", i)) { AddV("e"); AddV("i"); i += 2; continue; }
            if (Starts("ou", i) || Starts("ow", i)) { AddV("a"); AddV("u"); i += 2; continue; }
            if (Starts("oi", i) || Starts("oy", i)) { AddV("o"); AddV("i"); i += 2; continue; }
            if (Starts("uy", i)) { AddV("a"); AddV("i"); i += 2; continue; }
            if (Starts("aw", i))
            {
                // aw+母音（eを除く）はa+w頭子音になる（away→アウェイ、awake→アウェーク）。
                // 語末・子音の前・eの前は長音oのままにする（draw、awful、awesome）。
                if (i + 2 < word.Length && word[i + 2] is 'a' or 'i' or 'o' or 'u') { AddV("a"); AddC("w"); }
                else AddV("o", true);
                i += 2;
                continue;
            }
            if (Starts("au", i) || Starts("oa", i)) { AddV("o", true); i += 2; continue; }
            if (Starts("eu", i) || Starts("ew", i)) { AddC("y"); AddV("u", true); i += 2; continue; }
            if (Starts("ie", i)) { AddV("i", true); i += 2; continue; }
            if (Starts("io", i)) { AddV("i"); AddV("o"); i += 2; continue; }
            if (Starts("ia", i)) { AddV("i"); AddV("a"); i += 2; continue; }
            if (Starts("ue", i) && i + 2 == word.Length) { AddV("u", true); i += 2; continue; }

            var c = word[i];

            // 子音字の重なりは促音にする（llとnnは促音にしない）。
            if (IsConsonantLetter(c) && i + 1 < word.Length && word[i + 1] == c)
            {
                if (c == 'l') AddC("r");
                else if (c == 'n') AddC("n");
                else
                {
                    if (LastIsVowel()) AddC("Q");
                    AddC(SingleConsonantPhoneme(word, i, i + 2));
                }
                i += 2;
                continue;
            }

            if (IsVowelLetter(c))
            {
                i = TokenizeVowel(word, i, tokens, AddC, AddV);
                continue;
            }

            // y は後ろに母音字があれば子音、なければ母音として扱う。
            // ing の前では二重母音aiになる（flying、crying）。
            // 語末yは、他に母音字がある多音節語では長音イーになり（melody、glory、city）、
            // 母音字のない1音節語では二重母音aiになる（sky、fly、cry）。
            if (c == 'y')
            {
                if (Starts("ing", i + 1)) { AddV("a"); AddV("i"); }
                else if (i + 1 < word.Length && IsVowelLetter(word[i + 1]))
                    AddC("y");
                else if (!hasVowelLetter) { AddV("a"); AddV("i"); }
                else AddV("i", i == word.Length - 1);
                i++;
                continue;
            }

            if (c == 'x')
            {
                if (i == 0) AddC("z");
                else
                {
                    if (LastIsVowel()) AddC("Q");
                    AddC("k");
                    AddC("s");
                }
                i++;
                continue;
            }

            // 母音に挟まれた単独sは有声化する（desire、music、easy）。
            if (c == 's')
            {
                AddC(IsVoicedS(word, i, tokens) ? "z" : "s");
                i++;
                continue;
            }

            AddC(SingleConsonantPhoneme(word, i, i + 1));
            i++;
        }

        return tokens;
    }

    /// <summary>母音字1つを処理し、次の読み位置を返す。語末eの脱落とr/l前の長音化を含む。</summary>
    private static int TokenizeVowel(string word, int i, List<Phoneme> tokens, Action<string> addC, Action<string, bool> addV)
    {
        bool Starts(string pattern, int index) =>
            index + pattern.Length <= word.Length
            && string.CompareOrdinal(word, index, pattern, 0, pattern.Length) == 0;

        var c = word[i];
        var isFinal = i == word.Length - 1;

        // 語末のeは、他に母音がある場合は読まない。
        if (c == 'e' && isFinal && tokens.Any(token => token.IsVowel))
            return i + 1;

        // 母音+子音+語末e（s/dが続く場合を含む）は長母音・二重母音になる。
        if (i + 2 < word.Length
            && IsConsonantLetter(word[i + 1])
            && word[i + 2] == 'e'
            && (i + 3 == word.Length || (i + 3 == word.Length - 1 && word[i + 3] is 's' or 'd')))
        {
            switch (c)
            {
                case 'a': addV("e", true); break;
                // iは最初の母音の場合のみ二重母音aiになる（fine）。後続の-ineは短いi（engine）。
                // ただし間の子音がv/rの場合は後続でもaiになる（alive、desire）。
                // i+r+eではrも長音aへ母音化する（desire→デザイアー、fire→ファイアー）。
                case 'i':
                    if (word[i + 1] == 'r')
                    {
                        addV("a", false);
                        addV("i", false);
                        addV("a", true);
                        if (i + 3 < word.Length && word[i + 3] == 's')
                        {
                            addC("z");
                            return i + 4;
                        }
                        return i + 3;
                    }
                    if (!tokens.Any(token => token.IsVowel) || word[i + 1] == 'v')
                    {
                        addV("a", false);
                        addV("i", false);
                    }
                    else addV("i", false);
                    break;
                case 'o': addV("o", true); break;
                case 'u': addC("y"); addV("u", true); break;
                case 'e': addV("i", true); break;
            }
            return i + 1;
        }

        // a+単独子音（r/lを除く）+語末y は二重母音eiになる（crazy、baby、lazy、navy）。
        // nの前では、最初の母音の場合のみ短いeになり（any→エニー）、後続ではaのままにする（company）。
        if (c == 'a' && i + 3 == word.Length && word[i + 2] == 'y'
            && IsConsonantLetter(word[i + 1]) && word[i + 1] is not ('r' or 'l'))
        {
            if (word[i + 1] == 'n')
                addV(tokens.Any(token => token.IsVowel) ? "a" : "e", false);
            else
            {
                addV("e", false);
                addV("i", false);
            }
            return i + 1;
        }

        // a+ng+e/i/y はeになる（change、strange、danger）。
        if (c == 'a' && Starts("ng", i + 1)
            && i + 3 < word.Length && word[i + 3] is 'e' or 'i' or 'y')
        {
            addV("e", false);
            return i + 1;
        }

        // i+nd/ld/mb（語末）は二重母音aiになる（kind、child、climb）。
        if (c == 'i' && i + 2 < word.Length
            && ((word[i + 1] == 'n' && word[i + 2] == 'd')
                || (word[i + 1] == 'l' && word[i + 2] == 'd')
                || (word[i + 1] == 'm' && word[i + 2] == 'b'))
            && (i + 3 == word.Length || (i + 3 == word.Length - 1 && word[i + 3] is 's' or 'd')))
        {
            addV("a", false);
            addV("i", false);
            return i + 1;
        }

        // 語頭のo+単独子音+母音は長音化する（over、open、obey）。rの前は対象外（orange）。
        if (c == 'o' && i == 0 && i + 2 < word.Length
            && IsConsonantLetter(word[i + 1]) && word[i + 1] != 'r'
            && IsVowelLetter(word[i + 2]))
        {
            addV("o", true);
            return i + 1;
        }

        // 母音+rr: rは次の音節の頭子音として1つだけ残す。
        // 語末yの前では最初の母音のoを長音化し（sorry→ソーリー）、uはaへ寄せる（hurry→ハリー）。
        // 語末のrrは長音化して読まない。
        if (i + 2 < word.Length && word[i + 1] == 'r' && word[i + 2] == 'r')
        {
            var firstVowel = !tokens.Any(token => token.IsVowel);
            if (i + 3 < word.Length && word[i + 3] == 'y' && i + 4 == word.Length)
            {
                switch (c)
                {
                    case 'o': addV("o", firstVowel); break;
                    case 'u': addV("a", false); break;
                    default: addV(c.ToString(), false); break;
                }
                addC("r");
                return i + 3;
            }
            if (i + 3 == word.Length)
            {
                addV(c == 'o' && firstVowel ? "o" : "a", true);
                return i + 3;
            }
            addV(c == 'u' ? "a" : c.ToString(), false);
            addC("r");
            return i + 3;
        }

        // 母音+r（rが語末または子音の前）は長音化し、rは読まない。
        // o+rは最初の母音ならoの長音、後続の母音ならaの長音にする（for、doctor）。
        if (i + 1 < word.Length && word[i + 1] == 'r'
            && (i + 2 == word.Length || IsConsonantLetter(word[i + 2])))
        {
            addV(c == 'o' && !tokens.Any(token => token.IsVowel) ? "o" : "a", true);
            return i + 2;
        }

        // 母音+r+語末y: rは頭子音として残す。最初の母音のo/aは長音化し（glory→グローリー）、
        // 後続のo/aは短くする（victory→ビクトリー、library→ライブラリー）。e/i/uは短いままにする（very→ベリー）。
        if (i + 3 == word.Length && word[i + 1] == 'r' && word[i + 2] == 'y')
        {
            var firstVowel = !tokens.Any(token => token.IsVowel);
            switch (c)
            {
                case 'o': addV("o", firstVowel); break;
                case 'a': addV("a", firstVowel); break;
                default: addV(c.ToString(), false); break;
            }
            return i + 1;
        }

        // a+ll はo長音になる（all、falling）。llは次でrとして処理する。
        if (c == 'a' && Starts("ll", i + 1))
        {
            addV("o", true);
            return i + 1;
        }

        // a+lk はo長音になりlは読まない（walk、talk）。a+ls もo長音になる（false）。
        if (c == 'a' && Starts("lk", i + 1))
        {
            addV("o", true);
            return i + 2;
        }

        if (c == 'a' && Starts("ls", i + 1))
        {
            addV("o", true);
            return i + 1;
        }

        // 母音+l（lが語末または子音の前）: oは長音化、aはoへ寄せる（lの後に子音がある場合のみ）。
        // lは次でrとして処理する。
        if (i + 1 < word.Length && word[i + 1] == 'l'
            && (i + 2 == word.Length || IsConsonantLetter(word[i + 2])))
        {
            if (c == 'o') addV("o", true);
            else if (c == 'a' && i + 2 < word.Length) addV("o", false);
            else addV(c.ToString(), false);
            return i + 1;
        }

        // 母音+単独子音+ing は語幹の長母音・二重母音になる（making、hoping、smiling）。
        if (i + 4 < word.Length && IsConsonantLetter(word[i + 1])
            && Starts("ing", i + 2)
            && (i + 5 == word.Length || (i + 5 == word.Length - 1 && word[i + 5] == 's')))
        {
            if (c == 'a')
            {
                addV("e", false);
                addV("i", false);
                return i + 1;
            }

            if (c == 'o')
            {
                addV("o", true);
                return i + 1;
            }

            if (c == 'i')
            {
                addV("a", false);
                addV("i", false);
                return i + 1;
            }
        }

        // 二重母音のiの直後のingのiは重ねない（staying、playing）。
        if (c == 'i' && Starts("ing", i)
            && tokens.Count > 0 && tokens[^1] is { IsVowel: true, Code: "i" })
            return i + 1;

        // 語末の単独母音（i/o/u）は長音化する。
        addV(c.ToString(), isFinal && c is 'i' or 'o' or 'u');
        return i + 1;
    }

    /// <summary>
    /// ngの後半の音素を決める。ng+ing（singing）は硬いg、ng+i/yは軟らかいj（engine）。
    /// ng+eは語末e（change、sponge）ではj、-ngerでは前の母音がo/uのとき硬いg（stronger、hunger）、
    /// それ以外はj（danger、ginger）。ng+e+子音（angel）はj。
    /// </summary>
    private static string NgSecondPhoneme(string word, int i)
    {
        if (i + 2 >= word.Length)
            return "g";
        var next = word[i + 2];
        if (next is 'i' or 'y')
        {
            var isIng = next == 'i' && i + 5 <= word.Length
                && word.AsSpan(i + 2, 3).SequenceEqual("ing");
            return isIng ? "g" : "j";
        }
        if (next != 'e')
            return "g";
        if (i + 3 < word.Length && word[i + 3] == 'r' && i > 0 && word[i - 1] is 'o' or 'u')
            return "g";
        return "j";
    }

    /// <summary>
    /// 単独sが有声化（z）するかを判定する。母音字に挟まれたsが対象で、
    /// 語末-seは直前の母音トークンで分ける（please→z、house→s、base→s、wise→z、promise→s）。
    /// </summary>
    private static bool IsVoicedS(string word, int i, List<Phoneme> tokens)
    {
        if (i == 0 || !IsVowelLetter(word[i - 1]))
            return false;
        if (i + 1 >= word.Length)
            return false;
        var next = word[i + 1];
        if (!IsVowelLetter(next) && next != 'y')
            return false;
        if (next == 'e' && i + 2 == word.Length)
        {
            if (tokens.Count == 0 || !tokens[^1].IsVowel)
                return false;
            var last = tokens[^1];
            if (last.Long)
                return last.Code is "i" or "o" or "u";
            return last.Code == "i" && tokens.Count >= 2
                && tokens[^2].IsVowel && tokens[^2].Code is "a" or "o";
        }
        return true;
    }

    private static string SingleConsonantPhoneme(string word, int index, int nextIndex)
    {
        var c = word[index];
        var next = nextIndex < word.Length ? word[nextIndex] : '\0';
        return c switch
        {
            'c' => next is 'e' or 'i' or 'y' ? "s" : "k",
            'g' => next is 'e' or 'i' or 'y' ? "j" : "g",
            'l' => "r",
            'v' => "b",
            'q' => "k",
            _ => c.ToString()
        };
    }

    private static void ApplyNasalAssimilation(List<Phoneme> tokens)
    {
        for (var i = 0; i + 1 < tokens.Count; i++)
        {
            if (tokens[i] is { IsVowel: false, Code: "n" }
                && tokens[i + 1] is { IsVowel: false, Code: "k" or "g" })
                tokens[i] = Phoneme.Consonant("N");
        }
    }

    /// <summary>単音節の短母音で終わる語末子音（t/d/g/p/sh/ch）へ促音を入れる。</summary>
    private static void ApplyFinalGeminate(List<Phoneme> tokens)
    {
        if (tokens.Count < 2)
            return;
        var last = tokens[^1];
        var previous = tokens[^2];
        if (last.IsVowel || last.Code is not ("t" or "d" or "g" or "p" or "sh" or "ch"))
            return;
        if (!previous.IsVowel || previous.Long)
            return;
        if (tokens.Count(token => token.IsVowel) != 1)
            return;
        tokens.Insert(tokens.Count - 1, Phoneme.Consonant("Q"));
    }

    private static string Render(List<Phoneme> tokens)
    {
        var builder = new StringBuilder();
        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token.IsVowel)
            {
                builder.Append(VowelKana(token.Code));
                if (token.Long) builder.Append('ー');
                continue;
            }
            if (token.Code == "Q") { builder.Append('ッ'); continue; }
            if (token.Code == "N") { builder.Append('ン'); continue; }
            if (token.Code == "n" && (i + 1 >= tokens.Count || !tokens[i + 1].IsVowel)
                && !(i + 2 < tokens.Count && tokens[i + 1].Code == "y" && tokens[i + 2].IsVowel))
            {
                builder.Append('ン');
                continue;
            }

            // 子音+y+母音は拗音にする。
            if (i + 2 < tokens.Count && tokens[i + 1].Code == "y" && tokens[i + 2].IsVowel)
            {
                builder.Append(PalatalKana(token.Code, tokens[i + 2].Code));
                if (tokens[i + 2].Long) builder.Append('ー');
                i += 2;
                continue;
            }

            if (i + 1 < tokens.Count && tokens[i + 1].IsVowel)
            {
                builder.Append(Kana(token.Code, tokens[i + 1].Code));
                if (tokens[i + 1].Long) builder.Append('ー');
                i++;
                continue;
            }

            builder.Append(Kana(token.Code, EpentheticVowel(token.Code)));
        }
        return builder.ToString();
    }

    private static string EpentheticVowel(string consonant) => consonant switch
    {
        "t" or "d" => "o",
        "ch" or "j" => "i",
        _ => "u"
    };

    private static string VowelKana(string vowel) => vowel switch
    {
        "a" => "ア",
        "i" => "イ",
        "u" => "ウ",
        "e" => "エ",
        _ => "オ"
    };

    private static string PalatalKana(string consonant, string vowel)
    {
        var baseKana = Kana(consonant, "i");
        return vowel switch
        {
            "a" => baseKana + "ャ",
            "u" => baseKana + "ュ",
            "o" => baseKana + "ョ",
            "e" => baseKana + "ェ",
            _ => baseKana
        };
    }

    private static string Kana(string consonant, string vowel)
    {
        if (consonant == "y")
            return vowel switch { "a" => "ヤ", "i" => "イ", "u" => "ユ", "e" => "イェ", _ => "ヨ" };

        var index = vowel switch { "a" => 0, "i" => 1, "u" => 2, "e" => 3, _ => 4 };
        var row = consonant switch
        {
            "k" => "カキクケコ",
            "g" => "ガギグゲゴ",
            "s" => "サシスセソ",
            "z" => "ザジズゼゾ",
            "sh" => "シャシシュシェショ",
            "ch" => "チャチチュチェチョ",
            "j" => "ジャジジュジェジョ",
            "t" => "タティトゥテト",
            "d" => "ダディドゥデド",
            "ts" => "ツァツィツツェツォ",
            "n" => "ナニヌネノ",
            "m" => "マミムメモ",
            "p" => "パピプペポ",
            "b" => "バビブベボ",
            "f" => "ファフィフフェフォ",
            "h" => "ハヒフヘホ",
            "r" => "ラリルレロ",
            "w" => "ワウィウウェウォ",
            "kw" => "クァクィククェクォ",
            _ => VowelKana(vowel)
        };
        if (consonant is "sh" or "ch" or "j" or "t" or "d" or "ts" or "f" or "w" or "kw")
        {
            return (consonant, vowel) switch
            {
                ("sh", "a") => "シャ", ("sh", "i") => "シ", ("sh", "u") => "シュ", ("sh", "e") => "シェ", ("sh", _) => "ショ",
                ("ch", "a") => "チャ", ("ch", "i") => "チ", ("ch", "u") => "チュ", ("ch", "e") => "チェ", ("ch", _) => "チョ",
                ("j", "a") => "ジャ", ("j", "i") => "ジ", ("j", "u") => "ジュ", ("j", "e") => "ジェ", ("j", _) => "ジョ",
                ("t", "a") => "タ", ("t", "i") => "ティ", ("t", "u") => "トゥ", ("t", "e") => "テ", ("t", _) => "ト",
                ("d", "a") => "ダ", ("d", "i") => "ディ", ("d", "u") => "ドゥ", ("d", "e") => "デ", ("d", _) => "ド",
                ("ts", "a") => "ツァ", ("ts", "i") => "ツィ", ("ts", "u") => "ツ", ("ts", "e") => "ツェ", ("ts", _) => "ツォ",
                ("f", "a") => "ファ", ("f", "i") => "フィ", ("f", "u") => "フ", ("f", "e") => "フェ", ("f", _) => "フォ",
                ("w", "a") => "ワ", ("w", "i") => "ウィ", ("w", "u") => "ウ", ("w", "e") => "ウェ", ("w", _) => "ウォ",
                ("kw", "a") => "クァ", ("kw", "i") => "クイ", ("kw", "u") => "ク", ("kw", "e") => "クェ", ("kw", _) => "クォ",
                _ => VowelKana(vowel)
            };
        }
        return row[index].ToString();
    }

    private static bool IsVowelLetter(char c) => c is 'a' or 'e' or 'i' or 'o' or 'u';

    private static bool IsConsonantLetter(char c) =>
        c is >= 'a' and <= 'z' && !IsVowelLetter(c) && c != 'y';

    // ---------- 内蔵辞書 ----------

    private static readonly Dictionary<string, string> BuiltInDictionary = new(StringComparer.Ordinal)
    {
        ["love"] = "ラブ", ["you"] = "ユー", ["your"] = "ユア", ["youre"] = "ユア", ["heart"] = "ハート",
        ["dream"] = "ドリーム", ["forever"] = "フォーエバー", ["baby"] = "ベイビー", ["yeah"] = "イェー",
        ["the"] = "ザ", ["music"] = "ミュージック", ["hello"] = "ハロー", ["please"] = "プリーズ",
        ["sorry"] = "ソーリー", ["happy"] = "ハッピー", ["tear"] = "ティア", ["tears"] = "ティアーズ",
        ["world"] = "ワールド",
        ["sun"] = "サン", ["days"] = "デイズ", ["tomorrow"] = "トゥモロー", ["yesterday"] = "イエスタデイ",
        ["soul"] = "ソウル", ["rhythm"] = "リズム", ["gym"] = "ジム", ["angel"] = "エンジェル",
        ["heaven"] = "ヘブン", ["magic"] = "マジック", ["destiny"] = "デスティニー", ["memory"] = "メモリー",
        ["story"] = "ストーリー", ["kiss"] = "キス", ["hug"] = "ハグ", ["touch"] = "タッチ",
        ["believe"] = "ビリーブ", ["prayer"] = "プレイヤー", ["shining"] = "シャイニング",
        ["beautiful"] = "ビューティフル", ["wonderful"] = "ワンダフル", ["special"] = "スペシャル",
        ["pretty"] = "プリティー", ["lovely"] = "ラブリー", ["lonely"] = "ロンリー", ["together"] = "トゥゲザー",
        ["always"] = "オールウェイズ", ["journey"] = "ジャーニー", ["present"] = "プレゼント", ["gift"] = "ギフト",
        ["flower"] = "フラワー", ["power"] = "パワー", ["rose"] = "ローズ", ["white"] = "ホワイト", ["diamond"] = "ダイヤモンド",
        ["rainbow"] = "レインボー", ["summer"] = "サマー", ["fall"] = "フォール", ["snow"] = "スノー",
        ["fire"] = "ファイアー", ["water"] = "ウォーター", ["ocean"] = "オーシャン", ["girl"] = "ガール",
        ["boy"] = "ボーイ", ["lady"] = "レディー", ["woman"] = "ウーマン", ["friend"] = "フレンド",
        ["people"] = "ピープル", ["everyone"] = "エブリワン", ["somebody"] = "サムバディ", ["nobody"] = "ノーバディ",
        ["everybody"] = "エブリバディ", ["who"] = "フー", ["what"] = "ワット", ["where"] = "ウェア",
        ["here"] = "ヒア", ["there"] = "ゼア", ["oh"] = "オー", ["hi"] = "ハイ", ["bye"] = "バイ",
        ["good"] = "グッド", ["goodbye"] = "グッバイ", ["great"] = "グレイト", ["okay"] = "オッケー", ["ok"] = "オッケー",
        ["ready"] = "レディー", ["come"] = "カム", ["run"] = "ラン", ["walk"] = "ウォーク",
        ["jump"] = "ジャンプ", ["rise"] = "ライズ", ["begin"] = "ビギン", ["give"] = "ギブ",
        ["get"] = "ゲット", ["tell"] = "テル", ["call"] = "コール", ["hear"] = "ヒア",
        ["listen"] = "リッスン", ["look"] = "ルック", ["watch"] = "ウォッチ", ["know"] = "ノウ",
        ["remember"] = "リメンバー", ["forget"] = "フォーゲット", ["break"] = "ブレイク", ["one"] = "ワン",
        ["two"] = "トゥー", ["true"] = "トゥルー", ["real"] = "リアル", ["just"] = "ジャスト",
        ["only"] = "オンリー", ["or"] = "オア", ["but"] = "バット", ["much"] = "マッチ",
        ["many"] = "メニー", ["every"] = "エブリ", ["our"] = "アワー", ["we"] = "ウィー",
        ["he"] = "ヒー", ["she"] = "シー", ["its"] = "イッツ", ["his"] = "ヒズ",
        ["us"] = "アス", ["is"] = "イズ", ["are"] = "アー", ["was"] = "ワズ",
        ["were"] = "ワー", ["be"] = "ビー", ["do"] = "ドゥー", ["have"] = "ハブ",
        ["has"] = "ハズ", ["will"] = "ウィル", ["would"] = "ウッド", ["can"] = "キャン",
        ["could"] = "クッド", ["should"] = "シュッド", ["must"] = "マスト", ["shall"] = "シャル",
        ["cant"] = "キャント", ["im"] = "アイム", ["ive"] = "アイブ", ["ill"] = "アイル",
        ["lets"] = "レッツ", ["thats"] = "ザッツ", ["whats"] = "ワッツ", ["gonna"] = "ガナ",
        ["wanna"] = "ワナ", ["gotta"] = "ガタ", ["ah"] = "アー", ["eh"] = "エー",
        ["uh"] = "アー", ["i"] = "アイ", ["a"] = "ア", ["to"] = "トゥー",
        ["of"] = "オブ", ["me"] = "ミー", ["cat"] = "キャット", ["cut"] = "カット",
        ["letter"] = "レター", ["better"] = "ベター", ["little"] = "リトル", ["middle"] = "ミドル",
        ["rabbit"] = "ラビット", ["pizza"] = "ピザ", ["pass"] = "パス", ["glass"] = "グラス",
        ["miss"] = "ミス", ["class"] = "クラス", ["coffee"] = "コーヒー", ["dinner"] = "ディナー",
        ["tennis"] = "テニス", ["soccer"] = "サッカー", ["carry"] = "キャリー", ["marry"] = "マリー",
        ["all"] = "オール", ["ball"] = "ボール", ["small"] = "スモール", ["tall"] = "トール",
        ["full"] = "フル", ["pull"] = "プル", ["also"] = "オールソー", ["talk"] = "トーク",
        ["phase"] = "フェイズ", ["machine"] = "マシン", ["care"] = "ケア", ["air"] = "エア",
        ["ear"] = "イヤー", ["hair"] = "ヘア", ["more"] = "モア", ["mirror"] = "ミラー",
        ["yellow"] = "イエロー", ["young"] = "ヤング", ["country"] = "カントリー", ["double"] = "ダブル",
        ["trouble"] = "トラブル", ["couple"] = "カップル", ["rough"] = "ラフ", ["tough"] = "タフ",
        ["laugh"] = "ラフ", ["enough"] = "イナフ", ["through"] = "スルー", ["though"] = "ゾー",
        ["earth"] = "アース", ["learn"] = "ラーン", ["early"] = "アーリー", ["word"] = "ワード",
        ["work"] = "ワーク", ["worry"] = "ワーリー", ["very"] = "ベリー", ["harmony"] = "ハーモニー",
        ["symphony"] = "シンフォニー", ["party"] = "パーティー", ["open"] = "オープン", ["seven"] = "セブン",
        ["book"] = "ブック", ["foot"] = "フット", ["head"] = "ヘッド", ["already"] = "オールレディ",
        ["receive"] = "レシーブ", ["field"] = "フィールド", ["vision"] = "ビジョン", ["chorus"] = "コーラス",
        ["ghost"] = "ゴースト", ["sign"] = "サイン", ["ticket"] = "チケット", ["taste"] = "テイスト",
        ["another"] = "アナザー", ["weather"] = "ウェザー", ["beyond"] = "ビヨンド",
        ["future"] = "フューチャー", ["human"] = "ヒューマン", ["student"] = "スチューデント",
        ["super"] = "スーパー", ["autumn"] = "オータム", ["place"] = "プレイス", ["face"] = "フェイス",
        ["make"] = "メイク", ["take"] = "テイク", ["same"] = "セイム", ["late"] = "レイト",
        ["olive"] = "オリーブ", ["opal"] = "オパール", ["motor"] = "モーター",
        ["before"] = "ビフォア", ["into"] = "イントゥー", ["up"] = "アップ", ["off"] = "オフ",
        ["once"] = "ワンス", ["maybe"] = "メイビー", ["sometimes"] = "サムタイムズ", ["often"] = "オフン",
        ["usually"] = "ユージュアリー", ["finally"] = "ファイナリー", ["suddenly"] = "サドンリー",
        ["slowly"] = "スローリー", ["quietly"] = "クワイエットリー", ["really"] = "リアリー",
        ["color"] = "カラー", ["cake"] = "ケーキ", ["lake"] = "レイク", ["living"] = "リビング",
        ["giving"] = "ギビング", ["coming"] = "カミング", ["loving"] = "ラビング", ["moving"] = "ムービング",
        ["being"] = "ビーイング", ["silent"] = "サイレント", ["pilot"] = "パイロット", ["final"] = "ファイナル",
        ["title"] = "タイトル", ["vital"] = "バイタル", ["rival"] = "ライバル", ["tiny"] = "タイニー",
        ["minus"] = "マイナス", ["broken"] = "ブロークン", ["secret"] = "シークレット", ["precious"] = "プレシャス",
        ["endless"] = "エンドレス", ["bitter"] = "ビター", ["shiny"] = "シャイニー", ["glowing"] = "グローイング",
        ["running"] = "ランニング", ["touching"] = "タッチング", ["kissing"] = "キシング",
        ["missing"] = "ミシング", ["withering"] = "ウィザリング", ["disappearing"] = "ディサピアリング",
        ["appearing"] = "アピアリング", ["returning"] = "リターニング", ["watching"] = "ウォッチング",
        ["listening"] = "リスニング", ["hearing"] = "ヒアリング", ["knowing"] = "ノウイング",
        ["believing"] = "ビリービング", ["remembering"] = "リメンバリング", ["forgetting"] = "フォーゲッティング",
        ["wondering"] = "ワンダリング", ["wandering"] = "ワンダリング", ["voyage"] = "ボヤージュ",
        ["treasure"] = "トレジャー", ["jewel"] = "ジュエル", ["castle"] = "キャッスル",
        ["mountain"] = "マウンテン", ["valley"] = "バレー", ["island"] = "アイランド", ["desert"] = "デザート",
        ["meadow"] = "メドウ", ["window"] = "ウィンドウ", ["door"] = "ドア", ["key"] = "キー",
        ["candle"] = "キャンドル", ["shadow"] = "シャドウ", ["echo"] = "エコー", ["silence"] = "サイレンス",
        ["noise"] = "ノイズ", ["refrain"] = "リフレイン", ["lyric"] = "リリック", ["myth"] = "ミス",
        ["fable"] = "フェイブル", ["nightmare"] = "ナイトメア", ["illusion"] = "イリュージョン",
        ["fantasy"] = "ファンタジー", ["reality"] = "リアリティ", ["fate"] = "フェイト", ["luck"] = "ラック",
        ["despair"] = "デスペア", ["sorrow"] = "ソロウ", ["happiness"] = "ハピネス", ["sadness"] = "サッドネス",
        ["fear"] = "フィア", ["courage"] = "カレッジ", ["weakness"] = "ウィークネス", ["energy"] = "エナジー",
        ["spirit"] = "スピリット", ["blood"] = "ブラッド", ["eye"] = "アイ", ["shoulder"] = "ショルダー",
        ["tongue"] = "タン", ["breath"] = "ブレス", ["language"] = "ランゲージ", ["symbol"] = "シンボル",
        ["pearl"] = "パール", ["ruby"] = "ルビー", ["emerald"] = "エメラルド", ["sapphire"] = "サファイア",
        ["amber"] = "アンバー", ["ivory"] = "アイボリー", ["velvet"] = "ベルベット", ["ribbon"] = "リボン",
        ["lily"] = "リリー", ["tulip"] = "チューリップ", ["fruit"] = "フルーツ", ["berry"] = "ベリー",
        ["cherry"] = "チェリー", ["plum"] = "プラム", ["pear"] = "ペア", ["fig"] = "フィグ",
        ["sugar"] = "シュガー", ["honey"] = "ハニー", ["butter"] = "バター", ["cheese"] = "チーズ",
        ["bread"] = "ブレッド", ["candy"] = "キャンディ", ["juice"] = "ジュース", ["thunder"] = "サンダー",
        ["planet"] = "プラネット", ["evening"] = "イブニング", ["today"] = "トゥデイ",
        ["orange"] = "オレンジ", ["wind"] = "ウィンド", ["cup"] = "カップ", ["club"] = "クラブ",
        ["hub"] = "ハブ", ["bus"] = "バス", ["such"] = "サッチ", ["amazing"] = "アメージング",
        ["anger"] = "アンガー", ["define"] = "ディファイン", ["combine"] = "コンバイン",
        ["divine"] = "ディバイン", ["refine"] = "リファイン", ["decline"] = "ディクライン",
        ["paradise"] = "パラダイス"
    };
}
