using System.ComponentModel;
using System.Drawing.Imaging;
using System.Reflection;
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

    [Fact]
    public void SetCustomIconKeepsNewIconAfterUpdateBadgeWhenModelUpdatedFirst()
    {
        // バグ A の回帰テスト: モデルを先に更新してから SetCustomIcon を呼ぶ順序では、
        // 直後の UpdateBadge でも新アイコンが残る。逆の順序（修正前）では EnsureBadgeImages が
        // 渡した画像を即破棄して既定アイコンへ戻るため、このテストは失敗する。
        RunSta(() =>
        {
            string? iconData = null;
            var (controller, host, picture) = BuildControllerWithHost(() => iconData, () => null);
            try
            {
                iconData = CreateSolidColorPngBase64(Color.Orange);
                using (var loaded = new Bitmap(32, 32, PixelFormat.Format32bppArgb))
                {
                    using (var graphics = Graphics.FromImage(loaded))
                        graphics.Clear(Color.Orange);
                    controller.SetCustomIcon(
                        MainNavigationController.ComputeCustomIconKey(iconData, null),
                        loaded);
                }
                controller.UpdateBadge();
                Assert.NotNull(picture.Image);
                Assert.True(IsOrange(CenterPixel(picture.Image!)), "SetCustomIcon 直後の UpdateBadge でカスタムアイコンが残っていない");

                // プロジェクト B（アイコンなし）へ切り替えると既定の波形アイコンへ戻る。
                iconData = null;
                controller.UpdateBadge();
                Assert.NotNull(picture.Image);
                Assert.False(IsOrange(CenterPixel(picture.Image!)));

                // プロジェクト A へ戻すと再びカスタムアイコンになる。
                iconData = CreateSolidColorPngBase64(Color.Orange);
                controller.UpdateBadge();
                Assert.NotNull(picture.Image);
                Assert.True(IsOrange(CenterPixel(picture.Image!)), "プロジェクト A へ戻したときにカスタムアイコンが表示されない");
            }
            finally
            {
                controller.Dispose();
                host.Dispose();
            }
        });
    }


    [Fact]
    public void ResetCustomIconReturnsToDefaultIconAndDisablesResetMenuItem()
    {
        // S-1（点検報告）: リセット後の null 化のテスト。MainForm の UI 経路は既存テストの
        // 対象外のため、コントローラーレベルで代替する。Base64 ありの状態でプロバイダーを
        // 両方 null にし、RegenerateImages() を呼ぶと既定の波形アイコンへ戻り、
        // リセットメニュー項目が無効になる。
        RunSta(() =>
        {
            string? iconData = CreateSolidColorPngBase64(Color.Orange);
            string? iconPath = null;
            var (controller, host, picture) = BuildControllerWithHost(
                () => iconData,
                () => iconPath,
                setCustomIconRequested: () => { },
                resetCustomIconRequested: () => { });
            try
            {
                controller.UpdateBadge();
                Assert.NotNull(picture.Image);
                Assert.True(IsOrange(CenterPixel(picture.Image!)), "カスタムアイコンが表示されない");

                // アイコン設定中はリセットメニュー項目が有効である。
                var menu = picture.ContextMenuStrip;
                Assert.NotNull(menu);
                var resetItem = menu!.Items.Cast<ToolStripItem>().Single(item => item.Text == "アイコン画像をリセット");
                RaiseContextMenuOpening(menu);
                Assert.True(resetItem.Enabled);

                // リセットを再現する: 両方のプロバイダーを null にして RegenerateImages() を呼ぶ。
                iconData = null;
                iconPath = null;
                controller.RegenerateImages();
                Assert.NotNull(picture.Image);
                Assert.False(IsOrange(CenterPixel(picture.Image!)), "リセット後に既定の波形アイコンへ戻っていない");

                // リセット後はリセットメニュー項目が無効になる。
                RaiseContextMenuOpening(menu);
                Assert.False(resetItem.Enabled);
            }
            finally
            {
                controller.Dispose();
                host.Dispose();
            }
        });
    }


    [Fact]
    public void SetCustomIconWithStaleProviderDiscardsPassedImage()
    {
        // バグ A の負のケース: SetCustomIcon を呼んだ時点でプロバイダーがまだ旧値だと、
        // SetCustomIcon 直後の UpdateBadge がキー不一致を見て渡した画像を破棄し、
        // 表示は既定アイコンへ戻る。モデルを先に更新する正しい順序では起きない。
        // 注意: 点検報告の字面どおり「プロバイダーを新データへ切り替えて UpdateBadge を
        // 呼んでも既定アイコンへ戻る」ではない。EnsureBadgeImages は内部の UpdateBadge で
        // キャッシュキーを旧キー（null）へ戻しているため、次の UpdateBadge では
        // プロバイダーの新データから再読み込みしてカスタムアイコンが復活する。
        // 旧順序の実害は、設定直後の表示が既定アイコンへ戻ることと、渡したビットマップが
        // 破棄されて再読み込み（二重デコード）が起きることである。
        RunSta(() =>
        {
            string? iconData = null;
            var (controller, host, picture) = BuildControllerWithHost(() => iconData, () => null);
            try
            {
                controller.UpdateBadge();
                Assert.NotNull(picture.Image);
                Assert.False(IsOrange(CenterPixel(picture.Image!)));
                Assert.False(IsBlue(CenterPixel(picture.Image!)));

                // 旧順序を再現する: プロバイダーは旧値（null）のまま、新しい Base64 から
                // 求めたキーと青いビットマップを渡す。
                var newData = CreateSolidColorPngBase64(Color.Orange);
                using (var loaded = new Bitmap(32, 32, PixelFormat.Format32bppArgb))
                {
                    using (var graphics = Graphics.FromImage(loaded))
                        graphics.Clear(Color.Blue);
                    controller.SetCustomIcon(
                        MainNavigationController.ComputeCustomIconKey(newData, null),
                        loaded);
                }
                // 直後の表示は既定アイコンへ戻り、渡した青い画像は残っていない。
                Assert.NotNull(picture.Image);
                Assert.False(IsBlue(CenterPixel(picture.Image!)), "旧順序でも渡した画像が残っている");
                Assert.False(IsOrange(CenterPixel(picture.Image!)));

                // モデル更新の再現: プロバイダーを新データへ切り替えるが、UpdateBadge を
                // 呼ばなければ表示は既定アイコンのままである（旧順序の最終状態）。
                iconData = newData;
                Assert.NotNull(picture.Image);
                Assert.False(IsOrange(CenterPixel(picture.Image!)), "UpdateBadge を呼んでいないのに表示が変わっている");

                // 次の UpdateBadge ではプロバイダーの新データから再読み込みされ、
                // カスタムアイコンが復活する（渡した青いビットマップではなく橙色のデータ）。
                controller.UpdateBadge();
                Assert.NotNull(picture.Image);
                Assert.True(IsOrange(CenterPixel(picture.Image!)), "次の UpdateBadge でプロバイダーの新データから復活しない");
            }
            finally
            {
                controller.Dispose();
                host.Dispose();
            }
        });
    }

    [Fact]
    public void CorruptedCustomIconBase64FallsBackToDefaultIcon()
    {
        RunSta(() =>
        {
            string? iconData = "!!!not-base64!!!";
            var (controller, host, picture) = BuildControllerWithHost(() => iconData, () => null);
            try
            {
                controller.UpdateBadge();
                Assert.NotNull(picture.Image);
                Assert.False(IsOrange(CenterPixel(picture.Image!)));

                // 長さ上限を超えるデータも既定アイコンへ落ちる。
                iconData = new string('A', MainNavigationController.MaxCustomIconBase64Length + 1);
                controller.UpdateBadge();
                Assert.NotNull(picture.Image);
                Assert.False(IsOrange(CenterPixel(picture.Image!)));
            }
            finally
            {
                controller.Dispose();
                host.Dispose();
            }
        });
    }

    [Fact]
    public void CustomIconPathFallbackLoadsLegacyIconFile()
    {
        RunSta(() =>
        {
            var directory = Directory.CreateDirectory(
                Path.Combine(Path.GetTempPath(), "otoshelf-icon-fallback-" + Guid.NewGuid().ToString("N")));
            try
            {
                var iconPath = Path.Combine(directory.FullName, "icon.png");
                using (var source = new Bitmap(32, 32, PixelFormat.Format32bppArgb))
                {
                    using (var graphics = Graphics.FromImage(source))
                        graphics.Clear(Color.Blue);
                    source.Save(iconPath, ImageFormat.Png);
                }

                string? path = iconPath;
                var (controller, host, picture) = BuildControllerWithHost(() => null, () => path);
                try
                {
                    controller.UpdateBadge();
                    Assert.NotNull(picture.Image);
                    var center = CenterPixel(picture.Image!);
                    Assert.True(center.B > 200 && center.R < 50, $"互換フォールバックで青いアイコンが表示されない: {center}");
                }
                finally
                {
                    controller.Dispose();
                    host.Dispose();
                }
            }
            finally
            {
                directory.Delete(recursive: true);
            }
        });
    }


    [Fact]
    public void CustomIconPathKeyIgnoresCaseDifference()
    {
        // S-3（点検報告）: パス由来のキャッシュキーは大文字・小文字を正規化するため、
        // プロバイダーが同じパスを大文字・小文字違いで返しても画像は作り直されない。
        RunSta(() =>
        {
            var directory = Directory.CreateDirectory(
                Path.Combine(Path.GetTempPath(), "otoshelf-icon-case-" + Guid.NewGuid().ToString("N")));
            try
            {
                var iconPath = Path.Combine(directory.FullName, "icon.png");
                using (var source = new Bitmap(32, 32, PixelFormat.Format32bppArgb))
                {
                    using (var graphics = Graphics.FromImage(source))
                        graphics.Clear(Color.Blue);
                    source.Save(iconPath, ImageFormat.Png);
                }

                string? path = iconPath;
                var (controller, host, picture) = BuildControllerWithHost(() => null, () => path);
                try
                {
                    controller.UpdateBadge();
                    Assert.NotNull(picture.Image);
                    var center = CenterPixel(picture.Image!);
                    Assert.True(center.B > 200 && center.R < 50, $"互換フォールバックで青いアイコンが表示されない: {center}");
                    var firstImage = picture.Image;

                    // 同じパスを大文字・小文字違いで返しても、画像は作り直されない。
                    path = iconPath.ToUpperInvariant();
                    controller.UpdateBadge();
                    Assert.NotNull(picture.Image);
                    Assert.Same(firstImage, picture.Image);
                    var after = CenterPixel(picture.Image!);
                    Assert.True(after.B > 200 && after.R < 50, $"大文字・小文字違いのパスで青いアイコンが表示されない: {after}");
                }
                finally
                {
                    controller.Dispose();
                    host.Dispose();
                }
            }
            finally
            {
                directory.Delete(recursive: true);
            }
        });
    }

    private static (MainNavigationController Controller, Form Host, PictureBox Picture) BuildControllerWithHost(
        Func<string?> iconDataProvider, Func<string?> iconPathProvider,
        Action? setCustomIconRequested = null, Action? resetCustomIconRequested = null)
    {
        var workArea = new Panel();
        var pages = new[] { new Panel(), new Panel(), new Panel() };
        foreach (var page in pages)
            workArea.Controls.Add(page);
        var controller = new MainNavigationController(
            workArea,
            pages[0],
            pages[1],
            pages[2],
            new MainNavigationCallbacks(
                CommitLyricEdit: () => { },
                RefreshPlaybackPositionForPage: _ => { },
                RefreshCutPage: () => { },
                RefreshLyricPageIfNeeded: () => { },
                RefreshListPageIfNeeded: () => { },
                NavDragFilePath: () => @"C:\dummy\sample.wav",
                SelectedEntry: () => null,
                EnsureClipForDrag: _ => { },
                PhonemeExists: _ => false,
                PushUndo: () => { },
                SetUseCount: _ => { },
                MarkProjectDirty: () => { },
                ApplyFilter: () => { },
                SetStatus: _ => { },
                SetInternalDrag: _ => { },
                CustomIconPathProvider: iconPathProvider,
                CustomIconDataProvider: iconDataProvider,
                SetCustomIconRequested: setCustomIconRequested,
                ResetCustomIconRequested: resetCustomIconRequested));
        var host = new Form();
        var navPanel = controller.BuildNavigationPanel();
        host.Controls.Add(workArea);
        host.Controls.Add(navPanel);
        host.CreateControl();
        var picture = navPanel.Controls.OfType<PictureBox>().Single();
        return (controller, host, picture);
    }

    private static string CreateSolidColorPngBase64(Color color, int width = 32, int height = 32)
    {
        using var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(bitmap))
            graphics.Clear(color);
        using var stream = new MemoryStream();
        bitmap.Save(stream, ImageFormat.Png);
        return Convert.ToBase64String(stream.ToArray());
    }

    private static Color CenterPixel(Image image)
    {
        using var copy = new Bitmap(image);
        return copy.GetPixel(copy.Width / 2, copy.Height / 2);
    }

    private static bool IsOrange(Color color) =>
        color.R > 200 && color.G is > 100 and < 200 && color.B < 50;

    private static bool IsBlue(Color color) =>
        color.B > 200 && color.R < 50;

    /// <summary>ContextMenuStrip の Opening イベントを、メニューを表示せずに発火させる。メニュー項目の Enabled 更新を確認するため。</summary>
    private static void RaiseContextMenuOpening(ContextMenuStrip menu)
    {
        var onOpening = typeof(ToolStripDropDown).GetMethod("OnOpening", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(onOpening);
        var args = new CancelEventArgs();
        onOpening.Invoke(menu, new object[] { args });
        Assert.False(args.Cancel);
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
