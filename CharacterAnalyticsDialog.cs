using System.Drawing.Drawing2D;
using OtoShelf.Audio;
using OtoShelf.Models;

namespace OtoShelf;

public sealed class CharacterAnalyticsDialog : Form
{
    private readonly OnsoProject project;
    private readonly AppSettings? settings;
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

    private readonly Button openComparisonButton = new() { Text = "比較プロジェクトを開く", AutoSize = true };
    private readonly Button clearComparisonButton = new() { Text = "比較を解除", AutoSize = true, Enabled = false };
    private readonly Label comparisonLabel = new() { AutoSize = true, ForeColor = UiTheme.TextMuted, Padding = new Padding(8, 6, 0, 0) };

    // 比較プロジェクトは読み取り専用で保持し、保存はしない。
    private OnsoProject? comparisonProject;
    private string comparisonName = string.Empty;
    private bool bpmGridHasComparisonColumns;

    // 集計結果のキャッシュ。フィルタと入力データの指紋が変わらない限り
    // 再集計（KDE計算を含む）を行わない。
    private AnalyticsCacheKey? cachedKey;
    private CharacterAnalyticsResult? cachedPrimaryResult;
    private CharacterComparisonResult? cachedComparisonResult;

    private readonly record struct AnalyticsCacheKey(
        CharacterAnalyticsFilter Filter,
        long PrimaryFingerprint,
        long ComparisonFingerprint,
        bool HasComparison);

    public CharacterAnalyticsDialog(OnsoProject project, AppSettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        this.project = project;
        this.settings = settings;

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
        Font = UiTheme.CreateFont();

        ApplyScaledDimensions();
        BuildUi();
        RefreshAnalytics();
    }

    protected override void Dispose(bool disposing)
    {
        var formFont = disposing ? Font : null;
        base.Dispose(disposing);
        formFont?.Dispose();
    }

    /// <summary>
    /// 要約ラベルの高さをUIフォントサイズへ連動させる。基準値はフォント9pt時の
    /// 従来値（比較なし44、比較あり62）で、倍率（フォントサイズ / 9）を掛ける。
    /// </summary>
    internal static int ComputeSummaryLabelHeight(bool hasComparison, double fontSize) =>
        UiTheme.ScaleDimension(hasComparison ? 62 : 44, fontSize);

