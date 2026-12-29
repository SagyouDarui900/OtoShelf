namespace OtoShelf;

/// <summary>メニュー項目の実行先。MainForm が実処理への委譲を渡す。</summary>
internal sealed record MainMenuActions(
    Action ShowProjectLauncher,
    Action CreateNewCharacter,
    Action OpenWave,
    Action OpenProject,
    Func<IReadOnlyList<string>> RecentProjectsProvider,
    Action<string> OpenRecentProject,
    Action ImportNativeProject,
    Action SaveProject,
    Action ExportNativeProject,
    Action ExportSelectedRange,
    Action OpenProjectFolder,
    Func<bool> CanOpenProjectFolder,
    Action Undo,
    Action Redo,
    Action EditSelected,
    Action DeleteSelected,
    Action OpenSettings,
    Action OpenCharacterAnalytics,
    Action CleanupClipCache,
    Action ShowUsageHelp,
    Action OpenIssuesPage,
    Action ShowAbout,
    Action RestartApp,
    Action ExitApp);

/// <summary>
/// メインメニューの構築と、最近使ったプロジェクト項目の再構築を担う。
/// 項目の文言・アクセスキー・ショートカット表示は従来の BuildUi と同一である。
/// </summary>
internal sealed class MainMenuBuilder : IDisposable
{
    private readonly MainMenuActions actions;
    private readonly ToolStripMenuItem recentProjectsMenu = new("最近使ったプロジェクト(&R)");
    private readonly ToolStripMenuItem openProjectFolderItem = new("プロジェクトのフォルダーを開く(&F)");
    private bool disposed;

    public MainMenuBuilder(MainMenuActions actions)
    {
        this.actions = actions ?? throw new ArgumentNullException(nameof(actions));
        Menu = BuildMenu();
    }

    public MenuStrip Menu { get; }

