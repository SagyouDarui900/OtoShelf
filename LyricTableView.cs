using System.Globalization;
using OtoShelf.Audio;
using OtoShelf.Models;

namespace OtoShelf;

/// <summary>
/// Lyric Table 画面。音素一覧の検索・表示・編集の UI と処理を持つ。
/// 選択時の音素読み込みや画面横断の更新はイベントで MainForm に依頼する。
/// </summary>
public sealed class LyricTableView : UserControl
{
    private readonly ProjectSession session;

    public event Action<bool>? ApplyFilterRequested;
    public event Action<PhonemeEntry>? EntrySelected;
    /// <summary>ダブルクリックや Space / Enter による試聴の依頼。行選択試聴の設定にかかわらず再生する。</summary>
    public event Action<PhonemeEntry>? EntryPreviewRequested;
    public event Action<PhonemeEntry>? GridEntryEdited;
    public event Action<EditorState>? PushUndoStateRequested;
    public event Action? UndoSnapshotRequested;
    public event Action? ProjectDirty;
    public event Action<string>? StatusMessage;
    public event Action? CommitLyricEditRequested;
    public event Action? LyricProgressRefreshRequested;

    public Func<EditorState>? CaptureStateProvider { get; set; }
    public Func<PhonemeEntry?>? SelectedEntryProvider { get; set; }

    private IWin32Window OwnerWindow => (IWin32Window?)FindForm() ?? this;

    public bool PhonemeTableDirty { get; set; } = true;

    public PhonemeEntry? SelectedGridEntry =>
        grid.SelectedRows.Count > 0 ? grid.SelectedRows[0].DataBoundItem as PhonemeEntry : null;

    public bool HasTextInputFocus => searchBox.Focused || fileNameSearch.Focused || vowelSearch.Focused
        || consonantSearch.Focused || prevVowelSearch.Focused || nextConsonantSearch.Focused;

    public LyricTableView(ProjectSession session)
    {
        this.session = session;
        Dock = DockStyle.Fill;
        BackColor = UiTheme.AppBackground;
        DoubleBuffered = true;
        filterDebounceTimer.Tick += (_, _) =>
        {
            filterDebounceTimer.Stop();
            if (!suppressFilterEvents)
                ApplyFilterRequested?.Invoke(false);
        };
        BuildUi();
    }

