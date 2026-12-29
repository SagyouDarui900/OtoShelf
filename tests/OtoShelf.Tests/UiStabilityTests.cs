using System.Buffers.Binary;
using System.Text;
using OtoShelf;
using OtoShelf.Audio;
using OtoShelf.Models;

namespace OtoShelf.Tests;

/// <summary>
/// UI 安定化（リサイズ描画・フォント拡大・タブ順序）の回帰テスト。
/// 期待値は WaveformTimelineMetrics の導出式からの手計算に基づく。
/// 導出式: ヘッダー = max(16, フォント高さ + 1)、レーン = max(22, フォント高さ + 7)。
/// </summary>
[Collection("UI")]
public sealed class UiStabilityTests
{
    [Theory]
    [InlineData(12, 16, 22)]
    [InlineData(15, 16, 22)]
    [InlineData(19, 20, 26)]
    [InlineData(23, 24, 30)]
    [InlineData(30, 31, 37)]
    [InlineData(0, 16, 22)]
    public void FontHeightDerivationMatchesHandCalculation(int fontHeight, int expectedHeader, int expectedLane)
    {
        var metrics = WaveformTimelineMetrics.ForFontHeight(fontHeight);

        Assert.Equal(expectedHeader, metrics.RowHeaderHeight);
        Assert.Equal(expectedLane, metrics.LaneHeight);
        // 文字を含まない高さはフォントに連動させない。
        Assert.Equal(76, metrics.WaveformHeight);
        Assert.Equal(4, metrics.BarWaveformGap);
        Assert.Equal(8, metrics.RowBottomPadding);
    }

    [Fact]
    public void ReferenceFontHeightKeepsLegacyLayout()
    {
        var derived = WaveformTimelineMetrics.ForFontHeight(WaveformTimelineMetrics.ReferenceFontHeight);
        var legacy = new WaveformTimelineMetrics();

        Assert.Equal(legacy.RowHeaderHeight, derived.RowHeaderHeight);
        Assert.Equal(legacy.LaneHeight, derived.LaneHeight);
        Assert.Equal(legacy.LaneGap, derived.LaneGap);
        Assert.Equal(legacy.WaveformHeight, derived.WaveformHeight);

        // 従来メトリクスで構築したモデルと全体高さ・行境界が一致する。
        var phonemes = new[]
        {
            new PhonemeEntry { Pronunciation = "あ", StartSeconds = 0.4, EndSeconds = 1.1 },
            new PhonemeEntry { Pronunciation = "い", StartSeconds = 0.8, EndSeconds = 1.6 }
        };
        var legacyModel = WaveformTimelineLayout.Build(8.0, phonemes, viewportWidth: 640, legacy);
        var derivedModel = WaveformTimelineLayout.Build(8.0, phonemes, viewportWidth: 640, derived);
        Assert.Equal(legacyModel.TotalHeight, derivedModel.TotalHeight);
        for (var index = 0; index < legacyModel.Rows.Count; index++)
        {
            Assert.Equal(legacyModel.Rows[index].RowBounds, derivedModel.Rows[index].RowBounds);
            Assert.Equal(legacyModel.Rows[index].WaveformBounds, derivedModel.Rows[index].WaveformBounds);
        }
    }

    [Fact]
    public void EnlargedFontRowHeightsMatchHandCalculation()
    {
        // フォント高さ 23（150% 相当）: ヘッダー 24、レーン 30。
        // 1 レーン行: 24 + 30 + 4 + 76 + 8 = 142。
        // 2 レーン行: 24 + (30 * 2 + 2) + 4 + 76 + 8 = 174。
        var metrics = WaveformTimelineMetrics.ForFontHeight(23);

        var singleLane = WaveformTimelineLayout.Build(4.0, [], viewportWidth: 640, metrics);
        Assert.Equal(142, singleLane.TotalHeight);

        var overlapping = new[]
        {
            new PhonemeEntry { Pronunciation = "あ", StartSeconds = 0.4, EndSeconds = 1.1 },
            new PhonemeEntry { Pronunciation = "い", StartSeconds = 0.8, EndSeconds = 1.6 }
        };
        var twoLanes = WaveformTimelineLayout.Build(4.0, overlapping, viewportWidth: 640, metrics);
        Assert.Equal(2, twoLanes.Rows[0].LaneCount);
        Assert.Equal(174, twoLanes.TotalHeight);
        Assert.Equal(174, WaveformTimelineLayout.EstimateTotalHeight(4.0, overlapping, metrics));
    }

