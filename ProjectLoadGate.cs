using OtoShelf.Models;

namespace OtoShelf;

/// <summary>同時実行を1つに制限するゲート。取得できなかった呼び出しは実行しない。</summary>
internal sealed class SingleFlightGate
{
    private int running;

    public bool TryEnter() => Interlocked.CompareExchange(ref running, 1, 0) == 0;

    public void Exit() => Volatile.Write(ref running, 0);

    public bool IsRunning => Volatile.Read(ref running) == 1;
}

/// <summary>
/// プロジェクト読み込みの再入防止と背景読み込み。MainForm から分離した。
/// </summary>
internal static class ProjectLoadGate
{
    /// <summary>
    /// ゲートを取得できた場合だけ処理を実行し、完了後にゲートを解放する。
    /// 実行できなかった場合は false を返し、処理は走らない。
    /// </summary>
    internal static async Task<bool> TryRunProjectLoadExclusiveAsync(
        SingleFlightGate gate,
        Func<Task> operation)
    {
        ArgumentNullException.ThrowIfNull(gate);
        ArgumentNullException.ThrowIfNull(operation);
        if (!gate.TryEnter())
            return false;

        try
        {
            await operation();
            return true;
        }
        finally
        {
            gate.Exit();
        }
    }

    /// <summary>
    /// プロジェクトファイルを背景で読み込む。読み込み完了時に破棄済みであれば
    /// 結果を適用せず null を返す。読み込み例外はそのまま呼び出し側へ伝わる。
    /// </summary>
    internal static async Task<ProjectLoadResult?> LoadProjectInBackgroundAsync(
        string fileName,
        Func<string, ProjectLoadResult> load,
        Func<bool> isDisposed)
    {
        ArgumentNullException.ThrowIfNull(load);
        ArgumentNullException.ThrowIfNull(isDisposed);
        var result = await Task.Run(() => load(fileName));
        return isDisposed() ? null : result;
    }
}
