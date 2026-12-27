using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace OtoShelf;

/// <summary>
/// ナビゲーションの波形アイコン画像およびカスタムアイコン画像の生成。MainForm から分離した。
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
        graphics.SmoothingMode = SmoothingMode.AntiAlias;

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

    /// <summary>登録されたアイコン画像をナビ領域サイズへ収めて描画する（無効時は少し薄く表示）。</summary>
    public static Bitmap CreateFromImage(Bitmap source, bool enabled)
    {
        ArgumentNullException.ThrowIfNull(source);
        using var badgeFont = UiTheme.CreateFont(-2f, FontStyle.Bold);
        var layout = MainNavigationLayout.ComputeNavWaveImageLayout(
            UiTheme.BaseFontSize,
            MeasureTextHeight());
        var bitmap = new Bitmap(layout.Width, layout.Height);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.Clear(UiTheme.SurfaceElevated);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;

        var pad = UiTheme.ScaleDimension(4, UiTheme.BaseFontSize);
        var side = Math.Max(16, Math.Min(layout.Width, layout.Height) - pad * 2);
        var destRect = new Rectangle((layout.Width - side) / 2, (layout.Height - side) / 2, side, side);

        // 中央トリミング（正方形フィット）
        var cropSide = Math.Min(source.Width, source.Height);
        var srcRect = new Rectangle((source.Width - cropSide) / 2, (source.Height - cropSide) / 2, cropSide, cropSide);

        using var attributes = new ImageAttributes();
        if (!enabled)
        {
            var matrix = new ColorMatrix { Matrix33 = 0.65f };
            attributes.SetColorMatrix(matrix, ColorMatrixFlag.Default, ColorAdjustType.Bitmap);
        }

        graphics.DrawImage(source, destRect, srcRect.X, srcRect.Y, srcRect.Width, srcRect.Height, GraphicsUnit.Pixel, attributes);

        // 右下に小さな .wav バッジを重ね、DAW へドラッグできることを示す。
        var badgeText = ".wav";
        var textSize = TextRenderer.MeasureText(badgeText, badgeFont);
        var badgeW = Math.Min(destRect.Width, textSize.Width + 4);
        var badgeH = Math.Min(destRect.Height, textSize.Height + 1);
        var badgeRect = new Rectangle(destRect.Right - badgeW, destRect.Bottom - badgeH, badgeW, badgeH);
        using (var bg = new SolidBrush(Color.FromArgb(enabled ? 210 : 140, 20, 20, 24)))
            graphics.FillRectangle(bg, badgeRect);
        TextRenderer.DrawText(
            graphics,
            badgeText,
            badgeFont,
            badgeRect,
            enabled ? Color.White : Color.Gainsboro,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

        return bitmap;
    }
}
