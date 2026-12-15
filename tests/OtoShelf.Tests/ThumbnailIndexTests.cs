using System.Reflection;
using OtoShelf;

namespace OtoShelf.Tests;

/// <summary>
/// サムネイル索引化（項目4-1）の等価性テスト。
/// 期待値は従来の全件走査の判定からの手計算に基づく。
/// 従来の無効化走査: 解決済みパスが空でない行について、状態があれば正規化パスと、
/// なければ解決済みパスと、大文字小文字を区別せずに一致する行が対象になる。
/// 従来のツールチップ走査: 状態があり正規化パスが一致する行だけが対象になる。
/// </summary>
[Collection("UI")]
public sealed class ThumbnailIndexTests
{
    private sealed record Row(string Name, string? ResolvedPath, string? StateNormalizedPath);

    // row1 と row2 は同じ音源を指す2行（一致音素が複数ある場合）。
    // row4 と row5 は状態がない行。row5 の解決済みパスは未正規化の表記である。
    // row6 は解決済みパスが空白の行。row7 は解決済みパスと正規化パスで大小文字が違う行。
    private static readonly Row[] Rows =
    [
        new("row1", @"C:\music\a.wav", @"C:\music\a.wav"),
        new("row2", @"C:\music\a.wav", @"C:\music\a.wav"),
        new("row3", @"C:\music\b.wav", @"C:\music\b.wav"),
        new("row4", @"C:\music\c.wav", null),
        new("row5", @"C:\music\..\music\d.wav", null),
        new("row6", "  ", @"C:\music\e.wav"),
        new("row7", @"C:\music\A.WAV", @"C:\music\a.wav")
    ];

    private static bool OldInvalidateMatch(Row row, string queryPath) =>
        !string.IsNullOrWhiteSpace(row.ResolvedPath)
        && string.Equals(row.StateNormalizedPath ?? row.ResolvedPath, queryPath, StringComparison.OrdinalIgnoreCase);

    private static bool OldTooltipMatch(Row row, string queryPath) =>
        !string.IsNullOrWhiteSpace(row.ResolvedPath)
        && row.StateNormalizedPath is not null
        && string.Equals(row.StateNormalizedPath, queryPath, StringComparison.OrdinalIgnoreCase);

    private static Dictionary<string, List<Row>> BuildIndex() =>
        AudioThumbnailCache.BuildThumbnailIndex(
            Rows.Select(row => (row, AudioThumbnailCache.ThumbnailIndexKey(row.ResolvedPath, row.StateNormalizedPath))));

    [Fact]
    public void IndexLookupMatchesFullScanForInvalidateTargets()
    {
        var index = BuildIndex();

        // 手計算: a.wav の対象は row1、row2（同じ音源の2行）と row7（正規化パス一致）。
        Assert.Equal(
            ["row1", "row2", "row7"],
            Names(AudioThumbnailCache.LookupThumbnailIndex(index, @"C:\music\a.wav")));
        // 大文字小文字が違う問い合わせでも同じ対象になる。
        Assert.Equal(
            ["row1", "row2", "row7"],
            Names(AudioThumbnailCache.LookupThumbnailIndex(index, @"c:\MUSIC\A.WAV")));
        // 状態がない row4 は解決済みパスで引ける。
        Assert.Equal(["row4"], Names(AudioThumbnailCache.LookupThumbnailIndex(index, @"C:\music\c.wav")));
        // 未正規化の解決済みパスは正規化済みの問い合わせでは引けない（従来走査と同じ）。
        Assert.Empty(AudioThumbnailCache.LookupThumbnailIndex(index, @"C:\music\d.wav"));
        Assert.Equal(
            ["row5"],
            Names(AudioThumbnailCache.LookupThumbnailIndex(index, @"C:\music\..\music\d.wav")));
        // 解決済みパスが空白の row6 は対象にならない。
        Assert.Empty(AudioThumbnailCache.LookupThumbnailIndex(index, @"C:\music\e.wav"));
        Assert.Empty(AudioThumbnailCache.LookupThumbnailIndex(index, @"C:\music\missing.wav"));

        // 全ての問い合わせで索引経由の対象集合が従来走査の対象集合と一致する。
        string[] queries =
        [
            @"C:\music\a.wav", @"c:\MUSIC\A.WAV", @"C:\music\b.wav", @"C:\music\c.wav",
            @"C:\music\d.wav", @"C:\music\..\music\d.wav", @"C:\music\e.wav",
            @"C:\music\missing.wav", string.Empty
        ];
        foreach (var query in queries)
        {
            var scanTargets = Rows.Where(row => OldInvalidateMatch(row, query)).Select(row => row.Name).ToArray();
            var indexTargets = Names(AudioThumbnailCache.LookupThumbnailIndex(index, query));
            Assert.Equal(scanTargets, indexTargets);
            // 索引の判定関数も従来走査と同じ結果を返す。
            foreach (var row in Rows)
            {
                Assert.Equal(
                    OldInvalidateMatch(row, query),
                    AudioThumbnailCache.ThumbnailPathMatches(row.ResolvedPath, row.StateNormalizedPath, query));
            }
        }
    }

