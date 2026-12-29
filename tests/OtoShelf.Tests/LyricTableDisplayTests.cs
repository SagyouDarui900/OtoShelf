using OtoShelf;
using OtoShelf.Models;

namespace OtoShelf.Tests;

/// <summary>
/// Lyric Table の表示（ヘッダーの折り返し、列幅のフォント連動、セルの省略表示）のテスト。
/// 列幅の期待値は基準幅×フォントサイズ/9（四捨五入、AwayFromZero）から手計算した。
/// 省略表示の期待値は1文字10pxの測定関数で手計算した。
/// </summary>
[Collection("UI")]
public sealed class LyricTableDisplayTests
{
    [Theory]
    [InlineData(150, 9.0, 150)] // 150*9/9 = 150
    [InlineData(150, 12.0, 200)] // 150*12/9 = 200
    [InlineData(150, 14.0, 233)] // 150*14/9 = 233.33 → 233
    [InlineData(98, 14.0, 152)] // 98*14/9 = 152.44 → 152（音程(ソート用)）
    [InlineData(70, 12.0, 93)] // 70*12/9 = 93.33 → 93（前の母音・次の子音）
    [InlineData(72, 14.0, 112)] // 72*14/9 = 112（お気に入り）
    [InlineData(54, 12.0, 72)] // 54*12/9 = 72
    [InlineData(170, 14.0, 264)] // 170*14/9 = 264.44 → 264（波形）
    [InlineData(150, 20.0, 233)] // フォントは14で止まる
    [InlineData(150, 5.0, 150)] // フォントは9で止まる
    [InlineData(150, double.NaN, 150)] // 不正値は既定9
    [InlineData(10, 9.0, 20)] // 幅の下限20で止まる
    [InlineData(10, 14.0, 20)] // 10*14/9 = 15.55 → 16、下限20で止まる
    [InlineData(30, 9.0, 30)] // 下限 max(20, 15) = 20 以上なので30
    public void ScaledColumnWidthMatchesHandCalculation(int baseWidth, double fontSize, int expected) =>
        Assert.Equal(expected, LyricTableView.ComputeScaledColumnWidth(baseWidth, fontSize));

    [Theory]
    [InlineData("abcdef", 60, "abcdef")] // 6文字*10 = 60 で収まる
    [InlineData("abcdef", 50, "abcd…")] // 4文字+… = 50
    [InlineData("abcdef", 49, "abc…")] // 4文字+… = 50 は入らず、3文字+… = 40
    [InlineData("abcdef", 10, "…")] // …のみ = 10
    [InlineData("abcdef", 5, "…")] // …も入らない幅では…だけ返す
    [InlineData("あいうえお", 30, "あい…")] // 2文字+… = 30
    [InlineData("", 10, "")]
    [InlineData("ab", 100, "ab")]
    [InlineData("a\U0001F600b", 30, "a…")] // サロゲートペアの途中では切らない
    public void TruncateWithEllipsisMatchesHandCalculation(string text, int maxWidth, string expected) =>
        Assert.Equal(expected, LyricTableView.TruncateWithEllipsis(text, maxWidth, candidate => candidate.Length * 10));

