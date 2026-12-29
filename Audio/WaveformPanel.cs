using OtoShelf.Models;

namespace OtoShelf.Audio;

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

    // static のまま保持する。キーは固定パレットの色と固定の線幅だけであり、
    // キー集合が閉じているため、キャッシュは上限のある件数で止まる。
    // インスタンス化すると、破棄ライフサイクルのない利用側への配線変更と
    // 破棄順序の検証が必要になるため、ここでは行わない。
    private static readonly Dictionary<Color, SolidBrush> BrushCache = new();
    private static readonly Dictionary<(Color Color, float Width), Pen> PenCache = new();
    private static readonly object GdiCacheLock = new();

    private static SolidBrush GetBrush(Color color)
    {
        lock (GdiCacheLock)
        {
            if (!BrushCache.TryGetValue(color, out var brush))
            {
                brush = new SolidBrush(color);
                BrushCache[color] = brush;
            }

            return brush;
        }
    }

    private static Pen GetPen(Color color, float width = 1f)
    {
        lock (GdiCacheLock)
        {
            var key = (color, width);
            if (!PenCache.TryGetValue(key, out var pen))
            {
                pen = new Pen(color, width);
                PenCache[key] = pen;
            }

            return pen;
        }
    }

    private readonly VScrollBar scrollBar = new()
    {
        Dock = DockStyle.Right,
        Visible = false
    };

    private readonly System.Windows.Forms.Timer resizeLayoutTimer = new() { Interval = 50 };

    private bool layoutPending;

    private string? cachedBadgeText;
    private Size cachedBadgeSize;
    // 親（このコントロール）の Font への参照保持であり、所有しない。
    // 破棄せず、無効化時は null化のみ行う。
    // CA2213: 上記のとおり借用参照のため破棄しない。
#pragma warning disable CA2213
    private Font? cachedBadgeFont;
