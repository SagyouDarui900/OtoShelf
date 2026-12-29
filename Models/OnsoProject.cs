namespace OtoShelf.Models;

public sealed class OnsoProject
{
    public int Version { get; set; } = 2;
    public string Name { get; set; } = string.Empty;
    public string? NativeFormatVersion { get; set; }
    public string? NativeSourceJsonPath { get; set; }
    public string? AudioFilePath { get; set; }
    /// <summary>ナビゲーション左上に表示するキャラクター/プロジェクトのアイコン画像パス（PNG/JPG/WebP等）。</summary>
    public string? IconImagePath { get; set; }
    /// <summary>ナビゲーション左上に表示するアイコン画像（最大128×128pxのPNGをBase64化したもの）。設定されている場合は IconImagePath より優先する。プロジェクトJSON単体で完結させるための埋め込み形式。</summary>
    public string? IconImageBase64 { get; set; }
    public string Lyrics { get; set; } = string.Empty;
    /// <summary>プロジェクト側歌詞に対するモーラ位置ごとの目標ピッチ（MIDIノート番号、null は未設定）。</summary>
    public List<double?> TargetPitches { get; set; } = [];
    /// <summary>英単語の読み上書き（小文字化した単語→カタカナ読み）。音素DB形式JSONへは書き出さない。</summary>
    public Dictionary<string, string> EnglishReadingOverrides { get; set; } = new(StringComparer.Ordinal);
    public List<PhonemeEntry> Phonemes { get; set; } = [];
    public List<AudioSourceInfo> AudioSources { get; set; } = [];
    public List<string> AudioFolders { get; set; } = [];
    public List<LyricAssignment> LyricAssignments { get; set; } = [];
}