    [Theory]
    [InlineData(12, 320)]
    [InlineData(15, 800)]
    [InlineData(19, 480)]
    [InlineData(23, 800)]
    [InlineData(30, 1200)]
    public void LayoutInvariantsHoldAcrossFontHeightsAndWidths(int fontHeight, int viewportWidth)
    {
        var metrics = WaveformTimelineMetrics.ForFontHeight(fontHeight, rowDurationSeconds: 5.0, overlapSeconds: 0.5);
        var phonemes = new[]
        {
            new PhonemeEntry { Pronunciation = "あ", StartSeconds = 0.4, EndSeconds = 1.1 },
            new PhonemeEntry { Pronunciation = "い", StartSeconds = 0.8, EndSeconds = 1.6 },
            new PhonemeEntry { Pronunciation = "う", StartSeconds = 4.8, EndSeconds = 5.3 },
            new PhonemeEntry { Pronunciation = "え", StartSeconds = 9.9, EndSeconds = 11.0 }
        };
        var model = WaveformTimelineLayout.Build(12.0, phonemes, viewportWidth, metrics);

        Assert.Equal(3, model.Rows.Count);
        Assert.Equal(model.Rows[^1].RowBounds.Bottom, model.TotalHeight);
        Assert.Equal(model.TotalHeight, WaveformTimelineLayout.EstimateTotalHeight(12.0, phonemes, metrics));

        for (var index = 0; index < model.Rows.Count; index++)
        {
            var row = model.Rows[index];
            if (index > 0)
                Assert.Equal(model.Rows[index - 1].RowBounds.Bottom, row.RowBounds.Top);

            var headerHeight = row.BarAreaBounds.Top - row.RowBounds.Top;
            Assert.True(headerHeight >= fontHeight, $"header {headerHeight} < font {fontHeight}");
            Assert.Equal(metrics.RowHeaderHeight, headerHeight);
            Assert.Equal(row.BarAreaBounds.Bottom + metrics.BarWaveformGap, row.WaveformBounds.Top);
            Assert.True(row.WaveformBounds.Bottom <= row.RowBounds.Bottom);
            Assert.Equal(metrics.WaveformHeight, row.WaveformBounds.Height);

            foreach (var bar in row.Bars)
            {
                Assert.Equal(metrics.LaneHeight, bar.BarRect.Height);
                Assert.True(bar.BarRect.Height - 2 >= fontHeight, "bar text area must fit the font height");
                Assert.InRange(bar.BarRect.Top, row.BarAreaBounds.Top, row.BarAreaBounds.Bottom);
                Assert.InRange(bar.BarRect.Bottom, row.BarAreaBounds.Top, row.BarAreaBounds.Bottom);
                Assert.InRange(bar.BarRect.Left, row.WaveformBounds.Left, row.WaveformBounds.Right);
                Assert.InRange(bar.BarRect.Right, row.WaveformBounds.Left, row.WaveformBounds.Right);
                if (!bar.LeftHandleRect.IsEmpty)
                {
                    Assert.InRange(bar.LeftHandleRect.Left, row.RowBounds.Left, row.RowBounds.Right);
                    Assert.InRange(bar.LeftHandleRect.Right, row.RowBounds.Left, row.RowBounds.Right);
                }
                if (!bar.RightHandleRect.IsEmpty)
                {
                    Assert.InRange(bar.RightHandleRect.Left, row.RowBounds.Left, row.RowBounds.Right);
                    Assert.InRange(bar.RightHandleRect.Right, row.RowBounds.Left, row.RowBounds.Right);
                }
            }
        }
    }

