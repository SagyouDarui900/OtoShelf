using System.Text;
using System.Text.Json;

namespace OtoShelf.Models;

public sealed record ProjectLoadResult(OnsoProject Project, bool ImportedFromNativeJson, bool IconSkipped = false);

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

        // サイズ検査と読み込みを同じストリームで行う。FileInfo での事前検査だけでは、
        // 検査後にファイルが伸びた場合に上限を超えて読み込む（TOCTOU）。
        byte[] bytes;
        using (var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            if (stream.Length > MaximumFileSize)
                throw new InvalidDataException("プロジェクトファイルが大きすぎます。");
            bytes = new byte[checked((int)stream.Length)];
            stream.ReadExactly(bytes);
        }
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
        var iconSkipped = NormalizeLoadedProject(loaded, Path.GetDirectoryName(fullPath) ?? string.Empty);
        return new ProjectLoadResult(loaded, ImportedFromNativeJson: false, IconSkipped: iconSkipped);
    }

    private static bool IsNativeProjectJson(JsonElement root)
    {
        if (root.TryGetProperty("SongData", out var songs) && songs.ValueKind == JsonValueKind.Array)
            return true;

        return root.TryGetProperty("Version", out var version) && version.ValueKind == JsonValueKind.String;
    }

    // アイコン画像の読み込みをスキップしたかどうかを返す。スキップした場合は呼び出し側で画面に表示する。
    private static bool NormalizeLoadedProject(OnsoProject loaded, string projectDirectory)
    {
        var iconSkipped = false;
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
            // System.Text.Json は JSON の null を非 null 型の string にもそのまま代入するため、
            // 手編集・外部生成のプロジェクトで null が混ざると後段で NullReferenceException になる。
            // 文字列フィールドはここで空文字へ戻す（SourceAudioPath / ExportedAudioPath は後段で解決する）。
            entry.Label ??= string.Empty;
            entry.FileName ??= string.Empty;
            entry.Pronunciation ??= string.Empty;
            entry.Consonant ??= string.Empty;
            entry.Vowel ??= string.Empty;
            entry.Memo ??= string.Empty;
            entry.PreviousVowel ??= string.Empty;
            entry.NextConsonant ??= string.Empty;
            entry.PitchLabel ??= string.Empty;
            entry.NativePreviousWord ??= string.Empty;
            entry.NativeNextWord ??= string.Empty;
        }
        foreach (var assignment in loaded.LyricAssignments)
        {
            if (assignment is null)
                throw new InvalidDataException("歌詞割当情報にnullの項目があります。");
        }

        if (!string.IsNullOrWhiteSpace(loaded.AudioFilePath))
            loaded.AudioFilePath = ResolveProjectPath(loaded.AudioFilePath, projectDirectory);
        if (!string.IsNullOrWhiteSpace(loaded.IconImagePath))
        {
            var resolvedIcon = ResolveProjectPath(loaded.IconImagePath, projectDirectory, ProjectPathKind.Icon);
            iconSkipped = string.IsNullOrEmpty(resolvedIcon);
            loaded.IconImagePath = resolvedIcon;
        }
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

        return iconSkipped;
    }

    private enum ProjectPathKind
    {
        Other,
        Icon
    }

    private static string ResolveProjectPath(string path, string projectDirectory, ProjectPathKind kind = ProjectPathKind.Other)
    {
        if (string.IsNullOrWhiteSpace(path))
            return string.Empty;

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(Path.IsPathFullyQualified(path) ? path : Path.Combine(projectDirectory, path));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new InvalidDataException($"プロジェクト内のパスが不正です: {path}", ex);
        }

        // シンボリックリンク／ジャンクション経由の脱出を防ぐため、比較は解決済みパスで行う。
        // リンク自体は拒否しない。絶対パス（非 UNC）を正当な使い方として通す設計と
        // 整合させるためで、ユーザー自身が置いたリンク先も正当な使い方として扱う。
        // 返すパスは元の fullPath のままにし、保存時の表示や比較対象は変えない。
        var resolvedFullPath = ResolveLinkTargetOrOriginal(fullPath);
        // 落とす対象は UNC パスと、相対パスで `..` によりプロジェクト外へ脱出するものに絞る。
        // 絶対パス（非 UNC）はこのアプリ自身がユーザー選択を保存する形式であり、アイコンも
        // 音声ファイルもプロジェクト外に置く正当な使い方があるため、そのまま残す。
        var isUnc = IsUncPath(resolvedFullPath);
        var isRelativeEscape = !isUnc && !Path.IsPathFullyQualified(path) && IsOutsideProjectDirectory(resolvedFullPath, ResolveLinkTargetOrOriginal(projectDirectory));
        if (!isUnc && !isRelativeEscape)
            return fullPath;

        var reason = isUnc ? "UNCパス" : "プロジェクトフォルダー外への相対パス";
        if (kind == ProjectPathKind.Icon)
        {
            // アイコンは読み込み時に UI スレッドで自動的に読み込まれる
            // (MainNavigationController.UpdateBadge -> EnsureBadgeImages -> WicImageLoader.LoadBitmap)。
            // UNC パスではネットワークアクセスが発生しうるため、またプロジェクト外への
            // 脱出パスでは意図しないファイルの読み込みにつながるため、アイコンとしては扱わない。
            AppLog.Write(AppLogCategories.ProjectFileStoreLoad, null, $"アイコン画像の{reason}のため自動読み込みをスキップしました: {path}");
            return string.Empty;
        }

        // 音声ファイルはユーザーが明示的に選んだもので、プロジェクト外に置く正当な
        // 使い方があるため、解決方法は変えず警告だけを出す。
        AppLog.Write(AppLogCategories.ProjectFileStoreLoad, null, $"プロジェクト内の{reason}を検出しました（パスはそのまま使います）: {path}");
        return fullPath;
    }

    /// <summary>
    /// シンボリックリンク／ジャンクションを解決したパスを返す。解決できない
    /// 場合（存在しないパス、リンクでないパス等）は元のパスを返す。
    /// 存在しないパスは、存在する祖先フォルダーまで遡って解決し、残りを結合する。
    /// </summary>
    private static string ResolveLinkTargetOrOriginal(string path)
    {
        try
        {
            // File.ResolveLinkTarget はファイルリンク用で、ディレクトリの
            // ジャンクション／シンボリックリンクは解決できない場合があるため、
            // ディレクトリの場合は Directory.ResolveLinkTarget を使う（B S-3）。
            // 解決できなかった場合は下の catch で元のパスへフォールバックする。
            var resolved = Directory.Exists(path)
                ? Directory.ResolveLinkTarget(path, returnFinalTarget: true)
                : File.ResolveLinkTarget(path, returnFinalTarget: true);
            if (resolved is not null)
                return resolved.FullName;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
        }

        var directory = Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(directory) || string.Equals(directory, path, StringComparison.OrdinalIgnoreCase))
            return path;

        var resolvedDirectory = ResolveLinkTargetOrOriginal(directory);
        if (string.Equals(resolvedDirectory, directory, StringComparison.OrdinalIgnoreCase))
            return path;
        return Path.Combine(resolvedDirectory, Path.GetFileName(path));
    }

    private static bool IsUncPath(string fullPath) =>
        fullPath.StartsWith(@"\\", StringComparison.Ordinal);

    private static bool IsOutsideProjectDirectory(string fullPath, string projectDirectory)
    {
        if (string.IsNullOrWhiteSpace(projectDirectory))
            return false;

        var fullBase = Path.TrimEndingDirectorySeparator(Path.GetFullPath(projectDirectory));
        var fullCandidate = Path.TrimEndingDirectorySeparator(fullPath);
        if (string.Equals(fullCandidate, fullBase, StringComparison.OrdinalIgnoreCase))
            return false;

        var prefix = fullBase + Path.DirectorySeparatorChar;
        return !fullCandidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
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
                AppLog.Write(AppLogCategories.ProjectFileStoreSave, ex, $"一時ファイルを削除できませんでした: {temporaryPath}");
            }
            try
            {
                if (File.Exists(temporaryBackupPath))
                    File.Delete(temporaryBackupPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.Write(AppLogCategories.ProjectFileStoreSave, ex, $"一時バックアップを削除できませんでした: {temporaryBackupPath}");
            }
        }
    }
}
