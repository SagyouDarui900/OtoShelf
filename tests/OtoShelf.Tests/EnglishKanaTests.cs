using System.Text.Json;
using OtoShelf;
using OtoShelf.Audio;
using OtoShelf.Models;

namespace OtoShelf.Tests;

/// <summary>
/// 英語歌詞のカタカナ変換（EnglishKanaConverter）とモーラ解析への統合のテスト。
/// 期待値は変換規則を手で追跡した値であり、変換器の実測でも一致を確認した。
/// </summary>
public sealed class EnglishKanaTests
{
    [Theory]
    // 任務指定の代表例
    [InlineData("the", "ザ")]
    [InlineData("string", "ストリング")]
    [InlineData("check", "チェック")]
    [InlineData("box", "ボックス")]
    [InlineData("break", "ブレイク")]
    [InlineData("music", "ミュージック")]
    [InlineData("dance", "ダンス")]
    [InlineData("sky", "スカイ")]
    // 内蔵辞書の語
    [InlineData("love", "ラブ")]
    [InlineData("you", "ユー")]
    [InlineData("heart", "ハート")]
    [InlineData("dream", "ドリーム")]
    [InlineData("forever", "フォーエバー")]
    [InlineData("baby", "ベイビー")]
    [InlineData("yeah", "イェー")]
    [InlineData("hello", "ハロー")]
    [InlineData("cat", "キャット")]
    [InlineData("happy", "ハッピー")]
    [InlineData("letter", "レター")]
    [InlineData("little", "リトル")]
    [InlineData("water", "ウォーター")]
    [InlineData("people", "ピープル")]
    [InlineData("friend", "フレンド")]
    [InlineData("woman", "ウーマン")]
    [InlineData("girl", "ガール")]
    [InlineData("boy", "ボーイ")]
    [InlineData("future", "フューチャー")]
    [InlineData("autumn", "オータム")]
    [InlineData("summer", "サマー")]
    [InlineData("snow", "スノー")]
    [InlineData("fire", "ファイアー")]
    [InlineData("ocean", "オーシャン")]
    [InlineData("white", "ホワイト")]
    [InlineData("rose", "ローズ")]
    [InlineData("rainbow", "レインボー")]
    [InlineData("diamond", "ダイヤモンド")]
    [InlineData("angel", "エンジェル")]
    [InlineData("heaven", "ヘブン")]
    [InlineData("magic", "マジック")]
    [InlineData("destiny", "デスティニー")]
    [InlineData("memory", "メモリー")]
    [InlineData("story", "ストーリー")]
    [InlineData("kiss", "キス")]
    [InlineData("hug", "ハグ")]
    [InlineData("touch", "タッチ")]
    [InlineData("believe", "ビリーブ")]
    [InlineData("prayer", "プレイヤー")]
    [InlineData("shining", "シャイニング")]
    [InlineData("beautiful", "ビューティフル")]
    [InlineData("wonderful", "ワンダフル")]
    [InlineData("special", "スペシャル")]
    [InlineData("pretty", "プリティー")]
    [InlineData("lovely", "ラブリー")]
    [InlineData("lonely", "ロンリー")]
    [InlineData("together", "トゥゲザー")]
    [InlineData("always", "オールウェイズ")]
    [InlineData("journey", "ジャーニー")]
    [InlineData("present", "プレゼント")]
    [InlineData("gift", "ギフト")]
    [InlineData("flower", "フラワー")]
    [InlineData("lady", "レディー")]
    [InlineData("party", "パーティー")]
    [InlineData("harmony", "ハーモニー")]
    [InlineData("symphony", "シンフォニー")]
    [InlineData("rhythm", "リズム")]
    [InlineData("gym", "ジム")]
    [InlineData("tear", "ティア")]
    [InlineData("please", "プリーズ")]
    [InlineData("sorry", "ソーリー")]
    [InlineData("world", "ワールド")]
    [InlineData("sun", "サン")]
    [InlineData("days", "デイズ")]
    [InlineData("tomorrow", "トゥモロー")]
    [InlineData("yesterday", "イエスタデイ")]
    [InlineData("soul", "ソウル")]
    [InlineData("good", "グッド")]
    [InlineData("great", "グレイト")]
    [InlineData("okay", "オッケー")]
    [InlineData("ready", "レディー")]
    [InlineData("come", "カム")]
    [InlineData("run", "ラン")]
    [InlineData("walk", "ウォーク")]
    [InlineData("jump", "ジャンプ")]
    [InlineData("rise", "ライズ")]
    [InlineData("begin", "ビギン")]
    [InlineData("give", "ギブ")]
    [InlineData("get", "ゲット")]
    [InlineData("tell", "テル")]
    [InlineData("call", "コール")]
    [InlineData("hear", "ヒア")]
    [InlineData("listen", "リッスン")]
    [InlineData("look", "ルック")]
    [InlineData("watch", "ウォッチ")]
    [InlineData("know", "ノウ")]
    [InlineData("remember", "リメンバー")]
    [InlineData("forget", "フォーゲット")]
    [InlineData("one", "ワン")]
    [InlineData("two", "トゥー")]
    [InlineData("true", "トゥルー")]
    [InlineData("real", "リアル")]
    [InlineData("just", "ジャスト")]
    [InlineData("only", "オンリー")]
    [InlineData("or", "オア")]
    [InlineData("but", "バット")]
    [InlineData("much", "マッチ")]
    [InlineData("many", "メニー")]
    [InlineData("every", "エブリ")]
    [InlineData("our", "アワー")]
    [InlineData("we", "ウィー")]
    [InlineData("he", "ヒー")]
    [InlineData("she", "シー")]
    [InlineData("its", "イッツ")]
    [InlineData("his", "ヒズ")]
    [InlineData("us", "アス")]
    [InlineData("is", "イズ")]
    [InlineData("are", "アー")]
    [InlineData("was", "ワズ")]
    [InlineData("were", "ワー")]
    [InlineData("be", "ビー")]
    [InlineData("do", "ドゥー")]
    [InlineData("have", "ハブ")]
    [InlineData("has", "ハズ")]
    [InlineData("will", "ウィル")]
    [InlineData("would", "ウッド")]
    [InlineData("can", "キャン")]
    [InlineData("could", "クッド")]
    [InlineData("should", "シュッド")]
    [InlineData("must", "マスト")]
    [InlineData("shall", "シャル")]
    [InlineData("cant", "キャント")]
    [InlineData("im", "アイム")]
    [InlineData("lets", "レッツ")]
    [InlineData("thats", "ザッツ")]
    [InlineData("whats", "ワッツ")]
    [InlineData("gonna", "ガナ")]
    [InlineData("wanna", "ワナ")]
    [InlineData("gotta", "ガタ")]
    [InlineData("ah", "アー")]
    [InlineData("oh", "オー")]
    [InlineData("hi", "ハイ")]
    [InlineData("bye", "バイ")]
    [InlineData("i", "アイ")]
    [InlineData("a", "ア")]
    [InlineData("to", "トゥー")]
    [InlineData("of", "オブ")]
    [InlineData("me", "ミー")]
    [InlineData("cut", "カット")]
    [InlineData("middle", "ミドル")]
    [InlineData("rabbit", "ラビット")]
    [InlineData("pizza", "ピザ")]
    [InlineData("pass", "パス")]
    [InlineData("glass", "グラス")]
    [InlineData("miss", "ミス")]
    [InlineData("class", "クラス")]
    [InlineData("coffee", "コーヒー")]
    [InlineData("dinner", "ディナー")]
    [InlineData("tennis", "テニス")]
    [InlineData("soccer", "サッカー")]
    [InlineData("carry", "キャリー")]
    [InlineData("marry", "マリー")]
    [InlineData("all", "オール")]
    [InlineData("ball", "ボール")]
    [InlineData("small", "スモール")]
    [InlineData("tall", "トール")]
    [InlineData("full", "フル")]
    [InlineData("pull", "プル")]
    [InlineData("also", "オールソー")]
    [InlineData("talk", "トーク")]
    [InlineData("phase", "フェイズ")]
    [InlineData("machine", "マシン")]
    [InlineData("care", "ケア")]
    [InlineData("air", "エア")]
    [InlineData("ear", "イヤー")]
    [InlineData("hair", "ヘア")]
    [InlineData("more", "モア")]
    [InlineData("mirror", "ミラー")]
    [InlineData("yellow", "イエロー")]
    [InlineData("young", "ヤング")]
    [InlineData("country", "カントリー")]
    [InlineData("double", "ダブル")]
    [InlineData("trouble", "トラブル")]
    [InlineData("couple", "カップル")]
    [InlineData("rough", "ラフ")]
    [InlineData("tough", "タフ")]
    [InlineData("laugh", "ラフ")]
    [InlineData("enough", "イナフ")]
    [InlineData("through", "スルー")]
    [InlineData("though", "ゾー")]
    [InlineData("earth", "アース")]
    [InlineData("learn", "ラーン")]
    [InlineData("early", "アーリー")]
    [InlineData("word", "ワード")]
    [InlineData("work", "ワーク")]
    [InlineData("worry", "ワーリー")]
    [InlineData("very", "ベリー")]
    [InlineData("open", "オープン")]
    [InlineData("seven", "セブン")]
    [InlineData("book", "ブック")]
    [InlineData("foot", "フット")]
    [InlineData("head", "ヘッド")]
    [InlineData("already", "オールレディ")]
    [InlineData("receive", "レシーブ")]
    [InlineData("field", "フィールド")]
    [InlineData("vision", "ビジョン")]
    [InlineData("chorus", "コーラス")]
    [InlineData("ghost", "ゴースト")]
    [InlineData("sign", "サイン")]
    [InlineData("ticket", "チケット")]
    [InlineData("taste", "テイスト")]
    [InlineData("another", "アナザー")]
    [InlineData("weather", "ウェザー")]
    [InlineData("beyond", "ビヨンド")]
    [InlineData("human", "ヒューマン")]
    [InlineData("student", "スチューデント")]
    [InlineData("super", "スーパー")]
    [InlineData("who", "フー")]
    [InlineData("what", "ワット")]
    [InlineData("where", "ウェア")]
    [InlineData("here", "ヒア")]
    [InlineData("there", "ゼア")]
    // 規則変換の語
    [InlineData("night", "ナイト")]
    [InlineData("light", "ライト")]
    [InlineData("with", "ウィズ")]
    [InlineData("fly", "フライ")]
    [InlineData("thank", "サンク")]
    [InlineData("thanks", "サンクス")]
    [InlineData("name", "ネーム")]
    [InlineData("time", "タイム")]
    [InlineData("home", "ホーム")]
    [InlineData("cute", "キュート")]
    [InlineData("teacher", "ティーチャー")]
    [InlineData("doctor", "ドクター")]
    [InlineData("car", "カー")]
    [InlineData("for", "フォー")]
    [InlineData("first", "ファースト")]
    [InlineData("song", "ソング")]
    [InlineData("sing", "シング")]
    [InlineData("king", "キング")]
    [InlineData("long", "ロング")]
    [InlineData("strong", "ストロング")]
    [InlineData("bank", "バンク")]
    [InlineData("pink", "ピンク")]
    [InlineData("think", "シンク")]
    [InlineData("this", "ジス")]
    [InlineData("that", "ザット")]
    [InlineData("they", "ゼイ")]
    [InlineData("them", "ゼム")]
    [InlineData("then", "ゼン")]
    [InlineData("than", "ザン")]
    [InlineData("hot", "ホット")]
    [InlineData("bed", "ベッド")]
    [InlineData("big", "ビッグ")]
    [InlineData("dog", "ドッグ")]
    [InlineData("bag", "バッグ")]
    [InlineData("top", "トップ")]
    [InlineData("map", "マップ")]
    [InlineData("cup", "カップ")]
    [InlineData("sit", "シット")]
    [InlineData("it", "イット")]
    [InlineData("at", "アット")]
    [InlineData("sad", "サッド")]
    [InlineData("red", "レッド")]
    [InlineData("let", "レット")]
    [InlineData("did", "ディッド")]
    [InlineData("wish", "ウィッシュ")]
    [InlineData("fish", "フィッシュ")]
    [InlineData("school", "スクール")]
    [InlineData("bridge", "ブリッジ")]
    [InlineData("knife", "ナイフ")]
    [InlineData("write", "ライト")]
    [InlineData("climb", "クライム")]
    [InlineData("gold", "ゴールド")]
    [InlineData("hold", "ホールド")]
    [InlineData("cold", "コールド")]
    [InlineData("old", "オールド")]
    [InlineData("salt", "ソルト")]
    [InlineData("doll", "ドール")]
    [InlineData("city", "シティー")]
    [InlineData("system", "システム")]
    [InlineData("each", "イーチ")]
    [InlineData("three", "スリー")]
    [InlineData("voice", "ボイス")]
    [InlineData("sound", "サウンド")]
    [InlineData("shine", "シャイン")]
    [InlineData("bright", "ブライト")]
    [InlineData("sweet", "スウィート")]
    [InlineData("alone", "アローン")]
    [InlineData("again", "アゲイン")]
    [InlineData("back", "バック")]
    [InlineData("road", "ロード")]
    [InlineData("eight", "エイト")]
    [InlineData("sigh", "サイ")]
    [InlineData("high", "ハイ")]
    [InlineData("morning", "モーニング")]
    [InlineData("tonight", "トナイト")]
    [InlineData("over", "オーバー")]
    [InlineData("never", "ネバー")]
    [InlineData("smile", "スマイル")]
    [InlineData("cry", "クライ")]
    [InlineData("star", "スター")]
    [InlineData("moon", "ムーン")]
    [InlineData("life", "ライフ")]
    [InlineData("day", "デイ")]
    [InlineData("rain", "レイン")]
    [InlineData("sea", "シー")]
    [InlineData("wave", "ウェーブ")]
    [InlineData("man", "マン")]
    [InlineData("when", "ウェン")]
    [InlineData("why", "ワイ")]
    [InlineData("how", "ハウ")]
    [InlineData("yes", "イェス")]
    [InlineData("no", "ノー")]
    [InlineData("wow", "ワウ")]
    [InlineData("hey", "ヘイ")]
    [InlineData("go", "ゴー")]
    [InlineData("stand", "スタンド")]
    [InlineData("wait", "ウェイト")]
    [InlineData("stop", "ストップ")]
    [InlineData("step", "ステップ")]
    [InlineData("start", "スタート")]
    [InlineData("end", "エンド")]
    [InlineData("keep", "キープ")]
    [InlineData("say", "セイ")]
    [InlineData("see", "シー")]
    [InlineData("new", "ニュー")]
    [InlineData("free", "フリー")]
    [InlineData("last", "ラスト")]
    [InlineData("now", "ナウ")]
    [InlineData("and", "アンド")]
    [InlineData("if", "イフ")]
    [InlineData("so", "ソー")]
    [InlineData("too", "トゥー")]
    [InlineData("may", "メイ")]
    [InlineData("might", "マイト")]
    [InlineData("dont", "ドント")]
    [InlineData("wont", "ウォント")]
    [InlineData("yo", "ヨー")]
    [InlineData("la", "ラ")]
    [InlineData("na", "ナ")]
    [InlineData("an", "アン")]
    [InlineData("in", "イン")]
    [InlineData("on", "オン")]
    [InlineData("from", "フロム")]
    [InlineData("by", "バイ")]
    [InlineData("my", "マイ")]
    [InlineData("try", "トライ")]
    [InlineData("shy", "シャイ")]
    [InlineData("beat", "ビート")]
    [InlineData("feel", "フィール")]
    [InlineData("feeling", "フィーリング")]
    [InlineData("hope", "ホープ")]
    [InlineData("fine", "ファイン")]
    [InlineData("blue", "ブルー")]
    [InlineData("black", "ブラック")]
    [InlineData("silver", "シルバー")]
    [InlineData("crystal", "クリスタル")]
    [InlineData("winter", "ウィンター")]
    [InlineData("spring", "スプリング")]
    [InlineData("melody", "メロディー")]
    [InlineData("paradise", "パラダイス")]
    [InlineData("miracle", "ミラクル")]
    [InlineData("staff", "スタッフ")]
    [InlineData("announce", "アナウンス")]
    [InlineData("thought", "ソート")]
    [InlineData("egg", "エッグ")]
    [InlineData("job", "ジョブ")]
    [InlineData("club", "クラブ")]
    [InlineData("web", "ウェブ")]
    [InlineData("hub", "ハブ")]
    [InlineData("meat", "ミート")]
    [InlineData("seat", "シート")]
    [InlineData("boat", "ボート")]
    [InlineData("coat", "コート")]
    [InlineData("note", "ノート")]
    [InlineData("game", "ゲーム")]
    [InlineData("like", "ライク")]
    [InlineData("past", "パスト")]
    [InlineData("way", "ウェイ")]
    [InlineData("him", "ヒム")]
    [InlineData("am", "アム")]
    [InlineData("been", "ビーン")]
    [InlineData("kind", "カインド")]
    [InlineData("find", "ファインド")]
    [InlineData("child", "チャイルド")]
    [InlineData("blind", "ブラインド")]
    [InlineData("orange", "オレンジ")]
    [InlineData("engine", "エンジン")]
    [InlineData("change", "チェンジ")]
    [InlineData("strange", "ストレンジ")]
    [InlineData("singing", "シンギング")]
    [InlineData("flying", "フライング")]
    [InlineData("crying", "クライング")]
    [InlineData("smiling", "スマイリング")]
    [InlineData("hoping", "ホーピング")]
    [InlineData("fading", "フェイディング")]
    [InlineData("staying", "ステイング")]
    [InlineData("praying", "プレイング")]
    [InlineData("going", "ゴイング")]
    [InlineData("falling", "フォーリング")]
    [InlineData("calling", "コーリング")]
    [InlineData("walking", "ウォーキング")]
    [InlineData("talking", "トーキング")]
    [InlineData("making", "メイキング")]
    [InlineData("taking", "テイキング")]
    [InlineData("dancing", "ダンシング")]
    [InlineData("gently", "ジェントリー")]
    [InlineData("quickly", "クイックリー")]
    [InlineData("family", "ファミリー")]
    [InlineData("wind", "ウィンド")]
    // 実測で見つけた読みずれの修正（語末yの長音化、magic-e、母音間s、r母音化、ng+g、aw+母音）
    [InlineData("glory", "グローリー")]
    [InlineData("victory", "ビクトリー")]
    [InlineData("crazy", "クレイジー")]
    [InlineData("desire", "デザイアー")]
    [InlineData("alive", "アライブ")]
    [InlineData("away", "アウェイ")]
    [InlineData("stronger", "ストロンガー")]
    [InlineData("tears", "ティアーズ")]
    [InlineData("goodbye", "グッバイ")]
    [InlineData("power", "パワー")]
    [InlineData("I", "アイ")]
    // 語末y: 多音節は長音イー、r+yは最初の母音のoだけ長音化する
    [InlineData("eternity", "エターニティー")]
    [InlineData("infinity", "インフィニティー")]
    [InlineData("history", "ヒストリー")]
    [InlineData("factory", "ファクトリー")]
    [InlineData("lazy", "レイジー")]
    [InlineData("navy", "ネイビー")]
    [InlineData("italy", "イタリー")]
    [InlineData("buy", "バイ")]
    [InlineData("guy", "ガイ")]
    // ng+g: -ngerで前の母音がo/uのとき硬いg、それ以外と語末eはj
    [InlineData("longer", "ロンガー")]
    [InlineData("danger", "デンジャー")]
    [InlineData("sponge", "スポンジ")]
    // aw+母音はa+w頭子音、語末awは長音o
    [InlineData("await", "アウェイト")]
    [InlineData("draw", "ドロー")]
    [InlineData("law", "ロー")]
    [InlineData("saw", "ソー")]
    // 母音間のs有声化と語末-seの判定
    [InlineData("easy", "イージー")]
    [InlineData("resist", "レジスト")]
    [InlineData("house", "ハウス")]
    [InlineData("base", "ベース")]
    [InlineData("wise", "ワイズ")]
    [InlineData("promise", "プロミス")]
    [InlineData("cheese", "チーズ")]
    // magic-e: i+r+eはai+長音a、i+v+eはai
    [InlineData("wire", "ワイアー")]
    [InlineData("fires", "ファイアーズ")]
    [InlineData("entire", "エンタイアー")]
    // 母音+rr: rは頭子音として1つ残す
    [InlineData("merry", "メリー")]
    [InlineData("hurry", "ハリー")]
    [InlineData("curry", "カリー")]
    [InlineData("horror", "ホラー")]
    [InlineData("error", "エラー")]
    public void ConvertsEnglishWordsToKatakana(string word, string expected)
    {
        Assert.Equal(expected, EnglishKanaConverter.Convert(word));
    }

