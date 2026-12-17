using System.Reflection;
using OtoShelf;
using OtoShelf.Audio;
using OtoShelf.Models;

namespace OtoShelf.Tests;

/// <summary>
/// 非同期統一（項目4-3）のテスト。
/// 期待値は手計算に基づく。再入防止では、読み込み中の2回目の開始で
/// 読み込み回数が1回に止まること。StyleInput では、2回呼んでも描画ハンドラーが
/// 1回だけ付き、未選択時の描画色が入力背景色 (24,26,40)、
/// 選択時の描画色が選択背景色 (58,78,120) になること。
/// </summary>
[Collection("UI")]
public sealed class AsyncUnificationTests
{
    [Fact]
    public async Task ProjectLoadGatePreventsSecondConcurrentStart()
    {
        var gate = new SingleFlightGate();
        var loadCount = 0;
        using var release = new ManualResetEventSlim(false);

        async Task Operation()
        {
            Interlocked.Increment(ref loadCount);
            await Task.Run(() => release.Wait(TimeSpan.FromSeconds(10)));
        }

        var first = ProjectLoadGate.TryRunProjectLoadExclusiveAsync(gate, Operation);
        var second = ProjectLoadGate.TryRunProjectLoadExclusiveAsync(gate, Operation);

        // 2回目の開始は実行されず、読み込み回数は1回のままである。
        Assert.False(await second);
        Assert.Equal(1, loadCount);
        Assert.True(gate.IsRunning);

        release.Set();
        Assert.True(await first);
        Assert.Equal(1, loadCount);
        Assert.False(gate.IsRunning);

        // 完了後は再度実行できる（読み込み回数は2回になる）。
        Assert.True(await ProjectLoadGate.TryRunProjectLoadExclusiveAsync(gate, Operation));
        Assert.Equal(2, loadCount);
    }

    [Fact]
    public async Task ProjectLoadGateReleasesAfterException()
    {
        var gate = new SingleFlightGate();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => ProjectLoadGate.TryRunProjectLoadExclusiveAsync(
                gate,
                () => throw new InvalidOperationException("読み込み失敗")));

