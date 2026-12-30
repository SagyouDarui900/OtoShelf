namespace OtoShelf;

/// <summary>
/// スナップショットの確定を次回へ繰り越すための内部例外。
/// UIスレッドが塞がっていて確定できない場合に使う。保存失敗ではないため、
/// 失敗通知は出さず、保留状態を維持して次回のデバウンスで再試行する。
/// </summary>
internal sealed class SaveSnapshotDeferredException : Exception
{
    public SaveSnapshotDeferredException(string message)
        : base(message)
    {
    }

    public SaveSnapshotDeferredException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// 保存要求を合流させる調整役。短時間に繰り返される保存要求は1回にまとめ、
/// 最後の要求からデバウンス時間だけ待ってから背景で保存を実行する。
/// 保存中に新しい要求が来た場合は、保存完了後にもう1回保存する（世代管理）。
/// 保存に失敗した場合は保留状態を維持し、次の要求またはフラッシュで再試行する。
/// 保存処理自体（シリアライズと書き込み）は呼び出し側が差し替える。
/// </summary>
public sealed class DebouncedSaveCoordinator : IDisposable
{
    private readonly Func<CancellationToken, Task> saveAsync;
    private readonly TimeSpan debounceInterval;
    private readonly Func<TimeSpan, CancellationToken, Task> delayAsync;
    private readonly SemaphoreSlim saveGate = new(1, 1);
    private readonly CancellationTokenSource lifetimeCancellation = new();
    private readonly object stateLock = new();
    // トークンの WaitHandle を取得しないため Dispose は不要。実行中タスクとの競合を避け、Cancel のみ行う。
    // CA2213: 上記の設計により Dispose しない。
#pragma warning disable CA2213
    private CancellationTokenSource? delayCancellation;
#pragma warning restore CA2213
    private long requestedGeneration;
    private long savedGeneration;
    private Exception? lastError;
    private bool disposed;
    // ゲートを待つ・保持する処理の数。破棄時にゲート待ちタスクへ
    // ObjectDisposedException を出さないよう、数が0になってからゲートを破棄する。
    private int activeSaveLoops;
    private bool gateDisposed;

    public DebouncedSaveCoordinator(
        Func<CancellationToken, Task> saveAsync,
        TimeSpan? debounceInterval = null,
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null)
    {
        this.saveAsync = saveAsync ?? throw new ArgumentNullException(nameof(saveAsync));
        this.debounceInterval = debounceInterval ?? TimeSpan.FromSeconds(1);
        if (this.debounceInterval < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(debounceInterval));
        this.delayAsync = delayAsync ?? Task.Delay;
    }

    /// <summary>背景保存が完了したときに発生する。</summary>
    public event Action? SaveCompleted;

    /// <summary>購読側ハンドラの例外をログへ落とし、保存タスクを fault させない。</summary>
    private void InvokeSaveCompleted()
    {
        try
        {
            SaveCompleted?.Invoke();
        }
        catch (Exception ex)
        {
            AppLog.Write(AppLogCategories.DebouncedSaveCoordinator, ex, "保存完了イベントの呼び出しに失敗しました。");
        }
    }

    /// <summary>購読側ハンドラの例外をログへ落とし、保存タスクを fault させない。</summary>
    private void InvokeSaveFailed(Exception error)
    {
        try
        {
            SaveFailed?.Invoke(error);
        }
        catch (Exception ex)
        {
            AppLog.Write(AppLogCategories.DebouncedSaveCoordinator, ex, "保存失敗イベントの呼び出しに失敗しました。");
        }
    }

    /// <summary>背景保存が失敗したときに発生する。保留分は次回に再試行される。</summary>
    public event Action<Exception>? SaveFailed;

    /// <summary>未保存の要求が残っているか。破棄後は保留分も破棄されるため false になる。</summary>
    public bool HasPendingSave
    {
        get
        {
            lock (stateLock)
                return !disposed && savedGeneration < requestedGeneration;
        }
    }

    /// <summary>直近の保存失敗（成功するとnullに戻る）。</summary>
    public Exception? LastError
    {
        get
        {
            lock (stateLock)
                return lastError;
        }
    }

    /// <summary>
    /// 遅延キャンセルトークンを置き換え、新しいトークンを返す。旧トークンは Cancel だけし、破棄しない。
    /// 旧トークンを待つ遅延タスクが残っている場合があり、破棄すると競合するためである。
    /// WaitHandle を取得していないため、破棄しなくてもカーネルハンドルは作られない。
    /// stateLock 保持中に呼ぶこと。
    /// </summary>
    private CancellationTokenSource ReplaceDelayCancellationLocked()
    {
        delayCancellation?.Cancel();
        delayCancellation = new CancellationTokenSource();
        return delayCancellation;
    }

    /// <summary>保存を要求する。連続した要求は合流され、保存は1回だけ実行される。</summary>
    public void RequestSave()
    {
        CancellationTokenSource cancellation;
        lock (stateLock)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            requestedGeneration++;
            cancellation = ReplaceDelayCancellationLocked();
        }

        _ = RunDebouncedSaveAsync(cancellation);
    }

    /// <summary>
    /// 保留中の保存を直ちに実行し、完了まで待つ。終了時・プロジェクト切替時・
    /// 明示保存時に呼ぶ。戻り値は、要求済みの世代まで保存できたかどうか。
    /// 保存中に新しい要求が入った場合は、その分も書き切ってから戻る。
    /// </summary>
    public async Task<bool> FlushAsync(CancellationToken cancellationToken = default)
    {
        lock (stateLock)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            delayCancellation?.Cancel();
        }

