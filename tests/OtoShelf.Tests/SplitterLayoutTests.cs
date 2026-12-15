using OtoShelf;
using OtoShelf.Audio;
using OtoShelf.Models;

namespace OtoShelf.Tests;

/// <summary>
/// Audio List 画面のペイン幅調整（SplitContainer）の回帰テスト。
/// 期待値は ClampSplitterDistance / ResolveSplitterDistance の定義からの手計算に基づく。
/// 有効範囲は [Panel1MinSize, totalSize - SplitterWidth - Panel2MinSize]。
/// 保存値が無い場合の初期位置は、スプリッター幅を除いた利用可能幅へ
/// 従来比率（フォルダー 23/100、一覧 42/77）を掛けて四捨五入した値である。
/// </summary>
[Collection("UI")]
public sealed class SplitterLayoutTests
{
    // 外側相当: total=1285, SplitterWidth=4, min1=160, min2=564。
    // 上限 = 1285 - 4 - 564 = 717。有効範囲は [160, 717]。
    [Theory]
    [InlineData(296, 1285, 4, 160, 564, 296)]
    [InlineData(160, 1285, 4, 160, 564, 160)]
    [InlineData(717, 1285, 4, 160, 564, 717)]
    [InlineData(800, 1285, 4, 160, 564, 717)]
    [InlineData(100, 1285, 4, 160, 564, 160)]
    [InlineData(-50, 1285, 4, 160, 564, 160)]
    // 内側相当: total=985, SplitterWidth=4, min1=320, min2=240。
    // 上限 = 985 - 4 - 240 = 741。有効範囲は [320, 741]。
    [InlineData(537, 985, 4, 320, 240, 537)]
    [InlineData(900, 985, 4, 320, 240, 741)]
    [InlineData(200, 985, 4, 320, 240, 320)]
    // 全体が最小値の合計と一致: total=728 = 160 + 4 + 564。上限 = 160。
    [InlineData(300, 728, 4, 160, 564, 160)]
    [InlineData(160, 728, 4, 160, 564, 160)]
    // 全体が小さい: total=500 では上限 = 500 - 4 - 564 = -68 で下限 160 を下回るため、
    // Panel1 の最小値を優先して 160 を返す。
    [InlineData(300, 500, 4, 160, 564, 160)]
    [InlineData(100, 500, 4, 160, 564, 160)]
    [InlineData(300, 0, 4, 160, 564, 160)]
    public void ClampSplitterDistanceMatchesHandCalculation(
        int desiredDistance,
        int totalSize,
        int splitterWidth,
        int panel1MinSize,
        int panel2MinSize,
        int expected)
    {
        Assert.Equal(
            expected,
            AudioListView.ClampSplitterDistance(desiredDistance, totalSize, splitterWidth, panel1MinSize, panel2MinSize));
    }

    [Fact]
    public void ResolveSplitterDistanceWithoutSavedValueUsesLegacyRatio()
    {
        // フォルダー: 利用可能幅 1285 - 4 = 1281。1281 * 23 / 100 = 294.63 → 295。
        // 有効範囲 [160, 717] の内側なので 295。
        Assert.Equal(
            295,
            AudioListView.ResolveSplitterDistance(null, 1285, 4, 160, 564, AudioListView.DefaultFolderRatio));

        // 一覧: 内側の全体 986。利用可能幅 982。982 * 42 / 77 = 535.63… → 536。
        // 有効範囲は [320, 986 - 4 - 240 = 742] なので 536。
        Assert.Equal(
            536,
            AudioListView.ResolveSplitterDistance(null, 986, 4, 320, 240, AudioListView.DefaultListRatio));

        // フォルダー（小さい全体）: 996 * 23 / 100 = 229.08 → 229。
        // 有効範囲は [160, 1000 - 4 - 564 = 432] なので 229。
        Assert.Equal(
            229,
            AudioListView.ResolveSplitterDistance(null, 1000, 4, 160, 564, AudioListView.DefaultFolderRatio));
    }

