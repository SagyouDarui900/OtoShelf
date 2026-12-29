namespace OtoShelf;

/// <summary>プロジェクト選択メニュー（スタートランチャー）での選択結果。</summary>
internal enum ProjectLauncherAction
{
    Cancel,
    OpenRecent,
    BrowseProject,
    CreateNew
}

/// <summary>
/// 起動時やファイルメニューからプロジェクト（キャラクター）を選択するダイアログ。
/// 最近使ったプロジェクト一覧、新規作成、別ファイルを開く操作を提供する。
/// </summary>
internal sealed class ProjectLauncherDialog : Form
{
    private readonly ListView recentList = new()
    {
        Dock = DockStyle.Fill,
        View = View.Details,
        FullRowSelect = true,
        MultiSelect = false,
        HideSelection = false,
        BorderStyle = BorderStyle.FixedSingle,
        BackColor = UiTheme.GridBackground,
        ForeColor = UiTheme.TextPrimary
    };

    private readonly CheckBox showOnStartupBox = new()
    {
        Text = "起動時にこのメニューを表示する",
        AutoSize = true,
        ForeColor = UiTheme.TextPrimary
    };

    private readonly Button openSelectedButton = new() { Text = "選択したプロジェクトを開く", AutoSize = true };
    private readonly Font titleFont;

