using OnsoDb.Models;

namespace OnsoDb.Audio;

public sealed class PhonemeSelectedEventArgs(PhonemeEntry entry) : EventArgs
{
    public PhonemeEntry Entry { get; } = entry;
}

public sealed class PhonemeBoundaryEditedEventArgs(
    PhonemeEntry entry,
    double newStartSeconds,
    double newEndSeconds) : EventArgs
{
    public PhonemeEntry Entry { get; } = entry;
    public double NewStartSeconds { get; } = newStartSeconds;
    public double NewEndSeconds { get; } = newEndSeconds;
}

public sealed class WaveformPanel : Control
{
    private const double MinPhonemeDurationSeconds = 0.005;
    private const int DragThresholdPixels = 3;
    private const int SelectionEdgeHitPixels = 5;

    private enum InteractionMode
    {
        None,
        SelectingRange,
        AdjustingSelectionStart,
        AdjustingSelectionEnd,
        PendingBarClick,
        DraggingLeftBoundary,
        DraggingRightBoundary
    }

    private readonly VScrollBar scrollBar = new()
    {
        Dock = DockStyle.Right,
        Visible = false
    };

    private IReadOnlyList<WaveformPeak>? peaks;
    private IReadOnlyList<PhonemeEntry> phonemes = [];
    private WaveformTimelineModel layoutModel = WaveformTimelineModel.Empty;
    private double duration;
    private double rowDurationSeconds = 5.0;
    private double overlapSeconds = 0.5;
    private double selectionStart;
    private double selectionEnd;
    private double? playbackPositionSeconds;
    private Guid? selectedPhonemeId;

    private InteractionMode interactionMode;
    private Point dragAnchorPoint;
    private bool hasDragged;
    private double anchorTime;
    private PhonemeEntry? dragTargetEntry;
    private double dragOriginalStart;
    private double dragOriginalEnd;
    private double dragPreviewStart;
    private double dragPreviewEnd;

    public WaveformPanel()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.Selectable | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        BackColor = UiTheme.WaveformViewportBackground;
        ForeColor = Color.FromArgb(46, 152, 224);
        MinimumSize = new Size(300, 180);

        scrollBar.Scroll += (_, e) =>
        {
            scrollBar.Value = Math.Clamp(e.NewValue, 0, MaximumScrollOffset);
            Invalidate();
        };
        scrollBar.ValueChanged += (_, _) => Invalidate();
        Controls.Add(scrollBar);

