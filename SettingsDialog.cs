using OtoShelf.Models;

namespace OtoShelf;

public sealed class SettingsDialog : Form
{
    private readonly CheckBox autoSaveBox = new() { Text = "プロジェクトを自動的に保存する", AutoSize = true };
    private readonly CheckBox showLauncherOnStartupBox = new() { Text = "起動時にプロジェクト選択メニューを表示する", AutoSize = true };
    private readonly CheckBox allCharsBox = new() { Text = "すべての文字を登録する（記号や漢字など）", AutoSize = true };
    private readonly CheckBox gridFirstOpenBox = new() { Text = "タブ切り替え時に表を生成した状態にする", AutoSize = true };
    private readonly CheckBox singleConsonantBox = new() { Text = "子音を1種類だけ表示する", AutoSize = true };
    private readonly CheckBox writeAllDataBox = new() { Text = "検索欄が空白時に全てのデータを表示する", AutoSize = true };
    private readonly CheckBox autoGenerateWavBox = new() { Text = "音素選択時に切り出しWAVを自動生成する", AutoSize = true };
    private readonly CheckBox organizeByProjectBox = new() { Text = "プロジェクトごとにフォルダーを分ける", AutoSize = true };
    private readonly CheckBox autoPlayTableBox = new() { Text = "Lyric Table 行選択時に自動試聴する", AutoSize = true };
    private readonly TextBox outputPathBox = new() { Dock = DockStyle.Fill };
    private readonly NumericUpDown marginMsBox = new() { Minimum = 0, Maximum = 1000, Increment = 10, Width = 80 };
    private readonly NumericUpDown fadeMsBox = new() { Minimum = AppSettings.MinClipFadeMilliseconds, Maximum = AppSettings.MaxClipFadeMilliseconds, Increment = 1, Width = 80 };
    private readonly CheckBox snapZeroCrossingBox = new() { Text = "切り出し境界をゼロクロスへ寄せる", AutoSize = true };
    private readonly ComboBox outputBitsBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160 };
    private readonly NumericUpDown uiFontSizeBox = new() { Minimum = 9, Maximum = 14, Increment = 0.5m, DecimalPlaces = 1, Width = 80 };
    private readonly ComboBox uiThemeBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180 };

    public SettingsDialog(AppSettings current)
    {
        ArgumentNullException.ThrowIfNull(current);
        ResultSettings = current.Clone();

        Text = "設定";
        UiControlHelpers.ApplyAppIcon(this);
        Width = ComputeDialogWidth(
            UiTheme.BaseFontSize,
            Screen.PrimaryScreen?.WorkingArea.Width ?? 1280);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = UiTheme.AppBackground;
        ForeColor = UiTheme.TextPrimary;
        Font = UiTheme.CreateFont();

        // グループ領域はスクロールパネルへ入れ、ボタン行はその外（下端）に固定する。
        // 高さは内容に合わせて決め、上限を超える分はグループ領域だけがスクロールする。
        var scrollPanel = new Panel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            BackColor = UiTheme.AppBackground
        };
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 4,
            Padding = new Padding(12, 12, 12, 4),
            BackColor = UiTheme.AppBackground
        };
        for (var row = 0; row < layout.RowCount; row++)
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        layout.Controls.Add(CreateGroup("全般 / 音素登録", autoSaveBox, showLauncherOnStartupBox, allCharsBox), 0, 0);
        layout.Controls.Add(CreateGroup("表 / 検索", gridFirstOpenBox, singleConsonantBox, writeAllDataBox, autoPlayTableBox), 0, 1);
        layout.Controls.Add(CreateDisplayGroup(), 0, 2);

        var outputGroup = new GroupBox
        {
            Text = "音声出力 / D&&D",
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ForeColor = UiTheme.TextPrimary,
            Padding = new Padding(10)
        };
        var outputLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 7,
            AutoSize = true
        };
        outputLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        outputLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        outputLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        for (var row = 0; row < outputLayout.RowCount; row++)
            outputLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        autoGenerateWavBox.Anchor = AnchorStyles.Left;
        outputLayout.Controls.Add(autoGenerateWavBox, 0, 0);
        outputLayout.SetColumnSpan(autoGenerateWavBox, 3);
        organizeByProjectBox.Anchor = AnchorStyles.Left;
        outputLayout.Controls.Add(organizeByProjectBox, 0, 1);
        outputLayout.SetColumnSpan(organizeByProjectBox, 3);

        outputLayout.Controls.Add(CreateRowLabel("wavファイルの出力パス"), 0, 2);
        UiControlHelpers.StyleInput(outputPathBox);
        outputLayout.Controls.Add(outputPathBox, 1, 2);
        var browseButton = CreateStyledButton("参照");
        browseButton.Anchor = AnchorStyles.Left;
        browseButton.Click += (_, _) => BrowseOutputDirectory();
        outputLayout.Controls.Add(browseButton, 2, 2);

        outputLayout.Controls.Add(CreateRowLabel("前後マージン (ms)"), 0, 3);
        UiControlHelpers.StyleInput(marginMsBox);
        marginMsBox.Anchor = AnchorStyles.Left;
        outputLayout.Controls.Add(marginMsBox, 1, 3);

        outputLayout.Controls.Add(CreateRowLabel("両端フェード (ms)"), 0, 4);
        UiControlHelpers.StyleInput(fadeMsBox);
        fadeMsBox.Anchor = AnchorStyles.Left;
        fadeMsBox.AccessibleName = "切り出しWAVの両端フェード長";
        outputLayout.Controls.Add(fadeMsBox, 1, 4);

        snapZeroCrossingBox.ForeColor = UiTheme.TextPrimary;
        snapZeroCrossingBox.Anchor = AnchorStyles.Left;
        outputLayout.Controls.Add(snapZeroCrossingBox, 0, 5);
        outputLayout.SetColumnSpan(snapZeroCrossingBox, 3);

        outputLayout.Controls.Add(CreateRowLabel("出力形式"), 0, 6);
        outputBitsBox.Items.AddRange([
            new OutputBitsChoice(16, "16bit PCM"),
            new OutputBitsChoice(24, "24bit PCM"),
            new OutputBitsChoice(32, "32bit float")
        ]);
        UiControlHelpers.StyleInput(outputBitsBox);
        outputBitsBox.Anchor = AnchorStyles.Left;
        outputBitsBox.AccessibleName = "切り出しWAVの出力形式";
        outputLayout.Controls.Add(outputBitsBox, 1, 6);

        outputGroup.Controls.Add(outputLayout);
        layout.Controls.Add(outputGroup, 0, 3);
        scrollPanel.Controls.Add(layout);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(12, 8, 12, 12),
            BackColor = UiTheme.AppBackground
        };
        var cancelButton = CreateStyledButton("キャンセル");
        cancelButton.DialogResult = DialogResult.Cancel;
        var saveButton = CreateStyledButton("保存", primary: true);
        saveButton.Click += (_, _) =>
        {
            if (!ValidateWaveOutputPath(outputPathBox.Text))
            {
                MessageBox.Show(this, "切り出しWAVの出力先パスが正しくありません。有効なフォルダーパスを指定してください。", "入力エラー", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                outputPathBox.Focus();
                return;
            }
            ApplyFromControls();
            DialogResult = DialogResult.OK;
            Close();
        };
        var resetButton = CreateStyledButton("初期化");
        resetButton.Click += (_, _) => LoadFromSettings(new AppSettings());
        buttons.Controls.Add(cancelButton);
        buttons.Controls.Add(saveButton);
        buttons.Controls.Add(resetButton);

        Controls.Add(scrollPanel);
        Controls.Add(buttons);
        AcceptButton = saveButton;
        CancelButton = cancelButton;
        LoadFromSettings(ResultSettings);
        AdjustHeightToContent(layout, buttons);
    }

    /// <summary>
    /// 内容の高さに合わせてダイアログのクライアント高さを決める。
    /// 内容とボタン行の合計が上限を超える場合は上限で止め、超過分はグループ領域のスクロールで見る。
    /// </summary>
    internal static int ComputeClientHeight(int contentHeight, int buttonRowHeight, int maxClientHeight) =>
        Math.Min(contentHeight + buttonRowHeight, maxClientHeight);

    internal const int BaseDialogWidth = 540;
    internal const int MinDialogWidth = 320;
    internal const int WorkingAreaWidthMargin = 40;

    /// <summary>
    /// ダイアログ幅を決める。基準幅540（フォント9pt時）をフォント倍率で拡大し、
    /// 作業領域幅から余白40を引いた値を上限、320を下限として寄せる。
    /// </summary>
    internal static int ComputeDialogWidth(double fontSize, int workingAreaWidth)
    {
        var scaled = UiTheme.ScaleDimension(BaseDialogWidth, fontSize);
        var maxWidth = Math.Max(MinDialogWidth, workingAreaWidth - WorkingAreaWidthMargin);
        return Math.Clamp(scaled, MinDialogWidth, maxWidth);
    }

    private GroupBox CreateDisplayGroup()
    {
        var group = new GroupBox
        {
            Text = "表示",
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ForeColor = UiTheme.TextPrimary,
            Padding = new Padding(10)
        };
        var displayLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 2,
            AutoSize = true
        };
        displayLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        displayLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        displayLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        displayLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        displayLayout.Controls.Add(CreateRowLabel("UIフォントサイズ"), 0, 0);
        UiControlHelpers.StyleInput(uiFontSizeBox);
        uiFontSizeBox.Anchor = AnchorStyles.Left;
        uiFontSizeBox.AccessibleName = "UIフォントサイズ";
        displayLayout.Controls.Add(uiFontSizeBox, 1, 0);

        displayLayout.Controls.Add(CreateRowLabel("カラーテーマ"), 0, 1);
        uiThemeBox.Items.AddRange([
            new ThemeChoice(UiTheme.DarkThemeId, "ダーク（標準）"),
            new ThemeChoice(UiTheme.LightOrangeThemeId, "ホワイト / オレンジ")
        ]);
        UiControlHelpers.StyleInput(uiThemeBox);
        uiThemeBox.Anchor = AnchorStyles.Left;
        uiThemeBox.AccessibleName = "カラーテーマ";
        displayLayout.Controls.Add(uiThemeBox, 1, 1);
        group.Controls.Add(displayLayout);
        return group;
    }

    /// <summary>行ラベルを作る。Anchor=Left によりセル内で垂直中央に置かれ、入力欄と位置が揃う。</summary>
    private static Label CreateRowLabel(string text) => new()
    {
        Text = text,
        AutoSize = true,
        ForeColor = UiTheme.TextMuted,
        Anchor = AnchorStyles.Left,
        Padding = new Padding(0, 0, 8, 0)
    };

    private void AdjustHeightToContent(Control content, Control buttonRow)
    {
        var contentHeight = content.GetPreferredSize(new Size(ClientSize.Width, 0)).Height;
        var buttonRowHeight = buttonRow.GetPreferredSize(new Size(ClientSize.Width, 0)).Height;
        var chromeHeight = Height - ClientSize.Height;
        var workingArea = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 800);
        // 作業領域に収まるよう上下に余白を残し、ボタン行だけは下回らない上限にする。
        var maxClientHeight = Math.Max(buttonRowHeight, workingArea.Height - chromeHeight - 40);
        ClientSize = new Size(ClientSize.Width, ComputeClientHeight(contentHeight, buttonRowHeight, maxClientHeight));
    }

    public AppSettings ResultSettings { get; private set; }

    protected override void Dispose(bool disposing)
    {
        var formFont = disposing ? Font : null;
        base.Dispose(disposing);
        formFont?.Dispose();
    }

    private void LoadFromSettings(AppSettings settings)
    {
        autoSaveBox.Checked = settings.AutoSaveProject;
        showLauncherOnStartupBox.Checked = settings.ShowProjectLauncherOnStartup;
        allCharsBox.Checked = settings.RegisterAllCharacters;
        gridFirstOpenBox.Checked = settings.GenerateTableOnTabSwitch;
        singleConsonantBox.Checked = settings.ShowSingleConsonant;
        writeAllDataBox.Checked = settings.ShowAllRowsWhenSearchEmpty;
        autoGenerateWavBox.Checked = settings.AutoGeneratePhonemeWav;
        organizeByProjectBox.Checked = settings.OrganizeClipsByProject;
        autoPlayTableBox.Checked = settings.AutoPlayOnTableSelect;
        outputPathBox.Text = settings.WaveOutputPath;
        marginMsBox.Value = Math.Clamp(settings.ClipMarginMilliseconds, (int)marginMsBox.Minimum, (int)marginMsBox.Maximum);
        fadeMsBox.Value = Math.Clamp(settings.ClipFadeMilliseconds, (int)fadeMsBox.Minimum, (int)fadeMsBox.Maximum);
        snapZeroCrossingBox.Checked = settings.ClipSnapToZeroCrossing;
        outputBitsBox.SelectedIndex = settings.ClipOutputBits switch { 24 => 1, 32 => 2, _ => 0 };
        uiFontSizeBox.Value = (decimal)Math.Clamp(settings.UiFontSize, (double)uiFontSizeBox.Minimum, (double)uiFontSizeBox.Maximum);
        uiThemeBox.SelectedIndex = UiTheme.ParseMode(settings.UiThemeMode) == AppThemeMode.LightOrange ? 1 : 0;
    }

    private void ApplyFromControls()
    {
        ResultSettings.AutoSaveProject = autoSaveBox.Checked;
        ResultSettings.ShowProjectLauncherOnStartup = showLauncherOnStartupBox.Checked;
        ResultSettings.RegisterAllCharacters = allCharsBox.Checked;
        ResultSettings.GenerateTableOnTabSwitch = gridFirstOpenBox.Checked;
        ResultSettings.ShowSingleConsonant = singleConsonantBox.Checked;
        ResultSettings.ShowAllRowsWhenSearchEmpty = writeAllDataBox.Checked;
        ResultSettings.AutoGeneratePhonemeWav = autoGenerateWavBox.Checked;
        ResultSettings.OrganizeClipsByProject = organizeByProjectBox.Checked;
        ResultSettings.AutoPlayOnTableSelect = autoPlayTableBox.Checked;
        ResultSettings.WaveOutputPath = string.IsNullOrWhiteSpace(outputPathBox.Text) ? AppSettings.DefaultWaveOutputPath : outputPathBox.Text.Trim();
        ResultSettings.ClipMarginMilliseconds = decimal.ToInt32(marginMsBox.Value);
        ResultSettings.ClipFadeMilliseconds = decimal.ToInt32(fadeMsBox.Value);
        ResultSettings.ClipSnapToZeroCrossing = snapZeroCrossingBox.Checked;
        ResultSettings.ClipOutputBits = outputBitsBox.SelectedItem is OutputBitsChoice choice ? choice.Bits : AppSettings.DefaultClipOutputBits;
        ResultSettings.UiFontSize = (double)uiFontSizeBox.Value;
        ResultSettings.UiThemeMode = uiThemeBox.SelectedItem is ThemeChoice themeChoice ? themeChoice.Id : UiTheme.DarkThemeId;
        ResultSettings.Normalize();
    }

    private static bool ValidateWaveOutputPath(string? rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
            return true;

        try
        {
            var trimmed = rawPath.Trim();
            var fullPath = Path.IsPathFullyQualified(trimmed)
                ? Path.GetFullPath(trimmed)
                : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, trimmed));
            return !File.Exists(fullPath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private void BrowseOutputDirectory()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "切り出しWAVの出力先フォルダーを選択してください",
            InitialDirectory = UiControlHelpers.GetDialogInitialDirectory(ResultSettings, DialogDirectoryKind.Export) ?? string.Empty
        };
        var resolved = ResultSettings.ResolveWaveOutputDirectory();
        if (Directory.Exists(resolved))
            dialog.SelectedPath = resolved;
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            // ResultSettings は OK 時に MainForm 側で保存されるため、ここでは記憶だけ更新する。
            UiControlHelpers.RememberDialogDirectory(ResultSettings, DialogDirectoryKind.Export, dialog.SelectedPath);
            outputPathBox.Text = dialog.SelectedPath;
        }
    }

    private static GroupBox CreateGroup(string title, params Control[] items)
    {
        var group = new GroupBox
        {
            Text = title,
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ForeColor = UiTheme.TextPrimary,
            Padding = new Padding(10, 6, 10, 8)
        };
        var panel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true
        };
        foreach (var item in items)
        {
            item.ForeColor = UiTheme.TextPrimary;
            panel.Controls.Add(item);
        }
        group.Controls.Add(panel);
        return group;
    }

    private sealed record OutputBitsChoice(int Bits, string Label)
    {
        public override string ToString() => Label;
    }

    private sealed record ThemeChoice(string Id, string Label)
    {
        public override string ToString() => Label;
    }

    private static Button CreateStyledButton(string text, bool primary = false)
    {
        var button = new Button
        {
            Text = text,
            AutoSize = true,
            FlatStyle = FlatStyle.Flat,
            ForeColor = UiTheme.TextPrimary,
            BackColor = primary ? UiTheme.PrimaryButtonBackground : UiTheme.ButtonBackground,
            Padding = new Padding(8, 2, 8, 2),
            Cursor = Cursors.Hand
        };
        button.FlatAppearance.MouseOverBackColor = primary ? UiTheme.PrimaryButtonHover : UiTheme.ButtonHover;
        UiControlHelpers.AttachButtonFocusBorder(
            button,
            primary ? UiTheme.PrimaryButtonBorder : UiTheme.ButtonBorder);
        return button;
    }
}
