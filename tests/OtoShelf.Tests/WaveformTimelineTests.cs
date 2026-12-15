using System.Buffers.Binary;
using System.Text;
using OtoShelf.Audio;
using OtoShelf.Models;

namespace OtoShelf.Tests;

public sealed class WaveformTimelineTests
{
    [Fact]
    public void BuildsWrappedRowsWithLeftAndRightOverlapRegions()
    {
        var metrics = new WaveformTimelineMetrics(RowDurationSeconds: 5.0, OverlapSeconds: 0.5);
        var model = WaveformTimelineLayout.Build(12.0, [], viewportWidth: 640, metrics);

        Assert.Equal(3, model.Rows.Count);
        Assert.Equal(0.0, model.Rows[0].CoreStartSeconds, 6);
        Assert.Equal(5.0, model.Rows[0].CoreEndSeconds, 6);
        Assert.Equal(-0.5, model.Rows[0].ViewStartSeconds, 6);
        Assert.Equal(5.5, model.Rows[0].ViewEndSeconds, 6);

        Assert.Equal(5.0, model.Rows[1].CoreStartSeconds, 6);
        Assert.Equal(10.0, model.Rows[1].CoreEndSeconds, 6);
        Assert.Equal(4.5, model.Rows[1].ViewStartSeconds, 6);
        Assert.Equal(10.5, model.Rows[1].ViewEndSeconds, 6);
        Assert.True(model.Rows[1].LeftOverlapBounds.Width > 0);
        Assert.True(model.Rows[1].RightOverlapBounds.Width > 0);

        var x = WaveformTimelineLayout.TimeToX(model.Rows[1], 7.25);
        var roundTrip = WaveformTimelineLayout.XToTime(model.Rows[1], x, model.DurationSeconds);
        Assert.InRange(roundTrip, 7.20, 7.30);
    }

    [Fact]
    public void AssignsOverlappingPhonemesToSeparateLanesWithoutDroppingData()
    {
        var first = new PhonemeEntry { Pronunciation = "あ", StartSeconds = 1.0, EndSeconds = 2.0, PitchMidi = 69 };
        var overlap = new PhonemeEntry { Pronunciation = "か", StartSeconds = 1.2, EndSeconds = 1.8, PitchMidi = 71 };
        var contiguous = new PhonemeEntry { Pronunciation = "さ", StartSeconds = 2.0, EndSeconds = 2.5, PitchMidi = 72 };

        var model = WaveformTimelineLayout.Build(4.0, [first, overlap, contiguous], viewportWidth: 700);
        var row = Assert.Single(model.Rows);

        Assert.Equal(2, row.LaneCount);
        Assert.Equal(3, row.Bars.Count);
        Assert.Equal(0, row.Bars.Single(bar => bar.Entry.Id == first.Id).LaneIndex);
        Assert.Equal(1, row.Bars.Single(bar => bar.Entry.Id == overlap.Id).LaneIndex);
        Assert.Equal(0, row.Bars.Single(bar => bar.Entry.Id == contiguous.Id).LaneIndex);
    }

    [Fact]
    public void ClipsCrossRowPhonemesAndExposesOnlyVisibleBoundaryHandles()
    {
        var metrics = new WaveformTimelineMetrics(RowDurationSeconds: 5.0, OverlapSeconds: 0.5);
        var shortCross = new PhonemeEntry { Pronunciation = "き", StartSeconds = 4.8, EndSeconds = 5.3 };
        var wideCross = new PhonemeEntry { Pronunciation = "し", StartSeconds = 4.2, EndSeconds = 6.0 };

        var model = WaveformTimelineLayout.Build(8.0, [shortCross, wideCross], viewportWidth: 720, metrics);
        Assert.Equal(2, model.Rows.Count);

        var row0Short = model.Rows[0].Bars.Single(bar => bar.Entry.Id == shortCross.Id);
        var row1Short = model.Rows[1].Bars.Single(bar => bar.Entry.Id == shortCross.Id);
        Assert.False(row0Short.LeftHandleRect.IsEmpty);
        Assert.False(row0Short.RightHandleRect.IsEmpty);
        Assert.False(row1Short.LeftHandleRect.IsEmpty);
        Assert.False(row1Short.RightHandleRect.IsEmpty);

        var row0Wide = model.Rows[0].Bars.Single(bar => bar.Entry.Id == wideCross.Id);
        var row1Wide = model.Rows[1].Bars.Single(bar => bar.Entry.Id == wideCross.Id);
        Assert.False(row0Wide.LeftHandleRect.IsEmpty);
        Assert.True(row0Wide.RightHandleRect.IsEmpty);
        Assert.True(row1Wide.LeftHandleRect.IsEmpty);
        Assert.False(row1Wide.RightHandleRect.IsEmpty);
    }

