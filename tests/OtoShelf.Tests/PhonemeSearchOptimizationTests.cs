using System.Text.Json;
using OtoShelf.Audio;
using OtoShelf.Models;

namespace OtoShelf.Tests;

public sealed class PhonemeSearchOptimizationTests
{
    private static PhonemeEntry[] CreateEntries() =>
    [
        new() { FileName = "take1", Pronunciation = "か", Consonant = "k", Vowel = "a", PreviousVowel = "", NextConsonant = "s", Memo = "clean" },
        new() { FileName = "take1", Pronunciation = "し", Consonant = "sh", Vowel = "i", PreviousVowel = "a", NextConsonant = "t", Memo = "" },
        new() { FileName = "take2", Pronunciation = "ち", Consonant = "ch", Vowel = "i", PreviousVowel = "i", NextConsonant = "ts", Memo = "" },
        new() { FileName = "take2", Pronunciation = "づ", Consonant = "z", Vowel = "u", PreviousVowel = "u", NextConsonant = "z", Memo = "strong" },
        new() { FileName = "take2", Pronunciation = "ぢ", Consonant = "j", Vowel = "i", PreviousVowel = "a", NextConsonant = "j", Memo = "" },
        new() { FileName = "take3", Pronunciation = "ん", Consonant = "", Vowel = "", PreviousVowel = "a", NextConsonant = "p", Memo = "" },
        new() { FileName = "take3", Pronunciation = "を", Consonant = "w", Vowel = "o", PreviousVowel = "", NextConsonant = "", Memo = "" },
        new() { FileName = "take3", Pronunciation = "息", Consonant = "", Vowel = "", PreviousVowel = "", NextConsonant = "", Memo = "breath", IsBreath = true },
        new() { FileName = "take3", Pronunciation = "k", Consonant = "k", Vowel = "", PreviousVowel = "a", NextConsonant = "k", Memo = "" },
        new() { FileName = "take1", Pronunciation = "きゃ", Consonant = "k", Vowel = "a", PreviousVowel = "", NextConsonant = "n", Memo = "" }
    ];

    private static Guid[] MatchingIds(PhonemeEntry[] entries, PhonemeFilterCriteria criteria) =>
        entries.Where(entry => PhonemeSearch.Matches(entry, criteria)).Select(entry => entry.Id).ToArray();

    [Fact]
    public void PreparedFilterMatchesCriteriaFilterForRepresentativeCriteria()
    {
        var entries = CreateEntries();
        var criteriaList = new[]
        {
            new PhonemeFilterCriteria(),
            new PhonemeFilterCriteria(FileName: "take1"),
            new PhonemeFilterCriteria(FileName: "take1 || take3"),
            new PhonemeFilterCriteria(Vowel: "a"),
            new PhonemeFilterCriteria(Vowel: "a", ExactMatch: true),
            new PhonemeFilterCriteria(Consonant: "s"),
            new PhonemeFilterCriteria(Consonant: "s", ExactMatch: true),
            new PhonemeFilterCriteria(Consonant: "t"),
            new PhonemeFilterCriteria(Consonant: "dz"),
            new PhonemeFilterCriteria(Consonant: "dj"),
            new PhonemeFilterCriteria(PreviousVowel: "a"),
            new PhonemeFilterCriteria(NextConsonant: "t"),
            new PhonemeFilterCriteria(NextConsonant: "ch"),
            new PhonemeFilterCriteria(NextConsonant: "dz"),
            new PhonemeFilterCriteria(FreeText: "sa"),
            new PhonemeFilterCriteria(FreeText: "shi"),
            new PhonemeFilterCriteria(FreeText: "si"),
            new PhonemeFilterCriteria(FreeText: "kya"),
            new PhonemeFilterCriteria(FreeText: "か"),
            new PhonemeFilterCriteria(FreeText: "カ"),
            new PhonemeFilterCriteria(FreeText: "clean"),
            new PhonemeFilterCriteria(FreeText: "clean", ExactMatch: true),
            new PhonemeFilterCriteria(FreeText: "sa || ta || da"),
            new PhonemeFilterCriteria(FreeText: "br"),
            new PhonemeFilterCriteria(PhoneticAttribute: PhoneticAttributeFilter.VoicedConsonant),
            new PhonemeFilterCriteria(PhoneticAttribute: PhoneticAttributeFilter.VoicelessConsonant),
            new PhonemeFilterCriteria(PhoneticAttribute: PhoneticAttributeFilter.DevoicedOnly),
            new PhonemeFilterCriteria(PhoneticAttribute: PhoneticAttributeFilter.NasalAllophone),
            new PhonemeFilterCriteria(PhoneticAttribute: PhoneticAttributeFilter.VowelOnly),
            new PhonemeFilterCriteria(PhoneticAttribute: PhoneticAttributeFilter.Breath),
            new PhonemeFilterCriteria(FileName: "take2", Consonant: "z", FreeText: "dzu"),
            new PhonemeFilterCriteria(Vowel: "i", NextConsonant: "j || ts", ExactMatch: true)
        };

        foreach (var criteria in criteriaList)
        {
            var prepared = PhonemeSearch.Prepare(criteria);
            var viaPrepared = entries.Where(entry => PhonemeSearch.Matches(entry, prepared)).Select(entry => entry.Id).ToArray();
            Assert.Equal(MatchingIds(entries, criteria), viaPrepared);
        }
    }

