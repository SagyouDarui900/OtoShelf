using System.Text.Json;
using OtoShelf.Models;

namespace OtoShelf.Tests;

/// <summary>
/// 自動保存の保存レース解消（1-1）と破棄後の保存抑止（2-1）のテスト。
/// 期待値は DebouncedSaveCoordinator / ProjectSession の仕様から手計算した。
/// </summary>
public sealed class AutoSaveRaceAndDisposeTests
{
    /// <summary>
    /// 投稿を保留し、PumpAll が呼ばれるまで実行しない SynchronizationContext。
    /// UIスレッドが塞がっている状態を再現する。
    /// </summary>
    private sealed class HoldingSynchronizationContext : SynchronizationContext
    {
        private readonly Queue<(SendOrPostCallback Callback, object? State)> queue = new();

        public override void Post(SendOrPostCallback d, object? state)
        {
            lock (queue)
                queue.Enqueue((d, state));
        }

        public override void Send(SendOrPostCallback d, object? state) => d(state);

        public int PumpAll()
        {
            var pumped = 0;
            while (true)
            {
                (SendOrPostCallback Callback, object? State) item;
                lock (queue)
                {
                    if (queue.Count == 0)
                        return pumped;
                    item = queue.Dequeue();
                }

                var previous = Current;
                SetSynchronizationContext(this);
                try
                {
                    item.Callback(item.State);
                }
                finally
                {
                    SetSynchronizationContext(previous);
                }

                pumped++;
            }
        }
    }

    /// <summary>
    /// タスクの完了を待ち、結果を返す。pump が指定された場合は待機中に繰り返し呼ぶ
    /// （保留文脈の投稿を実行するために使う）。テストスレッドの文脈を
    /// 保留文脈へ差し替えているため、await ではなくイベントで待つ。
    /// </summary>
    private static T WaitForResult<T>(Task<T> task, Action? pump = null)
    {
        using var done = new ManualResetEventSlim();
        T? result = default;
        Exception? error = null;
        _ = task.ContinueWith(
            completed =>
            {
                if (completed.IsFaulted)
                    error = completed.Exception?.InnerException ?? completed.Exception;
                else if (completed.IsCanceled)
                    error = new TaskCanceledException(completed);
                else
                    result = completed.Result;
                done.Set();
            },
            TaskScheduler.Default);

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!done.IsSet)
        {
            pump?.Invoke();
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("タスクが時間内に完了しませんでした。");
            done.Wait(5);
        }

        pump?.Invoke();
        if (error is not null)
            throw error;
        return result!;
    }

    [Fact]
    public void AutoSaveDefersWhenUiThreadIsBusyAndKeepsPendingSave()
    {
        var directory = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), $"otoshelf-autosave-race-{Guid.NewGuid():N}"));
        var projectPath = Path.Combine(directory.FullName, "project.json");
        var previousContext = SynchronizationContext.Current;
        var holdingContext = new HoldingSynchronizationContext();
        SynchronizationContext.SetSynchronizationContext(holdingContext);
        try
        {
            var session = new ProjectSession
            {
                Settings = new AppSettings { AutoSaveProject = true },
                ProjectPath = projectPath
            };
            var failedCount = 0;
            var completedCount = 0;
            session.AutoSaveFailed += _ => Interlocked.Increment(ref failedCount);
            session.AutoSaveCompleted += () => Interlocked.Increment(ref completedCount);

            // 手計算の前提: 音素1件、プロジェクト名は未設定。
            // スナップショット確定が実行されると名前はファイル名 "project" になる。
            session.Project.Phonemes.Add(new PhonemeEntry { Pronunciation = "か" });
            Assert.Equal(string.Empty, session.Project.Name);

            session.RequestAutoSave();
            Assert.True(session.HasPendingAutoSave);

            // UIスレッド（保留文脈）が投稿を実行しないため、250msで繰り越しになる。
            // フラッシュは失敗ではなく「書き切れていない」として false を返し、
            // 保留が維持され、失敗通知は出ない。
            // 背景保存と同じ経路にするため、フラッシュは文脈のない背景スレッドから
            // 発行し、投稿を実行しないまま完了を待つ（UIスレッドが塞がっている状態）。
            var firstFlush = Task.Run(async () =>
            {
                SynchronizationContext.SetSynchronizationContext(null);
                return await session.FlushAutoSaveAsync();
            });
            Assert.False(WaitForResult(firstFlush));
            Assert.True(session.HasPendingAutoSave);
            Assert.Equal(0, Volatile.Read(ref failedCount));
            Assert.Equal(0, Volatile.Read(ref completedCount));
            Assert.False(File.Exists(projectPath));

            // 遅れて実行される投稿はスキップ済みのため文字列化を行わない。
            // 名前が未設定のままであることと、ファイルが無いことで確認する。
            holdingContext.PumpAll();
            Assert.Equal(string.Empty, session.Project.Name);
            Assert.False(File.Exists(projectPath));

            // 繰り越し中に編集しても例外は起きず、次回のフラッシュで書き切れる。
            // 手計算: 音素は "か" と "さ" の2件になる。
            session.Project.Phonemes.Add(new PhonemeEntry { Pronunciation = "さ" });
            session.RequestAutoSave();

            var secondFlush = Task.Run(async () =>
            {
                SynchronizationContext.SetSynchronizationContext(null);
                return await session.FlushAutoSaveAsync();
            });
            Assert.True(WaitForResult(secondFlush, () => holdingContext.PumpAll()));
            Assert.False(session.HasPendingAutoSave);
            Assert.Equal(0, Volatile.Read(ref failedCount));
            Assert.True(Volatile.Read(ref completedCount) >= 1);

            var saved = JsonSerializer.Deserialize<OnsoProject>(File.ReadAllText(projectPath));
            Assert.NotNull(saved);
            Assert.Equal(2, saved!.Phonemes.Count);
            Assert.Equal("か", saved.Phonemes[0].Pronunciation);
            Assert.Equal("さ", saved.Phonemes[1].Pronunciation);
            Assert.Equal("project", saved.Name);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
            Directory.Delete(directory.FullName, recursive: true);
        }
    }

    [Fact]
    public async Task CoordinatorRetriesAfterDeferredSaveWithoutFailureNotice()
    {
        var saveCount = 0;
        var failedCount = 0;
        var defer = 1;
        using var coordinator = new DebouncedSaveCoordinator(
            _ =>
            {
                Interlocked.Increment(ref saveCount);
                if (Volatile.Read(ref defer) != 0)
                    throw new SaveSnapshotDeferredException("繰り越しのテスト");
                return Task.CompletedTask;
            },
            TimeSpan.FromMilliseconds(50));
        coordinator.SaveFailed += _ => Interlocked.Increment(ref failedCount);

        coordinator.RequestSave();

        // 繰り越し中はフラッシュしても書き切れず、保留が維持され、失敗通知は出ない。
        Assert.False(await coordinator.FlushAsync());
        Assert.True(coordinator.HasPendingSave);
        Assert.Equal(0, Volatile.Read(ref failedCount));
        Assert.Null(coordinator.LastError);

        // 繰り越しを解消すると、次回のデバウンスで再試行されて書き切れる。
        Volatile.Write(ref defer, 0);
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (coordinator.HasPendingSave)
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("再試行で保存が完了しませんでした。");
            await Task.Delay(10);
        }

        Assert.Equal(0, Volatile.Read(ref failedCount));
        Assert.True(Volatile.Read(ref saveCount) >= 2);
    }
}
