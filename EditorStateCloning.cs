using OtoShelf.Models;

namespace OtoShelf;

/// <summary>
/// Undo/Redo 用の編集状態の複製。MainForm から分離した純粋関数群。
/// </summary>
internal static class EditorStateCloning
{
public static List<PhonemeEntry> ClonePhonemes(IEnumerable<PhonemeEntry> source) => source.Select(e => new PhonemeEntry
{
    Id = e.Id,
    Label = e.Label,
    FileName = e.FileName,
    SourceAudioPath = e.SourceAudioPath,
    ExportedAudioPath = e.ExportedAudioPath,
    Pronunciation = e.Pronunciation,
    Consonant = e.Consonant,
    Vowel = e.Vowel,
    UseCount = e.UseCount,
    IsFavorite = e.IsFavorite,
    Memo = e.Memo,
    Kind = e.Kind,
    PreviousVowel = e.PreviousVowel,
    NextConsonant = e.NextConsonant,
    IsBreath = e.IsBreath,
    StartSeconds = e.StartSeconds,
    CueSeconds = e.CueSeconds,
    EndSeconds = e.EndSeconds,
    PitchHz = e.PitchHz,
    PitchMidi = e.PitchMidi,
    PitchSortValue = e.PitchSortValue,
    PitchLabel = e.PitchLabel,
    NativeMidicent = e.NativeMidicent,
    NativePreviousWord = e.NativePreviousWord,
    NativeNextWord = e.NativeNextWord,
    LyricPosition = e.LyricPosition
}).ToList();

public static List<LyricAssignment> CloneLyricAssignments(IEnumerable<LyricAssignment> source) =>
    source.Select(assignment => new LyricAssignment
    {
        PhonemeEntryId = assignment.PhonemeEntryId,
        Position = assignment.Position,
        AudioSourcePath = assignment.AudioSourcePath
    }).ToList();
}
