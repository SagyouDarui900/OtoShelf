namespace OnsoDb.Audio;

internal static class WaveformRenderer
{
    public static void Draw(
        Graphics graphics,
        Rectangle bounds,
        IReadOnlyList<WaveformPeak> peaks,
        int startIndex,
        int endIndex,
        Color fillColor,
        Color outlineColor,
        Color centerLineColor)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0 || peaks.Count == 0)
            return;

        startIndex = Math.Clamp(startIndex, 0, peaks.Count - 1);
        endIndex = Math.Clamp(endIndex, startIndex + 1, peaks.Count);
        var sampleCount = endIndex - startIndex;
        var centerY = bounds.Top + bounds.Height / 2f;
        var amplitudeScale = Math.Max(0, bounds.Height / 2f - 2);
        var upperPoints = new PointF[bounds.Width];
        var lowerPoints = new PointF[bounds.Width];
        var polygonPoints = new PointF[bounds.Width * 2];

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
                minimum = Math.Min(minimum, peaks[index].Minimum);
                maximum = Math.Max(maximum, peaks[index].Maximum);
            }

            var xPosition = bounds.Left + x;
            upperPoints[x] = new PointF(xPosition, centerY - maximum * amplitudeScale);
            lowerPoints[x] = new PointF(xPosition, centerY - minimum * amplitudeScale);
            polygonPoints[x] = upperPoints[x];
            polygonPoints[polygonPoints.Length - 1 - x] = lowerPoints[x];
        }

        var smoothingMode = graphics.SmoothingMode;
        try
        {
            graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var path = new System.Drawing.Drawing2D.GraphicsPath();
            path.AddPolygon(polygonPoints);
            using var fill = new SolidBrush(fillColor);
            using var outline = new Pen(outlineColor);
            graphics.FillPath(fill, path);
            if (bounds.Width > 1)
            {
                graphics.DrawLines(outline, upperPoints);
                graphics.DrawLines(outline, lowerPoints);
            }
        }
        finally
        {
            graphics.SmoothingMode = smoothingMode;
        }

        using var centerLine = new Pen(centerLineColor);
        graphics.DrawLine(centerLine, bounds.Left, centerY, bounds.Right, centerY);
    }
}
