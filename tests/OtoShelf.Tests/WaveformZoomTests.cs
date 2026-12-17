using System.Buffers.Binary;
using System.Text;
using OtoShelf.Audio;
using OtoShelf.Models;

namespace OtoShelf.Tests;

/// <summary>
/// 波形ズーム（横ズーム・振幅ズーム）の計算テスト。
/// 期待値はすべて手計算で求めた値である。
/// </summary>
public sealed class WaveformZoomTests
{
    [Fact]
    public void ZoomedRowDurationUsesFactor125WithoutRounding()
    {
        // 手計算: 拡大は1.25で割る。5 / 1.25 = 4.0。縮小は1.25を掛ける。5 * 1.25 = 6.25。
        Assert.Equal(4.0, WaveformTimelineLayout.ComputeZoomedRowDuration(5.0, steps: 1), 6);
        Assert.Equal(6.25, WaveformTimelineLayout.ComputeZoomedRowDuration(5.0, steps: -1), 6);
        // 2段階拡大: 5 / 1.25^2 = 5 / 1.5625 = 3.2。整数へ丸めない。
        Assert.Equal(3.2, WaveformTimelineLayout.ComputeZoomedRowDuration(5.0, steps: 2), 6);
        // 0段階では変わらない。
        Assert.Equal(5.0, WaveformTimelineLayout.ComputeZoomedRowDuration(5.0, steps: 0), 6);
    }

    [Fact]
    public void ZoomedRowDurationStopsAtLowerAndUpperLimits()
    {
        // 手計算: 下限0.5で拡大すると 0.5 / 1.25 = 0.4 だが、下限0.5で止まる。
        Assert.Equal(0.5, WaveformTimelineLayout.ComputeZoomedRowDuration(0.5, steps: 1), 6);
        // 0.625 / 1.25 = 0.5 ちょうど下限に届く。
        Assert.Equal(0.5, WaveformTimelineLayout.ComputeZoomedRowDuration(0.625, steps: 1), 6);
        // 手計算: 上限30で縮小すると 30 * 1.25 = 37.5 だが、上限30で止まる。
        Assert.Equal(30.0, WaveformTimelineLayout.ComputeZoomedRowDuration(30.0, steps: -1), 6);
        // 24 * 1.25 = 30 ちょうど上限に届く。
        Assert.Equal(30.0, WaveformTimelineLayout.ComputeZoomedRowDuration(24.0, steps: -1), 6);
    }

    [Fact]
    public void ZoomedAmplitudeScaleUsesFactor125AndStopsAtLimits()
    {
        // 手計算: 拡大は1.25を掛ける。1.0 * 1.25 = 1.25。縮小は1.25で割る。1.25 / 1.25 = 1.0。
        Assert.Equal(1.25, WaveformTimelineLayout.ComputeZoomedAmplitudeScale(1.0, steps: 1), 6);
        Assert.Equal(1.0, WaveformTimelineLayout.ComputeZoomedAmplitudeScale(1.25, steps: -1), 6);
        // 下限0.5で縮小すると 0.5 / 1.25 = 0.4 だが、下限0.5で止まる。
        Assert.Equal(0.5, WaveformTimelineLayout.ComputeZoomedAmplitudeScale(0.5, steps: -1), 6);
        // 上限8で拡大すると 8 * 1.25 = 10 だが、上限8で止まる。
        Assert.Equal(8.0, WaveformTimelineLayout.ComputeZoomedAmplitudeScale(8.0, steps: 1), 6);
    }

    [Fact]
    public void LayoutClampsRowDurationLowerBoundToHalfSecond()
    {
        var metrics = new WaveformTimelineMetrics(RowDurationSeconds: 0.2, OverlapSeconds: 0.1);
        var model = WaveformTimelineLayout.Build(4.0, [], viewportWidth: 640, metrics);

        Assert.Equal(0.5, model.RowDurationSeconds, 6);
    }