    private void BuildUi()
    {
        var filter = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = UiTheme.SurfacePanel,
            Padding = new Padding(4, 2, 4, 2)
        };
        var primaryFilterRow = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 3,
            RowCount = 1,
            BackColor = UiTheme.SurfacePanel,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        primaryFilterRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        primaryFilterRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        primaryFilterRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        primaryFilterRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var primaryActions = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            WrapContents = false,
            BackColor = UiTheme.SurfacePanel,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        var advancedFilterRow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, BackColor = UiTheme.SurfacePanel, Margin = Padding.Empty, Visible = false };
        UiControlHelpers.StyleInput(fileNameSearch);
        UiControlHelpers.StyleInput(vowelSearch);
        UiControlHelpers.StyleInput(consonantSearch);
        UiControlHelpers.StyleInput(prevVowelSearch);
        UiControlHelpers.StyleInput(nextConsonantSearch);
        UiControlHelpers.StyleInput(searchBox);
        phoneticAttributeBox.Items.AddRange([
            new PhoneticAttributeChoice(PhoneticAttributeFilter.All, "すべて"),
            new PhoneticAttributeChoice(PhoneticAttributeFilter.VoicedConsonant, "有声子音"),
            new PhoneticAttributeChoice(PhoneticAttributeFilter.VoicelessConsonant, "無声子音"),
            new PhoneticAttributeChoice(PhoneticAttributeFilter.DevoicedOnly, "無声化(子音のみ)"),
            new PhoneticAttributeChoice(PhoneticAttributeFilter.NasalAllophone, "「ん」異音"),
            new PhoneticAttributeChoice(PhoneticAttributeFilter.VowelOnly, "母音"),
            new PhoneticAttributeChoice(PhoneticAttributeFilter.Breath, "ブレス")
        ]);
        phoneticAttributeBox.SelectedIndex = 0;
        UiControlHelpers.StyleInput(phoneticAttributeBox);
        exactBox.ForeColor = UiTheme.TextPrimary;
        autoPlayTableBox.ForeColor = UiTheme.TextPrimary;
        autoPlayTableBox.Checked = session.Settings.AutoPlayOnTableSelect;
        autoPlayTableBox.CheckedChanged += (_, _) =>
        {
            if (suppressAutoPlaySettingsSave)
                return;
            session.Settings.AutoPlayOnTableSelect = autoPlayTableBox.Checked;
            try
            {
                AppSettingsStore.Save(session.Settings);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
            {
                AppLog.Write(AppLogCategories.Settings, ex, "行選択試聴設定を保存できませんでした");
            }
        };
        searchBox.Dock = DockStyle.Fill;
        searchBox.Margin = new Padding(4, 3, 4, 2);
        primaryFilterRow.Controls.Add(new Label { Text = "検索 (|| でOR)", AutoSize = true, ForeColor = UiTheme.TextMuted, Anchor = AnchorStyles.Left, Margin = new Padding(2, 0, 2, 0) }, 0, 0);
        primaryFilterRow.Controls.Add(searchBox, 1, 0);
        UiControlHelpers.AddButton(primaryActions, "検索", () => RequestFilterImmediate(true), primary: true);
        UiControlHelpers.AddButton(primaryActions, "クリア", ClearFilters);
        UiControlHelpers.AddButton(primaryActions, "現在モーラ候補", ShowMoraCandidates);
        UiControlHelpers.AddButton(primaryActions, "選択候補を割当", UseSelectedCandidate);
        var toggleAdvancedButton = new Button { Text = "詳細条件 ▾", AutoSize = true, Margin = new Padding(2, 1, 2, 1) };
        UiControlHelpers.StyleButton(toggleAdvancedButton);
        toggleAdvancedButton.Click += (_, _) =>
        {
            advancedFilterRow.Visible = !advancedFilterRow.Visible;
            toggleAdvancedButton.Text = advancedFilterRow.Visible ? "詳細条件 ▴" : "詳細条件 ▾";
        };
        primaryActions.Controls.Add(toggleAdvancedButton);
        primaryFilterRow.Controls.Add(primaryActions, 2, 0);

        advancedFilterRow.Controls.Add(new Label { Text = "ファイル名", AutoSize = true, ForeColor = UiTheme.TextMuted, Margin = Padding.Empty, Padding = new Padding(2, 5, 0, 0) });
        advancedFilterRow.Controls.Add(fileNameSearch);
        advancedFilterRow.Controls.Add(new Label { Text = "母音", AutoSize = true, ForeColor = UiTheme.TextMuted, Margin = Padding.Empty, Padding = new Padding(4, 5, 0, 0) });
        advancedFilterRow.Controls.Add(vowelSearch);
        advancedFilterRow.Controls.Add(new Label { Text = "子音", AutoSize = true, ForeColor = UiTheme.TextMuted, Margin = Padding.Empty, Padding = new Padding(4, 5, 0, 0) });
        advancedFilterRow.Controls.Add(consonantSearch);
        advancedFilterRow.Controls.Add(new Label { Text = "前母音", AutoSize = true, ForeColor = UiTheme.TextMuted, Margin = Padding.Empty, Padding = new Padding(4, 5, 0, 0) });
        advancedFilterRow.Controls.Add(prevVowelSearch);
        advancedFilterRow.Controls.Add(new Label { Text = "次子音", AutoSize = true, ForeColor = UiTheme.TextMuted, Margin = Padding.Empty, Padding = new Padding(4, 5, 0, 0) });
        advancedFilterRow.Controls.Add(nextConsonantSearch);
        advancedFilterRow.Controls.Add(new Label { Text = "属性", AutoSize = true, ForeColor = UiTheme.TextMuted, Margin = Padding.Empty, Padding = new Padding(4, 5, 0, 0) });
        advancedFilterRow.Controls.Add(phoneticAttributeBox);
        advancedFilterRow.Controls.Add(exactBox);
        advancedFilterRow.Controls.Add(autoPlayTableBox);
        UiControlHelpers.AddButton(advancedFilterRow, "候補解除", ClearCandidateFilter);
        var targetPitchLabel = new Label { Text = "目標ピッチ", AutoSize = true, ForeColor = UiTheme.TextMuted, Margin = Padding.Empty, Padding = new Padding(4, 5, 0, 0) };
        advancedFilterRow.Controls.Add(targetPitchLabel);
        UiControlHelpers.StyleInput(targetPitchBox);
        const string targetPitchHint = "現在モーラを歌わせたい音程（MIDIノート番号36〜84）。設定すると、目標に近い音程の音素が候補の上位に置かれます。原曲のピッチや耳コピMIDIの音程と見比べて設定してください。";
        targetPitchToolTip.SetToolTip(targetPitchLabel, targetPitchHint);
        targetPitchToolTip.SetToolTip(targetPitchBox, targetPitchHint);
        targetPitchBox.ValueChanged += (_, _) => UpdateTargetPitchNoteLabel();
        advancedFilterRow.Controls.Add(targetPitchBox);
        advancedFilterRow.Controls.Add(targetPitchNoteLabel);
        UiControlHelpers.AddButton(advancedFilterRow, "ピッチ設定", ApplyTargetPitch);
        UiControlHelpers.AddButton(advancedFilterRow, "ピッチ解除", ClearTargetPitch);
        UiControlHelpers.AddButton(advancedFilterRow, "英語の読み", OpenEnglishReadingDialog);
        filter.Controls.Add(primaryFilterRow, 0, 0);
        filter.Controls.Add(advancedFilterRow, 0, 1);

        searchBox.TextChanged += (_, _) => RequestFilterDebounced();
        fileNameSearch.TextChanged += (_, _) => RequestFilterDebounced();
        vowelSearch.TextChanged += (_, _) => RequestFilterDebounced();
        consonantSearch.TextChanged += (_, _) => RequestFilterDebounced();
        prevVowelSearch.TextChanged += (_, _) => RequestFilterDebounced();
        nextConsonantSearch.TextChanged += (_, _) => RequestFilterDebounced();
        phoneticAttributeBox.SelectedIndexChanged += (_, _) => RequestFilterDebounced();
        exactBox.CheckedChanged += (_, _) => RequestFilterDebounced();
        ConfigureGrid();
        grid.ReadOnly = false;
        grid.EditMode = DataGridViewEditMode.EditOnEnter;
        grid.BorderStyle = BorderStyle.None;
        grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        grid.BackgroundColor = UiTheme.GridBackground;
        grid.ForeColor = UiTheme.TextPrimary;
        grid.DefaultCellStyle.BackColor = UiTheme.GridBackground;
        grid.DefaultCellStyle.ForeColor = UiTheme.TextPrimary;
        grid.DefaultCellStyle.Padding = new Padding(4, 2, 4, 2);
        grid.DefaultCellStyle.SelectionBackColor = UiTheme.SelectionBackground;
        grid.DefaultCellStyle.SelectionForeColor = UiTheme.TextPrimary;
        grid.AlternatingRowsDefaultCellStyle.BackColor = UiTheme.GridAlternateRow;
        grid.AlternatingRowsDefaultCellStyle.ForeColor = UiTheme.TextPrimary;
        grid.AlternatingRowsDefaultCellStyle.SelectionBackColor = UiTheme.SelectionBackground;
        grid.AlternatingRowsDefaultCellStyle.SelectionForeColor = UiTheme.TextPrimary;
        grid.GridColor = UiTheme.GridLine;
        grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
        grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        grid.ColumnHeadersHeight = Math.Max(28, Font.Height + 13);
        grid.ColumnHeadersDefaultCellStyle.BackColor = UiTheme.GridHeaderBackground;
        grid.ColumnHeadersDefaultCellStyle.ForeColor = UiTheme.TextPrimary;
        grid.ColumnHeadersDefaultCellStyle.Padding = new Padding(4, 2, 4, 2);
        // 狭い列でヘッダー文字が折り返さないようにする。
        grid.ColumnHeadersDefaultCellStyle.WrapMode = DataGridViewTriState.False;
        grid.EnableHeadersVisualStyles = false;
        grid.CellFormatting += OnGridCellFormatting;
        grid.CellPainting += OnGridCellPainting;
        grid.CellToolTipTextNeeded += OnGridCellToolTipTextNeeded;
        grid.EditingControlShowing += OnGridEditingControlShowing;
        grid.ColumnWidthChanged += OnGridColumnWidthChanged;
        grid.ColumnHeaderMouseClick += OnGridColumnHeaderMouseClick;
        grid.CellMouseDown += OnGridCellMouseDown;
        grid.CellLeave += (_, _) =>
        {
            if (!grid.IsCurrentCellInEditMode)
                pendingGridEditBeforeState = null;
        };
        grid.CellBeginEdit += (_, _) => pendingGridEditBeforeState ??= CaptureStateProvider?.Invoke();
        grid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (grid.IsCurrentCellDirty && grid.CurrentCell is DataGridViewCheckBoxCell)
                grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        grid.CellValueChanged += OnGridCellValueChanged;
        grid.CellEndEdit += (_, _) => pendingGridEditBeforeState = null;
        grid.DataError += (_, e) =>
        {
            e.ThrowException = false;
            pendingGridEditBeforeState = null;
            StatusMessage?.Invoke("入力値が不正です（使用回数は 0 以上の整数を入力してください）。");
        };
        grid.SelectionChanged += (_, _) =>
        {
            if (!suppressSelectionLoad && SelectedGridEntry is { } entry)
                EntrySelected?.Invoke(entry);
        };
        grid.CellDoubleClick += (_, e) => HandleGridCellDoubleClick(e.RowIndex, e.ColumnIndex);
        grid.KeyDown += OnGridKeyDown;
        grid.PreviewKeyHandler = HandlePreviewKey;
        UiControlHelpers.EnableDoubleBuffering(grid);
        Controls.Add(grid);
        Controls.Add(filter);
        ApplyTabOrderAndAccessibleNames(filter, primaryFilterRow, primaryActions, advancedFilterRow);
    }

    /// <summary>
    /// タブ順序を操作順（絞り込み条件 → 検索操作 → 音素一覧）に整え、
    /// 入力欄と一覧へ読み上げ用の名前を付ける。
    /// </summary>
    private void ApplyTabOrderAndAccessibleNames(
        TableLayoutPanel filter,
        TableLayoutPanel filterRow1,
        FlowLayoutPanel primaryActions,
        FlowLayoutPanel filterRow2)
    {
        filter.TabIndex = 0;
        grid.TabIndex = 1;
        filterRow1.TabIndex = 0;
        filterRow2.TabIndex = 1;
        searchBox.TabIndex = 0;
        primaryActions.TabIndex = 1;

        fileNameSearch.TabIndex = 0;
        vowelSearch.TabIndex = 1;
        consonantSearch.TabIndex = 2;
        prevVowelSearch.TabIndex = 3;
        nextConsonantSearch.TabIndex = 4;
        phoneticAttributeBox.TabIndex = 5;
        exactBox.TabIndex = 6;
        autoPlayTableBox.TabIndex = 7;

        fileNameSearch.AccessibleName = "ファイル名で絞り込み";
        vowelSearch.AccessibleName = "母音で絞り込み";
        consonantSearch.AccessibleName = "子音で絞り込み";
        prevVowelSearch.AccessibleName = "前の母音で絞り込み";
        nextConsonantSearch.AccessibleName = "次の子音で絞り込み";
        phoneticAttributeBox.AccessibleName = "音声学属性で絞り込み";
        exactBox.AccessibleName = "完全一致で絞り込み";
        autoPlayTableBox.AccessibleName = "行選択で試聴";
        searchBox.AccessibleName = "フリー検索";
        targetPitchBox.AccessibleName = "目標ピッチ（MIDIノート番号）";
        grid.AccessibleName = "音素一覧";

        var actionTabIndex = 0;
        foreach (Control control in primaryActions.Controls)
        {
            control.TabIndex = actionTabIndex++;
            if (control is Button button)
                button.AccessibleName = button.Text;
        }

        var row2TabIndex = 0;
        foreach (Control control in filterRow2.Controls)
        {
            if (control is Label)
            {
                control.TabStop = false;
                continue;
            }

            control.TabIndex = row2TabIndex++;
            if (control is Button button)
                button.AccessibleName = button.Text;
        }
    }

    public void SelectRow(Guid entryId)
    {
        var row = grid.Rows
            .Cast<DataGridViewRow>()
            .FirstOrDefault(candidate => candidate.DataBoundItem is PhonemeEntry entry && entry.Id == entryId);
        if (row is not null)
        {
            row.Selected = true;
            if (row.Cells.Count > 0)
                grid.CurrentCell = row.Cells[0];
        }
    }

    public void ClearFilterInputs()
    {
        ResetFilterInputs(includeAttributeFilter: true);
    }

    private void ResetFilterInputs(bool includeAttributeFilter)
    {
        suppressFilterEvents = true;
        filterDebounceTimer.Stop();
        try
        {
            fileNameSearch.Clear();
            vowelSearch.Clear();
            consonantSearch.Clear();
            prevVowelSearch.Clear();
            nextConsonantSearch.Clear();
            searchBox.Clear();
            if (includeAttributeFilter && phoneticAttributeBox.Items.Count > 0)
                phoneticAttributeBox.SelectedIndex = 0;
            exactBox.Checked = false;
        }
        finally
        {
            suppressFilterEvents = false;
        }
    }

    private void RequestFilterDebounced()
    {
        if (suppressFilterEvents)
            return;

        filterDebounceTimer.Stop();
        filterDebounceTimer.Start();
    }

    private void RequestFilterImmediate(bool forcePopulateTable)
    {
        filterDebounceTimer.Stop();
        if (!suppressFilterEvents)
            ApplyFilterRequested?.Invoke(forcePopulateTable);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (grid.DataSource is IDisposable previousDataSource)
            {
                grid.DataSource = null;
                previousDataSource.Dispose();
            }
            filterDebounceTimer.Dispose();
            targetPitchToolTip.Dispose();
        }

        base.Dispose(disposing);
    }

    private bool suppressAutoPlaySettingsSave;

    public void SetAutoPlayChecked(bool value)
    {
        suppressAutoPlaySettingsSave = true;
        try
        {
            autoPlayTableBox.Checked = value;
        }
        finally
        {
            suppressAutoPlaySettingsSave = false;
        }
    }

    private readonly PreviewDataGridView grid = new() { Dock = DockStyle.Fill, AutoGenerateColumns = false, ReadOnly = true, AllowUserToAddRows = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None, RowHeadersVisible = false, AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None };

    private readonly TextBox searchBox = new() { Width = 200 };

    private readonly TextBox fileNameSearch = new() { Width = 110 };

    private readonly TextBox vowelSearch = new() { Width = 56 };

    private readonly TextBox consonantSearch = new() { Width = 56 };

    private readonly TextBox prevVowelSearch = new() { Width = 56 };

    private readonly TextBox nextConsonantSearch = new() { Width = 56 };

    private readonly CheckBox autoPlayTableBox = new() { Text = "行選択で試聴", AutoSize = true };

    private readonly ComboBox phoneticAttributeBox = new() { Width = 114, DropDownStyle = ComboBoxStyle.DropDownList };

    private readonly CheckBox exactBox = new() { Text = "完全一致", AutoSize = true };

    private readonly NumericUpDown targetPitchBox = new() { Minimum = 36, Maximum = 84, Value = 69, Increment = 1, Width = 58 };

    private readonly Label targetPitchNoteLabel = new() { Text = "未設定", AutoSize = true, ForeColor = UiTheme.TextMuted, Margin = Padding.Empty, Padding = new Padding(2, 5, 0, 0) };

    private int targetPitchShownPosition = -1;

    private double? targetPitchShownValue;

    private readonly System.Windows.Forms.Timer filterDebounceTimer = new() { Interval = 200 };

    private readonly ToolTip targetPitchToolTip = new();

    private bool suppressFilterEvents;

    private bool suppressSelectionLoad;

    private bool suppressGridCellEvents;

    // 列ごとの基準幅（フォント9pt時）。列の追加順に並ぶ。
    private readonly List<int> columnBaseWidths = [];

    // 手で幅を変えた列。フォント変更時に上書きしない。
    private readonly HashSet<DataGridViewColumn> userResizedColumns = [];

    private bool applyingColumnWidths;

    private List<Guid>? lastBoundRowIds;

    private long lastBoundContentHash;

    private readonly Dictionary<(string Pronunciation, string Consonant, string Vowel, string NextConsonant, bool IsBreath), string> phoneticBadgeCache = new();

    private readonly Dictionary<string, string> consonantDisplayCache = new(StringComparer.Ordinal);

    private string? gridSortKey;

    private bool gridSortAscending = true;

    private EditorState? pendingGridEditBeforeState;

    private sealed record PhoneticAttributeChoice(PhoneticAttributeFilter Filter, string Label)
    {
        public override string ToString() => Label;
    }

    /// <summary>
    /// Space / Enter を DataGridView の既定キー処理（行移動など）より先に試聴へ
    /// 振り分けるためのグリッド。試聴として処理したキーは消費し、既定処理へ渡さない。
    /// </summary>
    private sealed class PreviewDataGridView : DataGridView
    {
        public Func<Keys, bool>? PreviewKeyHandler { get; set; }

        protected override bool ProcessDataGridViewKey(KeyEventArgs e)
        {
            if (PreviewKeyHandler?.Invoke(e.KeyData) == true)
                return true;
            return base.ProcessDataGridViewKey(e);
        }
    }

    /// <summary>行高さをフォント高さから算出する。既定フォント（高さ15）では見やすい28pxになる。</summary>
    internal static int ComputeGridRowHeight(int fontHeight) => Math.Max(26, fontHeight + 13);

    internal const int MinScaledColumnWidth = UiTheme.MinScaledColumnWidth;

    /// <summary>列幅をUIフォントサイズへ連動させる。計算は UiTheme.ComputeScaledColumnWidth による。</summary>
    internal static int ComputeScaledColumnWidth(int baseWidth, double fontSize) =>
        UiTheme.ComputeScaledColumnWidth(baseWidth, fontSize);

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        grid.RowTemplate.Height = ComputeGridRowHeight(Font.Height);
        grid.ColumnHeadersHeight = Math.Max(28, Font.Height + 13);
        ApplyColumnWidths(Font.Size);
        ApplyInputWidths(Font.Size);
    }

    /// <summary>検索・目標ピッチ入力欄の幅をUIフォントサイズへ連動させる。</summary>
    private void ApplyInputWidths(double fontSize)
    {
        searchBox.Width = UiTheme.ScaleDimension(200, fontSize);
        fileNameSearch.Width = UiTheme.ScaleDimension(110, fontSize);
        vowelSearch.Width = UiTheme.ScaleDimension(56, fontSize);
        consonantSearch.Width = UiTheme.ScaleDimension(56, fontSize);
        prevVowelSearch.Width = UiTheme.ScaleDimension(56, fontSize);
        nextConsonantSearch.Width = UiTheme.ScaleDimension(56, fontSize);
        phoneticAttributeBox.Width = UiTheme.ScaleDimension(114, fontSize);
        targetPitchBox.Width = UiTheme.ScaleDimension(58, fontSize);
    }

    private void ApplyColumnWidths(double fontSize)
    {
        applyingColumnWidths = true;
        try
        {
            for (var index = 0; index < grid.Columns.Count && index < columnBaseWidths.Count; index++)
            {
                var column = grid.Columns[index];
                if (userResizedColumns.Contains(column))
                    continue;
                column.Width = ComputeScaledColumnWidth(columnBaseWidths[index], fontSize);
            }
        }
        finally
        {
            applyingColumnWidths = false;
        }
    }

    private void OnGridColumnWidthChanged(object? sender, DataGridViewColumnEventArgs e)
    {
        // 手で変えた列幅はフォント変更時に上書きしない。
        if (!applyingColumnWidths && e.Column is not null)
            userResizedColumns.Add(e.Column);
    }

    private void ConfigureGrid()
    {
        grid.RowTemplate.Height = ComputeGridRowHeight(Font.Height);
        AddColumn("ファイル名", nameof(PhonemeEntry.FileName), 150, sortKey: "FileName");
        AddColumn("番号", string.Empty, 58, sortKey: "SequenceNumber", alignment: DataGridViewContentAlignment.MiddleCenter);
        AddColumn("音程", string.Empty, 56, sortKey: "PitchName", alignment: DataGridViewContentAlignment.MiddleCenter);
        AddColumn("発音", nameof(PhonemeEntry.Pronunciation), 72, sortKey: "Pronunciation");
        AddColumn("子音", nameof(PhonemeEntry.Consonant), 64, sortKey: "Consonant", alignment: DataGridViewContentAlignment.MiddleCenter);
        AddColumn("母音", nameof(PhonemeEntry.Vowel), 52, sortKey: "Vowel", alignment: DataGridViewContentAlignment.MiddleCenter);
        AddColumn("前の母音", nameof(PhonemeEntry.PreviousVowel), 74, sortKey: "PreviousVowel", alignment: DataGridViewContentAlignment.MiddleCenter);
        AddColumn("次の子音", nameof(PhonemeEntry.NextConsonant), 74, sortKey: "NextConsonant", alignment: DataGridViewContentAlignment.MiddleCenter);
        AddColumn("音程(ソート用)", string.Empty, 112, sortKey: "Midicent", alignment: DataGridViewContentAlignment.MiddleRight);
        AddColumn("長さ", nameof(PhonemeEntry.DurationSeconds), 68, sortKey: "Duration", alignment: DataGridViewContentAlignment.MiddleRight);
        columnBaseWidths.Add(170);
        var waveColumn = new WaveformThumbnailColumn(entry =>
            AudioPaths.Same(entry.SourceAudioPath, session.ActiveAudioPath) ? session.Wave : null)
        {
            Width = 170,
            ReadOnly = true,
            SortMode = DataGridViewColumnSortMode.NotSortable
        };
        grid.Columns.Add(waveColumn);
        columnBaseWidths.Add(84);
        grid.Columns.Add(new DataGridViewCheckBoxColumn
        {
            HeaderText = "お気に入り",
            DataPropertyName = nameof(PhonemeEntry.IsFavorite),
            Width = 84,
            ReadOnly = false,
            Tag = "IsFavorite",
            SortMode = DataGridViewColumnSortMode.Programmatic
        });
        AddColumn("使用回数", nameof(PhonemeEntry.UseCount), 76, sortKey: "UseCount", readOnly: false, alignment: DataGridViewContentAlignment.MiddleRight);
        AddColumn("メモ", nameof(PhonemeEntry.Memo), 140, sortKey: "Memo", readOnly: false);
        AddColumn("開始", nameof(PhonemeEntry.StartSeconds), 76, sortKey: "StartSeconds", alignment: DataGridViewContentAlignment.MiddleRight);
        AddColumn("cue", nameof(PhonemeEntry.CueSeconds), 76, sortKey: "CueSeconds", alignment: DataGridViewContentAlignment.MiddleRight);
        AddColumn("終了", nameof(PhonemeEntry.EndSeconds), 76, sortKey: "EndSeconds", alignment: DataGridViewContentAlignment.MiddleRight);
        AddColumn("種別", nameof(PhonemeEntry.Kind), 58, sortKey: "Kind", alignment: DataGridViewContentAlignment.MiddleCenter);
        AddColumn("音声学", string.Empty, 76, sortKey: "PhoneticBadge", alignment: DataGridViewContentAlignment.MiddleCenter);
        ApplyColumnWidths(Font.Size);
    }

    private void AddColumn(
        string header,
        string property,
        int width,
        string sortKey,
        bool readOnly = true,
        DataGridViewContentAlignment alignment = DataGridViewContentAlignment.MiddleLeft)
    {
        columnBaseWidths.Add(width);
        var column = new DataGridViewTextBoxColumn
        {
            HeaderText = header,
            DataPropertyName = property,
            Width = width,
            ReadOnly = readOnly,
            Tag = sortKey,
            SortMode = DataGridViewColumnSortMode.Programmatic,
            DefaultCellStyle = new DataGridViewCellStyle { Alignment = alignment }
        };
        grid.Columns.Add(column);
    }

    public void RefreshPhonemeTable(Guid? selectedEntryId, Guid? exactPhonemeId = null, bool forcePopulateTable = false)
    {
        RefreshTargetPitchControls();
        var selectedAttribute = (phoneticAttributeBox.SelectedItem as PhoneticAttributeChoice)?.Filter
            ?? PhoneticAttributeFilter.All;
        var criteria = new PhonemeFilterCriteria(
            FileName: fileNameSearch.Text.Trim(),
            Vowel: vowelSearch.Text.Trim(),
            Consonant: consonantSearch.Text.Trim(),
            PreviousVowel: prevVowelSearch.Text.Trim(),
            NextConsonant: nextConsonantSearch.Text.Trim(),
            FreeText: searchBox.Text.Trim(),
            ExactMatch: exactBox.Checked,
            ShowAllWhenEmpty: session.Settings.ShowAllRowsWhenSearchEmpty,
            PhoneticAttribute: selectedAttribute);

        List<PhonemeEntry> rows;
        if (!forcePopulateTable
            && !criteria.ShowAllWhenEmpty
            && criteria.IsAllEmpty
            && session.CandidateEntries is null
            && exactPhonemeId is null)
        {
            rows = [];
        }
        else
        {
            IEnumerable<PhonemeEntry> source = exactPhonemeId is { } id
                ? session.Project.Phonemes.Where(entry => entry.Id == id)
                : session.CandidateEntries ?? session.Project.Phonemes;
            var prepared = PhonemeSearch.Prepare(criteria);
            var filtered = source.Where(entry => PhonemeSearch.Matches(entry, prepared));
            rows = ApplyGridSorting(filtered).ToList();
        }

        var rowIds = rows.Select(entry => entry.Id).ToList();
        var contentHash = ComputeBoundContentHash(rows);
        var canSkipRebind = lastBoundRowIds is not null
            && lastBoundContentHash == contentHash
            && lastBoundRowIds.SequenceEqual(rowIds);

        suppressSelectionLoad = true;
        suppressGridCellEvents = true;
        try
        {
            if (!canSkipRebind)
            {
                var previousDataSource = grid.DataSource as IDisposable;
                grid.DataSource = new BindingSource { DataSource = rows };
                previousDataSource?.Dispose();
                lastBoundRowIds = rowIds;
                lastBoundContentHash = contentHash;
            }
            else
            {
                grid.Invalidate();
            }

            grid.ClearSelection();
            UpdateGridSortGlyphs();
        }
        finally
        {
            suppressGridCellEvents = false;
            suppressSelectionLoad = false;
        }
        PhonemeTableDirty = false;
        SyncGridSelection(selectedEntryId);
        StatusMessage?.Invoke($"表示中: {rows.Count} / {session.Project.Phonemes.Count} 件");
    }

    private long ComputeBoundContentHash(IReadOnlyList<PhonemeEntry> rows)
    {
        var hash = new HashCode();
        hash.Add(gridSortKey ?? string.Empty, StringComparer.Ordinal);
        hash.Add(gridSortAscending);
        hash.Add(session.Settings.ShowSingleConsonant);
        foreach (var entry in rows)
        {
            hash.Add(entry.Id);
            hash.Add(entry.FileName ?? string.Empty, StringComparer.Ordinal);
            hash.Add(entry.Pronunciation ?? string.Empty, StringComparer.Ordinal);
            hash.Add(entry.Consonant ?? string.Empty, StringComparer.Ordinal);
            hash.Add(entry.Vowel ?? string.Empty, StringComparer.Ordinal);
            hash.Add(entry.PreviousVowel ?? string.Empty, StringComparer.Ordinal);
            hash.Add(entry.NextConsonant ?? string.Empty, StringComparer.Ordinal);
            hash.Add(entry.Memo ?? string.Empty, StringComparer.Ordinal);
            hash.Add(entry.PitchLabel ?? string.Empty, StringComparer.Ordinal);
            hash.Add(entry.UseCount);
            hash.Add(entry.IsFavorite);
            hash.Add(entry.IsBreath);
            hash.Add(entry.Kind);
            hash.Add(entry.StartSeconds);
            hash.Add(entry.CueSeconds);
            hash.Add(entry.EndSeconds);
            hash.Add(entry.PitchMidi);
            hash.Add(entry.NativeMidicent);
            hash.Add(session.PhonemeIndexMap.TryGetValue(entry.Id, out var index) ? index : -1);
        }

        return hash.ToHashCode();
    }

    private string GetPhoneticBadgeCached(PhonemeEntry entry)
    {
        var key = (
            entry.Pronunciation ?? string.Empty,
            entry.Consonant ?? string.Empty,
            entry.Vowel ?? string.Empty,
            entry.NextConsonant ?? string.Empty,
            entry.IsBreath);
        if (phoneticBadgeCache.TryGetValue(key, out var badge))
            return badge;

        badge = PhonemeSearch.FormatPhoneticBadge(entry);
        if (phoneticBadgeCache.Count >= 4096)
            phoneticBadgeCache.Clear();
        phoneticBadgeCache[key] = badge;
        return badge;
    }

    private IEnumerable<PhonemeEntry> ApplyGridSorting(IEnumerable<PhonemeEntry> source)
    {
        if (string.IsNullOrWhiteSpace(gridSortKey))
            return session.CandidateEntries is null ? source.OrderBy(entry => entry.StartSeconds) : source;

        var ascending = gridSortAscending;
        return gridSortKey switch
        {
            "FileName" => OrderByDirection(source, entry => entry.FileName, StringComparer.OrdinalIgnoreCase, ascending),
            "SequenceNumber" => OrderByDirection(source, session.GetPhonemeSequenceIndex, ascending),
            "PitchName" => OrderByDirection(source, entry => WaveformTimelineLayout.FormatNoteName(entry), StringComparer.OrdinalIgnoreCase, ascending),
            "Pronunciation" => OrderByDirection(source, entry => entry.Pronunciation, StringComparer.OrdinalIgnoreCase, ascending),
            "Consonant" => OrderByDirection(source, FormatConsonantForDisplay, StringComparer.OrdinalIgnoreCase, ascending),
            "Vowel" => OrderByDirection(source, entry => entry.Vowel, StringComparer.OrdinalIgnoreCase, ascending),
            "PreviousVowel" => OrderByDirection(source, entry => entry.PreviousVowel, StringComparer.OrdinalIgnoreCase, ascending),
            "NextConsonant" => OrderByDirection(source, entry => entry.NextConsonant, StringComparer.OrdinalIgnoreCase, ascending),
            "Midicent" => OrderByDirection(source, GetMidicentSortValue, ascending),
            "Duration" => OrderByDirection(source, entry => entry.DurationSeconds, ascending),
            "IsFavorite" => OrderByDirection(source, entry => entry.IsFavorite, ascending),
            "UseCount" => OrderByDirection(source, entry => entry.UseCount, ascending),
            "Memo" => OrderByDirection(source, entry => entry.Memo, StringComparer.OrdinalIgnoreCase, ascending),
            "StartSeconds" => OrderByDirection(source, entry => entry.StartSeconds, ascending),
            "CueSeconds" => OrderByDirection(source, entry => entry.CueSeconds, ascending),
            "EndSeconds" => OrderByDirection(source, entry => entry.EndSeconds, ascending),
            "Kind" => OrderByDirection(source, entry => entry.Kind.ToString(), StringComparer.OrdinalIgnoreCase, ascending),
            "PhoneticBadge" => OrderByDirection(source, GetPhoneticBadgeCached, StringComparer.OrdinalIgnoreCase, ascending),
            _ => source
        };
    }

    private static IOrderedEnumerable<PhonemeEntry> OrderByDirection<TKey>(
        IEnumerable<PhonemeEntry> source,
        Func<PhonemeEntry, TKey> keySelector,
        IComparer<TKey> comparer,
        bool ascending) =>
        ascending ? source.OrderBy(keySelector, comparer) : source.OrderByDescending(keySelector, comparer);

    private static IOrderedEnumerable<PhonemeEntry> OrderByDirection<TKey>(
        IEnumerable<PhonemeEntry> source,
        Func<PhonemeEntry, TKey> keySelector,
        bool ascending) =>
        ascending ? source.OrderBy(keySelector) : source.OrderByDescending(keySelector);

    private void UpdateGridSortGlyphs()
    {
        foreach (DataGridViewColumn column in grid.Columns)
        {
            if (column.Tag is string key && string.Equals(key, gridSortKey, StringComparison.Ordinal))
                column.HeaderCell.SortGlyphDirection = gridSortAscending ? SortOrder.Ascending : SortOrder.Descending;
            else
                column.HeaderCell.SortGlyphDirection = SortOrder.None;
        }
    }

    private void OnGridColumnHeaderMouseClick(object? sender, DataGridViewCellMouseEventArgs e)
    {
        if (e.ColumnIndex < 0 || e.ColumnIndex >= grid.Columns.Count)
            return;

        if (grid.Columns[e.ColumnIndex].Tag is not string key || string.IsNullOrEmpty(key))
            return;

        if (string.Equals(gridSortKey, key, StringComparison.Ordinal))
            gridSortAscending = !gridSortAscending;
        else
        {
            gridSortKey = key;
            gridSortAscending = true;
        }

        RequestFilterImmediate(true);
    }

    private void OnGridCellPainting(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.ColumnIndex < 0 || e.Graphics is null)
            return;
        if (grid.Columns[e.ColumnIndex] is not DataGridViewCheckBoxColumn)
            return;

        var selected = (e.State & DataGridViewElementStates.Selected) != 0;
        var backColor = selected ? e.CellStyle!.SelectionBackColor : e.CellStyle!.BackColor;
        using (var backgroundBrush = new SolidBrush(backColor))
            e.Graphics.FillRectangle(backgroundBrush, e.CellBounds);
        using (var borderPen = new Pen(grid.GridColor))
            e.Graphics.DrawLine(borderPen, e.CellBounds.Left, e.CellBounds.Bottom - 1, e.CellBounds.Right - 1, e.CellBounds.Bottom - 1);

        var isFavorite = e.Value is bool flag && flag;
        TextRenderer.DrawText(
            e.Graphics,
            isFavorite ? "★" : "☆",
            grid.Font,
            e.CellBounds,
            isFavorite ? UiTheme.PhonemeBarFavoriteBorderColor : UiTheme.TextMuted,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        e.Handled = true;
    }

    private void OnGridCellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
    {
        if (e.RowIndex < 0 || e.RowIndex >= grid.Rows.Count
            || grid.Rows[e.RowIndex].DataBoundItem is not PhonemeEntry entry)
            return;

        if (grid.Columns[e.ColumnIndex] is not DataGridViewTextBoxColumn)
            return;

        if (grid.Columns[e.ColumnIndex].Tag is not string key)
            return;

        var fullText = FormatCellText(entry, key, e.Value);
        if (fullText is not null)
        {
            e.Value = fullText;
            e.FormattingApplied = true;
            if (key == "PhoneticBadge" && e.CellStyle is not null)
            {
                e.CellStyle.ForeColor = fullText switch
                {
                    "有声" => UiTheme.PhoneticVoicedColor,
                    "無声化" => UiTheme.PhoneticDevoicedColor,
                    _ when fullText.StartsWith("ん", StringComparison.Ordinal) => UiTheme.PhoneticNasalColor,
                    _ => UiTheme.TextMuted
                };
            }
        }

        // 長い文字列は列幅に合わせて末尾を省略する。全文はツールチップで出す。
        // 編集中のセルは省略しない（編集は全文から始める）。
        if (e.Value is string text && text.Length > 0 && !IsEditingCell(e.RowIndex, e.ColumnIndex))
        {
            var truncated = TruncateCellText(text, grid.Columns[e.ColumnIndex].Width);
            if (!string.Equals(truncated, text, StringComparison.Ordinal))
            {
                e.Value = truncated;
                e.FormattingApplied = true;
            }
        }
    }

    /// <summary>セルの表示文字列（省略前）を返す。表示文字列が決まらない場合は null。</summary>
    private string? FormatCellText(PhonemeEntry entry, string key, object? rawValue)
    {
        switch (key)
        {
            case "SequenceNumber":
                return session.PhonemeIndexMap.TryGetValue(entry.Id, out var index)
                    ? index.ToString("0000", CultureInfo.InvariantCulture)
                    : "—";
            case "PitchName":
                return WaveformTimelineLayout.FormatNoteName(entry);
            case "Consonant":
                return FormatConsonantForDisplay(entry);
            case "Midicent":
                var midicent = GetMidicentSortValue(entry);
                return midicent > 0 ? midicent.ToString("0", CultureInfo.InvariantCulture) : string.Empty;
            case "Duration" or "StartSeconds" or "CueSeconds" or "EndSeconds":
                return rawValue is double seconds
                    ? seconds.ToString("0.000", CultureInfo.InvariantCulture)
                    : null;
            case "PhoneticBadge":
                return GetPhoneticBadgeCached(entry);
            default:
                return rawValue as string ?? rawValue?.ToString();
        }
    }

    private bool IsEditingCell(int rowIndex, int columnIndex) =>
        grid.IsCurrentCellInEditMode
        && grid.CurrentCell is { } current
        && current.RowIndex == rowIndex
        && current.ColumnIndex == columnIndex;

    private void OnGridEditingControlShowing(object? sender, DataGridViewEditingControlShowingEventArgs e)
    {
        // 省略表示したセルでも、編集は全文から始める。
        if (e.Control is TextBox textBox && grid.CurrentCell?.Value is string fullText)
            textBox.Text = fullText;
    }

    private void OnGridCellToolTipTextNeeded(object? sender, DataGridViewCellToolTipTextNeededEventArgs e)
    {
        if (GetCellToolTipText(e.RowIndex, e.ColumnIndex) is { } toolTipText)
            e.ToolTipText = toolTipText;
    }

    /// <summary>省略表示されているセルの全文をツールチップ用に返す。省略されていない場合は null。</summary>
    internal string? GetCellToolTipText(int rowIndex, int columnIndex)
    {
        if (rowIndex < 0 || columnIndex < 0 || rowIndex >= grid.Rows.Count || columnIndex >= grid.Columns.Count)
            return null;
        if (grid.Columns[columnIndex] is not DataGridViewTextBoxColumn)
            return null;
        if (grid.Columns[columnIndex].Tag is not string key)
            return null;
        if (grid.Rows[rowIndex].DataBoundItem is not PhonemeEntry entry)
            return null;

        var fullText = FormatCellText(entry, key, grid.Rows[rowIndex].Cells[columnIndex].Value);
        if (string.IsNullOrEmpty(fullText))
            return null;

        return string.Equals(TruncateCellText(fullText, grid.Columns[columnIndex].Width), fullText, StringComparison.Ordinal)
            ? null
            : fullText;
    }

    internal const string CellEllipsis = "…";

    // セル左右の描画余白（境界線と内側余白）の合計。省略判定で差し引く。
    private const int CellTextHorizontalInset = 6;

    /// <summary>
    /// 文字列が最大幅に収まらない場合、末尾を「…」で省略した文字列を返す。
    /// 幅の測定は measureText に委ねる（テストでは文字数×固定幅で手計算できる）。
    /// </summary>
    internal static string TruncateWithEllipsis(string text, int maxWidth, Func<string, int> measureText)
    {
        if (string.IsNullOrEmpty(text))
            return text;
        if (measureText(text) <= maxWidth)
            return text;
        if (measureText(CellEllipsis) > maxWidth)
            return CellEllipsis;

        var low = 0;
        var high = text.Length;
        while (low < high)
        {
            var mid = (low + high + 1) / 2;
            if (measureText(text[..mid] + CellEllipsis) <= maxWidth)
                low = mid;
            else
                high = mid - 1;
        }

        // サロゲートペアの途中で切らない。
        if (low > 0 && low < text.Length && char.IsLowSurrogate(text[low]))
            low--;
        return text[..low] + CellEllipsis;
    }

    private string TruncateCellText(string text, int columnWidth)
    {
        var available = columnWidth - grid.DefaultCellStyle.Padding.Horizontal - CellTextHorizontalInset;
        if (available <= 0)
            return text;

        var font = grid.Font;
        return TruncateWithEllipsis(
            text,
            available,
            candidate => TextRenderer.MeasureText(
                candidate,
                font,
                Size.Empty,
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width);
    }

    private void OnGridCellMouseDown(object? sender, DataGridViewCellMouseEventArgs e)
    {
        if (e.RowIndex >= 0 && e.ColumnIndex >= 0 && grid.Columns[e.ColumnIndex] is DataGridViewCheckBoxColumn)
            pendingGridEditBeforeState ??= CaptureStateProvider?.Invoke();
    }

    private void OnGridKeyDown(object? sender, KeyEventArgs e)
    {
        if (HandlePreviewKey(e.KeyData))
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
        }
    }

    /// <summary>
    /// グリッドフォーカス時の Space / Enter による試聴を処理する。処理した場合は true を返す。
    /// テキスト編集セルの編集中は処理しない。お気に入りチェックボックス上の Space は
    /// 切替操作として残し、Enter は試聴する（EditOnEnter のためチェックボックスセルが
    /// 現在セルの間は編集モードになるが、試聴の除外対象にはしない）。
    /// 修飾キー付きの入力も処理しない。キーはグリッドがフォーカスを持つ場合だけ届くため、
    /// ボタン等の既定動作とは競合しない。
    /// </summary>
    internal bool HandlePreviewKey(Keys keyData)
    {
        if (keyData != Keys.Space && keyData != Keys.Enter)
            return false;
        if (!grid.Focused && !grid.ContainsFocus)
            return false;
        if (grid.IsCurrentCellInEditMode && grid.CurrentCell is not DataGridViewCheckBoxCell)
            return false;
        if (keyData == Keys.Space && grid.CurrentCell is DataGridViewCheckBoxCell)
            return false;
        if (SelectedGridEntry is not { } entry)
            return false;

        EntryPreviewRequested?.Invoke(entry);
        return true;
    }

    /// <summary>
    /// セルのダブルクリックによる試聴を処理する。
    /// 編集可能セル（メモ・使用回数）とチェックボックス列のダブルクリックは
    /// 編集・切替操作として扱い、試聴しない。セル編集中も試聴しない。
    /// </summary>
    internal void HandleGridCellDoubleClick(int rowIndex, int columnIndex)
    {
        if (rowIndex < 0 || columnIndex < 0 || rowIndex >= grid.Rows.Count || columnIndex >= grid.Columns.Count)
            return;
        if (grid.IsCurrentCellInEditMode)
            return;

        var column = grid.Columns[columnIndex];
        if (column is DataGridViewCheckBoxColumn)
            return;
        if (column is DataGridViewTextBoxColumn && !column.ReadOnly)
            return;

        if (grid.Rows[rowIndex].DataBoundItem is PhonemeEntry entry)
            EntryPreviewRequested?.Invoke(entry);
    }

    private void OnGridCellValueChanged(object? sender, DataGridViewCellEventArgs e)
    {
        if (suppressGridCellEvents || e.RowIndex < 0 || e.RowIndex >= grid.Rows.Count
            || grid.Rows[e.RowIndex].DataBoundItem is not PhonemeEntry entry)
            return;

        if (pendingGridEditBeforeState is not null)
        {
            PushUndoStateRequested?.Invoke(pendingGridEditBeforeState);
            pendingGridEditBeforeState = null;
        }

        if (entry.UseCount < 0)
            entry.UseCount = 0;
        entry.Memo ??= string.Empty;

        GridEntryEdited?.Invoke(entry);
    }

    private string FormatConsonantForDisplay(PhonemeEntry entry)
    {
        if (session.Settings.ShowSingleConsonant)
            return entry.Consonant;

        var variants = entry.PronunciationConsonantVariants;
        if (variants.Count <= 1)
            return entry.Consonant;

        var pronunciation = entry.Pronunciation ?? string.Empty;
        if (consonantDisplayCache.TryGetValue(pronunciation, out var joined))
            return joined;

        joined = string.Join(" / ", variants);
        if (consonantDisplayCache.Count >= 4096)
            consonantDisplayCache.Clear();
        consonantDisplayCache[pronunciation] = joined;
        return joined;
    }

    private static double GetMidicentSortValue(PhonemeEntry entry) =>
        entry.NativeMidicent
        ?? (entry.PitchMidi is { } midi && double.IsFinite(midi)
            ? Math.Round(midi * 100.0, MidpointRounding.AwayFromZero)
            : 0.0);

    public void SyncGridSelection(Guid? entryId)
    {
        suppressSelectionLoad = true;
        try
        {
            grid.ClearSelection();
            if (entryId is not { } id)
                return;

            var row = grid.Rows
                .Cast<DataGridViewRow>()
                .FirstOrDefault(candidate => candidate.DataBoundItem is PhonemeEntry candidateEntry && candidateEntry.Id == id);
            if (row is not null)
            {
                row.Selected = true;
                if (row.Cells.Count > 0)
                    grid.CurrentCell = row.Cells[0];
            }
        }
        finally
        {
            suppressSelectionLoad = false;
        }
    }

    private void RefreshTargetPitchControls()
    {
        var position = session.LyricIndex;
        var current = position < session.LyricUnits.Count ? session.GetTargetPitch(position) : null;
        if (position == targetPitchShownPosition && current == targetPitchShownValue)
            return;

        targetPitchShownPosition = position;
        targetPitchShownValue = current;
        if (current is { } pitch && double.IsFinite(pitch))
            targetPitchBox.Value = ClampTargetPitchForDisplay(pitch, targetPitchBox.Minimum, targetPitchBox.Maximum);
        UpdateTargetPitchNoteLabel();
    }

    /// <summary>
    /// 目標ピッチを NumericUpDown へ渡せる decimal へ寄せる。decimal の範囲は
    /// 約 7.9e28 までのため、巨大な有限値を先に (decimal) へキャストすると
    /// OverflowException になる。double の段階で表示範囲へ寄せてからキャストする。
    /// </summary>
    internal static decimal ClampTargetPitchForDisplay(double pitch, decimal minimum, decimal maximum)
    {
        var clamped = Math.Clamp(pitch, (double)minimum, (double)maximum);
        return (decimal)Math.Round(clamped);
    }

    private void UpdateTargetPitchNoteLabel()
    {
        var current = session.LyricIndex < session.LyricUnits.Count
            ? session.GetTargetPitch(session.LyricIndex)
            : null;
        targetPitchNoteLabel.Text = current is { } pitch
            ? WaveformTimelineLayout.FormatMidiNoteName(pitch)
            : $"未設定（{WaveformTimelineLayout.FormatMidiNoteName((double)targetPitchBox.Value)}）";
    }

    private void ApplyTargetPitch()
    {
        CommitLyricEditRequested?.Invoke();
        if (session.LyricIndex >= session.LyricUnits.Count)
        {
            MessageBox.Show(OwnerWindow, "目標ピッチを設定する歌詞モーラがありません。", "目標ピッチ", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var pitch = (double)targetPitchBox.Value;
        session.SetTargetPitch(session.LyricIndex, pitch);
        targetPitchShownPosition = session.LyricIndex;
        targetPitchShownValue = pitch;
        UpdateTargetPitchNoteLabel();
        StatusMessage?.Invoke($"歌詞{session.LyricIndex + 1}モーラ目の目標ピッチを {WaveformTimelineLayout.FormatMidiNoteName(pitch)} に設定しました。");
        if (session.CandidateEntries is not null)
            ShowMoraCandidates();
    }

    private void ClearTargetPitch()
    {
        CommitLyricEditRequested?.Invoke();
        if (session.LyricIndex >= session.LyricUnits.Count)
            return;

        session.SetTargetPitch(session.LyricIndex, null);
        targetPitchShownPosition = session.LyricIndex;
        targetPitchShownValue = null;
        UpdateTargetPitchNoteLabel();
        StatusMessage?.Invoke($"歌詞{session.LyricIndex + 1}モーラ目の目標ピッチを解除しました。");
        if (session.CandidateEntries is not null)
            ShowMoraCandidates();
    }
    private void OpenEnglishReadingDialog()
    {
        CommitLyricEditRequested?.Invoke();
        var words = EnglishKanaConverter.ExtractWords(session.ActiveLyrics);
        if (words.Count == 0)
        {
            MessageBox.Show(OwnerWindow, "歌詞に英単語がありません。", "英語の読み", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        using var dialog = new EnglishReadingDialog(words, session.Project.EnglishReadingOverrides);
        if (dialog.ShowDialog(OwnerWindow) != DialogResult.OK)
            return;

        var hadCandidates = session.CandidateEntries is not null;
        UndoSnapshotRequested?.Invoke();
        session.ApplyEnglishReadingOverrides(dialog.ResultOverrides);
        ProjectDirty?.Invoke();
        LyricProgressRefreshRequested?.Invoke();
        RequestFilterImmediate(false);
        if (hadCandidates && session.LyricIndex < session.LyricUnits.Count)
            ShowMoraCandidates();
        else
            StatusMessage?.Invoke("英語の読みを更新しました。");
    }

    private void ShowMoraCandidates()
    {
        CommitLyricEditRequested?.Invoke();
        if (session.LyricIndex >= session.LyricUnits.Count)
        {
            MessageBox.Show(OwnerWindow, "候補を表示する未登録の歌詞モーラがありません。", "候補なし", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var targetPitch = session.GetTargetPitch(session.LyricIndex);
        var context = JapaneseMoraParser.CreateContexts(session.LyricUnits)[session.LyricIndex] with { TargetPitchMidi = targetPitch };
        var candidates = PhonemeCandidateFinder.Find(session.Project.Phonemes, context);
        session.CandidateEntries = candidates
            .Select(candidate => candidate.Entry)
            .ToList();
        RequestFilterImmediate(false);
        StatusMessage?.Invoke($"モーラ「{context.Current.Text}」候補: {session.CandidateEntries.Count}件"
            + (context.PreviousVowel.Length > 0 ? $" / 前母音 {context.PreviousVowel}" : string.Empty)
            + (context.NextConsonant.Length > 0 ? $" / 次子音 {context.NextConsonant}" : string.Empty)
            + (targetPitch is { } pitch ? $" / 目標ピッチ {WaveformTimelineLayout.FormatMidiNoteName(pitch)}" : string.Empty)
            + (candidates.Count > 0 ? $" / 上位候補: {candidates[0].Reason}" : string.Empty));
    }

    private void UseSelectedCandidate()
    {
        var entry = SelectedEntryProvider?.Invoke();
        if (session.CandidateEntries is null || entry is null || session.LyricIndex >= session.LyricUnits.Count || !session.CandidateEntries.Contains(entry))
        {
            MessageBox.Show(OwnerWindow, "候補一覧から割り当てる音素を選択してください。", "候補未選択", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        UndoSnapshotRequested?.Invoke();
        session.AssignLyricPosition(entry, session.LyricIndex);
        if (entry.UseCount < int.MaxValue)
            entry.UseCount++;
        var assignedPosition = session.LyricIndex;
        session.LyricIndex = session.FindNextUnassignedLyricPosition();
        session.CandidateEntries = null;
        ProjectDirty?.Invoke();
        LyricProgressRefreshRequested?.Invoke();
        RequestFilterImmediate(false);
        StatusMessage?.Invoke($"音素「{entry.Pronunciation}」を歌詞{assignedPosition + 1}モーラ目に割り当てました。");
    }

    private void ClearCandidateFilter()
    {
        session.CandidateEntries = null;
        RequestFilterImmediate(false);
    }

    private void ClearFilters()
    {
        ResetFilterInputs(includeAttributeFilter: true);
        session.CandidateEntries = null;
        gridSortKey = null;
        gridSortAscending = true;
        RequestFilterImmediate(true);
    }
}
