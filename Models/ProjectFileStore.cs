using System.Text;
using System.Text.Json;

namespace OtoShelf.Models;

public sealed record ProjectLoadResult(OnsoProject Project, bool ImportedFromNativeJson);

public static class ProjectFileStore
{
    private const long MaximumFileSize = 128 * 1024 * 1024;

    public static ProjectLoadResult Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path);
        var fileInfo = new FileInfo(fullPath);
        if (!fileInfo.Exists)
            throw new FileNotFoundException("プロジェクトファイルが見つかりません。", fullPath);
        if (fileInfo.Length > MaximumFileSize)
            throw new InvalidDataException("プロジェクトファイルが大きすぎます。");

        var bytes = File.ReadAllBytes(fullPath);
        var content = bytes.AsMemory();
        if (content.Span.StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }))
            content = content[3..];

        using var document = JsonDocument.Parse(content, new JsonDocumentOptions { MaxDepth = 64 });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("プロジェクトファイルのルートはJSONオブジェクトである必要があります。");

        if (IsNativeProjectJson(root))
            return new ProjectLoadResult(NativeProjectImporter.Import(fullPath, root), ImportedFromNativeJson: true);

        var loaded = root.Deserialize<OnsoProject>()
            ?? throw new InvalidDataException("プロジェクトファイルが空です。");
        NormalizeLoadedProject(loaded, Path.GetDirectoryName(fullPath) ?? string.Empty);
        return new ProjectLoadResult(loaded, ImportedFromNativeJson: false);
    }

    private static bool IsNativeProjectJson(JsonElement root)
    {
        if (root.TryGetProperty("SongData", out var songs) && songs.ValueKind == JsonValueKind.Array)
            return true;

        return root.TryGetProperty("Version", out var version) && version.ValueKind == JsonValueKind.String;
    }

    private static void NormalizeLoadedProject(OnsoProject loaded, string projectDirectory)
    {
        loaded.Lyrics ??= string.Empty;
        loaded.Phonemes ??= [];
        loaded.AudioSources ??= [];
        loaded.AudioFolders ??= [];
        loaded.LyricAssignments ??= [];
        loaded.TargetPitches ??= [];
        loaded.EnglishReadingOverrides = Audio.EnglishKanaConverter.NormalizeOverrides(loaded.EnglishReadingOverrides);
        foreach (var source in loaded.AudioSources)
        {
            if (source is null)
                throw new InvalidDataException("素材情報にnullの項目があります。");
            source.Tags ??= [];
            source.Memo ??= string.Empty;
            source.TargetPitches ??= [];
        }
        foreach (var entry in loaded.Phonemes)
        {
            if (entry is null)
                throw new InvalidDataException("音素情報にnullの項目があります。");
        }
        foreach (var assignment in loaded.LyricAssignments)
        {
            if (assignment is null)
                throw new InvalidDataException("歌詞割当情報にnullの項目があります。");
        }

        if (!string.IsNullOrWhiteSpace(loaded.AudioFilePath))
            loaded.AudioFilePath = ResolveProjectPath(loaded.AudioFilePath, projectDirectory);
        if (!string.IsNullOrWhiteSpace(loaded.IconImagePath))
            loaded.IconImagePath = ResolveProjectPath(loaded.IconImagePath, projectDirectory);
        foreach (var source in loaded.AudioSources)
        {
            if (string.IsNullOrWhiteSpace(source.ResolvedPath))
                source.ResolvedPath = source.OriginalPath;
            source.ResolvedPath = ResolveProjectPath(source.ResolvedPath, projectDirectory);
            source.OriginalPath = ResolveProjectPath(source.OriginalPath, projectDirectory);
        }
        for (var index = 0; index < loaded.AudioFolders.Count; index++)
        {
            if (string.IsNullOrWhiteSpace(loaded.AudioFolders[index]))
                throw new InvalidDataException("素材フォルダーのパスが空です。");
            loaded.AudioFolders[index] = ResolveProjectPath(loaded.AudioFolders[index], projectDirectory);
        }
        if (loaded.AudioSources.Count == 0 && !string.IsNullOrEmpty(loaded.AudioFilePath))
        {
            loaded.AudioSources.Add(new AudioSourceInfo
            {
                OriginalPath = loaded.AudioFilePath,
                ResolvedPath = loaded.AudioFilePath,
                FileName = Path.GetFileNameWithoutExtension(loaded.AudioFilePath),
                Lyrics = loaded.Lyrics
            });
        }
        if (string.IsNullOrEmpty(loaded.AudioFilePath) && loaded.AudioSources.Count > 0)
            loaded.AudioFilePath = loaded.AudioSources[0].ResolvedPath;

        var audioPath = loaded.AudioFilePath ?? string.Empty;
        foreach (var entry in loaded.Phonemes)
        {
            if (string.IsNullOrWhiteSpace(entry.SourceAudioPath))
                entry.SourceAudioPath = audioPath;
            else
                entry.SourceAudioPath = ResolveProjectPath(entry.SourceAudioPath, projectDirectory);
            entry.ExportedAudioPath = ResolveProjectPath(entry.ExportedAudioPath, projectDirectory);
        }
        foreach (var assignment in loaded.LyricAssignments)
        {
            if (string.IsNullOrWhiteSpace(assignment.AudioSourcePath))
                assignment.AudioSourcePath = audioPath;
            else
                assignment.AudioSourcePath = ResolveProjectPath(assignment.AudioSourcePath, projectDirectory);
        }
        if (loaded.LyricAssignments.Count == 0)
        {
            loaded.LyricAssignments = loaded.Phonemes
                .Where(entry => entry.LyricPosition.HasValue)
                .Select(entry => new LyricAssignment
                {
                    PhonemeEntryId = entry.Id,
                    Position = entry.LyricPosition!.Value,
                    AudioSourcePath = entry.SourceAudioPath
                })
                .ToList();
        }
    }

    private static string ResolveProjectPath(string path, string projectDirectory)
    {
        if (string.IsNullOrWhiteSpace(path))
            return string.Empty;

        try
        {
            return Path.GetFullPath(Path.IsPathFullyQualified(path) ? path : Path.Combine(projectDirectory, path));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new InvalidDataException($"プロジェクト内のパスが不正です: {path}", ex);
        }
    }

    public static void Save(string path, string contents)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(contents);

        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath)
            ?? throw new ArgumentException("保存先フォルダーを判定できません。", nameof(path));
        Directory.CreateDirectory(directory);

        var temporaryPath = Path.Combine(directory, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");
        var backupPath = fullPath + ".bak";
        var temporaryBackupPath = Path.Combine(directory, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.bak.tmp");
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
                writer.Write(contents);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }

            if (File.Exists(fullPath))
            {
                File.Copy(fullPath, temporaryBackupPath);
                File.Move(temporaryBackupPath, backupPath, overwrite: true);
                File.Replace(temporaryPath, fullPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
            }
            else
            {
                File.Move(temporaryPath, fullPath);
            }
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
                AppLog.Write("ProjectFileStore.Save", ex, $"一時ファイルを削除できませんでした: {temporaryPath}");
            }
            try
            {
                if (File.Exists(temporaryBackupPath))
                    File.Delete(temporaryBackupPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.Write("ProjectFileStore.Save", ex, $"一時バックアップを削除できませんでした: {temporaryBackupPath}");
            }
        }
    }
}
