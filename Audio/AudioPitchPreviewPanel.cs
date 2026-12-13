namespace OnsoDb.Audio;

public sealed class AudioPitchPreviewPanel : Control
{
    private const double MinimumFrequencyHz = 55;
    private const double MaximumFrequencyHz = 1000;
    private WaveFile? wave;
    private IReadOnlyList<PitchPoint> pitchContour = [];
    private double? playbackPositionSeconds;
    private bool isSeeking;

    public event EventHandler<double>? SeekRequested;

    public AudioPitchPreviewPanel()
    {
        DoubleBuffered = true;
        BackColor = UiTheme.WaveformViewportBackground;
        ForeColor = UiTheme.TextPrimary;
        MinimumSize = new Size(360, 180);
    }

    public void SetPreview(WaveFile? sourceWave, IReadOnlyList<PitchPoint>? contour)
    {
        wave = sourceWave;
        pitchContour = contour ?? [];
        playbackPositionSeconds = null;
        Invalidate();
    }

    public void SetPlaybackPosition(double? seconds)
    {
        if (wave is null || seconds is null || !double.IsFinite(seconds.Value))
        {
            if (playbackPositionSeconds is not null)
            {
                playbackPositionSeconds = null;
                Invalidate();
            }
            return;
        }

        var clamped = Math.Clamp(seconds.Value, 0.0, Math.Max(0.0, wave.DurationSeconds));
        if (playbackPositionSeconds is { } prev && Math.Abs(prev - clamped) < 0.005)
            return;
        playbackPositionSeconds = clamped;
        Invalidate();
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

    private void RaiseSeekAt(int x, Rectangle plot)
    {
        if (wave is null || wave.DurationSeconds <= 0 || plot.Width <= 0)
            return;

        var ratio = Math.Clamp((x - plot.Left) / (double)plot.Width, 0.0, 1.0);
        var targetSeconds = ratio * wave.DurationSeconds;
        playbackPositionSeconds = targetSeconds;
        Invalidate();
        SeekRequested?.Invoke(this, targetSeconds);
    }

    private Rectangle GetPlotBounds() =>
        new(54, 28, Width - 68, Height - 54);

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.Clear(BackColor);
        if (wave is null || wave.Samples.Length == 0 || Width < 80 || Height < 80)
        {
            using var emptyBrush = new SolidBrush(Color.Silver);
            e.Graphics.DrawString("音源を選択すると波形とピッチカーブを表示します", Font, emptyBrush, 12, 12);
            return;
        }

        var plot = GetPlotBounds();
        if (plot.Width <= 0 || plot.Height <= 0)
            return;

        using var gridPen = new Pen(Color.FromArgb(55, 120, 140, 165));
        using var labelBrush = new SolidBrush(Color.FromArgb(185, 210, 220, 230));
        foreach (var frequency in new[] { 55d, 110d, 220d, 440d, 880d })
        {
            var y = FrequencyToY(frequency, plot);
            e.Graphics.DrawLine(gridPen, plot.Left, y, plot.Right, y);
            e.Graphics.DrawString($"{frequency:0} Hz", Font, labelBrush, 4, y - Font.Height / 2f);
        }

        DrawWaveform(e.Graphics, plot);
        DrawPitchContour(e.Graphics, plot);
        DrawPlaybackSeekOverlay(e.Graphics, plot);
        using var legendBrush = new SolidBrush(Color.White);
        e.Graphics.DrawString("振幅波形 (クリックでシーク)", Font, legendBrush, plot.Left, 5);
        using var pitchBrush = new SolidBrush(Color.FromArgb(100, 235, 150));
        e.Graphics.DrawString("F0 (推定ピッチ)", Font, pitchBrush, plot.Left + 172, 5);
        var timeText = playbackPositionSeconds is { } pos
            ? $"{pos:0.0}s / {wave.DurationSeconds:0.0}s"
            : $"0 - {wave.DurationSeconds:0.0}s";
        TextRenderer.DrawText(
            e.Graphics,
            timeText,
            Font,
            new Rectangle(plot.Left, Height - Font.Height - 5, plot.Width, Font.Height + 2),
            Color.FromArgb(200, 216, 232),
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
    }

    private void DrawWaveform(Graphics graphics, Rectangle plot)
    {
        var peaks = wave!.PreviewPeaks;
        var centerY = plot.Top + (int)(plot.Height * 0.73);
        var amplitudeScale = plot.Height * 0.18;
        using var wavePen = new Pen(Color.FromArgb(105, 145, 190, 225));
        for (var x = 0; x < plot.Width; x++)
        {
            var start = Math.Clamp((int)((long)x * peaks.Count / plot.Width), 0, peaks.Count);
            var end = Math.Clamp((int)((long)(x + 1) * peaks.Count / plot.Width), 0, peaks.Count);
            if (end <= start)
                end = Math.Min(start + 1, peaks.Count);
            if (start >= end)
                continue;

            var minimum = 0f;
            var maximum = 0f;
            for (var index = start; index < end; index++)
            {
                minimum = Math.Min(minimum, peaks[index].Minimum);
                maximum = Math.Max(maximum, peaks[index].Maximum);
            }
            var top = centerY - (int)(maximum * amplitudeScale);
            var bottom = centerY - (int)(minimum * amplitudeScale);
            graphics.DrawLine(wavePen, plot.Left + x, top, plot.Left + x, bottom);
        }
    }

    private void DrawPitchContour(Graphics graphics, Rectangle plot)
    {
        if (pitchContour.Count == 0 || wave is null)
            return;

        using var pitchPen = new Pen(Color.FromArgb(100, 235, 150), 2f);
        PitchPoint? previous = null;
        foreach (var point in pitchContour)
        {
            if (point.FrequencyHz is < MinimumFrequencyHz or > MaximumFrequencyHz)
            {
                previous = null;
                continue;
            }

            if (previous is not null && point.TimeSeconds - previous.TimeSeconds <= 0.11)
            {
                graphics.DrawLine(
                    pitchPen,
                    TimeToX(previous.TimeSeconds, plot),
                    FrequencyToY(previous.FrequencyHz, plot),
                    TimeToX(point.TimeSeconds, plot),
                    FrequencyToY(point.FrequencyHz, plot));
            }
            previous = point;
        }
    }

    private void DrawPlaybackSeekOverlay(Graphics graphics, Rectangle plot)
    {
        if (playbackPositionSeconds is not { } seconds || wave is null || wave.DurationSeconds <= 0)
            return;

        var cursorX = TimeToX(seconds, plot);
        var playedWidth = Math.Max(0, cursorX - plot.Left);
        if (playedWidth > 0)
        {
            using var playedBrush = new SolidBrush(Color.FromArgb(28, 255, 174, 66));
            graphics.FillRectangle(playedBrush, plot.Left, plot.Top, playedWidth, plot.Height);
        }

        using var cursorPen = new Pen(Color.FromArgb(255, 174, 66), 2f);
        graphics.DrawLine(cursorPen, cursorX, plot.Top, cursorX, plot.Bottom);
        using var capBrush = new SolidBrush(Color.FromArgb(255, 174, 66));
        graphics.FillPolygon(capBrush, new[]
        {
            new Point(cursorX - 5, plot.Top),
            new Point(cursorX + 5, plot.Top),
            new Point(cursorX, plot.Top + 7)
        });
    }

    private int TimeToX(double seconds, Rectangle plot) =>
        plot.Left + (int)Math.Clamp(seconds / wave!.DurationSeconds * plot.Width, 0, plot.Width);

    private static int FrequencyToY(double frequencyHz, Rectangle plot)
    {
        var normalized = (Math.Log(frequencyHz) - Math.Log(MinimumFrequencyHz))
            / (Math.Log(MaximumFrequencyHz) - Math.Log(MinimumFrequencyHz));
        return plot.Bottom - (int)Math.Round(normalized * plot.Height);
    }
}