    [Fact]
    public void SearchResultsMatchExpectedSets()
    {
        var entries = CreateEntries();
        var ka = entries[0];
        var shi = entries[1];
        var chi = entries[2];
        var dzu = entries[3];
        var di = entries[4];
        var nasal = entries[5];
        var wo = entries[6];
        var breath = entries[7];
        var devoicedK = entries[8];
        var kya = entries[9];

        Assert.Equal([ka.Id, shi.Id, kya.Id], MatchingIds(entries, new PhonemeFilterCriteria(FileName: "take1")));
        Assert.Equal([ka.Id, kya.Id], MatchingIds(entries, new PhonemeFilterCriteria(Vowel: "a", ExactMatch: true)));
        Assert.Equal([ka.Id, shi.Id, chi.Id, devoicedK.Id, kya.Id], MatchingIds(entries, new PhonemeFilterCriteria(Consonant: "t || s || k", ExactMatch: false)));
        Assert.Contains(shi.Id, MatchingIds(entries, new PhonemeFilterCriteria(Consonant: "s", ExactMatch: true)));
        Assert.Contains(chi.Id, MatchingIds(entries, new PhonemeFilterCriteria(Consonant: "t", ExactMatch: true)));
        Assert.Equal([dzu.Id], MatchingIds(entries, new PhonemeFilterCriteria(Consonant: "dz", ExactMatch: true)));
        Assert.Equal([di.Id], MatchingIds(entries, new PhonemeFilterCriteria(Consonant: "dj", ExactMatch: true)));
        Assert.Contains(chi.Id, MatchingIds(entries, new PhonemeFilterCriteria(NextConsonant: "t")));
        Assert.Contains(shi.Id, MatchingIds(entries, new PhonemeFilterCriteria(NextConsonant: "t")));
        Assert.Equal([shi.Id], MatchingIds(entries, new PhonemeFilterCriteria(FreeText: "shi", ExactMatch: true)));
        Assert.Equal([shi.Id], MatchingIds(entries, new PhonemeFilterCriteria(FreeText: "si", ExactMatch: true)));
        Assert.Equal([kya.Id], MatchingIds(entries, new PhonemeFilterCriteria(FreeText: "kya", ExactMatch: true)));
        Assert.Equal([ka.Id], MatchingIds(entries, new PhonemeFilterCriteria(FreeText: "カ", ExactMatch: true)));
        Assert.Equal([ka.Id], MatchingIds(entries, new PhonemeFilterCriteria(FreeText: "clean")));
        Assert.Empty(MatchingIds(entries, new PhonemeFilterCriteria(FreeText: "clean", ExactMatch: true)));
        Assert.Equal([breath.Id], MatchingIds(entries, new PhonemeFilterCriteria(FreeText: "br", ExactMatch: true)));
        Assert.Equal([nasal.Id], MatchingIds(entries, new PhonemeFilterCriteria(PhoneticAttribute: PhoneticAttributeFilter.NasalAllophone)));
        Assert.Equal([breath.Id], MatchingIds(entries, new PhonemeFilterCriteria(PhoneticAttribute: PhoneticAttributeFilter.Breath)));
        Assert.Equal([devoicedK.Id], MatchingIds(entries, new PhonemeFilterCriteria(PhoneticAttribute: PhoneticAttributeFilter.DevoicedOnly)));
        Assert.Contains(wo.Id, MatchingIds(entries, new PhonemeFilterCriteria(PhoneticAttribute: PhoneticAttributeFilter.VoicedConsonant)));
        Assert.Equal("ん[m]", PhonemeSearch.FormatPhoneticBadge(nasal));
        Assert.Equal("母音[o]", PhonemeSearch.FormatPhoneticBadge(wo));
    }