    private void ApplyScaledDimensions()
    {
        var fontSize = UiTheme.BaseFontSize;
        pitchSummaryLabel.Height = ComputeSummaryLabelHeight(false, fontSize);
        durationSummaryLabel.Height = ComputeSummaryLabelHeight(false, fontSize);
        bpmCoverageGrid.Height = UiTheme.ScaleDimension(152, fontSize);
        vowelBox.Width = UiTheme.ScaleDimension(110, fontSize);
        sourceBox.Width = UiTheme.ScaleDimension(220, fontSize);
        pitchModeBox.Width = UiTheme.ScaleDimension(140, fontSize);
        pitchBinBox.Width = UiTheme.ScaleDimension(80, fontSize);
        durationMaxBox.Width = UiTheme.ScaleDimension(130, fontSize);
        durationBinBox.Width = UiTheme.ScaleDimension(76, fontSize);
        bpmBox.Width = UiTheme.ScaleDimension(74, fontSize);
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

        StyleButton(openComparisonButton, active: false);
        StyleButton(clearComparisonButton, active: false);
        openComparisonButton.Click += (_, _) => _ = OpenComparisonProjectAsync();
        clearComparisonButton.Click += (_, _) => ClearComparisonProject();

        filterBar.Controls.Add(pitchTabButton);
        filterBar.Controls.Add(durationTabButton);
        filterBar.Controls.Add(favoritesOnlyBox);
        filterBar.Controls.Add(CreateMutedLabel("母音"));
        filterBar.Controls.Add(vowelBox);
        filterBar.Controls.Add(CreateMutedLabel("音源"));
        filterBar.Controls.Add(sourceBox);
        filterBar.Controls.Add(openComparisonButton);
        filterBar.Controls.Add(clearComparisonButton);
        filterBar.Controls.Add(comparisonLabel);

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

    private async Task OpenComparisonProjectAsync()
    {
        using var dialog = new OpenFileDialog
        {
            Filter = "プロジェクトJSON (*.json)|*.json",
            Title = "比較プロジェクトを開く（読み取り専用）",
            InitialDirectory = settings is null
                ? null
                : UiControlHelpers.GetDialogInitialDirectory(settings, DialogDirectoryKind.Project)
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        if (settings is not null)
            UiControlHelpers.RememberDialogDirectoryAndSave(settings, DialogDirectoryKind.Project, dialog.FileName);

        openComparisonButton.Enabled = false;
        UseWaitCursor = true;
        ProjectLoadResult loadResult;
        try
        {
            var selectedFile = dialog.FileName;
            loadResult = await BackgroundWork.RunAsync(_ => ProjectFileStore.Load(selectedFile));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException or NotSupportedException or ArgumentException)
        {
            if (!IsDisposed)
                ErrorReporting.ShowError(this, "比較プロジェクトを読み込めませんでした", ex, "読み込みエラー");
            return;
        }
        finally
        {
            if (!IsDisposed)
            {
                UseWaitCursor = false;
                openComparisonButton.Enabled = true;
            }
        }

        if (IsDisposed)
            return;

        // 比較側は読み取り専用として保持し、保存しない。
        comparisonProject = loadResult.Project;
        comparisonName = string.IsNullOrWhiteSpace(loadResult.Project.Name)
            ? Path.GetFileNameWithoutExtension(dialog.FileName)
            : loadResult.Project.Name;
        comparisonLabel.Text = $"比較: {comparisonName}（音素 {comparisonProject.Phonemes.Count} 件・読み取り専用）";
        clearComparisonButton.Enabled = true;
        cachedKey = null;
        RefreshAnalytics();
    }

    private void ClearComparisonProject()
    {
        comparisonProject = null;
        comparisonName = string.Empty;
        comparisonLabel.Text = string.Empty;
        clearComparisonButton.Enabled = false;
        cachedKey = null;
        RefreshAnalytics();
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

        var key = new AnalyticsCacheKey(
            filter,
            ComputeEntriesFingerprint(project.Phonemes),
            comparisonProject is null ? 0 : ComputeEntriesFingerprint(comparisonProject.Phonemes),
            comparisonProject is not null);
        if (cachedKey != key || cachedPrimaryResult is null)
        {
            cachedKey = key;
            if (comparisonProject is not null)
            {
                cachedComparisonResult = CharacterAnalytics.Compare(project.Phonemes, comparisonProject.Phonemes, filter);
                cachedPrimaryResult = cachedComparisonResult.Primary;
            }
            else
            {
                cachedComparisonResult = null;
                cachedPrimaryResult = CharacterAnalytics.Analyze(project.Phonemes, filter);
            }
        }

        UpdatePitchView(cachedPrimaryResult, cachedComparisonResult);
        UpdateDurationView(cachedPrimaryResult, cachedComparisonResult, bpm);
    }

    /// <summary>
    /// 集計に影響する音素フィールドから指紋を作る。入力データが変わらない限り
    /// 同じ値になり、集計結果キャッシュが効く。集計自体より十分に安い計算である。
    /// </summary>
    private static long ComputeEntriesFingerprint(IReadOnlyList<PhonemeEntry> entries)
    {
        var hash = unchecked((long)14695981039346656037UL);
        void Mix(long value)
        {
            for (var shift = 0; shift < 64; shift += 8)
            {
                hash ^= (value >> shift) & 0xFF;
                hash = unchecked(hash * 1099511628211L);
            }
        }

        Mix(entries.Count);
        foreach (var entry in entries)
        {
            Mix(BitConverter.DoubleToInt64Bits(entry.StartSeconds));
            Mix(BitConverter.DoubleToInt64Bits(entry.EndSeconds));
            Mix(entry.PitchHz.HasValue ? BitConverter.DoubleToInt64Bits(entry.PitchHz.Value) : long.MinValue);
            Mix(entry.PitchMidi.HasValue ? BitConverter.DoubleToInt64Bits(entry.PitchMidi.Value) : long.MinValue);
            Mix(entry.NativeMidicent.HasValue ? BitConverter.DoubleToInt64Bits(entry.NativeMidicent.Value) : long.MinValue);
            Mix(entry.IsFavorite ? 1 : 0);
            Mix(entry.Vowel?.GetHashCode() ?? 0);
            Mix(entry.SourceAudioPath?.GetHashCode() ?? 0);
        }

        return hash;
    }

    private void UpdatePitchView(CharacterAnalyticsResult result, CharacterComparisonResult? comparison)
    {
        var pitch = result.Pitch;
        var comparisonPitch = comparison?.Comparison.Pitch;
        var hasPrimaryPitch = pitch.AnalyzedCount > 0 && pitch.MinMidicent is not null && pitch.MaxMidicent is not null;
        var hasComparisonPitch = comparisonPitch is { AnalyzedCount: > 0, MinMidicent: not null, MaxMidicent: not null };

        if (!hasPrimaryPitch && !hasComparisonPitch)
        {
            pitchSummaryLabel.Text = $"対象音素: {result.FilteredEntriesCount} 件 / ピッチデータなし（Audio Cut で「音程推定」または音素DB形式JSONを取り込むと音域を分析できます）";
            pitchSummaryLabel.Height = ComputeSummaryLabelHeight(false, UiTheme.BaseFontSize);
            pitchChart.Clear("ピッチデータがありません");
            return;
        }

        var summary = hasPrimaryPitch
            ? $"対象音素: {result.FilteredEntriesCount} 件 (ピッチ有効: {pitch.AnalyzedCount} 件 / ★{result.FavoriteCount} 件)\n" +
              $"全音域: {CharacterAnalytics.FormatMidicentLabel(pitch.MinMidicent!.Value)} ～ {CharacterAnalytics.FormatMidicentLabel(pitch.MaxMidicent!.Value)}" +
              $"  |  実用音域(5-95%): {CharacterAnalytics.FormatMidicentLabel(pitch.PracticalLowMidicent!.Value)} ～ {CharacterAnalytics.FormatMidicentLabel(pitch.PracticalHighMidicent!.Value)}" +
              $"  |  中央値: {CharacterAnalytics.FormatMidicentLabel(pitch.MedianMidicent!.Value)}"
            : $"対象音素: {result.FilteredEntriesCount} 件 / 本プロジェクトはピッチデータなし";
        if (comparison is not null)
        {
            summary += hasComparisonPitch
                ? $"\n比較「{comparisonName}」: 全音域 {CharacterAnalytics.FormatMidicentLabel(comparisonPitch!.MinMidicent!.Value)} ～ {CharacterAnalytics.FormatMidicentLabel(comparisonPitch.MaxMidicent!.Value)}" +
                  $"  |  実用音域(5-95%): {CharacterAnalytics.FormatMidicentLabel(comparisonPitch.PracticalLowMidicent!.Value)} ～ {CharacterAnalytics.FormatMidicentLabel(comparisonPitch.PracticalHighMidicent!.Value)}" +
                  $"  |  中央値: {CharacterAnalytics.FormatMidicentLabel(comparisonPitch.MedianMidicent!.Value)}" +
                  (comparison.MedianDifferenceMidicent is { } difference
                      ? $"（中央値の差 {difference:+0;-0;0}c）"
                      : string.Empty) +
                  (comparison.PracticalRangeOverlapPercent is { } overlap
                      ? $"  |  実用音域の重なり: {overlap:0.0}%"
                      : string.Empty)
                : $"\n比較「{comparisonName}」: ピッチデータなし";
        }

        pitchSummaryLabel.Text = summary;
        pitchSummaryLabel.Height = ComputeSummaryLabelHeight(comparison is not null, UiTheme.BaseFontSize);

        // 棒グラフはピッチデータのある側（本プロジェクト優先）の分布を表示し、
        // 比較時は両プロジェクトのKDE曲線を共通範囲で重ねる。
        var barSource = hasPrimaryPitch ? pitch : comparisonPitch!;
        var semitoneMode = pitchModeBox.SelectedIndex == 1;
        List<AnalyticsBar> bars;
        Func<double, string> axisFormatter;
        if (semitoneMode)
        {
            bars = barSource.SemitoneBuckets
                .Select(bucket => new AnalyticsBar(
                    (bucket.MidiNote - 0.5) * 100.0,
                    (bucket.MidiNote + 0.5) * 100.0,
                    bucket.NoteName,
                    bucket.Count,
                    $"{bucket.NoteName} ({bucket.MidiNote * 100}c): {bucket.Count} 件"))
                .ToList();
            axisFormatter = cent => WaveformTimelineLayout.FormatMidiNoteName(Math.Round(cent / 100.0));
        }
        else
        {
            bars = barSource.HistogramBins
                .Select(bin => new AnalyticsBar(
                    bin.StartMidicent,
                    bin.EndMidicent,
                    bin.Label,
                    bin.Count,
                    $"{Math.Round(bin.StartMidicent):0}～{Math.Round(bin.EndMidicent):0}c ({bin.Label}): {bin.Count} 件"))
                .ToList();
            axisFormatter = cent => $"{WaveformTimelineLayout.FormatMidiNoteName(Math.Round(cent / 100.0))} ({Math.Round(cent / 100.0) * 100:0})";
        }

        var showKde = showKdeBox.Checked;
        pitchChart.SetData(
            bars,
            showKde ? (comparison?.PrimaryKdeOnSharedRange ?? pitch.KdeCurve) : [],
            hasPrimaryPitch ? pitch.PracticalLowMidicent : null,
            hasPrimaryPitch ? pitch.PracticalHighMidicent : null,
            hasPrimaryPitch ? pitch.MedianMidicent : null,
            [],
            axisFormatter,
            comparisonKde: showKde && comparison is not null ? comparison.ComparisonKdeOnSharedRange : null,
            comparisonMedian: hasComparisonPitch ? comparisonPitch!.MedianMidicent : null,
            xRange: comparison is not null && (hasPrimaryPitch || hasComparisonPitch)
                ? (comparison.SharedRangeMinMidicent, comparison.SharedRangeMaxMidicent)
                : null,
            primaryLegend: comparison is not null && hasPrimaryPitch ? "本プロジェクト" : null,
            comparisonLegend: comparison is not null && hasComparisonPitch ? $"比較: {comparisonName}" : null);
    }

    private void UpdateDurationView(CharacterAnalyticsResult result, CharacterComparisonResult? comparison, double bpm)
    {
        var dur = result.Duration;
        EnsureBpmGridColumns(comparison is not null);
        if (dur.AnalyzedCount == 0 || dur.MedianMs is null)
        {
            durationSummaryLabel.Text = $"対象音素: {result.FilteredEntriesCount} 件 / 有効な音節長データがありません";
            durationSummaryLabel.Height = ComputeSummaryLabelHeight(false, UiTheme.BaseFontSize);
            durationChart.Clear("音節長データがありません");
            bpmCoverageGrid.Rows.Clear();
            return;
        }

        var aboveNote = dur.AboveDisplayMaxCount > 0
            ? $"  (※ {dur.DisplayMaxMs:0}ms超: {dur.AboveDisplayMaxCount}件)"
            : string.Empty;
        var summary =
            $"対象音素: {dur.AnalyzedCount} 件  |  最小: {dur.MinMs:0.0} ms  |  中央値: {dur.MedianMs:0.0} ms  |  平均: {dur.AverageMs:0.0} ms  |  90%点: {dur.Percentile90Ms:0.0} ms  |  最大: {dur.MaxMs:0.0} ms{aboveNote}";
        var comparisonDuration = comparison?.Comparison.Duration;
        if (comparison is not null)
        {
            summary += comparisonDuration is { AnalyzedCount: > 0, MedianMs: not null }
                ? $"\n比較「{comparisonName}」: 対象 {comparisonDuration.AnalyzedCount} 件  |  中央値: {comparisonDuration.MedianMs:0.0} ms  |  平均: {comparisonDuration.AverageMs:0.0} ms  |  90%点: {comparisonDuration.Percentile90Ms:0.0} ms  |  最大: {comparisonDuration.MaxMs:0.0} ms"
                : $"\n比較「{comparisonName}」: 有効な音節長データがありません";
        }

        durationSummaryLabel.Text = summary;
        durationSummaryLabel.Height = ComputeSummaryLabelHeight(comparison is not null, UiTheme.BaseFontSize);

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
            new AnalyticsGuideLine(quarterMs * 0.5, $"8分 ({quarterMs * 0.5:0}ms)", UiTheme.ChartComparisonColor),
            new AnalyticsGuideLine(quarterMs, $"4分 ({quarterMs:0}ms)", UiTheme.ChartPrimaryColor)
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
        if (comparison is not null && comparisonDuration is not null)
        {
            foreach (var row in comparison.BpmRows)
            {
                bpmCoverageGrid.Rows.Add(
                    row.NoteName,
                    $"{row.RequiredMs:0.0} ms",
                    $"{row.PrimaryCoveredCount} / {dur.AnalyzedCount}",
                    $"{row.PrimaryCoveragePercent:0.0}%",
                    $"{row.ComparisonCoveredCount} / {comparisonDuration.AnalyzedCount}",
                    $"{row.ComparisonCoveragePercent:0.0}%");
            }
        }
        else
        {
            foreach (var row in dur.BpmCoverages)
            {
                bpmCoverageGrid.Rows.Add(
                    row.NoteName,
                    $"{row.RequiredMs:0.0} ms",
                    $"{row.CoveredCount} / {dur.AnalyzedCount}",
                    $"{row.CoveragePercent:0.0}%");
            }
        }
    }

    private void EnsureBpmGridColumns(bool hasComparison)
    {
        if (bpmGridHasComparisonColumns == hasComparison && bpmCoverageGrid.Columns.Count > 0)
            return;

        bpmGridHasComparisonColumns = hasComparison;
        bpmCoverageGrid.Columns.Clear();
        bpmCoverageGrid.Columns.Add("NoteName", "音価");
        bpmCoverageGrid.Columns.Add("RequiredMs", "必要長さ (ms)");
        bpmCoverageGrid.Columns.Add("CoveredCount", hasComparison ? "本プロジェクト該当数" : "該当音素数");
        bpmCoverageGrid.Columns.Add("CoveragePercent", hasComparison ? "本プロジェクトカバー率" : "カバー率");
        if (hasComparison)
        {
            bpmCoverageGrid.Columns.Add("ComparisonCoveredCount", "比較該当数");
            bpmCoverageGrid.Columns.Add("ComparisonCoveragePercent", "比較カバー率");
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
        button.Padding = new Padding(10, 4, 10, 4);
        button.Cursor = Cursors.Hand;
        UiControlHelpers.ApplyButtonMinimumSize(button);
        UiControlHelpers.AttachButtonFocusBorder(
            button,
            active ? UiTheme.PrimaryButtonBorder : UiTheme.ButtonBorder);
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
        private IReadOnlyList<KdePoint> comparisonKdeCurve = [];
        private IReadOnlyList<AnalyticsGuideLine> guideLines = [];
        private double? rangeBandLow;
        private double? rangeBandHigh;
        private double? medianValue;
        private double? comparisonMedianValue;
        private (double Min, double Max)? xRangeOverride;
        private string? primaryLegendText;
        private string? comparisonLegendText;
        private Func<double, string> formatAxisValue = v => $"{v:0}";
        private string emptyMessage = string.Empty;
        private string lastHoverText = string.Empty;

        public AnalyticsChartPanel()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = UiTheme.GridBackground;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                hoverTip.Dispose();

            base.Dispose(disposing);
        }

        public void Clear(string message)
        {
            bars = [];
            kdeCurve = [];
            comparisonKdeCurve = [];
            guideLines = [];
            rangeBandLow = null;
            rangeBandHigh = null;
            medianValue = null;
            comparisonMedianValue = null;
            xRangeOverride = null;
            primaryLegendText = null;
            comparisonLegendText = null;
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
            Func<double, string> axisFormatter,
            IReadOnlyList<KdePoint>? comparisonKde = null,
            double? comparisonMedian = null,
            (double Min, double Max)? xRange = null,
            string? primaryLegend = null,
            string? comparisonLegend = null)
        {
            bars = newBars;
            kdeCurve = newKde;
            comparisonKdeCurve = comparisonKde ?? [];
            rangeBandLow = bandLow;
            rangeBandHigh = bandHigh;
            medianValue = median;
            comparisonMedianValue = comparisonMedian;
            xRangeOverride = xRange;
            primaryLegendText = primaryLegend;
            comparisonLegendText = comparisonLegend;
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

            var (xMin, xMax) = GetXRange();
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

            var (xMin, xMax) = GetXRange();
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
                    using var bandBrush = new SolidBrush(UiTheme.ChartBandColor);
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

            using var barBrush = new SolidBrush(UiTheme.ChartBarColor);
            using var barBorderPen = new Pen(UiTheme.ChartBarBorderColor, 1F);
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

            // KDE曲線は2本とも同じ縦軸スケール（両曲線の最大密度）で描く。
            var maxDensity = Math.Max(
                kdeCurve.Count >= 2 ? kdeCurve.Max(pt => pt.Density) : 0,
                comparisonKdeCurve.Count >= 2 ? comparisonKdeCurve.Max(pt => pt.Density) : 0);
            if (maxDensity > 0)
            {
                DrawKdeCurve(g, plot, kdeCurve, xMin, xSpan, maxDensity, UiTheme.ChartPrimaryColor);
                DrawKdeCurve(g, plot, comparisonKdeCurve, xMin, xSpan, maxDensity, UiTheme.ChartComparisonColor);
            }

            if (medianValue is { } median && median >= xMin && median <= xMax)
                DrawVerticalGuide(g, plot, ValueToX(median, xMin, xSpan, plot), $"中央値: {formatAxisValue(median)}", UiTheme.ChartMedianColor, topOffset: 2);

            if (comparisonMedianValue is { } comparisonMedian && comparisonMedian >= xMin && comparisonMedian <= xMax)
                DrawVerticalGuide(g, plot, ValueToX(comparisonMedian, xMin, xSpan, plot), $"比較中央値: {formatAxisValue(comparisonMedian)}", UiTheme.ChartComparisonColor, topOffset: 34);

            if (primaryLegendText is not null || comparisonLegendText is not null)
                DrawLegend(g, plot);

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

        private (double Min, double Max) GetXRange() =>
            xRangeOverride is { } range && range.Max > range.Min
                ? range
                : (bars[0].Start, bars[^1].End);

        private static void DrawKdeCurve(
            Graphics g,
            Rectangle plot,
            IReadOnlyList<KdePoint> curve,
            double xMin,
            double xSpan,
            double maxDensity,
            Color color)
        {
            if (curve.Count < 2)
                return;
            var pts = curve
                .Select(pt => new PointF(
                    plot.Left + (float)((pt.Midicent - xMin) / xSpan * plot.Width),
                    plot.Bottom - (float)(pt.Density / maxDensity * (plot.Height * 0.92))))
                .ToArray();
            using var pen = new Pen(color, 2.2F);
            g.DrawLines(pen, pts);
        }

        private void DrawLegend(Graphics g, Rectangle plot)
        {
            var entries = new List<(string Text, Color Color)>();
            if (primaryLegendText is not null)
                entries.Add((primaryLegendText, UiTheme.ChartPrimaryColor));
            if (comparisonLegendText is not null)
                entries.Add((comparisonLegendText, UiTheme.ChartComparisonColor));
            if (entries.Count == 0)
                return;

            var textWidth = entries.Max(entry => TextRenderer.MeasureText(entry.Text, Font).Width);
            var boxWidth = textWidth + 34;
            var boxHeight = entries.Count * 18 + 8;
            var box = new Rectangle(plot.Right - boxWidth - 8, plot.Top + 8, boxWidth, boxHeight);
            using (var bg = new SolidBrush(UiTheme.ChartLegendBackground))
                g.FillRectangle(bg, box);
            using (var border = new Pen(UiTheme.GridLine))
                g.DrawRectangle(border, box);

            for (var i = 0; i < entries.Count; i++)
            {
                var y = box.Top + 8 + i * 18;
                using var pen = new Pen(entries[i].Color, 2.2F);
                g.DrawLine(pen, box.Left + 8, y + 7, box.Left + 26, y + 7);
                TextRenderer.DrawText(
                    g,
                    entries[i].Text,
                    Font,
                    new Rectangle(box.Left + 30, y, boxWidth - 34, 16),
                    UiTheme.TextPrimary,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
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
