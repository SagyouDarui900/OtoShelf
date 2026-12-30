using OtoShelf.Audio;

namespace OtoShelf.Tests;

/// <summary>
/// AudioPitchPreviewPanel のテスト。ピークのレンダリングキャッシュ再構築、
/// ピッチ区間の隙間処理、シーク・カーソル無効化、空表示の描画、最小サイズを扱う。
/// </summary>
public sealed class AudioPitchPreviewPanelTests
{
    [Fact]
    public void MinimumSizeFitsWithinPreviewPaneMinSize()
    {
        StaTestHelper.RunSta(() =>
        {
            using var panel = new AudioPitchPreviewPanel();

            // C S-4: ペイン最小幅 240 から親パネルの Padding 16 を引いた 224 にする。
            // 240 のままではペイン幅 240 のときに右端約 16px がはみ出して切れる。
            Assert.Equal(new Size(224, 180), panel.MinimumSize);
        });
    }

    [Fact]
    public void SetPreviewWithNullWaveDoesNotThrow()
    {
        StaTestHelper.RunSta(() =>
        {
            using var panel = new AudioPitchPreviewPanel();
            panel.Size = new Size(400, 300);
            panel.CreateControl();
            panel.PerformLayout();

            // 空表示の描画経路。波形もピッチもない状態で例外にならないこと。
            panel.SetPreview(null, null);
            panel.SetPlaybackPosition(1.0);
            panel.SetPlaybackPosition(null);
            panel.Invalidate();
            panel.PerformLayout();
        });
    }

    [Fact]
    public void SetPreviewWithGapContourDoesNotThrow()
    {
        StaTestHelper.RunSta(() =>
        {
            using var panel = new AudioPitchPreviewPanel();
            panel.Size = new Size(400, 300);
            panel.CreateControl();

            // 範囲外の周波数と 0.11 秒を超える隙間を含むピッチ区間。
            // 範囲外の点で区間が切れ、隙間の前後で線分が結ばれないこと。
            var contour = new List<PitchPoint>
            {
                new(0.0, 220.0),
                new(0.05, 440.0),
                new(0.10, 50.0),
                new(0.30, 220.0),
                new(0.35, 2000.0),
                new(0.40, 330.0),
            };
            panel.SetPreview(null, contour);
            panel.PerformLayout();
        });
    }

    [Fact]
    public void AmplitudeScaleClampsToSupportedRange()
    {
        StaTestHelper.RunSta(() =>
        {
            using var panel = new AudioPitchPreviewPanel();

            Assert.Equal(1.0, panel.AmplitudeScale);
            panel.AmplitudeScale = 100.0;
            Assert.Equal(8.0, panel.AmplitudeScale);
            panel.AmplitudeScale = 0.0;
            Assert.Equal(0.5, panel.AmplitudeScale);
            panel.AmplitudeScale = 2.0;
            Assert.Equal(2.0, panel.AmplitudeScale);
        });
    }

    [Fact]
    public void ComputePlotBoundsAtDefaultFontSize()
    {
        var bounds = AudioPitchPreviewPanel.ComputePlotBounds(400, 300, 9.0);

        // 基準値（左54、上28、右14、下26）がそのまま使われる。
        Assert.Equal(new Rectangle(54, 28, 332, 246), bounds);
    }
}
