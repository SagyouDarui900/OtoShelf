using OtoShelf;

namespace OtoShelf.Tests;

/// <summary>
/// 目標ピッチの表示用クランプ（C-1）のテスト。巨大な有限値でも
/// OverflowException にならず、UI の範囲（36〜84）へ寄せられること。
/// </summary>
public sealed class LyricTableTargetPitchTests
{
    [Theory]
    [InlineData(1e30, 84)]
    [InlineData(-1e30, 36)]
    [InlineData(100.0, 84)]
    [InlineData(0.0, 36)]
    [InlineData(69.4, 69)]
    [InlineData(69.6, 70)]
    [InlineData(36.0, 36)]
    [InlineData(84.0, 84)]
    public void ClampTargetPitchForDisplayClampsToUiRange(double pitch, decimal expected)
    {
        Assert.Equal(expected, LyricTableView.ClampTargetPitchForDisplay(pitch, 36m, 84m));
    }

    [Fact]
    public void ClampTargetPitchForDisplayDoesNotThrowForHugeFiniteValue()
    {
        // 修正前は (decimal) キャストがクランプより先で OverflowException になった。
        var exception = Record.Exception(() =>
            LyricTableView.ClampTargetPitchForDisplay(1e30, 36m, 84m));
        Assert.Null(exception);
    }
}
