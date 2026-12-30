using System.Text.Json;
using OtoShelf.Models;

namespace OtoShelf;

/// <summary>
/// プロジェクトファイルへの保存処理。MainForm から分離した。
/// 保存先の選択や画面表示は呼び出し側が行い、ここでは上書き可否の判定と
/// 直列化・原子的書き込みだけを行う。
/// </summary>
internal static class ProjectFileService
{
    private static readonly JsonSerializerOptions IndentedJsonOptions = new() { WriteIndented = true };

    /// <summary>保存先がインポート元の音素DB形式JSONそのものかどうか。</summary>
    public static bool IsNativeSourceOverwrite(OnsoProject project, string fullTargetPath) =>
        !string.IsNullOrWhiteSpace(project.NativeSourceJsonPath)
        && string.Equals(
            fullTargetPath,
            Path.GetFullPath(project.NativeSourceJsonPath),
            StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 背景の自動保存と書き込みが競合しないよう先に保留分を書き切り、
    /// バージョンと名前を確定してからプロジェクトを保存する。
    /// バージョンと名前は保存用の値として DTO へ渡すだけにし、ライブモデルは書き換えない。
    /// </summary>
    public static void SaveProjectFile(ProjectSession session, string fullTargetPath)
    {
        session.FlushAutoSave();
        var json = BuildProjectJson(session.Project, fullTargetPath);
        ProjectFileStore.Save(fullTargetPath, json);
    }

    /// <summary>
    /// ライブモデルを書き換えずに保存用 JSON を作る。Version と名前は保存用の値
    /// として DTO へ渡すだけにする。手動保存と自動保存の両方で使う。
    /// 自動保存の JSON も手動保存と同一になる（IconImagePath の相対化・
    /// Base64 埋め込み時の null 化を含む）。
    /// </summary>
    internal static string BuildProjectJson(OnsoProject project, string fullTargetPath)
    {
        var version = 2;
        var name = string.IsNullOrWhiteSpace(project.Name)
            ? Path.GetFileNameWithoutExtension(fullTargetPath)
            : project.Name;
        var projectDirectory = Path.GetDirectoryName(fullTargetPath);
        var iconImagePath = project.IconImagePath;
        // Base64 埋め込みアイコンがある場合は、外部パスを保存しない（プロジェクトJSON単体で完結させる）。
        if (!string.IsNullOrWhiteSpace(project.IconImageBase64))
            iconImagePath = null;
        else if (!string.IsNullOrWhiteSpace(iconImagePath) && !string.IsNullOrWhiteSpace(projectDirectory))
            iconImagePath = ToRelativePathIfInside(iconImagePath, projectDirectory);

        // ライブモデルは書き換えず、保存用のコピーに相対パスを詰めてシリアライズする。
        var dto = new ProjectSaveDto(
            version,
            name,
            project.NativeFormatVersion,
            project.NativeSourceJsonPath,
            project.AudioFilePath,
            iconImagePath,
            project.IconImageBase64,
            project.Lyrics,
            project.TargetPitches,
            project.EnglishReadingOverrides,
            project.Phonemes,
            project.AudioSources,
            project.AudioFolders,
            project.LyricAssignments);
        return JsonSerializer.Serialize(dto, IndentedJsonOptions);
    }

    private static string ToRelativePathIfInside(string path, string baseDirectory)
    {
        if (!Path.IsPathFullyQualified(path))
            return path;

        try
        {
            var fullPath = Path.GetFullPath(path);
            var fullBase = Path.TrimEndingDirectorySeparator(Path.GetFullPath(baseDirectory)) + Path.DirectorySeparatorChar;
            if (fullPath.StartsWith(fullBase, StringComparison.OrdinalIgnoreCase))
                return Path.GetRelativePath(baseDirectory, fullPath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            // 相対化できない場合は元の絶対パスのまま保存する。
        }

        return path;
    }

    /// <summary>
    /// 保存専用 DTO。OnsoProject と同じプロパティを同じ順序・同じ型で並べ、
    /// 同じ JsonSerializerOptions でシリアライズするため、保存する JSON は
    /// ライブモデルを直接シリアライズした場合と同一になる。IconImagePath
    /// だけ保存用の相対パスを入れ、Base64 埋め込みアイコンがある場合は null にする。
    /// OnsoProject にプロパティを追加したら、ここにも同じ順序・同じ型で追加すること。
    /// 追加を忘れると保存 JSON から漏れる。
    /// </summary>
    private sealed record ProjectSaveDto(
        int Version,
        string Name,
        string? NativeFormatVersion,
        string? NativeSourceJsonPath,
        string? AudioFilePath,
        string? IconImagePath,
        string? IconImageBase64,
        string Lyrics,
        List<double?> TargetPitches,
        Dictionary<string, string> EnglishReadingOverrides,
        List<PhonemeEntry> Phonemes,
        List<AudioSourceInfo> AudioSources,
        List<string> AudioFolders,
        List<LyricAssignment> LyricAssignments);
}
