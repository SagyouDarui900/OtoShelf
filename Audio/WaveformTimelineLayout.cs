using OtoShelf.Models;

namespace OtoShelf.Audio;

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
    int HandleHalfWidth = 5)
{
    /// <summary>
    /// 既定フォント（Yu Gothic UI 9pt 相当）のフォント高さ。
    /// この高さ以下では従来の既定値（ヘッダー 16、レーン 22）と一致する。
    /// </summary>
    public const int ReferenceFontHeight = 15;

    /// <summary>
    /// フォント高さから文字を含む高さ（行ヘッダーと音素バーのレーン）を導出する。
    /// ヘッダーはフォント高さ + 1（描画時の上オフセット 1px を含む）、
    /// レーンはフォント高さ + 7（バー内テキストの上下余白を含む）とし、
    /// 既定値より小さくはしない。波形高さは図形領域のためフォントに連動させない。
    /// </summary>
    public WaveformTimelineMetrics WithFontHeight(int fontHeight)
    {
        var effectiveFontHeight = fontHeight > 0 ? fontHeight : ReferenceFontHeight;
        return this with
        {
            RowHeaderHeight = Math.Max(16, effectiveFontHeight + 1),
            LaneHeight = Math.Max(22, effectiveFontHeight + 7)
        };
    }

    /// <summary>既定メトリクスへフォント高さ由来の高さを適用して返す。</summary>
    public static WaveformTimelineMetrics ForFontHeight(
        int fontHeight,
        double rowDurationSeconds = 5.0,
        double overlapSeconds = 0.5) =>
        new WaveformTimelineMetrics(RowDurationSeconds: rowDurationSeconds, OverlapSeconds: overlapSeconds)
            .WithFontHeight(fontHeight);
}

