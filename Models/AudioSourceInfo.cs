namespace OtoShelf.Models;

public sealed class AudioSourceInfo
{
    public string OriginalPath { get; set; } = string.Empty;
    public string ResolvedPath { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string Lyrics { get; set; } = string.Empty;
    /// <summary>
    /// 歌詞モーラ位置ごとの目標ピッチ（MIDIノート番号）。添字は歌詞モーラの位置で、
    /// null は未設定。歌詞が変わってモーラ数が変わると長さが調整される。
    /// </summary>
    public List<double?> TargetPitches { get; set; } = [];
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