    [Fact]
    public void OverrideTakesPrecedenceOverDictionaryAndRules()
    {
        var overrides = new Dictionary<string, string> { ["love"] = "ラヴ" };

        Assert.Equal("ラヴ", EnglishKanaConverter.Convert("love", overrides));
        Assert.Equal("ラヴ", EnglishKanaConverter.Convert("Love", overrides));
        Assert.Equal("ラヴ", EnglishKanaConverter.Convert("LOVE", overrides));
    }

    [Fact]
    public void HiraganaOverrideIsKeptAsIs()
    {
        var overrides = new Dictionary<string, string> { ["love"] = "らぶ" };

        Assert.Equal("らぶ", EnglishKanaConverter.Convert("love", overrides));
    }

    [Fact]
    public void EmptyOverrideFallsBackToDictionary()
    {
        var overrides = new Dictionary<string, string> { ["love"] = "" };

        Assert.Equal("ラブ", EnglishKanaConverter.Convert("love", overrides));
    }

    [Fact]
    public void OverrideKeyMatchingIgnoresCase()
    {
        var overrides = new Dictionary<string, string> { ["LOVE"] = "ラヴ" };

        Assert.Equal("ラヴ", EnglishKanaConverter.Convert("love", overrides));
    }

    [Fact]
    public void OverrideLookupStillMatchesMixedCaseKeyWithManyOverrides()
    {
        // B-20: 線形走査の廃止後も、大文字小文字を区別しない照合が残ること。
        var overrides = new Dictionary<string, string>();
        for (var i = 0; i < 300; i++)
            overrides[$"word{i}"] = "ワード";
        overrides["LOVE"] = "ラヴ";

        Assert.Equal("ラヴ", EnglishKanaConverter.Convert("love", overrides));
        Assert.Equal("ラヴ", EnglishKanaConverter.Convert("LOVE", overrides));
        Assert.Equal("ワード", EnglishKanaConverter.Convert("word42", overrides));
    }

