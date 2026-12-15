namespace OtoShelf;

/// <summary>
/// ナビゲーションの波形アイコン画像の生成。MainForm から分離した。
/// </summary>
internal static class NavWaveImageFactory
{
public static int MeasureTextHeight()
{
    using var font = UiTheme.CreateFont(1f, FontStyle.Bold);
    return TextRenderer.MeasureText(".wav", font).Height;
}

public static Bitmap Create(bool enabled)
{
    using var font = UiTheme.CreateFont(1f, FontStyle.Bold);
    var layout = MainNavigationLayout.ComputeNavWaveImageLayout(
        UiTheme.BaseFontSize,
        TextRenderer.MeasureText(".wav", font).Height);
    var bitmap = new Bitmap(layout.Width, layout.Height);
    using var graphics = Graphics.FromImage(bitmap);
    graphics.Clear(UiTheme.SurfaceElevated);
    graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

    var barColor = enabled ? UiTheme.TextPrimary : UiTheme.TextMuted;
    using var barBrush = new SolidBrush(barColor);
    int[] baseHeights = [10, 22, 34, 18, 40, 28, 44, 24, 36, 16, 30, 12];
    var totalWidth = baseHeights.Length * layout.BarWidth + (baseHeights.Length - 1) * layout.BarGap;
    var x = (bitmap.Width - totalWidth) / 2;
    foreach (var baseHeight in baseHeights)
    {
        var height = UiTheme.ScaleDimension(baseHeight, UiTheme.BaseFontSize);
        graphics.FillRectangle(barBrush, x, layout.BarCenterY - height / 2, layout.BarWidth, height);
        x += layout.BarWidth + layout.BarGap;
    }

    TextRenderer.DrawText(
        graphics,
        ".wav",
        font,
        new Rectangle(0, layout.TextTop, bitmap.Width, layout.TextHeight),
        barColor,
        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    return bitmap;
}
}