    [Fact]
    public void HeaderWrapModeIsFalseAndColumnWidthsFollowFontSize()
    {
        RunSta(() =>
        {
            var setup = CreateSetup();
            using var host = setup.Host;
            var grid = setup.Grid;

            Assert.Equal(DataGridViewTriState.False, grid.ColumnHeadersDefaultCellStyle.WrapMode);

            var fileNameColumn = Column(grid, "ファイル名");
            var sortPitchColumn = Column(grid, "音程(ソート用)");
            var favoriteColumn = Column(grid, "お気に入り");

            // フォント9pt相当では基準幅（150 / 112 / 84）。
            Assert.Equal(150, fileNameColumn.Width);
            Assert.Equal(112, sortPitchColumn.Width);
            Assert.Equal(84, favoriteColumn.Width);

            // フォント14pt: 150*14/9 = 233.33 → 233、112*14/9 = 174.22 → 174、84*14/9 = 130.67 → 131。
            setup.View.Font = new Font(setup.View.Font.FontFamily, 14f);
            Assert.Equal(233, fileNameColumn.Width);
            Assert.Equal(174, sortPitchColumn.Width);
            Assert.Equal(131, favoriteColumn.Width);

            // 手で変えた列幅はフォント変更で上書きされない。
            fileNameColumn.Width = 300;
            setup.View.Font = new Font(setup.View.Font.FontFamily, 9f);
            Assert.Equal(300, fileNameColumn.Width);
            Assert.Equal(112, sortPitchColumn.Width);
            Assert.Equal(84, favoriteColumn.Width);
            host.Hide();
        });
    }

    [Fact]
    public void LongCellsAreTruncatedWithFullTextTooltipAndEditingStartsFromFullText()
    {
        RunSta(() =>
        {
            var longFileName = string.Concat(Enumerable.Repeat("song", 30));
            var longMemo = new string('め', 80);
            var setup = CreateSetup(longFileName, longMemo);
            using var host = setup.Host;
            var grid = setup.Grid;
            var fileNameIndex = Column(grid, "ファイル名").Index;
            var pronunciationIndex = Column(grid, "発音").Index;
            var memoIndex = Column(grid, "メモ").Index;
            var favoriteIndex = Column(grid, "お気に入り").Index;

            // 長いファイル名は省略表示され、ツールチップに全文が入る。
            var formatted = Assert.IsType<string>(grid.Rows[0].Cells[fileNameIndex].FormattedValue);
            Assert.NotEqual(longFileName, formatted);
            Assert.EndsWith("…", formatted);
            Assert.Equal(longFileName, setup.View.GetCellToolTipText(0, fileNameIndex));

            // 短いセルとチェックボックス列はツールチップ対象外。
            Assert.Null(setup.View.GetCellToolTipText(0, pronunciationIndex));
            Assert.Null(setup.View.GetCellToolTipText(0, favoriteIndex));

            // 省略表示されたメモでも、編集は全文から始まる。
            grid.CurrentCell = grid.Rows[0].Cells[memoIndex];
            grid.Focus();
            Application.DoEvents();
            Assert.True(grid.BeginEdit(true));
            var editingControl = Assert.IsAssignableFrom<TextBox>(grid.EditingControl);
            Assert.Equal(longMemo, editingControl.Text);
            grid.EndEdit();
            host.Hide();
        });
    }

    private sealed record HostSetup(Form Host, LyricTableView View, DataGridView Grid);

    private static HostSetup CreateSetup(string fileName = "song_a", string memo = "")
    {
        var entry = new PhonemeEntry
        {
            FileName = fileName,
            Pronunciation = "あ",
            Memo = memo,
            StartSeconds = 0.0,
            EndSeconds = 0.5
        };
        var session = new ProjectSession();
        session.Project.Phonemes.Add(entry);
        var host = new Form { AutoScaleMode = AutoScaleMode.None, ClientSize = new Size(1100, 700) };
        var view = new LyricTableView(session);
        host.Controls.Add(view);
        host.CreateControl();
        host.Show();
        // 表示時のDPIスケーリングで幅が変わる環境があるため、表示後に意図した幅へ戻す。
        host.ClientSize = new Size(1100, 700);
        host.PerformLayout();
        view.RefreshPhonemeTable(entry.Id, forcePopulateTable: true);
        var grid = Descendants(host).OfType<DataGridView>().Single();
        return new HostSetup(host, view, grid);
    }

    private static DataGridViewColumn Column(DataGridView grid, string headerText) =>
        grid.Columns.Cast<DataGridViewColumn>().First(column => column.HeaderText == headerText);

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
