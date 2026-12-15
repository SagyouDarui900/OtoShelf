using OtoShelf.Audio;
using OtoShelf.Models;

namespace OtoShelf.Tests;

public sealed class ReferenceDocEnhancementsTests
{
    [Fact]
    public void ExpandsHepburnAndAffricateConsonantVariantsInSearchAndNextConsonant()
    {
        var chi = new PhonemeEntry { Pronunciation = "ち", Consonant = "ch", Vowel = "i", NextConsonant = "ts" };
        var tsu = new PhonemeEntry { Pronunciation = "つ", Consonant = "ts", Vowel = "u", NextConsonant = "ch" };
        var dzu = new PhonemeEntry { Pronunciation = "づ", Consonant = "z", Vowel = "u", NextConsonant = "z" };
        var di = new PhonemeEntry { Pronunciation = "ぢ", Consonant = "j", Vowel = "i", NextConsonant = "j" };

        Assert.True(PhonemeSearch.Matches(chi, new PhonemeFilterCriteria(NextConsonant: "t")));
        Assert.True(PhonemeSearch.Matches(tsu, new PhonemeFilterCriteria(NextConsonant: "ch")));
        Assert.True(PhonemeSearch.Matches(dzu, new PhonemeFilterCriteria(Consonant: "dz")));
        Assert.True(PhonemeSearch.Matches(dzu, new PhonemeFilterCriteria(NextConsonant: "dz")));
        Assert.True(PhonemeSearch.Matches(di, new PhonemeFilterCriteria(Consonant: "dj")));

        Assert.Contains("o", JapaneseMoraParser.GetRomajiReadings("を"));
        Assert.Contains("dzu", JapaneseMoraParser.GetRomajiReadings("づ"));
        Assert.Contains("di", JapaneseMoraParser.GetRomajiReadings("ぢ"));
    }

    [Fact]
    public void CandidateFinderMatchesNasalAllophonesAndPhoneticallyEquivalentKana()
    {
        var sanpoContext = JapaneseMoraParser.CreateContexts(JapaneseMoraParser.Parse("さんぽ"))[1];
        var nasalBeforeM = new PhonemeEntry { Pronunciation = "ん", Kind = VoiceUnitKind.Other, NextConsonant = "m" };
        var nasalBeforeK = new PhonemeEntry { Pronunciation = "ん", Kind = VoiceUnitKind.Other, NextConsonant = "k" };

        var nasalCandidates = PhonemeCandidateFinder.Find([nasalBeforeK, nasalBeforeM], sanpoContext);
        Assert.Same(nasalBeforeM, nasalCandidates[0].Entry);
        Assert.Contains("[m]", nasalCandidates[0].Reason);

        var woContext = JapaneseMoraParser.CreateContexts(JapaneseMoraParser.Parse("を"))[0];
        var oEntry = new PhonemeEntry { Pronunciation = "お", Kind = VoiceUnitKind.V };
        var woCandidates = PhonemeCandidateFinder.Find([oEntry], woContext);
        Assert.Single(woCandidates);
        Assert.Contains("発音近似", woCandidates[0].Reason);

        var devoicedContext = new MoraContext(0, new MoraUnit("k", "k", string.Empty), string.Empty, string.Empty);
        var devoicedEntry = new PhonemeEntry { Pronunciation = "k", Consonant = "k", Vowel = string.Empty, Kind = VoiceUnitKind.Other };
        var devoicedMatches = PhonemeCandidateFinder.Find([devoicedEntry], devoicedContext);
        Assert.Single(devoicedMatches);
    }

