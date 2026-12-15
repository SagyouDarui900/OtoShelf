namespace OtoShelf;

/// <summary>%LOCALAPPDATA%\OtoShelf\logs へ例外と警告を記録する。記録の失敗でアプリを止めない。</summary>
internal static class AppLog
{
    private static readonly object WriteLock = new();

    public static string LogDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "OtoShelf",
        "logs");

    public static string CurrentLogPath => Path.Combine(LogDirectory, $"otoshelf-{DateTime.Now:yyyyMMdd}.log");

    public static void Write(string category, Exception? exception, string? detail = null)
    {
        try
        {
            var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{category}]";
            if (!string.IsNullOrWhiteSpace(detail))
                line += $" {detail}";
            if (exception is not null)
                line += Environment.NewLine + exception;

            lock (WriteLock)
            {
                Directory.CreateDirectory(LogDirectory);
                File.AppendAllText(CurrentLogPath, line + Environment.NewLine);
            }
        }
        catch
        {
            // ログ書き込みの失敗で本来の処理を止めない。
        }
    }
}
