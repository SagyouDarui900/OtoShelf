using System.Text.Json.Serialization;
using OtoShelf.Audio;

namespace OtoShelf.Models;

public enum VoiceUnitKind
{
    V,
    CV,
    VC,
    VCV,
    Other
}

public sealed class PhonemeEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Label { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string SourceAudioPath { get; set; } = string.Empty;
    public string ExportedAudioPath { get; set; } = string.Empty;
    public string Pronunciation { get; set; } = string.Empty;
    public string Consonant { get; set; } = string.Empty;
    public string Vowel { get; set; } = string.Empty;
    public int UseCount { get; set; }
    public bool IsFavorite { get; set; }
    public string Memo { get; set; } = string.Empty;
    public VoiceUnitKind Kind { get; set; } = VoiceUnitKind.CV;
    public string PreviousVowel { get; set; } = string.Empty;
    public string NextConsonant { get; set; } = string.Empty;
    public bool IsBreath { get; set; }
    public double StartSeconds { get; set; }
    public double CueSeconds { get; set; }
    public double EndSeconds { get; set; }
    public double? PitchHz { get; set; }
    public double? PitchMidi { get; set; }
    public double? PitchSortValue { get; set; }
    public string PitchLabel { get; set; } = string.Empty;
    public double? NativeMidicent { get; set; }
    public string NativePreviousWord { get; set; } = string.Empty;
    public string NativeNextWord { get; set; } = string.Empty;
    public int? LyricPosition { get; set; }

    public double DurationSeconds => Math.Max(0, EndSeconds - StartSeconds);

    // 検索用事前計算値。プロジェクトJSONへは保存しない。
    // 元フィールド（発音・子音・次の子音・ラベル）の現在値とスナップショットを
    // 参照時に比較し、差異があれば再計算するため、編集・追加・削除・読込・
    // Undo復元のどの経路でも古い値が残らない。
    private readonly object searchCacheLock = new();
    private bool searchCacheValid;
    private string? searchCachePronunciation;
    private string? searchCacheConsonant;
    private string? searchCacheNextConsonant;
    private string? searchCacheLabel;
    private string normalizedPronunciation = string.Empty;
    private string normalizedLabel = string.Empty;
    private IReadOnlyList<string> consonantExpansions = [];
    private IReadOnlyList<string> pronunciationConsonantVariants = [];
    private IReadOnlyList<string> nextConsonantExpansions = [];
    private IReadOnlyList<string> romajiReadings = [];
    private bool isVoicedConsonant;
    private bool isDevoiceableConsonant;
    private MoraicNasalAllophone nasalAllophone;
    private string nasalAllophoneLabel = string.Empty;

    [JsonIgnore]
    internal string NormalizedPronunciation
    {
        get
        {
            EnsureSearchCache();
            return normalizedPronunciation;
        }
    }

    [JsonIgnore]
    internal string NormalizedLabel
    {
        get
        {
            EnsureSearchCache();
            return normalizedLabel;
        }
    }

    [JsonIgnore]
    internal IReadOnlyList<string> ConsonantExpansions
    {
        get
        {
            EnsureSearchCache();
            return consonantExpansions;
        }
    }

    [JsonIgnore]
    internal IReadOnlyList<string> PronunciationConsonantVariants
    {
        get
        {
            EnsureSearchCache();
            return pronunciationConsonantVariants;
        }
    }

    [JsonIgnore]
    internal IReadOnlyList<string> NextConsonantExpansions
    {
        get
        {
            EnsureSearchCache();
            return nextConsonantExpansions;
        }
    }

    [JsonIgnore]
    internal IReadOnlyList<string> RomajiReadings
    {
        get
        {
            EnsureSearchCache();
            return romajiReadings;
        }
    }

    [JsonIgnore]
    internal bool IsVoicedConsonantCached
    {
        get
        {
            EnsureSearchCache();
            return isVoicedConsonant;
        }
    }

    [JsonIgnore]
    internal bool IsDevoiceableConsonantCached
    {
        get
        {
            EnsureSearchCache();
            return isDevoiceableConsonant;
        }
    }

    [JsonIgnore]
    internal MoraicNasalAllophone NasalAllophoneCached
    {
        get
        {
            EnsureSearchCache();
            return nasalAllophone;
        }
    }

    [JsonIgnore]
    internal string NasalAllophoneLabelCached
    {
        get
        {
            EnsureSearchCache();
            return nasalAllophoneLabel;
        }
    }

    internal void InvalidateSearchCache()
    {
        lock (searchCacheLock)
            searchCacheValid = false;
    }

    private void EnsureSearchCache()
    {
        // 派生値の計算とスナップショットの書き込みをロック下で行い、
        // 編集中に別スレッドから読んでも古い派生値が残らないようにする。
        lock (searchCacheLock)
        {
        if (searchCacheValid
            && string.Equals(searchCachePronunciation, Pronunciation, StringComparison.Ordinal)
            && string.Equals(searchCacheConsonant, Consonant, StringComparison.Ordinal)
            && string.Equals(searchCacheNextConsonant, NextConsonant, StringComparison.Ordinal)
            && string.Equals(searchCacheLabel, Label, StringComparison.Ordinal))
        {
            return;
        }

        searchCachePronunciation = Pronunciation;
        searchCacheConsonant = Consonant;
        searchCacheNextConsonant = NextConsonant;
        searchCacheLabel = Label;
        normalizedPronunciation = JapaneseMoraParser.NormalizePhoneme(Pronunciation);
        normalizedLabel = JapaneseMoraParser.NormalizePhoneme(Label);
        consonantExpansions = JapaneseMoraParser.ExpandConsonantCode(Consonant);
        pronunciationConsonantVariants = JapaneseMoraParser.GetConsonantVariants(Pronunciation);
        nextConsonantExpansions = JapaneseMoraParser.ExpandConsonantCode(NextConsonant);
        romajiReadings = JapaneseMoraParser.GetRomajiReadings(Pronunciation);
        isVoicedConsonant = JapaneseMoraParser.IsVoicedConsonant(Consonant);
        isDevoiceableConsonant = JapaneseMoraParser.IsDevoiceableConsonant(Consonant);
        nasalAllophone = JapaneseMoraParser.GetMoraicNasalAllophone(NextConsonant);
        nasalAllophoneLabel = JapaneseMoraParser.FormatNasalAllophoneLabel(nasalAllophone);
        searchCacheValid = true;
        }
    }
}