    // アンカー保持の手計算の前提:
    // 既定メトリクスで音素が無い場合、1行の高さは
    // ヘッダー16 + レーン22 + 間隔4 + 波形76 + 下余白8 = 126px。
    // 長さ20秒・1段5秒では4行で上端は 0, 126, 252, 378、全体高さ504。
    // 1段4秒では5行で上端は 0, 126, 252, 378, 504、全体高さ630。
    [Fact]
    public void AnchoredScrollKeepsAnchorScreenYWhenZoomingIn()
    {
        var oldModel = WaveformTimelineLayout.Build(20.0, [], viewportWidth: 640,
            new WaveformTimelineMetrics(RowDurationSeconds: 5.0, OverlapSeconds: 0.5));
        var newModel = WaveformTimelineLayout.Build(20.0, [], viewportWidth: 640,
            new WaveformTimelineMetrics(RowDurationSeconds: 4.0, OverlapSeconds: 0.5));
        Assert.Equal(126, oldModel.Rows[0].RowBounds.Height);
        Assert.Equal(504, oldModel.TotalHeight);
        Assert.Equal(630, newModel.TotalHeight);

        // アンカー時刻12秒: 旧では行2（10〜15秒、上端252）、新では行3（12〜16秒、上端378）。
        // 旧スクロール252で画面Y30の点はコンテンツY282（行2の上端から30px）。
        // 行内の相対位置30/126を保つと新しいコンテンツYは 378 + 30 = 408。
        // 画面Y30を保つスクロールは 408 - 30 = 378。表示高さ200では上限430のため寄せられない。
        var scroll = WaveformTimelineLayout.ComputeAnchoredScrollOffset(
            oldModel, newModel, anchorTime: 12.0, anchorContentY: 282, anchorScreenY: 30, viewportHeight: 200);

        Assert.Equal(378, scroll);
        // ズーム後の画面Yが30のままであることを確認する（許容1px）。
        var newRow = WaveformTimelineLayout.FindRowForTime(newModel, 12.0);
        Assert.NotNull(newRow);
        var newScreenY = newRow!.RowBounds.Top + 30 - scroll;
        Assert.InRange(Math.Abs(newScreenY - 30), 0, 1);
    }

    [Fact]
    public void AnchoredScrollKeepsAnchorScreenYWhenZoomingOut()
    {
        var oldModel = WaveformTimelineLayout.Build(20.0, [], viewportWidth: 640,
            new WaveformTimelineMetrics(RowDurationSeconds: 4.0, OverlapSeconds: 0.5));
        var newModel = WaveformTimelineLayout.Build(20.0, [], viewportWidth: 640,
            new WaveformTimelineMetrics(RowDurationSeconds: 5.0, OverlapSeconds: 0.5));

        // アンカー時刻12秒: 旧では行3（12〜16秒、上端378）、新では行2（10〜15秒、上端252）。
        // 旧スクロール378で画面Y30の点はコンテンツY408（行3の上端から30px）。
        // 新しいコンテンツYは 252 + 30 = 282、スクロールは 282 - 30 = 252。
        var scroll = WaveformTimelineLayout.ComputeAnchoredScrollOffset(
            oldModel, newModel, anchorTime: 12.0, anchorContentY: 408, anchorScreenY: 30, viewportHeight: 200);

        Assert.Equal(252, scroll);
    }

    [Fact]
    public void AnchoredScrollClampsToMaximumOffset()
    {
        var oldModel = WaveformTimelineLayout.Build(20.0, [], viewportWidth: 640,
            new WaveformTimelineMetrics(RowDurationSeconds: 5.0, OverlapSeconds: 0.5));
        var newModel = WaveformTimelineLayout.Build(20.0, [], viewportWidth: 640,
            new WaveformTimelineMetrics(RowDurationSeconds: 4.0, OverlapSeconds: 0.5));

        // 上の拡大ケースと同じアンカーでは保持値378になるが、
        // 表示高さ300では最大スクロールは 630 - 300 = 330 のため330へ寄せられる。
        var scroll = WaveformTimelineLayout.ComputeAnchoredScrollOffset(
            oldModel, newModel, anchorTime: 12.0, anchorContentY: 282, anchorScreenY: 30, viewportHeight: 300);

        Assert.Equal(330, scroll);
    }