        Assert.False(gate.IsRunning);
        Assert.True(await ProjectLoadGate.TryRunProjectLoadExclusiveAsync(gate, () => Task.CompletedTask));
    }

    [Fact]
    public async Task LoadProjectInBackgroundRunsOffCallerThreadAndReturnsResult()
    {
        var expected = new ProjectLoadResult(new OnsoProject(), ImportedFromNativeJson: false);
        var callerThreadId = Environment.CurrentManagedThreadId;
        var loadThreadId = -1;

        var result = await ProjectLoadGate.LoadProjectInBackgroundAsync(
            "dummy.json",
            _ =>
            {
                loadThreadId = Environment.CurrentManagedThreadId;
                return expected;
            },
            () => false);

        Assert.Same(expected, result);
        Assert.NotEqual(callerThreadId, loadThreadId);
    }

    [Fact]
    public async Task LoadProjectInBackgroundDiscardsResultWhenDisposed()
    {
        var expected = new ProjectLoadResult(new OnsoProject(), ImportedFromNativeJson: false);

        var result = await ProjectLoadGate.LoadProjectInBackgroundAsync(
            "dummy.json",
            _ => expected,
            () => true);

        Assert.Null(result);
    }

    [Fact]
    public async Task LoadProjectInBackgroundPropagatesLoadException()
    {
        await Assert.ThrowsAsync<IOException>(
            () => ProjectLoadGate.LoadProjectInBackgroundAsync(
                "dummy.json",
                _ => throw new IOException("読み込み失敗"),
                () => false));
    }

    [Fact]
    public async Task LoadProjectInBackgroundLoadsRealProjectFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"otoshelf-load-{Guid.NewGuid():N}.json");
        try
        {
            // 空のJSONオブジェクトは音素0件・音源0件のプロジェクトとして読み込める。
            await File.WriteAllTextAsync(path, "{}");

            var result = await ProjectLoadGate.LoadProjectInBackgroundAsync(
                path,
                ProjectFileStore.Load,
                () => false);

            Assert.NotNull(result);
            Assert.False(result!.ImportedFromNativeJson);
            Assert.Empty(result.Project.Phonemes);
            Assert.Empty(result.Project.AudioSources);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public async Task ScanAvailableSourcesRunsThroughBackgroundWork()
    {
        var project = new OnsoProject();
        // 存在しないフォルダー1件では、音源0件・警告1件になる。
        project.AudioFolders.Add(
            Path.Combine(Path.GetTempPath(), $"otoshelf-missing-{Guid.NewGuid():N}"));

        var (sources, warnings) = await BackgroundWork.RunAsync(
            token => AudioSourceAutoRelinker.ScanAvailableSources(project, token));

        Assert.Empty(sources);
        Assert.Single(warnings);
    }

    [Fact]
    public void StyleInputTwiceDoesNotDuplicateComboBoxDrawHandler()
    {
        RunSta(() =>
        {
            using var combo = new ComboBox();
            combo.Items.AddRange(["16-bit", "24-bit"]);
            UiControlHelpers.StyleInput(combo);
            UiControlHelpers.StyleInput(combo);

            Assert.Equal(DrawMode.OwnerDrawFixed, combo.DrawMode);
            Assert.Equal(FlatStyle.Flat, combo.FlatStyle);

            // 未選択の描画では入力背景色 (24,26,40) で塗られる。
            Assert.Equal(Color.FromArgb(24, 26, 40), DrawAndSample(combo, DrawItemState.None));
            // 選択状態の描画では選択背景色 (58,78,120) で塗られる。
            Assert.Equal(Color.FromArgb(58, 78, 120), DrawAndSample(combo, DrawItemState.Selected));

            // ハンドラーを1回外すと描かなくなる。二重に付いていれば残って描かれる。
            // 名前付き色と FromArgb の同値色は Color 比較で一致しないため ARGB 値で比べる。
            combo.DrawItem -= UiControlHelpers.OnComboBoxDrawItem;
            Assert.Equal(Color.Magenta.ToArgb(), DrawAndSample(combo, DrawItemState.None).ToArgb());
        });
    }

    [Fact]
    public void ImportNativeProjectCoreReplacesProjectAndMarksDirty()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"otoshelf-import-gate-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var jsonPath = Path.Combine(directory, "native.json");
        const string json = """
            {
              "Version": "1.3.1",
              "Name": "fixture",
              "SongData": [
                {
                  "Path": "voice.wav",
                  "PlayTime": 2000,
                  "SamplingRate": 48000,
                  "Lyric": "きゃ",
                  "Children": [
                    { "Name": "きゃ", "StartTime": 125, "EndTime": 250 }
                  ]
                }
              ]
            }
            """;
        File.WriteAllText(jsonPath, json, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        try
        {
            RunSta(() =>
            {
                using var form = new MainForm();
                form.CreateControl();
                var sessionField = typeof(MainForm).GetField("session", BindingFlags.NonPublic | BindingFlags.Instance);
                Assert.NotNull(sessionField);
                var session = Assert.IsType<ProjectSession>(sessionField!.GetValue(form));

                var importCore = typeof(MainForm).GetMethod(
                    "ImportNativeProjectCoreAsync",
                    BindingFlags.NonPublic | BindingFlags.Instance);
                Assert.NotNull(importCore);
                var task = Assert.IsAssignableFrom<Task>(importCore!.Invoke(form, [jsonPath]));
                // UIスレッドへの継続を処理しながら完了を待つ。
                var deadline = DateTime.UtcNow.AddSeconds(30);
                while (!task.IsCompleted && DateTime.UtcNow < deadline)
                {
                    Application.DoEvents();
                    Thread.Sleep(10);
                }

                Assert.True(task.IsCompleted, "Import did not finish within 30 seconds.");
                task.GetAwaiter().GetResult();
                Assert.Equal("fixture", session.Project.Name);
                Assert.Single(session.Project.Phonemes);
                Assert.True(session.IsDirty);

                // 新規作成でもプロジェクトが差し替わり、未保存状態は残らない。
                var createNew = typeof(MainForm).GetMethod(
                    "CreateNewCharacter",
                    BindingFlags.NonPublic | BindingFlags.Instance);
                Assert.NotNull(createNew);
                // 未保存確認で止まらないよう、先に保存済み状態へ戻す。
                session.IsDirty = false;
                createNew!.Invoke(form, null);
                Assert.Empty(session.Project.Phonemes);
                Assert.False(session.IsDirty);
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static Color DrawAndSample(ComboBox combo, DrawItemState state)
    {
        using var bitmap = new Bitmap(120, 20);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.Clear(Color.Magenta);
        var onDrawItem = typeof(ComboBox).GetMethod(
            "OnDrawItem",
            BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(onDrawItem);
        var args = new DrawItemEventArgs(
            graphics,
            combo.Font,
            new Rectangle(0, 0, 120, 20),
            0,
            state);
        onDrawItem!.Invoke(combo, [args]);
        // 文字の右側のピクセルを読む（文字は左寄せで描かれる）。
        return bitmap.GetPixel(115, 10);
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