    [Fact]
    public void TotalHeightGrowsMonotonicallyWithFontHeight()
    {
        var phonemes = new[]
        {
            new PhonemeEntry { Pronunciation = "あ", StartSeconds = 0.4, EndSeconds = 1.1 }
        };

        var at12 = WaveformTimelineLayout.Build(8.0, phonemes, 640, WaveformTimelineMetrics.ForFontHeight(12)).TotalHeight;
        var at15 = WaveformTimelineLayout.Build(8.0, phonemes, 640, WaveformTimelineMetrics.ForFontHeight(15)).TotalHeight;
        var at19 = WaveformTimelineLayout.Build(8.0, phonemes, 640, WaveformTimelineMetrics.ForFontHeight(19)).TotalHeight;
        var at23 = WaveformTimelineLayout.Build(8.0, phonemes, 640, WaveformTimelineMetrics.ForFontHeight(23)).TotalHeight;

        Assert.Equal(at12, at15);
        Assert.True(at19 > at15);
        Assert.True(at23 > at19);
    }

    [Fact]
    public void ResizePendingLayoutFlushesOnDemandAndOnPaint()
    {
        const int sampleRate = 8000;
        var samples = Enumerable.Range(0, sampleRate * 8)
            .Select(index => (short)(Math.Sin(2 * Math.PI * 220 * index / sampleRate) * 18000))
            .ToArray();
        var wave = LoadTemporaryWave(samples, sampleRate);
        var phonemes = new[]
        {
            new PhonemeEntry { Pronunciation = "あ", StartSeconds = 0.4, EndSeconds = 1.1, PitchMidi = 69 }
        };

        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var panel = new WaveformPanel { Size = new Size(800, 320), RowDurationSeconds = 5.0 };
                panel.SetWave(wave);
                panel.SetPhonemes(phonemes, phonemes[0].Id);
                Assert.False(panel.HasPendingLayout);
                var initialViewportWidth = panel.CurrentLayout.ViewportWidth;

                panel.Size = new Size(480, 180);
                Assert.True(panel.HasPendingLayout);
                panel.FlushPendingLayout();
                Assert.False(panel.HasPendingLayout);
                Assert.True(panel.CurrentLayout.ViewportWidth < initialViewportWidth);

                // 描画経路でもタイマー待ちなしに確定する。
                panel.Size = new Size(640, 260);
                Assert.True(panel.HasPendingLayout);
                using var bitmap = new Bitmap(panel.Width, panel.Height);
                panel.DrawToBitmap(bitmap, new Rectangle(Point.Empty, panel.Size));
                Assert.False(panel.HasPendingLayout);
                var metrics = WaveformTimelineMetrics.ForFontHeight(panel.Font.Height, 5.0, 0.5);
                Assert.Equal(
                    WaveformTimelineLayout.EstimateTotalHeight(wave.DurationSeconds, phonemes, metrics),
                    panel.CurrentLayout.TotalHeight);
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
    public void MainFormTabOrderAndAccessibleNamesAreStable()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var form = new MainForm();
                form.CreateControl();
                form.Show();
                form.PerformLayout();

                var all = Descendants(form).ToList();

                var cutNav = all.OfType<Button>().Single(button => button.Text == "Audio Cut");
                var lyricNav = all.OfType<Button>().Single(button => button.Text == "Lyric Table");
                var listNav = all.OfType<Button>().Single(button => button.Text == "Audio List");
                Assert.Equal(0, cutNav.TabIndex);
                Assert.Equal(1, lyricNav.TabIndex);
                Assert.Equal(2, listNav.TabIndex);
                Assert.False(string.IsNullOrWhiteSpace(cutNav.AccessibleName));
                Assert.False(string.IsNullOrWhiteSpace(lyricNav.AccessibleName));
                Assert.False(string.IsNullOrWhiteSpace(listNav.AccessibleName));

                // アイコンのみのボタンには読み上げ用の名前が付いている。
                var favorite = all.OfType<Button>().Single(button => button.Text == "★");
                Assert.Equal("お気に入り切り替え", favorite.AccessibleName);

                var waveform = all.OfType<WaveformPanel>().Single();
                Assert.Equal("波形タイムライン", waveform.AccessibleName);
                Assert.True(waveform.TabStop);

                // タブ移動順（コンテナごとの TabIndex 深さ優先）が操作順に一致する。
                var tabbable = TabbableInOrder(form).ToList();
                int IndexOf(string accessibleName) =>
                    tabbable.FindIndex(control => control.AccessibleName == accessibleName);
                foreach (var name in new[] { "Audio Cut画面", "音源選択", "歌詞入力", "発音", "波形タイムライン" })
                    Assert.True(IndexOf(name) >= 0, $"tabbable control '{name}' not found");
                Assert.True(IndexOf("Audio Cut画面") < IndexOf("音源選択"));
                Assert.True(IndexOf("音源選択") < IndexOf("歌詞入力"));
                Assert.True(IndexOf("歌詞入力") < IndexOf("発音"));
                Assert.True(IndexOf("発音") < IndexOf("波形タイムライン"));

                form.Hide();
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
    public void LyricTableTabOrderRunsFromFiltersToGrid()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var session = new ProjectSession();
                using var host = new Form { Size = new Size(900, 700) };
                using var view = new LyricTableView(session);
                host.Controls.Add(view);
                host.CreateControl();
                host.Show();
                host.PerformLayout();

                var tabbable = TabbableInOrder(host).ToList();
                int IndexOf(string accessibleName) =>
                    tabbable.FindIndex(control => control.AccessibleName == accessibleName);
                Assert.True(IndexOf("フリー検索") >= 0);
                Assert.True(IndexOf("フリー検索") < IndexOf("音素一覧"));

                // 詳細条件を開くと、詳細絞り込み欄がフリー検索と音素一覧の間のタブ順になる。
                Descendants(host).OfType<Button>().Single(button => button.Text == "詳細条件 ▾").PerformClick();
                tabbable = TabbableInOrder(host).ToList();
                Assert.True(IndexOf("ファイル名で絞り込み") >= 0);
                Assert.True(IndexOf("フリー検索") < IndexOf("ファイル名で絞り込み"));
                Assert.True(IndexOf("ファイル名で絞り込み") < IndexOf("音素一覧"));

                foreach (var button in Descendants(host).OfType<Button>())
                    Assert.False(string.IsNullOrWhiteSpace(button.AccessibleName), $"button '{button.Text}' has no AccessibleName");

                host.Hide();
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

    private static IEnumerable<Control> Descendants(Control root)
    {
        foreach (Control child in root.Controls)
        {
            yield return child;
            foreach (var descendant in Descendants(child))
                yield return descendant;
        }
    }

    /// <summary>WinForms のタブ移動と同じく、コンテナごとに TabIndex 順で深さ優先に辿る。</summary>
    private static IEnumerable<Control> TabbableInOrder(Control root)
    {
        foreach (var child in root.Controls.Cast<Control>().OrderBy(control => control.TabIndex))
        {
            if (!child.Visible || !child.Enabled)
                continue;
            if (child.TabStop)
                yield return child;
            foreach (var descendant in TabbableInOrder(child))
                yield return descendant;
        }
    }

    private static WaveFile LoadTemporaryWave(short[] samples, int sampleRate)
    {
        var pcmBytes = new byte[samples.Length * sizeof(short)];
        for (var i = 0; i < samples.Length; i++)
            BinaryPrimitives.WriteInt16LittleEndian(pcmBytes.AsSpan(i * sizeof(short), sizeof(short)), samples[i]);

        var path = Path.Combine(Path.GetTempPath(), $"onsoDB-ui-stability-{Guid.NewGuid():N}.wav");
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