    [Fact]
    public void CharacterAnalyticsComputesPitchKdeAndBpmDurationCoverage()
    {
        var entries = new[]
        {
            new PhonemeEntry { Pronunciation = "あ", Vowel = "a", IsFavorite = true, NativeMidicent = 6000, StartSeconds = 0.0, EndSeconds = 0.15 },  // 150ms, C4
            new PhonemeEntry { Pronunciation = "あ", Vowel = "a", IsFavorite = true, PitchMidi = 62, StartSeconds = 0.0, EndSeconds = 0.30 },       // 300ms, D4 (6200)
            new PhonemeEntry { Pronunciation = "い", Vowel = "i", IsFavorite = false, PitchHz = 440.0, StartSeconds = 0.0, EndSeconds = 0.60 },     // 600ms, A4 (6900)
            new PhonemeEntry { Pronunciation = "う", Vowel = "u", IsFavorite = true, PitchMidi = 64, StartSeconds = 0.0, EndSeconds = 1.00 }        // 1000ms, E4 (6400)
        };

        var allResult = CharacterAnalytics.Analyze(entries, new CharacterAnalyticsFilter(
            FavoritesOnly: false,
            VowelFilter: "",
            MaxDurationMs: 800.0,
            PitchBinCount: 12,
            DurationBinCount: 8,
            TargetBpm: 120.0));

        Assert.Equal(4, allResult.FilteredEntriesCount);
        Assert.Equal(4, allResult.Pitch.AnalyzedCount);
        Assert.Equal(6000, allResult.Pitch.MinMidicent);
        Assert.Equal(6900, allResult.Pitch.MaxMidicent);
        Assert.NotEmpty(allResult.Pitch.KdeCurve);
        Assert.Equal(1, allResult.Duration.AboveDisplayMaxCount); // 1000ms > 800ms
        Assert.Equal(4, allResult.Duration.AnalyzedCount);

        var quarterNote = Assert.Single(allResult.Duration.BpmCoverages, row => row.NoteName == "4分音符");
        Assert.Equal(500.0, quarterNote.RequiredMs, precision: 3);
        Assert.Equal(2, quarterNote.CoveredCount); // 600ms, 1000ms

        var favVowelA = CharacterAnalytics.Analyze(entries, new CharacterAnalyticsFilter(
            FavoritesOnly: true,
            VowelFilter: "a"));
        Assert.Equal(2, favVowelA.FilteredEntriesCount);
        Assert.Equal(6000, favVowelA.Pitch.MinMidicent);
        Assert.Equal(6200, favVowelA.Pitch.MaxMidicent);
    }

    [Fact]
    public void AudioSourceSearchSupportsOrAndExclusionQueries()
    {
        var lead = new AudioSourceInfo
        {
            FileName = "lead_take1",
            ResolvedPath = @"C:\voice\lead_take1.wav",
            SampleRate = 48000,
            Tags = ["clear", "main"]
        };
        var chorus = new AudioSourceInfo
        {
            FileName = "chorus_take2",
            ResolvedPath = @"C:\voice\chorus_take2.wav",
            SampleRate = 44100,
            Tags = ["noisy"]
        };
        var phoneme = new PhonemeEntry { Pronunciation = "か", Memo = "clean" };

        Assert.True(AudioSourceSearch.Matches(lead, "lead || harmony"));
        Assert.True(AudioSourceSearch.Matches(chorus, "lead || chorus"));
        Assert.False(AudioSourceSearch.Matches(chorus, "chorus -44100"));
        Assert.True(AudioSourceSearch.Matches(lead, "48000 -noisy"));
        Assert.True(AudioSourceSearch.Matches(lead, phoneme, "clean -noisy"));
        Assert.False(AudioSourceSearch.ContainsPhonemeSearchTerm(phoneme, "-clean"));
    }