    [Fact]
    public void ResolveSplitterDistanceClampsSavedValueAndSmallTotals()
    {
        // 保存値が有効範囲 [160, 717] の内側ならそのまま使う。
        Assert.Equal(
            400,
            AudioListView.ResolveSplitterDistance(400, 1285, 4, 160, 564, AudioListView.DefaultFolderRatio));
        // 保存値が大きすぎる場合は上限 717 へ寄る。
        Assert.Equal(
            717,
            AudioListView.ResolveSplitterDistance(900, 1285, 4, 160, 564, AudioListView.DefaultFolderRatio));
        // 保存値が小さすぎる場合は下限 160 へ寄る。
        Assert.Equal(
            160,
            AudioListView.ResolveSplitterDistance(50, 1285, 4, 160, 564, AudioListView.DefaultFolderRatio));

        // 保存値なし・全体が小さい: 596 * 23 / 100 = 137.08 → 137。
        // 上限 = 600 - 4 - 564 = 32 で下限 160 を下回るため 160（Panel1 最小値を優先）。
        Assert.Equal(
            160,
            AudioListView.ResolveSplitterDistance(null, 600, 4, 160, 564, AudioListView.DefaultFolderRatio));

        // 一覧・全体が小さい: 396 * 42 / 77 = 216。
        // 上限 = 400 - 4 - 240 = 156 で下限 320 を下回るため 320。
        Assert.Equal(
            320,
            AudioListView.ResolveSplitterDistance(null, 400, 4, 320, 240, AudioListView.DefaultListRatio));
    }

    [Fact]
    public void InitialPaneWidthsStayCloseToLegacyRatio()
    {
        // 全体 1285（ウィンドウ幅 1400 からナビゲーション 115 を引いた幅）での初期幅。
        // フォルダー 295、内側全体 1285 - 295 - 4 = 986、一覧 536、
        // プレビュー 986 - 4 - 536 = 446。合計 295 + 4 + 536 + 4 + 446 = 1285。
        var folder = AudioListView.ResolveSplitterDistance(
            null, 1285, AudioListView.AudioListSplitterWidth,
            AudioListView.FolderPaneMinSize, AudioListView.OuterPanel2MinSize(previewCollapsed: false),
            AudioListView.DefaultFolderRatio);
        var innerTotal = 1285 - folder - AudioListView.AudioListSplitterWidth;
        var list = AudioListView.ResolveSplitterDistance(
            null, innerTotal, AudioListView.AudioListSplitterWidth,
            AudioListView.ListPaneMinSize, AudioListView.PreviewPaneMinSize,
            AudioListView.DefaultListRatio);
        var preview = innerTotal - AudioListView.AudioListSplitterWidth - list;

        Assert.Equal(295, folder);
        Assert.Equal(536, list);
        Assert.Equal(446, preview);

        // 従来比率 23/42/35 との差は 1 ポイント未満である（スプリッター幅 8 の分だけずれる）。
        Assert.True(Math.Abs(folder * 100.0 / 1285 - 23) < 1.0);
        Assert.True(Math.Abs(list * 100.0 / 1285 - 42) < 1.0);
        Assert.True(Math.Abs(preview * 100.0 / 1285 - 35) < 1.0);
    }

    [Fact]
    public void RatioFromDistanceMatchesHandCalculation()
    {
        // 利用可能幅は全体からスプリッター幅 4 を引いた値である。
        Assert.Equal(600.0 / 1281.0, AudioListView.RatioFromDistance(600, 1285, 4), 10);
        Assert.Equal(536.0 / 982.0, AudioListView.RatioFromDistance(536, 986, 4), 10);
        // 範囲外の位置は [0, 1] へ寄せる。
        Assert.Equal(0.0, AudioListView.RatioFromDistance(-10, 1285, 4), 10);
        Assert.Equal(1.0, AudioListView.RatioFromDistance(2000, 1285, 4), 10);
        // 利用可能幅が無い場合は 0。
        Assert.Equal(0.0, AudioListView.RatioFromDistance(100, 4, 4), 10);
        Assert.Equal(0.0, AudioListView.RatioFromDistance(100, 0, 4), 10);
    }

