using OtoShelf;

namespace OtoShelf.Tests;

/// <summary>
/// ErrorReporting.Describe のアーム順序（A-1）のテスト。
/// 日本語メッセージ付き InvalidDataException は IOException の汎用文面ではなく
/// 原文で表示されること。
/// </summary>
public sealed class ErrorReportingTests
{
    [Fact]
    public void DescribeJapaneseInvalidDataExceptionReturnsOriginalMessage()
    {
        const string message = "WAVファイルではありません。";

        var result = ErrorReporting.Describe(new InvalidDataException(message));

        Assert.Equal(message, result);
    }

    [Fact]
    public void DescribeNonJapaneseInvalidDataExceptionReturnsGenericMessage()
    {
        var result = ErrorReporting.Describe(new InvalidDataException("Not a WAVE file."));

        Assert.Equal("データの形式が正しくありません。対応している形式のファイルか確認してください。", result);
    }

    [Fact]
    public void DescribeIOExceptionReturnsGenericMessage()
    {
        var result = ErrorReporting.Describe(new IOException("Disk full."));

        Assert.Equal("ファイルの読み書きに失敗しました。空き容量と、ファイルが他のアプリで使用中でないか確認してください。", result);
    }

    [Fact]
    public void DescribeJapaneseInvalidOperationExceptionReturnsOriginalMessage()
    {
        const string message = "プロジェクトの保存先が決まっていません。";

        var result = ErrorReporting.Describe(new InvalidOperationException(message));

        Assert.Equal(message, result);
    }
}