    [Fact]
    public void ExtractWordsReturnsDistinctLowercaseWordsInOrder()
    {
        var words = EnglishKanaConverter.ExtractWords("I love you, don't stop! LOVE");

        Assert.Equal(["i", "love", "you", "dont", "stop"], words);
    }

    [Fact]
    public void ParseConvertsEnglishWordsToMoraeWithContext()
    {
        var units = JapaneseMoraParser.Parse("Love you");

        Assert.Equal(["ら", "ぶ", "ゆ", "ー"], units.Select(unit => unit.Text).ToArray());
        Assert.Equal(("r", "a"), (units[0].Consonant, units[0].Vowel));
        Assert.Equal(("b", "u"), (units[1].Consonant, units[1].Vowel));
        Assert.Equal(("y", "u"), (units[2].Consonant, units[2].Vowel));
        Assert.Equal(("", "u"), (units[3].Consonant, units[3].Vowel));

        var contexts = JapaneseMoraParser.CreateContexts(units);
        Assert.Equal(("", "b"), (contexts[0].PreviousVowel, contexts[0].NextConsonant));
        Assert.Equal(("a", "y"), (contexts[1].PreviousVowel, contexts[1].NextConsonant));
        Assert.Equal(("u", ""), (contexts[2].PreviousVowel, contexts[2].NextConsonant));
        Assert.Equal(("u", ""), (contexts[3].PreviousVowel, contexts[3].NextConsonant));
    }

