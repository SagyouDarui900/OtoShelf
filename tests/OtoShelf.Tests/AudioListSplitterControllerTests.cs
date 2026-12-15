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
        RunSta(() =>
        {
            var session = new ProjectSession { Settings = new AppSettings() };
            var showPreviewCount = 0;
            var controller = new AudioListSplitterController(
                session,
                () => true,
                () => showPreviewCount++);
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

    private static void RunSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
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
