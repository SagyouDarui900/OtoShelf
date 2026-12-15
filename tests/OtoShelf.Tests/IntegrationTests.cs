using OnsoDb;
using OnsoDb.Models;

namespace OtoShelf.Tests;

/// <summary>
/// コーディネーター統合分（同期フラッシュと変更フラグ経由の自動保存要求）のテスト。
/// 期待値は DebouncedSaveCoordinator / ProjectSession の仕様から手計算した。
/// </summary>
public sealed class IntegrationTests
{
    [Fact]
    public void FlushSynchronouslyRunsPendingSaveOnCallingThread()
    {
        var saveCount = 0;
        var callingThreadId = Environment.CurrentManagedThreadId;
        var saveThreadId = -1;
        using var coordinator = new DebouncedSaveCoordinator(
            _ =>
            {
                saveCount++;
                saveThreadId = Environment.CurrentManagedThreadId;
                return Task.CompletedTask;
            },
            TimeSpan.FromSeconds(30));

        coordinator.RequestSave();
        Assert.True(coordinator.HasPendingSave);

        var flushed = coordinator.FlushSynchronously(() =>
        {
            saveCount++;
            saveThreadId = Environment.CurrentManagedThreadId;
        });

        Assert.True(flushed);
        Assert.False(coordinator.HasPendingSave);
        Assert.Equal(1, saveCount);
        Assert.Equal(callingThreadId, saveThreadId);
    }

    [Fact]
    public async Task FlushSynchronouslyWaitsForInFlightSaveAndKeepsNewestResult()
    {
        var writes = new List<string>();
        var saveStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSave = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var coordinator = new DebouncedSaveCoordinator(
            async _ =>
            {
                saveStarted.TrySetResult();
                await releaseSave.Task;
                lock (writes)
                    writes.Add("background");
            },
            TimeSpan.Zero);

        coordinator.RequestSave();
        await saveStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // 背景保存の実行中に新しい要求を入れ、同期フラッシュは背景保存の完了後に
        // 最新分を書き切るため、最終的な書き込み順は background -> flush になる。
        coordinator.RequestSave();
        var flushTask = Task.Run(() => coordinator.FlushSynchronously(() =>
        {
            lock (writes)
                writes.Add("flush");
        }));
        releaseSave.TrySetResult();

        Assert.True(await flushTask.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.False(coordinator.HasPendingSave);
        lock (writes)
            Assert.Equal(["background", "flush"], writes);
    }

    [Fact]
    public void FlushSynchronouslyFailureStaysPendingAndReportsError()
    {
        Exception? reported = null;
        using var coordinator = new DebouncedSaveCoordinator(
            _ => Task.CompletedTask,
            TimeSpan.FromSeconds(30));
        coordinator.SaveFailed += ex => reported = ex;

        coordinator.RequestSave();
        var flushed = coordinator.FlushSynchronously(
            () => throw new IOException("disk full"));

        Assert.False(flushed);
        Assert.True(coordinator.HasPendingSave);
        Assert.IsType<IOException>(reported);
        Assert.IsType<IOException>(coordinator.LastError);
    }

    [Fact]
    public void SettingIsDirtyRequestsAutoSaveAndFlushWritesFile()
    {
        var directory = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), $"otoshelf-integration-{Guid.NewGuid():N}"));
        try
        {
            var path = Path.Combine(directory.FullName, "project.json");
            var session = new ProjectSession
            {
                Settings = new AppSettings { AutoSaveProject = true },
                ProjectPath = path
            };
            session.Project.Name = "統合テスト";

            // MarkProjectDirty を経由しない直接の変更フラグ設定でも自動保存が要求される。
            session.IsDirty = true;
            Assert.True(session.HasPendingAutoSave);

            Assert.True(session.FlushAutoSave());
            Assert.False(session.HasPendingAutoSave);
            Assert.True(File.Exists(path));

            var loaded = ProjectFileStore.Load(path);
            Assert.Equal("統合テスト", loaded.Project.Name);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void SettingIsDirtyWithoutAutoSaveDoesNotRequestSave()
    {
        var session = new ProjectSession
        {
            Settings = new AppSettings { AutoSaveProject = false },
            ProjectPath = Path.Combine(Path.GetTempPath(), "otoshelf-unused.json")
        };

        session.IsDirty = true;

        Assert.False(session.HasPendingAutoSave);
        Assert.True(session.FlushAutoSave());
    }
}