    public ProjectLauncherDialog(IReadOnlyList<string> recentProjectPaths, bool showOnStartup)
    {
        ArgumentNullException.ThrowIfNull(recentProjectPaths);

        Text = "OtoShelf - プロジェクト選択";
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(
            UiTheme.ScaleDimension(680, UiTheme.BaseFontSize),
            UiTheme.ScaleDimension(440, UiTheme.BaseFontSize));
        MinimumSize = new Size(
            UiTheme.ScaleDimension(520, UiTheme.BaseFontSize),
            UiTheme.ScaleDimension(320, UiTheme.BaseFontSize));
        BackColor = UiTheme.AppBackground;
        ForeColor = UiTheme.TextPrimary;
        Font = UiTheme.CreateFont();
        titleFont = UiTheme.CreateFont(4f, FontStyle.Bold);
        UiControlHelpers.ApplyAppIcon(this);

        showOnStartupBox.Checked = showOnStartup;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Padding = new Padding(14),
            BackColor = UiTheme.AppBackground
        };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var header = new Panel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            Padding = new Padding(0, 0, 0, 10),
            BackColor = UiTheme.AppBackground
        };
        var titleLabel = new Label
        {
            Text = "プロジェクト（キャラクター）を選択",
            Font = titleFont,
            AutoSize = true,
            Dock = DockStyle.Top,
            ForeColor = UiTheme.TextPrimary
        };
        var subtitleLabel = new Label
        {
            Text = "最近使ったプロジェクトから開くか、新しいキャラクターを作成できます。",
            AutoSize = true,
            Dock = DockStyle.Top,
            Padding = new Padding(0, 4, 0, 0),
            ForeColor = UiTheme.TextMuted
        };
        header.Controls.Add(subtitleLabel);
        header.Controls.Add(titleLabel);

        ConfigureRecentList(recentProjectPaths);

        var optionsPanel = new Panel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            Padding = new Padding(0, 8, 0, 8),
            BackColor = UiTheme.AppBackground
        };
        optionsPanel.Controls.Add(showOnStartupBox);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = true,
            AutoSize = true,
            BackColor = UiTheme.AppBackground
        };

        var cancelButton = new Button { Text = "閉じる", AutoSize = true, DialogResult = DialogResult.Cancel };
        var browseButton = new Button { Text = "別のプロジェクトを開く…", AutoSize = true };
        var newButton = new Button { Text = "新しいキャラクター", AutoSize = true };
        UiControlHelpers.StyleButton(cancelButton);
        UiControlHelpers.StyleButton(browseButton);
        UiControlHelpers.StyleButton(newButton);
        UiControlHelpers.StyleButton(openSelectedButton, primary: true);

        openSelectedButton.Click += (_, _) => ConfirmOpenSelected();
        browseButton.Click += (_, _) =>
        {
            SelectedAction = ProjectLauncherAction.BrowseProject;
            DialogResult = DialogResult.OK;
            Close();
        };
        newButton.Click += (_, _) =>
        {
            SelectedAction = ProjectLauncherAction.CreateNew;
            DialogResult = DialogResult.OK;
            Close();
        };

        buttons.Controls.Add(cancelButton);
        buttons.Controls.Add(browseButton);
        buttons.Controls.Add(newButton);
        buttons.Controls.Add(openSelectedButton);

        layout.Controls.Add(header, 0, 0);
        layout.Controls.Add(recentList, 0, 1);
        layout.Controls.Add(optionsPanel, 0, 2);
        layout.Controls.Add(buttons, 0, 3);
        Controls.Add(layout);

        recentList.TabIndex = 0;
        recentList.AccessibleName = "最近使ったプロジェクト";
        showOnStartupBox.TabIndex = 1;
        openSelectedButton.TabIndex = 2;
        newButton.TabIndex = 3;
        browseButton.TabIndex = 4;
        cancelButton.TabIndex = 5;

        AcceptButton = recentList.Items.Count > 0 ? openSelectedButton : newButton;
        CancelButton = cancelButton;
        UpdateOpenButtonState();
    }

    public ProjectLauncherAction SelectedAction { get; private set; } = ProjectLauncherAction.Cancel;

    public string? SelectedProjectPath { get; private set; }

    public bool ShowOnStartup => showOnStartupBox.Checked;

    private void ConfigureRecentList(IReadOnlyList<string> recentProjectPaths)
    {
        recentList.Columns.Add("プロジェクト", UiTheme.ComputeScaledColumnWidth(180, UiTheme.BaseFontSize));
        recentList.Columns.Add("更新日時", UiTheme.ComputeScaledColumnWidth(130, UiTheme.BaseFontSize));
        recentList.Columns.Add("状態", UiTheme.ComputeScaledColumnWidth(100, UiTheme.BaseFontSize));
        recentList.Columns.Add("パス", UiTheme.ComputeScaledColumnWidth(240, UiTheme.BaseFontSize));

        var pendingItems = new List<(ListViewItem Item, string Path)>();
        foreach (var path in recentProjectPaths)
        {
            if (string.IsNullOrWhiteSpace(path))
                continue;

            var name = Path.GetFileNameWithoutExtension(path);
            if (string.IsNullOrWhiteSpace(name))
                name = path;

            var item = new ListViewItem(name)
            {
                Tag = path,
                ToolTipText = path,
                ForeColor = UiTheme.TextPrimary
            };
            item.SubItems.Add("—");
            item.SubItems.Add("確認中…");
            item.SubItems.Add(path);
            recentList.Items.Add(item);
            pendingItems.Add((item, path));
        }

        if (recentList.Items.Count > 0)
        {
            recentList.Items[0].Selected = true;
            recentList.Items[0].Focused = true;
        }

        if (pendingItems.Count > 0)
            Shown += (_, _) => _ = PopulateRecentFileStatesAsync(pendingItems);

        recentList.SelectedIndexChanged += (_, _) => UpdateOpenButtonState();
        recentList.DoubleClick += (_, _) => ConfirmOpenSelected();
        recentList.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.Handled = e.SuppressKeyPress = true;
                ConfirmOpenSelected();
            }
        };
    }

    private async Task PopulateRecentFileStatesAsync(List<(ListViewItem Item, string Path)> items)
    {
        var results = await Task.Run(() => items.Select(entry =>
        {
            try
            {
                var info = new FileInfo(entry.Path);
                var exists = info.Exists;
                var updated = exists ? info.LastWriteTime.ToString("yyyy-MM-dd HH:mm") : "—";
                return (entry.Item, Exists: exists, UpdatedText: updated);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                AppLog.Write(AppLogCategories.ProjectLauncherDialogStat, ex, entry.Path);
                return (entry.Item, Exists: false, UpdatedText: "—");
            }
        }).ToArray());

        if (IsDisposed || Disposing || !IsHandleCreated)
            return;

        UiControlHelpers.PostToUi(this, () =>
        {
            if (IsDisposed || Disposing)
                return;

            recentList.BeginUpdate();
            try
            {
                foreach (var (item, exists, updatedText) in results)
                {
                    if (item.ListView is null)
                        continue;
                    item.ForeColor = exists ? UiTheme.TextPrimary : UiTheme.TextMuted;
                    item.SubItems[1].Text = updatedText;
                    item.SubItems[2].Text = exists ? "利用可能" : "見つかりません";
                }
            }
            finally
            {
                recentList.EndUpdate();
            }
        });
    }

    private void UpdateOpenButtonState()
    {
        openSelectedButton.Enabled = recentList.SelectedItems.Count > 0;
    }

    private void ConfirmOpenSelected()
    {
        if (recentList.SelectedItems.Count == 0
            || recentList.SelectedItems[0].Tag is not string selectedPath)
        {
            return;
        }

        SelectedAction = ProjectLauncherAction.OpenRecent;
        SelectedProjectPath = selectedPath;
        DialogResult = DialogResult.OK;
        Close();
    }

    protected override void Dispose(bool disposing)
    {
        var formFont = disposing ? Font : null;
        var ownedTitleFont = disposing ? titleFont : null;
        base.Dispose(disposing);
        ownedTitleFont?.Dispose();
        formFont?.Dispose();
    }
}
