namespace OnsoDb.Models;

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
}


