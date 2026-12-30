using OtoShelf;
using OtoShelf.Models;

namespace OtoShelf.Tests;

/// <summary>
/// AudioFolderTreeController（項目4-2 第3段階）のテスト。
/// 手計算の根拠: 音源はフォルダーAに3件（うちお気に入り1件）、フォルダーBに1件、
/// パス未設定が1件で合計5件である。すべての音源は5件、お気に入りは1件、
/// フォルダーAは3件、フォルダーBは1件になる。
/// </summary>
[Collection("UI")]
public sealed class AudioFolderTreeControllerTests
{
    [Fact]
    public void RefreshTreeShowsCountsAndSelectionFiltersSources()
    {
        var root = Path.Combine(Path.GetTempPath(), $"otoshelf-tree-{Guid.NewGuid():N}");
        var folderA = Path.Combine(root, "a");
        var folderB = Path.Combine(root, "b");
        Directory.CreateDirectory(folderA);
        Directory.CreateDirectory(folderB);
        try
        {
            StaTestHelper.RunSta(() =>
            {
                var session = new ProjectSession();
                session.Project.AudioFolders.Add(folderA);
                session.Project.AudioFolders.Add(folderB);
                var inA1 = AddSource(session, Path.Combine(folderA, "a1.wav"), bookmarked: true);
                var inA2 = AddSource(session, Path.Combine(folderA, "a2.wav"));
                AddSource(session, Path.Combine(folderA, "a3.wav"));
                var inB = AddSource(session, Path.Combine(folderB, "b1.wav"));
                AddSource(session, string.Empty);

                var selectionChanges = 0;
                var controller = new AudioFolderTreeController(
                    session,
                    _ => { },
                    () => selectionChanges++,
                    () => { },
                    () => { });
                using var host = new Form();
                host.Controls.Add(controller.Tree);
                // TreeView の AfterSelect はハンドル作成後に発火するため、実機と同じく表示する。
                host.Show();
                Application.DoEvents();

                controller.RefreshTree(null);
                Assert.Equal(4, controller.Tree.Nodes.Count);
                Assert.Equal("すべての音源 (5)", controller.Tree.Nodes[0].Text);
                Assert.Equal("★ お気に入り (1)", controller.Tree.Nodes[1].Text);
                var nodeA = controller.Tree.Nodes[2];
                var nodeB = controller.Tree.Nodes[3];
                Assert.Equal("a (3)", nodeA.Text);
                Assert.Equal("b (1)", nodeB.Text);
                // 再構築中は選択変更コールバックが走らない。
                Assert.Equal(0, selectionChanges);
                Assert.Null(controller.SelectedFolderPath);
                Assert.True(controller.IsInSelectedFolder(inA1));
                Assert.True(controller.IsInSelectedFolder(inB));

                // フォルダーAを選ぶとコールバックが1回走り、絞り込みがAの音源だけになる。
                controller.Tree.SelectedNode = nodeA;
                Assert.Equal(1, selectionChanges);
                Assert.Equal(folderA, controller.SelectedFolderPath);
                Assert.True(controller.IsInSelectedFolder(inA1));
                Assert.True(controller.IsInSelectedFolder(inA2));
                Assert.False(controller.IsInSelectedFolder(inB));

                // お気に入りを選ぶとお気に入りの音源だけになる。
                controller.Tree.SelectedNode = controller.Tree.Nodes[1];
                Assert.Equal(AudioFolderTreeController.BookmarksFolderTag, controller.SelectedFolderPath);
                Assert.True(controller.IsInSelectedFolder(inA1));
                Assert.False(controller.IsInSelectedFolder(inA2));

                // 音源を増やして件数を更新すると表示が追随する。
                AddSource(session, Path.Combine(folderB, "b2.wav"));
                controller.UpdateCounts();
                Assert.Equal("すべての音源 (6)", controller.Tree.Nodes[0].Text);
                Assert.Equal("b (2)", nodeB.Text);

                // 選択パスを指定して再構築すると、そのフォルダーが選択される。
                controller.RefreshTree(folderB);
                Assert.Equal(folderB, controller.SelectedFolderPath);
                Assert.Equal(nodeB.Tag, controller.Tree.SelectedNode?.Tag);
            });
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ExpandingFolderNodeListsSubfoldersWithCounts()
    {
        var root = Path.Combine(Path.GetTempPath(), $"otoshelf-tree-expand-{Guid.NewGuid():N}");
        var sub = Path.Combine(root, "sub");
        Directory.CreateDirectory(sub);
        try
        {
            StaTestHelper.RunSta(() =>
            {
                var session = new ProjectSession();
                session.Project.AudioFolders.Add(root);
                AddSource(session, Path.Combine(sub, "s1.wav"));
                AddSource(session, Path.Combine(root, "r1.wav"));

                var controller = new AudioFolderTreeController(
                    session,
                    _ => { },
                    () => { },
                    () => { },
                    () => { });
                using var host = new Form();
                host.Controls.Add(controller.Tree);
                host.CreateControl();
                host.Show();

                controller.RefreshTree(null);
                var rootNode = controller.Tree.Nodes[2];
                // 展開前はダミーの子が1件だけある。
                Assert.Single(rootNode.Nodes);
                rootNode.Expand();
                // 手計算: root配下は2件、sub配下は1件である。
                Assert.Equal($"{Path.GetFileName(root)} (2)", rootNode.Text);
                var subNode = Assert.IsType<TreeNode>(Assert.Single(rootNode.Nodes));
                Assert.Equal("sub (1)", subNode.Text);
                Assert.Equal(sub, subNode.Tag);

                host.Hide();
            });
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static AudioSourceInfo AddSource(ProjectSession session, string path, bool bookmarked = false)
    {
        var source = new AudioSourceInfo
        {
            OriginalPath = path,
            ResolvedPath = path,
            FileName = Path.GetFileName(path),
            IsBookmarked = bookmarked
        };
        session.Project.AudioSources.Add(source);
        return source;
    }

    [Fact]
    public void DisposeDisposesContextMenu()
    {
        StaTestHelper.RunSta(() =>
        {
            var session = new ProjectSession();
            var controller = new AudioFolderTreeController(
                session,
                _ => { },
                () => { },
                () => { },
                () => { });
            using var host = new Form();
            host.Controls.Add(controller.Tree);
            host.Show();
            Application.DoEvents();

            var menu = controller.Tree.ContextMenuStrip;
            Assert.NotNull(menu);
            Assert.False(menu!.IsDisposed);

            controller.Dispose();
            Assert.True(menu.IsDisposed);
            host.Hide();
        });
    }

    [Fact]
    public void ExpandDeletedFolderReportsStatusAndLeavesNodeEmpty()
    {
        var root = Path.Combine(Path.GetTempPath(), $"otoshelf-tree-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            StaTestHelper.RunSta(() =>
            {
                var session = new ProjectSession();
                session.Project.AudioFolders.Add(root);

                var statusMessages = new List<string>();
                var controller = new AudioFolderTreeController(
                    session,
                    message => statusMessages.Add(message),
                    () => { },
                    () => { },
                    () => { });
                using var host = new Form();
                host.Controls.Add(controller.Tree);
                host.CreateControl();
                host.Show();

                controller.RefreshTree(null);
                var rootNode = controller.Tree.Nodes[2];
                Assert.Single(rootNode.Nodes);

                Directory.Delete(root, recursive: true);
                rootNode.Expand();

                Assert.Empty(rootNode.Nodes);
                Assert.Contains(statusMessages, message => message.Contains("サブフォルダー"));

                host.Hide();
            });
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ExpandEmptyFolderLeavesNodeEmptyWithoutStatus()
    {
        var root = Path.Combine(Path.GetTempPath(), $"otoshelf-tree-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            StaTestHelper.RunSta(() =>
            {
                var session = new ProjectSession();
                session.Project.AudioFolders.Add(root);

                var statusMessages = new List<string>();
                var controller = new AudioFolderTreeController(
                    session,
                    message => statusMessages.Add(message),
                    () => { },
                    () => { },
                    () => { });
                using var host = new Form();
                host.Controls.Add(controller.Tree);
                host.CreateControl();
                host.Show();

                controller.RefreshTree(null);
                var rootNode = controller.Tree.Nodes[2];
                Assert.Single(rootNode.Nodes);

                rootNode.Expand();

                Assert.Empty(rootNode.Nodes);
                Assert.Empty(statusMessages);

                host.Hide();
            });
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

}
