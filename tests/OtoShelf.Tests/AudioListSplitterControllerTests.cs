using OtoShelf;
using OtoShelf.Models;

namespace OtoShelf.Tests;

/// <summary>
/// AudioListSplitterController（項目4-2 第4段階）の状態制御テスト。
/// 手計算の根拠は SplitterLayoutTests と同じである。全体幅1285、保存値なしでは
/// フォルダー295、一覧536になる。ドラッグ記録310/410で広げると383/499になる。
/// </summary>
[Collection("UI")]
public sealed class AudioListSplitterControllerTests
{
    [Fact]
    public void ControllerInitializesRecordsAndRestoresDistances()
    {
        var settingsPath = TempSettingsPath();
        try
        {
            StaTestHelper.RunSta(() =>
            {
                var session = new ProjectSession { Settings = new AppSettings() };
                var showPreviewCount = 0;
                var controller = new AudioListSplitterController(
                    session,
                    () => true,
                    () => showPreviewCount++,
                    settingsPath);
                Assert.False(File.Exists(settingsPath));
                var previewPane = new Panel();
                var pitchPreview = new Panel();
                var previewStatus = new Label();
                var togglePreviewButton = new Button();
                var togglePitchButton = new Button();
                controller.AttachPreviewControls(previewPane, pitchPreview, previewStatus, togglePreviewButton, togglePitchButton);

                using var host = new Form { AutoScaleMode = AutoScaleMode.None, ClientSize = new Size(1285, 700) };
                var outer = controller.CreateSplitters(new Panel(), new Panel(), previewPane);
                host.Controls.Add(outer);
                host.CreateControl();
                host.Show();
                host.ClientSize = new Size(1285, 700);
                host.PerformLayout();

                var inner = outer.Panel2.Controls.OfType<SplitContainer>().Single();
                Assert.Equal(160, outer.Panel1MinSize);
                Assert.Equal(564, outer.Panel2MinSize);
                Assert.Equal(320, inner.Panel1MinSize);
                Assert.Equal(240, inner.Panel2MinSize);
                Assert.Equal(295, outer.SplitterDistance);
                Assert.Equal(536, inner.SplitterDistance);
                Assert.Equal("フォルダー表示幅の調整", outer.AccessibleName);
                Assert.Equal("プレビュー表示幅の調整", inner.AccessibleName);

                // ドラッグ記録は希望比率と設定を更新し、リサイズで再計算される。
                controller.RecordFolderDistance(310, 1285);
                controller.RecordPreviewDistance(410, 986);
                Assert.Equal(310, session.Settings.AudioListFolderSplitterDistance);
                Assert.Equal(410, session.Settings.AudioListPreviewSplitterDistance);
                host.ClientSize = new Size(1585, 700);
                host.PerformLayout();
                Assert.Equal(383, outer.SplitterDistance);
                Assert.Equal(499, inner.SplitterDistance);

                // 折りたたむと内側 Panel2 が閉じ、外側 Panel2 の最小幅は320になる。
                controller.TogglePreviewPane();
                host.PerformLayout();
                Assert.True(session.Settings.CollapseAudioPreviewPane);
                Assert.True(inner.Panel2Collapsed);
                Assert.Equal(320, outer.Panel2MinSize);
                Assert.False(previewPane.Visible);
                Assert.False(pitchPreview.Visible);

                // 展開すると希望比率の位置へ戻り、ピッチプレビュー表示が要求される。
                controller.TogglePreviewPane();
                host.PerformLayout();
                Assert.False(inner.Panel2Collapsed);
                Assert.Equal(564, outer.Panel2MinSize);
                Assert.Equal(383, outer.SplitterDistance);
                Assert.Equal(499, inner.SplitterDistance);
                Assert.True(previewPane.Visible);
                Assert.Equal(1, showPreviewCount);

                host.Hide();
            });
        }
        finally
        {
            DeleteTempSettings(settingsPath);
        }
    }

    [Fact]
    public void TogglePitchGraphTogglesVisibilityAndSavesToInjectedPath()
    {
        var settingsPath = TempSettingsPath();
        try
        {
            StaTestHelper.RunSta(() =>
            {
                var session = new ProjectSession { Settings = new AppSettings() };
                var controller = new AudioListSplitterController(
                    session,
                    () => true,
                    () => { },
                    settingsPath);
                var previewPane = new Panel();
                var pitchPreview = new Panel();
                var previewStatus = new Label();
                controller.AttachPreviewControls(previewPane, pitchPreview, previewStatus, new Button(), new Button());

                using var host = new Form { AutoScaleMode = AutoScaleMode.None, ClientSize = new Size(1285, 700) };
                var outer = controller.CreateSplitters(new Panel(), new Panel(), previewPane);
                host.Controls.Add(outer);
                host.CreateControl();
                host.Show();
                host.PerformLayout();

                Assert.True(pitchPreview.Visible);
                Assert.False(session.Settings.CollapseAudioPitchGraph);

                controller.TogglePitchGraph();
                Assert.True(session.Settings.CollapseAudioPitchGraph);
                Assert.False(pitchPreview.Visible);
                Assert.True(File.Exists(settingsPath));
                Assert.Contains("\"CollapseAudioPitchGraph\": true", File.ReadAllText(settingsPath));

                controller.TogglePitchGraph();
                Assert.False(session.Settings.CollapseAudioPitchGraph);
                Assert.True(pitchPreview.Visible);

                host.Hide();
            });
        }
        finally
        {
            DeleteTempSettings(settingsPath);
        }
    }

