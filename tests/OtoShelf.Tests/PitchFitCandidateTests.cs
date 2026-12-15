using System.Text.Json;
using OtoShelf;
using OtoShelf.Audio;
using OtoShelf.Models;

namespace OtoShelf.Tests;

/// <summary>
/// 候補推薦へのピッチ適合（目標ピッチ）のテスト。
/// 基礎点は「か」CV・文脈なしで 発音一致60 + CV一致40 = 100。
/// ピッチ加点はセント差の絶対値で 25以内+50、50以内+46、100以内+40、
/// 150以内+34、200以内+28、300以内+18、400以内+10、500以内+4、500超+0。
/// 期待値はすべて手計算である。
/// </summary>
public sealed class PitchFitCandidateTests
{
    private static PhonemeEntry KaEntry(double? pitchMidi) => new()
    {
        Pronunciation = "か",
        Kind = VoiceUnitKind.CV,
        PitchMidi = pitchMidi
    };

    private static MoraContext KaContext(double? targetPitchMidi = null) =>
        new(0, new MoraUnit("か", "k", "a"), "", "", targetPitchMidi);

    [Fact]
    public void WithoutTargetPitchScoresMatchLegacyScoring()
    {
        var withPitch = KaEntry(69);
        var withoutPitch = KaEntry(null);
        var farPitch = KaEntry(40);

        var candidates = PhonemeCandidateFinder.Find([withPitch, withoutPitch, farPitch], KaContext());

        // 目標ピッチ未設定では音素のピッチによらず従来どおり100点で、理由文にもピッチは出ない。
        Assert.Equal([100, 100, 100], candidates.Select(c => c.Score).ToArray());
        Assert.All(candidates, c => Assert.Equal("発音一致・CV一致", c.Reason));
    }

    [Fact]
    public void CloserPitchRanksHigherWhenPronunciationTies()
    {
        var none = KaEntry(null);
        var far = KaEntry(76);   // +700セント → +0 → 100
        var mid = KaEntry(72);   // +300セント → +18 → 118
        var near = KaEntry(69.1); // +10セント → +50 → 150

        var candidates = PhonemeCandidateFinder.Find([none, far, mid, near], KaContext(69));

        // 100点同士は使用回数・長さも同点のため入力順（none → far）を保つ。
        Assert.Equal([near.Id, mid.Id, none.Id, far.Id], candidates.Select(c => c.Entry.Id).ToArray());
        Assert.Equal([150, 118, 100, 100], candidates.Select(c => c.Score).ToArray());
        Assert.Contains("ピッチ差+10セント", candidates[0].Reason);
        Assert.Contains("ピッチ差+300セント", candidates[1].Reason);
        Assert.Contains("ピッチ差+700セント", candidates[3].Reason);
    }

    [Theory]
    [InlineData(69.25, 50)]   // +25セント
    [InlineData(69.26, 46)]   // +26セント
    [InlineData(69.5, 46)]    // +50セント
    [InlineData(69.51, 40)]   // +51セント
    [InlineData(70.0, 40)]    // +100セント
    [InlineData(70.01, 34)]   // +101セント
    [InlineData(70.5, 34)]    // +150セント
    [InlineData(70.51, 28)]   // +151セント
    [InlineData(71.0, 28)]    // +200セント
    [InlineData(71.01, 18)]   // +201セント
    [InlineData(72.0, 18)]    // +300セント
    [InlineData(72.01, 10)]   // +301セント
    [InlineData(73.0, 10)]    // +400セント
    [InlineData(73.01, 4)]    // +401セント
    [InlineData(74.0, 4)]     // +500セント
    [InlineData(74.01, 0)]    // +501セント
    [InlineData(68.75, 50)]   // -25セント
    [InlineData(67.0, 28)]    // -200セント
    public void PitchFitTiersFollowCentBoundaries(double entryPitch, int expectedBonus)
    {
        var candidates = PhonemeCandidateFinder.Find([KaEntry(entryPitch)], KaContext(69));

        Assert.Single(candidates);
        Assert.Equal(100 + expectedBonus, candidates[0].Score);
    }

    [Fact]
    public void NegativeCentDifferenceIsShownWithMinusSign()
    {
        var candidates = PhonemeCandidateFinder.Find([KaEntry(68.75)], KaContext(69));

        Assert.Single(candidates);
        Assert.Contains("ピッチ差-25セント", candidates[0].Reason);
    }

