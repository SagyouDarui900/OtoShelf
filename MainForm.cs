using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using NAudio.Wave;
using OnsoDb.Audio;
using OnsoDb.Models;

namespace OnsoDb;

public sealed class MainForm : Form
{
    private const string BookmarksFolderTag = "onso-db://bookmarks";
    private readonly WaveformPanel waveform = new() { Dock = DockStyle.Fill };
    private readonly DataGridView grid = new() { Dock = DockStyle.Fill, AutoGenerateColumns = false, ReadOnly = true, AllowUserToAddRows = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None, RowHeadersVisible = false, AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None };
    private readonly Label navIcon = new() { Text = "♪\n.wav", Dock = DockStyle.Top, Height = 82, TextAlign = ContentAlignment.MiddleCenter, ForeColor = UiTheme.TextPrimary, BackColor = UiTheme.SurfaceElevated, Font = new Font("Yu Gothic UI", 13F, FontStyle.Bold), Cursor = Cursors.Hand };
    private readonly Label navFileLabel = new() { Text = "未選択", Dock = DockStyle.Top, Height = 24, TextAlign = ContentAlignment.MiddleCenter, ForeColor = UiTheme.TextMuted, BackColor = UiTheme.SurfacePanel, Font = new Font("Yu Gothic UI", 8F), AutoEllipsis = true, Cursor = Cursors.Hand };
    private readonly ToolTip uiToolTip = new();
    private readonly Button cutNavButton = new() { Text = "Audio Cut", Dock = DockStyle.Top, Height = 38, FlatStyle = FlatStyle.Flat, ForeColor = UiTheme.TextPrimary };
    private readonly Button lyricNavButton = new() { Text = "Lyric Table", Dock = DockStyle.Top, Height = 38, FlatStyle = FlatStyle.Flat, ForeColor = UiTheme.TextPrimary };
    private readonly Button audioListNavButton = new() { Text = "Audio List", Dock = DockStyle.Top, Height = 38, FlatStyle = FlatStyle.Flat, ForeColor = UiTheme.TextPrimary };
    private readonly TextBox labelBox = new() { Width = 76 };
    private readonly ComboBox kindBox = new() { Width = 64, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox prevBox = new() { Width = 44 };
    private readonly TextBox nextBox = new() { Width = 44 };
    private readonly TextBox pitchBox = new() { Width = 50 };
    private readonly TextBox cueBox = new() { Width = 58 };
    private readonly TextBox memoBox = new() { Width = 96 };
    private readonly NumericUpDown useCountBox = new() { Width = 52, Minimum = 0, Maximum = int.MaxValue };
    private readonly TextBox searchBox = new() { Width = 260 };
    private readonly TextBox fileNameSearch = new() { Width = 140 };
    private readonly TextBox vowelSearch = new() { Width = 72 };
    private readonly TextBox consonantSearch = new() { Width = 72 };
    private readonly TextBox prevVowelSearch = new() { Width = 72 };
    private readonly TextBox nextConsonantSearch = new() { Width = 72 };
    private readonly CheckBox autoPlayTableBox = new() { Text = "行選択で試聴", AutoSize = true };
    private readonly ComboBox phoneticAttributeBox = new() { Width = 122, DropDownStyle = ComboBoxStyle.DropDownList };
    private bool isInternalFileDrag;
    private readonly TextBox lyricInputBox = new() { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true, BackColor = UiTheme.InputBackground, ForeColor = UiTheme.TextPrimary, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Yu Gothic UI", 10F) };
    private readonly ComboBox rowDurationSelector = new() { Width = 68, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ComboBox audioSourceSelector = new() { Width = 190, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ListView audioListView = new()
    {
        Dock = DockStyle.Fill,
        View = View.Details,
        FullRowSelect = true,
        MultiSelect = true,
        HideSelection = false,
        ShowItemToolTips = true,
        BorderStyle = BorderStyle.None
    };
    private readonly Panel workArea = new() { Dock = DockStyle.Fill, BackColor = UiTheme.AppBackground };
    private readonly Panel[] pagePanels =
    [
        new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.AppBackground },
        new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.AppBackground, Visible = false },
        new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.AppBackground, Visible = false }
    ];
    private int activePageIndex;
    private bool phonemeTableDirty = true;
    private bool audioTimelineDirty;
    private string? lastPreviewedAudioPath;
    private readonly TextBox audioLibrarySearch = new() { Width = 150 };
    private readonly TextBox audioSourceTags = new() { Dock = DockStyle.Fill };
    private readonly TextBox audioSourceMemo = new() { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical };
    private readonly System.Windows.Forms.Timer audioFolderChangeTimer = new() { Interval = 800 };
    private readonly TreeView audioFolderTree = new()
    {
        Dock = DockStyle.Fill,
        HideSelection = false,
        ShowNodeToolTips = true,
        FullRowSelect = true,
        BorderStyle = BorderStyle.None,
        DrawMode = TreeViewDrawMode.OwnerDrawText,
        BackColor = UiTheme.GridBackground,
        ForeColor = UiTheme.TextPrimary,
        LineColor = UiTheme.GridLine
    };
    private readonly AudioPitchPreviewPanel audioPitchPreview = new() { Dock = DockStyle.Fill };
    private readonly Label audioPreviewTitle = new() { Dock = DockStyle.Fill, ForeColor = Color.White, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly Label audioPreviewStatus = new() { Dock = DockStyle.Top, Height = 26, ForeColor = Color.Gainsboro, AutoEllipsis = true };
    private TableLayoutPanel? audioListLayout;
    private Panel? audioPreviewPane;
    private Button? togglePreviewPaneButton;
    private Button? togglePitchGraphButton;
    private Button? audioListPlayButton;
    private readonly CheckBox audioListAutoPlayBox = new() { Text = "自動再生", AutoSize = true };
    private readonly CheckBox audioListLoopBox = new() { Text = "ループ", AutoSize = true };
    private readonly CheckBox audioListContinuousBox = new() { Text = "連続再生", AutoSize = true };
    private string? activeAudioListPlaybackPath;
    private readonly Label lyricProgress = new() { AutoSize = true, Text = "歌詞: 未登録" };
    private List<MoraUnit> lyricUnits = new();
    private string activeLyrics = string.Empty;
    private string? lyricSequenceAudioPath;
    private int lyricIndex;
    private readonly Label audioFileLabel = new() { Text = "音声ファイル未選択", AutoEllipsis = true, Width = 300, Height = 28, TextAlign = ContentAlignment.MiddleLeft };
    private readonly CheckBox exactBox = new() { Text = "完全一致", AutoSize = true };
    private readonly Label status = new() { AutoSize = true, Text = "WAVファイルを読み込んでください" };
    private readonly System.Windows.Forms.Timer playbackTimer = new() { Interval = 25 };
    private readonly UndoRedoHistory<EditorState> editHistory = new(30);
    private AppSettings appSettings = AppSettingsStore.Load();
    private OnsoProject project = new();
    private WaveFile? wave;
    private string? activeAudioPath;
    private string? projectPath;
    private WaveStream? reader;
    private WaveOutEvent? player;
    private double stopAt = double.NaN;
    private bool isDirty;
    private bool suppressSelectionLoad;
    private bool suppressWaveformSelection;
    private bool suppressLyricInputChange;
    private bool hasPendingLyricEdit;
    private bool suppressRowDurationSync;
    private bool pendingShiftRegister;
    private bool suppressGridCellEvents;
    private bool cueBoxModifiedByUser;
    private bool suppressCueBoxChange;
    private string? gridSortKey;
    private bool gridSortAscending = true;
    private EditorState? pendingGridEditBeforeState;
    private readonly Dictionary<Guid, (string Signature, string ClipPath)> generatedClipCache = [];
    private readonly Dictionary<Guid, int> phonemeIndexMap = [];
    private readonly object clipGenerationLock = new();
    private CancellationTokenSource? clipGenerationCancellation;
    private Guid? selectedPhonemeId;
    private Point navDragStart;
    private bool navDragPending;
    private bool suppressAudioSourceSelection;
    private bool suppressAudioListSelection;
    private bool suppressAudioFolderSelection;
    private int audioListSortColumn;
    private bool audioListSortAscending = true;
    private List<PhonemeEntry>? candidateEntries;
    private CancellationTokenSource? pitchPreviewCancellation;
    private long pitchPreviewGeneration;
    private string? selectedAudioFolderPath;
    private AudioSourceInfo? selectedLibrarySource;
    private CancellationTokenSource? audioFolderScanCancellation;
    private readonly List<FileSystemWatcher> audioFolderWatchers = [];
    private readonly Dictionary<string, (DateTime LastWriteUtc, IReadOnlyList<PitchPoint> Contour)> pitchContourCache =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (DateTime LastWriteUtc, DateTime LastAccessUtc, WaveformPeak[] Peaks)> audioWaveformCache =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (DateTime LastWriteUtc, string Error)> audioWaveformFailures =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, byte> pendingAudioWaveforms =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim audioWaveformConcurrency = new(2);

    public MainForm()
    {
        DoubleBuffered = true;
        Text = "OtoShelf";
        Width = 1400; Height = 850; KeyPreview = true; MinimumSize = new Size(1000, 650); Font = new Font("Yu Gothic UI", 9F);
        kindBox.Items.AddRange(Enum.GetNames<VoiceUnitKind>());
        kindBox.SelectedItem = VoiceUnitKind.CV.ToString();
        playbackTimer.Tick += (_, _) => CheckPlayback();
        BuildUi();
        RefreshAudioSourceSelector(null);
        UpdateWindowTitle();
        KeyDown += OnKeyDown;
        KeyUp += OnKeyUp;
        FormClosing += OnFormClosing;
    }

    private void BuildUi()
    {
        BackColor = UiTheme.AppBackground;
        ForeColor = UiTheme.TextPrimary;

        var menu = new MenuStrip
        {
            Dock = DockStyle.Top,
            BackColor = UiTheme.SurfaceElevated,
            ForeColor = UiTheme.TextPrimary,
            Renderer = UiTheme.CreateMenuRenderer()
        };
        var file = new ToolStripMenuItem("ファイル");
        file.DropDownItems.Add("新しいキャラクター", null, (_, _) => CreateNewCharacter());
        file.DropDownItems.Add("歌唱音源を追加...", null, (_, _) => OpenWave());
        file.DropDownItems.Add("プロジェクトを開く", null, (_, _) => OpenProject());
        file.DropDownItems.Add("本家JSONをインポート...", null, (_, _) => ImportNativeProject());
        file.DropDownItems.Add("プロジェクトを保存", null, (_, _) => SaveProject());
        file.DropDownItems.Add("本家JSON形式で書き出し...", null, (_, _) => ExportNativeProject());
        file.DropDownItems.Add("選択範囲をWAV書き出し...", null, (_, _) => ExportSelectedRange());

        var editMenu = new ToolStripMenuItem("編集");
        editMenu.DropDownItems.Add("元に戻す (Ctrl+Z)", null, (_, _) => Undo());
        editMenu.DropDownItems.Add("やり直し (Ctrl+Y)", null, (_, _) => Redo());
        editMenu.DropDownItems.Add(new ToolStripSeparator());
        editMenu.DropDownItems.Add("選択音素を更新", null, (_, _) => EditSelected());
        editMenu.DropDownItems.Add("選択音素を削除", null, (_, _) => DeleteSelected());

        var optionMenu = new ToolStripMenuItem("オプション");
        optionMenu.DropDownItems.Add("設定...", null, (_, _) => OpenSettingsDialog());

        var toolsMenu = new ToolStripMenuItem("ツール");
        toolsMenu.DropDownItems.Add("キャラクター分析 (音域・音節長)...", null, (_, _) => OpenCharacterAnalyticsDialog());
        toolsMenu.DropDownItems.Add("切り出しWAVキャッシュを整理", null, (_, _) => CleanupClipCacheNow());

        var helpMenu = new ToolStripMenuItem("ヘルプ");
        helpMenu.DropDownItems.Add("操作ショートカット...", null, (_, _) => ShowShortcutsHelp());
        helpMenu.DropDownItems.Add("OtoShelf について", null, (_, _) => ShowAboutDialog());

        menu.Items.Add(file);
        menu.Items.Add(editMenu);
        menu.Items.Add(optionMenu);
        menu.Items.Add(toolsMenu);
        menu.Items.Add(helpMenu);

        var content = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.AppBackground };
        var navigation = new Panel { Dock = DockStyle.Left, Width = 115, BackColor = UiTheme.NavBackground, Padding = new Padding(8) };
        var work = workArea;
        work.Controls.AddRange([pagePanels[2], pagePanels[1], pagePanels[0]]);

        navIcon.MouseDown += OnNavIconMouseDown;
        navIcon.MouseMove += OnNavIconMouseMove;
        navIcon.MouseUp += (_, _) => navDragPending = false;
        navFileLabel.MouseDown += OnNavIconMouseDown;
        navFileLabel.MouseMove += OnNavIconMouseMove;
        navFileLabel.MouseUp += (_, _) => navDragPending = false;
        lyricNavButton.Click += (_, _) => ShowPage(1);
        cutNavButton.Click += (_, _) => ShowPage(0);
        audioListNavButton.Click += (_, _) => ShowPage(2);
        StyleNavButton(cutNavButton);
        StyleNavButton(lyricNavButton);
        StyleNavButton(audioListNavButton);
        navigation.Controls.Add(audioListNavButton);
        navigation.Controls.Add(lyricNavButton);
        navigation.Controls.Add(cutNavButton);
        navigation.Controls.Add(navFileLabel);
        navigation.Controls.Add(navIcon);
        content.Controls.Add(work);
        content.Controls.Add(navigation);

        var statusPanel = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 26,
            BackColor = UiTheme.SurfaceElevated,
            Padding = new Padding(8, 0, 8, 0)
        };
        status.Dock = DockStyle.Fill;
        status.AutoSize = false;
        status.ForeColor = UiTheme.TextPrimary;
        status.TextAlign = ContentAlignment.MiddleLeft;
        statusPanel.Controls.Add(status);

        Controls.Add(content);
        Controls.Add(statusPanel);
        Controls.Add(menu);
        MainMenuStrip = menu;

        var cutPage = pagePanels[0];
        var cutLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, BackColor = UiTheme.AppBackground };
        cutLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        cutLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        cutLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var header = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, BackColor = UiTheme.SurfacePanel, Padding = new Padding(6, 4, 4, 3) };
        StyleInput(audioSourceSelector);
        audioSourceSelector.SelectedIndexChanged += (_, _) => SelectAudioSource();
        audioFileLabel.Width = 210;
        audioFileLabel.ForeColor = UiTheme.TextMuted;
        StyleInput(rowDurationSelector);
        rowDurationSelector.Items.AddRange(["4秒", "5秒", "6秒", "8秒", "10秒"]);
        rowDurationSelector.SelectedItem = "5秒";
        rowDurationSelector.SelectedIndexChanged += (_, _) =>
        {
            if (suppressRowDurationSync)
                return;
            var seconds = rowDurationSelector.SelectedItem?.ToString() switch
            {
                "4秒" => 4.0,
                "6秒" => 6.0,
                "8秒" => 8.0,
                "10秒" => 10.0,
                _ => 5.0
            };
            waveform.RowDurationSeconds = seconds;
        };
        header.Controls.Add(audioSourceSelector);
        header.Controls.Add(audioFileLabel);
        header.Controls.Add(lyricProgress);
        header.Controls.Add(new Label { Text = "1段幅", AutoSize = true, ForeColor = UiTheme.TextMuted, Padding = new Padding(10, 6, 2, 0) });
        header.Controls.Add(rowDurationSelector);

        var lyricPanel = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.SurfacePanel, Padding = new Padding(6, 3, 6, 3) };
        var lyricHeader = new Panel { Dock = DockStyle.Top, Height = 26, BackColor = UiTheme.SurfacePanel };
        lyricHeader.Controls.Add(new Label
        {
            Text = "歌詞（ひらがな・カタカナ / 「息」「br」対応）",
            Dock = DockStyle.Fill,
            ForeColor = UiTheme.TextMuted,
            TextAlign = ContentAlignment.MiddleLeft
        });
        var lyricQuickButtons = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            WrapContents = false,
            BackColor = UiTheme.SurfacePanel,
            Padding = Padding.Empty
        };
        AddQuickLyricButton(lyricQuickButtons, "+ 息", OnQuickBreathClicked);
        AddQuickLyricButton(lyricQuickButtons, "→ わ", () => ApplyQuickLyricReplacement("わ"));
        AddQuickLyricButton(lyricQuickButtons, "→ お", () => ApplyQuickLyricReplacement("お"));
        AddQuickLyricButton(lyricQuickButtons, "→ を", () => ApplyQuickLyricReplacement("を"));
        AddQuickLyricButton(lyricQuickButtons, "Del", () => ApplyQuickLyricReplacement(string.Empty));
        lyricHeader.Controls.Add(lyricQuickButtons);
        lyricInputBox.TextChanged += (_, _) => OnLyricInputChanged();
        lyricInputBox.Leave += (_, _) => CommitPendingLyricEdit();
        lyricPanel.Controls.Add(lyricInputBox);
        lyricPanel.Controls.Add(lyricHeader);

        var cutToolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            BackColor = UiTheme.SurfacePanel,
            Padding = new Padding(4, 3, 4, 3)
        };
        AddButton(cutToolbar, "再生 (Space)", PlaySelection);
        AddButton(cutToolbar, "登録 (Shift)", AddPhoneme, primary: true);
        AddButton(cutToolbar, "更新", EditSelected);
        AddButton(cutToolbar, "削除", DeleteSelected);
        AddButton(cutToolbar, "★", ToggleFavorite);
        AddButton(cutToolbar, "音程推定", FillPitchEstimate);
        AddButton(cutToolbar, "Undo", Undo);
        AddButton(cutToolbar, "Redo", Redo);
        StyleInput(labelBox);
        StyleInput(kindBox);
        StyleInput(prevBox);
        StyleInput(nextBox);
        StyleInput(pitchBox);
        StyleInput(cueBox);
        StyleInput(useCountBox);
        StyleInput(memoBox);
        AddLabeledControl(cutToolbar, "発音", labelBox);
        AddLabeledControl(cutToolbar, "種別", kindBox);
        AddLabeledControl(cutToolbar, "前母音", prevBox);
        AddLabeledControl(cutToolbar, "次子音", nextBox);
        AddLabeledControl(cutToolbar, "音程", pitchBox);
        AddLabeledControl(cutToolbar, "cue(s)", cueBox);
        AddLabeledControl(cutToolbar, "回数", useCountBox);
        AddLabeledControl(cutToolbar, "メモ", memoBox);

        var cutTopArea = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.SurfacePanel };
        cutTopArea.Controls.Add(lyricPanel);
        cutTopArea.Controls.Add(cutToolbar);

        var cutSplitContainer = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            BackColor = UiTheme.GridLine,
            SplitterWidth = 4,
            FixedPanel = FixedPanel.Panel1
        };
        var splitterInitialized = false;
        cutSplitContainer.SizeChanged += (_, _) =>
        {
            if (splitterInitialized)
                return;

            const int desiredPanel1Min = 96;
            const int desiredPanel2Min = 160;
            var available = cutSplitContainer.Height - cutSplitContainer.SplitterWidth;
            if (available < desiredPanel1Min + desiredPanel2Min)
                return;

            splitterInitialized = true;
            cutSplitContainer.Panel1MinSize = desiredPanel1Min;
            cutSplitContainer.Panel2MinSize = desiredPanel2Min;
            cutSplitContainer.SplitterDistance = Math.Clamp(118, desiredPanel1Min, available - desiredPanel2Min);
        };
        cutSplitContainer.Panel1.Controls.Add(cutTopArea);
        waveform.Dock = DockStyle.Fill;
        cutSplitContainer.Panel2.Controls.Add(waveform);

        cutLayout.Controls.Add(header, 0, 0);
        cutLayout.Controls.Add(cutSplitContainer, 0, 1);
        cutPage.Controls.Add(cutLayout);
        cueBox.TextChanged += (_, _) =>
        {
            if (!suppressCueBoxChange)
                cueBoxModifiedByUser = true;
        };
        waveform.SelectionChanged += (_, _) =>
        {
            if (suppressWaveformSelection)
                return;
            if (waveform.SelectionEnd <= waveform.SelectionStart && selectedPhonemeId.HasValue)
            {
                selectedPhonemeId = null;
                waveform.SelectPhoneme(null);
                SyncGridSelection(null);
                UpdateNavWavBadge();
            }
            pitchBox.Clear();
            SetCueBoxValue(waveform.SelectionStart, userModified: false);
            UpdateStatus();
        };
        waveform.SelectionPlayRequested += (_, _) => PlaySelection();
        waveform.PhonemeSelected += (_, args) => OnWaveformPhonemeSelected(args.Entry);
        waveform.PhonemePlayRequested += (_, args) =>
        {
            OnWaveformPhonemeSelected(args.Entry);
            PlaySelection();
        };
        waveform.PhonemeBoundaryEdited += (_, args) => OnWaveformBoundaryEdited(args);
        waveform.RowDurationChanged += (_, _) => SyncRowDurationSelector();

        var filter = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = UiTheme.SurfacePanel,
            Padding = new Padding(6, 4, 6, 4)
        };
        var filterRow1 = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, BackColor = UiTheme.SurfacePanel };
        var filterRow2 = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, BackColor = UiTheme.SurfacePanel };
        StyleInput(fileNameSearch);
        StyleInput(vowelSearch);
        StyleInput(consonantSearch);
        StyleInput(prevVowelSearch);
        StyleInput(nextConsonantSearch);
        StyleInput(searchBox);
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
        StyleInput(phoneticAttributeBox);
        exactBox.ForeColor = UiTheme.TextPrimary;
        autoPlayTableBox.ForeColor = UiTheme.TextPrimary;
        autoPlayTableBox.Checked = appSettings.AutoPlayOnTableSelect;
        autoPlayTableBox.CheckedChanged += (_, _) =>
        {
            appSettings.AutoPlayOnTableSelect = autoPlayTableBox.Checked;
            AppSettingsStore.Save(appSettings);
        };
        filterRow1.Controls.Add(new Label { Text = "ファイル名", AutoSize = true, ForeColor = UiTheme.TextMuted, Padding = new Padding(2, 7, 0, 0) });
        filterRow1.Controls.Add(fileNameSearch);
        filterRow1.Controls.Add(new Label { Text = "母音", AutoSize = true, ForeColor = UiTheme.TextMuted, Padding = new Padding(6, 7, 0, 0) });
        filterRow1.Controls.Add(vowelSearch);
        filterRow1.Controls.Add(new Label { Text = "子音", AutoSize = true, ForeColor = UiTheme.TextMuted, Padding = new Padding(6, 7, 0, 0) });
        filterRow1.Controls.Add(consonantSearch);
        filterRow1.Controls.Add(new Label { Text = "前の母音", AutoSize = true, ForeColor = UiTheme.TextMuted, Padding = new Padding(6, 7, 0, 0) });
        filterRow1.Controls.Add(prevVowelSearch);
        filterRow1.Controls.Add(new Label { Text = "次の子音", AutoSize = true, ForeColor = UiTheme.TextMuted, Padding = new Padding(6, 7, 0, 0) });
        filterRow1.Controls.Add(nextConsonantSearch);
        filterRow1.Controls.Add(new Label { Text = "属性", AutoSize = true, ForeColor = UiTheme.TextMuted, Padding = new Padding(6, 7, 0, 0) });
        filterRow1.Controls.Add(phoneticAttributeBox);
        filterRow1.Controls.Add(exactBox);
        filterRow1.Controls.Add(autoPlayTableBox);

        filterRow2.Controls.Add(new Label { Text = "フリー検索 (|| でOR)", AutoSize = true, ForeColor = UiTheme.TextMuted, Padding = new Padding(2, 7, 0, 0) });
        filterRow2.Controls.Add(searchBox);
        AddButton(filterRow2, "検索", () => ApplyFilter(forcePopulateTable: true), primary: true);
        AddButton(filterRow2, "クリア", ClearFilters);
        AddButton(filterRow2, "現在モーラ候補", ShowMoraCandidates);
        AddButton(filterRow2, "選択候補を割当", UseSelectedCandidate);
        AddButton(filterRow2, "候補解除", ClearCandidateFilter);
        filter.Controls.Add(filterRow1, 0, 0);
        filter.Controls.Add(filterRow2, 0, 1);

        searchBox.TextChanged += (_, _) => ApplyFilter();
        fileNameSearch.TextChanged += (_, _) => ApplyFilter();
        vowelSearch.TextChanged += (_, _) => ApplyFilter();
        consonantSearch.TextChanged += (_, _) => ApplyFilter();
        prevVowelSearch.TextChanged += (_, _) => ApplyFilter();
        nextConsonantSearch.TextChanged += (_, _) => ApplyFilter();
        phoneticAttributeBox.SelectedIndexChanged += (_, _) => ApplyFilter();
        exactBox.CheckedChanged += (_, _) => ApplyFilter();
        ConfigureGrid();
        grid.ReadOnly = false;
        grid.EditMode = DataGridViewEditMode.EditOnEnter;
        grid.BorderStyle = BorderStyle.None;
        grid.BackgroundColor = UiTheme.GridBackground;
        grid.ForeColor = UiTheme.TextPrimary;
        grid.DefaultCellStyle.BackColor = UiTheme.GridBackground;
        grid.DefaultCellStyle.ForeColor = UiTheme.TextPrimary;
        grid.DefaultCellStyle.SelectionBackColor = UiTheme.SelectionBackground;
        grid.DefaultCellStyle.SelectionForeColor = UiTheme.TextPrimary;
        grid.AlternatingRowsDefaultCellStyle.BackColor = UiTheme.GridAlternateRow;
        grid.AlternatingRowsDefaultCellStyle.ForeColor = UiTheme.TextPrimary;
        grid.GridColor = UiTheme.GridLine;
        grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
        grid.ColumnHeadersDefaultCellStyle.BackColor = UiTheme.GridHeaderBackground;
        grid.ColumnHeadersDefaultCellStyle.ForeColor = UiTheme.TextPrimary;
        grid.EnableHeadersVisualStyles = false;
        grid.CellFormatting += OnGridCellFormatting;
        grid.ColumnHeaderMouseClick += OnGridColumnHeaderMouseClick;
        grid.CellMouseDown += OnGridCellMouseDown;
        grid.CellBeginEdit += (_, _) => pendingGridEditBeforeState ??= CaptureEditorState();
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
            status.Text = "入力値が不正です（使用回数は 0 以上の整数を入力してください）。";
        };
        grid.SelectionChanged += (_, _) =>
        {
            if (!suppressSelectionLoad)
                LoadSelected();
        };
        EnableDoubleBuffering(grid);
        EnableDoubleBuffering(audioListView);
        EnableDoubleBuffering(audioFolderTree);
        pagePanels[1].Controls.Add(grid);
        pagePanels[1].Controls.Add(filter);
        ConfigureAudioListPage(pagePanels[2]);
        ShowPage(0);
        UpdateNavWavBadge();
    }

    private void ConfigureAudioListPage(Panel page)
    {
        audioListView.BackColor = UiTheme.GridBackground;
        audioListView.ForeColor = UiTheme.TextPrimary;
        audioListView.OwnerDraw = true;
        audioListView.Columns.Add("歌唱音源", 160);
        audioListView.Columns.Add("形式", 48);
        audioListView.Columns.Add("長さ", 60);
        audioListView.Columns.Add("Hz", 55);
        audioListView.Columns.Add("bit", 38);
        audioListView.Columns.Add("ch", 34);
        audioListView.Columns.Add("音素", 44);
        audioListView.Columns.Add("★", 30);
        audioListView.Columns.Add("状態", 108);
        audioListView.Columns.Add("一致音素", 96);
        audioListView.Columns.Add("波形", 125);
        audioListView.DrawColumnHeader += (_, e) =>
        {
            using var bg = new SolidBrush(UiTheme.GridHeaderBackground);
            using var border = new Pen(UiTheme.GridLine);
            e.Graphics.FillRectangle(bg, e.Bounds);
            e.Graphics.DrawLine(border, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            e.Graphics.DrawLine(border, e.Bounds.Right - 1, e.Bounds.Top + 3, e.Bounds.Right - 1, e.Bounds.Bottom - 4);
            TextRenderer.DrawText(
                e.Graphics,
                e.Header?.Text ?? string.Empty,
                audioListView.Font,
                Rectangle.Inflate(e.Bounds, -4, 0),
                UiTheme.TextPrimary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        };
        audioListView.DrawItem += (_, e) =>
        {
            if (audioListView.View != View.Details)
                e.DrawDefault = true;
        };
        audioListView.DrawSubItem += (_, e) =>
        {
            var isSelected = e.Item?.Selected == true;
            var rowBg = isSelected
                ? UiTheme.SelectionBackground
                : e.ItemIndex % 2 == 1
                    ? UiTheme.GridAlternateRow
                    : UiTheme.GridBackground;
            using (var bgBrush = new SolidBrush(rowBg))
                e.Graphics.FillRectangle(bgBrush, e.Bounds);
            using (var linePen = new Pen(Color.FromArgb(40, UiTheme.GridLine)))
                e.Graphics.DrawLine(linePen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);

            if (e.ColumnIndex == 10)
            {
                DrawAudioWaveformThumbnail(e);
            }
            else
            {
                TextRenderer.DrawText(
                    e.Graphics,
                    e.SubItem?.Text ?? string.Empty,
                    audioListView.Font,
                    Rectangle.Inflate(e.Bounds, -4, 0),
                    UiTheme.TextPrimary,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        };
        audioListView.SelectedIndexChanged += (_, _) => SelectAudioListSource();
        audioListView.ColumnClick += (_, e) => SortAudioList(e.Column);
        audioListView.DoubleClick += (_, _) => OpenMatchedPhoneme();
        audioListView.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.Handled = e.SuppressKeyPress = true;
                OpenAudioListSelection();
            }
            else if (e.KeyCode == Keys.Escape)
            {
                e.Handled = e.SuppressKeyPress = true;
                if (player is not null)
                    StopPlayback();
                else
                    audioFolderTree.Focus();
            }
        };
        audioLibrarySearch.TextChanged += (_, _) => RefreshAudioSourceList(activeAudioPath);
        uiToolTip.SetToolTip(audioLibrarySearch, "スペース: AND / ||: OR / -語句: 除外検索（ファイル・タグ・音素）");
        audioListView.ItemDrag += (_, e) =>
        {
            if (e.Item is not ListViewItem item || item.Tag is not AudioSourceInfo source
                || string.IsNullOrWhiteSpace(source.ResolvedPath) || !File.Exists(source.ResolvedPath))
                return;

            var data = new DataObject(DataFormats.FileDrop, new[] { source.ResolvedPath });
            isInternalFileDrag = true;
            try
            {
                if (DoDragDrop(data, DragDropEffects.Copy) == DragDropEffects.Copy)
                    status.Text = $"DAWへ音声ファイルを渡しました: {Path.GetFileName(source.ResolvedPath)}";
            }
            finally
            {
                isInternalFileDrag = false;
            }
        };
        AttachLibraryDropTargets(audioFolderTree, audioListView, pagePanels[2]);
        audioPitchPreview.SeekRequested += (_, seconds) => SeekAudioListPlayback(seconds);

        audioFolderTree.DrawNode += (_, e) =>
        {
            if (e.Node is null)
                return;
            var selected = (e.State & TreeNodeStates.Selected) != 0;
            using (var bg = new SolidBrush(selected ? UiTheme.SelectionBackground : UiTheme.GridBackground))
                e.Graphics.FillRectangle(bg, e.Bounds);
            TextRenderer.DrawText(
                e.Graphics,
                e.Node.Text,
                e.Node.NodeFont ?? audioFolderTree.Font,
                e.Bounds,
                UiTheme.TextPrimary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        };
        audioFolderTree.BeforeExpand += ExpandAudioFolderNode;
        audioFolderTree.AfterSelect += (_, e) =>
        {
            if (suppressAudioFolderSelection || e.Node is not TreeNode node)
                return;
            selectedAudioFolderPath = node.Tag as string;
            RefreshAudioSourceList(activeAudioPath);
        };
        audioFolderTree.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.Handled = e.SuppressKeyPress = true;
                if (audioListView.Items.Count > 0 && audioListView.SelectedItems.Count == 0)
                    audioListView.Items[0].Selected = true;
                audioListView.Focus();
            }
        };

        var folderToolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            BackColor = UiTheme.SurfacePanel,
            Padding = new Padding(4)
        };
        var addFolderButton = new Button { Text = "フォルダー追加", AutoSize = true };
        var rescanButton = new Button { Text = "再スキャン", AutoSize = true };
        var bookmarkButton = new Button { Text = "★ お気に入り", AutoSize = true };
        var bulkEditButton = new Button { Text = "複数素材を編集", AutoSize = true };
        addFolderButton.Click += async (_, _) => await RegisterAudioFolderAsync();
        rescanButton.Click += async (_, _) => await RescanAudioFoldersAsync();
        bookmarkButton.Click += (_, _) => ToggleAudioBookmark();
        bulkEditButton.Click += (_, _) => EditSelectedSourcesInBulk();
        var relinkButton = new Button { Text = "音源を再リンク", AutoSize = true };
        relinkButton.Click += async (_, _) => await RelinkSelectedAudioSourceAsync();
        StyleButton(addFolderButton, primary: true);
        StyleButton(rescanButton);
        StyleButton(bookmarkButton);
        StyleButton(bulkEditButton);
        StyleButton(relinkButton);
        folderToolbar.Controls.Add(addFolderButton);
        folderToolbar.Controls.Add(rescanButton);
        folderToolbar.Controls.Add(bookmarkButton);
        folderToolbar.Controls.Add(bulkEditButton);
        folderToolbar.Controls.Add(relinkButton);
        audioFolderChangeTimer.Tick += async (_, _) =>
        {
            audioFolderChangeTimer.Stop();
            await RescanAudioFoldersAsync();
        };

        var folderPanel = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.AppBackground };
        folderPanel.Controls.Add(audioFolderTree);
        folderPanel.Controls.Add(folderToolbar);

        var sourceListPanel = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.AppBackground };
        var searchToolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            BackColor = UiTheme.SurfacePanel,
            Padding = new Padding(4)
        };
        searchToolbar.Controls.Add(new Label
        {
            Text = "素材・音素検索",
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            Padding = new Padding(0, 6, 0, 0)
        });
        StyleInput(audioLibrarySearch);
        searchToolbar.Controls.Add(audioLibrarySearch);
        var openPhonemeButton = new Button { Text = "一致音素を開く", AutoSize = true };
        StyleButton(openPhonemeButton, primary: true);
        openPhonemeButton.Click += (_, _) => OpenMatchedPhoneme();
        searchToolbar.Controls.Add(openPhonemeButton);
        var clearSearchButton = new Button { Text = "クリア", AutoSize = true };
        StyleButton(clearSearchButton);
        clearSearchButton.Click += (_, _) => audioLibrarySearch.Clear();
        searchToolbar.Controls.Add(clearSearchButton);
        audioListPlayButton = new Button { Text = "▶ 再生", AutoSize = true };
        StyleButton(audioListPlayButton);
        audioListPlayButton.Click += (_, _) =>
        {
            if (activeAudioListPlaybackPath is not null && player is not null)
                StopPlayback();
            else
                PlaySelectedAudioListSource();
        };
        searchToolbar.Controls.Add(audioListPlayButton);

        audioListAutoPlayBox.ForeColor = UiTheme.TextPrimary;
        audioListLoopBox.ForeColor = UiTheme.TextPrimary;
        audioListContinuousBox.ForeColor = UiTheme.TextPrimary;
        audioListAutoPlayBox.Checked = appSettings.AutoPlayAudioListOnSelect;
        audioListLoopBox.Checked = appSettings.LoopAudioListPlayback;
        audioListContinuousBox.Checked = appSettings.ContinuousAudioListPlayback;
        audioListAutoPlayBox.CheckedChanged += (_, _) => PersistAudioListPlaybackSettings();
        audioListLoopBox.CheckedChanged += (_, _) => PersistAudioListPlaybackSettings();
        audioListContinuousBox.CheckedChanged += (_, _) => PersistAudioListPlaybackSettings();
        searchToolbar.Controls.Add(audioListAutoPlayBox);
        searchToolbar.Controls.Add(audioListLoopBox);
        searchToolbar.Controls.Add(audioListContinuousBox);

        togglePreviewPaneButton = new Button { Text = "ピッチ詳細 ◀", AutoSize = true };
        StyleButton(togglePreviewPaneButton);
        togglePreviewPaneButton.Click += (_, _) => ToggleAudioPreviewPane();
        searchToolbar.Controls.Add(togglePreviewPaneButton);
        sourceListPanel.Controls.Add(audioListView);
        sourceListPanel.Controls.Add(searchToolbar);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, BackColor = UiTheme.AppBackground };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 23));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 35));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(folderPanel, 0, 0);
        layout.Controls.Add(sourceListPanel, 1, 0);

        var preview = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.AppBackground, Padding = new Padding(8) };
        var previewHeader = new Panel { Dock = DockStyle.Top, Height = 30, BackColor = UiTheme.AppBackground };
        togglePitchGraphButton = new Button { Text = "▼ ピッチグラフ", Dock = DockStyle.Right, AutoSize = true };
        StyleButton(togglePitchGraphButton);
        togglePitchGraphButton.Click += (_, _) => ToggleAudioPitchGraph();
        previewHeader.Controls.Add(audioPreviewTitle);
        previewHeader.Controls.Add(togglePitchGraphButton);
        preview.Controls.Add(audioPitchPreview);
        preview.Controls.Add(audioPreviewStatus);
        preview.Controls.Add(previewHeader);
        audioListLayout = layout;
        audioPreviewPane = preview;
        var sourceProperties = new TableLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 142,
            ColumnCount = 2,
            RowCount = 3,
            BackColor = UiTheme.SurfacePanel,
            Padding = new Padding(6)
        };
        sourceProperties.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 72));
        sourceProperties.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        sourceProperties.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        sourceProperties.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        sourceProperties.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        sourceProperties.Controls.Add(new Label
        {
            Text = "タグ",
            ForeColor = UiTheme.TextMuted,
            TextAlign = ContentAlignment.MiddleLeft,
            Dock = DockStyle.Fill
        }, 0, 0);
        StyleInput(audioSourceTags);
        sourceProperties.Controls.Add(audioSourceTags, 1, 0);
        sourceProperties.Controls.Add(new Label
        {
            Text = "メモ",
            ForeColor = UiTheme.TextMuted,
            TextAlign = ContentAlignment.TopLeft,
            Dock = DockStyle.Fill
        }, 0, 1);
        StyleInput(audioSourceMemo);
        sourceProperties.Controls.Add(audioSourceMemo, 1, 1);
        var savePropertiesButton = new Button { Text = "素材情報を保存", AutoSize = true, Anchor = AnchorStyles.Right };
        StyleButton(savePropertiesButton, primary: true);
        savePropertiesButton.Click += (_, _) => SaveSelectedAudioSourceProperties();
        sourceProperties.Controls.Add(savePropertiesButton, 1, 2);
        preview.Controls.Add(sourceProperties);
        layout.Controls.Add(preview, 2, 0);
        page.Controls.Add(layout);
        ApplyAudioListPreviewCollapseState();
    }

    private void ToggleAudioPreviewPane()
    {
        appSettings.CollapseAudioPreviewPane = !appSettings.CollapseAudioPreviewPane;
        AppSettingsStore.Save(appSettings);
        ApplyAudioListPreviewCollapseState();
        if (!appSettings.CollapseAudioPreviewPane && activePageIndex == 2)
            ShowActiveAudioPitchPreview();
    }

    private void ToggleAudioPitchGraph()
    {
        appSettings.CollapseAudioPitchGraph = !appSettings.CollapseAudioPitchGraph;
        AppSettingsStore.Save(appSettings);
        ApplyAudioListPreviewCollapseState();
        if (!appSettings.CollapseAudioPitchGraph && !appSettings.CollapseAudioPreviewPane && activePageIndex == 2)
            ShowActiveAudioPitchPreview();
    }

    private void ApplyAudioListPreviewCollapseState()
    {
        if (audioListLayout is not null && audioListLayout.ColumnStyles.Count >= 3 && audioPreviewPane is not null)
        {
            if (appSettings.CollapseAudioPreviewPane)
            {
                audioPreviewPane.Visible = false;
                audioListLayout.ColumnStyles[1].Width = 77;
                audioListLayout.ColumnStyles[2].Width = 0;
            }
            else
            {
                audioPreviewPane.Visible = true;
                audioListLayout.ColumnStyles[1].Width = 42;
                audioListLayout.ColumnStyles[2].Width = 35;
            }
        }

        audioPitchPreview.Visible = !appSettings.CollapseAudioPreviewPane && !appSettings.CollapseAudioPitchGraph;
        audioPreviewStatus.Visible = !appSettings.CollapseAudioPreviewPane;

        if (togglePreviewPaneButton is not null)
            togglePreviewPaneButton.Text = appSettings.CollapseAudioPreviewPane ? "ピッチ詳細 ◀" : "ピッチ詳細 ▶";
        if (togglePitchGraphButton is not null)
            togglePitchGraphButton.Text = appSettings.CollapseAudioPitchGraph ? "▶ ピッチグラフ" : "▼ ピッチグラフ";
    }

    private sealed record AudioSourceChoice(AudioSourceInfo Source, string DisplayName);
    private sealed record PhoneticAttributeChoice(PhoneticAttributeFilter Filter, string Label)
    {
        public override string ToString() => Label;
    }
    private sealed record AudioSourceEditorState(
        AudioSourceInfo Source,
        bool IsBookmarked,
        List<string> Tags,
        string Memo,
        string Lyrics);
    private sealed record EditorState(
        List<PhonemeEntry> Phonemes,
        List<LyricAssignment> Assignments,
        string ProjectLyrics,
        string ActiveLyrics,
        string? LyricSequenceAudioPath,
        int LyricIndex,
        List<AudioSourceEditorState> AudioSources,
        List<string> SelectedAudioSourcePaths,
        Guid? SelectedPhonemeId);

    private void RefreshAudioSourceSelector(string? selectedPath)
    {
        suppressAudioSourceSelection = true;
        try
        {
            var choices = project.AudioSources.Select(source =>
            {
                var fileName = Path.GetFileName(source.ResolvedPath);
                var displayName = string.IsNullOrWhiteSpace(fileName)
                    ? string.IsNullOrWhiteSpace(source.FileName) ? source.OriginalPath : source.FileName
                    : fileName;
                return new AudioSourceChoice(source, displayName);
            }).ToList();
            audioSourceSelector.DisplayMember = nameof(AudioSourceChoice.DisplayName);
            audioSourceSelector.DataSource = choices;
            audioSourceSelector.SelectedItem = string.IsNullOrWhiteSpace(selectedPath)
                ? null
                : choices.FirstOrDefault(choice => SameAudioPath(choice.Source.ResolvedPath, selectedPath));
        }
        finally
        {
            suppressAudioSourceSelection = false;
        }

        RefreshAudioFolderTree(null);
        RefreshAudioSourceList(selectedPath);
    }

    private void RefreshAudioFolderTree(string? selectedPath)
    {
        suppressAudioFolderSelection = true;
        audioFolderTree.BeginUpdate();
        try
        {
            audioFolderTree.Nodes.Clear();
            var allNode = new TreeNode(FormatFolderNodeText("すべての音源", null)) { Name = "すべての音源" };
            var bookmarksNode = new TreeNode(FormatFolderNodeText("★ お気に入り", BookmarksFolderTag))
            {
                Name = "★ お気に入り",
                Tag = BookmarksFolderTag
            };
            audioFolderTree.Nodes.Add(allNode);
            audioFolderTree.Nodes.Add(bookmarksNode);
            TreeNode? selectedNode = null;
            if (string.Equals(selectedPath, BookmarksFolderTag, StringComparison.Ordinal))
                selectedNode = bookmarksNode;
            foreach (var folder in project.AudioFolders
                         .Distinct(StringComparer.OrdinalIgnoreCase)
                         .OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
            {
                var node = CreateAudioFolderNode(folder);
                audioFolderTree.Nodes.Add(node);
                if (!string.IsNullOrWhiteSpace(selectedPath) && SameAudioPath(folder, selectedPath))
                    selectedNode = node;
            }

            selectedAudioFolderPath = selectedNode?.Tag as string;
            audioFolderTree.SelectedNode = selectedNode ?? allNode;
        }
        finally
        {
            audioFolderTree.EndUpdate();
            suppressAudioFolderSelection = false;
        }
    }

    private TreeNode CreateAudioFolderNode(string path)
    {
        var trimmedPath = Path.TrimEndingDirectorySeparator(path);
        var name = Path.GetFileName(trimmedPath);
        var baseName = string.IsNullOrWhiteSpace(name) ? path : name;
        var node = new TreeNode(FormatFolderNodeText(baseName, path))
        {
            Name = baseName,
            Tag = path,
            ToolTipText = path
        };
        if (Directory.Exists(path))
            node.Nodes.Add(new TreeNode());
        return node;
    }

    private void ExpandAudioFolderNode(object? sender, TreeViewCancelEventArgs e)
    {
        if (e.Node is not TreeNode node || node.Tag is not string path
            || node.Nodes.Count != 1 || node.Nodes[0].Tag is not null)
            return;

        node.Nodes.Clear();
        try
        {
            foreach (var childPath in Directory.EnumerateDirectories(path).OrderBy(child => child, StringComparer.OrdinalIgnoreCase))
                node.Nodes.Add(CreateAudioFolderNode(childPath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            status.Text = $"サブフォルダーを表示できませんでした: {ex.Message}";
        }
    }

    private void UpdateAudioFolderTreeCounts()
    {
        if (audioFolderTree.Nodes.Count == 0)
            return;

        audioFolderTree.BeginUpdate();
        try
        {
            UpdateFolderNodesRecursive(audioFolderTree.Nodes);
        }
        finally
        {
            audioFolderTree.EndUpdate();
        }
    }

    private void UpdateFolderNodesRecursive(TreeNodeCollection nodes)
    {
        foreach (TreeNode node in nodes)
        {
            if (node.Nodes.Count == 1 && node.Nodes[0].Tag is null && string.IsNullOrEmpty(node.Nodes[0].Text))
            {
                if (!string.IsNullOrEmpty(node.Name))
                    node.Text = FormatFolderNodeText(node.Name, node.Tag as string);
                continue;
            }

            if (!string.IsNullOrEmpty(node.Name))
                node.Text = FormatFolderNodeText(node.Name, node.Tag as string);
            if (node.Nodes.Count > 0)
                UpdateFolderNodesRecursive(node.Nodes);
        }
    }

    private string FormatFolderNodeText(string baseName, string? folderTag)
    {
        var count = string.IsNullOrWhiteSpace(folderTag)
            ? project.AudioSources.Count
            : string.Equals(folderTag, BookmarksFolderTag, StringComparison.Ordinal)
                ? project.AudioSources.Count(source => source.IsBookmarked)
                : project.AudioSources.Count(source => IsPathWithinFolder(
                    string.IsNullOrWhiteSpace(source.ResolvedPath) ? source.OriginalPath : source.ResolvedPath,
                    folderTag));
        return $"{baseName} ({count})";
    }

    private void SelectAudioSourceControls(string? selectedPath, IReadOnlyCollection<string>? selectedListPaths = null)
    {
        suppressAudioSourceSelection = true;
        try
        {
            var choices = audioSourceSelector.Items.Cast<AudioSourceChoice>();
            audioSourceSelector.SelectedItem = string.IsNullOrWhiteSpace(selectedPath)
                ? null
                : choices.FirstOrDefault(choice => SameAudioPath(choice.Source.ResolvedPath, selectedPath));
        }
        finally
        {
            suppressAudioSourceSelection = false;
        }

        SelectAudioListPaths(selectedListPaths ?? (string.IsNullOrWhiteSpace(selectedPath) ? [] : [selectedPath]));
    }

    private void SelectAudioListPaths(IReadOnlyCollection<string> selectedPaths)
    {
        suppressAudioListSelection = true;
        audioListView.BeginUpdate();
        try
        {
            foreach (ListViewItem item in audioListView.Items)
            {
                var isSelected = item.Tag is AudioSourceInfo source
                    && selectedPaths.Any(path => SameAudioPath(source.ResolvedPath, path));
                item.Selected = isSelected;
                item.Focused = isSelected;
                if (isSelected)
                    item.EnsureVisible();
            }
        }
        finally
        {
            audioListView.EndUpdate();
            suppressAudioListSelection = false;
        }

        selectedLibrarySource = audioListView.SelectedItems.Count > 0
            ? audioListView.SelectedItems[0].Tag as AudioSourceInfo
            : null;
        DisplayAudioSourceProperties(selectedLibrarySource);
        UpdateAudioFolderTreeCounts();
    }

    private void RefreshAudioSourceList(string? selectedPath)
    {
        suppressAudioListSelection = true;
        audioListView.BeginUpdate();
        try
        {
            audioListView.Items.Clear();
            var phonemeCounts = project.Phonemes
                .Where(entry => !string.IsNullOrWhiteSpace(entry.SourceAudioPath))
                .GroupBy(entry => Path.GetFullPath(entry.SourceAudioPath), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.Count(), StringComparer.OrdinalIgnoreCase);
            var phonemesByPath = project.Phonemes
                .Where(entry => !string.IsNullOrWhiteSpace(entry.SourceAudioPath))
                .GroupBy(entry => Path.GetFullPath(entry.SourceAudioPath), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.OrdinalIgnoreCase);
            foreach (var source in project.AudioSources.Where(IsInSelectedAudioFolder))
            {
                var query = audioLibrarySearch.Text;
                var sourceMatches = AudioSourceSearch.Matches(source, query);
                var sourcePhonemes = new[] { source.ResolvedPath, source.OriginalPath }
                    .Where(path => !string.IsNullOrWhiteSpace(path))
                    .Select(path => Path.GetFullPath(path!))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Where(phonemesByPath.ContainsKey)
                    .SelectMany(path => phonemesByPath[path])
                    .DistinctBy(entry => entry.Id);
                List<PhonemeEntry> matchingPhonemes = string.IsNullOrWhiteSpace(query)
                    ? []
                    : sourcePhonemes
                        .Where(entry => AudioSourceSearch.Matches(source, entry, query))
                        .ToList();
                var matchingPhonemeDetails = matchingPhonemes
                    .Where(entry => AudioSourceSearch.ContainsPhonemeSearchTerm(entry, query))
                    .ToList();
                if (!sourceMatches && matchingPhonemes.Count == 0)
                    continue;

                var name = Path.GetFileName(source.ResolvedPath);
                if (string.IsNullOrWhiteSpace(name))
                    name = string.IsNullOrWhiteSpace(source.FileName) ? source.OriginalPath : source.FileName;
                var exists = !string.IsNullOrWhiteSpace(source.ResolvedPath) && File.Exists(source.ResolvedPath);
                IEnumerable<PhonemeEntry?> resultPhonemes = matchingPhonemeDetails.Count > 0
                    ? matchingPhonemeDetails
                    : sourceMatches
                    ? new PhonemeEntry?[] { null }
                    : matchingPhonemes;
                foreach (var matchedPhoneme in resultPhonemes)
                {
                    var item = new ListViewItem(name)
                    {
                        Tag = source,
                        ToolTipText = source.ResolvedPath
                    };
                    item.SubItems.Add(Path.GetExtension(source.ResolvedPath).TrimStart('.').ToUpperInvariant());
                    item.SubItems.Add(source.DurationSeconds is { } seconds ? $"{seconds:0.0}s" : "—");
                    item.SubItems.Add(source.SampleRate is { } sampleRate ? $"{sampleRate:0}" : "—");
                    item.SubItems.Add(source.BitsPerSample?.ToString() ?? "—");
                    item.SubItems.Add(source.Channels?.ToString() ?? "—");
                    var pathKey = string.IsNullOrWhiteSpace(source.ResolvedPath) ? string.Empty : Path.GetFullPath(source.ResolvedPath);
                    item.SubItems.Add(phonemeCounts.TryGetValue(pathKey, out var count) ? count.ToString() : "0");
                    item.SubItems.Add(source.IsBookmarked ? "★" : string.Empty);
                    item.SubItems.Add(GetAudioSourceStatus(source, exists));
                    var phonemeSubItem = item.SubItems.Add(matchedPhoneme is null
                        ? string.Empty
                        : $"{matchedPhoneme.Pronunciation} ({matchedPhoneme.Kind})");
                    phonemeSubItem.Tag = matchedPhoneme;
                    item.SubItems.Add(string.Empty);
                    if (matchedPhoneme is not null)
                        item.ToolTipText += $"\n一致音素: {matchedPhoneme.Pronunciation} / {matchedPhoneme.Kind}";
                    var isSelected = !string.IsNullOrWhiteSpace(selectedPath)
                        && SameAudioPath(source.ResolvedPath, selectedPath);
                    audioListView.Items.Add(item);
                    if (isSelected)
                    {
                        item.Selected = true;
                        item.Focused = true;
                    }
                }
            }
            audioListView.ListViewItemSorter = new AudioSourceListComparer(audioListSortColumn, audioListSortAscending);
        }
        finally
        {
            audioListView.EndUpdate();
            suppressAudioListSelection = false;
        }

        selectedLibrarySource = audioListView.SelectedItems.Count > 0
            ? audioListView.SelectedItems[0].Tag as AudioSourceInfo
            : null;
        DisplayAudioSourceProperties(selectedLibrarySource);
        UpdateAudioFolderTreeCounts();
    }

    private void SortAudioList(int column)
    {
        if (audioListSortColumn == column)
            audioListSortAscending = !audioListSortAscending;
        else
        {
            audioListSortColumn = column;
            audioListSortAscending = true;
        }

        audioListView.ListViewItemSorter = new AudioSourceListComparer(audioListSortColumn, audioListSortAscending);
        audioListView.Sort();
    }

    private void DrawAudioWaveformThumbnail(DrawListViewSubItemEventArgs e)
    {
        if (e.Item!.Tag is not AudioSourceInfo source || string.IsNullOrWhiteSpace(source.ResolvedPath))
        {
            DrawWaveformPlaceholder(e, "—", Color.Silver);
            return;
        }

        string path;
        DateTime lastWriteUtc;
        try
        {
            path = Path.GetFullPath(source.ResolvedPath);
            if (!File.Exists(path))
            {
                SetWaveformErrorTooltip(e.Item!, null);
                DrawWaveformPlaceholder(e, "音源なし", Color.Silver);
                return;
            }
            lastWriteUtc = File.GetLastWriteTimeUtc(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            SetWaveformErrorTooltip(e.Item!, null);
            DrawWaveformPlaceholder(e, "!", Color.OrangeRed);
            return;
        }

        if (audioWaveformCache.TryGetValue(path, out var cached)
            && cached.LastWriteUtc == lastWriteUtc)
        {
            SetWaveformErrorTooltip(e.Item!, null);
            audioWaveformCache[path] = (cached.LastWriteUtc, DateTime.UtcNow, cached.Peaks);
            DrawWaveformPeaks(e, cached.Peaks);
            return;
        }
        audioWaveformCache.Remove(path);

        if (audioWaveformFailures.TryGetValue(path, out var failure)
            && failure.LastWriteUtc == lastWriteUtc)
        {
            DrawWaveformPlaceholder(e, "!", Color.OrangeRed);
            SetWaveformErrorTooltip(e.Item!, failure.Error);
            return;
        }

        SetWaveformErrorTooltip(e.Item!, null);
        audioWaveformFailures.Remove(path);
        DrawWaveformPlaceholder(e, "…", Color.Gainsboro);
        RequestAudioWaveformThumbnail(path, lastWriteUtc);
    }

    private static void SetWaveformErrorTooltip(ListViewItem item, string? error)
    {
        const string marker = "\n波形エラー:";
        var tooltip = item.ToolTipText;
        var markerIndex = tooltip.IndexOf(marker, StringComparison.Ordinal);
        if (markerIndex >= 0)
            tooltip = tooltip[..markerIndex];
        item.ToolTipText = error is null ? tooltip : $"{tooltip}{marker} {error}";
    }

    private static void DrawWaveformPlaceholder(DrawListViewSubItemEventArgs e, string text, Color color)
    {
        using var brush = new SolidBrush(color);
        using var format = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center
        };
        e.Graphics.DrawString(text, e.Item!.ListView!.Font, brush, e.Bounds, format);
    }

    private static void DrawWaveformPeaks(DrawListViewSubItemEventArgs e, IReadOnlyList<WaveformPeak> peaks)
    {
        if (peaks.Count == 0 || e.Bounds.Width < 4 || e.Bounds.Height < 4)
            return;

        var center = e.Bounds.Top + e.Bounds.Height / 2;
        var amplitude = Math.Max(1, e.Bounds.Height / 2 - 3);
        using var pen = new Pen(Color.FromArgb(110, 165, 225));
        using var centerPen = new Pen(Color.FromArgb(70, 130, 140, 160));
        e.Graphics.DrawLine(centerPen, e.Bounds.Left + 2, center, e.Bounds.Right - 2, center);
        var drawableWidth = Math.Max(1, e.Bounds.Width - 4);
        for (var index = 0; index < peaks.Count; index++)
        {
            var x = e.Bounds.Left + 2 + index * drawableWidth / peaks.Count;
            var maximum = Math.Clamp(peaks[index].Maximum, -1f, 1f);
            var minimum = Math.Clamp(peaks[index].Minimum, -1f, 1f);
            var top = center - (int)Math.Round(maximum * amplitude);
            var bottom = center - (int)Math.Round(minimum * amplitude);
            e.Graphics.DrawLine(pen, x, top, x, bottom);
        }
    }

    private void RequestAudioWaveformThumbnail(string path, DateTime expectedLastWriteUtc)
    {
        if (!pendingAudioWaveforms.TryAdd(path, 0))
            return;

        var task = Task.Run(() =>
        {
            audioWaveformConcurrency.Wait();
            try
            {
                return AudioWaveformThumbnail.Load(path);
            }
            finally
            {
                audioWaveformConcurrency.Release();
            }
        });
        _ = task.ContinueWith(
            completedTask => PostToUi(() =>
            {
                pendingAudioWaveforms.TryRemove(path, out _);
                if (completedTask.IsCompletedSuccessfully)
                {
                    if (File.Exists(path))
                    {
                        try
                        {
                            var lastWriteUtc = File.GetLastWriteTimeUtc(path);
                            if (lastWriteUtc == expectedLastWriteUtc)
                            {
                                if (audioWaveformCache.Count >= 256)
                                {
                                    var oldest = audioWaveformCache.MinBy(item => item.Value.LastAccessUtc);
                                    audioWaveformCache.Remove(oldest.Key);
                                }
                                audioWaveformCache[path] = (lastWriteUtc, DateTime.UtcNow, completedTask.Result);
                                audioWaveformFailures.Remove(path);
                            }
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                        {
                            RecordWaveformFailure(path, expectedLastWriteUtc, ex.Message);
                        }
                    }
                }
                else if (completedTask.Exception?.GetBaseException() is { } error)
                {
                    RecordWaveformFailure(path, expectedLastWriteUtc, error.Message);
                }

                audioListView.Invalidate();
            }),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private void RecordWaveformFailure(string path, DateTime expectedLastWriteUtc, string error)
    {
        try
        {
            if (!File.Exists(path) || File.GetLastWriteTimeUtc(path) != expectedLastWriteUtc)
                return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return;
        }

        if (audioWaveformFailures.Count >= 256 && !audioWaveformFailures.ContainsKey(path))
            audioWaveformFailures.Remove(audioWaveformFailures.Keys.First());
        audioWaveformFailures[path] = (expectedLastWriteUtc, error);
    }

    private sealed class AudioSourceListComparer(int column, bool ascending) : System.Collections.IComparer
    {
        public int Compare(object? left, object? right)
        {
            if (left is not ListViewItem leftItem || right is not ListViewItem rightItem)
                return 0;

            var result = column switch
            {
                0 => CompareText(leftItem.Text, rightItem.Text),
                1 => CompareText(leftItem.SubItems[1].Text, rightItem.SubItems[1].Text),
                2 => Nullable.Compare(
                    (leftItem.Tag as AudioSourceInfo)?.DurationSeconds,
                    (rightItem.Tag as AudioSourceInfo)?.DurationSeconds),
                3 => Nullable.Compare(
                    (leftItem.Tag as AudioSourceInfo)?.SampleRate,
                    (rightItem.Tag as AudioSourceInfo)?.SampleRate),
                4 => Nullable.Compare(
                    (leftItem.Tag as AudioSourceInfo)?.BitsPerSample,
                    (rightItem.Tag as AudioSourceInfo)?.BitsPerSample),
                5 => Nullable.Compare(
                    (leftItem.Tag as AudioSourceInfo)?.Channels,
                    (rightItem.Tag as AudioSourceInfo)?.Channels),
                6 => CompareInteger(leftItem.SubItems[6].Text, rightItem.SubItems[6].Text),
                7 => CompareBoolean(
                    (leftItem.Tag as AudioSourceInfo)?.IsBookmarked ?? false,
                    (rightItem.Tag as AudioSourceInfo)?.IsBookmarked ?? false),
                8 => CompareText(leftItem.SubItems[8].Text, rightItem.SubItems[8].Text),
                9 => CompareText(leftItem.SubItems[9].Text, rightItem.SubItems[9].Text),
                _ => 0
            };

            if (result == 0)
                result = CompareText(leftItem.Text, rightItem.Text);
            return ascending ? result : -result;
        }

        private static int CompareText(string left, string right) =>
            StringComparer.CurrentCultureIgnoreCase.Compare(left, right);

        private static int CompareInteger(string left, string right) =>
            int.TryParse(left, NumberStyles.Integer, CultureInfo.CurrentCulture, out var leftNumber)
            && int.TryParse(right, NumberStyles.Integer, CultureInfo.CurrentCulture, out var rightNumber)
                ? leftNumber.CompareTo(rightNumber)
                : CompareText(left, right);

        private static int CompareBoolean(bool left, bool right) => left.CompareTo(right);
    }

    private bool IsInSelectedAudioFolder(AudioSourceInfo source) =>
        string.IsNullOrWhiteSpace(selectedAudioFolderPath)
            ? true
            : string.Equals(selectedAudioFolderPath, BookmarksFolderTag, StringComparison.Ordinal)
                ? source.IsBookmarked
                : IsPathWithinFolder(source.ResolvedPath, selectedAudioFolderPath);

    private static bool IsPathWithinFolder(string filePath, string folderPath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || string.IsNullOrWhiteSpace(folderPath))
            return false;
        var fullFilePath = Path.GetFullPath(filePath);
        var fullFolderPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folderPath));
        var folderPrefix = Path.EndsInDirectorySeparator(fullFolderPath)
            ? fullFolderPath
            : fullFolderPath + Path.DirectorySeparatorChar;
        return string.Equals(fullFilePath, fullFolderPath, StringComparison.OrdinalIgnoreCase)
            || fullFilePath.StartsWith(folderPrefix, StringComparison.OrdinalIgnoreCase);
    }

    private static string GetAudioSourceStatus(AudioSourceInfo source, bool exists)
    {
        if (!exists)
            return "音源が見つかりません";
        if (source.IsSupported == false)
            return source.StatusMessage ?? "非対応形式";
        return source.StatusMessage ?? "利用可能";
    }

    private async Task RegisterAudioFolderAsync()
    {
        using var dialog = new FolderBrowserDialog { Description = "歌唱音源を含むフォルダーを選択してください" };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        var root = Path.GetFullPath(dialog.SelectedPath);
        if (!project.AudioFolders.Any(folder => SameAudioPath(folder, root)))
        {
            project.AudioFolders.Add(root);
            isDirty = true;
        }
        ConfigureAudioFolderWatchers();
        RefreshAudioFolderTree(root);
        RefreshAudioSourceList(activeAudioPath);
        await ScanAudioFoldersAsync([root]);
    }

    private async Task RescanAudioFoldersAsync()
    {
        if (project.AudioFolders.Count == 0)
        {
            status.Text = "先に素材フォルダーを追加してください。";
            return;
        }

        await ScanAudioFoldersAsync(project.AudioFolders.ToArray());
    }

    private void CancelAudioFolderScan() => audioFolderScanCancellation?.Cancel();

    private void ConfigureAudioFolderWatchers()
    {
        audioFolderChangeTimer.Stop();
        foreach (var watcher in audioFolderWatchers)
            watcher.Dispose();
        audioFolderWatchers.Clear();

        foreach (var folder in project.AudioFolders.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(folder))
                continue;

            try
            {
                var watcher = new FileSystemWatcher(folder, "*.*")
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size
                };
                watcher.Created += OnAudioFolderFileChanged;
                watcher.Changed += OnAudioFolderFileChanged;
                watcher.Deleted += OnAudioFolderFileChanged;
                watcher.Renamed += OnAudioFolderRenamed;
                watcher.Error += OnAudioFolderWatcherError;
                watcher.EnableRaisingEvents = true;
                audioFolderWatchers.Add(watcher);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                status.Text = $"フォルダーを監視できません: {folder} ({ex.Message})";
            }
        }
    }

    private void OnAudioFolderFileChanged(object sender, FileSystemEventArgs e)
    {
        if (AudioFileFormats.IsSupportedExtension(Path.GetExtension(e.FullPath)))
            ScheduleAudioFolderRefresh();
    }

    private void OnAudioFolderRenamed(object sender, RenamedEventArgs e)
    {
        if (AudioFileFormats.IsSupportedExtension(Path.GetExtension(e.FullPath))
            || AudioFileFormats.IsSupportedExtension(Path.GetExtension(e.OldFullPath)))
            ScheduleAudioFolderRefresh();
    }

    private void OnAudioFolderWatcherError(object sender, ErrorEventArgs e)
    {
        var exception = e.GetException();
        PostToUi(() => status.Text = $"素材フォルダーの変更監視でエラーが発生しました。再スキャンします: {exception.Message}");
        ScheduleAudioFolderRefresh();
    }

    private void ScheduleAudioFolderRefresh() => PostToUi(() =>
    {
        audioFolderChangeTimer.Stop();
        audioFolderChangeTimer.Start();
    });

    private void PostToUi(Action action)
    {
        if (IsDisposed || Disposing || !IsHandleCreated)
            return;

        try
        {
            BeginInvoke(action);
        }
        catch (InvalidOperationException ex)
        {
            if (!IsDisposed && !Disposing)
                System.Diagnostics.Trace.TraceWarning($"Could not post an audio library update to the UI thread: {ex.Message}");
        }
    }

    private async Task ScanAudioFoldersAsync(IReadOnlyList<string> folders)
    {
        var scanProject = project;
        audioFolderScanCancellation?.Cancel();
        var cancellation = new CancellationTokenSource();
        audioFolderScanCancellation = cancellation;
        status.Text = "素材フォルダーをスキャンしています...";

        try
        {
            var results = await Task.Run(() =>
            {
                var scans = new List<AudioFolderScanResult>();
                foreach (var folder in folders)
                {
                    cancellation.Token.ThrowIfCancellationRequested();
                    try
                    {
                        scans.Add(AudioLibraryScanner.Scan(folder, cancellation.Token));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                    {
                        scans.Add(new AudioFolderScanResult([], [$"フォルダーをスキャンできません: {folder} ({ex.Message})"]));
                    }
                }
                return scans;
            }, cancellation.Token);

            if (cancellation.IsCancellationRequested || !ReferenceEquals(scanProject, project) || IsDisposed)
                return;

            var discovered = results.SelectMany(result => result.Sources).ToArray();
            var addedCount = 0;
            var metadataChanged = false;
            foreach (var scannedSource in discovered)
            {
                var existing = project.AudioSources.FirstOrDefault(source =>
                    SameAudioPath(source.ResolvedPath, scannedSource.ResolvedPath));
                if (existing is null)
                {
                    project.AudioSources.Add(scannedSource);
                    addedCount++;
                    continue;
                }

                metadataChanged |= existing.DurationSeconds != scannedSource.DurationSeconds
                    || existing.SampleRate != scannedSource.SampleRate
                    || existing.BitsPerSample != scannedSource.BitsPerSample
                    || existing.Channels != scannedSource.Channels
                    || existing.IsSupported != scannedSource.IsSupported
                    || existing.StatusMessage != scannedSource.StatusMessage;
                existing.DurationSeconds = scannedSource.DurationSeconds;
                existing.SampleRate = scannedSource.SampleRate;
                existing.BitsPerSample = scannedSource.BitsPerSample;
                existing.Channels = scannedSource.Channels;
                existing.IsSupported = scannedSource.IsSupported;
                existing.StatusMessage = scannedSource.StatusMessage;
            }

            if (addedCount > 0 || metadataChanged)
                isDirty = true;

            var selectedFolder = selectedAudioFolderPath;
            if (!string.IsNullOrWhiteSpace(selectedFolder)
                && !string.Equals(selectedFolder, BookmarksFolderTag, StringComparison.Ordinal))
            {
                selectedFolder = project.AudioFolders.FirstOrDefault(folder => IsPathWithinFolder(selectedFolder, folder));
            }
            RefreshAudioSourceSelector(activeAudioPath);
            RefreshAudioFolderTree(selectedFolder);
            RefreshAudioSourceList(activeAudioPath);
            var warningCount = results.Sum(result => result.Warnings.Count);
            status.Text = warningCount == 0
                ? $"スキャン完了: {discovered.Length}件を確認、新規{addedCount}件"
                : $"スキャン完了: {discovered.Length}件を確認、新規{addedCount}件。警告{warningCount}件: {results.SelectMany(result => result.Warnings).First()}";
        }
        catch (OperationCanceledException)
        {
            if (ReferenceEquals(audioFolderScanCancellation, cancellation)
                && ReferenceEquals(scanProject, project) && !IsDisposed)
                status.Text = "素材フォルダーのスキャンをキャンセルしました。";
        }
        finally
        {
            if (ReferenceEquals(audioFolderScanCancellation, cancellation))
                audioFolderScanCancellation = null;
            cancellation.Dispose();
        }
    }

    private void ToggleAudioBookmark()
    {
        var selected = audioListView.SelectedItems.Cast<ListViewItem>()
            .Where(item => item.Tag is AudioSourceInfo)
            .ToArray();
        if (selected.Length == 0)
        {
            status.Text = "お気に入りにする音源を選択してください。";
            return;
        }

        var shouldBookmark = selected.Any(item => item.Tag is AudioSourceInfo source && !source.IsBookmarked);
        PushUndo();
        foreach (var item in selected)
        {
            var source = (AudioSourceInfo)item.Tag!;
            source.IsBookmarked = shouldBookmark;
            item.SubItems[7].Text = shouldBookmark ? "★" : string.Empty;
        }
        isDirty = true;
        UpdateAudioFolderTreeCounts();
        if (string.Equals(selectedAudioFolderPath, BookmarksFolderTag, StringComparison.Ordinal) && !shouldBookmark)
            RefreshAudioSourceList(activeAudioPath);
        status.Text = shouldBookmark
            ? $"選択した{selected.Length}件をお気に入りに登録しました。"
            : $"選択した{selected.Length}件のお気に入りを解除しました。";
    }

    private async Task RelinkSelectedAudioSourceAsync()
    {
        if (audioListView.SelectedItems.Count == 0
            || audioListView.SelectedItems[0].Tag is not AudioSourceInfo source)
        {
            status.Text = "再リンクする音源を一覧から選択してください。";
            return;
        }

        string? replacementPath = null;
        if (!File.Exists(source.ResolvedPath) && project.AudioFolders.Count > 0)
        {
            var projectAtStart = project;
            var searchFolders = project.AudioFolders.ToArray();
            status.Text = "登録済みフォルダーから同名・同条件の候補を検索しています...";
            UseWaitCursor = true;
            (List<AudioSourceInfo> Sources, List<string> Warnings) scanResult;
            try
            {
                scanResult = await Task.Run(() =>
                {
                    var sources = new List<AudioSourceInfo>();
                    var warnings = new List<string>();
                    foreach (var folder in searchFolders)
                    {
                        if (!Directory.Exists(folder))
                        {
                            warnings.Add($"素材フォルダーが見つかりません: {folder}");
                            continue;
                        }
                        try
                        {
                            var result = AudioLibraryScanner.Scan(folder);
                            sources.AddRange(result.Sources);
                            warnings.AddRange(result.Warnings);
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                        {
                            warnings.Add($"素材フォルダーを検索できません: {folder} ({ex.Message})");
                        }
                    }
                    return (sources, warnings);
                });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                MessageBox.Show(this, $"登録済みフォルダーを検索できませんでした。\n{ex.Message}", "候補検索エラー", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            finally
            {
                UseWaitCursor = false;
            }

            if (!ReferenceEquals(projectAtStart, project) || !project.AudioSources.Contains(source))
            {
                status.Text = "プロジェクトまたは選択素材が変更されたため、再リンク候補を破棄しました。";
                return;
            }

            if (scanResult.Warnings.Count > 0)
            {
                var displayedWarnings = scanResult.Warnings.Take(5).ToList();
                if (scanResult.Warnings.Count > displayedWarnings.Count)
                    displayedWarnings.Add($"ほか {scanResult.Warnings.Count - displayedWarnings.Count} 件");
                MessageBox.Show(
                    this,
                    $"一部の素材フォルダーを検索できませんでした。\n{string.Join(Environment.NewLine, displayedWarnings)}",
                    "候補検索の警告",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }

            IReadOnlyList<AudioSourceInfo> candidates;
            try
            {
                candidates = AudioSourceRelinker.FindCandidates(project, source, scanResult.Sources);
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException)
            {
                MessageBox.Show(this, $"再リンク候補を判定できませんでした。\n{ex.Message}", "候補判定エラー", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            if (candidates.Count > 0)
            {
                var result = ShowAudioSourceCandidateDialog(candidates, out var selectedCandidate);
                if (result == DialogResult.Cancel)
                    return;
                if (result == DialogResult.OK)
                    replacementPath = selectedCandidate?.ResolvedPath;
            }
        }

        if (replacementPath is null)
        {
            using var dialog = new OpenFileDialog
            {
                Filter = "対応音声ファイル (*.wav;*.flac)|*.wav;*.flac",
                Title = "再リンク先の音声ファイルを選択",
                FileName = source.FileName
                    + (Path.GetExtension(source.ResolvedPath) is { Length: > 0 } extension ? extension : ".wav")
            };
            if (dialog.ShowDialog(this) != DialogResult.OK)
                return;
            replacementPath = dialog.FileName;
        }

        WaveFile replacementWave;
        try
        {
            replacementWave = WaveFile.Load(replacementPath);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            MessageBox.Show(this, $"対応する音声ファイルとして読み込めませんでした。\n{ex.Message}", "再リンクエラー", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        try
        {
            if (!AudioSourceRelinker.Relink(project, source, replacementPath))
            {
                status.Text = "同じファイルが選択されました。変更はありません。";
                return;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or ArgumentException or NotSupportedException)
        {
            MessageBox.Show(this, ex.Message, "再リンクエラー", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        source.DurationSeconds = replacementWave.DurationSeconds;
        source.SampleRate = replacementWave.SampleRate;
        source.BitsPerSample = replacementWave.BitsPerSample;
        source.Channels = replacementWave.Channels;
        source.IsSupported = true;
        source.StatusMessage = "利用可能";
        isDirty = true;

        var newPath = source.ResolvedPath;
        var containingFolder = project.AudioFolders.FirstOrDefault(folder => IsPathWithinFolder(newPath, folder));
        RefreshAudioSourceSelector(newPath);
        RefreshAudioFolderTree(containingFolder);
        RefreshAudioSourceList(newPath);
        LoadAudioSource(newPath);
        ShowAudioPitchPreview(source);
        status.Text = $"音源を再リンクしました。音素・歌詞との関連は保持されています: {source.FileName}";
    }

    private DialogResult ShowAudioSourceCandidateDialog(
        IReadOnlyList<AudioSourceInfo> candidates,
        out AudioSourceInfo? selectedCandidate)
    {
        AudioSourceInfo? selected = null;
        using var dialog = new Form
        {
            Text = "再リンク候補（確認して選択）",
            Width = 820,
            Height = 420,
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.Sizable,
            MinimizeBox = false,
            MaximizeBox = false
        };
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(10)
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        var instructions = new Label
        {
            Text = "候補はファイル名・長さ・サンプルレート・チャンネル数で絞り込んでいます。選択した候補だけを明示的に再リンクします。",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft
        };
        var list = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            MultiSelect = false,
            HideSelection = false
        };
        list.Columns.Add("素材名", 150);
        list.Columns.Add("長さ", 75);
        list.Columns.Add("Hz", 75);
        list.Columns.Add("ch", 45);
        list.Columns.Add("パス", 410);
        foreach (var candidate in candidates)
        {
            var item = new ListViewItem(candidate.FileName) { Tag = candidate };
            item.SubItems.Add(candidate.DurationSeconds is { } duration ? $"{duration:0.000}s" : "—");
            item.SubItems.Add(candidate.SampleRate?.ToString("0") ?? "—");
            item.SubItems.Add(candidate.Channels?.ToString() ?? "—");
            item.SubItems.Add(candidate.ResolvedPath);
            list.Items.Add(item);
        }

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false
        };
        var cancel = new Button { Text = "キャンセル", AutoSize = true, DialogResult = DialogResult.Cancel };
        var browse = new Button { Text = "別のファイルを選ぶ...", AutoSize = true, DialogResult = DialogResult.Retry };
        var useCandidate = new Button { Text = "選択候補を再リンク", AutoSize = true };
        useCandidate.Click += (_, _) =>
        {
            if (list.SelectedItems.Count == 0 || list.SelectedItems[0].Tag is not AudioSourceInfo candidate)
            {
                MessageBox.Show(dialog, "候補を選択してください。", "候補未選択", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            selected = candidate;
            dialog.DialogResult = DialogResult.OK;
            dialog.Close();
        };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(browse);
        buttons.Controls.Add(useCandidate);
        layout.Controls.Add(instructions, 0, 0);
        layout.Controls.Add(list, 0, 1);
        layout.Controls.Add(buttons, 0, 2);
        dialog.Controls.Add(layout);
        dialog.AcceptButton = useCandidate;
        dialog.CancelButton = cancel;
        var result = dialog.ShowDialog(this);
        selectedCandidate = selected;
        return result;
    }

    private void DisplayAudioSourceProperties(AudioSourceInfo? source)
    {
        audioSourceTags.Text = source is null ? string.Empty : string.Join(", ", source.Tags);
        audioSourceMemo.Text = source?.Memo ?? string.Empty;
        audioSourceTags.Enabled = source is not null;
        audioSourceMemo.Enabled = source is not null;
    }

    private void SaveSelectedAudioSourceProperties()
    {
        var source = selectedLibrarySource;
        if (source is null)
        {
            status.Text = "タグ・メモを編集する音源を選択してください。";
            return;
        }

        var tags = ParseAudioSourceTags(audioSourceTags.Text);
        var memo = audioSourceMemo.Text.Trim();
        var changed = !(source.Tags ?? []).SequenceEqual(tags, StringComparer.Ordinal)
            || !string.Equals(source.Memo, memo, StringComparison.Ordinal);
        if (!changed)
        {
            status.Text = $"素材情報に変更はありません: {source.FileName}";
            return;
        }

        PushUndo();
        source.Tags = tags;
        source.Memo = memo;
        isDirty = true;
        var sourcePath = source.ResolvedPath;
        RefreshAudioSourceList(sourcePath);
        status.Text = $"タグ・メモを保存しました: {source.FileName}";
    }

    private static List<string> ParseAudioSourceTags(string value) =>
        value.Split([',', '、', ';', '；'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    private void EditSelectedSourcesInBulk()
    {
        var selectedItems = audioListView.SelectedItems.Cast<ListViewItem>()
            .Where(item => item.Tag is AudioSourceInfo)
            .ToArray();
        if (selectedItems.Length == 0)
        {
            status.Text = "一括編集する音源を選択してください。";
            return;
        }

        using var dialog = new Form
        {
            Text = $"素材情報の一括編集（{selectedItems.Length}件）",
            Width = 480,
            Height = 300,
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false,
            MaximizeBox = false
        };
        var applyTags = new CheckBox { Text = "タグを置き換える", AutoSize = true };
        var tagsInput = new TextBox { Dock = DockStyle.Fill };
        var applyMemo = new CheckBox { Text = "メモを置き換える", AutoSize = true };
        var memoInput = new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical };
        var fields = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Padding = new Padding(12)
        };
        fields.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
        fields.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        fields.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
        fields.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        fields.Controls.Add(applyTags, 0, 0);
        fields.Controls.Add(tagsInput, 0, 1);
        fields.Controls.Add(applyMemo, 0, 2);
        fields.Controls.Add(memoInput, 0, 3);
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 42,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(8)
        };
        var apply = new Button { Text = "適用", DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = "キャンセル", DialogResult = DialogResult.Cancel, AutoSize = true };
        buttons.Controls.Add(apply);
        buttons.Controls.Add(cancel);
        dialog.Controls.Add(fields);
        dialog.Controls.Add(buttons);
        dialog.AcceptButton = apply;
        dialog.CancelButton = cancel;
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        if (!applyTags.Checked && !applyMemo.Checked)
        {
            status.Text = "一括編集する項目にチェックを入れてください。";
            return;
        }

        var tags = applyTags.Checked ? ParseAudioSourceTags(tagsInput.Text) : null;
        var memo = applyMemo.Checked ? memoInput.Text.Trim() : null;
        var changed = selectedItems.Any(item =>
        {
            var source = (AudioSourceInfo)item.Tag!;
            return (tags is not null && !(source.Tags ?? []).SequenceEqual(tags, StringComparer.Ordinal))
                || (memo is not null && !string.Equals(source.Memo, memo, StringComparison.Ordinal));
        });
        if (!changed)
        {
            status.Text = "素材情報に変更はありません。";
            return;
        }

        PushUndo();
        foreach (var item in selectedItems)
        {
            var source = (AudioSourceInfo)item.Tag!;
            if (tags is not null)
                source.Tags = [.. tags];
            if (memo is not null)
                source.Memo = memo;
        }

        isDirty = true;
        var selectedPaths = selectedItems
            .Select(item => ((AudioSourceInfo)item.Tag!).ResolvedPath)
            .ToArray();
        var selectedPath = selectedPaths.FirstOrDefault(path => SameAudioPath(path, activeAudioPath))
            ?? selectedPaths[0];
        RefreshAudioSourceList(selectedPath);
        SelectAudioListPaths(selectedPaths);
        status.Text = $"選択した{selectedItems.Length}件の素材情報を更新しました。";
    }

    private void UpdateAudioSourceListMetadata(AudioSourceInfo source)
    {
        var item = audioListView.Items.Cast<ListViewItem>()
            .FirstOrDefault(candidate => ReferenceEquals(candidate.Tag, source));
        if (item is null)
            return;

        item.SubItems[2].Text = source.DurationSeconds is { } seconds
            ? $"{seconds:0.0}s"
            : "—";
        item.SubItems[3].Text = source.SampleRate is { } sampleRate ? $"{sampleRate:0}" : "—";
        item.SubItems[4].Text = source.BitsPerSample?.ToString() ?? "—";
        item.SubItems[5].Text = source.Channels?.ToString() ?? "—";
        var exists = !string.IsNullOrWhiteSpace(source.ResolvedPath) && File.Exists(source.ResolvedPath);
        item.SubItems[8].Text = GetAudioSourceStatus(source, exists);
    }

    private void SelectAudioListSource()
    {
        if (suppressAudioListSelection || audioListView.SelectedItems.Count == 0
            || audioListView.SelectedItems[0].Tag is not AudioSourceInfo source)
            return;

        CommitPendingLyricEdit();
        selectedLibrarySource = source;
        DisplayAudioSourceProperties(source);
        if (string.IsNullOrWhiteSpace(source.ResolvedPath) || !File.Exists(source.ResolvedPath))
        {
            CancelAudioPitchPreview();
            audioPreviewTitle.Text = source.FileName;
            audioPreviewStatus.Text = "音源ファイルが見つからないため、プレビューできません。";
            audioPitchPreview.SetPreview(null, null);
            return;
        }

        selectedPhonemeId = null;
        LoadAudioSource(source.ResolvedPath);
        ShowAudioPitchPreview(source);
        if (audioListAutoPlayBox.Checked && activePageIndex == 2)
            PlaySelectedAudioListSource(source);
    }

    private void OpenAudioListSelection()
    {
        if (audioListView.SelectedItems.Count == 0
            || audioListView.SelectedItems[0] is not ListViewItem item
            || item.Tag is not AudioSourceInfo source)
        {
            return;
        }

        if (item.SubItems.Count > 9 && item.SubItems[9].Tag is PhonemeEntry)
        {
            OpenMatchedPhoneme();
            return;
        }

        var sourcePath = string.IsNullOrWhiteSpace(source.ResolvedPath) ? source.OriginalPath : source.ResolvedPath;
        if (!string.IsNullOrWhiteSpace(sourcePath))
            LoadAudioSource(sourcePath);
        ShowPage(0);
    }

    private void OpenMatchedPhoneme()
    {
        if (audioListView.SelectedItems.Count == 0
            || audioListView.SelectedItems[0] is not ListViewItem item
            || item.Tag is not AudioSourceInfo source
            || item.SubItems.Count <= 9
            || item.SubItems[9].Tag is not PhonemeEntry matchedPhoneme)
        {
            status.Text = "一致音素のある検索結果を選択してください。";
            return;
        }

        var sourcePath = string.IsNullOrWhiteSpace(source.ResolvedPath) ? source.OriginalPath : source.ResolvedPath;
        if (!string.IsNullOrWhiteSpace(sourcePath))
            LoadAudioSource(sourcePath);

        ShowPage(1);
        candidateEntries = null;
        searchBox.Clear();
        fileNameSearch.Clear();
        vowelSearch.Clear();
        consonantSearch.Clear();
        exactBox.Checked = false;
        selectedPhonemeId = matchedPhoneme.Id;
        ApplyFilter(matchedPhoneme.Id);
        var row = grid.Rows
            .Cast<DataGridViewRow>()
            .FirstOrDefault(candidate => candidate.DataBoundItem is PhonemeEntry entry && entry.Id == matchedPhoneme.Id);
        if (row is not null)
        {
            row.Selected = true;
            if (row.Cells.Count > 0)
                grid.CurrentCell = row.Cells[0];
        }
        status.Text = $"音素「{matchedPhoneme.Pronunciation}」を音素一覧で選択しました。";
    }

    private void ShowActiveAudioPitchPreview()
    {
        if (string.IsNullOrWhiteSpace(activeAudioPath))
        {
            audioPreviewTitle.Text = "音源未選択";
            audioPreviewStatus.Text = "歌唱音源を追加してください。";
            audioPitchPreview.SetPreview(null, null);
            return;
        }

        var source = project.AudioSources.FirstOrDefault(item => SameAudioPath(item.ResolvedPath, activeAudioPath));
        if (source is null)
        {
            audioPreviewTitle.Text = Path.GetFileName(activeAudioPath);
            audioPreviewStatus.Text = "プロジェクト内の音源情報がありません。";
            audioPitchPreview.SetPreview(null, null);
            return;
        }

        if (wave is null || !SameAudioPath(activeAudioPath, source.ResolvedPath))
            LoadAudioSource(source.ResolvedPath);
        if (wave is null)
        {
            audioPreviewTitle.Text = Path.GetFileName(source.ResolvedPath);
            audioPreviewStatus.Text = "音源を読み込めません。";
            audioPitchPreview.SetPreview(null, null);
            return;
        }

        lastPreviewedAudioPath = activeAudioPath ?? string.Empty;
        ShowAudioPitchPreview(source);
    }

    private async void ShowAudioPitchPreview(AudioSourceInfo source)
    {
        if (appSettings.CollapseAudioPreviewPane || appSettings.CollapseAudioPitchGraph)
        {
            CancelAudioPitchPreview();
            audioPreviewTitle.Text = Path.GetFileName(source.ResolvedPath);
            audioPreviewStatus.Text = "ピッチグラフは折りたたまれています。";
            audioPitchPreview.SetPreview(null, null);
            return;
        }

        CancelAudioPitchPreview();
        pitchPreviewCancellation = new CancellationTokenSource();
        var cancellationToken = pitchPreviewCancellation.Token;
        var generation = pitchPreviewGeneration;
        var sourcePath = source.ResolvedPath;
        var sourceWave = wave;
        audioPreviewTitle.Text = Path.GetFileName(sourcePath);

        if (sourceWave is null || string.IsNullOrWhiteSpace(activeAudioPath)
            || !SameAudioPath(activeAudioPath, sourcePath))
        {
            audioPreviewStatus.Text = "音源を読み込めません。";
            audioPitchPreview.SetPreview(null, null);
            return;
        }

        DateTime lastWriteUtc;
        try
        {
            lastWriteUtc = File.GetLastWriteTimeUtc(sourcePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            audioPreviewStatus.Text = $"音源の更新日時を確認できません: {ex.Message}";
            audioPitchPreview.SetPreview(sourceWave, []);
            return;
        }

        if (pitchContourCache.TryGetValue(sourcePath, out var cached)
            && cached.LastWriteUtc == lastWriteUtc)
        {
            audioPitchPreview.SetPreview(sourceWave, cached.Contour);
            if (activeAudioListPlaybackPath is not null && reader is not null && SameAudioPath(activeAudioListPlaybackPath, sourcePath))
                audioPitchPreview.SetPlaybackPosition(reader.CurrentTime.TotalSeconds);
            audioPreviewStatus.Text = $"F0カーブ: {cached.Contour.Count} voiced frames。音源をDAWへドラッグできます。";
            return;
        }

        audioPitchPreview.SetPreview(sourceWave, []);
        if (activeAudioListPlaybackPath is not null && reader is not null && SameAudioPath(activeAudioListPlaybackPath, sourcePath))
            audioPitchPreview.SetPlaybackPosition(reader.CurrentTime.TotalSeconds);
        audioPreviewStatus.Text = "ピッチカーブを解析中...";
        try
        {
            var contour = await Task.Run(
                () => PitchEstimator.EstimatePitchContour(sourceWave, cancellationToken),
                cancellationToken);
            if (cancellationToken.IsCancellationRequested || generation != pitchPreviewGeneration)
                return;

            pitchContourCache[sourcePath] = (lastWriteUtc, contour);
            audioPitchPreview.SetPreview(sourceWave, contour);
            if (activeAudioListPlaybackPath is not null && reader is not null && SameAudioPath(activeAudioListPlaybackPath, sourcePath))
                audioPitchPreview.SetPlaybackPosition(reader.CurrentTime.TotalSeconds);
            audioPreviewStatus.Text = contour.Count == 0
                ? "有声音と判定できるピッチ区間がありません。"
                : $"F0カーブ: {contour.Count} voiced frames。音源をDAWへドラッグできます。";
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private void CancelAudioPitchPreview()
    {
        pitchPreviewGeneration++;
        pitchPreviewCancellation?.Cancel();
        pitchPreviewCancellation?.Dispose();
        pitchPreviewCancellation = null;
    }

    private void SelectAudioSource()
    {
        if (suppressAudioSourceSelection || audioSourceSelector.SelectedItem is not AudioSourceChoice choice
            || string.IsNullOrWhiteSpace(choice.Source.ResolvedPath))
            return;

        CommitPendingLyricEdit();
        LoadAudioSource(choice.Source.ResolvedPath);
    }
    private static void EnableDoubleBuffering(Control control)
    {
        typeof(Control)
            .GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            ?.SetValue(control, true);
    }

    private static void AddQuickLyricButton(Control parent, string text, Action action)
    {
        var button = new Button { Text = text, AutoSize = true, Margin = new Padding(3, 0, 0, 0) };
        StyleButton(button);
        button.Padding = new Padding(5, 0, 5, 0);
        button.Click += (_, _) => action();
        parent.Controls.Add(button);
    }

    private static void AddButton(Control parent, string text, Action action, bool primary = false)
    {
        var button = new Button { Text = text, AutoSize = true };
        StyleButton(button, primary);
        button.Click += (_, _) => action();
        parent.Controls.Add(button);
    }

    private static void StyleNavButton(Button button)
    {
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = 1;
        button.FlatAppearance.BorderColor = UiTheme.ButtonBorder;
        button.FlatAppearance.MouseOverBackColor = UiTheme.ButtonHover;
        button.Margin = new Padding(0, 4, 0, 0);
    }

    private static void StyleButton(Button button, bool primary = false)
    {
        button.FlatStyle = FlatStyle.Flat;
        button.ForeColor = UiTheme.TextPrimary;
        button.BackColor = primary ? UiTheme.PrimaryButtonBackground : UiTheme.ButtonBackground;
        button.Padding = new Padding(4, 1, 4, 1);
        button.FlatAppearance.BorderSize = 1;
        button.FlatAppearance.BorderColor = primary ? UiTheme.PrimaryButtonBorder : UiTheme.ButtonBorder;
        button.FlatAppearance.MouseOverBackColor = primary ? UiTheme.PrimaryButtonHover : UiTheme.ButtonHover;
        button.Cursor = Cursors.Hand;
    }

    private static void StyleInput(Control control)
    {
        control.BackColor = UiTheme.InputBackground;
        control.ForeColor = UiTheme.TextPrimary;
        switch (control)
        {
            case TextBox textBox:
                textBox.BorderStyle = BorderStyle.FixedSingle;
                break;
            case NumericUpDown numeric:
                numeric.BorderStyle = BorderStyle.FixedSingle;
                break;
            case ComboBox comboBox:
                comboBox.FlatStyle = FlatStyle.Flat;
                comboBox.DrawMode = DrawMode.OwnerDrawFixed;
                comboBox.DrawItem += (_, e) =>
                {
                    if (e.Index < 0)
                        return;
                    var selected = (e.State & DrawItemState.Selected) != 0;
                    using var bg = new SolidBrush(selected ? UiTheme.SelectionBackground : UiTheme.InputBackground);
                    e.Graphics.FillRectangle(bg, e.Bounds);
                    var text = comboBox.GetItemText(comboBox.Items[e.Index]);
                    TextRenderer.DrawText(
                        e.Graphics,
                        text,
                        comboBox.Font,
                        Rectangle.Inflate(e.Bounds, -3, 0),
                        UiTheme.TextPrimary,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                };
                break;
        }
    }

    private static void AddLabeledControl(Control parent, string text, Control control)
    {
        parent.Controls.Add(new Label { Text = text, AutoSize = true, ForeColor = UiTheme.TextMuted, Padding = new Padding(6, 7, 0, 0) });
        parent.Controls.Add(control);
    }

    private void ConfigureGrid()
    {
        grid.RowTemplate.Height = 46;
        AddColumn("ファイル名", nameof(PhonemeEntry.FileName), 150, sortKey: "FileName");
        AddColumn("番号", string.Empty, 54, sortKey: "SequenceNumber");
        AddColumn("音程", string.Empty, 56, sortKey: "PitchName");
        AddColumn("発音", nameof(PhonemeEntry.Pronunciation), 72, sortKey: "Pronunciation");
        AddColumn("子音", nameof(PhonemeEntry.Consonant), 64, sortKey: "Consonant");
        AddColumn("母音", nameof(PhonemeEntry.Vowel), 52, sortKey: "Vowel");
        AddColumn("前の母音", nameof(PhonemeEntry.PreviousVowel), 70, sortKey: "PreviousVowel");
        AddColumn("次の子音", nameof(PhonemeEntry.NextConsonant), 70, sortKey: "NextConsonant");
        AddColumn("音程(ソート用)", string.Empty, 98, sortKey: "Midicent");
        AddColumn("長さ", nameof(PhonemeEntry.DurationSeconds), 62, sortKey: "Duration");
        var waveColumn = new WaveformThumbnailColumn(_ => wave)
        {
            Width = 170,
            ReadOnly = true,
            SortMode = DataGridViewColumnSortMode.NotSortable
        };
        grid.Columns.Add(waveColumn);
        grid.Columns.Add(new DataGridViewCheckBoxColumn
        {
            HeaderText = "お気に入り",
            DataPropertyName = nameof(PhonemeEntry.IsFavorite),
            Width = 72,
            ReadOnly = false,
            Tag = "IsFavorite",
            SortMode = DataGridViewColumnSortMode.Programmatic
        });
        AddColumn("使用回数", nameof(PhonemeEntry.UseCount), 68, sortKey: "UseCount", readOnly: false);
        AddColumn("メモ", nameof(PhonemeEntry.Memo), 140, sortKey: "Memo", readOnly: false);
        AddColumn("開始", nameof(PhonemeEntry.StartSeconds), 64, sortKey: "StartSeconds");
        AddColumn("cue", nameof(PhonemeEntry.CueSeconds), 64, sortKey: "CueSeconds");
        AddColumn("終了", nameof(PhonemeEntry.EndSeconds), 64, sortKey: "EndSeconds");
        AddColumn("種別", nameof(PhonemeEntry.Kind), 56, sortKey: "Kind");
        AddColumn("音声学", string.Empty, 76, sortKey: "PhoneticBadge");
    }

    private void AttachLibraryDropTargets(params Control[] targets)
    {
        foreach (var target in targets)
        {
            target.AllowDrop = true;
            target.DragEnter += (_, e) =>
            {
                if (!isInternalFileDrag && e.Data?.GetDataPresent(DataFormats.FileDrop) == true)
                    e.Effect = DragDropEffects.Copy;
                else
                    e.Effect = DragDropEffects.None;
            };
            target.DragDrop += async (_, e) =>
            {
                if (isInternalFileDrag || e.Data?.GetData(DataFormats.FileDrop) is not string[] droppedPaths || droppedPaths.Length == 0)
                    return;
                await HandleDroppedLibraryPathsAsync(droppedPaths);
            };
        }
    }

    private async Task HandleDroppedLibraryPathsAsync(string[] droppedPaths)
    {
        var foldersToScan = new List<string>();
        string? lastAddedFolder = null;
        string? lastLoadedFile = null;
        var addedFiles = 0;

        foreach (var rawPath in droppedPaths)
        {
            if (string.IsNullOrWhiteSpace(rawPath))
                continue;

            var fullPath = Path.GetFullPath(rawPath);
            if (Directory.Exists(fullPath))
            {
                if (!project.AudioFolders.Any(folder => SameAudioPath(folder, fullPath)))
                {
                    project.AudioFolders.Add(fullPath);
                    isDirty = true;
                }
                foldersToScan.Add(fullPath);
                lastAddedFolder = fullPath;
                continue;
            }

            if (File.Exists(fullPath) && AudioFileFormats.IsSupportedExtension(Path.GetExtension(fullPath)))
            {
                try
                {
                    var loadedWave = WaveFile.Load(fullPath);
                    if (RegisterOrUpdateAudioSource(fullPath, loadedWave))
                        addedFiles++;
                    lastLoadedFile = fullPath;
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
                {
                    status.Text = $"ドロップされた音声を読み込めませんでした: {Path.GetFileName(fullPath)} ({ex.Message})";
                }
            }
        }

        if (foldersToScan.Count > 0)
        {
            ConfigureAudioFolderWatchers();
            RefreshAudioFolderTree(lastAddedFolder);
            RefreshAudioSourceList(lastLoadedFile ?? activeAudioPath);
            await ScanAudioFoldersAsync(foldersToScan);
        }
        else if (lastLoadedFile is not null)
        {
            RefreshAudioSourceSelector(lastLoadedFile);
            RefreshAudioFolderTree(selectedAudioFolderPath);
            RefreshAudioSourceList(lastLoadedFile);
            LoadAudioSource(lastLoadedFile);
            status.Text = addedFiles > 0
                ? $"ドロップされた音声 {addedFiles} 件を追加しました。"
                : $"音源を選択しました: {Path.GetFileName(lastLoadedFile)}";
        }
    }

    private bool RegisterOrUpdateAudioSource(string fullPath, WaveFile loadedWave)
    {
        var existingSource = project.AudioSources.FirstOrDefault(source => SameAudioPath(source.ResolvedPath, fullPath));
        if (existingSource is null)
        {
            var isFirstSource = project.AudioSources.Count == 0;
            if (isFirstSource)
                project.AudioFilePath = fullPath;
            project.AudioSources.Add(new AudioSourceInfo
            {
                OriginalPath = fullPath,
                ResolvedPath = fullPath,
                FileName = Path.GetFileNameWithoutExtension(fullPath),
                Lyrics = isFirstSource ? project.Lyrics : string.Empty,
                DurationSeconds = loadedWave.DurationSeconds,
                SampleRate = loadedWave.SampleRate,
                BitsPerSample = loadedWave.BitsPerSample,
                Channels = loadedWave.Channels,
                IsSupported = true,
                StatusMessage = "利用可能"
            });
            isDirty = true;
            return true;
        }

        var metadataChanged = existingSource.DurationSeconds != loadedWave.DurationSeconds
            || existingSource.SampleRate != loadedWave.SampleRate
            || existingSource.BitsPerSample != loadedWave.BitsPerSample
            || existingSource.Channels != loadedWave.Channels
            || existingSource.IsSupported != true
            || existingSource.StatusMessage != "利用可能";
        existingSource.DurationSeconds = loadedWave.DurationSeconds;
        existingSource.SampleRate = loadedWave.SampleRate;
        existingSource.BitsPerSample = loadedWave.BitsPerSample;
        existingSource.Channels = loadedWave.Channels;
        existingSource.IsSupported = true;
        existingSource.StatusMessage = "利用可能";
        isDirty |= metadataChanged;
        return false;
    }

    private void AddColumn(string header, string property, int width, string sortKey, bool readOnly = true)
    {
        var column = new DataGridViewTextBoxColumn
        {
            HeaderText = header,
            DataPropertyName = property,
            Width = width,
            ReadOnly = readOnly,
            Tag = sortKey,
            SortMode = DataGridViewColumnSortMode.Programmatic
        };
        grid.Columns.Add(column);
    }

    private void OpenWave()
    {
        using var dialog = new OpenFileDialog { Filter = "歌唱音声 (*.wav;*.flac)|*.wav;*.flac|All files (*.*)|*.*" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        WaveFile loadedWave;
        try
        {
            loadedWave = WaveFile.Load(dialog.FileName);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            MessageBox.Show(this, $"音声を読み込めませんでした。\n{ex.Message}", "読み込みエラー", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        var fullPath = Path.GetFullPath(dialog.FileName);
        RegisterOrUpdateAudioSource(fullPath, loadedWave);

        CancelAudioPitchPreview();
        StopPlayback();
        wave = loadedWave;
        activeAudioPath = fullPath;
        selectedPhonemeId = null;
        SetActiveLyricSequence(activeAudioPath);
        RefreshAudioSourceSelector(activeAudioPath);
        waveform.SetWave(loadedWave);
        audioFileLabel.Text = Path.GetFileName(dialog.FileName);
        candidateEntries = null;
        pitchBox.Clear();
        SetCueBoxValue(0, userModified: false);
        memoBox.Clear();
        useCountBox.Value = 0;
        lastPreviewedAudioPath = null;
        ApplyFilter();
        UpdateStatus();
        if (audioPitchPreview.Visible)
            ShowActiveAudioPitchPreview();
    }

    private void CreateNewCharacter()
    {
        if (!ConfirmSaveChanges())
            return;

        CancelAudioFolderScan();
        StopPlayback();
        CancelAudioPitchPreview();
        project = new OnsoProject();
        ConfigureAudioFolderWatchers();
        projectPath = null;
        activeAudioPath = null;
        selectedPhonemeId = null;
        wave = null;
        editHistory.Clear();
        generatedClipCache.Clear();
        lastPreviewedAudioPath = null;
        candidateEntries = null;
        SetActiveLyricSequence(null);
        RefreshAudioSourceSelector(null);
        waveform.ClearWave();
        audioPitchPreview.SetPreview(null, null);
        audioPreviewTitle.Text = "音源未選択";
        audioPreviewStatus.Text = "歌唱音源を追加してください。";
        audioFileLabel.Text = "音声ファイル未選択";
        isDirty = false;
        ApplyFilter();
        status.Text = "新しいキャラクターのプロジェクトを作成しました。歌唱音源を追加してください。";
    }

    private void OnLyricInputChanged()
    {
        if (suppressLyricInputChange)
            return;

        hasPendingLyricEdit = true;
        lyricUnits = JapaneseMoraParser.Parse(lyricInputBox.Text, appSettings.RegisterAllCharacters).ToList();
        lyricIndex = FindNextUnassignedLyricPosition();
        UpdateLyricProgress();
    }

    private void OnQuickBreathClicked()
    {
        if (wave is not null && waveform.SelectionEnd > waveform.SelectionStart)
        {
            InsertBreath();
            return;
        }

        CommitPendingLyricEdit();
        var span = JapaneseMoraParser.FindMoraTextSpan(lyricInputBox.Text, lyricIndex, appSettings.RegisterAllCharacters);
        PushUndo();
        var updatedText = span is { } target
            ? lyricInputBox.Text.Insert(target.StartIndex, "息")
            : lyricInputBox.Text + "息";
        SaveCurrentLyrics(updatedText);
        MarkProjectDirty();
        status.Text = "歌詞に「息」を挿入しました。";
    }

    private void ApplyQuickLyricReplacement(string replacement)
    {
        CommitPendingLyricEdit();
        var currentText = lyricInputBox.Text;
        string updatedText;

        if (lyricInputBox.Focused && lyricInputBox.SelectionLength > 0)
        {
            var start = lyricInputBox.SelectionStart;
            updatedText = currentText.Remove(start, lyricInputBox.SelectionLength).Insert(start, replacement);
        }
        else if (lyricInputBox.Focused && currentText.Length > 0)
        {
            var caret = lyricInputBox.SelectionStart;
            if (replacement.Length == 0)
            {
                if (caret > 0)
                    updatedText = currentText.Remove(caret - 1, 1);
                else if (caret < currentText.Length)
                    updatedText = currentText.Remove(caret, 1);
                else
                    return;
            }
            else
            {
                var replaceIndex = caret < currentText.Length ? caret : caret - 1;
                updatedText = currentText.Remove(replaceIndex, 1).Insert(replaceIndex, replacement);
            }
        }
        else
        {
            var span = JapaneseMoraParser.FindMoraTextSpan(currentText, lyricIndex, appSettings.RegisterAllCharacters);
            if (span is not { } target)
            {
                if (replacement.Length == 0)
                    return;
                updatedText = currentText + replacement;
            }
            else
            {
                updatedText = currentText.Remove(target.StartIndex, target.Length).Insert(target.StartIndex, replacement);
            }
        }

        if (string.Equals(updatedText, currentText, StringComparison.Ordinal))
            return;

        PushUndo();
        SaveCurrentLyrics(updatedText);
        MarkProjectDirty();
        status.Text = replacement.Length == 0
            ? "歌詞の該当文字を削除しました。"
            : $"歌詞を「{replacement}」へ更新しました。";
    }

    private void CommitPendingLyricEdit()
    {
        if (!hasPendingLyricEdit)
            return;

        hasPendingLyricEdit = false;
        var newLyrics = lyricInputBox.Text.Trim();
        if (string.Equals(newLyrics, activeLyrics, StringComparison.Ordinal))
            return;

        PushUndo();
        SaveCurrentLyrics(newLyrics);
        MarkProjectDirty();
    }

    private void ShowPage(int index)
    {
        if (index < 0 || index >= pagePanels.Length || index == activePageIndex)
            return;

        CommitPendingLyricEdit();
        activePageIndex = index;
        UpdateNavigationButtons();

        workArea.SuspendLayout();
        try
        {
            for (var i = 0; i < pagePanels.Length; i++)
                pagePanels[i].Visible = i == index;
        }
        finally
        {
            workArea.ResumeLayout(performLayout: true);
        }

        if (index == 0 && audioTimelineDirty)
        {
            audioTimelineDirty = false;
            RefreshAudioCutTimeline(selectedPhonemeId ?? SelectedEntry?.Id);
        }
        else if (index == 1 && appSettings.GenerateTableOnTabSwitch && phonemeTableDirty)
        {
            RefreshPhonemeTable(selectedPhonemeId ?? SelectedEntry?.Id);
        }
        else if (index == 2 && !string.Equals(lastPreviewedAudioPath, activeAudioPath ?? string.Empty, StringComparison.OrdinalIgnoreCase))
        {
            ShowActiveAudioPitchPreview();
        }
    }

    private void UpdateNavigationButtons()
    {
        cutNavButton.BackColor = activePageIndex == 0 ? UiTheme.NavActiveButton : UiTheme.NavInactiveButton;
        lyricNavButton.BackColor = activePageIndex == 1 ? UiTheme.NavActiveButton : UiTheme.NavInactiveButton;
        audioListNavButton.BackColor = activePageIndex == 2 ? UiTheme.NavActiveButton : UiTheme.NavInactiveButton;
    }

    private void SyncRowDurationSelector()
    {
        var label = $"{Math.Round(waveform.RowDurationSeconds):0}秒";
        if (!rowDurationSelector.Items.Contains(label))
            return;

        suppressRowDurationSync = true;
        try
        {
            rowDurationSelector.SelectedItem = label;
        }
        finally
        {
            suppressRowDurationSync = false;
        }
    }

    private string? GetNavDragFilePath()
    {
        var entry = SelectedEntry;
        if (entry is not null)
        {
            if (generatedClipCache.TryGetValue(entry.Id, out var cached) && File.Exists(cached.ClipPath))
                return cached.ClipPath;
            if (!string.IsNullOrWhiteSpace(entry.ExportedAudioPath) && File.Exists(entry.ExportedAudioPath))
                return entry.ExportedAudioPath;
        }
        if (!string.IsNullOrWhiteSpace(activeAudioPath) && File.Exists(activeAudioPath))
            return activeAudioPath;
        return null;
    }

    private string? EnsurePhonemeClipGenerated(PhonemeEntry entry)
    {
        if (!appSettings.AutoGeneratePhonemeWav)
            return null;

        var sequenceIndex = GetPhonemeSequenceIndex(entry);
        var outputRoot = appSettings.ResolveWaveOutputDirectory();
        var projectFolder = appSettings.OrganizeClipsByProject ? GetActiveProjectFolderName() : null;
        var signature = $"{entry.SourceAudioPath}|{entry.StartSeconds:R}|{entry.EndSeconds:R}|{appSettings.ClipMarginMilliseconds}|{outputRoot}|{projectFolder}|{sequenceIndex}";

        lock (clipGenerationLock)
        {
            if (generatedClipCache.TryGetValue(entry.Id, out var existing)
                && string.Equals(existing.Signature, signature, StringComparison.Ordinal)
                && File.Exists(existing.ClipPath))
            {
                return existing.ClipPath;
            }
        }

        try
        {
            var sourceInfo = project.AudioSources.FirstOrDefault(s => SameAudioPath(s.ResolvedPath, entry.SourceAudioPath));
            var duration = sourceInfo?.DurationSeconds
                ?? (SameAudioPath(entry.SourceAudioPath, activeAudioPath) ? wave?.DurationSeconds : null);

            string? oldClipPath;
            string? generatedPath;
            lock (clipGenerationLock)
            {
                if (generatedClipCache.TryGetValue(entry.Id, out var doubleChecked)
                    && string.Equals(doubleChecked.Signature, signature, StringComparison.Ordinal)
                    && File.Exists(doubleChecked.ClipPath))
                {
                    return doubleChecked.ClipPath;
                }

                oldClipPath = generatedClipCache.TryGetValue(entry.Id, out var previousCached)
                    ? previousCached.ClipPath
                    : entry.ExportedAudioPath;

                generatedPath = PhonemeClipGenerator.GenerateClip(
                    entry,
                    sequenceIndex,
                    duration,
                    outputRoot,
                    appSettings.ClipMarginMilliseconds,
                    projectFolder);
                if (generatedPath is null)
                    return null;

                generatedClipCache[entry.Id] = (signature, generatedPath);
            }

            entry.ExportedAudioPath = generatedPath;
            if (!string.IsNullOrWhiteSpace(oldClipPath)
                && !string.Equals(Path.GetFullPath(oldClipPath), Path.GetFullPath(generatedPath), StringComparison.OrdinalIgnoreCase))
            {
                PostToUi(() => CleanupOldClipSafely(oldClipPath, outputRoot));
            }
            return generatedPath;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or ArgumentException or InvalidOperationException or COMException)
        {
            PostToUi(() => status.Text = $"音素WAVの自動生成をスキップしました: {ex.Message}");
            return null;
        }
    }

    private void RequestPhonemeClipGenerationAsync(PhonemeEntry entry)
    {
        if (!appSettings.AutoGeneratePhonemeWav)
            return;

        clipGenerationCancellation?.Cancel();
        clipGenerationCancellation?.Dispose();
        clipGenerationCancellation = new CancellationTokenSource();
        var token = clipGenerationCancellation.Token;
        var targetId = entry.Id;

        _ = Task.Run(() =>
        {
            if (token.IsCancellationRequested)
                return;
            var path = EnsurePhonemeClipGenerated(entry);
            if (token.IsCancellationRequested || path is null)
                return;

            PostToUi(() =>
            {
                if (selectedPhonemeId == targetId)
                    UpdateNavWavBadge();
            });
        }, token);
    }

    private int GetPhonemeSequenceIndex(PhonemeEntry entry)
    {
        if (phonemeIndexMap.TryGetValue(entry.Id, out var index))
            return index;
        var fallback = project.Phonemes.IndexOf(entry);
        return fallback >= 0 ? fallback : 0;
    }

    private string GetActiveProjectFolderName()
    {
        if (!string.IsNullOrWhiteSpace(project.Name))
            return project.Name;
        if (!string.IsNullOrWhiteSpace(projectPath))
            return Path.GetFileNameWithoutExtension(projectPath);
        if (!string.IsNullOrWhiteSpace(project.NativeSourceJsonPath))
            return Path.GetFileNameWithoutExtension(project.NativeSourceJsonPath);
        return "default";
    }

    private void UpdateNavWavBadge()
    {
        var path = GetNavDragFilePath();
        if (string.IsNullOrWhiteSpace(path))
        {
            navIcon.Text = "♪\n.wav";
            navFileLabel.Text = "未選択";
            uiToolTip.SetToolTip(navIcon, "切り出し済みまたは開いている音声をDAWへドラッグできます");
            uiToolTip.SetToolTip(navFileLabel, string.Empty);
            return;
        }

        var fileName = Path.GetFileName(path);
        navIcon.Text = "♪\n.wav";
        navFileLabel.Text = fileName;
        var tip = $"DAWへドラッグ＆ドロップ: {fileName}";
        uiToolTip.SetToolTip(navIcon, tip);
        uiToolTip.SetToolTip(navFileLabel, tip);
    }

    private void OnNavIconMouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left)
            return;

        navDragStart = e.Location;
        navDragPending = GetNavDragFilePath() is not null;
    }

    private void OnNavIconMouseMove(object? sender, MouseEventArgs e)
    {
        if (!navDragPending || (e.Button & MouseButtons.Left) != MouseButtons.Left)
            return;

        if (Math.Abs(e.X - navDragStart.X) < SystemInformation.DragSize.Width
            && Math.Abs(e.Y - navDragStart.Y) < SystemInformation.DragSize.Height)
            return;

        navDragPending = false;
        var draggedEntry = SelectedEntry;
        if (draggedEntry is not null)
            EnsurePhonemeClipGenerated(draggedEntry);
        var path = GetNavDragFilePath();
        if (path is null)
            return;

        var data = new DataObject(DataFormats.FileDrop, new[] { path });
        isInternalFileDrag = true;
        DragDropEffects effect;
        try
        {
            effect = DoDragDrop(data, DragDropEffects.Copy);
        }
        finally
        {
            isInternalFileDrag = false;
        }
        if (effect != DragDropEffects.None)
        {
            if (draggedEntry is not null && project.Phonemes.Contains(draggedEntry))
            {
                PushUndo();
                if (draggedEntry.UseCount < int.MaxValue)
                    draggedEntry.UseCount++;
                useCountBox.Value = Math.Clamp(draggedEntry.UseCount, (int)useCountBox.Minimum, (int)useCountBox.Maximum);
                MarkProjectDirty();
                ApplyFilter();
            }
            status.Text = $"DAWへ音声ファイルを渡しました: {Path.GetFileName(path)}";
        }
    }

    private void UpdateLyricProgress()
    {
        if (lyricUnits.Count == 0)
        {
            labelBox.Clear();
            lyricProgress.Text = "歌詞: 未登録";
            return;
        }

        if (lyricIndex >= lyricUnits.Count)
        {
            labelBox.Clear();
            lyricProgress.Text = $"歌詞: 完了 ({lyricUnits.Count}/{lyricUnits.Count}モーラ)";
            return;
        }

        var current = lyricUnits[lyricIndex];
        labelBox.Text = current.Text;
        var hint = string.Empty;
        if (current.Text == "ん")
        {
            var nextUnit = lyricIndex + 1 < lyricUnits.Count ? lyricUnits[lyricIndex + 1] : null;
            var allophone = JapaneseMoraParser.GetMoraicNasalAllophone(nextUnit?.Consonant, nextUnit?.Vowel);
            var tag = JapaneseMoraParser.FormatNasalAllophoneLabel(allophone);
            if (!string.IsNullOrEmpty(tag))
                hint = $" {tag}";
        }
        else if (JapaneseMoraParser.IsVoicedConsonant(current.Consonant))
        {
            hint = " (有声)";
        }
        lyricProgress.Text = $"歌詞 {lyricIndex + 1}/{lyricUnits.Count}モーラ: {current.Text}{hint}";
    }

    private void AddPhoneme()
    {
        CommitPendingLyricEdit();
        if (lyricIndex < lyricUnits.Count && lyricUnits[lyricIndex].IsBreath)
        {
            InsertBreath();
            return;
        }
        if (!HasValidSelection())
            return;
        if (!TryGetPitch(out var pitchMidi, out var pitchHz))
            return;
        if (!TryGetCue(out var cueSeconds))
            return;

        PushUndo();
        var label = string.IsNullOrWhiteSpace(labelBox.Text) ? "(未設定)" : labelBox.Text.Trim();
        project.Phonemes.Add(new PhonemeEntry
        {
            Label = label,
            Pronunciation = label,
            FileName = activeAudioPath is null ? string.Empty : Path.GetFileNameWithoutExtension(activeAudioPath),
            SourceAudioPath = activeAudioPath ?? project.AudioFilePath ?? string.Empty,
            Consonant = ExtractConsonant(label),
            Vowel = ExtractVowel(label),
            Kind = ParseKind(),
            PreviousVowel = prevBox.Text.Trim(),
            NextConsonant = nextBox.Text.Trim(),
            LyricPosition = lyricIndex < lyricUnits.Count ? lyricIndex : null,
            StartSeconds = waveform.SelectionStart,
            CueSeconds = cueSeconds,
            EndSeconds = waveform.SelectionEnd,
            PitchHz = pitchHz,
            PitchMidi = pitchMidi,
            PitchSortValue = pitchMidi
        });
        if (lyricIndex < lyricUnits.Count)
        {
            AssignLyricPosition(project.Phonemes[^1], lyricIndex);
            lyricIndex = FindNextUnassignedLyricPosition();
        }
        selectedPhonemeId = null;
        UpdateLyricProgress();
        candidateEntries = null;
        MarkProjectDirty();
        ApplyFilter();
        RefreshAudioSourceList(activeAudioPath);
    }

    private void ToggleFavorite()
    {
        var entry = SelectedEntry;
        if (entry is null)
        {
            MessageBox.Show(this, "お気に入りにする音素を一覧から選択してください。", "音素未選択", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        PushUndo();
        entry.IsFavorite = !entry.IsFavorite;
        MarkProjectDirty();
        ApplyFilter();
    }

    private void InsertBreath()
    {
        CommitPendingLyricEdit();
        if (!HasValidSelection())
            return;

        PushUndo();
        var breath = new PhonemeEntry
        {
            Label = "br",
            Pronunciation = "息",
            IsBreath = true,
            Kind = VoiceUnitKind.Other,
            FileName = activeAudioPath is null ? string.Empty : Path.GetFileNameWithoutExtension(activeAudioPath),
            SourceAudioPath = activeAudioPath ?? project.AudioFilePath ?? string.Empty,
            LyricPosition = lyricIndex < lyricUnits.Count && lyricUnits[lyricIndex].IsBreath ? lyricIndex : null,
            StartSeconds = waveform.SelectionStart,
            CueSeconds = waveform.SelectionStart,
            EndSeconds = waveform.SelectionEnd
        };
        project.Phonemes.Add(breath);
        if (lyricIndex < lyricUnits.Count && lyricUnits[lyricIndex].IsBreath)
        {
            AssignLyricPosition(breath, lyricIndex);
            lyricIndex = FindNextUnassignedLyricPosition();
        }
        selectedPhonemeId = null;
        UpdateLyricProgress();
        candidateEntries = null;
        MarkProjectDirty();
        ApplyFilter();
        RefreshAudioSourceList(activeAudioPath);
    }

    private bool HasValidSelection()
    {
        if (wave is null || waveform.SelectionEnd <= waveform.SelectionStart)
        {
            MessageBox.Show(this, "音声を開き、波形上で範囲を選択してください。", "範囲未選択", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }

        return true;
    }

    private bool TryGetPitch(out double? midi, out double? hertz)
    {
        midi = null;
        hertz = null;
        if (!string.IsNullOrWhiteSpace(pitchBox.Text))
        {
            if (!double.TryParse(pitchBox.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var enteredMidi)
                || !double.IsFinite(enteredMidi)
                || enteredMidi is < 0 or > 127)
            {
                MessageBox.Show(this, "音程は0～127のMIDIノート番号で入力してください。", "音程の入力エラー", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                pitchBox.Focus();
                return false;
            }

            midi = enteredMidi;
            hertz = 440 * Math.Pow(2, (enteredMidi - 69) / 12);
            return true;
        }

        hertz = EstimatePitchHz();
        if (hertz.HasValue)
            midi = 69 + 12 * Math.Log2(hertz.Value / 440);
        return true;
    }

    private void SetCueBoxValue(double seconds, bool userModified)
    {
        suppressCueBoxChange = true;
        try
        {
            cueBox.Text = seconds.ToString("0.000", CultureInfo.CurrentCulture);
            cueBoxModifiedByUser = userModified;
        }
        finally
        {
            suppressCueBoxChange = false;
        }
    }

    private bool TryGetCue(out double cueSeconds)
    {
        if (!cueBoxModifiedByUser)
        {
            cueSeconds = waveform.SelectionStart;
            return true;
        }

        const double roundingTolerance = 0.001;
        if (!double.TryParse(cueBox.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var enteredCue)
            || !double.IsFinite(enteredCue)
            || enteredCue < waveform.SelectionStart - roundingTolerance
            || enteredCue > waveform.SelectionEnd + roundingTolerance)
        {
            MessageBox.Show(this, "cueは選択範囲の開始から終了までの秒数で入力してください。", "cueの入力エラー", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            cueBox.Focus();
            cueSeconds = 0;
            return false;
        }

        cueSeconds = Math.Clamp(enteredCue, waveform.SelectionStart, waveform.SelectionEnd);
        return true;
    }

    private double? EstimatePitchHz() => wave is null
        ? null
        : PitchEstimator.EstimatePitchHz(wave, waveform.SelectionStart, waveform.SelectionEnd);

    private void FillPitchEstimate()
    {
        if (!HasValidSelection())
            return;

        var pitchHz = EstimatePitchHz();
        if (pitchHz is null)
        {
            pitchBox.Clear();
            status.Text = "選択範囲から有効な音程を推定できませんでした。";
            return;
        }

        var midi = 69 + 12 * Math.Log2(pitchHz.Value / 440d);
        pitchBox.Text = midi.ToString("0.##", CultureInfo.CurrentCulture);
        status.Text = $"推定音程: MIDI {midi:0.##} / {pitchHz.Value:0.0} Hz（必要なら修正してください）";
    }

    private VoiceUnitKind ParseKind() => Enum.TryParse<VoiceUnitKind>(kindBox.SelectedItem?.ToString(), out var value) ? value : VoiceUnitKind.CV;
    private static string ExtractVowel(string text) => JapaneseMoraParser.Parse(text).LastOrDefault(unit => unit.Vowel.Length > 0)?.Vowel ?? string.Empty;
    private static string ExtractConsonant(string text) => JapaneseMoraParser.Parse(text).LastOrDefault(unit => unit.Consonant.Length > 0)?.Consonant ?? string.Empty;

    private PhonemeEntry? SelectedEntry =>
        grid.SelectedRows.Count > 0 && grid.SelectedRows[0].DataBoundItem is PhonemeEntry gridEntry
            ? gridEntry
            : selectedPhonemeId is { } id
                ? project.Phonemes.FirstOrDefault(entry => entry.Id == id)
                : null;

    private void LoadSelected()
    {
        var entry = grid.SelectedRows.Count == 0 ? null : grid.SelectedRows[0].DataBoundItem as PhonemeEntry;
        if (entry is null)
            return;

        selectedPhonemeId = entry.Id;
        LoadPhonemeEntry(entry);
        RequestPhonemeClipGenerationAsync(entry);
        waveform.SelectPhoneme(entry.Id, scrollToPhoneme: true);
        UpdateNavWavBadge();
        if (activePageIndex == 1 && appSettings.AutoPlayOnTableSelect)
            PlaySelection();
    }

    private void OnWaveformPhonemeSelected(PhonemeEntry entry)
    {
        selectedPhonemeId = entry.Id;
        SyncGridSelection(entry.Id);
        LoadPhonemeEntry(entry);
        RequestPhonemeClipGenerationAsync(entry);
        UpdateNavWavBadge();
        status.Text = $"音素選択: {WaveformTimelineLayout.FormatBarLabel(entry)} ({entry.StartSeconds:0.000}s - {entry.EndSeconds:0.000}s)";
    }

    private void OnWaveformBoundaryEdited(PhonemeBoundaryEditedEventArgs args)
    {
        var entry = project.Phonemes.FirstOrDefault(candidate => candidate.Id == args.Entry.Id);
        if (entry is null)
            return;

        PushUndo();
        entry.StartSeconds = args.NewStartSeconds;
        entry.EndSeconds = args.NewEndSeconds;
        entry.CueSeconds = Math.Clamp(entry.CueSeconds, entry.StartSeconds, entry.EndSeconds);
        selectedPhonemeId = entry.Id;
        MarkProjectDirty();
        candidateEntries = null;
        LoadPhonemeEntry(entry);
        RequestPhonemeClipGenerationAsync(entry);
        ApplyFilter();
        status.Text = $"音素「{entry.Pronunciation}」の範囲を更新しました: {entry.StartSeconds:0.000}s - {entry.EndSeconds:0.000}s";
    }

    private void SyncGridSelection(Guid? entryId)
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

    private void LoadPhonemeEntry(PhonemeEntry entry)
    {
        labelBox.Text = entry.Pronunciation;
        if (!string.IsNullOrWhiteSpace(entry.SourceAudioPath))
            LoadAudioSource(entry.SourceAudioPath);
        kindBox.SelectedItem = entry.Kind.ToString();
        prevBox.Text = entry.PreviousVowel;
        nextBox.Text = entry.NextConsonant;
        suppressWaveformSelection = true;
        try
        {
            waveform.SetSelection(entry.StartSeconds, entry.EndSeconds);
        }
        finally
        {
            suppressWaveformSelection = false;
        }
        pitchBox.Text = entry.PitchMidi?.ToString("0.##", CultureInfo.CurrentCulture) ?? string.Empty;
        SetCueBoxValue(entry.CueSeconds, userModified: Math.Abs(entry.CueSeconds - entry.StartSeconds) > 0.0005);
        memoBox.Text = entry.Memo;
        useCountBox.Value = Math.Clamp(entry.UseCount, (int)useCountBox.Minimum, (int)useCountBox.Maximum);
        UpdateStatus();
    }

    private void EditSelected()
    {
        var entry = SelectedEntry;
        if (entry is null)
        {
            MessageBox.Show(this, "更新する音素を一覧から選択してください。", "音素未選択", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (!HasValidSelection() || !TryGetPitch(out var pitchMidi, out var pitchHz) || !TryGetCue(out var cueSeconds))
            return;

        PushUndo();
        entry.Label = entry.Pronunciation = labelBox.Text.Trim();
        entry.Kind = ParseKind();
        entry.PreviousVowel = prevBox.Text.Trim();
        entry.NextConsonant = nextBox.Text.Trim();
        entry.StartSeconds = waveform.SelectionStart;
        entry.CueSeconds = cueSeconds;
        entry.EndSeconds = waveform.SelectionEnd;
        entry.Vowel = ExtractVowel(entry.Pronunciation);
        entry.Consonant = ExtractConsonant(entry.Pronunciation);
        entry.PitchHz = pitchHz;
        entry.PitchMidi = pitchMidi;
        entry.PitchSortValue = pitchMidi;
        entry.Memo = memoBox.Text.Trim();
        entry.UseCount = decimal.ToInt32(useCountBox.Value);
        entry.SourceAudioPath = activeAudioPath ?? entry.SourceAudioPath;
        entry.FileName = activeAudioPath is null ? entry.FileName : Path.GetFileNameWithoutExtension(activeAudioPath);
        RequestPhonemeClipGenerationAsync(entry);
        MarkProjectDirty();
        candidateEntries = null;
        ApplyFilter();
        RefreshAudioSourceList(activeAudioPath);
    }

    private void DeleteSelected()
    {
        var entry = SelectedEntry;
        if (entry is null)
            return;

        PushUndo();
        var oldClipPath = entry.ExportedAudioPath;
        project.Phonemes.Remove(entry);
        project.LyricAssignments.RemoveAll(assignment => assignment.PhonemeEntryId == entry.Id);
        generatedClipCache.Remove(entry.Id);
        CleanupOldClipSafely(oldClipPath, appSettings.ResolveWaveOutputDirectory());
        if (selectedPhonemeId == entry.Id)
            selectedPhonemeId = null;
        candidateEntries = null;
        MarkProjectDirty();
        ApplyFilter();
        RefreshAudioSourceList(activeAudioPath);
    }

    private void PushUndo()
    {
        editHistory.Push(CaptureEditorState());
    }

    private void Undo()
    {
        if (!editHistory.TryUndo(CaptureEditorState(), out var previous))
            return;

        RestoreEditorState(previous);
    }

    private void Redo()
    {
        if (!editHistory.TryRedo(CaptureEditorState(), out var next))
            return;

        RestoreEditorState(next);
    }

    private EditorState CaptureEditorState() => new(
        Clone(project.Phonemes),
        CloneAssignments(project.LyricAssignments),
        project.Lyrics,
        activeLyrics,
        lyricSequenceAudioPath,
        lyricIndex,
        project.AudioSources.Select(source => new AudioSourceEditorState(
            source,
            source.IsBookmarked,
            [.. (source.Tags ?? [])],
            source.Memo,
            source.Lyrics)).ToList(),
        audioListView.SelectedItems
            .Cast<ListViewItem>()
            .Select(item => item.Tag as AudioSourceInfo)
            .Where(source => source is not null)
            .Select(source => source!.ResolvedPath)
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(path => path!)
            .ToList(),
        SelectedEntry?.Id);

    private void RestoreEditorState(EditorState state)
    {
        project.Phonemes = state.Phonemes;
        project.LyricAssignments = state.Assignments;
        project.Lyrics = state.ProjectLyrics;
        foreach (var sourceState in state.AudioSources)
        {
            if (!project.AudioSources.Contains(sourceState.Source))
                continue;
            sourceState.Source.IsBookmarked = sourceState.IsBookmarked;
            sourceState.Source.Tags = [.. sourceState.Tags];
            sourceState.Source.Memo = sourceState.Memo;
            sourceState.Source.Lyrics = sourceState.Lyrics;
        }

        if (SameAudioPath(state.LyricSequenceAudioPath, lyricSequenceAudioPath))
        {
            activeLyrics = state.ActiveLyrics;
            lyricUnits = JapaneseMoraParser.Parse(activeLyrics, appSettings.RegisterAllCharacters).ToList();
            lyricIndex = Math.Clamp(state.LyricIndex, 0, lyricUnits.Count);
            SetLyricInputText(activeLyrics);
            UpdateLyricProgress();
        }
        else
        {
            SetActiveLyricSequence(activeAudioPath);
        }

        selectedPhonemeId = state.SelectedPhonemeId;
        candidateEntries = null;
        isDirty = true;
        ApplyFilter();
        SyncGridSelection(state.SelectedPhonemeId);
        RefreshAudioSourceList(activeAudioPath);
        SelectAudioListPaths(state.SelectedAudioSourcePaths);
    }

    private static List<PhonemeEntry> Clone(IEnumerable<PhonemeEntry> source) => source.Select(e => new PhonemeEntry
    {
        Id = e.Id,
        Label = e.Label,
        FileName = e.FileName,
        SourceAudioPath = e.SourceAudioPath,
        ExportedAudioPath = e.ExportedAudioPath,
        Pronunciation = e.Pronunciation,
        Consonant = e.Consonant,
        Vowel = e.Vowel,
        UseCount = e.UseCount,
        IsFavorite = e.IsFavorite,
        Memo = e.Memo,
        Kind = e.Kind,
        PreviousVowel = e.PreviousVowel,
        NextConsonant = e.NextConsonant,
        IsBreath = e.IsBreath,
        StartSeconds = e.StartSeconds,
        CueSeconds = e.CueSeconds,
        EndSeconds = e.EndSeconds,
        PitchHz = e.PitchHz,
        PitchMidi = e.PitchMidi,
        PitchSortValue = e.PitchSortValue,
        PitchLabel = e.PitchLabel,
        NativeMidicent = e.NativeMidicent,
        NativePreviousWord = e.NativePreviousWord,
        NativeNextWord = e.NativeNextWord,
        LyricPosition = e.LyricPosition
    }).ToList();

    private static List<LyricAssignment> CloneAssignments(IEnumerable<LyricAssignment> source) =>
        source.Select(assignment => new LyricAssignment
        {
            PhonemeEntryId = assignment.PhonemeEntryId,
            Position = assignment.Position,
            AudioSourcePath = assignment.AudioSourcePath
        }).ToList();

    private void AssignLyricPosition(PhonemeEntry entry, int position)
    {
        entry.LyricPosition = position;
        if (!project.LyricAssignments.Any(assignment =>
                assignment.PhonemeEntryId == entry.Id
                && assignment.Position == position
                && SameAudioPath(assignment.AudioSourcePath, lyricSequenceAudioPath)))
        {
            project.LyricAssignments.Add(new LyricAssignment
            {
                PhonemeEntryId = entry.Id,
                Position = position,
                AudioSourcePath = lyricSequenceAudioPath ?? string.Empty
            });
        }
    }

    private void ApplyFilter(Guid? exactPhonemeId = null, bool forcePopulateTable = false)
    {
        RebuildPhonemeIndexMap();
        var selectedEntryId = selectedPhonemeId ?? SelectedEntry?.Id;

        if (activePageIndex == 0 || exactPhonemeId is not null)
        {
            audioTimelineDirty = false;
            RefreshAudioCutTimeline(selectedEntryId);
        }
        else
        {
            audioTimelineDirty = true;
        }

        if (activePageIndex == 1 || forcePopulateTable || exactPhonemeId is not null)
        {
            RefreshPhonemeTable(selectedEntryId, exactPhonemeId, forcePopulateTable);
        }
        else
        {
            phonemeTableDirty = true;
            status.Text = $"登録音素: {project.Phonemes.Count} 件";
        }

        UpdateNavWavBadge();
        UpdateWindowTitle();
    }

    private void RebuildPhonemeIndexMap()
    {
        phonemeIndexMap.Clear();
        for (var i = 0; i < project.Phonemes.Count; i++)
            phonemeIndexMap[project.Phonemes[i].Id] = i;
    }

    private void RefreshPhonemeTable(Guid? selectedEntryId, Guid? exactPhonemeId = null, bool forcePopulateTable = false)
    {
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
            ShowAllWhenEmpty: appSettings.ShowAllRowsWhenSearchEmpty,
            PhoneticAttribute: selectedAttribute);

        List<PhonemeEntry> rows;
        if (!forcePopulateTable
            && !criteria.ShowAllWhenEmpty
            && criteria.IsAllEmpty
            && candidateEntries is null
            && exactPhonemeId is null)
        {
            rows = [];
        }
        else
        {
            IEnumerable<PhonemeEntry> source = exactPhonemeId is { } id
                ? project.Phonemes.Where(entry => entry.Id == id)
                : candidateEntries ?? project.Phonemes;
            var filtered = source.Where(entry => PhonemeSearch.Matches(entry, criteria));
            rows = ApplyGridSorting(filtered).ToList();
        }

        suppressSelectionLoad = true;
        suppressGridCellEvents = true;
        try
        {
            grid.DataSource = new BindingSource { DataSource = rows };
            grid.ClearSelection();
            UpdateGridSortGlyphs();
        }
        finally
        {
            suppressGridCellEvents = false;
            suppressSelectionLoad = false;
        }
        phonemeTableDirty = false;
        SyncGridSelection(selectedEntryId);
        status.Text = $"表示中: {rows.Count} / {project.Phonemes.Count} 件";
    }

    private IEnumerable<PhonemeEntry> ApplyGridSorting(IEnumerable<PhonemeEntry> source)
    {
        if (string.IsNullOrWhiteSpace(gridSortKey))
            return candidateEntries is null ? source.OrderBy(entry => entry.StartSeconds) : source;

        var ascending = gridSortAscending;
        return gridSortKey switch
        {
            "FileName" => OrderByDirection(source, entry => entry.FileName, StringComparer.OrdinalIgnoreCase, ascending),
            "SequenceNumber" => OrderByDirection(source, GetPhonemeSequenceIndex, ascending),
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
            "PhoneticBadge" => OrderByDirection(source, PhonemeSearch.FormatPhoneticBadge, StringComparer.OrdinalIgnoreCase, ascending),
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

        ApplyFilter(forcePopulateTable: true);
    }

    private void OnGridCellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
    {
        if (e.RowIndex < 0 || e.RowIndex >= grid.Rows.Count
            || grid.Rows[e.RowIndex].DataBoundItem is not PhonemeEntry entry)
            return;

        if (grid.Columns[e.ColumnIndex].Tag is not string key)
            return;

        switch (key)
        {
            case "SequenceNumber":
                e.Value = phonemeIndexMap.TryGetValue(entry.Id, out var index)
                    ? index.ToString("0000", CultureInfo.InvariantCulture)
                    : "—";
                e.FormattingApplied = true;
                break;
            case "PitchName":
                e.Value = WaveformTimelineLayout.FormatNoteName(entry);
                e.FormattingApplied = true;
                break;
            case "Consonant":
                e.Value = FormatConsonantForDisplay(entry);
                e.FormattingApplied = true;
                break;
            case "Midicent":
                var midicent = GetMidicentSortValue(entry);
                e.Value = midicent > 0 ? midicent.ToString("0", CultureInfo.InvariantCulture) : string.Empty;
                e.FormattingApplied = true;
                break;
            case "Duration" or "StartSeconds" or "CueSeconds" or "EndSeconds":
                if (e.Value is double seconds)
                {
                    e.Value = seconds.ToString("0.000", CultureInfo.InvariantCulture);
                    e.FormattingApplied = true;
                }
                break;
            case "PhoneticBadge":
                var badge = PhonemeSearch.FormatPhoneticBadge(entry);
                e.Value = badge;
                e.FormattingApplied = true;
                if (e.CellStyle is not null)
                {
                    e.CellStyle.ForeColor = badge switch
                    {
                        "有声" => Color.FromArgb(118, 226, 178),
                        "無声化" => Color.FromArgb(245, 194, 96),
                        _ when badge.StartsWith("ん", StringComparison.Ordinal) => Color.FromArgb(132, 206, 250),
                        _ => UiTheme.TextMuted
                    };
                }
                break;
        }
    }

    private void OnGridCellMouseDown(object? sender, DataGridViewCellMouseEventArgs e)
    {
        if (e.RowIndex >= 0 && e.ColumnIndex >= 0 && grid.Columns[e.ColumnIndex] is DataGridViewCheckBoxColumn)
            pendingGridEditBeforeState ??= CaptureEditorState();
    }

    private void OnGridCellValueChanged(object? sender, DataGridViewCellEventArgs e)
    {
        if (suppressGridCellEvents || e.RowIndex < 0 || e.RowIndex >= grid.Rows.Count
            || grid.Rows[e.RowIndex].DataBoundItem is not PhonemeEntry entry)
            return;

        if (pendingGridEditBeforeState is not null)
        {
            editHistory.Push(pendingGridEditBeforeState);
            pendingGridEditBeforeState = null;
        }

        if (entry.UseCount < 0)
            entry.UseCount = 0;
        entry.Memo ??= string.Empty;

        if (selectedPhonemeId == entry.Id)
        {
            memoBox.Text = entry.Memo;
            useCountBox.Value = Math.Clamp(entry.UseCount, (int)useCountBox.Minimum, (int)useCountBox.Maximum);
        }

        MarkProjectDirty();
        waveform.Invalidate();
    }

    private string FormatConsonantForDisplay(PhonemeEntry entry)
    {
        if (appSettings.ShowSingleConsonant)
            return entry.Consonant;

        var variants = JapaneseMoraParser.GetConsonantVariants(entry.Pronunciation);
        return variants.Count > 1 ? string.Join(" / ", variants) : entry.Consonant;
    }

    private static double GetMidicentSortValue(PhonemeEntry entry) =>
        entry.NativeMidicent
        ?? (entry.PitchMidi is { } midi && double.IsFinite(midi)
            ? Math.Round(midi * 100.0, MidpointRounding.AwayFromZero)
            : 0.0);

    private void RefreshAudioCutTimeline(Guid? selectedEntryId)
    {
        var timelineEntries = string.IsNullOrWhiteSpace(activeAudioPath)
            ? []
            : project.Phonemes
                .Where(entry => SameAudioPath(entry.SourceAudioPath, activeAudioPath))
                .OrderBy(entry => entry.StartSeconds)
                .ThenBy(entry => entry.EndSeconds)
                .ToList();

        var validSelection = selectedEntryId is { } id && timelineEntries.Any(entry => entry.Id == id)
            ? selectedEntryId
            : null;
        waveform.SetPhonemes(timelineEntries, validSelection);
    }

    private void ShowMoraCandidates()
    {
        CommitPendingLyricEdit();
        if (lyricIndex >= lyricUnits.Count)
        {
            MessageBox.Show(this, "候補を表示する未登録の歌詞モーラがありません。", "候補なし", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var context = JapaneseMoraParser.CreateContexts(lyricUnits)[lyricIndex];
        var candidates = PhonemeCandidateFinder.Find(project.Phonemes, context);
        candidateEntries = candidates
            .Select(candidate => candidate.Entry)
            .ToList();
        ApplyFilter();
        status.Text = $"モーラ「{context.Current.Text}」候補: {candidateEntries.Count}件"
            + (context.PreviousVowel.Length > 0 ? $" / 前母音 {context.PreviousVowel}" : string.Empty)
            + (context.NextConsonant.Length > 0 ? $" / 次子音 {context.NextConsonant}" : string.Empty)
            + (candidates.Count > 0 ? $" / 上位候補: {candidates[0].Reason}" : string.Empty);
    }

    private void UseSelectedCandidate()
    {
        var entry = SelectedEntry;
        if (candidateEntries is null || entry is null || lyricIndex >= lyricUnits.Count || !candidateEntries.Contains(entry))
        {
            MessageBox.Show(this, "候補一覧から割り当てる音素を選択してください。", "候補未選択", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        PushUndo();
        AssignLyricPosition(entry, lyricIndex);
        if (entry.UseCount < int.MaxValue)
            entry.UseCount++;
        var assignedPosition = lyricIndex;
        lyricIndex++;
        candidateEntries = null;
        MarkProjectDirty();
        UpdateLyricProgress();
        ApplyFilter();
        status.Text = $"音素「{entry.Pronunciation}」を歌詞{assignedPosition + 1}モーラ目に割り当てました。";
    }

    private void ClearCandidateFilter()
    {
        candidateEntries = null;
        ApplyFilter();
    }

    private void ClearFilters()
    {
        fileNameSearch.Clear();
        vowelSearch.Clear();
        consonantSearch.Clear();
        prevVowelSearch.Clear();
        nextConsonantSearch.Clear();
        searchBox.Clear();
        phoneticAttributeBox.SelectedIndex = 0;
        exactBox.Checked = false;
        candidateEntries = null;
        gridSortKey = null;
        gridSortAscending = true;
        ApplyFilter(forcePopulateTable: true);
    }

    private void OpenProject()
    {
        using var dialog = new OpenFileDialog { Filter = "OtoShelf / 本家音素DB (*.json;*.bak)|*.json;*.bak|すべてのファイル (*.*)|*.*" };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        ProjectLoadResult loadResult;
        try
        {
            loadResult = ProjectFileStore.Load(dialog.FileName);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or NotSupportedException or ArgumentException)
        {
            MessageBox.Show(this, $"プロジェクトを読み込めませんでした。\n{ex.Message}", "読み込みエラー", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        var loaded = loadResult.Project;
        var audioPath = loaded.AudioFilePath ?? string.Empty;

        WaveFile? loadedWave = null;
        string? audioLoadError = null;
        if (!string.IsNullOrEmpty(audioPath) && File.Exists(audioPath))
        {
            try
            {
                loadedWave = WaveFile.Load(audioPath);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
            {
                audioLoadError = ex.Message;
            }
        }

        if (!ConfirmSaveChanges())
            return;

        CancelAudioFolderScan();
        StopPlayback();
        CancelAudioPitchPreview();
        project = loaded;
        ConfigureAudioFolderWatchers();
        projectPath = loadResult.ImportedFromNativeJson ? null : Path.GetFullPath(dialog.FileName);
        editHistory.Clear();
        generatedClipCache.Clear();
        lastPreviewedAudioPath = null;
        candidateEntries = null;
        selectedPhonemeId = null;
        activeAudioPath = string.IsNullOrEmpty(audioPath) ? null : audioPath;
        SetActiveLyricSequence(activeAudioPath);
        RefreshAudioSourceSelector(activeAudioPath);
        wave = loadedWave;
        if (loadedWave is null)
        {
            waveform.ClearWave();
            audioFileLabel.Text = string.IsNullOrEmpty(audioPath)
                ? "音声ファイル未設定"
                : audioLoadError is null
                    ? $"音声ファイルが見つかりません: {Path.GetFileName(audioPath)}"
                    : $"音声を読み込めません: {Path.GetFileName(audioPath)}";
        }
        else
        {
            waveform.SetWave(loadedWave);
            audioFileLabel.Text = Path.GetFileName(audioPath);
        }
        isDirty = loadResult.ImportedFromNativeJson;
        ApplyFilter();
        if (loadedWave is null && !string.IsNullOrEmpty(audioPath))
            status.Text = audioLoadError is null
                ? "音声ファイルが見つかりません。音素データは保持されています。"
                : $"音声を読み込めませんでした。音素データは保持されています。{audioLoadError}";
        else if (loadResult.ImportedFromNativeJson)
            status.Text = $"本家JSONを読み込みました（{project.AudioSources.Count}音声 / {project.Phonemes.Count}音素）。元ファイルは変更しません。";
        else
            UpdateStatus();
        UpdateWindowTitle();
        if (audioPitchPreview.Visible)
            ShowActiveAudioPitchPreview();
    }

    private void ImportNativeProject()
    {
        using var dialog = new OpenFileDialog { Filter = "本家 音素DB JSON (*.json)|*.json" };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        OnsoProject imported;
        try
        {
            imported = NativeProjectImporter.Import(dialog.FileName);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or NotSupportedException or ArgumentException)
        {
            MessageBox.Show(this, $"本家JSONをインポートできませんでした。\n{ex.Message}", "インポートエラー", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        if (!ConfirmSaveChanges())
            return;

        CancelAudioFolderScan();
        StopPlayback();
        CancelAudioPitchPreview();
        project = imported;
        ConfigureAudioFolderWatchers();
        projectPath = null;
        editHistory.Clear();
        generatedClipCache.Clear();
        lastPreviewedAudioPath = null;
        candidateEntries = null;
        selectedPhonemeId = null;

        activeAudioPath = string.IsNullOrWhiteSpace(project.AudioFilePath) ? null : project.AudioFilePath;
        SetActiveLyricSequence(activeAudioPath);
        RefreshAudioSourceSelector(activeAudioPath);
        wave = null;
        string? audioLoadError = null;
        if (!string.IsNullOrWhiteSpace(activeAudioPath) && File.Exists(activeAudioPath))
        {
            try
            {
                wave = WaveFile.Load(activeAudioPath);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
            {
                audioLoadError = ex.Message;
            }
        }

        if (wave is null)
        {
            waveform.ClearWave();
            audioFileLabel.Text = string.IsNullOrWhiteSpace(activeAudioPath)
                ? "音声ファイル未設定"
                : $"音声を利用できません: {Path.GetFileName(activeAudioPath)}";
        }
        else
        {
            waveform.SetWave(wave);
            audioFileLabel.Text = Path.GetFileName(activeAudioPath);
        }

        isDirty = true;
        ApplyFilter();
        status.Text = audioLoadError is null
            ? $"本家JSONを読み込みました（{project.AudioSources.Count}音声 / {project.Phonemes.Count}音素）。元ファイルは変更していません。"
            : $"本家JSONを読み込みました。音声を読み込めません: {audioLoadError}";
        UpdateWindowTitle();
        if (audioPitchPreview.Visible)
            ShowActiveAudioPitchPreview();
    }

    private int FindNextUnassignedLyricPosition()
    {
        var sourcePath = lyricSequenceAudioPath ?? string.Empty;
        var matchingAssignments = project.LyricAssignments
            .Where(assignment => SameAudioPath(assignment.AudioSourcePath, sourcePath))
            .ToList();
        var assigned = matchingAssignments.Select(assignment => assignment.Position).ToHashSet();
        if (project.LyricAssignments.Count == 0)
        {
            foreach (var entry in project.Phonemes.Where(entry =>
                         entry.LyricPosition.HasValue
                         && (string.IsNullOrWhiteSpace(entry.SourceAudioPath)
                             || SameAudioPath(entry.SourceAudioPath, sourcePath)))
                    )
            {
                assigned.Add(entry.LyricPosition!.Value);
            }
        }

        for (var index = 0; index < lyricUnits.Count; index++)
        {
            if (!assigned.Contains(index))
                return index;
        }

        return lyricUnits.Count;
    }

    private void SetLyricInputText(string value)
    {
        hasPendingLyricEdit = false;
        suppressLyricInputChange = true;
        try
        {
            lyricInputBox.Text = value;
        }
        finally
        {
            suppressLyricInputChange = false;
        }
    }

    private void SetActiveLyricSequence(string? sourcePath)
    {
        lyricSequenceAudioPath = string.IsNullOrWhiteSpace(sourcePath) ? null : Path.GetFullPath(sourcePath);
        var source = lyricSequenceAudioPath is null
            ? null
            : project.AudioSources.FirstOrDefault(item => SameAudioPath(item.ResolvedPath, lyricSequenceAudioPath));
        var isPrimarySource = lyricSequenceAudioPath is null
            || (!string.IsNullOrWhiteSpace(project.AudioFilePath)
                && SameAudioPath(lyricSequenceAudioPath, project.AudioFilePath));
        activeLyrics = source is null || (isPrimarySource && string.IsNullOrEmpty(source.Lyrics))
            ? project.Lyrics
            : source.Lyrics;
        lyricUnits = JapaneseMoraParser.Parse(activeLyrics, appSettings.RegisterAllCharacters).ToList();
        lyricIndex = FindNextUnassignedLyricPosition();
        candidateEntries = null;
        SetLyricInputText(activeLyrics);
        UpdateLyricProgress();
    }

    private void SaveCurrentLyrics(string value)
    {
        activeLyrics = value;
        lyricUnits = JapaneseMoraParser.Parse(activeLyrics, appSettings.RegisterAllCharacters).ToList();
        var sequencePath = lyricSequenceAudioPath ?? string.Empty;
        var maxPosition = lyricUnits.Count;

        foreach (var entry in project.Phonemes.Where(entry =>
                     entry.LyricPosition.HasValue
                     && entry.LyricPosition.Value >= maxPosition
                     && (string.IsNullOrWhiteSpace(entry.SourceAudioPath)
                         || SameAudioPath(entry.SourceAudioPath, sequencePath))))
        {
            entry.LyricPosition = null;
        }

        var removedAssignments = project.LyricAssignments
            .Where(assignment => SameAudioPath(assignment.AudioSourcePath, sequencePath) && assignment.Position >= maxPosition)
            .ToList();
        project.LyricAssignments.RemoveAll(assignment =>
            SameAudioPath(assignment.AudioSourcePath, sequencePath) && assignment.Position >= maxPosition);
        foreach (var entryId in removedAssignments.Select(assignment => assignment.PhonemeEntryId).Distinct())
        {
            var entry = project.Phonemes.FirstOrDefault(item => item.Id == entryId);
            if (entry is not null)
                entry.LyricPosition = project.LyricAssignments
                    .FirstOrDefault(assignment => assignment.PhonemeEntryId == entryId)
                    ?.Position;
        }

        var source = lyricSequenceAudioPath is null
            ? null
            : project.AudioSources.FirstOrDefault(item => SameAudioPath(item.ResolvedPath, lyricSequenceAudioPath));
        if (source is not null)
            source.Lyrics = value;
        if (lyricSequenceAudioPath is null
            || (!string.IsNullOrWhiteSpace(project.AudioFilePath)
                && SameAudioPath(lyricSequenceAudioPath, project.AudioFilePath)))
            project.Lyrics = value;

        lyricIndex = FindNextUnassignedLyricPosition();
        candidateEntries = null;
        SetLyricInputText(activeLyrics);
        UpdateLyricProgress();
    }

    private static bool SameAudioPath(string? left, string? right) =>
        string.Equals(
            string.IsNullOrWhiteSpace(left) ? string.Empty : Path.GetFullPath(left),
            string.IsNullOrWhiteSpace(right) ? string.Empty : Path.GetFullPath(right),
            StringComparison.OrdinalIgnoreCase);

    private void MarkProjectDirty()
    {
        isDirty = true;
        UpdateWindowTitle();
        if (appSettings.AutoSaveProject && !string.IsNullOrWhiteSpace(projectPath))
            TrySaveProject(silent: true);
    }

    private void SaveProject() => TrySaveProject();

    private bool TrySaveProject(bool silent = false)
    {
        CommitPendingLyricEdit();
        var targetPath = projectPath;
        if (targetPath is null)
        {
            if (silent)
                return false;

            using var dialog = new SaveFileDialog
            {
                Filter = "OtoShelf キャラクタープロジェクト (*.json)|*.json",
                DefaultExt = "json",
                FileName = string.IsNullOrWhiteSpace(project.Name)
                    ? "キャラクター.json"
                    : SanitizeFileName(project.Name) + ".json"
            };
            if (dialog.ShowDialog(this) != DialogResult.OK)
                return false;
            targetPath = dialog.FileName;
        }

        try
        {
            var fullTargetPath = Path.GetFullPath(targetPath);
            if (!string.IsNullOrWhiteSpace(project.NativeSourceJsonPath)
                && string.Equals(
                    fullTargetPath,
                    Path.GetFullPath(project.NativeSourceJsonPath),
                    StringComparison.OrdinalIgnoreCase))
            {
                if (!silent)
                    MessageBox.Show(this, "インポート元の本家JSONは上書きできません。別の保存先を選択してください。", "上書き防止", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }

            project.Version = 2;
            if (string.IsNullOrWhiteSpace(project.Name))
                project.Name = Path.GetFileNameWithoutExtension(fullTargetPath);
            var json = JsonSerializer.Serialize(project, new JsonSerializerOptions { WriteIndented = true });
            ProjectFileStore.Save(fullTargetPath, json);
            projectPath = fullTargetPath;
            CleanupProjectStaleClipsSafely();
            isDirty = false;
            UpdateWindowTitle();
            status.Text = silent ? "自動保存しました" : "保存しました";
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            if (silent)
                status.Text = $"自動保存に失敗しました: {ex.Message}";
            else
                MessageBox.Show(this, $"プロジェクトを保存できませんでした。\n{ex.Message}", "保存エラー", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }

    private void ExportNativeProject()
    {
        CommitPendingLyricEdit();
        using var dialog = new SaveFileDialog
        {
            Filter = "本家 音素DB互換 JSON (*.json)|*.json",
            DefaultExt = "json",
            AddExtension = true,
            FileName = string.IsNullOrWhiteSpace(project.Name)
                ? "project_native.json"
                : SanitizeFileName(project.Name) + "_native.json"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        try
        {
            NativeProjectExporter.Export(project, dialog.FileName);
            status.Text = $"本家JSON形式で書き出しました: {dialog.FileName}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidOperationException)
        {
            MessageBox.Show(this, $"本家JSON形式で書き出せませんでした。\n{ex.Message}", "書き出しエラー", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OpenSettingsDialog()
    {
        CommitPendingLyricEdit();
        using var dialog = new SettingsDialog(appSettings);
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        appSettings = dialog.ResultSettings;
        AppSettingsStore.Save(appSettings);
        autoPlayTableBox.Checked = appSettings.AutoPlayOnTableSelect;
        generatedClipCache.Clear();
        lyricUnits = JapaneseMoraParser.Parse(activeLyrics, appSettings.RegisterAllCharacters).ToList();
        lyricIndex = FindNextUnassignedLyricPosition();
        UpdateLyricProgress();
        ApplyFilter(forcePopulateTable: activePageIndex == 1);
        status.Text = "設定を保存しました。";
    }

    private void OpenCharacterAnalyticsDialog()
    {
        CommitPendingLyricEdit();
        using var dialog = new CharacterAnalyticsDialog(project);
        dialog.ShowDialog(this);
    }

    private void PersistAudioListPlaybackSettings()
    {
        appSettings.AutoPlayAudioListOnSelect = audioListAutoPlayBox.Checked;
        appSettings.LoopAudioListPlayback = audioListLoopBox.Checked;
        appSettings.ContinuousAudioListPlayback = audioListContinuousBox.Checked;
        AppSettingsStore.Save(appSettings);
    }

    private void ShowShortcutsHelp()
    {
        const string helpText =
            "Audio Cut:\n" +
            "・ドラッグ: 範囲選択（端ドラッグで微調整、クリックで解除）\n" +
            "・右クリック / Space: 選択範囲の再生・停止\n" +
            "・Shift (入力欄外) / Ctrl+Enter: 選択範囲を音素登録\n" +
            "・音素バークリック: 選択 / ダブルクリック・右クリック: 試聴\n" +
            "・音素バー端ドラッグ: 開始・終了境界を再編集\n" +
            "・Ctrl+ホイール: 1段幅(秒数)変更\n\n" +
            "Audio List:\n" +
            "・Space: 選択音源を再生 / 停止（自動再生・ループ・連続再生対応）\n" +
            "・Enter: フォルダーから一覧へ移動 / 一覧から音素またはAudio Cutを開く\n" +
            "・Esc: 再生停止 / フォルダーツリーへ戻る\n" +
            "・検索: スペース(AND) / ||(OR) / -語句(除外)\n\n" +
            "ファイル / 編集:\n" +
            "・Ctrl+F: 歌唱音源を追加\n" +
            "・Ctrl+G: プロジェクト / 本家JSONを開く\n" +
            "・Ctrl+S: プロジェクト保存\n" +
            "・Ctrl+Z / Ctrl+Y: 元に戻す / やり直し";
        MessageBox.Show(this, helpText, "OtoShelf 操作ショートカット", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void ShowAboutDialog()
    {
        MessageBox.Show(
            this,
            "OtoShelf\n歌唱用音素の切り出し・検索・素材整理アプリケーション",
            "OtoShelf について",
            MessageBoxButtons.OK,
            MessageBoxIcon.Information);
    }

    private bool ConfirmSaveChanges()
    {
        CommitPendingLyricEdit();
        if (!isDirty)
            return true;

        var result = MessageBox.Show(this, "変更を保存しますか？", "未保存の変更", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);
        return result switch
        {
            DialogResult.Yes => TrySaveProject(),
            DialogResult.No => true,
            _ => false
        };
    }

    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (!ConfirmSaveChanges())
        {
            e.Cancel = true;
            return;
        }

        CancelAudioFolderScan();
        audioFolderChangeTimer.Stop();
        foreach (var watcher in audioFolderWatchers)
            watcher.Dispose();
        audioFolderWatchers.Clear();
        StopPlayback();
        CancelAudioPitchPreview();
        clipGenerationCancellation?.Cancel();
        clipGenerationCancellation?.Dispose();
        clipGenerationCancellation = null;
    }

    private void UpdateWindowTitle()
    {
        var projectName = !string.IsNullOrWhiteSpace(project.Name)
            ? project.Name
            : projectPath is not null
                ? Path.GetFileNameWithoutExtension(projectPath)
                : string.Empty;
        var dirtyMark = isDirty ? "*" : string.Empty;
        var audioPart = string.IsNullOrWhiteSpace(activeAudioPath)
            ? string.Empty
            : $" [{Path.GetFileName(activeAudioPath)}]";
        Text = string.IsNullOrWhiteSpace(projectName)
            ? $"OtoShelf{dirtyMark}{audioPart}"
            : $"OtoShelf - {projectName}{dirtyMark}{audioPart}";
    }

    private void UpdateStatus()
    {
        status.Text = wave is null
            ? "音声ファイルを読み込んでください"
            : $"選択範囲: {waveform.SelectionStart:0.000}s - {waveform.SelectionEnd:0.000}s / {wave.DurationSeconds:0.000}s";
        UpdateWindowTitle();
    }

    private void PlaySelection()
    {
        var sourcePath = activeAudioPath ?? project.AudioFilePath;
        if (sourcePath is null || !File.Exists(sourcePath) || waveform.SelectionEnd <= waveform.SelectionStart)
        {
            status.Text = "再生する音声ファイルまたは範囲を選択してください。";
            return;
        }

        try
        {
            StopPlayback();
            reader = AudioFileReaderFactory.Open(sourcePath);
            reader.CurrentTime = TimeSpan.FromSeconds(waveform.SelectionStart);
            stopAt = waveform.SelectionEnd;
            player = new WaveOutEvent();
            player.Init(reader);
            player.Play();
            playbackTimer.Start();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or COMException)
        {
            StopPlayback();
            MessageBox.Show(this, $"音声を再生できませんでした。\n{ex.Message}", "再生エラー", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void LoadAudioSource(string path)
    {
        var fullPath = Path.GetFullPath(path);
        if (wave is not null && string.Equals(fullPath, activeAudioPath, StringComparison.OrdinalIgnoreCase))
            return;

        var selectedListPaths = audioListView.SelectedItems.Cast<ListViewItem>()
            .Select(item => item.Tag as AudioSourceInfo)
            .Where(source => source is not null)
            .Select(source => source!.ResolvedPath)
            .ToArray();
        if (!selectedListPaths.Any(selectedPath => SameAudioPath(selectedPath, fullPath)))
            selectedListPaths = [fullPath];

        CancelAudioPitchPreview();
        StopPlayback();
        lastPreviewedAudioPath = null;
        activeAudioPath = fullPath;
        SetActiveLyricSequence(fullPath);
        SelectAudioSourceControls(fullPath, selectedListPaths);
        candidateEntries = null;
        if (!File.Exists(fullPath))
        {
            wave = null;
            waveform.ClearWave();
            audioFileLabel.Text = $"音声ファイルが見つかりません: {Path.GetFileName(fullPath)}";
            ApplyFilter();
            status.Text = "音声ファイルが見つかりません。音素情報は保持されています。";
            return;
        }

        try
        {
            wave = WaveFile.Load(fullPath);
            var source = project.AudioSources.FirstOrDefault(item => SameAudioPath(item.ResolvedPath, fullPath));
            if (source is not null)
            {
                var metadataChanged = source.DurationSeconds != wave.DurationSeconds
                    || source.SampleRate != wave.SampleRate
                    || source.BitsPerSample != wave.BitsPerSample
                    || source.Channels != wave.Channels
                    || source.IsSupported != true
                    || source.StatusMessage != "利用可能";
                source.DurationSeconds = wave.DurationSeconds;
                source.SampleRate = wave.SampleRate;
                source.BitsPerSample = wave.BitsPerSample;
                source.Channels = wave.Channels;
                source.IsSupported = true;
                source.StatusMessage = "利用可能";
                isDirty |= metadataChanged;
                UpdateAudioSourceListMetadata(source);
            }
            waveform.SetWave(wave);
            audioFileLabel.Text = Path.GetFileName(fullPath);
            ApplyFilter();
            UpdateStatus();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            wave = null;
            waveform.ClearWave();
            audioFileLabel.Text = $"音声を読み込めません: {Path.GetFileName(fullPath)}";
            ApplyFilter();
            status.Text = $"音声を読み込めませんでした。音素情報は保持されています。{ex.Message}";
        }
    }

    private void ExportSelectedRange()
    {
        var entry = SelectedEntry;
        var sourcePath = entry?.SourceAudioPath;
        if (string.IsNullOrWhiteSpace(sourcePath))
            sourcePath = activeAudioPath ?? project.AudioFilePath;
        var start = entry?.StartSeconds ?? waveform.SelectionStart;
        var end = entry?.EndSeconds ?? waveform.SelectionEnd;
        if (string.IsNullOrWhiteSpace(sourcePath) || end <= start)
        {
            MessageBox.Show(this, "書き出す音声ファイルと範囲を選択してください。", "範囲未選択", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var baseName = SanitizeFileName(entry?.Pronunciation ?? Path.GetFileNameWithoutExtension(sourcePath));
        using var dialog = new SaveFileDialog
        {
            Filter = "WAVファイル (*.wav)|*.wav",
            DefaultExt = "wav",
            AddExtension = true,
            FileName = baseName + ".wav"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        try
        {
            AudioRangeExporter.ExportPcm16(sourcePath, dialog.FileName, start, end);
            if (entry is not null)
            {
                entry.ExportedAudioPath = Path.GetFullPath(dialog.FileName);
                isDirty = true;
            }
            status.Text = $"WAVを書き出しました。REAPER等へ読み込めます: {dialog.FileName}";
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or ArgumentException or InvalidOperationException or COMException)
        {
            MessageBox.Show(this, $"WAVを書き出せませんでした。\n{ex.Message}", "書き出しエラー", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static string SanitizeFileName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars().ToHashSet();
        var sanitized = string.Concat(value.Select(character => invalid.Contains(character) ? '_' : character)).Trim();
        return string.IsNullOrWhiteSpace(sanitized) ? "phoneme" : sanitized;
    }

    private void PlaySelectedAudioListSource(AudioSourceInfo? explicitSource = null, double startSeconds = 0.0)
    {
        var source = explicitSource
            ?? (audioListView.SelectedItems.Count > 0 ? audioListView.SelectedItems[0].Tag as AudioSourceInfo : null)
            ?? selectedLibrarySource;
        var sourcePath = source is null
            ? null
            : string.IsNullOrWhiteSpace(source.ResolvedPath) ? source.OriginalPath : source.ResolvedPath;
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
        {
            status.Text = "再生できる音源を選択してください。";
            return;
        }

        try
        {
            StopPlayback();
            reader = AudioFileReaderFactory.Open(sourcePath);
            var duration = Math.Max(0.01, reader.TotalTime.TotalSeconds);
            var clampedStart = Math.Clamp(startSeconds, 0.0, Math.Max(0.0, duration - 0.02));
            if (clampedStart > 0)
                reader.CurrentTime = TimeSpan.FromSeconds(clampedStart);
            stopAt = duration;
            activeAudioListPlaybackPath = sourcePath;
            player = new WaveOutEvent();
            player.Init(reader);
            player.Play();
            if (audioListPlayButton is not null)
                audioListPlayButton.Text = "■ 停止";
            if (SameAudioPath(sourcePath, activeAudioPath) || SameAudioPath(sourcePath, selectedLibrarySource?.ResolvedPath))
                audioPitchPreview.SetPlaybackPosition(clampedStart);
            playbackTimer.Start();
            status.Text = $"再生中: {Path.GetFileName(sourcePath)}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or COMException)
        {
            StopPlayback();
            MessageBox.Show(this, $"音声を再生できませんでした。\n{ex.Message}", "再生エラー", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void SeekAudioListPlayback(double targetSeconds)
    {
        var source = selectedLibrarySource
            ?? (audioListView.SelectedItems.Count > 0 ? audioListView.SelectedItems[0].Tag as AudioSourceInfo : null);
        var sourcePath = source is null
            ? activeAudioPath
            : string.IsNullOrWhiteSpace(source.ResolvedPath) ? source.OriginalPath : source.ResolvedPath;
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
            return;

        if (activeAudioListPlaybackPath is not null
            && reader is not null
            && player is not null
            && SameAudioPath(activeAudioListPlaybackPath, sourcePath))
        {
            var clamped = Math.Clamp(targetSeconds, 0.0, Math.Max(0.0, reader.TotalTime.TotalSeconds - 0.02));
            reader.CurrentTime = TimeSpan.FromSeconds(clamped);
            audioPitchPreview.SetPlaybackPosition(clamped);
            return;
        }

        PlaySelectedAudioListSource(source, targetSeconds);
    }

    private void CleanupOldClipSafely(string? clipPath, string outputRoot)
    {
        if (string.IsNullOrWhiteSpace(clipPath))
            return;

        try
        {
            var protectedPaths = project.Phonemes
                .Select(entry => entry.ExportedAudioPath)
                .Concat(project.AudioSources.SelectMany(s => new[] { s.ResolvedPath, s.OriginalPath }));
            PhonemeClipGenerator.DeleteClipIfManaged(clipPath, outputRoot, protectedPaths);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            status.Text = $"古い切り出しWAVの削除をスキップしました: {ex.Message}";
        }
    }

    private void CleanupProjectStaleClipsSafely()
    {
        if (!appSettings.OrganizeClipsByProject)
            return;

        try
        {
            PhonemeClipGenerator.CleanupStaleProjectClips(
                appSettings.ResolveWaveOutputDirectory(),
                GetActiveProjectFolderName(),
                project.Phonemes,
                project.AudioSources.SelectMany(s => new[] { s.ResolvedPath, s.OriginalPath }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            status.Text = $"切り出しWAVキャッシュの整理をスキップしました: {ex.Message}";
        }
    }

    private void CleanupClipCacheNow()
    {
        if (!appSettings.OrganizeClipsByProject)
        {
            status.Text = "他プロジェクトとの混在を防ぐため、「プロジェクトごとにフォルダーを分ける」が有効な場合のみ自動一括整理を実行します。";
            return;
        }

        try
        {
            var removed = PhonemeClipGenerator.CleanupStaleProjectClips(
                appSettings.ResolveWaveOutputDirectory(),
                GetActiveProjectFolderName(),
                project.Phonemes,
                project.AudioSources.SelectMany(s => new[] { s.ResolvedPath, s.OriginalPath }));
            generatedClipCache.Clear();
            status.Text = $"不要な切り出しWAVキャッシュを {removed} 件削除しました。";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            MessageBox.Show(this, $"切り出しWAVキャッシュの整理に失敗しました。\n{ex.Message}", "整理エラー", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void AdvanceAudioListPlayback(bool wrapAround)
    {
        if (audioListView.Items.Count == 0)
        {
            StopPlayback();
            return;
        }

        var currentIndex = -1;
        if (audioListView.SelectedItems.Count > 0)
            currentIndex = audioListView.SelectedItems[0].Index;
        else if (!string.IsNullOrWhiteSpace(activeAudioListPlaybackPath))
        {
            for (var i = 0; i < audioListView.Items.Count; i++)
            {
                if (audioListView.Items[i].Tag is AudioSourceInfo candidate
                    && SameAudioPath(candidate.ResolvedPath, activeAudioListPlaybackPath))
                {
                    currentIndex = i;
                    break;
                }
            }
        }

        var total = audioListView.Items.Count;
        var limit = wrapAround ? total : Math.Max(0, total - 1 - currentIndex);
        for (var offset = 1; offset <= limit; offset++)
        {
            var nextIndex = (currentIndex + offset + total) % total;
            if (audioListView.Items[nextIndex].Tag is AudioSourceInfo nextSource
                && !string.IsNullOrWhiteSpace(nextSource.ResolvedPath)
                && File.Exists(nextSource.ResolvedPath))
            {
                SelectAudioListPaths([nextSource.ResolvedPath]);
                selectedLibrarySource = nextSource;
                DisplayAudioSourceProperties(nextSource);
                PlaySelectedAudioListSource(nextSource);
                if (!appSettings.CollapseAudioPreviewPane && activePageIndex == 2)
                    ShowAudioPitchPreview(nextSource);
                return;
            }
        }

        StopPlayback();
    }

    private void StopPlayback()
    {
        playbackTimer.Stop();
        stopAt = double.NaN;
        activeAudioListPlaybackPath = null;
        if (audioListPlayButton is not null)
            audioListPlayButton.Text = "▶ 再生";
        waveform.SetPlaybackPosition(null);
        audioPitchPreview.SetPlaybackPosition(null);
        player?.Stop();
        player?.Dispose();
        player = null;
        reader?.Dispose();
        reader = null;
    }

    private void CheckPlayback()
    {
        if (reader is null)
            return;

        var currentSeconds = reader.CurrentTime.TotalSeconds;
        var reachedEnd = currentSeconds >= stopAt
            || (reader.Length > 0 && reader.Position >= reader.Length)
            || (activeAudioListPlaybackPath is not null
                && player?.PlaybackState == PlaybackState.Stopped
                && currentSeconds > 0);
        if (reachedEnd)
        {
            if (activeAudioListPlaybackPath is not null)
            {
                if (audioListContinuousBox.Checked)
                {
                    AdvanceAudioListPlayback(wrapAround: audioListLoopBox.Checked);
                    return;
                }

                if (audioListLoopBox.Checked)
                {
                    reader.Position = 0;
                    audioPitchPreview.SetPlaybackPosition(0);
                    if (player?.PlaybackState != PlaybackState.Playing)
                        player?.Play();
                    return;
                }
            }

            StopPlayback();
        }
        else
        {
            if (activeAudioListPlaybackPath is null || SameAudioPath(activeAudioListPlaybackPath, activeAudioPath))
                waveform.SetPlaybackPosition(currentSeconds);
            if (activeAudioListPlaybackPath is not null
                && (SameAudioPath(activeAudioListPlaybackPath, activeAudioPath)
                    || SameAudioPath(activeAudioListPlaybackPath, selectedLibrarySource?.ResolvedPath)))
            {
                audioPitchPreview.SetPlaybackPosition(currentSeconds);
            }
        }
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        var textInputFocused = IsTextInputFocused();
        if (e.KeyCode == Keys.ShiftKey)
        {
            if (!textInputFocused && !e.Control && !e.Alt)
                pendingShiftRegister = true;
            return;
        }

        pendingShiftRegister = false;
        if (e.Control && e.KeyCode == Keys.F)
            OpenWave();
        else if (e.Control && e.KeyCode == Keys.S)
            SaveProject();
        else if (e.Control && e.KeyCode == Keys.G)
            OpenProject();
        else if (e.Control && e.KeyCode == Keys.Z && !textInputFocused)
            Undo();
        else if (e.Control && e.KeyCode == Keys.Y && !textInputFocused)
            Redo();
        else if (e.Control && e.KeyCode == Keys.Enter)
            AddPhoneme();
        else if (e.KeyCode == Keys.Space && !textInputFocused)
        {
            e.Handled = true;
            if (player is not null)
                StopPlayback();
            else if (activePageIndex == 2)
                PlaySelectedAudioListSource();
            else
                PlaySelection();
        }
        else if (e.KeyCode == Keys.Escape)
            StopPlayback();
    }

    private void OnKeyUp(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode != Keys.ShiftKey || !pendingShiftRegister)
            return;

        pendingShiftRegister = false;
        if (IsTextInputFocused() || activePageIndex != 0 || wave is null)
            return;
        if (waveform.SelectionEnd > waveform.SelectionStart && Control.MouseButtons == MouseButtons.None)
            AddPhoneme();
    }

    private bool IsTextInputFocused() =>
        lyricInputBox.Focused || labelBox.Focused || prevBox.Focused || nextBox.Focused || pitchBox.Focused
        || cueBox.Focused || memoBox.Focused || useCountBox.Focused || searchBox.Focused
        || fileNameSearch.Focused || vowelSearch.Focused || consonantSearch.Focused
        || prevVowelSearch.Focused || nextConsonantSearch.Focused
        || audioLibrarySearch.Focused || audioSourceTags.Focused || audioSourceMemo.Focused || kindBox.Focused;
}