    [Fact]
    public void DiscardPendingSettingsSavePreventsFileWrite()
    {
        var settingsPath = TempSettingsPath();
        try
        {
            StaTestHelper.RunSta(() =>
            {
                var session = new ProjectSession { Settings = new AppSettings() };
                var controller = new AudioListSplitterController(
                    session,
                    () => true,
                    () => { },
                    settingsPath);
                var previewPane = new Panel();
                controller.AttachPreviewControls(previewPane, new Panel(), new Label(), new Button(), new Button());

                using var host = new Form { AutoScaleMode = AutoScaleMode.None, ClientSize = new Size(1285, 700) };
                var outer = controller.CreateSplitters(new Panel(), new Panel(), previewPane);
                host.Controls.Add(outer);
                host.CreateControl();
                host.Show();
                host.PerformLayout();

                // プログラムからの位置変更でも SplitterMoved が発火し、保存が保留される。
                outer.SplitterDistance = 310;
                Assert.False(File.Exists(settingsPath));

                controller.DiscardPendingSettingsSave();
                controller.Dispose();
                Assert.False(File.Exists(settingsPath));

                host.Hide();
            });
        }
        finally
        {
            DeleteTempSettings(settingsPath);
        }
    }

    [Fact]
    public void DisposeFlushesPendingSaveToInjectedPath()
    {
        var settingsPath = TempSettingsPath();
        try
        {
            StaTestHelper.RunSta(() =>
            {
                var session = new ProjectSession { Settings = new AppSettings() };
                var controller = new AudioListSplitterController(
                    session,
                    () => true,
                    () => { },
                    settingsPath);
                var previewPane = new Panel();
                controller.AttachPreviewControls(previewPane, new Panel(), new Label(), new Button(), new Button());

                using var host = new Form { AutoScaleMode = AutoScaleMode.None, ClientSize = new Size(1285, 700) };
                var outer = controller.CreateSplitters(new Panel(), new Panel(), previewPane);
                host.Controls.Add(outer);
                host.CreateControl();
                host.Show();
                host.PerformLayout();

                outer.SplitterDistance = 310;
                Assert.False(File.Exists(settingsPath));

                controller.Dispose();
                Assert.True(File.Exists(settingsPath));
                Assert.Equal(310, session.Settings.AudioListFolderSplitterDistance);

                host.Hide();
            });
        }
        finally
        {
            DeleteTempSettings(settingsPath);
        }
    }

    [Fact]
    public void NarrowWidthDefersSplitterInitializationUntilResized()
    {
        // C S-3: ほかのテストと同じく一時パスへ保存し、実設定を書き換えない。
        var settingsPath = TempSettingsPath();
        try
        {
            StaTestHelper.RunSta(() =>
            {
                var session = new ProjectSession { Settings = new AppSettings() };
                var controller = new AudioListSplitterController(session, () => true, () => { }, settingsPath);
                var previewPane = new Panel();
                controller.AttachPreviewControls(previewPane, new Panel(), new Label(), new Button(), new Button());

                using var host = new Form { AutoScaleMode = AutoScaleMode.None, ClientSize = new Size(400, 700) };
                var outer = controller.CreateSplitters(new Panel(), new Panel(), previewPane);
                host.Controls.Add(outer);
                host.CreateControl();
                host.Show();
                host.PerformLayout();

                // 幅 400 では最小幅の合計（160 + 4 + 564）に足りず、初期化が見送られる。
                Assert.NotEqual(160, outer.Panel1MinSize);

                host.ClientSize = new Size(1285, 700);
                host.PerformLayout();
                Assert.Equal(160, outer.Panel1MinSize);
                Assert.Equal(564, outer.Panel2MinSize);
                Assert.Equal(295, outer.SplitterDistance);

                controller.Dispose();
                host.Hide();
            });
        }
        finally
        {
            DeleteTempSettings(settingsPath);
        }
    }

    private static string TempSettingsPath() =>
        Path.Combine(Path.GetTempPath(), $"otoshelf-splitter-{Guid.NewGuid():N}", "settings.json");

    private static void DeleteTempSettings(string settingsPath)
    {
        try
        {
            var directory = Path.GetDirectoryName(settingsPath);
            if (directory is not null && Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

}