    [Fact]
    public void AnchoredScrollHandlesAnchorExactlyOnRowBoundary()
    {
        var oldModel = WaveformTimelineLayout.Build(20.0, [], viewportWidth: 640,
            new WaveformTimelineMetrics(RowDurationSeconds: 5.0, OverlapSeconds: 0.5));
        var newModel = WaveformTimelineLayout.Build(20.0, [], viewportWidth: 640,
            new WaveformTimelineMetrics(RowDurationSeconds: 4.0, OverlapSeconds: 0.5));

        // アンカー時刻10.0秒は旧の行2（10〜15秒、上端252）の開始境界で、
        // 新では行2（8〜12秒、上端252）に含まれる。行の上端が同じためスクロールは変わらない。
        // 旧スクロール252・画面Y30（コンテンツY282）では新しいスクロールも252。
        var scroll = WaveformTimelineLayout.ComputeAnchoredScrollOffset(
            oldModel, newModel, anchorTime: 10.0, anchorContentY: 282, anchorScreenY: 30, viewportHeight: 200);

        Assert.Equal(252, scroll);
    }

    [Fact]
    public void AmplitudePointYMatchesLegacyCalculationAtScaleOne()
    {
        // 手計算: bounds の上端20・高さ76では中心Yは 20 + 38 = 58、基準振幅は 38 - 2 = 36。
        // 倍率1.0では従来式 中心Y - ピーク * 36 と一致する。
        var bounds = new Rectangle(10, 20, 100, 76);

        Assert.Equal(40f, WaveformRenderer.ComputePointY(bounds, 0.5f, 1.0), 3);   // 58 - 18 = 40
        Assert.Equal(76f, WaveformRenderer.ComputePointY(bounds, -0.5f, 1.0), 3);  // 58 + 18 = 76
        Assert.Equal(22f, WaveformRenderer.ComputePointY(bounds, 1.0f, 1.0), 3);   // 58 - 36 = 22（上端+2）
        Assert.Equal(94f, WaveformRenderer.ComputePointY(bounds, -1.0f, 1.0), 3);  // 58 + 36 = 94（下端-2）
        Assert.Equal(42.88f, WaveformRenderer.ComputePointY(bounds, 0.42f, 1.0), 3); // 58 - 15.12 = 42.88
        Assert.Equal(58f, WaveformRenderer.ComputePointY(bounds, 0f, 1.0), 3);
    }

    [Fact]
    public void AmplitudePointYScalesAndClipsToBounds()
    {
        var bounds = new Rectangle(10, 20, 100, 76);

        // 手計算: 倍率2ではピーク0.25が 58 - 0.25 * 36 * 2 = 58 - 18 = 40。
        Assert.Equal(40f, WaveformRenderer.ComputePointY(bounds, 0.25f, 2.0), 3);
        // 倍率8ではピーク0.5が 58 - 144 = -86 となり、上端20で切り取られる。
        Assert.Equal(20f, WaveformRenderer.ComputePointY(bounds, 0.5f, 8.0), 3);
        // 倍率8ではピーク-0.5が 58 + 144 = 202 となり、下端96で切り取られる。
        Assert.Equal(96f, WaveformRenderer.ComputePointY(bounds, -0.5f, 8.0), 3);
        // ピーク0は倍率によらず中心58のままである。
        Assert.Equal(58f, WaveformRenderer.ComputePointY(bounds, 0f, 8.0), 3);
        // 倍率0.5ではピーク1.0が 58 - 18 = 40 になる。
        Assert.Equal(40f, WaveformRenderer.ComputePointY(bounds, 1.0f, 0.5), 3);
    }

    [Fact]
    public void PanelZoomOperationsApplyFactorsAndClamps()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var panel = new WaveformPanel { Size = new Size(800, 400) };

                Assert.Equal(5.0, panel.RowDurationSeconds, 6);
                panel.ZoomIn();
                Assert.Equal(4.0, panel.RowDurationSeconds, 6); // 5 / 1.25
                panel.ZoomOut();
                Assert.Equal(5.0, panel.RowDurationSeconds, 6); // 4 * 1.25
                panel.ZoomOut();
                Assert.Equal(6.25, panel.RowDurationSeconds, 6); // 5 * 1.25
                panel.ResetZoom();
                Assert.Equal(5.0, panel.RowDurationSeconds, 6);

