using OnsoDb.Models;

namespace OnsoDb.Audio;

public sealed record WaveformTimelineMetrics(
    double RowDurationSeconds = 5.0,
    double OverlapSeconds = 0.5,
    int HorizontalPadding = 8,
    int RowHeaderHeight = 16,
    int LaneHeight = 22,
    int LaneGap = 2,
    int BarWaveformGap = 4,
    int WaveformHeight = 76,
    int RowBottomPadding = 8,
    int HandleHalfWidth = 5);

public sealed record TimelinePhonemeBarLayout(
    PhonemeEntry Entry,
    int RowIndex,
    int LaneIndex,
    double ClippedStartSeconds,
    double ClippedEndSeconds,
    Rectangle BarRect,
    Rectangle LeftHandleRect,
    Rectangle RightHandleRect,
    int? CueX);

public sealed record TimelineRowLayout(
    int RowIndex,
    double CoreStartSeconds,
    double CoreEndSeconds,
    double ViewStartSeconds,
    double ViewEndSeconds,
    Rectangle RowBounds,
    Rectangle BarAreaBounds,
    Rectangle WaveformBounds,
    Rectangle LeftOverlapBounds,
    Rectangle RightOverlapBounds,
    int LaneCount,
    IReadOnlyList<TimelinePhonemeBarLayout> Bars);

public sealed record WaveformTimelineModel(
    double DurationSeconds,
    double RowDurationSeconds,
    double OverlapSeconds,
    int ViewportWidth,
    int TotalHeight,
    IReadOnlyList<TimelineRowLayout> Rows)
{
    public static WaveformTimelineModel Empty { get; } = new(0, 5.0, 0.5, 0, 0, []);

    public double ViewSpanSeconds => RowDurationSeconds + OverlapSeconds * 2;
}

public enum TimelineHitKind
{
    None,
    Waveform,
    BarBody,
    BarLeftHandle,
    BarRightHandle
}

public sealed record TimelineHitTestResult(
    TimelineHitKind Kind,
    int RowIndex,
    PhonemeEntry? Entry,
    double TimeSeconds);

public static class WaveformTimelineLayout
{
    private static readonly string[] NoteNames =
    [
        "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"
    ];

