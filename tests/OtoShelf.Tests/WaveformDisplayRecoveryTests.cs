using System.Buffers.Binary;
using System.Reflection;
using System.Text;
using OtoShelf;
using OtoShelf.Audio;
using OtoShelf.Models;

namespace OtoShelf.Tests;

/// <summary>
/// 波形が表示されない場合の修正（項目3）の回帰テスト。
/// 手計算の根拠: 8秒の波形、1段幅5秒、オーバーラップ0.5秒では段の進みは4.5秒で、
/// 段の開始時刻は0秒と4.5秒の2段になる。音素は各段のバーとして現れるため、
/// バーの音素IDの種類数は登録した音素数と一致する。
/// サムネイル失敗は更新日時とサイズの組で判定し、上限は256件である。
/// </summary>
[Collection("UI")]
public sealed class WaveformDisplayRecoveryTests
{
    [Fact]
    public void InvalidSizeDefersLayoutUntilSizeBecomesValid()
    {
        var wave = LoadTemporaryWave(8.0);
        var phonemes = new[]
        {
            new PhonemeEntry { Pronunciation = "あ", StartSeconds = 0.4, EndSeconds = 1.1, PitchMidi = 69 }
        };

        RunSta(() =>
        {
            using var host = new Form { AutoScaleMode = AutoScaleMode.None, ClientSize = new Size(900, 400) };
            using var panel = new WaveformPanel { MinimumSize = Size.Empty, Size = Size.Empty };
            host.Controls.Add(panel);
            var intendedClientSize = host.ClientSize;
            host.Show();
            host.ClientSize = intendedClientSize;
            panel.Size = Size.Empty;

            panel.SetWave(wave);
            panel.SetPhonemes(phonemes, phonemes[0].Id);

            // サイズ0では空レイアウトになるが、保留は消費されない。
            Assert.True(panel.HasPendingLayout);
            Assert.Empty(panel.CurrentLayout.Rows);
            panel.FlushPendingLayout();
            Assert.True(panel.HasPendingLayout);

            // サイズが有効になると保留分が再構築され、2段・音素1件分のバーが出る。
            panel.Size = new Size(800, 320);
            panel.FlushPendingLayout();
            Assert.False(panel.HasPendingLayout);
            Assert.Equal(2, panel.CurrentLayout.Rows.Count);
            Assert.Equal(1, CountDistinctBarEntries(panel));

            // 音源なし（ClearWave）の空表示は正当な表示で、保留は残らない。
            panel.Size = Size.Empty;
            panel.ClearWave();
            Assert.False(panel.HasPendingLayout);
            Assert.Empty(panel.CurrentLayout.Rows);

            // 非表示中にサイズが変わった場合も、表示時点で再構築される。
            panel.SetWave(wave);
            panel.SetPhonemes(phonemes, phonemes[0].Id);
            Assert.True(panel.HasPendingLayout);
            panel.Visible = false;
            panel.Size = new Size(800, 320);
            panel.Visible = true;
            Assert.False(panel.HasPendingLayout);
            Assert.Equal(2, panel.CurrentLayout.Rows.Count);
        });
    }