    [Fact]
    public void DesiredRatioRestoresPositionAfterClampOnShrink()
    {
        // フォルダーを全体 1285 で 600 へドラッグした場合の希望比率は 600 / 1281。
        var folderRatio = AudioListView.RatioFromDistance(600, 1285, 4);
        Assert.Equal(600, AudioListView.DesiredDistanceFromRatio(folderRatio, 1285, 4));
        Assert.Equal(600, AudioListView.DisplayDistanceFromRatio(folderRatio, 1285, 4, 160, 564));

        // 全体 800 へ縮小: 希望位置 = 796 * 600 / 1281 = 372.83… → 373。
        // 表示位置は上限 800 - 4 - 564 = 232 へ寄せられる。
        // 保存するのは希望位置 373 であり、表示位置 232 で上書きしない。
        Assert.Equal(373, AudioListView.DesiredDistanceFromRatio(folderRatio, 800, 4));
        Assert.Equal(232, AudioListView.DisplayDistanceFromRatio(folderRatio, 800, 4, 160, 564));

        // 全体 1285 へ戻すと希望位置 600 へ復帰する。
        Assert.Equal(600, AudioListView.DisplayDistanceFromRatio(folderRatio, 1285, 4, 160, 564));

        // 一覧を全体 986 で 536 とした場合の希望比率は 536 / 982。
        var listRatio = AudioListView.RatioFromDistance(536, 986, 4);
        // 全体 700: 希望位置 = 696 * 536 / 982 = 379.89… → 380。有効範囲 [320, 456] の内側。
        Assert.Equal(380, AudioListView.DisplayDistanceFromRatio(listRatio, 700, 4, 320, 240));
        Assert.Equal(536, AudioListView.DisplayDistanceFromRatio(listRatio, 986, 4, 320, 240));

        // 既定比率 42/77 で全体 567 へ縮小: 希望位置 = 563 * 42 / 77 = 307.09… → 307。
        // 表示位置は下限 320 へ寄せられる。全体 986 へ戻すと 536 へ復帰する。
        Assert.Equal(307, AudioListView.DesiredDistanceFromRatio(AudioListView.DefaultListRatio, 567, 4));
        Assert.Equal(320, AudioListView.DisplayDistanceFromRatio(AudioListView.DefaultListRatio, 567, 4, 320, 240));
        Assert.Equal(536, AudioListView.DisplayDistanceFromRatio(AudioListView.DefaultListRatio, 986, 4, 320, 240));
    }

    [Fact]
    public void InitialDesiredRatioUsesSavedDistanceOrDefault()
    {
        Assert.Equal(0.23, AudioListView.InitialDesiredRatio(null, 1285, 4, AudioListView.DefaultFolderRatio), 10);
        Assert.Equal(
            300.0 / 1281.0,
            AudioListView.InitialDesiredRatio(300, 1285, 4, AudioListView.DefaultFolderRatio),
            10);
        // 保存値 300 は有効範囲 [160, 717] の内側なので表示位置も 300。
        Assert.Equal(
            300,
            AudioListView.DisplayDistanceFromRatio(
                AudioListView.InitialDesiredRatio(300, 1285, 4, AudioListView.DefaultFolderRatio),
                1285, 4, 160, 564));
        // 保存値 900 は上限 717 へ寄せて表示するが、希望比率は 900 / 1281 のまま保持する。
        Assert.Equal(
            900.0 / 1281.0,
            AudioListView.InitialDesiredRatio(900, 1285, 4, AudioListView.DefaultFolderRatio),
            10);
        Assert.Equal(
            717,
            AudioListView.DisplayDistanceFromRatio(
                AudioListView.InitialDesiredRatio(900, 1285, 4, AudioListView.DefaultFolderRatio),
                1285, 4, 160, 564));
    }

    [Fact]
    public void OuterPanel2MinSizeDependsOnPreviewCollapse()
    {
        // 展開時: 一覧 320 + スプリッター 4 + プレビュー 240 = 564。
        Assert.Equal(564, AudioListView.OuterPanel2MinSize(previewCollapsed: false));
        // 折りたたみ時: 一覧分だけの 320。
        Assert.Equal(320, AudioListView.OuterPanel2MinSize(previewCollapsed: true));
    }

