using OtoShelf.Models;

namespace OtoShelf.Tests;

/// <summary>
/// AudioCutView のテスト。初期化確認しかなかったため、構築と
/// 入力欄・選択範囲の基本動作を直接確認する。
/// </summary>
[Collection("UI")]
public sealed class AudioCutViewTests
{
    [Fact]
    public void InitializesCleanlyAndExposesDefaultState()
    {
        StaTestHelper.RunSta(() =>
        {
            var session = new ProjectSession();
            using var cutView = new AudioCutView(session);
            cutView.Size = new Size(880, 700);
            cutView.CreateControl();
            cutView.PerformLayout();

            Assert.Equal(0.0, cutView.SelectionStart);
            Assert.Equal(0.0, cutView.SelectionEnd);
            Assert.Equal(string.Empty, cutView.LabelText);
            Assert.Equal(string.Empty, cutView.PrevText);
            Assert.Equal(string.Empty, cutView.NextText);
            Assert.Equal(string.Empty, cutView.MemoText);
            Assert.Equal(0, cutView.UseCountValue);
            Assert.False(cutView.HasTextInputFocus);
        });
    }

    [Fact]
    public void SetUseCountAndClearEntryBoxes()
    {
        StaTestHelper.RunSta(() =>
        {
            var session = new ProjectSession();
            using var cutView = new AudioCutView(session);
            cutView.Size = new Size(880, 700);
            cutView.CreateControl();

            cutView.SetUseCount(3);
            Assert.Equal(3, cutView.UseCountValue);

            cutView.ClearEntryBoxes();
            Assert.Equal(string.Empty, cutView.MemoText);
            Assert.Equal(0, cutView.UseCountValue);
        });
    }

    [Fact]
    public void SetWaveformPlaybackPositionWithoutWaveDoesNotThrow()
    {
        StaTestHelper.RunSta(() =>
        {
            var session = new ProjectSession();
            using var cutView = new AudioCutView(session);
            cutView.Size = new Size(880, 700);
            cutView.CreateControl();

            cutView.SetWaveformPlaybackPosition(1.0);
            cutView.SetWaveformPlaybackPosition(null);
            cutView.InvalidateWaveform();
        });
    }
}