    [Fact]
    public void SearchCacheReflectsEditsWithoutExplicitInvalidation()
    {
        var entry = new PhonemeEntry { Pronunciation = "か", Consonant = "k", Vowel = "a", NextConsonant = "s" };
        Assert.True(PhonemeSearch.Matches(entry, new PhonemeFilterCriteria(Consonant: "k", ExactMatch: true)));
        Assert.False(PhonemeSearch.Matches(entry, new PhonemeFilterCriteria(Consonant: "sh", ExactMatch: true)));

        entry.Pronunciation = "し";
        entry.Consonant = "sh";
        entry.Vowel = "i";
        Assert.False(PhonemeSearch.Matches(entry, new PhonemeFilterCriteria(Consonant: "k", ExactMatch: true)));
        Assert.True(PhonemeSearch.Matches(entry, new PhonemeFilterCriteria(Consonant: "s", ExactMatch: true)));
        Assert.True(PhonemeSearch.Matches(entry, new PhonemeFilterCriteria(FreeText: "shi", ExactMatch: true)));
        Assert.Equal("無声", PhonemeSearch.FormatPhoneticBadge(entry));

        entry.Pronunciation = "ん";
        entry.Consonant = "";
        entry.Vowel = "";
        entry.NextConsonant = "k";
        Assert.Equal("ん[ŋ]", PhonemeSearch.FormatPhoneticBadge(entry));
        entry.NextConsonant = "p";
        Assert.Equal("ん[m]", PhonemeSearch.FormatPhoneticBadge(entry));
    }

    [Fact]
    public void SearchCacheIsNotSerializedToProjectJson()
    {
        var entry = new PhonemeEntry { Pronunciation = "し", Consonant = "sh", Vowel = "i", NextConsonant = "t" };
        Assert.True(PhonemeSearch.Matches(entry, new PhonemeFilterCriteria(FreeText: "shi")));

        var json = JsonSerializer.Serialize(entry, new JsonSerializerOptions { WriteIndented = true });
        Assert.DoesNotContain("NormalizedPronunciation", json);
        Assert.DoesNotContain("RomajiReadings", json);
        Assert.DoesNotContain("ConsonantExpansions", json);
        Assert.DoesNotContain("NasalAllophone", json);
        Assert.DoesNotContain("searchCache", json, StringComparison.OrdinalIgnoreCase);

        var loaded = JsonSerializer.Deserialize<PhonemeEntry>(json);
        Assert.NotNull(loaded);
        Assert.True(PhonemeSearch.Matches(loaded, new PhonemeFilterCriteria(FreeText: "shi", ExactMatch: true)));
    }