    [Fact]
    public void InitialLayoutMatchesHandCalculationAndKeepsTabOrder()
    {
        RunSta(() =>
        {
            var session = new ProjectSession { Settings = new AppSettings() };
            using var host = new Form { AutoScaleMode = AutoScaleMode.None, ClientSize = new Size(1285, 700) };
            using var view = new AudioListView(session);
            host.Controls.Add(view);
            host.CreateControl();
            host.Show();
            // 表示時のDPIスケーリングで幅が変わる環境があるため、表示後に意図した幅へ戻す。
            host.ClientSize = new Size(1285, 700);
            host.PerformLayout();

            var outer = view.Controls.OfType<SplitContainer>().Single();
            var inner = outer.Panel2.Controls.OfType<SplitContainer>().Single();

            Assert.Equal(1285, outer.Width);
            Assert.Equal(Orientation.Vertical, outer.Orientation);
            Assert.Equal(Orientation.Vertical, inner.Orientation);
            Assert.Equal(4, outer.SplitterWidth);
            Assert.Equal(4, inner.SplitterWidth);
            Assert.Equal(FixedPanel.Panel1, outer.FixedPanel);
            Assert.Equal(FixedPanel.Panel1, inner.FixedPanel);
            Assert.Equal(160, outer.Panel1MinSize);
            Assert.Equal(564, outer.Panel2MinSize);
            Assert.Equal(320, inner.Panel1MinSize);
            Assert.Equal(240, inner.Panel2MinSize);

            // 保存値なしの初期位置: フォルダー 295、一覧 536（手計算は上のテストと同じ）。
            Assert.Equal(295, outer.SplitterDistance);
            Assert.Equal(986, inner.Width);
            Assert.Equal(536, inner.SplitterDistance);
            Assert.False(inner.Panel2Collapsed);

            // タブ移動順は従来どおりフォルダー→一覧→プレビューの操作順である。
            var tabbable = TabbableInOrder(host).ToList();
            int IndexOf(string accessibleName) =>
                tabbable.FindIndex(control => control.AccessibleName == accessibleName);
            Assert.True(IndexOf("素材フォルダー") >= 0);
            Assert.True(IndexOf("素材フォルダー") < IndexOf("素材・音素検索"));
            Assert.True(IndexOf("素材・音素検索") < IndexOf("素材一覧"));
            Assert.True(IndexOf("素材一覧") < IndexOf("ピッチプレビュー"));

            // ウィンドウを広げると希望比率（23/100 と 42/77）を保って再計算される。
            // フォルダー: 1581 * 23 / 100 = 363.63 → 364。
            // 内側全体 1585 - 364 - 4 = 1217。一覧: 1213 * 42 / 77 = 661.64… → 662。
            // プレビュー: 1217 - 4 - 662 = 551。
            host.ClientSize = new Size(1585, 700);
            host.PerformLayout();
            Assert.Equal(364, outer.SplitterDistance);
            Assert.Equal(662, inner.SplitterDistance);
            Assert.Equal(551, inner.Panel2.Width);

            // ウィンドウを縮めると一覧の表示位置は最小値へ寄せられる。
            // フォルダー: 736 * 23 / 100 = 169.28 → 169（有効範囲 [160, 172] の内側）。
            // 内側全体 740 - 169 - 4 = 567。一覧の希望位置は 563 * 42 / 77 = 307.09… → 307 で、
            // 表示位置は下限 320 へ寄せられる。設定には希望位置 307 が入り、320 では上書きされない。
            host.ClientSize = new Size(740, 700);
            host.PerformLayout();
            Assert.Equal(169, outer.SplitterDistance);
            Assert.Equal(320, inner.SplitterDistance);
            Assert.Equal(169, session.Settings.AudioListFolderSplitterDistance);
            Assert.Equal(307, session.Settings.AudioListPreviewSplitterDistance);

            // ウィンドウを戻すと寄せられる前の位置へ復帰する。
            host.ClientSize = new Size(1285, 700);
            host.PerformLayout();
            Assert.Equal(295, outer.SplitterDistance);
            Assert.Equal(536, inner.SplitterDistance);
            Assert.Equal(295, session.Settings.AudioListFolderSplitterDistance);
            Assert.Equal(536, session.Settings.AudioListPreviewSplitterDistance);

            host.Hide();
        });
    }

