namespace OtoShelf;

/// <summary>
/// シンボリックリンク／ジャンクションを解決したパスを返す共通ヘルパー。
/// </summary>
internal static class PathLinkResolver
{
    /// <summary>
    /// シンボリックリンク／ジャンクションを解決したパスを返す。解決できない
    /// 場合（存在しないパス、リンクでないパス等）は元のパスを返す。
    /// 存在しないパスは、存在する祖先フォルダーまで遡って解決し、残りを結合する。
    /// </summary>
    public static string ResolveLinkTargetOrOriginal(string path)
    {
        try
        {
            // File.ResolveLinkTarget はファイルリンク用で、ディレクトリの
            // ジャンクション／シンボリックリンクは解決できない場合があるため、
            // ディレクトリの場合は Directory.ResolveLinkTarget を使う。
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
}
