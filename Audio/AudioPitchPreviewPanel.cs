using OtoShelf.Models;

namespace OtoShelf.Audio;

public sealed class AudioPitchPreviewPanel : Control
{
    private const double MinimumFrequencyHz = 55;
    private const double MaximumFrequencyHz = 1000;
    private static readonly double LogMinimumFrequency = Math.Log(MinimumFrequencyHz);
    private static readonly double LogFrequencyRange = Math.Log(MaximumFrequencyHz) - Math.Log(MinimumFrequencyHz);
    private static readonly double[] GridFrequencies = [55d, 110d, 220d, 440d, 880d];

    // 色は UiTheme へ集約し、再生カーソル色などは WaveformPanel と同じ値を使う。
    // インスタンスごとに保持し、テーマ変更と破棄時に旧 GDI リソースを解放する。
    private AppThemeMode cachedThemeMode = UiTheme.CurrentMode;
    private Pen gridPen = new(UiTheme.PitchGridLineColor);
    private SolidBrush labelBrush = new(UiTheme.PitchAxisLabelColor);
    private Pen wavePen = new(UiTheme.WaveformLineFaintColor);
    private Pen pitchPen = CreatePitchPen();
    private SolidBrush playedBrush = new(UiTheme.PlayedOverlayColor);
    private Pen cursorPen = new(UiTheme.PlaybackCursorColor, 2f);
    private SolidBrush cursorBrush = new(UiTheme.PlaybackCursorColor);
    private SolidBrush legendBrush = new(UiTheme.TextPrimary);
    private SolidBrush pitchLegendBrush = new(UiTheme.PitchCurveColor);
    private SolidBrush emptyBrush = new(UiTheme.PitchEmptyTextColor);

    private void EnsureThemeBrushes()
    {
        if (cachedThemeMode == UiTheme.CurrentMode)
            return;

        DisposeThemeBrushes();
        cachedThemeMode = UiTheme.CurrentMode;
        gridPen = new Pen(UiTheme.PitchGridLineColor);
        labelBrush = new SolidBrush(UiTheme.PitchAxisLabelColor);
        wavePen = new Pen(UiTheme.WaveformLineFaintColor);
        pitchPen = CreatePitchPen();
        playedBrush = new SolidBrush(UiTheme.PlayedOverlayColor);
        cursorPen = new Pen(UiTheme.PlaybackCursorColor, 2f);
        cursorBrush = new SolidBrush(UiTheme.PlaybackCursorColor);
        legendBrush = new SolidBrush(UiTheme.TextPrimary);
        pitchLegendBrush = new SolidBrush(UiTheme.PitchCurveColor);
        emptyBrush = new SolidBrush(UiTheme.PitchEmptyTextColor);
    }

    private static Pen CreatePitchPen() => new(UiTheme.PitchCurveColor, 2f)
    {
        StartCap = System.Drawing.Drawing2D.LineCap.Round,
        EndCap = System.Drawing.Drawing2D.LineCap.Round,
        LineJoin = System.Drawing.Drawing2D.LineJoin.Round
    };

    private void DisposeThemeBrushes()
    {
        gridPen.Dispose();
        labelBrush.Dispose();
        wavePen.Dispose();
        pitchPen.Dispose();
        playedBrush.Dispose();
        cursorPen.Dispose();
        cursorBrush.Dispose();
        legendBrush.Dispose();
        pitchLegendBrush.Dispose();
        emptyBrush.Dispose();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            DisposeThemeBrushes();

        base.Dispose(disposing);
    }

    private WaveFile? wave;
    private IReadOnlyList<PitchPoint> pitchContour = [];
    private double? playbackPositionSeconds;
    private bool isSeeking;
    private double amplitudeScale = 1.0;

    private int[] waveTops = [];
    private int[] waveBottoms = [];
    private List<(Point From, Point To)> pitchSegments = [];
    private int[] gridYs = [];
    private string[] gridLabels = [];
    private Rectangle cachedPlot;
    private readonly Point[] capPoints = new Point[3];

    public event EventHandler<double>? SeekRequested;