    [Fact]
    public void RecordedDragDistancesDriveResizeRecomputation()
    {
        RunSta(() =>
        {
            var session = new ProjectSession { Settings = new AppSettings() };
            using var host = new Form { AutoScaleMode = AutoScaleMode.None, ClientSize = new Size(1285, 700) };
            using var view = new AudioListView(session);
            host.Controls.Add(view);
            host.CreateControl();
            host.Show();
            host.PerformLayout();

            var outer = view.Controls.OfType<SplitContainer>().Single();
            var inner = outer.Panel2.Controls.OfType<SplitContainer>().Single();

            // ドラッグ位置の記録は希望比率と設定の希望位置を更新する。
            // フォルダー比率 310 / 1281、一覧比率 410 / 982（内側全体 986）。
            view.RecordFolderSplitterDistance(310, 1285);
            view.RecordPreviewSplitterDistance(410, 986);
            Assert.Equal(310, session.Settings.AudioListFolderSplitterDistance);
            Assert.Equal(410, session.Settings.AudioListPreviewSplitterDistance);

            // 広げると記録した比率で再計算される。
            // フォルダー: 1581 * 310 / 1281 = 382.60… → 383。
            // 内側全体 1585 - 383 - 4 = 1198。一覧: 1194 * 410 / 982 = 498.51… → 499。
            host.ClientSize = new Size(1585, 700);
            host.PerformLayout();
            Assert.Equal(383, outer.SplitterDistance);
            Assert.Equal(499, inner.SplitterDistance);
            Assert.Equal(383, session.Settings.AudioListFolderSplitterDistance);
            Assert.Equal(499, session.Settings.AudioListPreviewSplitterDistance);

            // 戻すとフォルダーは 310、一覧は内側全体 971 に対して
            // 967 * 410 / 982 = 403.74… → 404 となり、比率が保たれる。
            host.ClientSize = new Size(1285, 700);
            host.PerformLayout();
            Assert.Equal(310, outer.SplitterDistance);
            Assert.Equal(404, inner.SplitterDistance);

            host.Hide();
        });
    }

