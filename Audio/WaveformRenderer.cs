namespace OtoShelf.Audio;

internal static class WaveformRenderer
{
    // static のまま保持する。呼び出し側は固定パレットの色と固定の線幅だけを渡すため
    // キー集合が閉じており、キャッシュは上限のある件数で止まる。
    // インスタンス化すると、破棄ライフサイクルのない利用側（WaveformThumbnailCell 等）
    // への配線変更と破棄順序の検証が必要になるため、ここでは行わない。
    private static readonly Dictionary<Color, SolidBrush> BrushCache = new();
    private static readonly Dictionary<(Color Color, float Width), Pen> PenCache = new();
    private static readonly System.Drawing.Drawing2D.GraphicsPath SharedPath = new();
    private static readonly object DrawLock = new();
    private static readonly Dictionary<int, (PointF[] Upper, PointF[] Lower, PointF[] Polygon)> BufferPool = new();
    private const int MaximumPooledWidths = 8;

    private static SolidBrush GetBrush(Color color)
    {
        if (!BrushCache.TryGetValue(color, out var brush))
        {
            brush = new SolidBrush(color);
            BrushCache[color] = brush;
        }

        return brush;
    }

    private static Pen GetPen(Color color, float width = 1f)
    {
        var key = (color, width);
        if (!PenCache.TryGetValue(key, out var pen))
        {
            pen = new Pen(color, width);
            PenCache[key] = pen;
        }

        return pen;
    }

    public static void Draw(
        Graphics graphics,
        Rectangle bounds,
        IReadOnlyList<WaveformPeak> peaks,
        int startIndex,
        int endIndex,
        Color fillColor,
        Color outlineColor,
        Color centerLineColor) =>
        Draw(graphics, bounds, peaks, startIndex, endIndex, fillColor, outlineColor, centerLineColor, amplitudeScale: 1.0);

    public static void Draw(
        Graphics graphics,
        Rectangle bounds,
        IReadOnlyList<WaveformPeak> peaks,
        int startIndex,
        int endIndex,
        Color fillColor,
        Color outlineColor,
        Color centerLineColor,
        double amplitudeScale)
    {
        // 共有バッファとキャッシュを複数スレッドから同時に使わないよう直列化する。
        // 通常の描画はUIスレッドのみだが、テスト等で並行描画されても壊れないようにする。
        lock (DrawLock)
        {
            DrawCore(graphics, bounds, peaks, startIndex, endIndex, fillColor, outlineColor, centerLineColor, amplitudeScale);
        }
    }

    /// <summary>
    /// ピーク値（-1〜1）から点のY座標を計算する。基準の振幅は
    /// bounds.Height / 2 - 2 で、<paramref name="amplitudeScale"/> を掛ける。
    /// 倍率1.0では従来の計算と一致する。結果は bounds の上下で切り取る。
    /// 有限でない倍率や0以下の倍率は1.0として扱う。
    /// </summary>
    public static float ComputePointY(Rectangle bounds, float peakValue, double amplitudeScale)
    {
        var centerY = bounds.Top + bounds.Height / 2f;
        var baseAmplitudeScale = Math.Max(0, bounds.Height / 2f - 2);
        var scale = double.IsFinite(amplitudeScale) && amplitudeScale > 0 ? (float)amplitudeScale : 1f;
        var y = centerY - peakValue * baseAmplitudeScale * scale;
        return Math.Clamp(y, bounds.Top, bounds.Bottom);
    }

    private static void DrawCore(
        Graphics graphics,
        Rectangle bounds,
        IReadOnlyList<WaveformPeak> peaks,
        int startIndex,
        int endIndex,
        Color fillColor,
        Color outlineColor,
        Color centerLineColor,
        double amplitudeScale)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0 || peaks.Count == 0)
            return;

        startIndex = Math.Clamp(startIndex, 0, peaks.Count - 1);
        endIndex = Math.Clamp(endIndex, startIndex + 1, peaks.Count);
        var sampleCount = endIndex - startIndex;
        var centerY = bounds.Top + bounds.Height / 2f;
        if (!BufferPool.TryGetValue(bounds.Width, out var buffers))
        {
            if (BufferPool.Count >= MaximumPooledWidths)
                BufferPool.Clear();
            buffers = (new PointF[bounds.Width], new PointF[bounds.Width], new PointF[bounds.Width * 2]);
            BufferPool[bounds.Width] = buffers;
        }

        var upperPoints = buffers.Upper;
        var lowerPoints = buffers.Lower;
        var polygonPoints = buffers.Polygon;

        for (var x = 0; x < bounds.Width; x++)
        {
            var from = startIndex + (int)((long)x * sampleCount / bounds.Width);
            var to = startIndex + (int)((long)(x + 1) * sampleCount / bounds.Width);
            if (to <= from)
                to = Math.Min(from + 1, endIndex);

            var minimum = 0f;
            var maximum = 0f;
            for (var index = from; index < to; index++)
            {
                var peakMin = peaks[index].Minimum;
                var peakMax = peaks[index].Maximum;
                if (float.IsFinite(peakMin))
                    minimum = Math.Min(minimum, peakMin);
                if (float.IsFinite(peakMax))
                    maximum = Math.Max(maximum, peakMax);
            }

            var xPosition = bounds.Left + x;
            upperPoints[x] = new PointF(xPosition, ComputePointY(bounds, maximum, amplitudeScale));
            lowerPoints[x] = new PointF(xPosition, ComputePointY(bounds, minimum, amplitudeScale));
            polygonPoints[x] = upperPoints[x];
            polygonPoints[polygonPoints.Length - 1 - x] = lowerPoints[x];
        }

        var smoothingMode = graphics.SmoothingMode;
        try
        {
            graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            if (bounds.Width > 1)
            {
                SharedPath.Reset();
                SharedPath.AddPolygon(polygonPoints);
                graphics.FillPath(GetBrush(fillColor), SharedPath);
                var outline = GetPen(outlineColor);
                graphics.DrawLines(outline, upperPoints);
                graphics.DrawLines(outline, lowerPoints);
            }
            else
            {
                graphics.DrawLine(GetPen(outlineColor), upperPoints[0], lowerPoints[0]);
            }
        }
        finally
        {
            graphics.SmoothingMode = smoothingMode;
        }

        graphics.DrawLine(GetPen(centerLineColor), bounds.Left, centerY, bounds.Right, centerY);
    }
}