    public AudioPitchPreviewPanel()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.ResizeRedraw, true);
        BackColor = UiTheme.WaveformViewportBackground;
        ForeColor = UiTheme.TextPrimary;
        // プレビューペインの最小幅は 240（AudioListSplitterLayout.PreviewPaneMinSize）で、
        // 親パネルには Padding 8 があるため、割り当て幅は 240−16＝224 になる。
        // MinimumSize の幅を 224 にし、最小幅でも右端がはみ出さないようにする。
        // 変更後の表示は Windows 実機での確認が必要。
        MinimumSize = new Size(224, 180);
    }

    /// <summary>
    /// 振幅波形の倍率（0.5〜8倍、既定1.0）。WaveformPanel と同じ倍率を受け取るための公開プロパティで、
    /// 変更時は描画キャッシュを再計算する。ピッチカーブの座標には影響しない。
    /// </summary>
    public double AmplitudeScale
    {
        get => amplitudeScale;
        set
        {
            var clamped = Math.Clamp(value, AppSettings.MinWaveformAmplitudeScale, AppSettings.MaxWaveformAmplitudeScale);
            if (Math.Abs(clamped - amplitudeScale) < 1e-6)
                return;

            amplitudeScale = clamped;
            RebuildRenderCache();
            Invalidate();
        }
    }

    public void SetPreview(WaveFile? sourceWave, IReadOnlyList<PitchPoint>? contour)
    {
        wave = sourceWave;
        pitchContour = contour ?? [];
        playbackPositionSeconds = null;
        RebuildRenderCache();
        Invalidate();
    }

    public void SetPlaybackPosition(double? seconds)
    {
        if (wave is null || seconds is null || !double.IsFinite(seconds.Value))
        {
            if (playbackPositionSeconds is not null)
            {
                var previous = playbackPositionSeconds;
                playbackPositionSeconds = null;
                InvalidatePlaybackCursor(previous);
                InvalidatePlaybackCursor(null);
            }
            return;
        }

        var clamped = Math.Clamp(seconds.Value, 0.0, Math.Max(0.0, wave.DurationSeconds));
        if (playbackPositionSeconds is { } prev && Math.Abs(prev - clamped) < 0.005)
            return;

        var previousPosition = playbackPositionSeconds;
        playbackPositionSeconds = clamped;
        InvalidatePlaybackCursor(previousPosition);
        InvalidatePlaybackCursor(clamped);
    }

    private void InvalidatePlaybackCursor(double? position)
    {
        if (wave is null || wave.DurationSeconds <= 0)
        {
            Invalidate();
            return;
        }

        var plot = GetPlotBounds();
        if (plot.Width <= 0 || plot.Height <= 0)
        {
            Invalidate();
            return;
        }

        // 再生済みオーバーレイはカーソル位置まで塗るため、旧位置と新位置の
        // 両方を含む範囲を無効化する。時刻テキストは下部の帯を無効化する。
        var other = playbackPositionSeconds;
        var x1 = position is { } p1 ? TimeToX(p1, plot) : plot.Left;
        var x2 = other is { } p2 ? TimeToX(p2, plot) : plot.Left;
        var left = Math.Min(x1, x2) - 7;
        var right = Math.Max(x1, x2) + 7;
        Invalidate(new Rectangle(left, plot.Top, Math.Max(1, right - left), plot.Height));
        Invalidate(new Rectangle(plot.Left, Height - Font.Height - 5, plot.Width, Font.Height + 2));
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        RebuildRenderCache();
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        RebuildRenderCache();
        Invalidate();
    }

    private void RebuildRenderCache()
    {
        cachedPlot = GetPlotBounds();
        if (wave is null || wave.Samples.Length == 0 || cachedPlot.Width <= 0 || cachedPlot.Height <= 0)
        {
            waveTops = [];
            waveBottoms = [];
            pitchSegments = [];
            gridYs = [];
            gridLabels = [];
            return;
        }

        gridYs = new int[GridFrequencies.Length];
        gridLabels = new string[GridFrequencies.Length];
        for (var i = 0; i < GridFrequencies.Length; i++)
        {
            gridYs[i] = FrequencyToY(GridFrequencies[i], cachedPlot);
            gridLabels[i] = $"{GridFrequencies[i]:0} Hz";
        }

        var peaks = wave.PreviewPeaks;
        waveTops = new int[cachedPlot.Width];
        waveBottoms = new int[cachedPlot.Width];
        var centerY = cachedPlot.Top + (int)(cachedPlot.Height * 0.73);
        var scaledAmplitude = cachedPlot.Height * 0.18 * amplitudeScale;
        for (var x = 0; x < cachedPlot.Width; x++)
        {
            var start = Math.Clamp((int)((long)x * peaks.Count / cachedPlot.Width), 0, peaks.Count);
            var end = Math.Clamp((int)((long)(x + 1) * peaks.Count / cachedPlot.Width), 0, peaks.Count);
            if (end <= start)
                end = Math.Min(start + 1, peaks.Count);
            if (start >= end)
            {
                waveTops[x] = int.MinValue;
                waveBottoms[x] = int.MinValue;
                continue;
            }

            var minimum = 0f;
            var maximum = 0f;
            for (var index = start; index < end; index++)
            {
                minimum = Math.Min(minimum, peaks[index].Minimum);
                maximum = Math.Max(maximum, peaks[index].Maximum);
            }
            waveTops[x] = Math.Clamp(centerY - (int)(maximum * scaledAmplitude), cachedPlot.Top, cachedPlot.Bottom);
            waveBottoms[x] = Math.Clamp(centerY - (int)(minimum * scaledAmplitude), cachedPlot.Top, cachedPlot.Bottom);
        }

        pitchSegments = [];
        PitchPoint? previous = null;
        Point previousPoint = default;
        foreach (var point in pitchContour)
        {
            if (!(point.FrequencyHz is >= MinimumFrequencyHz and <= MaximumFrequencyHz))
            {
                previous = null;
                continue;
            }

            var current = new Point(TimeToX(point.TimeSeconds, cachedPlot), FrequencyToY(point.FrequencyHz, cachedPlot));
            if (previous is not null && point.TimeSeconds - previous.TimeSeconds <= 0.11)
                pitchSegments.Add((previousPoint, current));

            previous = point;
            previousPoint = current;
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || wave is null || wave.DurationSeconds <= 0)
            return;

        var plot = GetPlotBounds();
        if (!plot.Contains(e.Location))
            return;

        isSeeking = true;
        Capture = true;
        RaiseSeekAt(e.X, plot);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (wave is null || wave.DurationSeconds <= 0)
        {
            Cursor = Cursors.Default;
            return;
        }

        var plot = GetPlotBounds();
        if (isSeeking)
        {
            RaiseSeekAt(e.X, plot);
            return;
        }

        Cursor = plot.Contains(e.Location) ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!isSeeking)
            return;
        isSeeking = false;
        Capture = false;
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture)
            isSeeking = false;
    }

    private void RaiseSeekAt(int x, Rectangle plot)
    {
        if (wave is null || wave.DurationSeconds <= 0 || plot.Width <= 0)
            return;

        var ratio = Math.Clamp((x - plot.Left) / (double)plot.Width, 0.0, 1.0);
        var targetSeconds = ratio * wave.DurationSeconds;
        var previous = playbackPositionSeconds;
        playbackPositionSeconds = targetSeconds;
        InvalidatePlaybackCursor(previous);
        InvalidatePlaybackCursor(targetSeconds);
        SeekRequested?.Invoke(this, targetSeconds);
    }

    private Rectangle GetPlotBounds() => ComputePlotBounds(Width, Height, Font.Size);

    /// <summary>
    /// プロット領域をUIフォントサイズへ連動させる。基準値はフォント9pt時の従来値
    /// （左54、上28、右14、下26）で、倍率（フォントサイズ / 9）を掛ける。
    /// 軸ラベルの文字が余白へ収まるようにするための連動である。
    /// </summary>
    internal static Rectangle ComputePlotBounds(int width, int height, double fontSize)
    {
        var left = UiTheme.ScaleDimension(54, fontSize);
        var top = UiTheme.ScaleDimension(28, fontSize);
        var right = UiTheme.ScaleDimension(14, fontSize);
        var bottom = UiTheme.ScaleDimension(26, fontSize);
        return new Rectangle(left, top, width - left - right, height - top - bottom);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        EnsureThemeBrushes();
        BackColor = UiTheme.WaveformViewportBackground;
        ForeColor = UiTheme.TextPrimary;
        e.Graphics.Clear(BackColor);
        if (wave is null || wave.Samples.Length == 0 || Width < 80 || Height < 80)
        {
            e.Graphics.DrawString("音源を選択すると波形とピッチカーブを表示します", Font, emptyBrush, 12, 12);
            return;
        }

        var plot = GetPlotBounds();
        if (plot.Width <= 0 || plot.Height <= 0)
            return;

        if (plot != cachedPlot)
            RebuildRenderCache();

        for (var i = 0; i < gridYs.Length; i++)
        {
            e.Graphics.DrawLine(gridPen, plot.Left, gridYs[i], plot.Right, gridYs[i]);
            e.Graphics.DrawString(gridLabels[i], Font, labelBrush, 4, gridYs[i] - Font.Height / 2f);
        }
        e.Graphics.DrawRectangle(gridPen, plot);

        DrawWaveform(e.Graphics, plot);
        DrawPitchContour(e.Graphics);
        DrawPlaybackSeekOverlay(e.Graphics, plot);
        const string waveLegend = "振幅波形 (クリックでシーク)";
        e.Graphics.DrawString(waveLegend, Font, legendBrush, plot.Left, 5);
        var waveLegendWidth = TextRenderer.MeasureText(waveLegend, Font).Width;
        e.Graphics.DrawString("F0 (推定ピッチ)", Font, pitchLegendBrush, plot.Left + waveLegendWidth + 16, 5);
        var timeText = playbackPositionSeconds is { } pos
            ? $"{pos:0.0}s / {wave.DurationSeconds:0.0}s"
            : $"0 - {wave.DurationSeconds:0.0}s";
        TextRenderer.DrawText(
            e.Graphics,
            timeText,
            Font,
            new Rectangle(plot.Left, Height - Font.Height - 5, plot.Width, Font.Height + 2),
            UiTheme.PitchTimeLabelColor,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
    }

    private void DrawWaveform(Graphics graphics, Rectangle plot)
    {
        var count = Math.Min(plot.Width, waveTops.Length);
        for (var x = 0; x < count; x++)
        {
            if (waveTops[x] == int.MinValue)
                continue;
            graphics.DrawLine(wavePen, plot.Left + x, waveTops[x], plot.Left + x, waveBottoms[x]);
        }
    }

    private void DrawPitchContour(Graphics graphics)
    {
        var previousMode = graphics.SmoothingMode;
        graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        try
        {
            foreach (var segment in pitchSegments)
                graphics.DrawLine(pitchPen, segment.From, segment.To);
        }
        finally
        {
            graphics.SmoothingMode = previousMode;
        }
    }

    private void DrawPlaybackSeekOverlay(Graphics graphics, Rectangle plot)
    {
        if (playbackPositionSeconds is not { } seconds || wave is null || wave.DurationSeconds <= 0)
            return;

        var cursorX = TimeToX(seconds, plot);
        var playedWidth = Math.Max(0, cursorX - plot.Left);
        if (playedWidth > 0)
            graphics.FillRectangle(playedBrush, plot.Left, plot.Top, playedWidth, plot.Height);

        graphics.DrawLine(cursorPen, cursorX, plot.Top, cursorX, plot.Bottom);
        capPoints[0] = new Point(cursorX - 5, plot.Top);
        capPoints[1] = new Point(cursorX + 5, plot.Top);
        capPoints[2] = new Point(cursorX, plot.Top + 7);
        graphics.FillPolygon(cursorBrush, capPoints);
    }

    private int TimeToX(double seconds, Rectangle plot) =>
        plot.Left + (int)Math.Clamp(seconds / wave!.DurationSeconds * plot.Width, 0, plot.Width);

    private static int FrequencyToY(double frequencyHz, Rectangle plot)
    {
        var normalized = (Math.Log(frequencyHz) - LogMinimumFrequency) / LogFrequencyRange;
        return plot.Bottom - (int)Math.Round(normalized * plot.Height);
    }
}
