namespace OnsoDb.Models;

public sealed class AudioSourceInfo
{
    public string OriginalPath { get; set; } = string.Empty;
    public string ResolvedPath { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string Lyrics { get; set; } = string.Empty;
    public double? DurationSeconds { get; set; }
    public double? SampleRate { get; set; }
    public int? BitsPerSample { get; set; }
    public int? Channels { get; set; }
    public bool? IsSupported { get; set; }
    public bool IsBookmarked { get; set; }
    public List<string> Tags { get; set; } = [];
    public string Memo { get; set; } = string.Empty;
    public string? StatusMessage { get; set; }
}
