using OtoShelf;
using OtoShelf.Models;

namespace OtoShelf.Tests;

/// <summary>
/// MainForm から分離した純粋関数（項目4-2 第5段階）のテスト。
/// 期待値は分離前の実装の意味論からの手計算に基づく。
/// </summary>
[Collection("UI")]
public sealed class MainFormExtractionTests
{
    [Fact]
    public void SanitizeReplacesInvalidCharactersAndFallsBack()
    {
        // 通常の名前はそのまま返る。前後の空白は取り除かれる。
        Assert.Equal("character", FileNameSanitizer.Sanitize("character"));
        Assert.Equal("a b", FileNameSanitizer.Sanitize("  a b  "));
        // 使えない文字は '_' へ置換される（Windows の無効文字集合による）。
        var invalid = Path.GetInvalidFileNameChars();
        foreach (var character in invalid)
            Assert.Equal("a_b", FileNameSanitizer.Sanitize($"a{character}b"));
        // 空・空白だけの場合は既定名になる。
        Assert.Equal("phoneme", FileNameSanitizer.Sanitize(string.Empty));
        Assert.Equal("phoneme", FileNameSanitizer.Sanitize("   "));
    }

    [Fact]
    public void ClampToWorkingAreaKeepsBoundsInsideArea()
    {
        var area = new Rectangle(0, 0, 1920, 1040);
        // 領域内の矩形はそのまま返る。
        Assert.Equal(new Rectangle(100, 50, 800, 600), WindowBounds.ClampToWorkingArea(new Rectangle(100, 50, 800, 600), area));
        // 左上へはみ出す場合は左上へ寄せられる。
        Assert.Equal(new Rectangle(0, 0, 800, 600), WindowBounds.ClampToWorkingArea(new Rectangle(-200, -100, 800, 600), area));
        // 右下へはみ出す場合は、幅と高さを保って領域内へ寄せられる（1920-800=1120、1040-600=440）。
        Assert.Equal(new Rectangle(1120, 440, 800, 600), WindowBounds.ClampToWorkingArea(new Rectangle(1500, 800, 800, 600), area));
        // 領域より大きい場合は領域の大きさへ縮められる。
        Assert.Equal(new Rectangle(0, 0, 1920, 1040), WindowBounds.ClampToWorkingArea(new Rectangle(10, 10, 3000, 2000), area));
        // 作業領域の原点が0でない場合も、その範囲へ寄せられる。
        var offsetArea = new Rectangle(1920, 0, 1920, 1040);
        Assert.Equal(new Rectangle(1920, 0, 800, 600), WindowBounds.ClampToWorkingArea(new Rectangle(0, -50, 800, 600), offsetArea));
    }

    [Fact]
    public void CloningCopiesAllFieldsWithoutSharingInstances()
    {
        var id = Guid.NewGuid();
        var original = new PhonemeEntry
        {
            Id = id,
            Label = "あ",
            FileName = "a",
            SourceAudioPath = @"C:\music\a.wav",
            ExportedAudioPath = @"C:\out\a.wav",
            Pronunciation = "あ",
            Consonant = string.Empty,
            Vowel = "a",
            UseCount = 3,
            IsFavorite = true,
            Memo = "memo",
            Kind = VoiceUnitKind.CV,
            PreviousVowel = "i",
            NextConsonant = "k",
            IsBreath = true,
            StartSeconds = 0.1,
            CueSeconds = 0.2,
            EndSeconds = 0.5,
            PitchHz = 440.0,
            PitchMidi = 69.0,
            PitchSortValue = 69.0,
            PitchLabel = "A4",
            NativeMidicent = 6900,
            NativePreviousWord = "prev",
            NativeNextWord = "next",
            LyricPosition = 2
        };
        var assignment = new LyricAssignment { PhonemeEntryId = id, Position = 2, AudioSourcePath = @"C:\music\a.wav" };

        var clonedPhonemes = EditorStateCloning.ClonePhonemes([original]);
        var clonedAssignments = EditorStateCloning.CloneLyricAssignments([assignment]);

        var clone = Assert.Single(clonedPhonemes);
        Assert.NotSame(original, clone);
        Assert.Equal(original.Id, clone.Id);
        Assert.Equal(original.Label, clone.Label);
        Assert.Equal(original.SourceAudioPath, clone.SourceAudioPath);
        Assert.Equal(original.ExportedAudioPath, clone.ExportedAudioPath);
        Assert.Equal(original.UseCount, clone.UseCount);
        Assert.Equal(original.IsFavorite, clone.IsFavorite);
        Assert.Equal(original.Kind, clone.Kind);
        Assert.Equal(original.StartSeconds, clone.StartSeconds);
        Assert.Equal(original.CueSeconds, clone.CueSeconds);
        Assert.Equal(original.EndSeconds, clone.EndSeconds);
        Assert.Equal(original.PitchHz, clone.PitchHz);
        Assert.Equal(original.NativeMidicent, clone.NativeMidicent);
        Assert.Equal(original.LyricPosition, clone.LyricPosition);

        // 複製側の変更は元へ影響しない。
        clone.Label = "い";
        clone.UseCount = 99;
        Assert.Equal("あ", original.Label);
        Assert.Equal(3, original.UseCount);

        var clonedAssignment = Assert.Single(clonedAssignments);
        Assert.NotSame(assignment, clonedAssignment);
        Assert.Equal(assignment.PhonemeEntryId, clonedAssignment.PhonemeEntryId);
        Assert.Equal(assignment.Position, clonedAssignment.Position);
        Assert.Equal(assignment.AudioSourcePath, clonedAssignment.AudioSourcePath);
    }

    [Fact]
    public void NavWaveImageFactoryCreatesImageMatchingLayout()
    {
        RunSta(() =>
        {
            var layout = MainNavigationLayout.ComputeNavWaveImageLayout(
                UiTheme.BaseFontSize,
                NavWaveImageFactory.MeasureTextHeight());
            using var enabled = NavWaveImageFactory.Create(enabled: true);
            using var disabled = NavWaveImageFactory.Create(enabled: false);
            Assert.Equal(layout.Width, enabled.Width);
            Assert.Equal(layout.Height, enabled.Height);
            Assert.Equal(layout.Width, disabled.Width);
            Assert.Equal(layout.Height, disabled.Height);
            Assert.True(layout.Height > layout.TextTop);
        });
    }

    private static void RunSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "The STA test thread did not finish within 30 seconds.");
        Assert.Null(failure);
    }
}
