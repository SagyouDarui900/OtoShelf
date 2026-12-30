using System.Security;
using OtoShelf.Models;

namespace OtoShelf;

/// <summary>
/// Audio List のフォルダーツリーの構築・展開・件数表示を担う。
/// AudioListView から分離した。選択の変更、Enterキー、登録解除の要求は
/// コールバックで呼び出し側へ伝える。
/// </summary>
internal sealed class AudioFolderTreeController : IDisposable
{
    public const string BookmarksFolderTag = "onso-db://bookmarks";

    // Control.Dispose は ContextMenuStrip プロパティへ代入したストリップを破棄しないため保持する。
    private readonly ContextMenuStrip contextMenu = new();

    private readonly ProjectSession session;
    private readonly Action<string> statusMessage;
    private readonly Action selectionChanged;
    private readonly Action enterPressed;
    private readonly Action unregisterRequested;

    private bool suppressSelection;

    private FolderCountContext? activeCountContext;

    public AudioFolderTreeController(
        ProjectSession session,
        Action<string> statusMessage,
        Action selectionChanged,
        Action enterPressed,
        Action unregisterRequested)
    {
        this.session = session;
        this.statusMessage = statusMessage;
        this.selectionChanged = selectionChanged;
        this.enterPressed = enterPressed;
        this.unregisterRequested = unregisterRequested;
        ConfigureTree();
        ConfigureContextMenu();
    }

    public TreeView Tree { get; } = new()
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

    public string? SelectedFolderPath { get; private set; }

    public TreeNode? SelectedNode => Tree.SelectedNode;

    public void Focus() => Tree.Focus();

    public void Dispose()
    {
        // Tree が破棄済みストリップを指したままにしないよう、先に外してから破棄する。
        // AudioListView.Dispose は folderTree.Dispose() を base.Dispose より先に呼ぶため、
        // ここでは Tree はまだ破棄されていない。
        Tree.ContextMenuStrip = null;
        contextMenu.Dispose();
    }

