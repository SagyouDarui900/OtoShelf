namespace OtoShelf;

/// <summary>
/// Audio List の波形サムネイル生成失敗の記録。
/// 失敗はファイルの更新日時とサイズの組で判定し、どちらかが変われば再試行する。
/// 再スキャン時は全件を消して再試行する。保持件数には上限がある。
/// </summary>
internal sealed class ThumbnailFailureCache
{
    public const int Capacity = 256;

    private readonly Dictionary<string, (DateTime LastWriteUtc, long Length, string Error)> failures =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly Queue<string> insertionOrder = new();

    public int Count => failures.Count;

    public void RecordFailure(string path, DateTime lastWriteUtc, long length, string error)
    {
        if (!failures.ContainsKey(path))
        {
            while (failures.Count >= Capacity && insertionOrder.Count > 0)
                failures.Remove(insertionOrder.Dequeue());
            insertionOrder.Enqueue(path);
        }

        failures[path] = (lastWriteUtc, length, error);
    }

    /// <summary>記録済みの失敗が現在のファイル状態でも有効か（再試行しないか）。</summary>
    public bool IsFailureCurrent(string path, DateTime lastWriteUtc, long length) =>
        failures.TryGetValue(path, out var failure)
        && failure.LastWriteUtc == lastWriteUtc
        && failure.Length == length;

    /// <summary>現在のファイル状態でサムネイル生成を再試行すべきか。</summary>
    public bool ShouldRetry(string path, DateTime lastWriteUtc, long length) =>
        !IsFailureCurrent(path, lastWriteUtc, length);

    public bool TryGetCurrentError(string path, DateTime lastWriteUtc, long length, out string? error)
    {
        if (IsFailureCurrent(path, lastWriteUtc, length))
        {
            error = failures[path].Error;
            return true;
        }

        error = null;
        return false;
    }

    /// <summary>ファイル状態が変わった失敗記録を取り除く。</summary>
    public void RemoveIfStale(string path, DateTime lastWriteUtc, long length)
    {
        if (failures.TryGetValue(path, out var failure)
            && (failure.LastWriteUtc != lastWriteUtc || failure.Length != length))
        {
            failures.Remove(path);
            RemoveFromQueue(path);
        }
    }

    public void Remove(string path)
    {
        if (failures.Remove(path))
            RemoveFromQueue(path);
    }

    /// <summary>
    /// 辞書から除いたキーをキューからも取り除く。残すと、追い出し時に古いキュー項目が
    /// 再登録された生きている記録を誤って追い出してしまう。
    /// </summary>
    private void RemoveFromQueue(string path)
    {
        var surviving = new List<string>();
        while (insertionOrder.TryDequeue(out var key))
        {
            if (!string.Equals(key, path, StringComparison.OrdinalIgnoreCase))
                surviving.Add(key);
        }
        foreach (var key in surviving)
            insertionOrder.Enqueue(key);
    }

    /// <summary>再スキャン時に全件を消し、失敗したサムネイルを再試行できるようにする。</summary>
    public void Clear()
    {
        failures.Clear();
        insertionOrder.Clear();
    }
}
