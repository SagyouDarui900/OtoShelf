using System.Text;
using System.Text.Json;

namespace OtoShelf.Models;

public sealed class AppSettings
{
    public bool AutoSaveProject { get; set; }
    public bool ShowProjectLauncherOnStartup { get; set; } = true;
    public bool RegisterAllCharacters { get; set; }
    public bool GenerateTableOnTabSwitch { get; set; } = true;
    public bool ShowSingleConsonant { get; set; } = true;
    public bool ShowAllRowsWhenSearchEmpty { get; set; } = true;
    public string WaveOutputPath { get; set; } = DefaultWaveOutputPath;
    public bool OrganizeClipsByProject { get; set; } = true;
    public int ClipMarginMilliseconds { get; set; } = 100;
    /// <summary>切り出しWAVの両端へ掛けるフェード長（ミリ秒）。0でフェードなし。</summary>
    public int ClipFadeMilliseconds { get; set; } = DefaultClipFadeMilliseconds;
    /// <summary>切り出し境界を±2ms以内のゼロクロスへ寄せるかどうか。</summary>
    public bool ClipSnapToZeroCrossing { get; set; } = true;
    /// <summary>切り出しWAVの出力形式（16/24はPCM、32はIEEE float）。</summary>
    public int ClipOutputBits { get; set; } = DefaultClipOutputBits;
    public bool AutoGeneratePhonemeWav { get; set; } = true;
    /// <summary>Lyric Table の行選択で試聴するかどうか。既定は有効。</summary>
    public bool AutoPlayOnTableSelect { get; set; } = true;
    public bool CollapseAudioPitchGraph { get; set; }
    public bool CollapseAudioPreviewPane { get; set; }
    public bool AutoPlayAudioListOnSelect { get; set; }
    public bool LoopAudioListPlayback { get; set; }
    public bool ContinuousAudioListPlayback { get; set; }
    public List<string> RecentProjectPaths { get; set; } = [];
    /// <summary>ファイルダイアログで最後に使ったフォルダー（用途別）。存在しないフォルダーは使わない。</summary>
    public string? LastProjectDirectory { get; set; }
    public string? LastAudioDirectory { get; set; }
    public string? LastIconDirectory { get; set; }
    public string? LastExportDirectory { get; set; }
    public int? WindowLeft { get; set; }
    public int? WindowTop { get; set; }
    public int? WindowWidth { get; set; }
    public int? WindowHeight { get; set; }
    public bool WindowMaximized { get; set; }
    public double WaveformRowDurationSeconds { get; set; } = DefaultWaveformRowDurationSeconds;
    public double WaveformAmplitudeScale { get; set; } = 1.0;
    public int? AudioListFolderSplitterDistance { get; set; }
    public int? AudioListPreviewSplitterDistance { get; set; }
    public int? AudioCutSplitterDistance { get; set; }
    public double UiFontSize { get; set; } = DefaultUiFontSize;
    public string UiThemeMode { get; set; } = UiTheme.DarkThemeId;

    public const double DefaultWaveformRowDurationSeconds = 5.0;
    public const double MinWaveformRowDurationSeconds = 0.5;
    public const double MaxWaveformRowDurationSeconds = 30.0;
    public const double MinWaveformAmplitudeScale = 0.5;
    public const double MaxWaveformAmplitudeScale = 8.0;
    public const double DefaultUiFontSize = 9.0;
    public const double MinUiFontSize = 9.0;
    public const double MaxUiFontSize = 14.0;
    public const int DefaultClipFadeMilliseconds = 2;
    public const int MinClipFadeMilliseconds = 0;
    public const int MaxClipFadeMilliseconds = 10;
    public const int DefaultClipOutputBits = 16;

    /// <summary>範囲外の保存値を有効範囲へ寄せる。読込時と適用時に使う。</summary>
    public void Normalize()
    {
        WaveformRowDurationSeconds = double.IsFinite(WaveformRowDurationSeconds)
            ? Math.Clamp(WaveformRowDurationSeconds, MinWaveformRowDurationSeconds, MaxWaveformRowDurationSeconds)
            : DefaultWaveformRowDurationSeconds;
        WaveformAmplitudeScale = double.IsFinite(WaveformAmplitudeScale)
            ? Math.Clamp(WaveformAmplitudeScale, MinWaveformAmplitudeScale, MaxWaveformAmplitudeScale)
            : 1.0;
        UiFontSize = double.IsFinite(UiFontSize)
            ? Math.Clamp(UiFontSize, MinUiFontSize, MaxUiFontSize)
            : DefaultUiFontSize;
        ClipFadeMilliseconds = Math.Clamp(ClipFadeMilliseconds, MinClipFadeMilliseconds, MaxClipFadeMilliseconds);
        ClipOutputBits = ClipOutputBits is 24 or 32 ? ClipOutputBits : DefaultClipOutputBits;
    }

    public const int MaxRecentProjects = 10;