    [Fact]
    public void IndexLookupWithStateCheckMatchesFullScanForTooltipTargets()
    {
        var index = BuildIndex();

        // 手計算: ツールチップ対象は状態がある行だけである。
        Assert.Equal(
            ["row1", "row2", "row7"],
            TooltipTargets(index, @"C:\music\a.wav"));
        // row4 は状態がないためツールチップ対象にならない。
        Assert.Empty(TooltipTargets(index, @"C:\music\c.wav"));
        Assert.Empty(TooltipTargets(index, @"C:\music\..\music\d.wav"));

        string[] queries =
        [
            @"C:\music\a.wav", @"C:\music\b.wav", @"C:\music\c.wav",
            @"C:\music\..\music\d.wav", @"C:\music\e.wav", @"C:\music\missing.wav"
        ];
        foreach (var query in queries)
        {
            var scanTargets = Rows.Where(row => OldTooltipMatch(row, query)).Select(row => row.Name).ToArray();
            Assert.Equal(scanTargets, TooltipTargets(index, query));
        }
    }

    [Fact]
    public void ThumbnailPensAreHeldAsFieldsAndDisposedWithView()
    {
        RunSta(() =>
        {
            var session = new ProjectSession();
            var view = new AudioListView(session);
            var waveformPen = GetPenField(view, "waveformThumbnailPen");
            var centerPen = GetPenField(view, "waveformThumbnailCenterPen");
            // 手計算: 波形色 (110,165,225)、センターライン色 (70,130,140,160)。
            Assert.Equal(Color.FromArgb(110, 165, 225), waveformPen.Color);
            Assert.Equal(Color.FromArgb(70, 130, 140, 160), centerPen.Color);

            view.Dispose();

            using var bitmap = new Bitmap(10, 10);
            using var graphics = Graphics.FromImage(bitmap);
            // 破棄済み Pen の使用は環境により ObjectDisposedException と
            // ArgumentException のどちらかになるため、例外の種類は固定しない。
            AssertDisposedPenThrows(graphics, waveformPen);
            AssertDisposedPenThrows(graphics, centerPen);
        });
    }

    private static void AssertDisposedPenThrows(Graphics graphics, Pen pen)
    {
        var exception = Record.Exception(() => graphics.DrawLine(pen, 0, 0, 5, 5));
        Assert.True(
            exception is ObjectDisposedException or ArgumentException,
            $"破棄済み Pen の使用で例外が出なかった、または想定外の例外である: {exception}");
    }

    private static string[] TooltipTargets(Dictionary<string, List<Row>> index, string queryPath) =>
        AudioThumbnailCache.LookupThumbnailIndex(index, queryPath)
            .Where(row => row.StateNormalizedPath is not null
                && string.Equals(row.StateNormalizedPath, queryPath, StringComparison.OrdinalIgnoreCase))
            .Select(row => row.Name)
            .ToArray();

    private static string[] Names(IReadOnlyList<Row> rows) => rows.Select(row => row.Name).ToArray();

    private static Pen GetPenField(AudioListView view, string fieldName)
    {
        var field = typeof(AudioListView).GetField(
            fieldName,
            BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(field);
        return Assert.IsType<Pen>(field!.GetValue(view));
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