    [Fact]
    public void BreakDoesNotContainBreathUnit()
    {
        var units = JapaneseMoraParser.Parse("break");

        Assert.Equal(["ぶ", "れ", "い", "く"], units.Select(unit => unit.Text).ToArray());
        Assert.DoesNotContain(units, unit => unit.IsBreath);
    }

    [Theory]
    [InlineData("あ br い")]
    [InlineData("あbrい")]
    [InlineData("br")]
    public void StandaloneBrIsBreathUnit(string lyrics)
    {
        var units = JapaneseMoraParser.Parse(lyrics);

        Assert.Contains(units, unit => unit.IsBreath);
    }

    [Fact]
    public void MoraSpanOfConvertedMoraCoversWholeWord()
    {
        Assert.Equal((0, 4), JapaneseMoraParser.FindMoraTextSpan("Love you", 0));
        Assert.Equal((0, 4), JapaneseMoraParser.FindMoraTextSpan("Love you", 1));
        Assert.Equal((5, 3), JapaneseMoraParser.FindMoraTextSpan("Love you", 2));
        Assert.Equal((5, 3), JapaneseMoraParser.FindMoraTextSpan("Love you", 3));
    }

    [Fact]
    public void ParseAppliesOverridesToMorae()
    {
        var overrides = new Dictionary<string, string> { ["love"] = "ラヴ" };

        var units = JapaneseMoraParser.Parse("Love", false, overrides);

        Assert.Equal(["ら", "ゔ"], units.Select(unit => unit.Text).ToArray());
        Assert.Equal(("v", "u"), (units[1].Consonant, units[1].Vowel));
    }