    [Fact]
    public void PrioritizesSelectedPhonemeHandlesDuringHitTesting()
    {
        var lower = new PhonemeEntry { Pronunciation = "あ", StartSeconds = 1.0, EndSeconds = 2.0 };
        var upper = new PhonemeEntry { Pronunciation = "い", StartSeconds = 1.0, EndSeconds = 2.0 };

        var model = WaveformTimelineLayout.Build(4.0, [lower, upper], viewportWidth: 700);
        var row = Assert.Single(model.Rows);
        var lowerBar = row.Bars.Single(bar => bar.Entry.Id == lower.Id);
        var rightEdgePoint = new Point(lowerBar.BarRect.Right - 1, lowerBar.BarRect.Top + lowerBar.BarRect.Height / 2);

        var hit = WaveformTimelineLayout.HitTest(model, rightEdgePoint, lower.Id);

        Assert.Equal(TimelineHitKind.BarRightHandle, hit.Kind);
        Assert.Same(lower, hit.Entry);
    }

    [Fact]
    public void FormatsPhonemeLabelsWithNoteNames()
    {
        var withLabel = new PhonemeEntry { Pronunciation = "か", PitchLabel = "D5", PitchMidi = 74 };
        var withMidiOnly = new PhonemeEntry { Pronunciation = "し", PitchMidi = 69 };

        Assert.Equal("か D5", WaveformTimelineLayout.FormatBarLabel(withLabel));
        Assert.Equal("し A4", WaveformTimelineLayout.FormatBarLabel(withMidiOnly));
    }

    [Fact]
    public void RendersWrappedWaveformAndPhonemeBarsAcrossResizes()
    {
        const int sampleRate = 8000;
        var samples = Enumerable.Range(0, sampleRate * 8)
            .Select(index => (short)(Math.Sin(2 * Math.PI * 220 * index / sampleRate) * 18000))
            .ToArray();
        var wave = LoadTemporaryWave(samples, sampleRate);
        var phonemes = new[]
        {
            new PhonemeEntry { Pronunciation = "あ", StartSeconds = 0.4, EndSeconds = 1.1, PitchMidi = 69, CueSeconds = 0.5 },
            new PhonemeEntry { Pronunciation = "い", StartSeconds = 0.8, EndSeconds = 1.6, PitchMidi = 71, IsFavorite = true },
            new PhonemeEntry { Pronunciation = "う", StartSeconds = 4.8, EndSeconds = 5.3, PitchMidi = 72 }
        };

        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var panel = new WaveformPanel { Size = new Size(800, 320), RowDurationSeconds = 5.0 };
                panel.SetWave(wave);
                panel.SetPhonemes(phonemes, phonemes[0].Id);
                panel.SetSelection(0.4, 1.1);

                Assert.Equal(2, panel.CurrentLayout.Rows.Count);
                Assert.Equal(2, panel.CurrentLayout.Rows[0].LaneCount);

                using var bitmap = new Bitmap(panel.Width, panel.Height);
                panel.DrawToBitmap(bitmap, new Rectangle(Point.Empty, panel.Size));

                panel.Size = new Size(480, 180);

                // リサイズ直後は合流タイマー待ちでも、描画前に保留レイアウトが確定する。
                // タイマー経過に依存せず、描画後のレイアウトが新しいサイズで構築されていることを確認する。
                using var resizedBitmap = new Bitmap(panel.Width, panel.Height);
                panel.DrawToBitmap(resizedBitmap, new Rectangle(Point.Empty, panel.Size));

                Assert.False(panel.HasPendingLayout);
                var expectedMetrics = WaveformTimelineMetrics.ForFontHeight(panel.Font.Height, 5.0, 0.5);
                // 全体高さは幅に依存しないため、スクロールバー幅の実測なしに手計算と一致する。
                Assert.Equal(
                    WaveformTimelineLayout.EstimateTotalHeight(wave.DurationSeconds, phonemes, expectedMetrics),
                    panel.CurrentLayout.TotalHeight);
                // 高さ 180 では全体高さが収まらないためスクロールバー分だけ表示幅が狭くなる。
                Assert.True(panel.CurrentLayout.TotalHeight > panel.Height);
                Assert.InRange(panel.CurrentLayout.ViewportWidth, 400, 479);
                Assert.Equal(2, panel.CurrentLayout.Rows.Count);
                foreach (var row in panel.CurrentLayout.Rows)
                {
                    Assert.Equal(panel.CurrentLayout.ViewportWidth - expectedMetrics.HorizontalPadding * 2, row.WaveformBounds.Width);
                    foreach (var bar in row.Bars)
                    {
                        Assert.InRange(bar.BarRect.Left, row.WaveformBounds.Left, row.WaveformBounds.Right);
                        Assert.InRange(bar.BarRect.Right, row.WaveformBounds.Left, row.WaveformBounds.Right);
                    }
                }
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
    public void BuildsMainFormAcrossMinimumAndDefaultSizesWithoutErrors()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var form = new OtoShelf.MainForm();
                form.CreateControl();
                form.Size = form.MinimumSize;
                form.PerformLayout();
                form.Size = new Size(1400, 850);
                form.PerformLayout();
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

        var path = Path.Combine(Path.GetTempPath(), $"onsoDB-timeline-{Guid.NewGuid():N}.wav");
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
