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
}
