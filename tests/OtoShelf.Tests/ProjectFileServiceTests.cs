using OtoShelf;
using OtoShelf.Models;

namespace OtoShelf.Tests;

/// <summary>
/// ProjectFileService（項目4-2 第5段階）のテスト。
/// 手計算の根拠: 保存ではバージョンが2になり、名前が空の場合は
/// ファイル名（拡張子なし）が名前になる。書き出したJSONは
/// ProjectFileStore.Load で読み戻せる。
/// </summary>
public sealed class ProjectFileServiceTests
{
    [Fact]
    public void NativeSourceOverwriteIsDetectedCaseInsensitively()
    {
        var project = new OnsoProject { NativeSourceJsonPath = @"C:\data\native.json" };
        Assert.True(ProjectFileService.IsNativeSourceOverwrite(project, @"C:\data\native.json"));
        Assert.True(ProjectFileService.IsNativeSourceOverwrite(project, @"c:\DATA\NATIVE.JSON"));
        Assert.False(ProjectFileService.IsNativeSourceOverwrite(project, @"C:\data\other.json"));

        var noNative = new OnsoProject { NativeSourceJsonPath = null };
        Assert.False(ProjectFileService.IsNativeSourceOverwrite(noNative, @"C:\data\native.json"));
        var blankNative = new OnsoProject { NativeSourceJsonPath = "  " };
        Assert.False(ProjectFileService.IsNativeSourceOverwrite(blankNative, @"C:\data\native.json"));
    }

    [Fact]
    public void SaveProjectFileSetsVersionAndNameAndRoundTrips()
    {
        var directory = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), "otoshelf-project-save-" + Guid.NewGuid().ToString("N")));
        try
        {
            var session = new ProjectSession();
            session.Project.Version = 1;
            session.Project.Name = string.Empty;
            session.Project.Phonemes.Add(new PhonemeEntry { Label = "あ", Pronunciation = "あ" });
            session.Project.AudioSources.Add(new AudioSourceInfo
            {
                OriginalPath = @"C:\music\a.wav",
                ResolvedPath = @"C:\music\a.wav",
                FileName = "a"
            });

            var path = Path.Combine(directory.FullName, "my-character.json");
            ProjectFileService.SaveProjectFile(session, path);

            Assert.Equal(2, session.Project.Version);
            Assert.Equal("my-character", session.Project.Name);
            Assert.True(File.Exists(path));

            var loaded = ProjectFileStore.Load(path);
            Assert.False(loaded.ImportedFromNativeJson);
            Assert.Equal(2, loaded.Project.Version);
            Assert.Equal("my-character", loaded.Project.Name);
            Assert.Single(loaded.Project.Phonemes);
            Assert.Single(loaded.Project.AudioSources);
            Assert.Equal("あ", loaded.Project.Phonemes[0].Label);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void SaveProjectFileKeepsExistingName()
    {
        var directory = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), "otoshelf-project-save-name-" + Guid.NewGuid().ToString("N")));
        try
        {
            var session = new ProjectSession();
            session.Project.Name = "既存の名前";
            var path = Path.Combine(directory.FullName, "other.json");
            ProjectFileService.SaveProjectFile(session, path);
            Assert.Equal("既存の名前", session.Project.Name);
            Assert.Equal("既存の名前", ProjectFileStore.Load(path).Project.Name);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
