using OtoShelf.Models;

namespace OtoShelf.Tests;

/// <summary>
/// AudioListView のテスト。専用ファイルがなく間接的にしか触れられていなかったため、
/// 構築と公開プロパティの基本動作を直接確認する。
/// </summary>
[Collection("UI")]
public sealed class AudioListViewTests
{
    [Fact]
    public void InitializesCleanlyAndExposesDefaultState()
    {
        StaTestHelper.RunSta(() =>
        {
            var session = new ProjectSession { Settings = new AppSettings() };
            using var listView = new AudioListView(session);
            listView.Size = new Size(880, 700);
            listView.CreateControl();
            listView.PerformLayout();

            Assert.Null(listView.SelectedLibrarySource);
            Assert.Null(listView.SelectedFolderPath);
            Assert.Null(listView.LastPreviewedAudioPath);
            Assert.Empty(listView.GetSelectedSourcePaths());
            Assert.False(listView.ContinuousChecked);
            Assert.False(listView.LoopChecked);
            Assert.False(listView.HasTextInputFocus);

            listView.ResetPreviewedPath();
            Assert.Null(listView.LastPreviewedAudioPath);
        });
    }

    [Fact]
    public void SetPlayButtonPlayingDoesNotThrow()
    {
        StaTestHelper.RunSta(() =>
        {
            var session = new ProjectSession { Settings = new AppSettings() };
            using var listView = new AudioListView(session);
            listView.Size = new Size(880, 700);
            listView.CreateControl();

            listView.SetPlayButtonPlaying(true);
            listView.SetPlayButtonPlaying(false);
        });
    }

    [Fact]
    public void SetPitchPlaybackPositionWithoutPreviewDoesNotThrow()
    {
        StaTestHelper.RunSta(() =>
        {
            var session = new ProjectSession { Settings = new AppSettings() };
            using var listView = new AudioListView(session);
            listView.Size = new Size(880, 700);
            listView.CreateControl();

            listView.SetPitchPlaybackPosition(1.0);
            listView.SetPitchPlaybackPosition(null);
            listView.ClearPreview();
        });
    }
}
