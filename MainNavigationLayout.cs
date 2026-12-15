namespace OtoShelf;

/// <summary>
/// ナビゲーションとステータスバーの寸法計算。MainForm から分離した純粋関数群。
/// </summary>
internal static class MainNavigationLayout
{
internal readonly record struct NavDimensions(
    int NavWidth,
    int NavButtonHeight,
    int NavFileLabelHeight,
    int StatusBarHeight,
    int NavIconHeight);

/// <summary>
/// ナビゲーションとステータスバーの寸法をUIフォントサイズへ連動させる。
/// 基準値はフォント9pt時の従来値（幅115、ボタン高さ38、ファイル名ラベル24、
/// ステータスバー26、アイコン82）で、倍率（フォントサイズ / 9）を掛ける。
/// </summary>
internal static NavDimensions ComputeNavDimensions(double fontSize) => new(
    UiTheme.ScaleDimension(115, fontSize),
    UiTheme.ScaleDimension(38, fontSize),
    UiTheme.ScaleDimension(24, fontSize),
    UiTheme.ScaleDimension(26, fontSize),
    UiTheme.ScaleDimension(82, fontSize));

internal readonly record struct NavWaveImageLayout(
    int Width,
    int Height,
    int BarCenterY,
    int BarWidth,
    int BarGap,
    int TextTop,
    int TextHeight);

/// <summary>
/// ナビ画像の寸法をUIフォントサイズへ連動させる。基準値はフォント9pt時の従来値
/// （幅96、バー中心30、バー幅4、間隔3、文字上端52、文字高さ20、下余白4）で、
/// 倍率（フォントサイズ / 9）を掛ける。文字高さは実測値より小さくしないため、
/// 基本サイズを大きくしても文字が領域を超えない。
/// </summary>
internal static NavWaveImageLayout ComputeNavWaveImageLayout(double fontSize, int measuredTextHeight)
{
    var textHeight = Math.Max(
        UiTheme.ScaleDimension(20, fontSize),
        Math.Max(0, measuredTextHeight));
    var textTop = UiTheme.ScaleDimension(52, fontSize);
    return new NavWaveImageLayout(
        UiTheme.ScaleDimension(96, fontSize),
        textTop + textHeight + UiTheme.ScaleDimension(4, fontSize),
        UiTheme.ScaleDimension(30, fontSize),
        UiTheme.ScaleDimension(4, fontSize),
        UiTheme.ScaleDimension(3, fontSize),
        textTop,
        textHeight);
}
}
