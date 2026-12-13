using System.Text.Json;

namespace OnsoDb.Models;

public sealed class AppSettings
{
    public bool AutoSaveProject { get; set; }
    public bool RegisterAllCharacters { get; set; }
    public bool GenerateTableOnTabSwitch { get; set; } = true;
    public bool ShowSingleConsonant { get; set; } = true;
    public bool ShowAllRowsWhenSearchEmpty { get; set; } = true;
    public string WaveOutputPath { get; set; } = @".\waves";
    public bool OrganizeClipsByProject { get; set; } = true;
    public int ClipMarginMilliseconds { get; set; } = 100;
    public bool AutoGeneratePhonemeWav { get; set; } = true;
    public bool AutoPlayOnTableSelect { get; set; }
    public bool CollapseAudioPitchGraph { get; set; }
    public bool CollapseAudioPreviewPane { get; set; }
    public bool AutoPlayAudioListOnSelect { get; set; }
    public bool LoopAudioListPlayback { get; set; }
    public bool ContinuousAudioListPlayback { get; set; }

    public AppSettings Clone() => new()
    {
        AutoSaveProject = AutoSaveProject,
        RegisterAllCharacters = RegisterAllCharacters,
        GenerateTableOnTabSwitch = GenerateTableOnTabSwitch,
        ShowSingleConsonant = ShowSingleConsonant,
        ShowAllRowsWhenSearchEmpty = ShowAllRowsWhenSearchEmpty,
        WaveOutputPath = WaveOutputPath,
        OrganizeClipsByProject = OrganizeClipsByProject,
        ClipMarginMilliseconds = ClipMarginMilliseconds,
        AutoGeneratePhonemeWav = AutoGeneratePhonemeWav,
        AutoPlayOnTableSelect = AutoPlayOnTableSelect,
        CollapseAudioPitchGraph = CollapseAudioPitchGraph,
        CollapseAudioPreviewPane = CollapseAudioPreviewPane,
        AutoPlayAudioListOnSelect = AutoPlayAudioListOnSelect,
        LoopAudioListPlayback = LoopAudioListPlayback,
        ContinuousAudioListPlayback = ContinuousAudioListPlayback
    };

    public string ResolveWaveOutputDirectory(string? baseDirectory = null)
    {
        var configured = string.IsNullOrWhiteSpace(WaveOutputPath) ? @".\waves" : WaveOutputPath.Trim();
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
                loaded.WaveOutputPath = @".\waves";
            loaded.ClipMarginMilliseconds = Math.Clamp(loaded.ClipMarginMilliseconds, 0, 2000);
            return loaded;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return new AppSettings();
        }
    }

    public static void Save(AppSettings settings, string? path = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var targetPath = path ?? DefaultSettingsPath;
        var directory = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);

        var json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(targetPath, json);
    }
}
