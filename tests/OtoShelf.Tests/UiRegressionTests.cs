using OnsoDb;
using OnsoDb.Models;

namespace OtoShelf.Tests;

[Collection("UI")]
public sealed class UiRegressionTests
{
    [Fact]
    public void SettingsDialogPreservesNonDialogSettingsOnSave()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var current = new AppSettings
                {
                    WindowLeft = 240,
                    WindowTop = 120,
                    WindowWidth = 1440,
                    WindowHeight = 900,
                    WindowMaximized = true,
                    AutoPlayAudioListOnSelect = true,
                    LoopAudioListPlayback = true,
                    ContinuousAudioListPlayback = true
                };
                current.RememberRecentProject(@"C:\projects\chiyoko.json");

                using var dialog = new SettingsDialog(current);
                dialog.CreateControl();
                (dialog.AcceptButton as Button)?.PerformClick();

                var saved = dialog.ResultSettings;
                Assert.Equal(240, saved.WindowLeft);
                Assert.Equal(120, saved.WindowTop);
                Assert.Equal(1440, saved.WindowWidth);
                Assert.Equal(900, saved.WindowHeight);
                Assert.True(saved.WindowMaximized);
                Assert.True(saved.AutoPlayAudioListOnSelect);
                Assert.True(saved.LoopAudioListPlayback);
                Assert.True(saved.ContinuousAudioListPlayback);
                Assert.Single(saved.RecentProjectPaths);
                Assert.Equal(@"C:\projects\chiyoko.json", saved.RecentProjectPaths[0]);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "The STA test thread did not finish within 30 seconds.");
        Assert.Null(failure);
    }

    [Fact]
    public void RefactoredViewsAndDialogsInitializeCleanlyInSta()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var session = new ProjectSession();
                using var cutView = new AudioCutView(session);
                cutView.Size = new Size(880, 700);
                cutView.CreateControl();
                cutView.PerformLayout();

                using var lyricView = new LyricTableView(session);
                lyricView.Size = new Size(880, 700);
                lyricView.CreateControl();
                lyricView.ClearFilterInputs();

                using var listView = new AudioListView(session);
                listView.Size = new Size(880, 700);
                listView.CreateControl();
                listView.PerformLayout();

                using var analytics = new CharacterAnalyticsDialog(session.Project);
                analytics.CreateControl();
                analytics.PerformLayout();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "The STA test thread did not finish within 30 seconds.");
        Assert.Null(failure);
    }
}
