using OtoShelf.Audio;

namespace OtoShelf;

/// <summary>
/// 素材フォルダーの FileSystemWatcher 管理、変更通知のデバウンス、
/// 非同期スキャンの実行を担う。スキャン結果のプロジェクトへの統合と
/// 画面更新は呼び出し側が行う。
/// UIスレッドで生成すること（変更通知は内部コントロール経由でUIスレッドへ戻す）。
/// </summary>
public sealed class AudioLibraryWatcherService : IDisposable
{
    private readonly System.Windows.Forms.Timer debounceTimer = new() { Interval = 800 };
    private readonly List<FileSystemWatcher> watchers = [];
    private readonly List<string> watchedFolders = [];
    private readonly Control marshaler = new();
    // トークンの WaitHandle を取得しないため Dispose は不要。破棄責務は呼び出し元が持つ
    // EndScan にあり、実行中タスクとの競合を避け、Cancel のみ行う。
    // CA2213: 上記の受け渡し設計により Dispose しない。
#pragma warning disable CA2213
    private CancellationTokenSource? scanCancellation;
#pragma warning restore CA2213
    private int watchingGeneration;
    private bool disposed;

    public AudioLibraryWatcherService()
    {
        _ = marshaler.Handle;
        debounceTimer.Tick += (_, _) =>
        {
            debounceTimer.Stop();
            RescanRequested?.Invoke();
        };
    }

    /// <summary>フォルダー変更のデバウンスが終わり、再スキャンが必要なときに発生する。</summary>
    public event Action? RescanRequested;

    /// <summary>監視エラーが発生したときに、表示用メッセージを渡して発生する。</summary>
    public event Action<string>? WatcherError;

    /// <summary>現在監視しているフォルダーの一覧（存在するフォルダーのみ）。</summary>
    public IReadOnlyList<string> WatchedFolders => watchedFolders;

    /// <summary>
    /// 指定フォルダー群の監視を再構成し、監視できなかったフォルダーの
    /// エラーメッセージ一覧を返す。
    /// </summary>
    public IReadOnlyList<string> Configure(IEnumerable<string> folders)
    {
        debounceTimer.Stop();
        DisposeWatchers();

        var errors = new List<string>();
        var normalizedFolders = folders
            .Where(folder => !string.IsNullOrWhiteSpace(folder))
            .Select(folder => Path.TrimEndingDirectorySeparator(AudioPaths.Normalize(folder)))
            .Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in normalizedFolders)
        {
            if (!Directory.Exists(folder))
                continue;

            try
            {
                var watcher = new FileSystemWatcher(folder, "*.*")
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size
                };
                watcher.Created += OnFileChanged;
                watcher.Changed += OnFileChanged;
                watcher.Deleted += OnFileChanged;
                watcher.Renamed += OnRenamed;
                watcher.Error += OnWatcherError;
                watcher.EnableRaisingEvents = true;
                watchers.Add(watcher);
                watchedFolders.Add(folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                AppLog.Write(AppLogCategories.AudioLibraryWatcherServiceConfigureWatchers, ex);
                errors.Add($"フォルダーを監視できません: {folder}（{ErrorReporting.Describe(ex)}）");
            }
        }

