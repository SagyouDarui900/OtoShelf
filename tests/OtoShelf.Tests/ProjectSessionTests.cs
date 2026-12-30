using OtoShelf;
using OtoShelf.Models;

namespace OtoShelf.Tests;

/// <summary>
/// ProjectSession の未発見時フォールバック（A-4）と
/// AudioPaths.IsWithinFolder の不正パス耐性（A-3）のテスト。
/// </summary>
public sealed class ProjectSessionTests
{
    [Fact]
    public void GetPhonemeSequenceIndexReturnsIndexForKnownPhoneme()
    {
        var session = new ProjectSession();
        var first = new PhonemeEntry { Pronunciation = "あ" };
        var second = new PhonemeEntry { Pronunciation = "い" };
        session.Project.Phonemes.Add(first);
        session.Project.Phonemes.Add(second);
        session.RebuildPhonemeIndexMap();

        Assert.Equal(0, session.GetPhonemeSequenceIndex(first));
        Assert.Equal(1, session.GetPhonemeSequenceIndex(second));
    }

    [Fact]
    public void GetPhonemeSequenceIndexReturnsMinusOneForUnknownPhoneme()
    {
        var session = new ProjectSession();
        var first = new PhonemeEntry { Pronunciation = "あ" };
        session.Project.Phonemes.Add(first);
        session.RebuildPhonemeIndexMap();

        // 一覧に存在しない音素は、先頭音素と同じ 0 ではなく -1 を返す。
        Assert.Equal(-1, session.GetPhonemeSequenceIndex(new PhonemeEntry { Pronunciation = "う" }));
    }

    [Fact]
    public void IsWithinFolderReturnsFalseForPathWithNulCharacter()
    {
        Assert.False(AudioPaths.IsWithinFolder("C:\\proj\\audio\\a.wav\0", "C:\\proj"));
        Assert.False(AudioPaths.IsWithinFolder("C:\\proj\\audio\\a.wav", "C:\\proj\0"));
    }

    [Fact]
    public void IsWithinFolderStillMatchesValidPaths()
    {
        Assert.True(AudioPaths.IsWithinFolder("C:\\proj\\audio\\a.wav", "C:\\proj"));
        Assert.True(AudioPaths.IsWithinFolder("C:\\proj", "C:\\proj"));
        Assert.False(AudioPaths.IsWithinFolder("C:\\other\\a.wav", "C:\\proj"));
    }

    [Fact]
    public void FlushAutoSaveDoesNotMutateLiveModelVersionAndName()
    {
        var directory = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), $"otoshelf-autosave-{Guid.NewGuid():N}"));
        try
        {
            var path = Path.Combine(directory.FullName, "my-project.json");
            var session = new ProjectSession
            {
                Settings = new AppSettings { AutoSaveProject = true },
                ProjectPath = path
            };
            session.Project.Version = 1;
            session.Project.Name = string.Empty;

            session.IsDirty = true;
            Assert.True(session.FlushAutoSave());
            Assert.True(File.Exists(path));

            // 自動保存でライブモデルの Version / Name が書き換わらないこと（B S-1）。
            Assert.Equal(1, session.Project.Version);
            Assert.Equal(string.Empty, session.Project.Name);

            // 保存 JSON には保存用の値（Version 2、ファイル名由来の名前）が入る。
            var loaded = ProjectFileStore.Load(path);
            Assert.Equal(2, loaded.Project.Version);
            Assert.Equal("my-project", loaded.Project.Name);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