    public static string DefaultWaveOutputPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "OtoShelf",
        "waves");

    public void RememberRecentProject(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;

        var fullPath = Path.GetFullPath(path);
        RecentProjectPaths.RemoveAll(existing =>
            string.Equals(existing, fullPath, StringComparison.OrdinalIgnoreCase));
        RecentProjectPaths.Insert(0, fullPath);
        if (RecentProjectPaths.Count > MaxRecentProjects)
            RecentProjectPaths.RemoveRange(MaxRecentProjects, RecentProjectPaths.Count - MaxRecentProjects);
    }

    public AppSettings Clone() => new()
    {
        AutoSaveProject = AutoSaveProject,
        ShowProjectLauncherOnStartup = ShowProjectLauncherOnStartup,
        RegisterAllCharacters = RegisterAllCharacters,
        GenerateTableOnTabSwitch = GenerateTableOnTabSwitch,
        ShowSingleConsonant = ShowSingleConsonant,
        ShowAllRowsWhenSearchEmpty = ShowAllRowsWhenSearchEmpty,
        WaveOutputPath = WaveOutputPath,
        OrganizeClipsByProject = OrganizeClipsByProject,
        ClipMarginMilliseconds = ClipMarginMilliseconds,
        ClipFadeMilliseconds = ClipFadeMilliseconds,
        ClipSnapToZeroCrossing = ClipSnapToZeroCrossing,
        ClipOutputBits = ClipOutputBits,
        AutoGeneratePhonemeWav = AutoGeneratePhonemeWav,
        AutoPlayOnTableSelect = AutoPlayOnTableSelect,
        CollapseAudioPitchGraph = CollapseAudioPitchGraph,
        CollapseAudioPreviewPane = CollapseAudioPreviewPane,
        AutoPlayAudioListOnSelect = AutoPlayAudioListOnSelect,
        LoopAudioListPlayback = LoopAudioListPlayback,
        ContinuousAudioListPlayback = ContinuousAudioListPlayback,
        RecentProjectPaths = [.. RecentProjectPaths],
        LastProjectDirectory = LastProjectDirectory,
        LastAudioDirectory = LastAudioDirectory,
        LastIconDirectory = LastIconDirectory,
        LastExportDirectory = LastExportDirectory,
        WindowLeft = WindowLeft,
        WindowTop = WindowTop,
        WindowWidth = WindowWidth,
        WindowHeight = WindowHeight,
        WindowMaximized = WindowMaximized,
        WaveformRowDurationSeconds = WaveformRowDurationSeconds,
        WaveformAmplitudeScale = WaveformAmplitudeScale,
        AudioListFolderSplitterDistance = AudioListFolderSplitterDistance,
        AudioListPreviewSplitterDistance = AudioListPreviewSplitterDistance,
        AudioCutSplitterDistance = AudioCutSplitterDistance,
        UiFontSize = UiFontSize,
        UiThemeMode = UiThemeMode
    };

    public string ResolveWaveOutputDirectory(string? baseDirectory = null)
    {
        var configured = string.IsNullOrWhiteSpace(WaveOutputPath) ? DefaultWaveOutputPath : WaveOutputPath.Trim();
        if (Path.IsPathRooted(configured))
            return Path.GetFullPath(configured);

        var root = string.IsNullOrWhiteSpace(baseDirectory)
            ? AppContext.BaseDirectory
            : baseDirectory;
        return Path.GetFullPath(Path.Combine(root, configured));
    }
}

public static class AppSettingsStore
{
    public static string DefaultSettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "OtoShelf",
        "settings.json");

    public static AppSettings Load(string? path = null)
    {
        var targetPath = path ?? DefaultSettingsPath;
        if (!File.Exists(targetPath))
            return new AppSettings();

        try
        {
            var json = File.ReadAllText(targetPath);
            var loaded = JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
            if (string.IsNullOrWhiteSpace(loaded.WaveOutputPath))
                loaded.WaveOutputPath = AppSettings.DefaultWaveOutputPath;
        loaded.RecentProjectPaths = (loaded.RecentProjectPaths ?? [])
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(AppSettings.MaxRecentProjects)
                .ToList();
            loaded.ClipMarginMilliseconds = Math.Clamp(loaded.ClipMarginMilliseconds, 0, 2000);
            loaded.Normalize();
            return loaded;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            AppLog.Write(AppLogCategories.AppSettingsStoreLoad, ex);
            return new AppSettings();
        }
    }

    private static readonly JsonSerializerOptions IndentedJsonOptions = new() { WriteIndented = true };

    public static void Save(AppSettings settings, string? path = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var targetPath = Path.GetFullPath(path ?? DefaultSettingsPath);
        var directory = Path.GetDirectoryName(targetPath)
            ?? throw new ArgumentException("保存先フォルダーを判定できません。", nameof(path));
        Directory.CreateDirectory(directory);

        var json = JsonSerializer.Serialize(settings, IndentedJsonOptions);

        // 一時ファイルへ書き切ってから置換する。書き込み途中で終了しても既存の設定は壊れない。
        var temporaryPath = Path.Combine(directory, $".{Path.GetFileName(targetPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(
                       temporaryPath,
                       FileMode.CreateNew,
                       FileAccess.Write,
                       FileShare.None,
                       81920,
                       FileOptions.WriteThrough))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
            {
                writer.Write(json);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }

            if (File.Exists(targetPath))
                File.Replace(temporaryPath, targetPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
            else
                File.Move(temporaryPath, targetPath);
        }
        finally
        {
            try
            {
                if (File.Exists(temporaryPath))
                    File.Delete(temporaryPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.Write(AppLogCategories.AppSettingsStoreSave, ex, $"一時ファイルを削除できませんでした: {temporaryPath}");
            }
        }
    }
}