    [Fact]
    public void SavesAndLoadsAudioListPlaybackSettingsInAppSettings()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"otoshelf-playback-settings-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "settings.json");
        try
        {
            var settings = new AppSettings
            {
                AutoPlayAudioListOnSelect = true,
                LoopAudioListPlayback = true,
                ContinuousAudioListPlayback = true
            };
            AppSettingsStore.Save(settings, path);
            var loaded = AppSettingsStore.Load(path);

            Assert.True(loaded.AutoPlayAudioListOnSelect);
            Assert.True(loaded.LoopAudioListPlayback);
            Assert.True(loaded.ContinuousAudioListPlayback);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void FormatsPhoneticBadgesAndFiltersByPhoneticAttribute()
    {
        var voiced = new PhonemeEntry { Pronunciation = "だ", Consonant = "d", Vowel = "a" };
        var voiceless = new PhonemeEntry { Pronunciation = "か", Consonant = "k", Vowel = "a" };
        var devoiced = new PhonemeEntry { Pronunciation = "k", Consonant = "k", Vowel = string.Empty };
        var nasalM = new PhonemeEntry { Pronunciation = "ん", NextConsonant = "p" };
        var vowelO = new PhonemeEntry { Pronunciation = "を", Consonant = "w", Vowel = "o" };
        var breath = new PhonemeEntry { Pronunciation = "息", IsBreath = true };

        Assert.Equal("有声", PhonemeSearch.FormatPhoneticBadge(voiced));
        Assert.Equal("無声", PhonemeSearch.FormatPhoneticBadge(voiceless));
        Assert.Equal("無声化", PhonemeSearch.FormatPhoneticBadge(devoiced));
        Assert.Equal("ん[m]", PhonemeSearch.FormatPhoneticBadge(nasalM));
        Assert.Equal("母音[o]", PhonemeSearch.FormatPhoneticBadge(vowelO));
        Assert.Equal("息", PhonemeSearch.FormatPhoneticBadge(breath));

        var all = new[] { voiced, voiceless, devoiced, nasalM, vowelO, breath };
        Assert.Equal([voiced, vowelO], all.Where(e => PhonemeSearch.Matches(e, new PhonemeFilterCriteria(PhoneticAttribute: PhoneticAttributeFilter.VoicedConsonant))));
        Assert.Equal([devoiced], all.Where(e => PhonemeSearch.Matches(e, new PhonemeFilterCriteria(PhoneticAttribute: PhoneticAttributeFilter.DevoicedOnly))));
        Assert.Equal([nasalM], all.Where(e => PhonemeSearch.Matches(e, new PhonemeFilterCriteria(PhoneticAttribute: PhoneticAttributeFilter.NasalAllophone))));
        Assert.Equal([breath], all.Where(e => PhonemeSearch.Matches(e, new PhonemeFilterCriteria(PhoneticAttribute: PhoneticAttributeFilter.Breath))));
    }

    [Fact]
    public void CleansUpStaleManagedClipsWithoutTouchingActiveOrExternalFiles()
    {
        var root = Path.Combine(Path.GetTempPath(), $"otoshelf-cleanup-{Guid.NewGuid():N}");
        var wavesDir = Path.Combine(root, "waves");
        var projectDir = Path.Combine(wavesDir, "chiyoko", "take1");
        var siblingDir = Path.Combine(wavesDir, "other-chara", "take1");
        var externalFile = Path.Combine(root, "external_export.wav");
        Directory.CreateDirectory(projectDir);
        Directory.CreateDirectory(siblingDir);

        try
        {
            var activeClip = Path.Combine(projectDir, "あ_C4_0.wav");
            var staleClip = Path.Combine(projectDir, "あ_C4_stale.wav");
            var siblingClip = Path.Combine(siblingDir, "か_D4_0.wav");
            File.WriteAllBytes(activeClip, [1, 2, 3]);
            File.WriteAllBytes(staleClip, [4, 5, 6]);
            File.WriteAllBytes(siblingClip, [7, 8, 9]);
            File.WriteAllBytes(externalFile, [10, 11, 12]);

            var entries = new[]
            {
                new PhonemeEntry
                {
                    FileName = "take1",
                    SourceAudioPath = externalFile,
                    ExportedAudioPath = activeClip,
                    Pronunciation = "あ",
                    PitchMidi = 60
                }
            };

            Assert.False(PhonemeClipGenerator.DeleteClipIfManaged(externalFile, wavesDir));
            Assert.True(File.Exists(externalFile));

            var deleted = PhonemeClipGenerator.CleanupStaleProjectClips(wavesDir, "chiyoko", entries, [externalFile]);
            Assert.Equal(1, deleted);
            Assert.True(File.Exists(activeClip));
            Assert.False(File.Exists(staleClip));
            Assert.True(File.Exists(siblingClip));
            Assert.True(File.Exists(externalFile));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
