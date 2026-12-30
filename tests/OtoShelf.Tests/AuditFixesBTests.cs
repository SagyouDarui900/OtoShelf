using System.Buffers.Binary;
using OtoShelf;
using OtoShelf.Audio;
using OtoShelf.Models;

namespace OtoShelf.Tests;

/// <summary>
/// 監査 47 件（2026-12-30）のうち B グループ（B-1〜B-20）の修正に対する回帰テスト。
/// B-2・B-6・B-10・B-11・B-13・B-14・B-15・B-17・B-18 には決定論的な単体テストを
/// 付けていない（ファイルシステムの競合・非同期イベント・WinForms・文書だけの変更のため）。
/// B-19 のテストは ProjectFileServiceTests.cs、B-20 のテストは EnglishKanaTests.cs にある。
/// </summary>
public sealed class AuditFixesBTests
{
    [Fact]
    public void LoadNormalizesNullPhonemeStringFieldsToEmpty()
    {
        // B-1: JSON の null が非 null 型の string に入ると、候補検索やバー表示で
        // NullReferenceException / ArgumentNullException になる。
        var directory = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), "otoshelf-audit-b1-" + Guid.NewGuid().ToString("N")));
        try
        {
            var path = Path.Combine(directory.FullName, "project.json");
            File.WriteAllText(path,
                "{\"Version\":2,\"Name\":\"test\",\"Lyrics\":\"\",\"Phonemes\":[{\"Pronunciation\":null,\"Vowel\":null,\"Label\":null,\"Consonant\":null,\"NextConsonant\":null,\"PreviousVowel\":null,\"Memo\":null,\"PitchLabel\":null,\"NativePreviousWord\":null,\"NativeNextWord\":null,\"FileName\":null}],\"AudioSources\":[],\"AudioFolders\":[],\"LyricAssignments\":[]}");

            var loaded = ProjectFileStore.Load(path);
            var entry = Assert.Single(loaded.Project.Phonemes);
            Assert.Equal(string.Empty, entry.Pronunciation);
            Assert.Equal(string.Empty, entry.Vowel);
            Assert.Equal(string.Empty, entry.Label);
            Assert.Equal(string.Empty, entry.Consonant);
            Assert.Equal(string.Empty, entry.NextConsonant);
            Assert.Equal(string.Empty, entry.PreviousVowel);
            Assert.Equal(string.Empty, entry.Memo);
            Assert.Equal(string.Empty, entry.PitchLabel);
            Assert.Equal(string.Empty, entry.NativePreviousWord);
            Assert.Equal(string.Empty, entry.NativeNextWord);
            Assert.Equal(string.Empty, entry.FileName);
            Assert.Equal(string.Empty, entry.SourceAudioPath);
            Assert.Equal(string.Empty, entry.ExportedAudioPath);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void ReRecordedFailureSurvivesEviction()
    {
        // B-3: 除去時にキューからも取り除かないと、追い出し時に古いキュー項目が
        // 再登録された生きている記録を誤って消す。
        var cache = new ThumbnailFailureCache();
        var first = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        for (var i = 0; i < ThumbnailFailureCache.Capacity; i++)
            cache.RecordFailure($@"C:\audio\p{i}.wav", first, i, "error");
        Assert.Equal(ThumbnailFailureCache.Capacity, cache.Count);

        var target = @"C:\audio\p0.wav";
        cache.Remove(target);
        Assert.Equal(ThumbnailFailureCache.Capacity - 1, cache.Count);
        cache.RecordFailure(target, first, 0, "error");
        Assert.Equal(ThumbnailFailureCache.Capacity, cache.Count);

        cache.RecordFailure(@"C:\audio\p256.wav", first, 256, "error");
        Assert.True(cache.IsFailureCurrent(target, first, 0));
    }

    [Fact]
    public void ExportRejectsExcessiveChannelCount()
    {
        // B-4: 48kHz・22370ch の不正 WAV では、修正前は checked の
        // OverflowException（または範囲検査の ArgumentOutOfRangeException）に
        // なり、修正後はチャンネル数上限の InvalidDataException になる。
        var directory = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), "otoshelf-audit-b4-" + Guid.NewGuid().ToString("N")));
        try
        {
            var sourcePath = Path.Combine(directory.FullName, "many-channels.wav");
            File.WriteAllBytes(sourcePath, CreateWav16(new short[22370], sampleRate: 48000, channels: 22370));
            var destinationPath = Path.Combine(directory.FullName, "clip.wav");

            var exception = Assert.Throws<InvalidDataException>(() =>
                AudioRangeExporter.Export(sourcePath, destinationPath, 0, 0.5, ClipExportOptions.Legacy));
            Assert.Contains("チャンネル数", exception.Message);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void BuildCapsRowCountForExtremeDuration()
    {
        // B-5: 60 万秒（約 6.9 日）では修正前は 12 万行、修正後は上限 10000 行で止まる。
        var model = WaveformTimelineLayout.Build(600_000.0, [], viewportWidth: 640);

        Assert.Equal(10000, model.Rows.Count);
        Assert.Equal(model.TotalHeight, WaveformTimelineLayout.EstimateTotalHeight(600_000.0, []));
    }

    [Fact]
    public void RelinkToleratesInvalidExistingPath()
    {
        // B-7: プロジェクト JSON 由来の不正パス（NUL 文字を含む）で
        // Path.GetFullPath が例外を投げても、再リンクが止まらない。
        var project = new OnsoProject();
        var source = new AudioSourceInfo
        {
            OriginalPath = "C:\\music\\a.wav\0bad",
            ResolvedPath = "C:\\music\\a.wav\0bad",
            FileName = "a"
        };
        project.AudioSources.Add(source);

        var result = AudioSourceRelinker.Relink(project, source, @"C:\music\b.wav");

        Assert.True(result);
        Assert.Equal(Path.GetFullPath(@"C:\music\b.wav"), source.ResolvedPath);
    }

    [Fact]
    public void ExportToleratesInvalidSourcePath()
    {
        // B-8: 不正パスを含む音源があっても、本家形式への書き出し全体が止まらない。
        var directory = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), "otoshelf-audit-b8-" + Guid.NewGuid().ToString("N")));
        try
        {
            var project = new OnsoProject { Name = "test" };
            project.AudioSources.Add(new AudioSourceInfo
            {
                OriginalPath = "bad\0path.wav",
                ResolvedPath = "bad\0path.wav",
                FileName = "bad"
            });

            var destinationPath = Path.Combine(directory.FullName, "native.json");
            NativeProjectExporter.Export(project, destinationPath);
            Assert.True(File.Exists(destinationPath));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-44100.0)]
    public void ImportIgnoresNonPositiveSamplingRate(double samplingRate)
    {
        // B-9: SamplingRate が 0 以下の場合は無視する（書き出し時は既定値 44100 になる）。
        var directory = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), "otoshelf-audit-b9-" + Guid.NewGuid().ToString("N")));
        try
        {
            var path = Path.Combine(directory.FullName, "native.json");
            File.WriteAllText(path,
                "{\"Version\":\"1.3.1\",\"Name\":\"test\",\"SongData\":[{\"Path\":\"a.wav\",\"PlayTime\":1000,\"SamplingRate\":" + samplingRate.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",\"Lyric\":\"\",\"Children\":[]}]}");

            var imported = NativeProjectImporter.Import(path);
            var source = Assert.Single(imported.AudioSources);
            Assert.Null(source.SampleRate);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void CachedClipRequiresMatchingSignature()
    {
        // B-12: 公開版 TryGetCachedClip も Signature を見る。パラメータ変更後に
        // 無効化が呼ばれていない経路でも、古いクリップを返さない。
        var directory = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), "otoshelf-audit-b12-" + Guid.NewGuid().ToString("N")));
        try
        {
            var sourcePath = Path.Combine(directory.FullName, "source.wav");
            File.WriteAllBytes(sourcePath, CreateWav16(new short[8000], sampleRate: 8000, channels: 1));
            var outputRoot = Path.Combine(directory.FullName, "clips");
            var entryId = Guid.NewGuid();
            var request = new PhonemeClipRequest(sourcePath, 0, 0.5, "a", "あ", "あ", string.Empty);
            var snapshot = new PhonemeClipSnapshot(
                entryId, request, 0, 1.0, outputRoot, null, 0, ClipExportOptions.Legacy, "sig-1", null);

            using var service = new PhonemeClipService();
            var result = service.GenerateSynchronously(snapshot);
            Assert.NotNull(result);
            Assert.NotNull(result.ClipPath);

            Assert.Equal(result.ClipPath, service.TryGetCachedClip(entryId, "sig-1"));
            Assert.Null(service.TryGetCachedClip(entryId, "sig-2"));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void FileNameSanitizerRejectsConInAndConOut()
    {
        // B-16: CONIN$ / CONOUT$ も予約デバイス名として扱う。
        Assert.Equal("CONIN$_", FileNameSanitizer.Sanitize("CONIN$"));
        Assert.Equal("CONOUT$_", FileNameSanitizer.Sanitize("CONOUT$"));
        Assert.Equal("conin$_", FileNameSanitizer.Sanitize("conin$"));
    }

    [Fact]
    public void ClipGeneratorSanitizesConInAndConOutSegments()
    {
        // B-16: 切り出し先のフォルダー名・ファイル名でも CONIN$ / CONOUT$ を避ける。
        var entry = new PhonemeEntry
        {
            FileName = "CONIN$",
            SourceAudioPath = @"C:\music\a.wav",
            Pronunciation = "あ",
            Label = "あ"
        };
        var path = PhonemeClipGenerator.ResolveExpectedClipPath(entry, 0, @"C:\clips");
        Assert.NotNull(path);
        Assert.Contains("CONIN$_", path);

        entry.FileName = "CONOUT$";
        path = PhonemeClipGenerator.ResolveExpectedClipPath(entry, 0, @"C:\clips");
        Assert.NotNull(path);
        Assert.Contains("CONOUT$_", path);
    }

    private static byte[] CreateWav16(short[] interleavedSamples, int sampleRate, int channels)
    {
        var dataLength = interleavedSamples.Length * sizeof(short);
        var bytes = new byte[44 + dataLength];
        var span = bytes.AsSpan();
        "RIFF"u8.CopyTo(span);
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..], (uint)(36 + dataLength));
        "WAVE"u8.CopyTo(span[8..]);
        "fmt "u8.CopyTo(span[12..]);
        BinaryPrimitives.WriteUInt32LittleEndian(span[16..], 16);
        BinaryPrimitives.WriteUInt16LittleEndian(span[20..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(span[22..], (ushort)channels);
        BinaryPrimitives.WriteInt32LittleEndian(span[24..], sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(span[28..], sampleRate * channels * sizeof(short));
        BinaryPrimitives.WriteUInt16LittleEndian(span[32..], (ushort)(channels * sizeof(short)));
        BinaryPrimitives.WriteUInt16LittleEndian(span[34..], 16);
        "data"u8.CopyTo(span[36..]);
        BinaryPrimitives.WriteUInt32LittleEndian(span[40..], (uint)dataLength);
        for (var i = 0; i < interleavedSamples.Length; i++)
            BinaryPrimitives.WriteInt16LittleEndian(span[(44 + i * sizeof(short))..], interleavedSamples[i]);
        return bytes;
    }
}
