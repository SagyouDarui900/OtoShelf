using System.Reflection;
using OtoShelf;
using OtoShelf.Models;

namespace OtoShelf.Tests;

/// <summary>
/// Lyric Table の試聴操作（ダブルクリック、Space / Enter）のテスト。
/// 行選択試聴の設定が無効でも試聴イベントが発火することと、
/// セル編集中は発火しないことを確認する。
/// </summary>
[Collection("UI")]
public sealed class LyricTablePreviewTests
{
    [Fact]
    public void SpaceAndEnterRequestPreviewForSelectedEntry()
    {
        RunSta(() =>
        {
            var setup = CreateSetup();
            using var host = setup.Host;
            setup.Grid.Focus();
            Application.DoEvents();
            Assert.True(setup.Grid.Focused);

            // 設定（AutoPlayOnTableSelect）が無効でも試聴イベントが発火する。
            Assert.True(setup.View.HandlePreviewKey(Keys.Space));
            Assert.Single(setup.Previews);
            Assert.Same(setup.First, setup.Previews[0]);

            Assert.True(setup.View.HandlePreviewKey(Keys.Enter));
            Assert.Equal(2, setup.Previews.Count);
            Assert.Same(setup.First, setup.Previews[1]);

            // 修飾キー付きと対象外のキーは処理しない。
            Assert.False(setup.View.HandlePreviewKey(Keys.Space | Keys.Control));
            Assert.False(setup.View.HandlePreviewKey(Keys.Enter | Keys.Shift));
            Assert.False(setup.View.HandlePreviewKey(Keys.A));
            Assert.Equal(2, setup.Previews.Count);
            host.Hide();
        });
    }

    [Fact]
    public void SpaceOnFavoriteCheckboxKeepsToggleOperation()
    {
        RunSta(() =>
        {
            var setup = CreateSetup();
            using var host = setup.Host;
            var favoriteIndex = ColumnIndex(setup.Grid, "お気に入り");
            setup.Grid.CurrentCell = setup.Grid.Rows[0].Cells[favoriteIndex];
            setup.Grid.Focus();
            Application.DoEvents();

            // チェックボックス上の Space は切替操作として残す（試聴しない）。
            Assert.False(setup.View.HandlePreviewKey(Keys.Space));
            Assert.Empty(setup.Previews);

            // Enter は試聴する。
            Assert.True(setup.View.HandlePreviewKey(Keys.Enter));
            Assert.Single(setup.Previews);
            host.Hide();
        });
    }

    [Fact]
    public void DoubleClickRequestsPreviewExceptOnEditableAndCheckboxCells()
    {
        RunSta(() =>
        {
            var setup = CreateSetup();
            using var host = setup.Host;
            var fileNameIndex = ColumnIndex(setup.Grid, "ファイル名");
            var memoIndex = ColumnIndex(setup.Grid, "メモ");
            var favoriteIndex = ColumnIndex(setup.Grid, "お気に入り");

            setup.View.HandleGridCellDoubleClick(0, fileNameIndex);
            Assert.Single(setup.Previews);
            Assert.Same(setup.First, setup.Previews[0]);

            setup.View.HandleGridCellDoubleClick(1, fileNameIndex);
            Assert.Equal(2, setup.Previews.Count);
            Assert.Same(setup.Second, setup.Previews[1]);

            // 編集可能セルとチェックボックス列、ヘッダー行は試聴しない。
            setup.View.HandleGridCellDoubleClick(0, memoIndex);
            setup.View.HandleGridCellDoubleClick(0, favoriteIndex);
            setup.View.HandleGridCellDoubleClick(-1, fileNameIndex);
            setup.View.HandleGridCellDoubleClick(0, -1);
            Assert.Equal(2, setup.Previews.Count);
            host.Hide();
        });
    }

