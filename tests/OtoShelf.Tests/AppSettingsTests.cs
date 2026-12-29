using System.Text.Json;
using OtoShelf;
using OtoShelf.Models;

namespace OtoShelf.Tests;

public sealed class AppSettingsTests
{
    [Fact]
    public void DefaultWaveOutputPathIsUnderLocalApplicationData()
    {
        var settings = new AppSettings();

        Assert.Equal(AppSettings.DefaultWaveOutputPath, settings.WaveOutputPath);
        Assert.True(Path.IsPathRooted(settings.WaveOutputPath));
        Assert.EndsWith(Path.Combine("OtoShelf", "waves"), settings.WaveOutputPath);
    }

    [Fact]
    public void RememberDialogDirectoryStoresExistingDirectoryAndIgnoresMissing()
    {
        var settings = new AppSettings();
        var directory = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), "otoshelf-dialog-dir-" + Guid.NewGuid().ToString("N")));
        try
        {
            var filePath = Path.Combine(directory.FullName, "song.wav");
            Assert.True(UiControlHelpers.RememberDialogDirectory(settings, DialogDirectoryKind.Audio, filePath));
            Assert.Equal(directory.FullName, settings.LastAudioDirectory);

            // 同じフォルダーの再記憶は変化なし。
            Assert.False(UiControlHelpers.RememberDialogDirectory(settings, DialogDirectoryKind.Audio, filePath));

            // 存在しないフォルダーは記憶しない。
            Assert.False(UiControlHelpers.RememberDialogDirectory(
                settings, DialogDirectoryKind.Audio, Path.Combine(directory.FullName, "missing", "song.wav")));
            Assert.Equal(directory.FullName, settings.LastAudioDirectory);

            // 存在するフォルダーだけが InitialDirectory になる。
            Assert.Equal(directory.FullName, UiControlHelpers.GetDialogInitialDirectory(settings, DialogDirectoryKind.Audio));
            settings.LastAudioDirectory = Path.Combine(directory.FullName, "missing");
            Assert.Null(UiControlHelpers.GetDialogInitialDirectory(settings, DialogDirectoryKind.Audio));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void CloneCopiesLastDirectories()
    {
        var settings = new AppSettings
        {
            LastProjectDirectory = @"C:\p",
            LastAudioDirectory = @"C:\a",
            LastIconDirectory = @"C:\i",
            LastExportDirectory = @"C:\e"
        };
        var clone = settings.Clone();
        Assert.Equal(@"C:\p", clone.LastProjectDirectory);
        Assert.Equal(@"C:\a", clone.LastAudioDirectory);
        Assert.Equal(@"C:\i", clone.LastIconDirectory);
        Assert.Equal(@"C:\e", clone.LastExportDirectory);
    }

    [Fact]
    public void RememberRecentProjectKeepsNewestFirstWithoutDuplicates()
    {
        var settings = new AppSettings();
        settings.RememberRecentProject(@"C:\projects\a.json");
        settings.RememberRecentProject(@"C:\projects\b.json");
        settings.RememberRecentProject(@"C:\projects\a.json");

        Assert.Equal(2, settings.RecentProjectPaths.Count);
        Assert.EndsWith("a.json", settings.RecentProjectPaths[0]);
        Assert.EndsWith("b.json", settings.RecentProjectPaths[1]);
    }

    [Fact]
    public void RememberRecentProjectCapsAtTen()
    {
        var settings = new AppSettings();
        for (var i = 0; i < 15; i++)
            settings.RememberRecentProject($@"C:\projects\p{i}.json");

        Assert.Equal(AppSettings.MaxRecentProjects, settings.RecentProjectPaths.Count);
        Assert.EndsWith("p14.json", settings.RecentProjectPaths[0]);
    }

    [Fact]
    public void SavesAndLoadsRecentProjectsAndWindowState()
    {
        var directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        try
        {
            var path = Path.Combine(directory.FullName, "settings.json");
            var settings = new AppSettings
            {
                WindowLeft = 120,
                WindowTop = 80,
                WindowWidth = 1500,
                WindowHeight = 900,
                WindowMaximized = true
            };
            settings.RememberRecentProject(Path.Combine(directory.FullName, "sample.json"));
            AppSettingsStore.Save(settings, path);

            var loaded = AppSettingsStore.Load(path);

            Assert.Single(loaded.RecentProjectPaths);
            Assert.Equal(120, loaded.WindowLeft);
            Assert.Equal(80, loaded.WindowTop);
            Assert.Equal(1500, loaded.WindowWidth);
            Assert.Equal(900, loaded.WindowHeight);
            Assert.True(loaded.WindowMaximized);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void LoadKeepsSavedRelativeWaveOutputPath()
    {
        var directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        try
        {
            var path = Path.Combine(directory.FullName, "settings.json");
            AppSettingsStore.Save(new AppSettings { WaveOutputPath = @".\waves" }, path);

            var loaded = AppSettingsStore.Load(path);

            Assert.Equal(@".\waves", loaded.WaveOutputPath);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void AutoPlayOnTableSelectDefaultsToTrueAndRoundTrips()
    {
        // 新規設定の既定値は有効。
        Assert.True(new AppSettings().AutoPlayOnTableSelect);

        var directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        try
        {
            var path = Path.Combine(directory.FullName, "settings.json");

            // 保存済みの値は往復で維持される（true / false 両方）。
            AppSettingsStore.Save(new AppSettings { AutoPlayOnTableSelect = false }, path);
            Assert.False(AppSettingsStore.Load(path).AutoPlayOnTableSelect);
            AppSettingsStore.Save(new AppSettings { AutoPlayOnTableSelect = true }, path);
            Assert.True(AppSettingsStore.Load(path).AutoPlayOnTableSelect);

            // フィールドの無い旧JSONは既定値 true で読める。明示された false は維持される。
            File.WriteAllText(path, """{"AutoSaveProject":true}""");
            Assert.True(AppSettingsStore.Load(path).AutoPlayOnTableSelect);
            File.WriteAllText(path, """{"AutoPlayOnTableSelect":false}""");
            Assert.False(AppSettingsStore.Load(path).AutoPlayOnTableSelect);

            // Clone は値を引き継ぐ。
            Assert.False(new AppSettings { AutoPlayOnTableSelect = false }.Clone().AutoPlayOnTableSelect);
            Assert.True(new AppSettings { AutoPlayOnTableSelect = true }.Clone().AutoPlayOnTableSelect);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    // ---------- 原子的書き込み（2-3） ----------

    [Fact]
    public void SaveWritesCompleteJsonAndLeavesNoTemporaryFiles()
    {
        var directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        try
        {
            var path = Path.Combine(directory.FullName, "settings.json");
            var settings = new AppSettings { AutoSaveProject = true, WindowWidth = 1500, UiFontSize = 12.0 };
            AppSettingsStore.Save(settings, path);

            // 保存後のファイルは完全なJSONであり、既存キーがそのまま書かれる。
            var json = File.ReadAllText(path);
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            Assert.True(root.GetProperty("AutoSaveProject").GetBoolean());
            Assert.Equal(1500, root.GetProperty("WindowWidth").GetInt32());
            Assert.Equal(12.0, root.GetProperty("UiFontSize").GetDouble());

            var loaded = AppSettingsStore.Load(path);
            Assert.True(loaded.AutoSaveProject);
            Assert.Equal(1500, loaded.WindowWidth);
            Assert.Equal(12.0, loaded.UiFontSize);

            // 一時ファイルは残らない。
            Assert.Empty(Directory.GetFiles(directory.FullName, "*.tmp"));
            Assert.Single(Directory.GetFiles(directory.FullName));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void SaveOverwritesExistingFileWithExactNewContent()
    {
        var directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        try
        {
            var path = Path.Combine(directory.FullName, "settings.json");
            var first = new AppSettings { WindowWidth = 1500 };
            first.RememberRecentProject(Path.Combine(directory.FullName, "a.json"));
            AppSettingsStore.Save(first, path);

            var second = new AppSettings();
            AppSettingsStore.Save(second, path);

            // 置換後の内容は2回目のシリアライズ結果と完全一致し、1回目の残りはない。
            var expected = JsonSerializer.Serialize(second, new JsonSerializerOptions { WriteIndented = true });
            Assert.Equal(expected, File.ReadAllText(path));
            Assert.Empty(Directory.GetFiles(directory.FullName, "*.tmp"));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void SaveFailureKeepsExistingFileAndLeavesNoTemporaryFiles()
    {
        var directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        try
        {
            var path = Path.Combine(directory.FullName, "settings.json");
            AppSettingsStore.Save(new AppSettings { WindowWidth = 1500 }, path);
            var originalBytes = File.ReadAllBytes(path);

            // 保存先を排他ロックして置換を失敗させる。
            using (var locked = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var failure = Record.Exception(() => AppSettingsStore.Save(new AppSettings { WindowWidth = 800 }, path));
                Assert.True(failure is IOException or UnauthorizedAccessException,
                    $"置換失敗は IOException / UnauthorizedAccessException のはずが {failure?.GetType().Name} だった。");
            }

            // 既存ファイルは壊れず、一時ファイルも残らない。
            Assert.Equal(originalBytes, File.ReadAllBytes(path));
            Assert.Equal(1500, AppSettingsStore.Load(path).WindowWidth);
            Assert.Empty(Directory.GetFiles(directory.FullName, "*.tmp"));
            Assert.Single(Directory.GetFiles(directory.FullName));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