    public static WaveformTimelineModel Build(
        double durationSeconds,
        IReadOnlyList<PhonemeEntry> phonemes,
        int viewportWidth,
        WaveformTimelineMetrics? metrics = null)
    {
        metrics ??= new WaveformTimelineMetrics();
        if (!double.IsFinite(durationSeconds) || durationSeconds <= 0 || viewportWidth <= 0)
            return WaveformTimelineModel.Empty;

        var rowDuration = Math.Clamp(metrics.RowDurationSeconds, 1.0, 60.0);
        var overlap = Math.Clamp(metrics.OverlapSeconds, 0.0, rowDuration * 0.4);
        var viewSpan = rowDuration + overlap * 2;
        var rowCount = Math.Max(1, (int)Math.Ceiling(durationSeconds / rowDuration));

        var contentLeft = metrics.HorizontalPadding;
        var contentWidth = Math.Max(40, viewportWidth - metrics.HorizontalPadding * 2);

        var sortedPhonemes = phonemes
            .Where(entry => entry is not null)
            .OrderBy(entry => entry.StartSeconds)
            .ThenBy(entry => entry.EndSeconds)
            .ThenBy(entry => entry.Id)
            .ToList();

        var rows = new List<TimelineRowLayout>(rowCount);
        var y = 0;

        for (var rowIndex = 0; rowIndex < rowCount; rowIndex++)
        {
            var coreStart = rowIndex * rowDuration;
            var coreEnd = coreStart + rowDuration;
            var viewStart = coreStart - overlap;
            var viewEnd = coreEnd + overlap;

            var rowPhonemes = sortedPhonemes
                .Where(entry =>
                {
                    var effectiveEnd = Math.Max(entry.EndSeconds, entry.StartSeconds);
                    return effectiveEnd >= viewStart && entry.StartSeconds <= viewEnd;
                })
                .ToList();

            var laneAssignments = AssignLanes(rowPhonemes);
            var laneCount = Math.Max(1, laneAssignments.Count == 0 ? 1 : laneAssignments.Max(item => item.LaneIndex) + 1);
            var barsHeight = laneCount * metrics.LaneHeight + Math.Max(0, laneCount - 1) * metrics.LaneGap;

            var barAreaTop = y + metrics.RowHeaderHeight;
            var barAreaBounds = new Rectangle(contentLeft, barAreaTop, contentWidth, barsHeight);
            var waveformTop = barAreaBounds.Bottom + metrics.BarWaveformGap;
            var waveformBounds = new Rectangle(contentLeft, waveformTop, contentWidth, metrics.WaveformHeight);
            var rowHeight = metrics.RowHeaderHeight + barsHeight + metrics.BarWaveformGap + metrics.WaveformHeight + metrics.RowBottomPadding;
            var rowBounds = new Rectangle(0, y, viewportWidth, rowHeight);

            var leftOverlapX = TimeToXCore(viewStart, viewSpan, contentLeft, contentWidth, coreStart);
            var rightOverlapX = TimeToXCore(viewStart, viewSpan, contentLeft, contentWidth, coreEnd);
            var leftOverlapBounds = new Rectangle(contentLeft, barAreaTop, Math.Max(0, leftOverlapX - contentLeft), barsHeight + metrics.BarWaveformGap + metrics.WaveformHeight);
            var rightOverlapBounds = new Rectangle(rightOverlapX, barAreaTop, Math.Max(0, contentLeft + contentWidth - rightOverlapX), barsHeight + metrics.BarWaveformGap + metrics.WaveformHeight);

            var bars = new List<TimelinePhonemeBarLayout>(laneAssignments.Count);
            foreach (var (entry, laneIndex) in laneAssignments)
            {
                var rawStart = entry.StartSeconds;
                var rawEnd = Math.Max(entry.EndSeconds, rawStart);
                var clippedStart = Math.Clamp(rawStart, viewStart, viewEnd);
                var clippedEnd = Math.Clamp(rawEnd, viewStart, viewEnd);

                var x1 = TimeToXCore(viewStart, viewSpan, contentLeft, contentWidth, clippedStart);
                var x2 = TimeToXCore(viewStart, viewSpan, contentLeft, contentWidth, clippedEnd);
                var barWidth = Math.Max(4, x2 - x1);
                if (x1 + barWidth > contentLeft + contentWidth)
                    x1 = Math.Max(contentLeft, contentLeft + contentWidth - barWidth);

                var barTop = barAreaTop + laneIndex * (metrics.LaneHeight + metrics.LaneGap);
                var barRect = new Rectangle(x1, barTop, barWidth, metrics.LaneHeight);

                var hasLeftBoundary = rawStart >= viewStart && rawStart <= viewEnd;
                var hasRightBoundary = rawEnd >= viewStart && rawEnd <= viewEnd;
                var handleWidth = Math.Min(metrics.HandleHalfWidth * 2, Math.Max(3, barWidth / 3));

                var leftHandleRect = hasLeftBoundary
                    ? new Rectangle(Math.Max(contentLeft, barRect.Left - metrics.HandleHalfWidth), barRect.Top, handleWidth + metrics.HandleHalfWidth, barRect.Height)
                    : Rectangle.Empty;
                var rightHandleRect = hasRightBoundary
                    ? new Rectangle(Math.Max(barRect.Left, barRect.Right - handleWidth), barRect.Top, handleWidth + metrics.HandleHalfWidth, barRect.Height)
                    : Rectangle.Empty;

                int? cueX = entry.CueSeconds >= viewStart && entry.CueSeconds <= viewEnd
                    ? TimeToXCore(viewStart, viewSpan, contentLeft, contentWidth, entry.CueSeconds)
                    : null;

                bars.Add(new TimelinePhonemeBarLayout(
                    entry,
                    rowIndex,
                    laneIndex,
                    clippedStart,
                    clippedEnd,
                    barRect,
                    leftHandleRect,
                    rightHandleRect,
                    cueX));
            }

            rows.Add(new TimelineRowLayout(
                rowIndex,
                coreStart,
                coreEnd,
                viewStart,
                viewEnd,
                rowBounds,
                barAreaBounds,
                waveformBounds,
                leftOverlapBounds,
                rightOverlapBounds,
                laneCount,
                bars));

            y += rowHeight;
        }

        return new WaveformTimelineModel(durationSeconds, rowDuration, overlap, viewportWidth, y, rows);
    }

    public static int TimeToX(TimelineRowLayout row, double seconds) =>
        TimeToXCore(row.ViewStartSeconds, row.ViewEndSeconds - row.ViewStartSeconds, row.WaveformBounds.Left, row.WaveformBounds.Width, seconds);

    public static double XToTime(TimelineRowLayout row, int x, double totalDuration)
    {
        if (row.WaveformBounds.Width <= 0 || totalDuration <= 0)
            return 0;

        var span = row.ViewEndSeconds - row.ViewStartSeconds;
        var ratio = (double)(x - row.WaveformBounds.Left) / row.WaveformBounds.Width;
        return Math.Clamp(row.ViewStartSeconds + ratio * span, 0, totalDuration);
    }

    public static double PointToTime(WaveformTimelineModel model, Point contentPoint)
    {
        if (model.Rows.Count == 0 || model.DurationSeconds <= 0)
            return 0;

        var row = FindNearestRow(model, contentPoint.Y);
        return row is null ? 0 : XToTime(row, contentPoint.X, model.DurationSeconds);
    }

