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
        var json = JsonSerializer.Serialize(project, IndentedJsonOptions);
        ProjectFileStore.Save(fullTargetPath, json);
    }
}
