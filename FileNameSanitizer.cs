namespace OtoShelf;

/// <summary>
/// ファイル名に使えない文字の置換。MainForm から分離した純粋関数。
/// </summary>
internal static class FileNameSanitizer
{
    private static readonly HashSet<char> InvalidChars = Path.GetInvalidFileNameChars().ToHashSet();

    public static string Sanitize(string value)
    {
        var sanitized = string.Concat(value.Select(character => InvalidChars.Contains(character) ? '_' : character))
            .Trim()
            .TrimEnd('.', ' ');
        if (string.IsNullOrWhiteSpace(sanitized))
            return "phoneme";

        var dotIndex = sanitized.IndexOf('.');
        var baseName = (dotIndex >= 0 ? sanitized[..dotIndex] : sanitized).TrimEnd('.', ' ');
        if (IsReservedDeviceName(baseName))
            sanitized = dotIndex >= 0 ? baseName + "_" + sanitized[dotIndex..] : sanitized + "_";

        return sanitized;
    }

    private static bool IsReservedDeviceName(string baseName) =>
        baseName.Equals("CON", StringComparison.OrdinalIgnoreCase)
        || baseName.Equals("PRN", StringComparison.OrdinalIgnoreCase)
        || baseName.Equals("AUX", StringComparison.OrdinalIgnoreCase)
        || baseName.Equals("NUL", StringComparison.OrdinalIgnoreCase)
        || baseName.Equals("CONIN$", StringComparison.OrdinalIgnoreCase)
        || baseName.Equals("CONOUT$", StringComparison.OrdinalIgnoreCase)
        || (baseName.Length == 4
            && (baseName.StartsWith("COM", StringComparison.OrdinalIgnoreCase)
                || baseName.StartsWith("LPT", StringComparison.OrdinalIgnoreCase))
            && baseName[3] is >= '1' and <= '9');
}