    private void ConfigureTree()
    {
        Tree.DrawNode += (_, e) =>
        {
            if (e.Node is null)
                return;
            var selected = (e.State & TreeNodeStates.Selected) != 0;
            using (var bg = new SolidBrush(selected
                ? UiTheme.GetSelectionBackground(Tree.Focused)
                : UiTheme.GridBackground))
                e.Graphics.FillRectangle(bg, e.Bounds);
            TextRenderer.DrawText(
                e.Graphics,
                e.Node.Text,
                e.Node.NodeFont ?? Tree.Font,
                e.Bounds,
                UiTheme.TextPrimary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            if ((e.State & TreeNodeStates.Focused) != 0 && Tree.Focused)
                ControlPaint.DrawFocusRectangle(e.Graphics, e.Bounds);
        };
        // フォーカスの有無で選択色とフォーカス矩形が変わるため、変化時に再描画する。
        Tree.GotFocus += (_, _) => Tree.Invalidate();
        Tree.LostFocus += (_, _) => Tree.Invalidate();
        Tree.BeforeExpand += ExpandNode;
        Tree.AfterSelect += (_, e) =>
        {
            if (suppressSelection || e.Node is not TreeNode node)
                return;
            SelectedFolderPath = node.Tag as string;
            selectionChanged();
        };
        Tree.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.Handled = e.SuppressKeyPress = true;
                enterPressed();
            }
        };
    }

    private void ConfigureContextMenu()
    {
        var unregisterItem = new ToolStripMenuItem("フォルダー登録を解除");
        unregisterItem.Click += (_, _) => unregisterRequested();
        contextMenu.Items.Add(unregisterItem);
        contextMenu.Opening += (_, _) =>
            unregisterItem.Enabled = session.IsRegisteredAudioFolder(Tree.SelectedNode?.Tag as string);
        Tree.ContextMenuStrip = contextMenu;
        Tree.MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Right)
                return;
            var node = Tree.GetNodeAt(e.Location);
            if (node is not null)
                Tree.SelectedNode = node;
        };
    }

    public void RefreshTree(string? selectedPath)
    {
        suppressSelection = true;
        activeCountContext = BuildCountContext();
        Tree.BeginUpdate();
        try
        {
            Tree.Nodes.Clear();
            var allNode = new TreeNode(FormatNodeText("すべての音源", null)) { Name = "すべての音源" };
            var bookmarksNode = new TreeNode(FormatNodeText("★ お気に入り", BookmarksFolderTag))
            {
                Name = "★ お気に入り",
                Tag = BookmarksFolderTag
            };
            Tree.Nodes.Add(allNode);
            Tree.Nodes.Add(bookmarksNode);
            TreeNode? selectedNode = null;
            if (string.Equals(selectedPath, BookmarksFolderTag, StringComparison.Ordinal))
                selectedNode = bookmarksNode;
            foreach (var folder in session.Project.AudioFolders
                         .Distinct(StringComparer.OrdinalIgnoreCase)
                         .OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
            {
                var node = CreateNode(folder);
                Tree.Nodes.Add(node);
                if (!string.IsNullOrWhiteSpace(selectedPath) && AudioPaths.Same(folder, selectedPath))
                    selectedNode = node;
            }

            SelectedFolderPath = selectedNode?.Tag as string;
            Tree.SelectedNode = selectedNode ?? allNode;
        }
        finally
        {
            Tree.EndUpdate();
            activeCountContext = null;
            suppressSelection = false;
        }
    }

    private TreeNode CreateNode(string path)
    {
        var trimmedPath = Path.TrimEndingDirectorySeparator(path);
        var name = Path.GetFileName(trimmedPath);
        var baseName = string.IsNullOrWhiteSpace(name) ? path : name;
        var node = new TreeNode(FormatNodeText(baseName, path))
        {
            Name = baseName,
            Tag = path,
            ToolTipText = path
        };
        if (Directory.Exists(path))
            node.Nodes.Add(new TreeNode());
        return node;
    }

    private void ExpandNode(object? sender, TreeViewCancelEventArgs e)
    {
        if (e.Node is not TreeNode node || node.Tag is not string path
            || node.Nodes.Count != 1 || node.Nodes[0].Tag is not null)
            return;

        node.Nodes.Clear();
        activeCountContext ??= BuildCountContext();
        try
        {
            foreach (var childPath in Directory.EnumerateDirectories(path).OrderBy(child => child, StringComparer.OrdinalIgnoreCase))
                node.Nodes.Add(CreateNode(childPath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            statusMessage(ErrorReporting.StatusText("サブフォルダーを表示できませんでした", ex));
        }
        finally
        {
            activeCountContext = null;
        }
    }

    public void UpdateCounts()
    {
        if (Tree.Nodes.Count == 0)
            return;

        activeCountContext = BuildCountContext();
        Tree.BeginUpdate();
        try
        {
            UpdateNodesRecursive(Tree.Nodes);
        }
        finally
        {
            Tree.EndUpdate();
            activeCountContext = null;
        }
    }

    private void UpdateNodesRecursive(TreeNodeCollection nodes)
    {
        foreach (TreeNode node in nodes)
        {
            if (node.Nodes.Count == 1 && node.Nodes[0].Tag is null && string.IsNullOrEmpty(node.Nodes[0].Text))
            {
                if (!string.IsNullOrEmpty(node.Name))
                    node.Text = FormatNodeText(node.Name, node.Tag as string);
                continue;
            }

            if (!string.IsNullOrEmpty(node.Name))
                node.Text = FormatNodeText(node.Name, node.Tag as string);
            if (node.Nodes.Count > 0)
                UpdateNodesRecursive(node.Nodes);
        }
    }

    private string FormatNodeText(string baseName, string? folderTag)
    {
        var context = activeCountContext ?? BuildCountContext();
        return $"{baseName} ({context.CountFor(folderTag)})";
    }

    /// <summary>音源が現在選択中のフォルダー（またはお気に入り）に含まれるか。</summary>
    public bool IsInSelectedFolder(AudioSourceInfo source) =>
        string.IsNullOrWhiteSpace(SelectedFolderPath)
            ? true
            : string.Equals(SelectedFolderPath, BookmarksFolderTag, StringComparison.Ordinal)
                ? source.IsBookmarked
                : AudioPaths.IsWithinFolder(source.ResolvedPath, SelectedFolderPath);

    private sealed class FolderCountContext
    {
        public required string[] NormalizedSourcePaths { get; init; }
        public required int BookmarkCount { get; init; }
        private readonly Dictionary<string, (string Full, string Prefix)> folderNorms = new(StringComparer.OrdinalIgnoreCase);

        public int CountFor(string? folderTag)
        {
            if (string.IsNullOrWhiteSpace(folderTag))
                return NormalizedSourcePaths.Length;
            if (string.Equals(folderTag, BookmarksFolderTag, StringComparison.Ordinal))
                return BookmarkCount;

            if (!folderNorms.TryGetValue(folderTag, out var norm))
            {
                string full;
                try
                {
                    full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folderTag));
                }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
                {
                    AppLog.Write(AppLogCategories.AudioListViewFolderCountContext, ex);
                    full = folderTag;
                }

                var prefix = Path.EndsInDirectorySeparator(full) ? full : full + Path.DirectorySeparatorChar;
                norm = (full, prefix);
                folderNorms[folderTag] = norm;
            }

            var count = 0;
            foreach (var path in NormalizedSourcePaths)
            {
                if (path.Length == 0)
                    continue;
                if (string.Equals(path, norm.Full, StringComparison.OrdinalIgnoreCase)
                    || path.StartsWith(norm.Prefix, StringComparison.OrdinalIgnoreCase))
                    count++;
            }

            return count;
        }
    }

    private FolderCountContext BuildCountContext()
    {
        var sources = session.Project.AudioSources;
        var paths = new string[sources.Count];
        var bookmarks = 0;
        for (var i = 0; i < sources.Count; i++)
        {
            if (sources[i].IsBookmarked)
                bookmarks++;
            var raw = string.IsNullOrWhiteSpace(sources[i].ResolvedPath) ? sources[i].OriginalPath : sources[i].ResolvedPath;
            if (string.IsNullOrWhiteSpace(raw))
            {
                paths[i] = string.Empty;
                continue;
            }

            try
            {
                paths[i] = Path.GetFullPath(raw);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                AppLog.Write(AppLogCategories.AudioListViewBuildFolderCountContext, ex);
                paths[i] = raw;
            }
        }

        return new FolderCountContext { NormalizedSourcePaths = paths, BookmarkCount = bookmarks };
    }
}