public sealed record TimelinePhonemeBarLayout(
    PhonemeEntry Entry,
    int RowIndex,
    int LaneIndex,
    double ClippedStartSeconds,
    double ClippedEndSeconds,
    Rectangle BarRect,
    Rectangle LeftHandleRect,
    Rectangle RightHandleRect,
    int? CueX,
    string LabelText = "");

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
    IReadOnlyList<TimelinePhonemeBarLayout> Bars,
    string HeaderText = "");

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
    /// <summary>行数の上限。低サンプルレートの WAV 等で duration が病的な値でも行リストが巨大にならないようにする。既定 5 秒/行では約 13.9 時間分。</summary>
    private const int MaxRowCount = 10000;

    private static readonly string[] NoteNames =
    [
        "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"
    ];

    private sealed record RowGroup(
        int RowIndex,
        double CoreStartSeconds,
        double CoreEndSeconds,
        double ViewStartSeconds,
        double ViewEndSeconds,
        List<(PhonemeEntry Entry, int LaneIndex)> LaneAssignments,
        int LaneCount,
        int RowHeight);

    private static List<RowGroup> BuildRowGroups(
        double durationSeconds,
        IReadOnlyList<PhonemeEntry> phonemes,
        WaveformTimelineMetrics metrics,
        double rowDuration,
        double overlap)
    {
        var rowCount = (int)Math.Min(MaxRowCount, Math.Max(1, Math.Ceiling(durationSeconds / rowDuration)));
        var sortedPhonemes = phonemes
            .Where(entry => entry is not null)
            .OrderBy(entry => entry.StartSeconds)
            .ThenBy(entry => entry.EndSeconds)
            .ThenBy(entry => entry.Id)
            .ToList();

        var groups = new List<RowGroup>(rowCount);
        var active = new List<PhonemeEntry>();
        var nextIndex = 0;
        for (var rowIndex = 0; rowIndex < rowCount; rowIndex++)
        {
            var coreStart = rowIndex * rowDuration;
            var coreEnd = coreStart + rowDuration;
            var viewStart = coreStart - overlap;
            var viewEnd = coreEnd + overlap;

            while (nextIndex < sortedPhonemes.Count && sortedPhonemes[nextIndex].StartSeconds <= viewEnd)
            {
                active.Add(sortedPhonemes[nextIndex]);
                nextIndex++;
            }

            active.RemoveAll(entry => Math.Max(entry.EndSeconds, entry.StartSeconds) < viewStart);

            var laneAssignments = AssignLanes(active);
            var laneCount = Math.Max(1, laneAssignments.Count == 0 ? 1 : laneAssignments.Max(item => item.LaneIndex) + 1);
            var barsHeight = laneCount * metrics.LaneHeight + Math.Max(0, laneCount - 1) * metrics.LaneGap;
            var rowHeight = metrics.RowHeaderHeight + barsHeight + metrics.BarWaveformGap + metrics.WaveformHeight + metrics.RowBottomPadding;
            groups.Add(new RowGroup(rowIndex, coreStart, coreEnd, viewStart, viewEnd, laneAssignments, laneCount, rowHeight));
        }

        return groups;
    }

    public static int EstimateTotalHeight(
        double durationSeconds,
        IReadOnlyList<PhonemeEntry> phonemes,
        WaveformTimelineMetrics? metrics = null)
    {
        metrics ??= new WaveformTimelineMetrics();
        if (!double.IsFinite(durationSeconds) || durationSeconds <= 0)
            return 0;

        var rowDuration = Math.Clamp(metrics.RowDurationSeconds, 0.5, 60.0);
        var overlap = Math.Clamp(metrics.OverlapSeconds, 0.0, rowDuration * 0.4);
        return BuildRowGroups(durationSeconds, phonemes, metrics, rowDuration, overlap)
            .Sum(group => group.RowHeight);
    }

    public static WaveformTimelineModel Build(
        double durationSeconds,
        IReadOnlyList<PhonemeEntry> phonemes,
        int viewportWidth,
        WaveformTimelineMetrics? metrics = null)
    {
        metrics ??= new WaveformTimelineMetrics();
        if (!double.IsFinite(durationSeconds) || durationSeconds <= 0 || viewportWidth <= 0)
            return WaveformTimelineModel.Empty;

        var rowDuration = Math.Clamp(metrics.RowDurationSeconds, 0.5, 60.0);
        var overlap = Math.Clamp(metrics.OverlapSeconds, 0.0, rowDuration * 0.4);
        var viewSpan = rowDuration + overlap * 2;

        var groups = BuildRowGroups(durationSeconds, phonemes, metrics, rowDuration, overlap);
        return BuildFromGroups(durationSeconds, metrics, rowDuration, overlap, viewSpan, viewportWidth, groups);
    }

    public static (WaveformTimelineModel Model, bool NeedsScrollBar) BuildForViewport(
        double durationSeconds,
        IReadOnlyList<PhonemeEntry> phonemes,
        int clientWidth,
        int clientHeight,
        int scrollBarWidth,
        WaveformTimelineMetrics? metrics = null)
    {
        metrics ??= new WaveformTimelineMetrics();
        if (!double.IsFinite(durationSeconds) || durationSeconds <= 0 || clientWidth <= 0)
            return (WaveformTimelineModel.Empty, false);

        var rowDuration = Math.Clamp(metrics.RowDurationSeconds, 0.5, 60.0);
        var overlap = Math.Clamp(metrics.OverlapSeconds, 0.0, rowDuration * 0.4);
        var viewSpan = rowDuration + overlap * 2;
        var groups = BuildRowGroups(durationSeconds, phonemes, metrics, rowDuration, overlap);
        var totalHeight = groups.Sum(group => group.RowHeight);
        var needsScrollBar = totalHeight > clientHeight;
        var viewportWidth = needsScrollBar ? Math.Max(40, clientWidth - scrollBarWidth) : clientWidth;
        return (BuildFromGroups(durationSeconds, metrics, rowDuration, overlap, viewSpan, viewportWidth, groups), needsScrollBar);
    }

    private static WaveformTimelineModel BuildFromGroups(
        double durationSeconds,
        WaveformTimelineMetrics metrics,
        double rowDuration,
        double overlap,
        double viewSpan,
        int viewportWidth,
        List<RowGroup> groups)
    {
        var contentLeft = metrics.HorizontalPadding;
        var contentWidth = Math.Max(40, viewportWidth - metrics.HorizontalPadding * 2);
        var rows = new List<TimelineRowLayout>(groups.Count);
        var y = 0;

        foreach (var group in groups)
        {
            var rowIndex = group.RowIndex;
            var coreStart = group.CoreStartSeconds;
            var coreEnd = group.CoreEndSeconds;
            var viewStart = group.ViewStartSeconds;
            var viewEnd = group.ViewEndSeconds;
            var laneAssignments = group.LaneAssignments;
            var laneCount = group.LaneCount;
            var barsHeight = laneCount * metrics.LaneHeight + Math.Max(0, laneCount - 1) * metrics.LaneGap;

            var barAreaTop = y + metrics.RowHeaderHeight;
            var barAreaBounds = new Rectangle(contentLeft, barAreaTop, contentWidth, barsHeight);
            var waveformTop = barAreaBounds.Bottom + metrics.BarWaveformGap;
            var waveformBounds = new Rectangle(contentLeft, waveformTop, contentWidth, metrics.WaveformHeight);
            var rowHeight = group.RowHeight;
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
                    cueX,
                    (entry.IsFavorite ? "★ " : string.Empty) + FormatBarLabel(entry)));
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
                bars,
                $"{FormatTime(coreStart)} - {FormatTime(Math.Min(durationSeconds, coreEnd))}"));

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

    /// <summary>横ズームと振幅ズームで使う1段階あたりの倍率。</summary>
    public const double ZoomStepFactor = 1.25;

    /// <summary>
    /// 1段幅へ倍率式ズームを適用する。<paramref name="steps"/> が正の場合は拡大
    /// （1段幅を <see cref="ZoomStepFactor"/> の steps 乗で割る）、負の場合は縮小。
    /// 結果は設定の範囲（0.5〜30秒）へ寄せる。整数への丸めはしない。
    /// </summary>
    public static double ComputeZoomedRowDuration(double currentSeconds, int steps)
    {
        if (!double.IsFinite(currentSeconds) || currentSeconds <= 0)
            return AppSettings.DefaultWaveformRowDurationSeconds;

        var zoomed = currentSeconds / Math.Pow(ZoomStepFactor, steps);
        return Math.Clamp(zoomed, AppSettings.MinWaveformRowDurationSeconds, AppSettings.MaxWaveformRowDurationSeconds);
    }

    /// <summary>
    /// 振幅倍率へ倍率式ズームを適用する。<paramref name="steps"/> が正の場合は拡大
    /// （倍率へ <see cref="ZoomStepFactor"/> の steps 乗を掛ける）、負の場合は縮小。
    /// 結果は設定の範囲（0.5〜8倍）へ寄せる。
    /// </summary>
    public static double ComputeZoomedAmplitudeScale(double currentScale, int steps)
    {
        if (!double.IsFinite(currentScale) || currentScale <= 0)
            return 1.0;

        var zoomed = currentScale * Math.Pow(ZoomStepFactor, steps);
        return Math.Clamp(zoomed, AppSettings.MinWaveformAmplitudeScale, AppSettings.MaxWaveformAmplitudeScale);
    }

    /// <summary>
    /// 時刻を含む行を返す。判定は重なり帯ではなく行のコア範囲
    /// （CoreStartSeconds 以上 CoreEndSeconds 未満）で行い、範囲外の時刻は
    /// 先頭行または末尾行へ寄せる。行が無い場合は null。
    /// </summary>
    public static TimelineRowLayout? FindRowForTime(WaveformTimelineModel model, double seconds)
    {
        if (model.Rows.Count == 0)
            return null;

        foreach (var row in model.Rows)
        {
            if (seconds >= row.CoreStartSeconds && seconds < row.CoreEndSeconds)
                return row;
        }

        return seconds < model.Rows[0].CoreStartSeconds ? model.Rows[0] : model.Rows[^1];
    }

    /// <summary>
    /// ズーム前後でアンカー時刻の画面Y位置を保つスクロールオフセットを計算する。
    /// 旧レイアウトで <paramref name="anchorContentY"/> を含む行と、新レイアウトで
    /// <paramref name="anchorTime"/> を含む行を求め、行内での相対位置（行高さに対する割合）を
    /// 保ったまま新しいコンテンツYへ移し、<paramref name="anchorScreenY"/> を引く。
    /// 行高さが前後で同じ場合は行の上端オフセット差による計算と一致する。
    /// 結果は 0 以上、新レイアウトの最大スクロール量以下へ寄せる。
    /// </summary>
    public static int ComputeAnchoredScrollOffset(
        WaveformTimelineModel oldModel,
        WaveformTimelineModel newModel,
        double anchorTime,
        int anchorContentY,
        int anchorScreenY,
        int viewportHeight)
    {
        if (oldModel.Rows.Count == 0 || newModel.Rows.Count == 0)
            return 0;

        var oldRow = FindNearestRow(oldModel, anchorContentY);
        var newRow = FindRowForTime(newModel, anchorTime);
        if (oldRow is null || newRow is null)
            return 0;

        var fraction = oldRow.RowBounds.Height > 0
            ? Math.Clamp((double)(anchorContentY - oldRow.RowBounds.Top) / oldRow.RowBounds.Height, 0.0, 1.0)
            : 0.0;
        var newContentY = newRow.RowBounds.Top + fraction * newRow.RowBounds.Height;
        var maxOffset = Math.Max(0, newModel.TotalHeight - Math.Max(0, viewportHeight));
        return Math.Clamp((int)Math.Round(newContentY - anchorScreenY), 0, maxOffset);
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

    private static string FormatTime(double seconds)
    {
        var clamped = Math.Max(0, seconds);
        var minutes = (int)(clamped / 60);
        var remainder = clamped - minutes * 60;
        return $"{minutes}:{remainder:00.0}";
    }

    private static int TimeToXCore(double viewStart, double viewSpan, int left, int width, double seconds)
    {
        if (width <= 0 || viewSpan <= 0)
            return left;

        var ratio = (seconds - viewStart) / viewSpan;
        return left + (int)Math.Round(ratio * width);
    }
}