    /// <summary>このビルダーが直接保持するメニュー項目を破棄する。メニュー本体は Controls ツリー経由で破棄される。</summary>
    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        recentProjectsMenu.Dispose();
        openProjectFolderItem.Dispose();
    }

    private MenuStrip BuildMenu()
    {
        var menu = new MenuStrip
        {
            Dock = DockStyle.Top,
            BackColor = UiTheme.SurfaceElevated,
            ForeColor = UiTheme.TextPrimary,
            Renderer = UiTheme.CreateMenuRenderer(),
            ShowItemToolTips = true
        };
        var file = new ToolStripMenuItem("ファイル(&F)");
        file.DropDownItems.Add(new ToolStripMenuItem("プロジェクト選択メニュー…(&P)", null, (_, _) => actions.ShowProjectLauncher()));
        file.DropDownItems.Add(new ToolStripMenuItem("新しいキャラクター(&N)", null, (_, _) => actions.CreateNewCharacter()));
        file.DropDownItems.Add(new ToolStripMenuItem("音源を追加…(&A)", null, (_, _) => actions.OpenWave()) { ShortcutKeyDisplayString = "Ctrl+F" });
        file.DropDownItems.Add(new ToolStripMenuItem("プロジェクトを開く…(&O)", null, (_, _) => actions.OpenProject()) { ShortcutKeyDisplayString = "Ctrl+G" });
        recentProjectsMenu.DropDownOpening += (_, _) => RebuildRecentProjectsMenu();
        file.DropDownItems.Add(recentProjectsMenu);
        file.DropDownItems.Add(new ToolStripMenuItem("音素DB形式JSONをインポート…(&I)", null, (_, _) => actions.ImportNativeProject()));
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add(new ToolStripMenuItem("プロジェクトを保存(&S)", null, (_, _) => actions.SaveProject()) { ShortcutKeyDisplayString = "Ctrl+S" });
        file.DropDownItems.Add(new ToolStripMenuItem("音素DB形式JSONで書き出し…(&E)", null, (_, _) => actions.ExportNativeProject()));
        file.DropDownItems.Add(new ToolStripMenuItem("選択範囲をWAV書き出し…(&W)", null, (_, _) => actions.ExportSelectedRange()));
        openProjectFolderItem.Click += (_, _) => actions.OpenProjectFolder();
        file.DropDownItems.Add(openProjectFolderItem);
        file.DropDownOpening += (_, _) => openProjectFolderItem.Enabled = actions.CanOpenProjectFolder();
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add(new ToolStripMenuItem("アプリを再起動(&T)", null, (_, _) => actions.RestartApp()));
        file.DropDownItems.Add(new ToolStripMenuItem("終了(&X)", null, (_, _) => actions.ExitApp()) { ShortcutKeyDisplayString = "Alt+F4" });

        var editMenu = new ToolStripMenuItem("編集(&E)");
        editMenu.DropDownItems.Add(new ToolStripMenuItem("元に戻す(&U)", null, (_, _) => actions.Undo()) { ShortcutKeyDisplayString = "Ctrl+Z" });
        editMenu.DropDownItems.Add(new ToolStripMenuItem("やり直し(&R)", null, (_, _) => actions.Redo()) { ShortcutKeyDisplayString = "Ctrl+Y" });
        editMenu.DropDownItems.Add(new ToolStripSeparator());
        editMenu.DropDownItems.Add(new ToolStripMenuItem("選択音素を更新(&E)", null, (_, _) => actions.EditSelected()));
        editMenu.DropDownItems.Add(new ToolStripMenuItem("選択音素を削除(&D)", null, (_, _) => actions.DeleteSelected()));

        var optionMenu = new ToolStripMenuItem("オプション(&O)");
        optionMenu.DropDownItems.Add(new ToolStripMenuItem("設定…(&S)", null, (_, _) => actions.OpenSettings()));

        var toolsMenu = new ToolStripMenuItem("ツール(&T)");
        toolsMenu.DropDownItems.Add(new ToolStripMenuItem("キャラクター分析 (音域・音節長)…(&A)", null, (_, _) => actions.OpenCharacterAnalytics()));
        toolsMenu.DropDownItems.Add(new ToolStripMenuItem("切り出しWAVキャッシュを整理(&C)", null, (_, _) => actions.CleanupClipCache()));

        var helpMenu = new ToolStripMenuItem("ヘルプ(&H)");
        helpMenu.DropDownItems.Add(new ToolStripMenuItem("使い方…(&U)", null, (_, _) => actions.ShowUsageHelp()));
        helpMenu.DropDownItems.Add(new ToolStripMenuItem("問題を報告 (GitHub Issues)…(&I)", null, (_, _) => actions.OpenIssuesPage()));
        helpMenu.DropDownItems.Add(new ToolStripSeparator());
        helpMenu.DropDownItems.Add(new ToolStripMenuItem("バージョン情報…(&A)", null, (_, _) => actions.ShowAbout()));

        menu.Items.Add(file);
        menu.Items.Add(editMenu);
        menu.Items.Add(optionMenu);
        menu.Items.Add(toolsMenu);
        menu.Items.Add(helpMenu);
        return menu;
    }

    /// <summary>最近使ったプロジェクト項目を現在の履歴で作り直す（ドロップダウンを開くたびに呼ばれる）。</summary>
    public void RebuildRecentProjectsMenu()
    {
        // Dispose() は対象項目を DropDownItems から自動除去するため、先に退避してから破棄する。
        var oldItems = recentProjectsMenu.DropDownItems.Cast<ToolStripItem>().ToArray();
        recentProjectsMenu.DropDownItems.Clear();
        foreach (var oldItem in oldItems)
            oldItem.Dispose();
        var recentProjects = actions.RecentProjectsProvider();
        if (recentProjects.Count == 0)
        {
            recentProjectsMenu.DropDownItems.Add(new ToolStripMenuItem("(履歴なし)") { Enabled = false });
            return;
        }

        foreach (var path in recentProjects)
        {
            var captured = path;
            var item = new ToolStripMenuItem(Path.GetFileNameWithoutExtension(captured))
            {
                ToolTipText = captured
            };
            item.Click += (_, _) => actions.OpenRecentProject(captured);
            recentProjectsMenu.DropDownItems.Add(item);
        }
    }
}
