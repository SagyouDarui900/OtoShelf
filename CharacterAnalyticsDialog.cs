using System.Drawing.Drawing2D;
using OnsoDb.Audio;
using OnsoDb.Models;

namespace OnsoDb;

public sealed class CharacterAnalyticsDialog : Form
{
    private readonly OnsoProject project;
    private readonly CheckBox favoritesOnlyBox = new() { Text = "★ お気に入りのみ（高品質候補）", AutoSize = true };
    private readonly ComboBox vowelBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110 };
    private readonly ComboBox sourceBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
    private readonly Button pitchTabButton = new() { Text = "音域分析 (音階・KDE)", AutoSize = true };
    private readonly Button durationTabButton = new() { Text = "音節長分析 (ms・BPM)", AutoSize = true };

    private readonly ComboBox pitchModeBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 140 };
    private readonly ComboBox pitchBinBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 80 };
    private readonly CheckBox showKdeBox = new() { Text = "KDE曲線を重ねる", AutoSize = true, Checked = true };
    private readonly Label pitchSummaryLabel = new() { Dock = DockStyle.Top, Height = 44, ForeColor = UiTheme.TextPrimary, Padding = new Padding(4) };
    private readonly AnalyticsChartPanel pitchChart = new() { Dock = DockStyle.Fill };

    private readonly ComboBox durationMaxBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 130 };
    private readonly ComboBox durationBinBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 76 };
    private readonly NumericUpDown bpmBox = new() { Minimum = 30, Maximum = 300, Value = 120, Width = 74 };
    private readonly Label durationSummaryLabel = new() { Dock = DockStyle.Top, Height = 44, ForeColor = UiTheme.TextPrimary, Padding = new Padding(4) };
    private readonly AnalyticsChartPanel durationChart = new() { Dock = DockStyle.Fill };
    private readonly DataGridView bpmCoverageGrid = new()
    {
        Dock = DockStyle.Bottom,
        Height = 152,
        ReadOnly = true,
        AllowUserToAddRows = false,
        AllowUserToDeleteRows = false,
        RowHeadersVisible = false,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect
    };

    private readonly Panel pitchPage = new() { Dock = DockStyle.Fill, BackColor = UiTheme.AppBackground };
    private readonly Panel durationPage = new() { Dock = DockStyle.Fill, BackColor = UiTheme.AppBackground, Visible = false };

    public CharacterAnalyticsDialog(OnsoProject project)
    {
        ArgumentNullException.ThrowIfNull(project);
        this.project = project;

        UiControlHelpers.ApplyAppIcon(this);
        Text = string.IsNullOrWhiteSpace(project.Name)
            ? "キャラクター分析 (音域・音節長)"
            : $"キャラクター分析 - {project.Name}";
        Width = 960;
        Height = 680;
        MinimumSize = new Size(760, 520);
        StartPosition = FormStartPosition.CenterParent;
        BackColor = UiTheme.AppBackground;
        ForeColor = UiTheme.TextPrimary;
        Font = new Font("Yu Gothic UI", 9F);

        BuildUi();
        RefreshAnalytics();
    }

    private sealed record SourceChoice(string? Path, string Label)
    {
        public override string ToString() => Label;
    }

    private sealed record BinChoice(int Value, string Label)
    {
        public override string ToString() => Label;
    }

    private sealed record DurationLimitChoice(double? MaxMs, string Label)
    {
        public override string ToString() => Label;
    }

    private void BuildUi()
    {
        var filterBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            BackColor = UiTheme.SurfacePanel,
            Padding = new Padding(10, 8, 10, 6)
        };

        favoritesOnlyBox.ForeColor = UiTheme.TextPrimary;
        favoritesOnlyBox.CheckedChanged += (_, _) => RefreshAnalytics();

        vowelBox.Items.AddRange(["すべて", "a", "i", "u", "e", "o", "ん/他"]);
        vowelBox.SelectedIndex = 0;
        StyleComboBox(vowelBox);
        vowelBox.SelectedIndexChanged += (_, _) => RefreshAnalytics();

        sourceBox.Items.Add(new SourceChoice(null, "すべての音源"));
        foreach (var source in project.AudioSources)
        {
            var path = string.IsNullOrWhiteSpace(source.ResolvedPath) ? source.OriginalPath : source.ResolvedPath;
            if (string.IsNullOrWhiteSpace(path))
                continue;
            var label = string.IsNullOrWhiteSpace(source.FileName) ? Path.GetFileName(path) : source.FileName;
            sourceBox.Items.Add(new SourceChoice(path, label));
        }
        sourceBox.SelectedIndex = 0;
        StyleComboBox(sourceBox);
        sourceBox.SelectedIndexChanged += (_, _) => RefreshAnalytics();

        StyleButton(pitchTabButton, active: true);
        StyleButton(durationTabButton, active: false);
        pitchTabButton.Click += (_, _) => SwitchView(showPitch: true);
        durationTabButton.Click += (_, _) => SwitchView(showPitch: false);

        filterBar.Controls.Add(pitchTabButton);
        filterBar.Controls.Add(durationTabButton);
        filterBar.Controls.Add(favoritesOnlyBox);
        filterBar.Controls.Add(CreateMutedLabel("母音"));
        filterBar.Controls.Add(vowelBox);
        filterBar.Controls.Add(CreateMutedLabel("音源"));
        filterBar.Controls.Add(sourceBox);

        BuildPitchPage();
        BuildDurationPage();

        var contentHost = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.AppBackground, Padding = new Padding(10, 6, 10, 10) };
        contentHost.Controls.Add(durationPage);
        contentHost.Controls.Add(pitchPage);

        Controls.Add(contentHost);
        Controls.Add(filterBar);
    }

    private void BuildPitchPage()
    {
        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            BackColor = UiTheme.SurfaceElevated,
            Padding = new Padding(8, 6, 8, 6)
        };

        pitchModeBox.Items.AddRange(["MIDIセント (ヒストグラム)", "半音ノートごと"]);
        pitchModeBox.SelectedIndex = 0;
        StyleComboBox(pitchModeBox);
        pitchModeBox.SelectedIndexChanged += (_, _) =>
        {
            pitchBinBox.Enabled = pitchModeBox.SelectedIndex == 0;
            RefreshAnalytics();
        };

        pitchBinBox.Items.AddRange([
            new BinChoice(8, "8"),
            new BinChoice(24, "24"),
            new BinChoice(60, "60"),
            new BinChoice(120, "120")
        ]);
        pitchBinBox.SelectedIndex = 1;
        StyleComboBox(pitchBinBox);
        pitchBinBox.SelectedIndexChanged += (_, _) => RefreshAnalytics();

        showKdeBox.ForeColor = UiTheme.TextPrimary;
        showKdeBox.CheckedChanged += (_, _) => RefreshAnalytics();

        toolbar.Controls.Add(CreateMutedLabel("表示"));
        toolbar.Controls.Add(pitchModeBox);
        toolbar.Controls.Add(CreateMutedLabel("Bin数"));
        toolbar.Controls.Add(pitchBinBox);
        toolbar.Controls.Add(showKdeBox);

        pitchPage.Controls.Add(pitchChart);
        pitchPage.Controls.Add(pitchSummaryLabel);
        pitchPage.Controls.Add(toolbar);
    }

    private void BuildDurationPage()
    {
        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            BackColor = UiTheme.SurfaceElevated,
            Padding = new Padding(8, 6, 8, 6)
        };

        durationMaxBox.Items.AddRange([
            new DurationLimitChoice(800.0, "0 - 800 ms (標準)"),
            new DurationLimitChoice(1500.0, "0 - 1500 ms"),
            new DurationLimitChoice(null, "全範囲 (自動)")
        ]);
        durationMaxBox.SelectedIndex = 0;
        StyleComboBox(durationMaxBox);
        durationMaxBox.SelectedIndexChanged += (_, _) => RefreshAnalytics();

        durationBinBox.Items.AddRange([
            new BinChoice(16, "16"),
            new BinChoice(24, "24"),
            new BinChoice(32, "32")
        ]);
        durationBinBox.SelectedIndex = 0;
        StyleComboBox(durationBinBox);
        durationBinBox.SelectedIndexChanged += (_, _) => RefreshAnalytics();

        bpmBox.BackColor = UiTheme.InputBackground;
        bpmBox.ForeColor = UiTheme.TextPrimary;
        bpmBox.BorderStyle = BorderStyle.FixedSingle;
        bpmBox.ValueChanged += (_, _) => RefreshAnalytics();

        toolbar.Controls.Add(CreateMutedLabel("表示範囲"));
        toolbar.Controls.Add(durationMaxBox);
        toolbar.Controls.Add(CreateMutedLabel("Bin数"));
        toolbar.Controls.Add(durationBinBox);
        toolbar.Controls.Add(CreateMutedLabel("想定BPM"));
        toolbar.Controls.Add(bpmBox);

        StyleBpmGrid();
        durationPage.Controls.Add(durationChart);
        durationPage.Controls.Add(bpmCoverageGrid);
        durationPage.Controls.Add(durationSummaryLabel);
        durationPage.Controls.Add(toolbar);
    }

    private void StyleBpmGrid()
    {
        bpmCoverageGrid.BackgroundColor = UiTheme.GridBackground;
        bpmCoverageGrid.GridColor = UiTheme.GridLine;
        bpmCoverageGrid.BorderStyle = BorderStyle.FixedSingle;
        bpmCoverageGrid.EnableHeadersVisualStyles = false;
        bpmCoverageGrid.ColumnHeadersDefaultCellStyle.BackColor = UiTheme.SurfaceElevated;
        bpmCoverageGrid.ColumnHeadersDefaultCellStyle.ForeColor = UiTheme.TextPrimary;
        bpmCoverageGrid.DefaultCellStyle.BackColor = UiTheme.GridBackground;
        bpmCoverageGrid.DefaultCellStyle.ForeColor = UiTheme.TextPrimary;
        bpmCoverageGrid.DefaultCellStyle.SelectionBackColor = UiTheme.SelectionBackground;
        bpmCoverageGrid.DefaultCellStyle.SelectionForeColor = UiTheme.TextPrimary;

        bpmCoverageGrid.Columns.Add("NoteName", "音価");
        bpmCoverageGrid.Columns.Add("RequiredMs", "必要長さ (ms)");
        bpmCoverageGrid.Columns.Add("CoveredCount", "該当音素数");
        bpmCoverageGrid.Columns.Add("CoveragePercent", "カバー率");
    }

    private void SwitchView(bool showPitch)
    {
        pitchPage.Visible = showPitch;
        durationPage.Visible = !showPitch;
        StyleButton(pitchTabButton, active: showPitch);
        StyleButton(durationTabButton, active: !showPitch);
    }

    private void RefreshAnalytics()
    {
        var sourcePath = (sourceBox.SelectedItem as SourceChoice)?.Path;
        var vowel = vowelBox.SelectedItem?.ToString() ?? "すべて";
        var pitchBins = (pitchBinBox.SelectedItem as BinChoice)?.Value ?? 24;
        var durationBins = (durationBinBox.SelectedItem as BinChoice)?.Value ?? 16;
        var durationLimit = (durationMaxBox.SelectedItem as DurationLimitChoice)?.MaxMs;
        var bpm = (double)bpmBox.Value;

        var filter = new CharacterAnalyticsFilter(
            FavoritesOnly: favoritesOnlyBox.Checked,
            VowelFilter: vowel,
            SourceAudioPath: sourcePath,
            MaxDurationMs: durationLimit,
            PitchBinCount: pitchBins,
            DurationBinCount: durationBins,
            TargetBpm: bpm);

        var result = CharacterAnalytics.Analyze(project.Phonemes, filter);
        UpdatePitchView(result);
        UpdateDurationView(result, bpm);
    }

    private void UpdatePitchView(CharacterAnalyticsResult result)
    {
        var pitch = result.Pitch;
        if (pitch.AnalyzedCount == 0 || pitch.MinMidicent is null || pitch.MaxMidicent is null)
        {
            pitchSummaryLabel.Text = $"対象音素: {result.FilteredEntriesCount} 件 / ピッチデータなし（Audio Cut で「音程推定」または音素DB形式JSONを取り込むと音域を分析できます）";
            pitchChart.Clear("ピッチデータがありません");
            return;
        }

        pitchSummaryLabel.Text =
            $"対象音素: {result.FilteredEntriesCount} 件 (ピッチ有効: {pitch.AnalyzedCount} 件 / ★{result.FavoriteCount} 件)\n" +
            $"全音域: {CharacterAnalytics.FormatMidicentLabel(pitch.MinMidicent.Value)} ～ {CharacterAnalytics.FormatMidicentLabel(pitch.MaxMidicent.Value)}" +
            $"  |  実用音域(5-95%): {CharacterAnalytics.FormatMidicentLabel(pitch.PracticalLowMidicent!.Value)} ～ {CharacterAnalytics.FormatMidicentLabel(pitch.PracticalHighMidicent!.Value)}" +
            $"  |  中央値: {CharacterAnalytics.FormatMidicentLabel(pitch.MedianMidicent!.Value)}";

        var semitoneMode = pitchModeBox.SelectedIndex == 1;
        if (semitoneMode)
        {
            var bars = pitch.SemitoneBuckets
                .Select(bucket => new AnalyticsBar(
                    (bucket.MidiNote - 0.5) * 100.0,
                    (bucket.MidiNote + 0.5) * 100.0,
                    bucket.NoteName,
                    bucket.Count,
                    $"{bucket.NoteName} ({bucket.MidiNote * 100}c): {bucket.Count} 件"))
                .ToList();
            pitchChart.SetData(
                bars,
                showKdeBox.Checked ? pitch.KdeCurve : [],
                pitch.PracticalLowMidicent,
                pitch.PracticalHighMidicent,
                pitch.MedianMidicent,
                [],
                cent => WaveformTimelineLayout.FormatMidiNoteName(Math.Round(cent / 100.0)));
        }
        else
        {
            var bars = pitch.HistogramBins
                .Select(bin => new AnalyticsBar(
                    bin.StartMidicent,
                    bin.EndMidicent,
                    bin.Label,
                    bin.Count,
                    $"{Math.Round(bin.StartMidicent):0}～{Math.Round(bin.EndMidicent):0}c ({bin.Label}): {bin.Count} 件"))
                .ToList();
            pitchChart.SetData(
                bars,
                showKdeBox.Checked ? pitch.KdeCurve : [],
                pitch.PracticalLowMidicent,
                pitch.PracticalHighMidicent,
                pitch.MedianMidicent,
                [],
                cent => $"{WaveformTimelineLayout.FormatMidiNoteName(Math.Round(cent / 100.0))} ({Math.Round(cent / 100.0) * 100:0})");
        }
    }

    private void UpdateDurationView(CharacterAnalyticsResult result, double bpm)
    {
        var dur = result.Duration;
        if (dur.AnalyzedCount == 0 || dur.MedianMs is null)
        {
            durationSummaryLabel.Text = $"対象音素: {result.FilteredEntriesCount} 件 / 有効な音節長データがありません";
            durationChart.Clear("音節長データがありません");
            bpmCoverageGrid.Rows.Clear();
            return;
        }

        var aboveNote = dur.AboveDisplayMaxCount > 0
            ? $"  (※ {dur.DisplayMaxMs:0}ms超: {dur.AboveDisplayMaxCount}件)"
            : string.Empty;
        durationSummaryLabel.Text =
            $"対象音素: {dur.AnalyzedCount} 件  |  最小: {dur.MinMs:0.0} ms  |  中央値: {dur.MedianMs:0.0} ms  |  平均: {dur.AverageMs:0.0} ms  |  90%点: {dur.Percentile90Ms:0.0} ms  |  最大: {dur.MaxMs:0.0} ms{aboveNote}";

        var bars = dur.HistogramBins
            .Select(bin => new AnalyticsBar(
                bin.StartMs,
                bin.EndMs,
                $"{bin.StartMs:0}ms",
                bin.Count,
                $"{bin.StartMs:0} ～ {bin.EndMs:0} ms: {bin.Count} 件"))
            .ToList();

        var quarterMs = 60000.0 / bpm;
        var guides = new[]
        {
            new AnalyticsGuideLine(quarterMs * 0.5, $"8分 ({quarterMs * 0.5:0}ms)", Color.FromArgb(244, 180, 74)),
            new AnalyticsGuideLine(quarterMs, $"4分 ({quarterMs:0}ms)", Color.FromArgb(56, 211, 153))
        };

        durationChart.SetData(
            bars,
            [],
            null,
            null,
            dur.MedianMs,
            guides,
            ms => $"{ms:0}ms");

        bpmCoverageGrid.Rows.Clear();
        foreach (var row in dur.BpmCoverages)
        {
            bpmCoverageGrid.Rows.Add(
                row.NoteName,
                $"{row.RequiredMs:0.0} ms",
                $"{row.CoveredCount} / {dur.AnalyzedCount}",
                $"{row.CoveragePercent:0.0}%");
        }
    }

    private static Label CreateMutedLabel(string text) => new()
    {
        Text = text,
        AutoSize = true,
        ForeColor = UiTheme.TextMuted,
        Padding = new Padding(8, 6, 0, 0)
    };

    private static void StyleButton(Button button, bool active)
    {
        button.FlatStyle = FlatStyle.Flat;
        button.ForeColor = UiTheme.TextPrimary;
        button.BackColor = active ? UiTheme.NavActiveButton : UiTheme.ButtonBackground;
        button.Padding = new Padding(8, 2, 8, 2);
        button.FlatAppearance.BorderSize = 1;
        button.FlatAppearance.BorderColor = active ? UiTheme.PrimaryButtonBorder : UiTheme.ButtonBorder;
        button.Cursor = Cursors.Hand;
    }

    private static void StyleComboBox(ComboBox box)
    {
        box.BackColor = UiTheme.InputBackground;
        box.ForeColor = UiTheme.TextPrimary;
        box.FlatStyle = FlatStyle.Flat;
    }

    private sealed record AnalyticsBar(double Start, double End, string Label, int Count, string Tooltip);
    private sealed record AnalyticsGuideLine(double Value, string Label, Color Color);

    private sealed class AnalyticsChartPanel : Panel
    {
        private readonly ToolTip hoverTip = new();
        private IReadOnlyList<AnalyticsBar> bars = [];
        private IReadOnlyList<KdePoint> kdeCurve = [];
        private IReadOnlyList<AnalyticsGuideLine> guideLines = [];
        private double? rangeBandLow;
        private double? rangeBandHigh;
        private double? medianValue;
        private Func<double, string> formatAxisValue = v => $"{v:0}";
        private string emptyMessage = string.Empty;
        private string lastHoverText = string.Empty;

        public AnalyticsChartPanel()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = UiTheme.GridBackground;
        }

        public void Clear(string message)
        {
            bars = [];
            kdeCurve = [];
            guideLines = [];
            rangeBandLow = null;
            rangeBandHigh = null;
            medianValue = null;
            emptyMessage = message;
            Invalidate();
        }

        public void SetData(
            IReadOnlyList<AnalyticsBar> newBars,
            IReadOnlyList<KdePoint> newKde,
            double? bandLow,
            double? bandHigh,
            double? median,
            IReadOnlyList<AnalyticsGuideLine> guides,
            Func<double, string> axisFormatter)
        {
            bars = newBars;
            kdeCurve = newKde;
            rangeBandLow = bandLow;
            rangeBandHigh = bandHigh;
            medianValue = median;
            guideLines = guides;
            formatAxisValue = axisFormatter;
            emptyMessage = string.Empty;
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (bars.Count == 0)
                return;

            var plot = GetPlotBounds();
            if (!plot.Contains(e.Location))
            {
                if (lastHoverText.Length > 0)
                {
                    lastHoverText = string.Empty;
                    hoverTip.SetToolTip(this, string.Empty);
                }
                return;
            }

            var xMin = bars[0].Start;
            var xMax = bars[^1].End;
            var span = Math.Max(1e-6, xMax - xMin);
            var ratio = (double)(e.X - plot.Left) / Math.Max(1, plot.Width);
            var targetX = xMin + ratio * span;
            var bar = bars.FirstOrDefault(b => targetX >= b.Start && targetX <= b.End) ?? bars[^1];
            if (!string.Equals(lastHoverText, bar.Tooltip, StringComparison.Ordinal))
            {
                lastHoverText = bar.Tooltip;
                hoverTip.SetToolTip(this, bar.Tooltip);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(UiTheme.GridBackground);

            var plot = GetPlotBounds();
            if (plot.Width <= 40 || plot.Height <= 40)
                return;

            if (bars.Count == 0)
            {
                TextRenderer.DrawText(
                    g,
                    emptyMessage,
                    Font,
                    plot,
                    UiTheme.TextMuted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                return;
            }

            var xMin = bars[0].Start;
            var xMax = bars[^1].End;
            var xSpan = Math.Max(1e-6, xMax - xMin);
            var maxCount = Math.Max(1, bars.Max(bar => bar.Count));

            if (rangeBandLow is { } low && rangeBandHigh is { } high && high > low)
            {
                var bandLeft = ValueToX(low, xMin, xSpan, plot);
                var bandRight = ValueToX(high, xMin, xSpan, plot);
                var clippedLeft = Math.Max(plot.Left, bandLeft);
                var clippedRight = Math.Min(plot.Right, bandRight);
                if (clippedRight > clippedLeft)
                {
                    using var bandBrush = new SolidBrush(Color.FromArgb(26, 79, 134, 247));
                    g.FillRectangle(bandBrush, clippedLeft, plot.Top, clippedRight - clippedLeft, plot.Height);
                }
            }

            using var gridPen = new Pen(UiTheme.GridLine, 1F);
            for (var step = 0; step <= 4; step++)
            {
                var y = plot.Bottom - plot.Height * step / 4;
                g.DrawLine(gridPen, plot.Left, y, plot.Right, y);
                var labelValue = (int)Math.Round(maxCount * step / 4.0);
                TextRenderer.DrawText(
                    g,
                    labelValue.ToString(),
                    Font,
                    new Rectangle(4, y - 8, plot.Left - 8, 16),
                    UiTheme.TextMuted,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            }

            using var barBrush = new SolidBrush(Color.FromArgb(190, 62, 132, 212));
            using var barBorderPen = new Pen(Color.FromArgb(140, 125, 185, 255), 1F);
            foreach (var bar in bars)
            {
                if (bar.Count <= 0)
                    continue;
                var left = ValueToX(bar.Start, xMin, xSpan, plot);
                var right = ValueToX(bar.End, xMin, xSpan, plot);
                var barWidth = Math.Max(2, right - left - 1);
                var height = (int)Math.Round(plot.Height * (bar.Count / (double)maxCount));
                var rect = new Rectangle(left, plot.Bottom - height, barWidth, height);
                g.FillRectangle(barBrush, rect);
                if (barWidth >= 5)
                    g.DrawRectangle(barBorderPen, rect);
            }

            if (kdeCurve.Count >= 2)
            {
                var maxDensity = kdeCurve.Max(pt => pt.Density);
                if (maxDensity > 0)
                {
                    var pts = kdeCurve
                        .Select(pt => new PointF(
                            plot.Left + (float)((pt.Midicent - xMin) / xSpan * plot.Width),
                            plot.Bottom - (float)(pt.Density / maxDensity * (plot.Height * 0.92))))
                        .ToArray();
                    using var kdePen = new Pen(Color.FromArgb(56, 211, 153), 2.2F);
                    g.DrawLines(kdePen, pts);
                }
            }

            if (medianValue is { } median && median >= xMin && median <= xMax)
                DrawVerticalGuide(g, plot, ValueToX(median, xMin, xSpan, plot), $"中央値: {formatAxisValue(median)}", Color.FromArgb(220, 230, 245), topOffset: 2);

            var guideOffset = 18;
            foreach (var guide in guideLines)
            {
                if (guide.Value < xMin || guide.Value > xMax)
                    continue;
                DrawVerticalGuide(g, plot, ValueToX(guide.Value, xMin, xSpan, plot), guide.Label, guide.Color, topOffset: guideOffset);
                guideOffset += 16;
            }

            using var axisPen = new Pen(UiTheme.GridLine, 1F);
            g.DrawRectangle(axisPen, plot);

            var tickCount = Math.Clamp(plot.Width / 95, 3, 10);
            for (var i = 0; i <= tickCount; i++)
            {
                var value = xMin + xSpan * i / tickCount;
                var x = plot.Left + plot.Width * i / tickCount;
                var text = formatAxisValue(value);
                TextRenderer.DrawText(
                    g,
                    text,
                    Font,
                    new Rectangle(x - 42, plot.Bottom + 4, 84, 22),
                    UiTheme.TextMuted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.Top);
            }
        }

        private Rectangle GetPlotBounds() =>
            new(52, 16, Math.Max(10, Width - 74), Math.Max(10, Height - 50));

        private static int ValueToX(double value, double min, double span, Rectangle plot) =>
            plot.Left + (int)Math.Round(Math.Clamp((value - min) / span, 0.0, 1.0) * plot.Width);

        private void DrawVerticalGuide(Graphics g, Rectangle plot, int x, string label, Color color, int topOffset)
        {
            using var pen = new Pen(color, 1.5F) { DashStyle = DashStyle.Dash };
            g.DrawLine(pen, x, plot.Top, x, plot.Bottom);
            TextRenderer.DrawText(
                g,
                label,
                Font,
                new Point(Math.Min(x + 4, Math.Max(plot.Left, plot.Right - 130)), plot.Top + topOffset),
                color);
        }
    }
}