    [Fact]
    public void LyricsWithoutEnglishMatchLegacyParsing()
    {
        var units = JapaneseMoraParser.Parse("さんぽ");

        Assert.Equal(["さ", "ん", "ぽ"], units.Select(unit => unit.Text).ToArray());
        Assert.Equal(("s", "a"), (units[0].Consonant, units[0].Vowel));
        Assert.Equal(("N", ""), (units[1].Consonant, units[1].Vowel));
        Assert.Equal(("p", "o"), (units[2].Consonant, units[2].Vowel));

        var kanji = JapaneseMoraParser.Parse("歌");
        Assert.Single(kanji);
        Assert.Equal(("", ""), (kanji[0].Consonant, kanji[0].Vowel));
    }

    [Fact]
    public void ConvertedMoraRanksMatchingPhonemeFirst()
    {
        // 文脈は「Love」の1モーラ目「ら」（前母音なし、次子音 b）。
        // 「ら」CVは発音一致60 + CV一致40 = 100点。「あら」VCVは末尾モーラ一致45点。
        // 「か」は不一致のため候補から外れる。
        var context = JapaneseMoraParser.CreateContexts(JapaneseMoraParser.Parse("Love"))[0];
        var ra = new PhonemeEntry { Pronunciation = "ら", Kind = VoiceUnitKind.CV };
        var ara = new PhonemeEntry { Pronunciation = "あら", Kind = VoiceUnitKind.VCV };
        var ka = new PhonemeEntry { Pronunciation = "か", Kind = VoiceUnitKind.CV };

        var candidates = PhonemeCandidateFinder.Find([ka, ara, ra], context);

        Assert.Equal(2, candidates.Count);
        Assert.Same(ra, candidates[0].Entry);
        Assert.Equal(100, candidates[0].Score);
        Assert.Same(ara, candidates[1].Entry);
        Assert.Equal(45, candidates[1].Score);
    }

