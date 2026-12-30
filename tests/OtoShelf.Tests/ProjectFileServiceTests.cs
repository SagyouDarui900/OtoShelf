using System.Text.Json;
using OtoShelf;
using OtoShelf.Models;

namespace OtoShelf.Tests;

/// <summary>
/// ProjectFileService（項目4-2 第5段階）のテスト。
/// 手計算の根拠: 保存するJSONではバージョンが2になり、名前が空の場合は
/// ファイル名（拡張子なし）が名前になる。ライブモデルは書き換わらない。
/// 書き出したJSONは ProjectFileStore.Load で読み戻せる。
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

            // B-19: 保存はライブモデルを書き換えない。Version と Name の確定値は保存 JSON だけに入る。
            Assert.Equal(1, session.Project.Version);
            Assert.Equal(string.Empty, session.Project.Name);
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
    public void LoadDropsIconImagePathEscapingProjectDirectoryButKeepsExternalAudioPath()
    {
        var directory = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), "otoshelf-project-icon-escape-" + Guid.NewGuid().ToString("N")));
        try
        {
            var projectDir = Path.Combine(directory.FullName, "project");
            Directory.CreateDirectory(projectDir);
            var project = new OnsoProject
            {
                Name = "test",
                IconImagePath = Path.Combine("..", "outside-icon.png"),
                AudioSources =
                [
                    new AudioSourceInfo
                    {
                        OriginalPath = Path.Combine("..", "outside-audio.wav"),
                        ResolvedPath = Path.Combine("..", "outside-audio.wav"),
                        FileName = "outside-audio"
                    }
                ]
            };

            var path = Path.Combine(projectDir, "project.json");
            File.WriteAllText(path, JsonSerializer.Serialize(project));

            var loaded = ProjectFileStore.Load(path);
            Assert.True(string.IsNullOrEmpty(loaded.Project.IconImagePath));
            Assert.True(loaded.IconSkipped);
            Assert.Equal(
                Path.GetFullPath(Path.Combine(directory.FullName, "outside-audio.wav")),
                loaded.Project.AudioSources[0].ResolvedPath);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void LoadKeepsAbsoluteIconImagePathOutsideProjectDirectory()
    {
        // 絶対パス（非 UNC）はこのアプリ自身がユーザー選択を保存する形式のため、
        // プロジェクト外にあっても読み込み時に残す。UNC と相対パスの `..` 脱出だけを落とす。
        var directory = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), "otoshelf-project-icon-absolute-" + Guid.NewGuid().ToString("N")));
        try
        {
            var projectDir = Path.Combine(directory.FullName, "project");
            Directory.CreateDirectory(projectDir);
            var outsideIcon = Path.Combine(directory.FullName, "outside-icon.png");
            var project = new OnsoProject
            {
                Name = "test",
                IconImagePath = outsideIcon
            };

            var path = Path.Combine(projectDir, "project.json");
            File.WriteAllText(path, JsonSerializer.Serialize(project));

            var loaded = ProjectFileStore.Load(path);
            Assert.Equal(outsideIcon, loaded.Project.IconImagePath);
            Assert.False(loaded.IconSkipped);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void LoadKeepsIconImagePathInsideProjectDirectory()
    {
        var directory = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), "otoshelf-project-icon-inside-" + Guid.NewGuid().ToString("N")));
        try
        {
            var project = new OnsoProject { Name = "test", IconImagePath = "icon.png" };
            var path = Path.Combine(directory.FullName, "project.json");
            File.WriteAllText(path, JsonSerializer.Serialize(project));

            var loaded = ProjectFileStore.Load(path);
            Assert.Equal(Path.Combine(directory.FullName, "icon.png"), loaded.Project.IconImagePath);
            Assert.False(loaded.IconSkipped);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void LoadDropsUncIconImagePathButKeepsUncAudioPath()
    {
        // UNC パスは Windows でのみ UNC として扱われるため、Windows 以外では対象外とする。
        if (!OperatingSystem.IsWindows())
            return;

        var directory = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), "otoshelf-project-icon-unc-" + Guid.NewGuid().ToString("N")));
        try
        {
            var project = new OnsoProject
            {
                Name = "test",
                IconImagePath = @"\\server\share\icon.png",
                AudioSources =
                [
                    new AudioSourceInfo
                    {
                        OriginalPath = @"\\server\share\audio.wav",
                        ResolvedPath = @"\\server\share\audio.wav",
                        FileName = "audio"
                    }
                ]
            };

            var path = Path.Combine(directory.FullName, "project.json");
            File.WriteAllText(path, JsonSerializer.Serialize(project));

            var loaded = ProjectFileStore.Load(path);
            Assert.True(string.IsNullOrEmpty(loaded.Project.IconImagePath));
            Assert.True(loaded.IconSkipped);
            Assert.Equal(@"\\server\share\audio.wav", loaded.Project.AudioSources[0].ResolvedPath);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void SaveProjectFileJsonRootKeysMatchModelKeys()
    {
        // OnsoProject を直接シリアライズした JSON のルートキー集合と、
        // 保存した JSON のルートキー集合が一致する。OnsoProject にプロパティを追加して
        // DTO への追加を忘れると、このテストが失敗して漏れを検出する。
        // 注意: 保存 JSON 全体を比較する既存テスト
        // （SaveProjectFileWritesSameJsonAsModelWithRelativeIconPathAndLeavesLiveModelUnchanged）も
        // 同じ目的を果たしている。こちらはキー集合だけを直接比較する形式である。
        var modelKeys = GetRootPropertyNames(JsonSerializer.Serialize(new OnsoProject()));
        var directory = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), "otoshelf-project-save-keys-" + Guid.NewGuid().ToString("N")));
        try
        {
            var session = new ProjectSession();
            session.Project.Name = "key-test";
            session.Project.IconImageBase64 = "aGVsbG8=";
            var path = Path.Combine(directory.FullName, "project.json");
            ProjectFileService.SaveProjectFile(session, path);

            var savedKeys = GetRootPropertyNames(File.ReadAllText(path));
            Assert.Equal(
                modelKeys.OrderBy(key => key, StringComparer.Ordinal),
                savedKeys.OrderBy(key => key, StringComparer.Ordinal));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void SaveAndLoadKeepsEmbeddedCustomIconBase64AndDropsExternalPath()
    {
        var directory = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), "otoshelf-project-save-base64-" + Guid.NewGuid().ToString("N")));
        try
        {
            var iconPath = Path.Combine(directory.FullName, "old-icon.png");
            var session = new ProjectSession();
            session.Project.Name = "icon-base64-test";
            session.Project.IconImagePath = iconPath;
            session.Project.IconImageBase64 = "aGVsbG8=";
            var path = Path.Combine(directory.FullName, "project.json");
            ProjectFileService.SaveProjectFile(session, path);

            // 保存 JSON には IconImageBase64 が含まれ、IconImagePath は null になる。
            using (var document = JsonDocument.Parse(File.ReadAllText(path)))
            {
                Assert.Equal("aGVsbG8=", document.RootElement.GetProperty("IconImageBase64").GetString());
                Assert.Equal(JsonValueKind.Null, document.RootElement.GetProperty("IconImagePath").ValueKind);
            }

            var loaded = ProjectFileStore.Load(path);
            Assert.Equal("aGVsbG8=", loaded.Project.IconImageBase64);
            Assert.True(string.IsNullOrEmpty(loaded.Project.IconImagePath));

            // ライブモデルの IconImagePath は書き換わらない。
            Assert.Equal(iconPath, session.Project.IconImagePath);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void LoadKeepsLegacyIconImagePathWithoutBase64()
    {
        // Base64 のない旧プロジェクト JSON は従来どおり IconImagePath で開ける。
        var directory = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), "otoshelf-project-icon-legacy-" + Guid.NewGuid().ToString("N")));
        try
        {
            var project = new OnsoProject { Name = "legacy", IconImagePath = "icon.png" };
            var path = Path.Combine(directory.FullName, "project.json");
            File.WriteAllText(path, JsonSerializer.Serialize(project));

            var loaded = ProjectFileStore.Load(path);
            Assert.Equal(Path.Combine(directory.FullName, "icon.png"), loaded.Project.IconImagePath);
            Assert.Null(loaded.Project.IconImageBase64);
            Assert.False(loaded.IconSkipped);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static List<string> GetRootPropertyNames(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.EnumerateObject().Select(property => property.Name).ToList();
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

    [Fact]
    public void SaveProjectFileWritesSameJsonAsModelWithRelativeIconPathAndLeavesLiveModelUnchanged()
    {
        var directory = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), "otoshelf-project-save-icon-" + Guid.NewGuid().ToString("N")));
        try
        {
            var iconPath = Path.Combine(directory.FullName, "icon.png");
            var session = new ProjectSession();
            session.Project.Name = "icon-test";
            session.Project.IconImagePath = iconPath;
            // PhonemeEntry.Id は既定でランダムな Guid のため、expected 側と
            // 同じ Id を使わないと保存 JSON 全体の比較が必ず失敗する。
            var phonemeId = Guid.NewGuid();
            session.Project.Phonemes.Add(new PhonemeEntry { Id = phonemeId, Label = "あ", Pronunciation = "あ" });

            var path = Path.Combine(directory.FullName, "project.json");
            ProjectFileService.SaveProjectFile(session, path);

            // ライブモデルの IconImagePath は書き換わらない。
            Assert.Equal(iconPath, session.Project.IconImagePath);

            // 保存 JSON は、IconImagePath だけを相対パスにしたモデルを
            // 直接シリアライズしたものと同一である。保存 JSON 全体を比較するため、
            // OnsoProject にプロパティが増えて DTO への追加を忘れると、このテストが
            // 失敗して漏れを検出する。
            var expected = new OnsoProject
            {
                Version = 2,
                Name = "icon-test",
                IconImagePath = "icon.png",
                Phonemes = { new PhonemeEntry { Id = phonemeId, Label = "あ", Pronunciation = "あ" } }
            };
            var expectedJson = JsonSerializer.Serialize(expected, new JsonSerializerOptions { WriteIndented = true });
            Assert.Equal(expectedJson, File.ReadAllText(path));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