#pragma warning restore CA2213

    private double lastDragLayoutStart = double.NaN;
    private double lastDragLayoutEnd = double.NaN;

    private IReadOnlyList<WaveformPeak>? peaks;
    private IReadOnlyList<PhonemeEntry> phonemes = [];
    private WaveformTimelineModel layoutModel = WaveformTimelineModel.Empty;
    private double duration;
    private double rowDurationSeconds = AppSettings.DefaultWaveformRowDurationSeconds;
    private double amplitudeScale = 1.0;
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
        ForeColor = UiTheme.WaveformLineColor;
        MinimumSize = new Size(300, 180);
        AccessibleName = "波形タイムライン";
        AccessibleDescription = "波形上で範囲を選択し、音素バーの境界を調整する領域です。再生は Space キーで行えます。Ctrl+ホイールと Ctrl+プラス・マイナスで横ズーム、Ctrl+0 で1段幅を5秒へ戻し、Shift+ホイールで振幅ズームを行えます。";
        scrollBar.AccessibleName = "波形スクロール";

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
        resizeLayoutTimer.Tick += (_, _) => FlushPendingLayout();
        // DPI 変更時はフォント変更とリサイズが発生するため、
        // OnFontChanged とリサイズ保留の確定で新しい高さへ追随する。
        Resize += (_, _) =>
        {
            // リサイズ直後は 50ms の合流タイマーで再構築を遅らせる。
            // 描画や入力が先に来た場合は FlushPendingLayout が保留分を確定させる。
            layoutPending = true;
            resizeLayoutTimer.Stop();
            resizeLayoutTimer.Start();
        };
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            resizeLayoutTimer.Dispose();
            // cachedBadgeFont は親フォントへの参照保持のため破棄せず null化のみ行う。
            cachedBadgeFont = null;
            cachedBadgeText = null;
        }

        base.Dispose(disposing);
    }

    public event EventHandler? SelectionChanged;
    public event EventHandler? SelectionPlayRequested;
    public event EventHandler<PhonemeSelectedEventArgs>? PhonemeSelected;
    public event EventHandler<PhonemeSelectedEventArgs>? PhonemePlayRequested;
    public event EventHandler<PhonemeBoundaryEditedEventArgs>? PhonemeBoundaryEdited;
    public event EventHandler? RowDurationChanged;
    public event EventHandler? AmplitudeScaleChanged;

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
            var clamped = Math.Clamp(value, AppSettings.MinWaveformRowDurationSeconds, AppSettings.MaxWaveformRowDurationSeconds);
            if (Math.Abs(clamped - rowDurationSeconds) < 1e-6)
                return;

            rowDurationSeconds = clamped;
            RebuildLayout();
            RowDurationChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>波形の振幅倍率（0.5〜8倍、既定1.0）。変更時は再描画のみ行い、レイアウトは変えない。</summary>
    public double AmplitudeScale
    {
        get => amplitudeScale;
        set
        {
            var clamped = Math.Clamp(value, AppSettings.MinWaveformAmplitudeScale, AppSettings.MaxWaveformAmplitudeScale);
            if (Math.Abs(clamped - amplitudeScale) < 1e-6)
                return;

            amplitudeScale = clamped;
            Invalidate();
            AmplitudeScaleChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>横ズームを1段階拡大する（1段幅を1.25で割る）。アンカーは選択範囲中心、再生位置、表示中央の順に決める。</summary>
    public void ZoomIn() => ZoomBySteps(1);

    /// <summary>横ズームを1段階縮小する（1段幅へ1.25を掛ける）。アンカーは選択範囲中心、再生位置、表示中央の順に決める。</summary>
    public void ZoomOut() => ZoomBySteps(-1);

    /// <summary>横ズームを指定段階数だけ変える。正の段階数は拡大、負の段階数は縮小。</summary>
    public void ZoomBySteps(int steps)
    {
        if (steps == 0)
            return;

        FlushPendingLayout();
        var (anchorTime, anchorScreenY) = GetKeyboardAnchor();
        ApplyRowDurationZoom(
            WaveformTimelineLayout.ComputeZoomedRowDuration(rowDurationSeconds, steps),
            anchorTime,
            anchorScreenY);
    }

    /// <summary>横ズームを既定の1段幅（5秒）へ戻す。アンカーは選択範囲中心、再生位置、表示中央の順に決める。</summary>
    public void ResetZoom()
    {
        FlushPendingLayout();
        var (anchorTime, anchorScreenY) = GetKeyboardAnchor();
        ApplyRowDurationZoom(AppSettings.DefaultWaveformRowDurationSeconds, anchorTime, anchorScreenY);
    }

    /// <summary>振幅倍率を1段階拡大する（1.25倍）。</summary>
    public void ZoomAmplitudeIn() => ZoomAmplitudeBySteps(1);

    /// <summary>振幅倍率を1段階縮小する（1.25で割る）。</summary>
    public void ZoomAmplitudeOut() => ZoomAmplitudeBySteps(-1);

    /// <summary>振幅倍率を指定段階数だけ変える。正の段階数は拡大、負の段階数は縮小。</summary>
    public void ZoomAmplitudeBySteps(int steps)
    {
        if (steps == 0)
            return;

        AmplitudeScale = WaveformTimelineLayout.ComputeZoomedAmplitudeScale(amplitudeScale, steps);
    }

    private void ApplyRowDurationZoom(double newRowDurationSeconds, double anchorTime, int anchorScreenY)
    {
        var clamped = Math.Clamp(newRowDurationSeconds, AppSettings.MinWaveformRowDurationSeconds, AppSettings.MaxWaveformRowDurationSeconds);
        if (Math.Abs(clamped - rowDurationSeconds) < 1e-6)
            return;

        var oldModel = layoutModel;
        var oldScrollOffset = scrollBar.Visible ? scrollBar.Value : 0;
        var anchorContentY = oldScrollOffset + anchorScreenY;

        rowDurationSeconds = clamped;
        RebuildLayout();

        if (scrollBar.Visible && oldModel.Rows.Count > 0)
        {
            var targetOffset = WaveformTimelineLayout.ComputeAnchoredScrollOffset(
                oldModel, layoutModel, anchorTime, anchorContentY, anchorScreenY, ClientSize.Height);
            scrollBar.Value = Math.Clamp(targetOffset, 0, MaximumScrollOffset);
        }

        RowDurationChanged?.Invoke(this, EventArgs.Empty);
    }

    private (double TimeSeconds, int ScreenY) GetKeyboardAnchor()
    {
        var scrollOffset = scrollBar.Visible ? scrollBar.Value : 0;
        double anchorTime;
        if (selectionEnd > selectionStart)
        {
            anchorTime = (selectionStart + selectionEnd) / 2.0;
        }
        else if (playbackPositionSeconds is { } playbackPosition)
        {
            anchorTime = playbackPosition;
        }
        else
        {
            if (layoutModel.Rows.Count == 0 || duration <= 0)
                return (0, Math.Max(0, ClientSize.Height / 2));

            var centerContentY = scrollOffset + ClientSize.Height / 2;
            var centerRow = layoutModel.Rows.FirstOrDefault(row => centerContentY >= row.RowBounds.Top && centerContentY < row.RowBounds.Bottom)
                ?? (centerContentY < 0 ? layoutModel.Rows[0] : layoutModel.Rows[^1]);
            var centerX = centerRow.WaveformBounds.Left + centerRow.WaveformBounds.Width / 2;
            anchorTime = WaveformTimelineLayout.XToTime(centerRow, centerX, duration);
        }

        var anchorRow = WaveformTimelineLayout.FindRowForTime(layoutModel, anchorTime);
        if (anchorRow is null)
            return (anchorTime, Math.Max(0, ClientSize.Height / 2));

        var rowCenterScreenY = anchorRow.RowBounds.Top + anchorRow.RowBounds.Height / 2 - scrollOffset;
        var clampedScreenY = Math.Clamp(rowCenterScreenY, 0, Math.Max(0, ClientSize.Height - 1));
        return (anchorTime, clampedScreenY);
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

    /// <summary>リサイズ後のレイアウト再構築が合流タイマー待ちかどうか。</summary>
    public bool HasPendingLayout => layoutPending;

    /// <summary>
    /// 保留中のリサイズレイアウトを即時に確定させる。
    /// 描画前に呼ぶことで、旧サイズのレイアウトで描かれることを防ぐ。
    /// </summary>
    public void FlushPendingLayout()
    {
        if (!layoutPending)
            return;

        resizeLayoutTimer.Stop();
        RebuildLayout();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        // 非表示中にサイズが確定せず保留されたレイアウトを、表示時点で確定させる。
        if (Visible)
            FlushPendingLayout();
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        // 旧フォントへの参照を残さない。測定キャッシュは次回描画で作り直す。
        cachedBadgeFont = null;
        cachedBadgeText = null;
        if (!IsDisposed)
            RebuildLayout();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if ((keyData & Keys.Modifiers & Keys.Control) == Keys.Control)
        {
            switch (keyData & Keys.KeyCode)
            {
                case Keys.Oemplus:
                case Keys.Add:
                    ZoomIn();
                    return true;
                case Keys.OemMinus:
                case Keys.Subtract:
                    ZoomOut();
                    return true;
                case Keys.D0:
                case Keys.NumPad0:
                    ResetZoom();
                    return true;
            }
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }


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
        FlushPendingLayout();
        if (playbackPositionSeconds == seconds)
            return;

        var previous = playbackPositionSeconds;
        playbackPositionSeconds = seconds;
        InvalidatePlaybackCursor(previous);
        InvalidatePlaybackCursor(seconds);
    }

    private void InvalidatePlaybackCursor(double? position)
    {
        if (position is not { } seconds || layoutModel.Rows.Count == 0)
            return;

        var scrollOffset = scrollBar.Visible ? scrollBar.Value : 0;
        foreach (var row in layoutModel.Rows)
        {
            if (seconds < row.ViewStartSeconds || seconds > row.ViewEndSeconds)
                continue;

            var x = WaveformTimelineLayout.TimeToX(row, seconds);
            var top = row.BarAreaBounds.Top - scrollOffset;
            var bottom = row.WaveformBounds.Bottom - scrollOffset;
            Invalidate(new Rectangle(x - 3, top, 7, Math.Max(1, bottom - top)));
        }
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
        FlushPendingLayout();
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
        // 保留中のリサイズがある場合は旧レイアウトで描かず、先に確定させる。
        // RebuildLayout が全体を無効化するため、部分描画でも新レイアウトで全面が描き直される。
        FlushPendingLayout();
        base.OnPaint(e);
        e.Graphics.Clear(BackColor);

        var currentPeaks = peaks;
        if (currentPeaks is null || currentPeaks.Count == 0 || duration <= 0 || layoutModel.Rows.Count == 0)
        {
            e.Graphics.DrawString("Audio List または メニューから音源を読み込んでください", Font, GetBrush(UiTheme.TextMuted), 16, 16);
            return;
        }

        var scrollOffset = scrollBar.Visible ? scrollBar.Value : 0;
        var visibleTop = scrollOffset;
        var visibleBottom = scrollOffset + ClientSize.Height;

        foreach (var row in layoutModel.Rows)
        {
            if (row.RowBounds.Bottom < visibleTop || row.RowBounds.Top > visibleBottom)
                continue;

            var rowClientBounds = OffsetY(row.RowBounds, -scrollOffset);
            if (!rowClientBounds.IntersectsWith(e.ClipRectangle))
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

        var headerHeight = Math.Max(1, row.BarAreaBounds.Top - row.RowBounds.Top);
        var headerRect = new Rectangle(
            row.WaveformBounds.Left,
            row.RowBounds.Top - scrollOffset,
            row.WaveformBounds.Width,
            headerHeight);
        TextRenderer.DrawText(
            graphics,
            row.HeaderText,
            Font,
            headerRect,
            UiTheme.TextMuted,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        graphics.FillRectangle(GetBrush(UiTheme.WaveformCoreBackground), waveformRect);

        var overlapBg = GetBrush(UiTheme.WaveformOverlapBackground);
        if (leftOverlapRect.Width > 0)
            graphics.FillRectangle(overlapBg, leftOverlapRect);
        if (rightOverlapRect.Width > 0)
            graphics.FillRectangle(overlapBg, rightOverlapRect);

        DrawOutOfRangeMask(graphics, row, waveformRect);

        var coreLeftX = WaveformTimelineLayout.TimeToX(row, row.CoreStartSeconds);
        var coreRightX = WaveformTimelineLayout.TimeToX(row, row.CoreEndSeconds);
        var boundaryPen = GetPen(UiTheme.WaveformBoundaryColor);
        if (coreLeftX > waveformRect.Left && coreLeftX < waveformRect.Right)
            graphics.DrawLine(boundaryPen, coreLeftX, barAreaRect.Top, coreLeftX, waveformRect.Bottom);
        if (coreRightX > waveformRect.Left && coreRightX < waveformRect.Right)
            graphics.DrawLine(boundaryPen, coreRightX, barAreaRect.Top, coreRightX, waveformRect.Bottom);

        DrawRowWaveform(graphics, row, waveformRect, currentPeaks);
        DrawRowPhonemeGuides(graphics, row, waveformRect);
        DrawRowSelection(graphics, row, waveformRect);
        DrawRowPhonemeBars(graphics, row, scrollOffset);
        DrawPlaybackCursor(graphics, row, barAreaRect.Top, waveformRect.Bottom);

        graphics.DrawRectangle(GetPen(UiTheme.WaveformBorder), waveformRect);
        var separatorY = row.RowBounds.Bottom - scrollOffset - 2;
        graphics.DrawLine(GetPen(UiTheme.WaveformRowSeparatorColor), row.WaveformBounds.Left, separatorY, row.WaveformBounds.Right, separatorY);
    }

    private void DrawOutOfRangeMask(Graphics graphics, TimelineRowLayout row, Rectangle waveformRect)
    {
        var outBrush = GetBrush(UiTheme.WaveformOutOfRangeBackground);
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
            UiTheme.WaveformLineFaintColor,
            UiTheme.WaveformLineColor,
            UiTheme.WaveformCenterLineColor,
            amplitudeScale);
    }

    private void DrawRowPhonemeGuides(Graphics graphics, TimelineRowLayout row, Rectangle waveformRect)
    {
        var normalPen = GetPen(UiTheme.PhonemeGuideColor, 1f);
        var selectedPen = GetPen(UiTheme.PhonemeGuideSelectedColor, 1.2f);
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

        graphics.FillRectangle(GetBrush(UiTheme.WaveformSelectionFillColor), startX, waveformRect.Top, width, waveformRect.Height);

        var edgePen = GetPen(UiTheme.WaveformSelectionEdgeColor, 1.5f);
        if (selectionStart >= row.ViewStartSeconds && selectionStart <= row.ViewEndSeconds)
            graphics.DrawLine(edgePen, startX, waveformRect.Top, startX, waveformRect.Bottom);
        if (selectionEnd >= row.ViewStartSeconds && selectionEnd <= row.ViewEndSeconds)
            graphics.DrawLine(edgePen, endX, waveformRect.Top, endX, waveformRect.Bottom);

        if (selectionStart >= row.CoreStartSeconds && selectionStart < row.CoreEndSeconds)
        {
            var durationMs = (selectionEnd - selectionStart) * 1000.0;
            var badgeText = $"{selectionStart:0.000}s - {selectionEnd:0.000}s ({durationMs:0}ms)";
            if (!string.Equals(cachedBadgeText, badgeText, StringComparison.Ordinal) || !ReferenceEquals(cachedBadgeFont, Font))
            {
                cachedBadgeText = badgeText;
                cachedBadgeFont = Font;
                cachedBadgeSize = TextRenderer.MeasureText(badgeText, Font);
            }

            var badgeSize = cachedBadgeSize;
            var badgeWidth = Math.Min(waveformRect.Width - 8, badgeSize.Width + 8);
            var badgeX = Math.Clamp(startX + 4, waveformRect.Left + 2, Math.Max(waveformRect.Left + 2, waveformRect.Right - badgeWidth - 2));
            var badgeRect = new Rectangle(badgeX, waveformRect.Top + 3, badgeWidth, Math.Max(16, badgeSize.Height + 2));
            graphics.FillRectangle(GetBrush(UiTheme.WaveformSelectionBadgeBackground), badgeRect);
            TextRenderer.DrawText(
                graphics,
                badgeText,
                Font,
                badgeRect,
                UiTheme.WaveformSelectionBadgeText,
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
                ? UiTheme.PhonemeBarDraggingColor
                : isSelected
                    ? UiTheme.PhonemeBarSelectedColor
                    : bar.Entry.IsBreath
                        ? UiTheme.PhonemeBarBreathColor
                        : UiTheme.PhonemeBarColor;
            var borderColor = isSelected || isDraggingTarget
                ? UiTheme.PhonemeBarSelectedBorderColor
                : bar.Entry.IsFavorite
                    ? UiTheme.PhonemeBarFavoriteBorderColor
                    : UiTheme.PhonemeBarBorderColor;

            graphics.FillRectangle(GetBrush(fillColor), rect);
            graphics.DrawRectangle(GetPen(borderColor, isSelected ? 1.5f : 1f), rect);

            if (bar.CueX is { } cueX && cueX >= rect.Left && cueX <= rect.Right)
                graphics.DrawLine(GetPen(UiTheme.PhonemeCueColor, 1f), cueX, rect.Top + 1, cueX, rect.Bottom - 1);

            if (rect.Width >= 14)
            {
                var text = bar.LabelText;
                var textRect = new Rectangle(rect.Left + 3, rect.Top + 1, Math.Max(1, rect.Width - 6), rect.Height - 2);
                TextRenderer.DrawText(
                    graphics,
                    text,
                    Font,
                    textRect,
                    UiTheme.TextPrimary,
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
        graphics.DrawLine(GetPen(UiTheme.PlaybackCursorColor, 1.5f), x, topY, x, bottomY);
    }

    private int MaximumScrollOffset => Math.Max(0, layoutModel.TotalHeight - ClientSize.Height);

    private void RebuildLayout()
    {
        resizeLayoutTimer.Stop();
        if (duration <= 0 || peaks is null || peaks.Count == 0)
        {
            // 音源がない状態の空表示は正当な表示のため、保留は残さない。
            layoutPending = false;
            layoutModel = WaveformTimelineModel.Empty;
            scrollBar.Visible = false;
            Invalidate();
            return;
        }

        if (ClientSize.Width <= 0 || ClientSize.Height <= 0)
        {
            // サイズが未確定の間は保留を消費せず、サイズが有効になった時点で
            // 再構築する（リサイズ、表示、描画のいずれかで確定する）。
            layoutPending = true;
            layoutModel = WaveformTimelineModel.Empty;
            scrollBar.Visible = false;
            Invalidate();
            return;
        }

        layoutPending = false;

        var metrics = WaveformTimelineMetrics.ForFontHeight(Font.Height, rowDurationSeconds, overlapSeconds);
        var activePhonemes = GetRenderPhonemes();

        var (built, needsScrollBar) = WaveformTimelineLayout.BuildForViewport(
            duration, activePhonemes, ClientSize.Width, ClientSize.Height, scrollBar.Width, metrics);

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
        FlushPendingLayout();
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
        Capture = true;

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
        FlushPendingLayout();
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
        FlushPendingLayout();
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
                RebuildLayoutForDragPreview();
                break;

            case InteractionMode.DraggingRightBoundary when dragTargetEntry is not null:
                dragPreviewStart = dragOriginalStart;
                dragPreviewEnd = Math.Clamp(currentTime, Math.Min(duration, dragOriginalStart + MinPhonemeDurationSeconds), duration);
                selectionStart = dragPreviewStart;
                selectionEnd = dragPreviewEnd;
                SelectionChanged?.Invoke(this, EventArgs.Empty);
                RebuildLayoutForDragPreview();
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
        FlushPendingLayout();
        var steps = e.Delta / 120;
        if (steps == 0)
            steps = Math.Sign(e.Delta);
        if (steps == 0)
            return;

        if ((ModifierKeys & Keys.Control) == Keys.Control)
        {
            var anchorTime = WaveformTimelineLayout.PointToTime(layoutModel, ToContentPoint(e.Location));
            ApplyRowDurationZoom(
                WaveformTimelineLayout.ComputeZoomedRowDuration(rowDurationSeconds, steps),
                anchorTime,
                e.Y);
            return;
        }

        if ((ModifierKeys & Keys.Shift) == Keys.Shift)
        {
            ZoomAmplitudeBySteps(steps);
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

    private void RebuildLayoutForDragPreview()
    {
        if (!double.IsNaN(lastDragLayoutStart)
            && dragPreviewStart == lastDragLayoutStart
            && dragPreviewEnd == lastDragLayoutEnd)
        {
            return;
        }

        if (!double.IsNaN(lastDragLayoutStart) && !DragPreviewLayoutChanged())
        {
            Invalidate();
            return;
        }

        lastDragLayoutStart = dragPreviewStart;
        lastDragLayoutEnd = dragPreviewEnd;
        RebuildLayout();
    }

    private bool DragPreviewLayoutChanged()
    {
        if (dragTargetEntry is null)
            return true;

        foreach (var other in phonemes)
        {
            if (other.Id == dragTargetEntry.Id)
                continue;

            var otherEnd = Math.Max(other.EndSeconds, other.StartSeconds);
            var overlapsNow = dragPreviewStart < otherEnd && other.StartSeconds < dragPreviewEnd;
            var overlappedBefore = lastDragLayoutStart < otherEnd && other.StartSeconds < lastDragLayoutEnd;
            if (overlapsNow != overlappedBefore)
                return true;
            if ((dragPreviewStart < other.StartSeconds) != (lastDragLayoutStart < other.StartSeconds))
                return true;
            if ((dragPreviewEnd < otherEnd) != (lastDragLayoutEnd < otherEnd))
                return true;
        }

        foreach (var row in layoutModel.Rows)
        {
            var bar = row.Bars.FirstOrDefault(candidate => candidate.Entry.Id == dragTargetEntry.Id);
            if (bar is null)
            {
                if (dragPreviewEnd >= row.ViewStartSeconds && dragPreviewStart <= row.ViewEndSeconds)
                    return true;
                continue;
            }

            var newX1 = WaveformTimelineLayout.TimeToX(row, Math.Clamp(dragPreviewStart, row.ViewStartSeconds, row.ViewEndSeconds));
            var newX2 = WaveformTimelineLayout.TimeToX(row, Math.Clamp(dragPreviewEnd, row.ViewStartSeconds, row.ViewEndSeconds));
            var oldX1 = WaveformTimelineLayout.TimeToX(row, bar.ClippedStartSeconds);
            var oldX2 = WaveformTimelineLayout.TimeToX(row, bar.ClippedEndSeconds);
            if (newX1 != oldX1 || newX2 != oldX2)
                return true;

            var clampedCue = Math.Clamp(dragTargetEntry.CueSeconds, dragPreviewStart, dragPreviewEnd);
            int? newCueX = clampedCue >= row.ViewStartSeconds && clampedCue <= row.ViewEndSeconds
                ? WaveformTimelineLayout.TimeToX(row, clampedCue)
                : null;
            if (newCueX != bar.CueX)
                return true;
        }

        return false;
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture && interactionMode != InteractionMode.None)
        {
            var wasBoundaryDrag = interactionMode is InteractionMode.DraggingLeftBoundary or InteractionMode.DraggingRightBoundary;
            ResetInteraction();
            if (wasBoundaryDrag)
                RebuildLayout();
        }
    }

    private void ResetInteraction()
    {
        interactionMode = InteractionMode.None;
        hasDragged = false;
        dragTargetEntry = null;
        lastDragLayoutStart = double.NaN;
        lastDragLayoutEnd = double.NaN;
        if (Capture)
            Capture = false;
        Cursor = Cursors.Default;
    }

    private Point ToContentPoint(Point clientPoint) =>
        new(clientPoint.X, clientPoint.Y + (scrollBar.Visible ? scrollBar.Value : 0));

    private static Rectangle OffsetY(Rectangle rect, int deltaY) =>
        new(rect.X, rect.Y + deltaY, rect.Width, rect.Height);
}