    public static TimelineHitTestResult HitTest(
        WaveformTimelineModel model,
        Point contentPoint,
        Guid? selectedPhonemeId)
    {
        if (model.Rows.Count == 0 || model.DurationSeconds <= 0)
            return new TimelineHitTestResult(TimelineHitKind.None, -1, null, 0);

        var row = model.Rows.FirstOrDefault(candidate => candidate.RowBounds.Contains(contentPoint));
        if (row is null)
            return new TimelineHitTestResult(TimelineHitKind.None, -1, null, 0);

        var time = XToTime(row, contentPoint.X, model.DurationSeconds);

        if (selectedPhonemeId is { } selectedId)
        {
            var selectedBar = row.Bars.FirstOrDefault(bar => bar.Entry.Id == selectedId);
            if (selectedBar is not null)
            {
                if (!selectedBar.LeftHandleRect.IsEmpty && selectedBar.LeftHandleRect.Contains(contentPoint))
                    return new TimelineHitTestResult(TimelineHitKind.BarLeftHandle, row.RowIndex, selectedBar.Entry, time);
                if (!selectedBar.RightHandleRect.IsEmpty && selectedBar.RightHandleRect.Contains(contentPoint))
                    return new TimelineHitTestResult(TimelineHitKind.BarRightHandle, row.RowIndex, selectedBar.Entry, time);
            }
        }

        for (var index = row.Bars.Count - 1; index >= 0; index--)
        {
            var bar = row.Bars[index];
            if (!bar.LeftHandleRect.IsEmpty && bar.LeftHandleRect.Contains(contentPoint))
                return new TimelineHitTestResult(TimelineHitKind.BarLeftHandle, row.RowIndex, bar.Entry, time);
            if (!bar.RightHandleRect.IsEmpty && bar.RightHandleRect.Contains(contentPoint))
                return new TimelineHitTestResult(TimelineHitKind.BarRightHandle, row.RowIndex, bar.Entry, time);
        }

        for (var index = row.Bars.Count - 1; index >= 0; index--)
        {
            var bar = row.Bars[index];
            if (bar.BarRect.Contains(contentPoint))
                return new TimelineHitTestResult(TimelineHitKind.BarBody, row.RowIndex, bar.Entry, time);
        }

        return new TimelineHitTestResult(TimelineHitKind.Waveform, row.RowIndex, null, time);
    }

    public static string FormatBarLabel(PhonemeEntry entry)
    {
        var pronunciation = string.IsNullOrWhiteSpace(entry.Pronunciation)
            ? entry.Label
            : entry.Pronunciation;
        var note = FormatNoteName(entry);
        return string.IsNullOrWhiteSpace(note)
            ? pronunciation
            : $"{pronunciation} {note}";
    }

    public static string FormatNoteName(PhonemeEntry entry)
    {
        if (!string.IsNullOrWhiteSpace(entry.PitchLabel))
            return entry.PitchLabel;
        if (entry.PitchMidi is not { } midi || !double.IsFinite(midi))
            return string.Empty;

        return FormatMidiNoteName(midi);
    }

    public static string FormatMidiNoteName(double midi)
    {
        if (!double.IsFinite(midi))
            return string.Empty;

        var rounded = (int)Math.Round(midi);
        var octave = rounded / 12 - 1;
        var noteIndex = ((rounded % 12) + 12) % 12;
        return $"{NoteNames[noteIndex]}{octave}";
    }

    private static TimelineRowLayout? FindNearestRow(WaveformTimelineModel model, int contentY)
    {
        foreach (var row in model.Rows)
        {
            if (contentY >= row.RowBounds.Top && contentY < row.RowBounds.Bottom)
                return row;
        }

        return contentY < 0 ? model.Rows[0] : model.Rows[^1];
    }

    private static List<(PhonemeEntry Entry, int LaneIndex)> AssignLanes(IReadOnlyList<PhonemeEntry> phonemes)
    {
        var laneEnds = new List<double>();
        var result = new List<(PhonemeEntry Entry, int LaneIndex)>(phonemes.Count);
        const double epsilon = 1e-6;

        foreach (var entry in phonemes)
        {
            var start = entry.StartSeconds;
            var end = Math.Max(entry.EndSeconds, start);
            var assignedLane = -1;
            for (var lane = 0; lane < laneEnds.Count; lane++)
            {
                if (start >= laneEnds[lane] - epsilon)
                {
                    assignedLane = lane;
                    laneEnds[lane] = end;
                    break;
                }
            }

            if (assignedLane < 0)
            {
                assignedLane = laneEnds.Count;
                laneEnds.Add(end);
            }

            result.Add((entry, assignedLane));
        }

        return result;
    }

    private static int TimeToXCore(double viewStart, double viewSpan, int left, int width, double seconds)
    {
        if (width <= 0 || viewSpan <= 0)
            return left;

        var ratio = (seconds - viewStart) / viewSpan;
        return left + (int)Math.Round(ratio * width);
    }
}
