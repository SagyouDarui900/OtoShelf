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
    /// </summary>
    public static void SaveProjectFile(ProjectSession session, string fullTargetPath)
    {
        session.FlushAutoSave();
        var project = session.Project;
        project.Version = 2;
        if (string.IsNullOrWhiteSpace(project.Name))
            project.Name = Path.GetFileNameWithoutExtension(fullTargetPath);
        var projectDirectory = Path.GetDirectoryName(fullTargetPath);
        var originalIconPath = project.IconImagePath;
        if (!string.IsNullOrWhiteSpace(originalIconPath) && !string.IsNullOrWhiteSpace(projectDirectory))
            project.IconImagePath = ToRelativePathIfInside(originalIconPath, projectDirectory);

        string json;
        try
        {
            json = JsonSerializer.Serialize(project, IndentedJsonOptions);
        }
        finally
        {
            project.IconImagePath = originalIconPath;
        }
        ProjectFileStore.Save(fullTargetPath, json);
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
}
