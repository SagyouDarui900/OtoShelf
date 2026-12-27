using OtoShelf.Audio;

namespace OtoShelf;

/// <summary>
/// 歌詞中の英単語の読み（カタカナ変換）を一覧表示し、単語ごとの上書きを編集するダイアログ。
/// 上書きを空欄にすると、内蔵辞書または規則変換の読みに戻る。
/// </summary>
public sealed class EnglishReadingDialog : Form
{
    private readonly DataGridView grid = new()
    {
        Dock = DockStyle.Fill,
        AllowUserToAddRows = false,
        AllowUserToDeleteRows = false,
        RowHeadersVisible = false,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
        SelectionMode = DataGridViewSelectionMode.CellSelect,
        BackgroundColor = UiTheme.InputBackground,
        BorderStyle = BorderStyle.FixedSingle
    };

    private readonly IReadOnlyDictionary<string, string> currentOverrides;

    public EnglishReadingDialog(IReadOnlyList<string> words, IReadOnlyDictionary<string, string> currentOverrides)
    {
        ArgumentNullException.ThrowIfNull(words);
        ArgumentNullException.ThrowIfNull(currentOverrides);
        this.currentOverrides = EnglishKanaConverter.NormalizeOverrides(currentOverrides);

        Text = "英語の読み";
        UiControlHelpers.ApplyAppIcon(this);
        Width = 560;
        Height = 480;
        MinimumSize = new Size(440, 320);
        StartPosition = FormStartPosition.CenterParent;
        BackColor = UiTheme.AppBackground;
        ForeColor = UiTheme.TextPrimary;
        Font = UiTheme.CreateFont();

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(12),
            BackColor = UiTheme.AppBackground
        };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var note = new Label
        {
            Text = "英単語はカタカナ読みへ変換してモーラへ割り当てます。読みを直したい単語は「上書き」へカタカナで入力してください。空欄にすると内蔵辞書または規則変換の読みに戻ります。",
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            Padding = new Padding(0, 0, 0, 8)
        };
        layout.Controls.Add(note, 0, 0);

        grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "Word",
            HeaderText = "英単語",
            ReadOnly = true,
            FillWeight = 30
        });
        grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "Reading",
            HeaderText = "現在の読み",
            ReadOnly = true,
            FillWeight = 30
        });
        grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "Override",
            HeaderText = "上書き（空欄で既定）",
            FillWeight = 40
        });
        grid.AccessibleName = "英単語の読み一覧";
        foreach (var word in words)
        {
            var overrideReading = this.currentOverrides.TryGetValue(word, out var value) ? value : string.Empty;
            grid.Rows.Add(word, EnglishKanaConverter.Convert(word, this.currentOverrides), overrideReading);
        }
        grid.CellEndEdit += OnCellEndEdit;
        layout.Controls.Add(grid, 0, 1);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Padding = new Padding(0, 8, 0, 0)
        };
        var cancelButton = CreateStyledButton("キャンセル");
        cancelButton.DialogResult = DialogResult.Cancel;
        var okButton = CreateStyledButton("OK", primary: true);
        okButton.Click += (_, _) =>
        {
            grid.EndEdit();
            ResultOverrides = CollectOverrides();
            DialogResult = DialogResult.OK;
            Close();
        };
        buttons.Controls.Add(cancelButton);
        buttons.Controls.Add(okButton);
        layout.Controls.Add(buttons, 0, 2);

        Controls.Add(layout);
        AcceptButton = okButton;
        CancelButton = cancelButton;
        ResultOverrides = new Dictionary<string, string>(this.currentOverrides, StringComparer.Ordinal);
    }

    /// <summary>OK時の上書き辞書（小文字化した単語→カタカナ読み）。</summary>
    public Dictionary<string, string> ResultOverrides { get; private set; }

    protected override void Dispose(bool disposing)
    {
        var formFont = disposing ? Font : null;
        base.Dispose(disposing);
        formFont?.Dispose();
    }

    private void OnCellEndEdit(object? sender, DataGridViewCellEventArgs e)
    {
        if (e.RowIndex < 0 || grid.Columns[e.ColumnIndex].Name != "Override")
            return;

        var row = grid.Rows[e.RowIndex];
        var word = row.Cells["Word"].Value as string ?? string.Empty;
        var edited = EnglishKanaConverter.SanitizeReading(row.Cells["Override"].Value as string);
        row.Cells["Override"].Value = edited;
        var preview = edited.Length > 0
            ? edited
            : EnglishKanaConverter.Convert(word);
        row.Cells["Reading"].Value = preview;
    }

    private Dictionary<string, string> CollectOverrides()
    {
        var result = new Dictionary<string, string>(currentOverrides, StringComparer.Ordinal);
        foreach (DataGridViewRow row in grid.Rows)
        {
            var word = row.Cells["Word"].Value as string ?? string.Empty;
            var edited = EnglishKanaConverter.SanitizeReading(row.Cells["Override"].Value as string);
            if (edited.Length > 0)
                result[word] = edited;
            else
                result.Remove(word);
        }
        return EnglishKanaConverter.NormalizeOverrides(result);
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