        MouseDown += OnMouseDown;
        MouseMove += OnMouseMove;
        MouseUp += OnMouseUp;
        MouseDoubleClick += OnMouseDoubleClick;
        MouseWheel += OnMouseWheel;
        MouseLeave += (_, _) =>
        {
            if (interactionMode == InteractionMode.None)
                Cursor = Cursors.Default;
        };
        Resize += (_, _) => RebuildLayout();
    }

    public event EventHandler? SelectionChanged;
    public event EventHandler? SelectionPlayRequested;
    public event EventHandler<PhonemeSelectedEventArgs>? PhonemeSelected;
    public event EventHandler<PhonemeSelectedEventArgs>? PhonemePlayRequested;
    public event EventHandler<PhonemeBoundaryEditedEventArgs>? PhonemeBoundaryEdited;
    public event EventHandler? RowDurationChanged;

    public double SelectionStart
    {
        get => selectionStart;
        set
        {
            selectionStart = Math.Clamp(value, 0, duration);
            Invalidate();
        }
    }

    public double SelectionEnd
    {
        get => selectionEnd;
        set
        {
            selectionEnd = Math.Clamp(value, 0, duration);
            Invalidate();
        }
    }

    public double RowDurationSeconds
    {
        get => rowDurationSeconds;
        set
        {
            var clamped = Math.Clamp(value, 1.0, 60.0);
            if (Math.Abs(clamped - rowDurationSeconds) < 1e-6)
                return;

            rowDurationSeconds = clamped;
            RebuildLayout();
            RowDurationChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public double OverlapSeconds
    {
        get => overlapSeconds;
        set
        {
            var clamped = Math.Clamp(value, 0.0, rowDurationSeconds * 0.4);
            if (Math.Abs(clamped - overlapSeconds) < 1e-6)
                return;

            overlapSeconds = clamped;
            RebuildLayout();
        }
    }

    public Guid? SelectedPhonemeId => selectedPhonemeId;

    public WaveformTimelineModel CurrentLayout => layoutModel;

    public void SetWave(WaveFile wave)
    {
        peaks = wave.DetailedPreviewPeaks;
        duration = wave.DurationSeconds;
        selectionStart = 0;
        selectionEnd = 0;
        playbackPositionSeconds = null;
        ResetInteraction();
        scrollBar.Value = 0;
        RebuildLayout();
    }

    public void ClearWave()
    {
        peaks = null;
        phonemes = [];
        duration = 0;
        selectionStart = 0;
        selectionEnd = 0;
        playbackPositionSeconds = null;
        selectedPhonemeId = null;
        ResetInteraction();
        scrollBar.Value = 0;
        RebuildLayout();
    }

    public void SetPhonemes(IReadOnlyList<PhonemeEntry> entries, Guid? selectedId = null)
    {
        phonemes = entries ?? [];
        selectedPhonemeId = selectedId;
        RebuildLayout();
    }

    public void SelectPhoneme(Guid? phonemeId, bool scrollToPhoneme = false)
    {
        selectedPhonemeId = phonemeId;
        if (scrollToPhoneme && phonemeId is { } id)
        {
            var target = phonemes.FirstOrDefault(entry => entry.Id == id);
            if (target is not null)
                ScrollToTime(target.StartSeconds);
        }

        Invalidate();
    }

    public void SetPlaybackPosition(double? seconds)
    {
        playbackPositionSeconds = seconds;
        Invalidate();
    }

    public void SetSelection(double start, double end)
    {
        selectionStart = Math.Clamp(Math.Min(start, end), 0, duration);
        selectionEnd = Math.Clamp(Math.Max(start, end), 0, duration);
        Invalidate();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ScrollToTime(double seconds)
    {
        if (layoutModel.Rows.Count == 0 || !scrollBar.Visible)
            return;

        var targetRow = layoutModel.Rows.FirstOrDefault(row => seconds >= row.CoreStartSeconds && seconds < row.CoreEndSeconds)
            ?? (seconds >= duration ? layoutModel.Rows[^1] : layoutModel.Rows[0]);
        var desiredTop = Math.Max(0, targetRow.RowBounds.Top - 8);
        scrollBar.Value = Math.Clamp(desiredTop, 0, MaximumScrollOffset);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.Clear(BackColor);

        var currentPeaks = peaks;
        if (currentPeaks is null || currentPeaks.Count == 0 || duration <= 0 || layoutModel.Rows.Count == 0)
        {
            using var emptyBrush = new SolidBrush(UiTheme.TextMuted);
            e.Graphics.DrawString("Audio List または メニューから歌唱音源を読み込んでください", Font, emptyBrush, 16, 16);
            return;
        }

        var scrollOffset = scrollBar.Visible ? scrollBar.Value : 0;
        var visibleTop = scrollOffset;
        var visibleBottom = scrollOffset + ClientSize.Height;

        foreach (var row in layoutModel.Rows)
        {
            if (row.RowBounds.Bottom < visibleTop || row.RowBounds.Top > visibleBottom)
                continue;

            DrawRow(e.Graphics, row, currentPeaks, scrollOffset);
        }
    }

    private void DrawRow(Graphics graphics, TimelineRowLayout row, IReadOnlyList<WaveformPeak> currentPeaks, int scrollOffset)
    {
        var waveformRect = OffsetY(row.WaveformBounds, -scrollOffset);
        var barAreaRect = OffsetY(row.BarAreaBounds, -scrollOffset);
        var leftOverlapRect = OffsetY(row.LeftOverlapBounds, -scrollOffset);
        var rightOverlapRect = OffsetY(row.RightOverlapBounds, -scrollOffset);

        using (var headerBrush = new SolidBrush(UiTheme.TextMuted))
        {
            var label = $"{FormatTime(row.CoreStartSeconds)} - {FormatTime(Math.Min(duration, row.CoreEndSeconds))}";
            graphics.DrawString(label, Font, headerBrush, row.WaveformBounds.Left, row.RowBounds.Top - scrollOffset + 1);
        }

        using (var coreBg = new SolidBrush(UiTheme.WaveformCoreBackground))
            graphics.FillRectangle(coreBg, waveformRect);

        using (var overlapBg = new SolidBrush(UiTheme.WaveformOverlapBackground))
        {
            if (leftOverlapRect.Width > 0)
                graphics.FillRectangle(overlapBg, leftOverlapRect);
            if (rightOverlapRect.Width > 0)
                graphics.FillRectangle(overlapBg, rightOverlapRect);
        }

        DrawOutOfRangeMask(graphics, row, waveformRect);

        var coreLeftX = WaveformTimelineLayout.TimeToX(row, row.CoreStartSeconds);
        var coreRightX = WaveformTimelineLayout.TimeToX(row, row.CoreEndSeconds);
        using (var boundaryPen = new Pen(Color.FromArgb(48, 52, 76)))
        {
            if (coreLeftX > waveformRect.Left && coreLeftX < waveformRect.Right)
                graphics.DrawLine(boundaryPen, coreLeftX, barAreaRect.Top, coreLeftX, waveformRect.Bottom);
            if (coreRightX > waveformRect.Left && coreRightX < waveformRect.Right)
                graphics.DrawLine(boundaryPen, coreRightX, barAreaRect.Top, coreRightX, waveformRect.Bottom);
        }

        DrawRowWaveform(graphics, row, waveformRect, currentPeaks);
        DrawRowPhonemeGuides(graphics, row, waveformRect);
        DrawRowSelection(graphics, row, waveformRect);
        DrawRowPhonemeBars(graphics, row, scrollOffset);
        DrawPlaybackCursor(graphics, row, barAreaRect.Top, waveformRect.Bottom);

        using var borderPen = new Pen(UiTheme.WaveformBorder);
        graphics.DrawRectangle(borderPen, waveformRect);
        using var separatorPen = new Pen(Color.FromArgb(24, 26, 46));
        var separatorY = row.RowBounds.Bottom - scrollOffset - 2;
        graphics.DrawLine(separatorPen, row.WaveformBounds.Left, separatorY, row.WaveformBounds.Right, separatorY);
    }

    private void DrawOutOfRangeMask(Graphics graphics, TimelineRowLayout row, Rectangle waveformRect)
    {
        using var outBrush = new SolidBrush(UiTheme.WaveformOutOfRangeBackground);
        if (row.ViewStartSeconds < 0)
        {
            var zeroX = Math.Clamp(WaveformTimelineLayout.TimeToX(row, 0), waveformRect.Left, waveformRect.Right);
            if (zeroX > waveformRect.Left)
                graphics.FillRectangle(outBrush, waveformRect.Left, waveformRect.Top, zeroX - waveformRect.Left, waveformRect.Height);
        }

        if (row.ViewEndSeconds > duration)
        {
            var endX = Math.Clamp(WaveformTimelineLayout.TimeToX(row, duration), waveformRect.Left, waveformRect.Right);
            if (endX < waveformRect.Right)
                graphics.FillRectangle(outBrush, endX, waveformRect.Top, waveformRect.Right - endX, waveformRect.Height);
        }
    }

    private void DrawRowWaveform(
        Graphics graphics,
        TimelineRowLayout row,
        Rectangle waveformRect,
        IReadOnlyList<WaveformPeak> currentPeaks)
    {
        var activeStart = Math.Max(0, row.ViewStartSeconds);
        var activeEnd = Math.Min(duration, row.ViewEndSeconds);
        if (activeEnd <= activeStart)
            return;

        var startX = Math.Clamp(WaveformTimelineLayout.TimeToX(row, activeStart), waveformRect.Left, waveformRect.Right);
        var endX = Math.Clamp(WaveformTimelineLayout.TimeToX(row, activeEnd), waveformRect.Left, waveformRect.Right);
        var drawWidth = endX - startX;
        if (drawWidth <= 0)
            return;

        var peakStart = Math.Clamp((int)Math.Floor(activeStart / duration * currentPeaks.Count), 0, currentPeaks.Count - 1);
        var peakEnd = Math.Clamp((int)Math.Ceiling(activeEnd / duration * currentPeaks.Count), peakStart + 1, currentPeaks.Count);

        WaveformRenderer.Draw(
            graphics,
            new Rectangle(startX, waveformRect.Top, drawWidth, waveformRect.Height),
            currentPeaks,
            peakStart,
            peakEnd,
            Color.FromArgb(115, ForeColor),
            ForeColor,
            Color.FromArgb(65, Color.White));
    }

    private void DrawRowPhonemeGuides(Graphics graphics, TimelineRowLayout row, Rectangle waveformRect)
    {
        using var normalPen = new Pen(Color.FromArgb(72, 135, 195, 255), 1f);
        using var selectedPen = new Pen(Color.FromArgb(170, 255, 215, 110), 1.2f);
        foreach (var bar in row.Bars)
        {
            var isSelected = selectedPhonemeId.HasValue && bar.Entry.Id == selectedPhonemeId.Value;
            var pen = isSelected ? selectedPen : normalPen;
            if (!bar.LeftHandleRect.IsEmpty)
                graphics.DrawLine(pen, bar.BarRect.Left, waveformRect.Top, bar.BarRect.Left, waveformRect.Bottom);
            if (!bar.RightHandleRect.IsEmpty)
                graphics.DrawLine(pen, bar.BarRect.Right, waveformRect.Top, bar.BarRect.Right, waveformRect.Bottom);
        }
    }

    private void DrawRowSelection(Graphics graphics, TimelineRowLayout row, Rectangle waveformRect)
    {
        if (selectionEnd <= selectionStart)
            return;
        if (selectionEnd < row.ViewStartSeconds || selectionStart > row.ViewEndSeconds)
            return;

        var clippedStart = Math.Max(selectionStart, row.ViewStartSeconds);
        var clippedEnd = Math.Min(selectionEnd, row.ViewEndSeconds);
        var startX = Math.Clamp(WaveformTimelineLayout.TimeToX(row, clippedStart), waveformRect.Left, waveformRect.Right);
        var endX = Math.Clamp(WaveformTimelineLayout.TimeToX(row, clippedEnd), waveformRect.Left, waveformRect.Right);
        var width = Math.Max(1, endX - startX);

        using var selectionBrush = new SolidBrush(Color.FromArgb(78, 95, 175, 255));
        graphics.FillRectangle(selectionBrush, startX, waveformRect.Top, width, waveformRect.Height);

        using var edgePen = new Pen(Color.FromArgb(240, 248, 255), 1.5f);
        if (selectionStart >= row.ViewStartSeconds && selectionStart <= row.ViewEndSeconds)
            graphics.DrawLine(edgePen, startX, waveformRect.Top, startX, waveformRect.Bottom);
        if (selectionEnd >= row.ViewStartSeconds && selectionEnd <= row.ViewEndSeconds)
            graphics.DrawLine(edgePen, endX, waveformRect.Top, endX, waveformRect.Bottom);

        if (selectionStart >= row.CoreStartSeconds && selectionStart < row.CoreEndSeconds)
        {
            var durationMs = (selectionEnd - selectionStart) * 1000.0;
            var badgeText = $"{selectionStart:0.000}s - {selectionEnd:0.000}s ({durationMs:0}ms)";
            var badgeSize = TextRenderer.MeasureText(badgeText, Font);
            var badgeWidth = Math.Min(waveformRect.Width - 8, badgeSize.Width + 8);
            var badgeX = Math.Clamp(startX + 4, waveformRect.Left + 2, Math.Max(waveformRect.Left + 2, waveformRect.Right - badgeWidth - 2));
            var badgeRect = new Rectangle(badgeX, waveformRect.Top + 3, badgeWidth, Math.Max(16, badgeSize.Height + 2));
            using var badgeBg = new SolidBrush(Color.FromArgb(185, 16, 22, 48));
            graphics.FillRectangle(badgeBg, badgeRect);
            TextRenderer.DrawText(
                graphics,
                badgeText,
                Font,
                badgeRect,
                Color.FromArgb(230, 240, 255),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }

    private void DrawRowPhonemeBars(Graphics graphics, TimelineRowLayout row, int scrollOffset)
    {
        foreach (var bar in row.Bars)
        {
            var rect = OffsetY(bar.BarRect, -scrollOffset);
            var isSelected = selectedPhonemeId.HasValue && bar.Entry.Id == selectedPhonemeId.Value;
            var isDraggingTarget = dragTargetEntry is not null && bar.Entry.Id == dragTargetEntry.Id
                && interactionMode is InteractionMode.DraggingLeftBoundary or InteractionMode.DraggingRightBoundary;

            var fillColor = isDraggingTarget
                ? Color.FromArgb(215, 200, 120, 48)
                : isSelected
                    ? Color.FromArgb(210, 180, 108, 42)
                    : bar.Entry.IsBreath
                        ? Color.FromArgb(185, 66, 64, 104)
                        : Color.FromArgb(185, 42, 74, 118);
            var borderColor = isSelected || isDraggingTarget
                ? Color.FromArgb(255, 224, 130)
                : bar.Entry.IsFavorite
                    ? Color.FromArgb(240, 196, 92)
                    : Color.FromArgb(98, 146, 204);

            using (var fill = new SolidBrush(fillColor))
                graphics.FillRectangle(fill, rect);
            using (var pen = new Pen(borderColor, isSelected ? 1.5f : 1f))
                graphics.DrawRectangle(pen, rect);

            if (bar.CueX is { } cueX && cueX >= rect.Left && cueX <= rect.Right)
            {
                using var cuePen = new Pen(Color.FromArgb(210, 255, 210, 100), 1f);
                graphics.DrawLine(cuePen, cueX, rect.Top + 1, cueX, rect.Bottom - 1);
            }

            if (rect.Width >= 14)
            {
                var text = (bar.Entry.IsFavorite ? "★ " : string.Empty) + WaveformTimelineLayout.FormatBarLabel(bar.Entry);
                var textRect = new Rectangle(rect.Left + 3, rect.Top + 1, Math.Max(1, rect.Width - 6), rect.Height - 2);
                TextRenderer.DrawText(
                    graphics,
                    text,
                    Font,
                    textRect,
                    Color.White,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }
    }

    private void DrawPlaybackCursor(Graphics graphics, TimelineRowLayout row, int topY, int bottomY)
    {
        if (playbackPositionSeconds is not { } position)
            return;
        if (position < row.ViewStartSeconds || position > row.ViewEndSeconds)
            return;

        var x = WaveformTimelineLayout.TimeToX(row, position);
        using var cursorPen = new Pen(Color.FromArgb(230, 255, 95, 95), 1.5f);
        graphics.DrawLine(cursorPen, x, topY, x, bottomY);
    }

    private int MaximumScrollOffset => Math.Max(0, layoutModel.TotalHeight - ClientSize.Height);

    private void RebuildLayout()
    {
        if (duration <= 0 || peaks is null || peaks.Count == 0 || ClientSize.Width <= 0 || ClientSize.Height <= 0)
        {
            layoutModel = WaveformTimelineModel.Empty;
            scrollBar.Visible = false;
            Invalidate();
            return;
        }

        var metrics = new WaveformTimelineMetrics(RowDurationSeconds: rowDurationSeconds, OverlapSeconds: overlapSeconds);
        var activePhonemes = GetRenderPhonemes();

        var needsScrollBar = false;
        var viewportWidth = ClientSize.Width;
        var built = WaveformTimelineLayout.Build(duration, activePhonemes, viewportWidth, metrics);
        if (built.TotalHeight > ClientSize.Height)
        {
            needsScrollBar = true;
            viewportWidth = Math.Max(40, ClientSize.Width - scrollBar.Width);
            built = WaveformTimelineLayout.Build(duration, activePhonemes, viewportWidth, metrics);
        }

        layoutModel = built;
        if (needsScrollBar)
        {
            var maxOffset = Math.Max(0, built.TotalHeight - ClientSize.Height);
            scrollBar.Visible = true;
            scrollBar.Minimum = 0;
            scrollBar.Maximum = Math.Max(0, built.TotalHeight - 1);
            scrollBar.LargeChange = Math.Max(1, ClientSize.Height);
            scrollBar.SmallChange = 28;
            scrollBar.Value = Math.Clamp(scrollBar.Value, 0, maxOffset);
        }
        else
        {
            scrollBar.Visible = false;
            scrollBar.Value = 0;
        }

        Invalidate();
    }

    private IReadOnlyList<PhonemeEntry> GetRenderPhonemes()
    {
        if (dragTargetEntry is null
            || interactionMode is not (InteractionMode.DraggingLeftBoundary or InteractionMode.DraggingRightBoundary))
            return phonemes;

        return phonemes
            .Select(entry => entry.Id == dragTargetEntry.Id
                ? new PhonemeEntry
                {
                    Id = entry.Id,
                    Label = entry.Label,
                    Pronunciation = entry.Pronunciation,
                    PitchLabel = entry.PitchLabel,
                    PitchMidi = entry.PitchMidi,
                    IsBreath = entry.IsBreath,
                    IsFavorite = entry.IsFavorite,
                    StartSeconds = dragPreviewStart,
                    EndSeconds = dragPreviewEnd,
                    CueSeconds = Math.Clamp(entry.CueSeconds, dragPreviewStart, dragPreviewEnd)
                }
                : entry)
            .ToList();
    }

    private void OnMouseDown(object? sender, MouseEventArgs e)
    {
        if (duration <= 0 || layoutModel.Rows.Count == 0)
            return;

        Focus();
        var contentPoint = ToContentPoint(e.Location);
        var hit = WaveformTimelineLayout.HitTest(layoutModel, contentPoint, selectedPhonemeId);

        if (e.Button == MouseButtons.Right)
        {
            if (hit.Entry is not null)
            {
                NotifyPhonemeSelected(hit.Entry);
                PhonemePlayRequested?.Invoke(this, new PhonemeSelectedEventArgs(hit.Entry));
            }
            else if (selectionEnd > selectionStart)
            {
                SelectionPlayRequested?.Invoke(this, EventArgs.Empty);
            }
            return;
        }

        if (e.Button != MouseButtons.Left || hit.Kind == TimelineHitKind.None)
            return;

        dragAnchorPoint = e.Location;
        hasDragged = false;

        switch (hit.Kind)
        {
            case TimelineHitKind.BarLeftHandle when hit.Entry is not null:
                interactionMode = InteractionMode.DraggingLeftBoundary;
                dragTargetEntry = hit.Entry;
                dragOriginalStart = hit.Entry.StartSeconds;
                dragOriginalEnd = hit.Entry.EndSeconds;
                dragPreviewStart = dragOriginalStart;
                dragPreviewEnd = dragOriginalEnd;
                break;

            case TimelineHitKind.BarRightHandle when hit.Entry is not null:
                interactionMode = InteractionMode.DraggingRightBoundary;
                dragTargetEntry = hit.Entry;
                dragOriginalStart = hit.Entry.StartSeconds;
                dragOriginalEnd = hit.Entry.EndSeconds;
                dragPreviewStart = dragOriginalStart;
                dragPreviewEnd = dragOriginalEnd;
                break;

            case TimelineHitKind.BarBody when hit.Entry is not null:
                interactionMode = InteractionMode.PendingBarClick;
                dragTargetEntry = hit.Entry;
                break;

            default:
                var selectionEdge = HitTestSelectionEdge(hit.RowIndex, contentPoint);
                if (selectionEdge == InteractionMode.AdjustingSelectionStart)
                {
                    interactionMode = InteractionMode.AdjustingSelectionStart;
                    anchorTime = selectionEnd;
                }
                else if (selectionEdge == InteractionMode.AdjustingSelectionEnd)
                {
                    interactionMode = InteractionMode.AdjustingSelectionEnd;
                    anchorTime = selectionStart;
                }
                else
                {
                    interactionMode = InteractionMode.SelectingRange;
                    anchorTime = hit.TimeSeconds;
                    selectionStart = anchorTime;
                    selectionEnd = anchorTime;
                    SelectionChanged?.Invoke(this, EventArgs.Empty);
                    Invalidate();
                }
                break;
        }
    }

    private void OnMouseDoubleClick(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || duration <= 0 || layoutModel.Rows.Count == 0)
            return;

        var hit = WaveformTimelineLayout.HitTest(layoutModel, ToContentPoint(e.Location), selectedPhonemeId);
        if (hit.Entry is not null)
        {
            NotifyPhonemeSelected(hit.Entry);
            PhonemePlayRequested?.Invoke(this, new PhonemeSelectedEventArgs(hit.Entry));
        }
    }

    private void OnMouseMove(object? sender, MouseEventArgs e)
    {
        if (duration <= 0 || layoutModel.Rows.Count == 0)
            return;

        var contentPoint = ToContentPoint(e.Location);

        if (interactionMode == InteractionMode.None)
        {
            var hit = WaveformTimelineLayout.HitTest(layoutModel, contentPoint, selectedPhonemeId);
            if (hit.Kind is TimelineHitKind.BarLeftHandle or TimelineHitKind.BarRightHandle)
            {
                Cursor = Cursors.SizeWE;
                return;
            }

            if (hit.Kind == TimelineHitKind.BarBody)
            {
                Cursor = Cursors.Hand;
                return;
            }

            if (hit.Kind == TimelineHitKind.Waveform && HitTestSelectionEdge(hit.RowIndex, contentPoint) != InteractionMode.None)
            {
                Cursor = Cursors.SizeWE;
                return;
            }

            Cursor = hit.Kind == TimelineHitKind.Waveform ? Cursors.IBeam : Cursors.Default;
            return;
        }

        if (!hasDragged && (Math.Abs(e.X - dragAnchorPoint.X) >= DragThresholdPixels || Math.Abs(e.Y - dragAnchorPoint.Y) >= DragThresholdPixels))
            hasDragged = true;

        if (!hasDragged)
            return;

        var currentTime = WaveformTimelineLayout.PointToTime(layoutModel, contentPoint);
        switch (interactionMode)
        {
            case InteractionMode.SelectingRange:
            case InteractionMode.AdjustingSelectionStart:
            case InteractionMode.AdjustingSelectionEnd:
                selectionStart = Math.Min(anchorTime, currentTime);
                selectionEnd = Math.Max(anchorTime, currentTime);
                SelectionChanged?.Invoke(this, EventArgs.Empty);
                Invalidate();
                break;

            case InteractionMode.DraggingLeftBoundary when dragTargetEntry is not null:
                dragPreviewStart = Math.Clamp(currentTime, 0, Math.Max(0, dragOriginalEnd - MinPhonemeDurationSeconds));
                dragPreviewEnd = dragOriginalEnd;
                selectionStart = dragPreviewStart;
                selectionEnd = dragPreviewEnd;
                SelectionChanged?.Invoke(this, EventArgs.Empty);
                RebuildLayout();
                break;

            case InteractionMode.DraggingRightBoundary when dragTargetEntry is not null:
                dragPreviewStart = dragOriginalStart;
                dragPreviewEnd = Math.Clamp(currentTime, Math.Min(duration, dragOriginalStart + MinPhonemeDurationSeconds), duration);
                selectionStart = dragPreviewStart;
                selectionEnd = dragPreviewEnd;
                SelectionChanged?.Invoke(this, EventArgs.Empty);
                RebuildLayout();
                break;
        }
    }

    private void OnMouseUp(object? sender, MouseEventArgs e)
    {
        if (interactionMode == InteractionMode.None)
            return;

        var mode = interactionMode;
        var target = dragTargetEntry;
        var dragged = hasDragged;
        var finalStart = dragPreviewStart;
        var finalEnd = dragPreviewEnd;
        var originalStart = dragOriginalStart;
        var originalEnd = dragOriginalEnd;

        ResetInteraction();

        switch (mode)
        {
            case InteractionMode.SelectingRange:
                if (!dragged)
                {
                    selectionStart = 0;
                    selectionEnd = 0;
                    SelectionChanged?.Invoke(this, EventArgs.Empty);
                    Invalidate();
                }
                else
                {
                    var currentTime = WaveformTimelineLayout.PointToTime(layoutModel, ToContentPoint(e.Location));
                    selectionStart = Math.Min(anchorTime, currentTime);
                    selectionEnd = Math.Max(anchorTime, currentTime);
                    SelectionChanged?.Invoke(this, EventArgs.Empty);
                    Invalidate();
                }
                break;

            case InteractionMode.AdjustingSelectionStart:
            case InteractionMode.AdjustingSelectionEnd:
                if (dragged)
                {
                    var currentTime = WaveformTimelineLayout.PointToTime(layoutModel, ToContentPoint(e.Location));
                    selectionStart = Math.Min(anchorTime, currentTime);
                    selectionEnd = Math.Max(anchorTime, currentTime);
                    SelectionChanged?.Invoke(this, EventArgs.Empty);
                    Invalidate();
                }
                break;

            case InteractionMode.PendingBarClick:
                if (!dragged && target is not null)
                    NotifyPhonemeSelected(target);
                break;

            case InteractionMode.DraggingLeftBoundary or InteractionMode.DraggingRightBoundary:
                if (target is null)
                    break;
                if (!dragged)
                {
                    NotifyPhonemeSelected(target);
                }
                else if (Math.Abs(finalStart - originalStart) > 1e-6 || Math.Abs(finalEnd - originalEnd) > 1e-6)
                {
                    selectedPhonemeId = target.Id;
                    PhonemeBoundaryEdited?.Invoke(this, new PhonemeBoundaryEditedEventArgs(target, finalStart, finalEnd));
                    RebuildLayout();
                }
                else
                {
                    RebuildLayout();
                }
                break;
        }
    }

    private InteractionMode HitTestSelectionEdge(int rowIndex, Point contentPoint)
    {
        if (selectionEnd <= selectionStart || rowIndex < 0 || rowIndex >= layoutModel.Rows.Count)
            return InteractionMode.None;

        var row = layoutModel.Rows[rowIndex];
        if (!row.WaveformBounds.Contains(contentPoint))
            return InteractionMode.None;

        if (selectionStart >= row.ViewStartSeconds && selectionStart <= row.ViewEndSeconds)
        {
            var startX = WaveformTimelineLayout.TimeToX(row, selectionStart);
            if (Math.Abs(contentPoint.X - startX) <= SelectionEdgeHitPixels)
                return InteractionMode.AdjustingSelectionStart;
        }

        if (selectionEnd >= row.ViewStartSeconds && selectionEnd <= row.ViewEndSeconds)
        {
            var endX = WaveformTimelineLayout.TimeToX(row, selectionEnd);
            if (Math.Abs(contentPoint.X - endX) <= SelectionEdgeHitPixels)
                return InteractionMode.AdjustingSelectionEnd;
        }

        return InteractionMode.None;
    }

    private void OnMouseWheel(object? sender, MouseEventArgs e)
    {
        if ((ModifierKeys & Keys.Control) == Keys.Control)
        {
            var deltaSeconds = e.Delta > 0 ? -1.0 : 1.0;
            RowDurationSeconds = Math.Clamp(Math.Round(rowDurationSeconds + deltaSeconds), 2.0, 20.0);
            return;
        }

        if (!scrollBar.Visible)
            return;

        var scrollStep = Math.Max(36, scrollBar.SmallChange * 2);
        var next = scrollBar.Value - Math.Sign(e.Delta) * scrollStep;
        scrollBar.Value = Math.Clamp(next, 0, MaximumScrollOffset);
        Invalidate();
    }

    private void NotifyPhonemeSelected(PhonemeEntry entry)
    {
        selectedPhonemeId = entry.Id;
        Invalidate();
        PhonemeSelected?.Invoke(this, new PhonemeSelectedEventArgs(entry));
    }

    private void ResetInteraction()
    {
        interactionMode = InteractionMode.None;
        hasDragged = false;
        dragTargetEntry = null;
        Cursor = Cursors.Default;
    }

    private Point ToContentPoint(Point clientPoint) =>
        new(clientPoint.X, clientPoint.Y + (scrollBar.Visible ? scrollBar.Value : 0));

    private static Rectangle OffsetY(Rectangle rect, int deltaY) =>
        new(rect.X, rect.Y + deltaY, rect.Width, rect.Height);

    private static string FormatTime(double seconds)
    {
        var clamped = Math.Max(0, seconds);
        var minutes = (int)(clamped / 60);
        var remainder = clamped - minutes * 60;
        return $"{minutes}:{remainder:00.0}";
    }
}
