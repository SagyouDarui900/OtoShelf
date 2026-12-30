namespace OtoShelf;

/// <summary>%LOCALAPPDATA%\OtoShelf\logs へ例外と警告を記録する。記録の失敗でアプリを止めない。</summary>
internal static class AppLog
{
    private static readonly object WriteLock = new();

    public static string LogDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "OtoShelf",
        "logs");

    public static string CurrentLogPath => Path.Combine(LogDirectory, $"otoshelf-{DateTime.Now:yyyyMMdd}.log");

    public static void Write(string category, Exception? exception, string? detail = null)
    {
        try
        {
            var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{category}]";
            if (!string.IsNullOrWhiteSpace(detail))
                line += $" {detail}";
            if (exception is not null)
                line += Environment.NewLine + exception;

            lock (WriteLock)
            {
                Directory.CreateDirectory(LogDirectory);
                File.AppendAllText(CurrentLogPath, line + Environment.NewLine);
            }
        }
        catch
        {
            // ログ書き込みの失敗で本来の処理を止めない。
        }
    }
}
/// <summary>AppLog.Write のカテゴリ名。呼び出し元はリテラルではなくこの定数を使うこと。値は従来のログ表記と同一である。</summary>
internal static class AppLogCategories
{
    public const string About = "about";
    public const string Settings = "settings";
    public const string Error = "error";
    public const string Unhandled = "unhandled";
    public const string UnobservedTask = "unobserved-task";
    public const string Watcher = "watcher";
    public const string UiPost = "ui-post";
    public const string CustomIconLoad = "custom-icon-load";
    public const string NavCustomIcon = "nav-custom-icon";
    public const string AudioLoad = "audio-load";
    public const string ClipCleanup = "clip-cleanup";
    public const string ClipGeneration = "clip-generation";
    public const string ClipExportCleanup = "clip-export-cleanup";
    public const string ClipZeroCrossing = "clip-zero-crossing";
    public const string PlaybackPosition = "playback-position";
    public const string PlaybackStop = "playback-stop";
    public const string PlaybackStopPost = "playback-stop-post";
    public const string ImageLoadGdi = "image-load-gdi";
    public const string ImageExifOrientation = "image-exif-orientation";
    public const string AudioLibraryScannerScan = "AudioLibraryScanner.Scan";
    public const string AudioLibraryScannerTryGetFileState = "AudioLibraryScanner.TryGetFileState";
    public const string AudioLibraryWatcherServiceScanAsync = "AudioLibraryWatcherService.ScanAsync";
    public const string AudioLibraryWatcherServiceConfigureWatchers = "AudioLibraryWatcherService.ConfigureWatchers";
    public const string AudioListViewFolderCountContext = "AudioListView.FolderCountContext";
    public const string AudioListViewBuildFolderCountContext = "AudioListView.BuildFolderCountContext";
    public const string AudioListViewLoadAudioWaveformThumbnailAsync = "AudioListView.LoadAudioWaveformThumbnailAsync";
    public const string AudioListViewGetRelinkCandidateCount = "AudioListView.GetRelinkCandidateCount";
    public const string AudioListViewUpdateThumbnailFileState = "AudioListView.UpdateThumbnailFileState";
    public const string AppSettingsStoreLoad = "AppSettingsStore.Load";
    public const string AppSettingsStoreSave = "AppSettingsStore.Save";
    public const string ProjectFileStoreLoad = "ProjectFileStore.Load";
    public const string ProjectFileStoreSave = "ProjectFileStore.Save";
    public const string NativeProjectExporterMakeRelativePath = "NativeProjectExporter.MakeRelativePath";
    public const string ProjectLauncherDialogStat = "ProjectLauncherDialog.Stat";
    public const string UiControlHelpersApplyAppIcon = "UiControlHelpers.ApplyAppIcon";
    public const string DebouncedSaveCoordinator = "DebouncedSaveCoordinator";
    public const string AudioThumbnailCacheRequestWaveform = "AudioThumbnailCache.RequestWaveform";
}