    [Fact]
    public void PreviewDoesNotFireWhileEditingCell()
    {
        RunSta(() =>
        {
            var setup = CreateSetup();
            using var host = setup.Host;
            var fileNameIndex = ColumnIndex(setup.Grid, "ファイル名");
            var memoIndex = ColumnIndex(setup.Grid, "メモ");
            setup.Grid.CurrentCell = setup.Grid.Rows[0].Cells[memoIndex];
            setup.Grid.Focus();
            Application.DoEvents();

            Assert.True(setup.Grid.BeginEdit(true));
            Assert.True(setup.Grid.IsCurrentCellInEditMode);

            // 編集中は Space / Enter もダブルクリックも試聴しない。
            Assert.False(setup.View.HandlePreviewKey(Keys.Space));
            Assert.False(setup.View.HandlePreviewKey(Keys.Enter));
            setup.View.HandleGridCellDoubleClick(0, fileNameIndex);
            Assert.Empty(setup.Previews);

            // EditOnEnter のため、EndEdit で編集を確定しても現在セルが編集可能セルの間は
            // 編集モードへ戻る。読み取り専用セルへ移して編集モードを抜ける。
            Assert.True(setup.Grid.EndEdit());
            setup.Grid.CurrentCell = setup.Grid.Rows[0].Cells[fileNameIndex];
            Assert.False(setup.Grid.IsCurrentCellInEditMode);
            setup.Grid.Focus();
            Application.DoEvents();
            Assert.True(setup.View.HandlePreviewKey(Keys.Space));
            Assert.Single(setup.Previews);
            host.Hide();
        });
    }

    [Fact]
    public void ProcessDataGridViewKeyRoutesSpaceToPreview()
    {
        RunSta(() =>
        {
            var setup = CreateSetup();
            using var host = setup.Host;
            setup.Grid.Focus();
            Application.DoEvents();
            Assert.True(setup.Grid.Focused);

            var method = typeof(DataGridView).GetMethod(
                "ProcessDataGridViewKey",
                BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.NotNull(method);
            var handled = (bool)method!.Invoke(setup.Grid, [new KeyEventArgs(Keys.Space)])!;
            Assert.True(handled);
            Assert.Single(setup.Previews);
            Assert.Same(setup.First, setup.Previews[0]);
            host.Hide();
        });
    }

    private sealed record HostSetup(
        Form Host,
        LyricTableView View,
        DataGridView Grid,
        PhonemeEntry First,
        PhonemeEntry Second,
        List<PhonemeEntry> Previews);

    private static HostSetup CreateSetup()
    {
        var first = new PhonemeEntry { FileName = "song_a", Pronunciation = "あ", StartSeconds = 0.0, EndSeconds = 0.5 };
        var second = new PhonemeEntry { FileName = "song_b", Pronunciation = "い", StartSeconds = 0.6, EndSeconds = 1.0 };
        // 行選択試聴が無効な設定でも試聴操作が効くことを確認するため、無効で作る。
        var session = new ProjectSession { Settings = new AppSettings { AutoPlayOnTableSelect = false } };
        session.Project.Phonemes.Add(first);
        session.Project.Phonemes.Add(second);
        var previews = new List<PhonemeEntry>();
        var host = new Form { AutoScaleMode = AutoScaleMode.None, ClientSize = new Size(1100, 700) };
        var view = new LyricTableView(session);
        view.EntryPreviewRequested += previews.Add;
        host.Controls.Add(view);
        host.CreateControl();
        host.Show();
        // 表示時のDPIスケーリングで幅が変わる環境があるため、表示後に意図した幅へ戻す。
        host.ClientSize = new Size(1100, 700);
        host.PerformLayout();
        view.RefreshPhonemeTable(first.Id, forcePopulateTable: true);
        var grid = Descendants(host).OfType<DataGridView>().Single();
        return new HostSetup(host, view, grid, first, second, previews);
    }

    private static int ColumnIndex(DataGridView grid, string headerText) =>
        grid.Columns.Cast<DataGridViewColumn>().First(column => column.HeaderText == headerText).Index;

    private static IEnumerable<Control> Descendants(Control root)
    {
        foreach (Control child in root.Controls)
        {
            yield return child;
            foreach (var descendant in Descendants(child))
                yield return descendant;
        }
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