                panel.RowDurationSeconds = 0.1;
                Assert.Equal(AppSettings.MinWaveformRowDurationSeconds, panel.RowDurationSeconds, 6);
                panel.RowDurationSeconds = 100.0;
                Assert.Equal(AppSettings.MaxWaveformRowDurationSeconds, panel.RowDurationSeconds, 6);

                Assert.Equal(1.0, panel.AmplitudeScale, 6);
                panel.ZoomAmplitudeIn();
                Assert.Equal(1.25, panel.AmplitudeScale, 6);
                panel.ZoomAmplitudeOut();
                Assert.Equal(1.0, panel.AmplitudeScale, 6);
                panel.AmplitudeScale = 100.0;
                Assert.Equal(AppSettings.MaxWaveformAmplitudeScale, panel.AmplitudeScale, 6);
                panel.AmplitudeScale = 0.1;
                Assert.Equal(AppSettings.MinWaveformAmplitudeScale, panel.AmplitudeScale, 6);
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
    public void HalfSecondRowPassesThroughWheelMathSetterAndLayout()
    {
        // 0.5秒行の制限はホイール側の倍率計算、RowDurationSeconds の setter、
        // レイアウト構築の3か所にある。3か所すべてを通して0.5秒が有効になることを確認する。
        // 手計算: ホイール11段階拡大では 5 / 1.25^11 = 0.429... となり、下限0.5へ寄せられる。
        var wheelZoomed = WaveformTimelineLayout.ComputeZoomedRowDuration(5.0, steps: 11);
        Assert.Equal(0.5, wheelZoomed, 6);

        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var samples = Enumerable.Range(0, 8000 * 8)
                    .Select(index => (short)(Math.Sin(2 * Math.PI * 220 * index / 8000) * 18000))
                    .ToArray();
                var wave = LoadTemporaryWave(samples, 8000);

                using var panel = new WaveformPanel { Size = new Size(800, 400) };
                panel.RowDurationSeconds = wheelZoomed;
                Assert.Equal(0.5, panel.RowDurationSeconds, 6);

                panel.SetWave(wave);
                Assert.Equal(0.5, panel.CurrentLayout.RowDurationSeconds, 6);
                // 手計算: 8秒 / 0.5秒 = 16行。重なりは 0.5 * 0.4 = 0.2秒へ寄せられ、表示範囲は0.9秒。
                Assert.Equal(16, panel.CurrentLayout.Rows.Count);
                Assert.Equal(0.9, panel.CurrentLayout.Rows[0].ViewEndSeconds - panel.CurrentLayout.Rows[0].ViewStartSeconds, 6);

                // ホイール経路（ZoomBySteps）でも同じ下限で止まる。
                panel.RowDurationSeconds = 5.0;
                panel.ZoomBySteps(11);
                Assert.Equal(0.5, panel.RowDurationSeconds, 6);
                Assert.Equal(16, panel.CurrentLayout.Rows.Count);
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
    public void SplitterDistanceClampsDisplayButRestoresDesiredPosition()
    {
        // 手計算: 最小サイズは Panel1 が96、Panel2 が160。
        // 利用可能高さ400では表示位置の上限は 400 - 160 = 240。
        // 希望位置300の表示位置は240へ寄せられるが、希望位置300自体は変わらない。
        const int desired = 300;
        Assert.Equal(240, AudioCutView.ComputeSplitterDistance(desired, availableHeight: 400, panel1MinSize: 96, panel2MinSize: 160));
        // 利用可能高さ600では上限が440となり、表示位置は希望位置300へ復帰する。
        Assert.Equal(300, AudioCutView.ComputeSplitterDistance(desired, availableHeight: 600, panel1MinSize: 96, panel2MinSize: 160));
        // 希望位置が最小サイズ未満の場合は96へ寄せられる。
        Assert.Equal(96, AudioCutView.ComputeSplitterDistance(50, availableHeight: 600, panel1MinSize: 96, panel2MinSize: 160));
        // 利用可能高さが最小サイズの合計256ちょうどの場合は96になる。
        Assert.Equal(96, AudioCutView.ComputeSplitterDistance(118, availableHeight: 256, panel1MinSize: 96, panel2MinSize: 160));
        // 希望位置118は通常の高さではそのまま表示される。
        Assert.Equal(118, AudioCutView.ComputeSplitterDistance(118, availableHeight: 600, panel1MinSize: 96, panel2MinSize: 160));
    }

    [Fact]
    public void Panel1MinSizeKeepsLyricInputVisibleWhenToolbarWraps()
    {
        // 手計算: 9pt・1段ツールバー高さ40、ヘッダー26、歌詞最低40、余白6 → 112。
        Assert.Equal(112, AudioCutView.ComputePanel1MinSize(toolbarHeight: 40, headerHeight: 26, lyricMinHeight: 40, verticalPadding: 6));
        // 2段（74）→ 146。希望位置118でも表示位置は146へ押し上げられ、歌詞欄は 146-74-26-6=40 を保つ。
        Assert.Equal(146, AudioCutView.ComputePanel1MinSize(toolbarHeight: 74, headerHeight: 26, lyricMinHeight: 40, verticalPadding: 6));
        Assert.Equal(146, AudioCutView.ComputeSplitterDistance(118, availableHeight: 600, panel1MinSize: 146, panel2MinSize: 160));
        // 14pt・3段（156）、ヘッダー40、歌詞最低62、余白6 → 264。歌詞欄は 264-156-40-6=62 を保つ。
        Assert.Equal(264, AudioCutView.ComputePanel1MinSize(toolbarHeight: 156, headerHeight: 40, lyricMinHeight: 62, verticalPadding: 6));
        // 小さい場合は従来の下限96を下回らない。
        Assert.Equal(96, AudioCutView.ComputePanel1MinSize(toolbarHeight: 10, headerHeight: 10, lyricMinHeight: 10, verticalPadding: 6));
    }

    [Fact]
    public void PitchPreviewPanelAmplitudeScaleClampsToRange()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var panel = new AudioPitchPreviewPanel { Size = new Size(640, 300) };

                Assert.Equal(1.0, panel.AmplitudeScale, 6);
                panel.AmplitudeScale = 2.0;
                Assert.Equal(2.0, panel.AmplitudeScale, 6);
                panel.AmplitudeScale = 100.0;
                Assert.Equal(AppSettings.MaxWaveformAmplitudeScale, panel.AmplitudeScale, 6);
                panel.AmplitudeScale = 0.1;
                Assert.Equal(AppSettings.MinWaveformAmplitudeScale, panel.AmplitudeScale, 6);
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

    private static WaveFile LoadTemporaryWave(short[] samples, int sampleRate)
    {
        var pcmBytes = new byte[samples.Length * sizeof(short)];
        for (var i = 0; i < samples.Length; i++)
            BinaryPrimitives.WriteInt16LittleEndian(pcmBytes.AsSpan(i * sizeof(short), sizeof(short)), samples[i]);

        var path = Path.Combine(Path.GetTempPath(), $"otoshelf-zoom-{Guid.NewGuid():N}.wav");
        try
        {
            using (var stream = File.Create(path))
            using (var writer = new BinaryWriter(stream, Encoding.ASCII))
            {
                writer.Write(Encoding.ASCII.GetBytes("RIFF"));
                writer.Write((uint)(36 + pcmBytes.Length));
                writer.Write(Encoding.ASCII.GetBytes("WAVE"));
                writer.Write(Encoding.ASCII.GetBytes("fmt "));
                writer.Write(16u);
                writer.Write((ushort)1);
                writer.Write((ushort)1);
                writer.Write(sampleRate);
                writer.Write(sampleRate * 2);
                writer.Write((ushort)2);
                writer.Write((ushort)16);
                writer.Write(Encoding.ASCII.GetBytes("data"));
                writer.Write((uint)pcmBytes.Length);
                writer.Write(pcmBytes);
            }

            return WaveFile.Load(path);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}