    [Fact]
    public void PreparedAudioSourceQueryMatchesLegacySearch()
    {
        var source = new AudioSourceInfo
        {
            FileName = "lead_take1",
            ResolvedPath = @"C:\voice\lead_take1.wav",
            OriginalPath = @"C:\voice\lead_take1.wav",
            SampleRate = 48000,
            Tags = ["clear", "main"],
            StatusMessage = "利用可能"
        };
        var phoneme = new PhonemeEntry { Pronunciation = "か", Consonant = "k", Vowel = "a", Memo = "clean" };
        var queries = new[] { "", "lead", "lead || harmony", "48000 -noisy", "clean -noisy", "chorus -44100", "-lead", "か" };

        foreach (var query in queries)
        {
            var prepared = AudioSourceSearch.PrepareQuery(query);
            var exists = File.Exists(source.ResolvedPath);
            var sourceText = AudioSourceSearch.BuildSourceSearchText(source, exists);
            Assert.Equal(
                AudioSourceSearch.Matches(source, query),
                AudioSourceSearch.Matches(source, null, prepared, exists, sourceText));
            Assert.Equal(
                AudioSourceSearch.Matches(source, phoneme, query),
                AudioSourceSearch.Matches(source, phoneme, prepared, exists, sourceText, AudioSourceSearch.GetPhonemeSearchText(phoneme)));
            Assert.Equal(
                AudioSourceSearch.ContainsPhonemeSearchTerm(phoneme, query),
                AudioSourceSearch.ContainsPhonemeSearchTerm(phoneme, prepared, AudioSourceSearch.GetPhonemeSpecificSearchText(phoneme)));
        }
    }

    [Fact]
    public void TimelineBuildAssignsSameRowPhonemesAsBruteForcePredicate()
    {
        var phonemes = new List<PhonemeEntry>();
        for (var i = 0; i < 40; i++)
        {
            phonemes.Add(new PhonemeEntry
            {
                Pronunciation = "あ",
                StartSeconds = i * 0.7,
                EndSeconds = i * 0.7 + 0.5,
                CueSeconds = i * 0.7 + 0.1
            });
        }

        phonemes.Add(new PhonemeEntry { Pronunciation = "長", StartSeconds = 2.0, EndSeconds = 9.0, CueSeconds = 3.0 });
        phonemes.Add(new PhonemeEntry { Pronunciation = "逆", StartSeconds = 12.0, EndSeconds = 11.0, CueSeconds = 12.0 });

        var metrics = new WaveformTimelineMetrics(RowDurationSeconds: 5.0, OverlapSeconds: 0.5);
        var model = WaveformTimelineLayout.Build(30.0, phonemes, 1200, metrics);
        var sorted = phonemes.OrderBy(entry => entry.StartSeconds).ThenBy(entry => entry.EndSeconds).ThenBy(entry => entry.Id).ToList();

        foreach (var row in model.Rows)
        {
            var expected = sorted
                .Where(entry => Math.Max(entry.EndSeconds, entry.StartSeconds) >= row.ViewStartSeconds
                    && entry.StartSeconds <= row.ViewEndSeconds)
                .Select(entry => entry.Id)
                .ToArray();
            Assert.Equal(expected, row.Bars.Select(bar => bar.Entry.Id).ToArray());
            Assert.All(row.Bars, bar => Assert.False(string.IsNullOrEmpty(bar.LabelText)));
            Assert.False(string.IsNullOrEmpty(row.HeaderText));
        }

        Assert.Equal(model.TotalHeight, WaveformTimelineLayout.EstimateTotalHeight(30.0, phonemes, metrics));

        var (viewportModel, needsScrollBar) = WaveformTimelineLayout.BuildForViewport(30.0, phonemes, 1200, 400, 17, metrics);
        Assert.True(needsScrollBar);
        Assert.Equal(1200 - 17, viewportModel.ViewportWidth);
        Assert.Equal(model.TotalHeight, viewportModel.TotalHeight);
        Assert.Equal(
            model.Rows.Select(row => string.Join(",", row.Bars.Select(bar => bar.Entry.Id))).ToArray(),
            viewportModel.Rows.Select(row => string.Join(",", row.Bars.Select(bar => bar.Entry.Id))).ToArray());

        var (_, noScrollBar) = WaveformTimelineLayout.BuildForViewport(30.0, phonemes, 1200, model.TotalHeight, 17, metrics);
        Assert.False(noScrollBar);
    }
}