    [Fact]
    public void UnestimatedPitchGetsNoBonusAndIsReported()
    {
        var missing = KaEntry(null);
        var notANumber = KaEntry(double.NaN);

        var candidates = PhonemeCandidateFinder.Find([missing, notANumber], KaContext(69));

        Assert.Equal([100, 100], candidates.Select(c => c.Score).ToArray());
        Assert.All(candidates, c => Assert.Contains("ピッチ未推定", c.Reason));
    }

    [Fact]
    public void BreathCandidatesIgnoreTargetPitch()
    {
        var context = new MoraContext(0, new MoraUnit("息", "", "", true), "", "", 69);
        var breath = new PhonemeEntry { Pronunciation = "か", IsBreath = true, PitchMidi = 50 };

        var candidates = PhonemeCandidateFinder.Find([breath], context);

        Assert.Single(candidates);
        Assert.Equal(100, candidates[0].Score);
        Assert.Equal("ブレス", candidates[0].Reason);
    }

    [Fact]
    public void TargetPitchesSurviveProjectSaveAndLoad()
    {
        var directory = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), $"otoshelf-pitchfit-{Guid.NewGuid():N}"));
        try
        {
            var path = Path.Combine(directory.FullName, "project.json");
            var project = new OnsoProject
            {
                Name = "ピッチ適合テスト",
                Lyrics = "かきく",
                TargetPitches = [65, null, 72.5],
                AudioSources =
                [
                    new AudioSourceInfo
                    {
                        OriginalPath = "a.wav",
                        ResolvedPath = "a.wav",
                        FileName = "a.wav",
                        Lyrics = "かきく",
                        TargetPitches = [69, null, 72.5]
                    }
                ]
            };
            ProjectFileStore.Save(path, JsonSerializer.Serialize(project));

            var loaded = ProjectFileStore.Load(path).Project;

            Assert.Equal([65.0, null, 72.5], loaded.TargetPitches);
            Assert.Equal([69.0, null, 72.5], loaded.AudioSources[0].TargetPitches);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void LegacyProjectJsonWithoutTargetPitchesLoadsAsEmpty()
    {
        var directory = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), $"otoshelf-pitchfit-{Guid.NewGuid():N}"));
        try
        {
            var path = Path.Combine(directory.FullName, "project.json");
            ProjectFileStore.Save(path, """
                {"Version":2,"Name":"旧形式","Lyrics":"かき","Phonemes":[],
                 "AudioSources":[{"OriginalPath":"a.wav","ResolvedPath":"a.wav","FileName":"a.wav","Lyrics":"かき"}],
                 "AudioFolders":[],"LyricAssignments":[]}
                """);

            var loaded = ProjectFileStore.Load(path).Project;

            Assert.NotNull(loaded.TargetPitches);
            Assert.Empty(loaded.TargetPitches);
            Assert.NotNull(loaded.AudioSources[0].TargetPitches);
            Assert.Empty(loaded.AudioSources[0].TargetPitches);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void SessionStoresTargetPitchPerMoraAndTrimsOnLyricsChange()
    {
        var directory = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), $"otoshelf-pitchfit-{Guid.NewGuid():N}"));
        try
        {
            var sourcePath = Path.Combine(directory.FullName, "a.wav");
            var source = new AudioSourceInfo
            {
                OriginalPath = sourcePath,
                ResolvedPath = sourcePath,
                FileName = "a.wav",
                Lyrics = "かきく"
            };
            var session = new ProjectSession();
            session.Project.AudioSources.Add(source);
            session.SetActiveLyricSequence(sourcePath);
            Assert.Equal(3, session.LyricUnits.Count);

            session.SetTargetPitch(1, 69);
            Assert.Equal([null, 69.0, null], source.TargetPitches);
            Assert.Equal(69.0, session.GetTargetPitch(1));
            Assert.Null(session.GetTargetPitch(0));
            Assert.True(session.IsDirty);

            // 範囲外の設定は何もしない。
            session.IsDirty = false;
            session.SetTargetPitch(99, 60);
            Assert.False(session.IsDirty);
            Assert.Null(session.GetTargetPitch(99));

            // 解除できる。
            session.SetTargetPitch(1, null);
            Assert.Null(session.GetTargetPitch(1));

            // 歌詞が短くなると目標ピッチも切り詰められる。
            session.SetTargetPitch(2, 72);
            session.SaveCurrentLyrics("かき");
            Assert.Equal(2, session.LyricUnits.Count);
            Assert.Equal([null, null], source.TargetPitches);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