    [Fact]
    public void ProjectRoundTripKeepsOverridesWithLowercaseKeys()
    {
        var directory = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), $"otoshelf-english-{Guid.NewGuid():N}"));
        try
        {
            var path = Path.Combine(directory.FullName, "project.json");
            var project = new OnsoProject
            {
                Name = "英語テスト",
                EnglishReadingOverrides = new Dictionary<string, string> { ["LOVE"] = "ラヴ", ["you"] = "ユウ" }
            };
            var json = JsonSerializer.Serialize(project, new JsonSerializerOptions { WriteIndented = true });
            ProjectFileStore.Save(path, json);

            var loaded = ProjectFileStore.Load(path);

            Assert.Equal("ラヴ", loaded.Project.EnglishReadingOverrides["love"]);
            Assert.Equal("ユウ", loaded.Project.EnglishReadingOverrides["you"]);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void LegacyProjectJsonLoadsWithEmptyOverrides()
    {
        var directory = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), $"otoshelf-english-{Guid.NewGuid():N}"));
        try
        {
            var path = Path.Combine(directory.FullName, "project.json");
            File.WriteAllText(path, "{}");

            var loaded = ProjectFileStore.Load(path);

            Assert.Empty(loaded.Project.EnglishReadingOverrides);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void NativeExportDoesNotIncludeOverrides()
    {
        var directory = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), $"otoshelf-english-{Guid.NewGuid():N}"));
        try
        {
            var path = Path.Combine(directory.FullName, "native.json");
            var project = new OnsoProject
            {
                Name = "英語テスト",
                EnglishReadingOverrides = new Dictionary<string, string> { ["love"] = "ラヴ" }
            };

            NativeProjectExporter.Export(project, path);

            Assert.DoesNotContain("EnglishReadingOverrides", File.ReadAllText(path));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void ApplyingOverridesThroughSessionUpdatesMoraeAndDirtyFlag()
    {
        var session = new ProjectSession();
        session.Project.Lyrics = "Love you";
        session.SetActiveLyricSequence(null);

        Assert.Equal(["ら", "ぶ", "ゆ", "ー"], session.LyricUnits.Select(unit => unit.Text).ToArray());

        session.ApplyEnglishReadingOverrides(new Dictionary<string, string> { ["love"] = "ラヴ" });

        Assert.Equal(["ら", "ゔ", "ゆ", "ー"], session.LyricUnits.Select(unit => unit.Text).ToArray());
        Assert.True(session.IsDirty);
        Assert.Null(session.CandidateEntries);
    }
}
