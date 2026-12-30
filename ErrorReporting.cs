using System.Runtime.InteropServices;
using NAudio;

namespace OtoShelf;

/// <summary>
/// 例外を利用者向けの日本語説明に変換し、元の例外情報をログへ分離する。
/// 画面表示には英語の技術メッセージをそのまま出さない。
/// </summary>
internal static class ErrorReporting
{
    public const string RepositoryIssuesUrl = "https://github.com/SagyouDarui900/OtoShelf/issues";

    /// <summary>例外の種類に応じた日本語の説明と対処の手がかりを返す。</summary>
    public static string Describe(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception switch
        {
            FileNotFoundException or DirectoryNotFoundException =>
                "ファイルが見つかりません。移動・削除されていないか確認してください。",
            UnauthorizedAccessException =>
                "ファイルにアクセスできません。他のアプリで開いていないか、保存先への書き込み権限があるか確認してください。",
            System.Text.Json.JsonException =>
                "ファイルの形式が正しくありません。OtoShelfのプロジェクトファイルか、音素DB形式のJSONか確認してください。",
            InvalidDataException when ContainsJapanese(exception.Message) =>
                exception.Message,
            InvalidDataException when !ContainsJapanese(exception.Message) =>
                "データの形式が正しくありません。対応している形式のファイルか確認してください。",
            IOException =>
                "ファイルの読み書きに失敗しました。空き容量と、ファイルが他のアプリで使用中でないか確認してください。",
            COMException or MmException =>
                "音声の再生または読み取りでエラーが発生しました。出力デバイスの接続と設定を確認してください。",
            OutOfMemoryException =>
                "メモリが不足しています。他のアプリを閉じてから、もう一度試してください。",
            _ when ContainsJapanese(exception.Message) =>
                exception.Message,
            _ => "予期しないエラーが発生しました。もう一度試しても直らない場合は、ログを添えて問題を報告してください。"
        };
    }

    /// <summary>ステータスバー向けの短い文面を作り、例外をログへ記録する。</summary>
    public static string StatusText(string headline, Exception exception)
    {
        AppLog.Write(AppLogCategories.Error, exception, headline);
        return $"{headline}: {Describe(exception)}";
    }

    /// <summary>エラーダイアログを表示し、例外をログへ記録する。</summary>
    public static void ShowError(IWin32Window? owner, string headline, Exception exception, string title = "エラー", MessageBoxIcon icon = MessageBoxIcon.Error)
    {
        AppLog.Write(AppLogCategories.Error, exception, headline);
        var text =
            $"{headline}。\n{Describe(exception)}\n\n" +
            $"詳細はログに記録しました: {AppLog.CurrentLogPath}\n" +
            "繰り返し発生する場合は、ログを添えてGitHub Issuesへ報告してください。";
        MessageBox.Show(owner, text, title, MessageBoxButtons.OK, icon);
    }

    /// <summary>未処理例外のダイアログを表示する（Program のハンドラから使う）。</summary>
    public static void ShowUnhandledError(Exception exception, bool canContinue)
    {
        AppLog.Write(AppLogCategories.Unhandled, exception);
        var text =
            "予期しないエラーが発生しました。\n" +
            (canContinue
                ? "作業は続けられますが、念のためプロジェクトを保存してください。\n"
                : "アプリケーションを終了します。保存していない変更は失われる場合があります。\n") +
            $"\n詳細はログに記録しました: {AppLog.CurrentLogPath}\n" +
            "繰り返し発生する場合は、ログを添えてGitHub Issuesへ報告してください。";
        MessageBox.Show(text, "OtoShelf - エラー", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    private static bool ContainsJapanese(string text)
    {
        foreach (var ch in text)
        {
            if ((ch >= '぀' && ch <= 'ヿ') || (ch >= '一' && ch <= '鿿'))
                return true;
        }
        return false;
    }
}