        await RunSaveLoopAsync(cancellationToken).ConfigureAwait(false);
        return !HasPendingSave;
    }

    /// <summary>
    /// 保留中の保存を呼び出しスレッド上で同期的に実行する。
    /// 実行中の背景保存があれば、その完了を待ってから判定するため、
    /// 古いスナップショットが新しい保存結果を上書きすることはない。
    /// 待っている間に背景保存が最新世代まで書き終えた場合は、
    /// 書き直さずに成功として戻る。
    /// 戻り値は、要求済みの世代まで保存できたかどうか。
    /// </summary>
    public bool FlushSynchronously(Action saveAction)
    {
        ArgumentNullException.ThrowIfNull(saveAction);
        lock (stateLock)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            delayCancellation?.Cancel();
            activeSaveLoops++;
        }

        try
        {
            saveGate.Wait();
            try
            {
                long generationToSave;
                lock (stateLock)
                {
                    // ゲート待ちの間に破棄された場合は書き込まない。
                    if (disposed || savedGeneration >= requestedGeneration)
                        return !disposed;
                    generationToSave = requestedGeneration;
                }

                try
                {
                    saveAction();
                }
                catch (Exception ex)
                {
                    lock (stateLock)
                        lastError = ex;
                    InvokeSaveFailed(ex);
                    return false;
                }

                lock (stateLock)
                {
                    savedGeneration = generationToSave;
                    lastError = null;
                }
                InvokeSaveCompleted();
                return savedGeneration >= requestedGeneration;
            }
            finally
            {
                saveGate.Release();
            }
        }
        finally
        {
            lock (stateLock)
            {
                activeSaveLoops--;
                DisposeGateIfDrainedLocked();
            }
        }
    }

    /// <summary>
    /// 保留中の保存要求を取り消し、保存済みとして扱う。
    /// 明示保存で別経路から書き終えた場合に呼ぶ。
    /// </summary>
    public void MarkSatisfied()
    {
        lock (stateLock)
        {
            delayCancellation?.Cancel();
            savedGeneration = requestedGeneration;
            lastError = null;
        }
    }

    private async Task RunDebouncedSaveAsync(CancellationTokenSource cancellation)
    {
        try
        {
            await delayAsync(debounceInterval, cancellation.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        await RunSaveLoopAsync(CancellationToken.None).ConfigureAwait(false);
    }

    private async Task RunSaveLoopAsync(CancellationToken cancellationToken)
    {
        lock (stateLock)
        {
            if (disposed)
                return;
            activeSaveLoops++;
        }

        try
        {
            await saveGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                while (true)
                {
                    long generationToSave;
                    lock (stateLock)
                    {
                        // 破棄後は書き込まない（ゲート待ちの間に破棄された場合を含む）。
                        if (disposed || savedGeneration >= requestedGeneration)
                            return;
                        generationToSave = requestedGeneration;
                    }

                    // 破棄で保存処理を止められるよう、寿命トークンと連結して渡す。
                    using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(
                        cancellationToken, lifetimeCancellation.Token);
                    try
                    {
                        await saveAsync(linkedCancellation.Token).ConfigureAwait(false);
                    }
                    catch (SaveSnapshotDeferredException)
                    {
                        // 保存失敗ではない。世代を進めずに保留を維持し、
                        // 次回のデバウンスで再試行する（失敗通知は出さない）。
                        ScheduleDeferredRetry();
                        return;
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (OperationCanceledException) when (lifetimeCancellation.IsCancellationRequested)
                    {
                        // 破棄による取消。失敗として扱わない。
                        return;
                    }
                    catch (Exception ex)
                    {
                        lock (stateLock)
                        {
                            if (disposed)
                                return;
                            lastError = ex;
                        }
                        InvokeSaveFailed(ex);
                        return;
                    }

                    lock (stateLock)
                    {
                        if (disposed)
                            return;
                        // 保存中に新しい要求が入っていた場合は、その世代は未保存のまま残し、
                        // ループでもう1回保存する。
                        savedGeneration = generationToSave;
                        lastError = null;
                    }
                    InvokeSaveCompleted();
                }
            }
            finally
            {
                saveGate.Release();
            }
        }
        finally
        {
            lock (stateLock)
            {
                activeSaveLoops--;
                DisposeGateIfDrainedLocked();
            }
        }
    }

    /// <summary>
    /// 繰り越し分の再試行をデバウンス経由で予約する。
    /// 保存中に新しい要求が入っていた場合は、その要求のデバウンスを置き換える
    /// （再試行の保存は最新世代まで書き切るため、結果は同じになる）。
    /// </summary>
    private void ScheduleDeferredRetry()
    {
        CancellationTokenSource retry;
        lock (stateLock)
        {
            if (disposed || savedGeneration >= requestedGeneration)
                return;
            retry = ReplaceDelayCancellationLocked();
        }

        _ = RunDebouncedSaveAsync(retry);
    }

    public void Dispose()
    {
        lock (stateLock)
        {
            if (disposed)
                return;
            disposed = true;
            delayCancellation?.Cancel();
            delayCancellation = null;
            // 実行中・待機中の保存処理へ取消を伝え、破棄後の書き込みを止める。
            lifetimeCancellation.Cancel();
            DisposeGateIfDrainedLocked();
        }
    }

    /// <summary>
    /// 破棄済みで、ゲートを待つ・保持する処理が無くなった時点でゲートを破棄する。
    /// ゲート待ちタスクが ObjectDisposedException で落ちないための順序である。
    /// stateLock 保持中に呼ぶこと。
    /// </summary>
    private void DisposeGateIfDrainedLocked()
    {
        if (!disposed || activeSaveLoops > 0 || gateDisposed)
            return;
        gateDisposed = true;
        saveGate.Dispose();
        lifetimeCancellation.Dispose();
    }
}
