namespace OnsoDb.Models;

public sealed class OnsoProject
{
    public int Version { get; set; } = 2;
    public string Name { get; set; } = string.Empty;
    public string? NativeFormatVersion { get; set; }
    public string? NativeSourceJsonPath { get; set; }
    public string? AudioFilePath { get; set; }
    public string Lyrics { get; set; } = string.Empty;
    public List<PhonemeEntry> Phonemes { get; set; } = [];
    public List<AudioSourceInfo> AudioSources { get; set; } = [];
    public List<string> AudioFolders { get; set; } = [];
    public List<LyricAssignment> LyricAssignments { get; set; } = [];
}


