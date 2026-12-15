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
            using var session = new ProjectSession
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

    [Fact]
    public async Task CoordinatorDisposeStopsPendingSaveAndRejectsNewRequests()
    {
        var saveCount = 0;
        var coordinator = new DebouncedSaveCoordinator(
            _ =>
            {
                Interlocked.Increment(ref saveCount);
                return Task.CompletedTask;
            },
            TimeSpan.FromSeconds(30),
            delayAsync: (_, token) => Task.Delay(Timeout.Infinite, token));

        coordinator.RequestSave();
        Assert.True(coordinator.HasPendingSave);

        coordinator.Dispose();

        // 保留分は破棄され、保存は実行されない。
        Assert.False(coordinator.HasPendingSave);
        await Task.Delay(100);
        Assert.Equal(0, Volatile.Read(ref saveCount));

        // 破棄後の要求とフラッシュは例外で拒否され、書き込みは起きない。
        Assert.Throws<ObjectDisposedException>(() => coordinator.RequestSave());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => coordinator.FlushAsync());
        Assert.Throws<ObjectDisposedException>(() => coordinator.FlushSynchronously(() => { }));
        Assert.Equal(0, Volatile.Read(ref saveCount));

        // 二重破棄は例外にならない。
        coordinator.Dispose();
    }

    [Fact]
    public async Task CoordinatorDisposeDoesNotFaultGateWaiters()
    {
        var saveCount = 0;
        var completedCount = 0;
        var saveStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSave = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var coordinator = new DebouncedSaveCoordinator(
            async _ =>
            {
                Interlocked.Increment(ref saveCount);
                saveStarted.TrySetResult();
                await releaseSave.Task;
            },
            TimeSpan.Zero);
        coordinator.SaveCompleted += () => Interlocked.Increment(ref completedCount);

        coordinator.RequestSave();
        await saveStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // ゲート待ちのフラッシュを開始してから破棄する。
        var flushTask = coordinator.FlushAsync();
        coordinator.Dispose();
        releaseSave.TrySetResult();

        // ゲート待ちタスクは ObjectDisposedException で落ちずに完了する。
        // 手計算: 書き込みは実行中だった1回だけ完了し、完了通知は出ない。
        Assert.True(await flushTask.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(1, Volatile.Read(ref saveCount));
        Assert.Equal(0, Volatile.Read(ref completedCount));
        Assert.False(coordinator.HasPendingSave);
    }

    [Fact]
    public async Task ProjectSessionDisposeStopsAutoSave()
    {
        var directory = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), $"otoshelf-autosave-dispose-{Guid.NewGuid():N}"));
        var projectPath = Path.Combine(directory.FullName, "project.json");
        try
        {
            using var session = new ProjectSession
            {
                Settings = new AppSettings { AutoSaveProject = true },
                ProjectPath = projectPath
            };
            session.Project.Phonemes.Add(new PhonemeEntry { Pronunciation = "か" });

            session.RequestAutoSave();
            Assert.True(session.HasPendingAutoSave);

            session.Dispose();
            Assert.False(session.HasPendingAutoSave);

            // 破棄後の要求・変更フラグ・フラッシュでは書き込まれない。
            session.RequestAutoSave();
            session.IsDirty = true;
            Assert.True(session.FlushAutoSave());
            Assert.True(await session.FlushAutoSaveAsync());
            Assert.False(session.HasPendingAutoSave);

            // デバウンス時間（1秒）を過ぎても背景保存は書き込まない。
            await Task.Delay(1300);
            Assert.False(File.Exists(projectPath));

            // 二重破棄は例外にならない。
            session.Dispose();
        }
        finally
        {
            Directory.Delete(directory.FullName, recursive: true);
        }
    }
}
