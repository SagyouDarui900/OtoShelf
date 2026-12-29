using OtoShelf;
using OtoShelf.Models;

namespace OtoShelf.Tests;

[Collection("UI")]
public sealed class UiRegressionTests
{
    [Fact]
    public void SettingsDialogPreservesNonDialogSettingsOnSave()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var current = new AppSettings
                {
                    WindowLeft = 240,
                    WindowTop = 120,
                    WindowWidth = 1440,
                    WindowHeight = 900,
                    WindowMaximized = true,
                    AutoPlayAudioListOnSelect = true,
                    LoopAudioListPlayback = true,
                    ContinuousAudioListPlayback = true
                };
                current.RememberRecentProject(@"C:\projects\chiyoko.json");

                using var dialog = new SettingsDialog(current);
                dialog.CreateControl();
                (dialog.AcceptButton as Button)?.PerformClick();

                var saved = dialog.ResultSettings;
                Assert.Equal(240, saved.WindowLeft);
                Assert.Equal(120, saved.WindowTop);
                Assert.Equal(1440, saved.WindowWidth);
                Assert.Equal(900, saved.WindowHeight);
                Assert.True(saved.WindowMaximized);
                Assert.True(saved.AutoPlayAudioListOnSelect);
                Assert.True(saved.LoopAudioListPlayback);
                Assert.True(saved.ContinuousAudioListPlayback);
                Assert.Single(saved.RecentProjectPaths);
                Assert.Equal(@"C:\projects\chiyoko.json", saved.RecentProjectPaths[0]);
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

    [Fact]
    public void MainMenuStructureMatchesLegacyLayout()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var form = new MainForm();
                form.CreateControl();
                var menu = Assert.IsType<MenuStrip>(form.MainMenuStrip);

                var topLevel = menu.Items.OfType<ToolStripMenuItem>().Select(item => item.Text ?? string.Empty).ToArray();
                Assert.Equal(["ファイル(&F)", "編集(&E)", "オプション(&O)", "ツール(&T)", "ヘルプ(&H)"], topLevel);

                static string[] Texts(ToolStripMenuItem parent) => parent.DropDownItems
                    .OfType<ToolStripMenuItem>()
                    .Select(item => item.Text ?? string.Empty)
                    .ToArray();
                static ToolStripMenuItem Find(ToolStripMenuItem parent, string text) =>
                    parent.DropDownItems.OfType<ToolStripMenuItem>().Single(item => item.Text == text);

                var file = menu.Items.OfType<ToolStripMenuItem>().ElementAt(0);
                Assert.Equal(
                    [
                        "プロジェクト選択メニュー…(&P)",
                        "新しいキャラクター(&N)", "音源を追加…(&A)", "プロジェクトを開く…(&O)",
                        "最近使ったプロジェクト(&R)", "音素DB形式JSONをインポート…(&I)",
                        "プロジェクトを保存(&S)", "音素DB形式JSONで書き出し…(&E)", "選択範囲をWAV書き出し…(&W)",
                        "プロジェクトのフォルダーを開く(&F)",
                        "アプリを再起動(&T)", "終了(&X)"
                    ],
                    Texts(file));
                Assert.Equal("Ctrl+F", Find(file, "音源を追加…(&A)").ShortcutKeyDisplayString);
                Assert.Equal("Ctrl+G", Find(file, "プロジェクトを開く…(&O)").ShortcutKeyDisplayString);
                Assert.Equal("Ctrl+S", Find(file, "プロジェクトを保存(&S)").ShortcutKeyDisplayString);
                Assert.Equal("Alt+F4", Find(file, "終了(&X)").ShortcutKeyDisplayString);
                Assert.Equal(2, file.DropDownItems.OfType<ToolStripSeparator>().Count());

                // 「最近使ったプロジェクト」を複数回作り直しても列挙変更例外が出ない。
                var mainMenuField = typeof(MainForm).GetField("mainMenu", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                Assert.NotNull(mainMenuField);
                var builder = Assert.IsType<MainMenuBuilder>(mainMenuField!.GetValue(form));
                builder.RebuildRecentProjectsMenu();
                builder.RebuildRecentProjectsMenu();

                var edit = menu.Items.OfType<ToolStripMenuItem>().ElementAt(1);
                Assert.Equal(
                    ["元に戻す(&U)", "やり直し(&R)", "選択音素を更新(&E)", "選択音素を削除(&D)"],
                    Texts(edit));
                Assert.Equal("Ctrl+Z", Find(edit, "元に戻す(&U)").ShortcutKeyDisplayString);
                Assert.Equal("Ctrl+Y", Find(edit, "やり直し(&R)").ShortcutKeyDisplayString);
                Assert.Single(edit.DropDownItems.OfType<ToolStripSeparator>());

                var tools = menu.Items.OfType<ToolStripMenuItem>().ElementAt(3);
                Assert.Equal(
                    ["キャラクター分析 (音域・音節長)…(&A)", "切り出しWAVキャッシュを整理(&C)"],
                    Texts(tools));

                var help = menu.Items.OfType<ToolStripMenuItem>().ElementAt(4);
                Assert.Equal(
                    ["使い方…(&U)", "問題を報告 (GitHub Issues)…(&I)", "バージョン情報…(&A)"],
                    Texts(help));
                Assert.Single(help.DropDownItems.OfType<ToolStripSeparator>());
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

    [Fact]
    public void PostToUiRunsActionOnUiThread()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var form = new Form();
                form.CreateControl();
                form.Show();
                var uiThreadId = Environment.CurrentManagedThreadId;
                var executedThreadId = -1;
                using var completed = new ManualResetEventSlim(false);

                UiControlHelpers.PostToUi(form, () =>
                {
                    executedThreadId = Environment.CurrentManagedThreadId;
                    completed.Set();
                });

                var deadline = DateTime.UtcNow.AddSeconds(10);
                while (!completed.IsSet && DateTime.UtcNow < deadline)
                {
                    Application.DoEvents();
                    Thread.Sleep(5);
                }

                Assert.True(completed.IsSet, "PostToUi action did not run.");
                Assert.Equal(uiThreadId, executedThreadId);
                form.Hide();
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

    [Fact]
    public void PostToUiIgnoresDisposedAndHandlelessControls()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var executed = false;

                using var handleless = new Control();
                UiControlHelpers.PostToUi(handleless, () => executed = true);
                Assert.False(executed);

                var disposed = new Form();
                disposed.CreateControl();
                disposed.Dispose();
                UiControlHelpers.PostToUi(disposed, () => executed = true);
                Assert.False(executed);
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

    [Fact]
    public void RefactoredViewsAndDialogsInitializeCleanlyInSta()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var session = new ProjectSession();
                using var cutView = new AudioCutView(session);
                cutView.Size = new Size(880, 700);
                cutView.CreateControl();
                cutView.PerformLayout();

                using var lyricView = new LyricTableView(session);
                lyricView.Size = new Size(880, 700);
                lyricView.CreateControl();
                lyricView.ClearFilterInputs();

                using var listView = new AudioListView(session);
                listView.Size = new Size(880, 700);
                listView.CreateControl();
                listView.PerformLayout();

                using var analytics = new CharacterAnalyticsDialog(session.Project);
                analytics.CreateControl();
                analytics.PerformLayout();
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
