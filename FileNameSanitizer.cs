namespace OtoShelf;

/// <summary>
/// ファイル名に使えない文字の置換。MainForm から分離した純粋関数。
/// </summary>
internal static class FileNameSanitizer
{
public static string Sanitize(string value)
{
    var invalid = Path.GetInvalidFileNameChars().ToHashSet();
    var sanitized = string.Concat(value.Select(character => invalid.Contains(character) ? '_' : character)).Trim();
    return string.IsNullOrWhiteSpace(sanitized) ? "phoneme" : sanitized;
}
}
