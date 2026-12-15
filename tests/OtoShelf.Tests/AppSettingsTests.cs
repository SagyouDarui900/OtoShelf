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
}