        return errors;
    }

    public void StopWatching()
    {
        debounceTimer.Stop();
        DisposeWatchers();
    }

    /// <summary>
    /// 新しいスキャン用の CancellationTokenSource を返す。旧インスタンスは Cancel だけし、破棄しない。
    /// 旧インスタンスの破棄責務は、それを受け取った呼び出し元が EndScan で行う。
    /// 旧スキャンのタスクはまだ実行中でトークンを使っている場合があり、ここで破棄すると実行中の
    /// タスクと競合するためである。唯一の呼び出し元は AudioLibraryScanCoordinator で、
    /// EndScan を finally で必ず呼ぶ。
    /// </summary>
    public CancellationTokenSource BeginScan()
    {
        scanCancellation?.Cancel();
        var cancellation = new CancellationTokenSource();
        scanCancellation = cancellation;
        return cancellation;
    }

    public bool IsCurrentScan(CancellationTokenSource cancellation) =>
        ReferenceEquals(scanCancellation, cancellation);

    /// <summary>
    /// BeginScan が返したインスタンスの破棄責務を持つ。スキャンタスクが終わった後
    /// （呼び出し元の finally）に呼ぶこと。実行中のタスクがトークンを使っている間は破棄しない。
    /// </summary>
    public void EndScan(CancellationTokenSource cancellation)
    {
        if (ReferenceEquals(scanCancellation, cancellation))
            scanCancellation = null;
        cancellation.Dispose();
    }

    public void CancelScan() => scanCancellation?.Cancel();

    public async Task<IReadOnlyList<AudioFolderScanResult>> ScanAsync(
        IReadOnlyList<string> folders,
        CancellationToken cancellationToken)
    {
        // スキャンも背景処理の共通口を通し、全体の同時実行上限と優先度低下を適用する。
        return await BackgroundWork.RunAsync(token =>
        {
            var scans = new List<AudioFolderScanResult>();
            foreach (var folder in folders)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    scans.Add(AudioLibraryScanner.Scan(folder, token));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    AppLog.Write(AppLogCategories.AudioLibraryWatcherServiceScanAsync, ex);
                    scans.Add(new AudioFolderScanResult([], [$"フォルダーをスキャンできません: {folder}（{ErrorReporting.Describe(ex)}）"]));
                }
            }
            return (IReadOnlyList<AudioFolderScanResult>)scans;
        }, cancellationToken, BackgroundWorkLane.Background);
    }

    private void OnFileChanged(object sender, FileSystemEventArgs e)
    {
        if (AudioFileFormats.IsSupportedExtension(Path.GetExtension(e.FullPath)))
            ScheduleRefresh();
    }

    private void OnRenamed(object sender, RenamedEventArgs e)
    {
        if (AudioFileFormats.IsSupportedExtension(Path.GetExtension(e.FullPath))
            || AudioFileFormats.IsSupportedExtension(Path.GetExtension(e.OldFullPath)))
            ScheduleRefresh();
    }

    private void OnWatcherError(object sender, ErrorEventArgs e)
    {
        var exception = e.GetException();
        var generation = Volatile.Read(ref watchingGeneration);
        AppLog.Write(AppLogCategories.Watcher, exception, "素材フォルダーの変更監視でエラーが発生しました");
        UiControlHelpers.PostToUi(marshaler, () =>
        {
            if (disposed || generation != Volatile.Read(ref watchingGeneration))
                return;
            WatcherError?.Invoke("素材フォルダーの変更監視でエラーが発生しました。再スキャンします。");
        });
        ScheduleRefresh();
    }

    private void ScheduleRefresh()
    {
        var generation = Volatile.Read(ref watchingGeneration);
        UiControlHelpers.PostToUi(marshaler, () =>
        {
            if (disposed || generation != Volatile.Read(ref watchingGeneration))
                return;
            debounceTimer.Stop();
            debounceTimer.Start();
        });
    }

    private void DisposeWatchers()
    {
        Interlocked.Increment(ref watchingGeneration);
        foreach (var watcher in watchers)
        {
            watcher.EnableRaisingEvents = false;
            watcher.Created -= OnFileChanged;
            watcher.Changed -= OnFileChanged;
            watcher.Deleted -= OnFileChanged;
            watcher.Renamed -= OnRenamed;
            watcher.Error -= OnWatcherError;
            watcher.Dispose();
        }
        watchers.Clear();
        watchedFolders.Clear();
    }

    public void Dispose()
    {
        if (disposed)
            return;

        disposed = true;
        StopWatching();
        CancelScan();
        // 現在のインスタンスはここでは Dispose しない。スキャンタスクがまだ実行中で
        // トークンを使っている場合があり、破棄すると競合するためである。
        // 破棄責務は呼び出し元が持つ EndScan にあり、呼び出し元の finally で破棄される。
        // WaitHandle は取得していないため、Cancel のみの未破棄による実害は小さい。
        scanCancellation = null;
        debounceTimer.Dispose();
        marshaler.Dispose();
    }
}