    [Fact]
    public void SavedDistancesRestoreAndPreviewCollapseKeepsPosition()
    {
        RunSta(() =>
        {
            var session = new ProjectSession
            {
                Settings = new AppSettings
                {
                    AudioListFolderSplitterDistance = 300,
                    AudioListPreviewSplitterDistance = 400,
                    CollapseAudioPreviewPane = true
                }
            };
            using var host = new Form { AutoScaleMode = AutoScaleMode.None, ClientSize = new Size(1285, 700) };
            using var view = new AudioListView(session);
            host.Controls.Add(view);
            host.CreateControl();
            host.Show();
            // 表示時のDPIスケーリングで幅が変わる環境があるため、表示後に意図した幅へ戻す。
            host.ClientSize = new Size(1285, 700);
            host.PerformLayout();

            var outer = view.Controls.OfType<SplitContainer>().Single();
            var inner = outer.Panel2.Controls.OfType<SplitContainer>().Single();
            var pitchPreview = Descendants(host).OfType<AudioPitchPreviewPanel>().Single();

            // 折りたたみ開始: フォルダーは保存値 300（有効範囲 [160, 961] の内側）。
            // 外側 Panel2 の最小幅は一覧分だけの 320、プレビューは非表示である。
            Assert.Equal(300, outer.SplitterDistance);
            Assert.Equal(320, outer.Panel2MinSize);
            Assert.True(inner.Panel2Collapsed);
            Assert.False(pitchPreview.Visible);

            // 展開: 外側 Panel2 の最小幅は 564 へ戻り、フォルダー 300 は維持される。
            // 内側全体 1285 - 300 - 4 = 981。一覧は保存値 400（有効範囲 [320, 737] の内側）。
            session.Settings.CollapseAudioPreviewPane = false;
            view.ApplyAudioListPreviewCollapseState();
            host.PerformLayout();
            Assert.False(inner.Panel2Collapsed);
            Assert.Equal(564, outer.Panel2MinSize);
            Assert.Equal(300, outer.SplitterDistance);
            Assert.Equal(981, inner.Width);
            Assert.Equal(400, inner.SplitterDistance);
            Assert.Equal(320, inner.Panel1MinSize);
            Assert.Equal(240, inner.Panel2MinSize);
            Assert.True(pitchPreview.Visible);

            // 再び折りたたんで展開しても、一覧の位置 400 が復元される。
            session.Settings.CollapseAudioPreviewPane = true;
            view.ApplyAudioListPreviewCollapseState();
            host.PerformLayout();
            Assert.True(inner.Panel2Collapsed);
            Assert.Equal(320, outer.Panel2MinSize);
            Assert.Equal(300, outer.SplitterDistance);

            session.Settings.CollapseAudioPreviewPane = false;
            view.ApplyAudioListPreviewCollapseState();
            host.PerformLayout();
            Assert.False(inner.Panel2Collapsed);
            Assert.Equal(400, inner.SplitterDistance);

            // 折りたたんだまま広げてから展開しても、希望比率で再計算される。
            // フォルダー比率 300 / 1281: 1581 * 300 / 1281 = 370.26… → 370。
            // 内側全体 1585 - 370 - 4 = 1211。一覧比率は内側全体 981 の利用可能幅 977 に対する
            // 400 / 977: 1207 * 400 / 977 = 494.17… → 494。
            session.Settings.CollapseAudioPreviewPane = true;
            view.ApplyAudioListPreviewCollapseState();
            host.ClientSize = new Size(1585, 700);
            host.PerformLayout();
            Assert.True(inner.Panel2Collapsed);
            Assert.Equal(370, outer.SplitterDistance);

            session.Settings.CollapseAudioPreviewPane = false;
            view.ApplyAudioListPreviewCollapseState();
            host.PerformLayout();
            Assert.False(inner.Panel2Collapsed);
            Assert.Equal(564, outer.Panel2MinSize);
            Assert.Equal(370, outer.SplitterDistance);
            Assert.Equal(494, inner.SplitterDistance);

            // 元の幅へ戻すと保存値どおりの位置へ復帰する。
            host.ClientSize = new Size(1285, 700);
            host.PerformLayout();
            Assert.Equal(300, outer.SplitterDistance);
            Assert.Equal(400, inner.SplitterDistance);

            host.Hide();
        });
    }

    [Fact]
    public void SmallHostDefersSplitterInitializationWithoutThrowing()
    {
        RunSta(() =>
        {
            // 全体 600 は最小値の合計 160 + 4 + 564 = 728 を下回るため、
            // 最小サイズの設定は保留され、例外なく表示できる。
            var session = new ProjectSession { Settings = new AppSettings() };
            using var host = new Form { ClientSize = new Size(600, 500) };
            using var view = new AudioListView(session);
            host.Controls.Add(view);
            host.CreateControl();
            host.Show();
            host.PerformLayout();

            var outer = view.Controls.OfType<SplitContainer>().Single();
            var inner = outer.Panel2.Controls.OfType<SplitContainer>().Single();
            Assert.True(outer.Panel1MinSize < AudioListView.FolderPaneMinSize);
            Assert.False(inner.Panel2Collapsed);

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

    private static IEnumerable<Control> Descendants(Control root)
    {
        foreach (Control child in root.Controls)
        {
            yield return child;
            foreach (var descendant in Descendants(child))
                yield return descendant;
        }
    }

    /// <summary>WinForms のタブ移動と同じく、コンテナごとに TabIndex 順で深さ優先に辿る。</summary>
    private static IEnumerable<Control> TabbableInOrder(Control root)
    {
        foreach (var child in root.Controls.Cast<Control>().OrderBy(control => control.TabIndex))
        {
            if (!child.Visible || !child.Enabled)
                continue;
            if (child.TabStop)
                yield return child;
            foreach (var descendant in TabbableInOrder(child))
                yield return descendant;
        }
    }
}
