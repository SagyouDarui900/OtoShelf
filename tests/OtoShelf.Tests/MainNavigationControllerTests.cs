using OtoShelf;

namespace OtoShelf.Tests;

/// <summary>
/// MainNavigationController（項目4-2 第5段階）のテスト。
/// 手計算の根拠: 初期ページは0であり、ShowPage(0)は何もしない。
/// ShowPage(1)では1番目だけが表示され、切り替え前処理と
/// ページ固有の再表示が各1回呼ばれる。範囲外と同一ページでは何も起きない。
/// </summary>
[Collection("UI")]
public sealed class MainNavigationControllerTests
{
    [Fact]
    public void ShowPageSwitchesVisibilityAndRunsCallbacksOnce()
    {
        RunSta(() =>
        {
            var workArea = new Panel();
            var pages = new[] { new Panel(), new Panel(), new Panel() };
            foreach (var page in pages)
                workArea.Controls.Add(page);
            pages[1].Visible = false;
            pages[2].Visible = false;

            var commits = 0;
            var refreshPositions = new List<int>();
            var cutRefreshes = 0;
            var lyricRefreshes = 0;
            var listRefreshes = 0;
            string? dragPath = null;
            var controller = new MainNavigationController(
                workArea,
                pages[0],
                pages[1],
                pages[2],
                new MainNavigationCallbacks(
                    CommitLyricEdit: () => commits++,
                    RefreshPlaybackPositionForPage: refreshPositions.Add,
                    RefreshCutPage: () => cutRefreshes++,
                    RefreshLyricPageIfNeeded: () => lyricRefreshes++,
                    RefreshListPageIfNeeded: () => listRefreshes++,
                    NavDragFilePath: () => dragPath,
                    SelectedEntry: () => null,
                    EnsureClipForDrag: _ => { },
                    PhonemeExists: _ => false,
                    PushUndo: () => { },
                    SetUseCount: _ => { },
                    MarkProjectDirty: () => { },
                    ApplyFilter: () => { },
                    SetStatus: _ => { },
                    SetInternalDrag: _ => { }));

            using var host = new Form();
            var navigationPanel = controller.BuildNavigationPanel();
            host.Controls.Add(workArea);
            host.Controls.Add(navigationPanel);
            host.CreateControl();
            host.Show();

            // 初期ページ0への切り替えと範囲外では何も起きない。
            controller.ShowPage(0);
            controller.ShowPage(3);
            controller.ShowPage(-1);
            Assert.Equal(0, controller.ActivePageIndex);
            Assert.Equal(0, commits);
            Assert.Empty(refreshPositions);

            controller.ShowPage(1);
            Assert.Equal(1, controller.ActivePageIndex);
            Assert.False(pages[0].Visible);
            Assert.True(pages[1].Visible);
            Assert.False(pages[2].Visible);
            Assert.Equal(1, commits);
            Assert.Equal([1], refreshPositions);
            Assert.Equal(1, lyricRefreshes);
            Assert.Equal(0, cutRefreshes);
            Assert.Equal(0, listRefreshes);

            // 同じページへの切り替えでは再実行されない。
            controller.ShowPage(1);
            Assert.Equal(1, commits);
            Assert.Equal([1], refreshPositions);

            controller.ShowPage(2);
            Assert.Equal(2, controller.ActivePageIndex);
            Assert.True(pages[2].Visible);
            Assert.Equal(1, listRefreshes);
            Assert.Equal([1, 2], refreshPositions);

            controller.ShowPage(0);
            Assert.Equal(0, controller.ActivePageIndex);
            Assert.True(pages[0].Visible);
            Assert.Equal(1, cutRefreshes);
            Assert.Equal([1, 2, 0], refreshPositions);

            // ナビボタンの表示名とタブ順は従来どおりである。
            var buttons = navigationPanel.Controls.OfType<Button>().ToList();
            Assert.Equal(3, buttons.Count);
            Assert.Contains(buttons, button => button.AccessibleName == "Audio Cut画面" && button.TabIndex == 0);
            Assert.Contains(buttons, button => button.AccessibleName == "Lyric Table画面" && button.TabIndex == 1);
            Assert.Contains(buttons, button => button.AccessibleName == "Audio List画面" && button.TabIndex == 2);

            // バッジ更新はドラッグ対象の有無でラベルを切り替える。
            var label = navigationPanel.Controls.OfType<Label>().Single();
            controller.UpdateBadge();
            Assert.Equal("未選択", label.Text);
            dragPath = @"C:\music\song.wav";
            controller.UpdateBadge();
            Assert.Equal("song.wav", label.Text);
            dragPath = null;
            controller.UpdateBadge();
            Assert.Equal("未選択", label.Text);

            // 寸法適用でナビ幅とステータスバー高さがフォント連動の値になる。
            var statusPanel = new Panel();
            controller.ApplyDimensions(statusPanel);
            var dimensions = MainNavigationLayout.ComputeNavDimensions(UiTheme.BaseFontSize);
            Assert.Equal(dimensions.NavWidth, navigationPanel.Width);
            Assert.Equal(dimensions.StatusBarHeight, statusPanel.Height);

            controller.Dispose();
            host.Hide();
        });
    }

    private static void RunSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "The STA test thread did not finish within 30 seconds.");
        Assert.Null(failure);
    }
}