    [Fact]
    public void ShowPageToAudioCutRebuildsTimelineEvenWithoutDirtyFlag()
    {
        var path = WriteTemporaryWaveFile(8.0);
        var step = "init";
        try
        {
            RunSta(() =>
            {
                step = "new-mainform";
                using var form = new MainForm();
                form.AutoScaleMode = AutoScaleMode.None;
                var intendedClientSize = form.ClientSize;
                step = "show";
                form.Show();
                step = "resize-layout";
                form.ClientSize = intendedClientSize;
                form.PerformLayout();

                step = "reflect";
                var session = (ProjectSession)typeof(MainForm)
                    .GetField("session", BindingFlags.NonPublic | BindingFlags.Instance)!
                    .GetValue(form)!;
                var cutView = (AudioCutView)typeof(MainForm)
                    .GetField("cutView", BindingFlags.NonPublic | BindingFlags.Instance)!
                    .GetValue(form)!;

                step = "load-wave";
                var wave = WaveFile.Load(path);
                session.Project.AudioSources.Add(new AudioSourceInfo
                {
                    OriginalPath = path,
                    ResolvedPath = path,
                    FileName = Path.GetFileName(path)
                });
                session.ActiveAudioPath = path;
                session.Wave = wave;
                cutView.SetWave(wave);

                var first = new PhonemeEntry
                {
                    Pronunciation = "あ",
                    SourceAudioPath = path,
                    StartSeconds = 0.4,
                    EndSeconds = 1.1,
                    PitchMidi = 69
                };
                session.Project.Phonemes.Add(first);
                step = "refresh-timeline";
                cutView.RefreshAudioCutTimeline(null);

                var waveform = Descendants(form).OfType<WaveformPanel>().Single();
                Assert.Equal(1, CountDistinctBarEntries(waveform));

                // 再構築を伴わない変更（変更フラグ経路を通らない追加）でも、
                // Audio Cut へ戻った時点でタイムラインが再構築される。
                session.Project.Phonemes.Add(new PhonemeEntry
                {
                    Pronunciation = "い",
                    SourceAudioPath = path,
                    StartSeconds = 2.0,
                    EndSeconds = 2.6,
                    PitchMidi = 71
                });

                step = "switch-to-lyric";
                Descendants(form).OfType<Button>().Single(button => button.Text == "Lyric Table").PerformClick();
                step = "switch-to-cut";
                Descendants(form).OfType<Button>().Single(button => button.Text == "Audio Cut").PerformClick();
                step = "perform-layout";
                form.PerformLayout();

                step = "assert";
                Assert.Equal(2, waveform.CurrentLayout.Rows.Count);
                Assert.Equal(2, CountDistinctBarEntries(waveform));
                step = "dispose";
            }, () => step);
            step = "done";
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void ThumbnailFailureRetriesOnlyWhenFileStateChangesOrAfterClear()
    {
        var cache = new ThumbnailFailureCache();
        var writeUtc = new DateTime(2026, 12, 15, 0, 0, 0, DateTimeKind.Utc);

        // 記録がない間は再試行する。
        Assert.True(cache.ShouldRetry("a.wav", writeUtc, 100));

        cache.RecordFailure("a.wav", writeUtc, 100, "error");
        // 更新日時とサイズが同じ間は再試行しない。
        Assert.False(cache.ShouldRetry("a.wav", writeUtc, 100));
        Assert.True(cache.IsFailureCurrent("a.wav", writeUtc, 100));
        // 更新日時が変われば再試行する。
        Assert.True(cache.ShouldRetry("a.wav", writeUtc.AddSeconds(1), 100));
        // サイズが変われば再試行する。
        Assert.True(cache.ShouldRetry("a.wav", writeUtc, 101));
        // 別のファイルの失敗は影響しない。
        Assert.True(cache.ShouldRetry("b.wav", writeUtc, 100));

        // 古くなった記録は取り除かれ、エラー表示にも使われない。
        cache.RemoveIfStale("a.wav", writeUtc.AddSeconds(1), 100);
        Assert.False(cache.TryGetCurrentError("a.wav", writeUtc, 100, out _));
        Assert.Equal(0, cache.Count);

        // 再スキャン相当の全消去で再試行できる。
        cache.RecordFailure("a.wav", writeUtc, 100, "error");
        cache.Clear();
        Assert.True(cache.ShouldRetry("a.wav", writeUtc, 100));
    }

    [Fact]
    public void ThumbnailFailureCacheKeepsAtMost256Entries()
    {
        var cache = new ThumbnailFailureCache();
        var writeUtc = new DateTime(2026, 12, 15, 0, 0, 0, DateTimeKind.Utc);

        for (var index = 0; index < 257; index++)
            cache.RecordFailure($"file{index}.wav", writeUtc, 100, "error");

        // 257件目で最古の1件が押し出され、保持は256件のままになる。
        Assert.Equal(256, cache.Count);
        Assert.True(cache.ShouldRetry("file0.wav", writeUtc, 100));
        Assert.False(cache.ShouldRetry("file256.wav", writeUtc, 100));

        // 同じファイルの再記録では件数は増えない。
        cache.RecordFailure("file256.wav", writeUtc, 100, "error2");
        Assert.Equal(256, cache.Count);
        Assert.True(cache.TryGetCurrentError("file256.wav", writeUtc, 100, out var error));
        Assert.Equal("error2", error);
    }

    private static int CountDistinctBarEntries(WaveformPanel panel) =>
        panel.CurrentLayout.Rows
            .SelectMany(row => row.Bars)
            .Select(bar => bar.Entry.Id)
            .Distinct()
            .Count();

    private static void RunSta(Action action, Func<string>? stepProvider = null)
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
        Assert.True(
            thread.Join(TimeSpan.FromSeconds(30)),
            stepProvider is null
                ? "The STA test thread did not finish within 30 seconds."
                : $"The STA test thread did not finish within 30 seconds (step={stepProvider()}).");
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

    private static WaveFile LoadTemporaryWave(double durationSeconds)
    {
        var path = WriteTemporaryWaveFile(durationSeconds);
        try
        {
            return WaveFile.Load(path);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    private static string WriteTemporaryWaveFile(double durationSeconds)
    {
        const int sampleRate = 8000;
        var sampleCount = (int)(sampleRate * durationSeconds);
        var samples = Enumerable.Range(0, sampleCount)
            .Select(index => (short)(Math.Sin(2 * Math.PI * 220 * index / sampleRate) * 18000))
            .ToArray();
        var pcmBytes = new byte[samples.Length * sizeof(short)];
        for (var i = 0; i < samples.Length; i++)
            BinaryPrimitives.WriteInt16LittleEndian(pcmBytes.AsSpan(i * sizeof(short), sizeof(short)), samples[i]);

        var path = Path.Combine(Path.GetTempPath(), $"otoshelf-waveform-recovery-{Guid.NewGuid():N}.wav");
        using var stream = File.Create(path);
        using var writer = new BinaryWriter(stream, Encoding.ASCII);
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
        return path;
    }
}
