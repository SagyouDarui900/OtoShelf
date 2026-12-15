using System.Reflection;
using OtoShelf;
using OtoShelf.Models;

namespace OtoShelf.Tests;

/// <summary>
/// UIフォントサイズ変更（9→14→9 の往復）と、フォント連動寸法のテスト。
/// 期待値は基本サイズ9を基準とする手計算に基づく。
/// </summary>
[Collection("UI")]
public sealed class FontScalingTests
{
    [Fact]
    public void FontSizeRoundTripDoesNotDoubleApplyDelta()
    {
        RunSta(() =>
        {
            var previous = UiTheme.SetBaseFontSize(9);
            try
            {
                using var form = new Form { Font = UiTheme.CreateFont() };
                // 明示フォント（基本-1 = 8pt）と、親へ追従するラベル。
                var explicitLabel = new Label { Font = UiTheme.CreateFont(-1f) };
                var ambientLabel = new Label();
                form.Controls.Add(explicitLabel);
                form.Controls.Add(ambientLabel);

                Assert.Equal(9f, form.Font.Size);
                Assert.Equal(8f, explicitLabel.Font.Size);
                Assert.Equal(9f, ambientLabel.Font.Size);

                // 9→14: delta は +5。フォームは14（19にならない）、明示は13、追従は14。
                ApplyDeltaLikeMainForm(form, 14);
                Assert.Equal(14f, form.Font.Size);
                Assert.Equal(13f, explicitLabel.Font.Size);
                Assert.Equal(14f, ambientLabel.Font.Size);

                // 14→9: delta は -5。フォームは9（6にならない）、明示は8、追従は9。
                ApplyDeltaLikeMainForm(form, 9);
                Assert.Equal(9f, form.Font.Size);
                Assert.Equal(8f, explicitLabel.Font.Size);
                Assert.Equal(9f, ambientLabel.Font.Size);
            }
            finally
            {
                UiTheme.SetBaseFontSize(previous);
            }
        });
    }

    [Fact]
    public void MainFormFontSizeRoundTripRestoresSizes()
    {
        RunSta(() =>
        {
            var previous = UiTheme.BaseFontSize;
            try
            {
                using var form = new MainForm();
                form.AutoScaleMode = AutoScaleMode.None;
                form.CreateControl();
                var session = (ProjectSession)typeof(MainForm)
                    .GetField("session", BindingFlags.NonPublic | BindingFlags.Instance)!
                    .GetValue(form)!;
                var applyUiFontSize = typeof(MainForm)
                    .GetMethod("ApplyUiFontSize", BindingFlags.NonPublic | BindingFlags.Instance)!;

                // ナビ部品は MainNavigationController へ分離済みのため、そちらから取る。
                var navigation = GetField<object>(form, "navigation");
                var navButton = GetField<Button>(navigation, "cutNavButton");
                var navFileLabel = GetField<Label>(navigation, "navFileLabel");
                var statusLabel = GetField<Label>(form, "status");

                // 9へ正規化する（構築時の基本サイズによらず9になる）。
                session.Settings.UiFontSize = 9;
                applyUiFontSize.Invoke(form, null);
                Assert.Equal(9f, form.Font.Size);
                Assert.Equal(9f, navButton.Font.Size);
                Assert.Equal(8f, navFileLabel.Font.Size); // 基本-1
                Assert.Equal(9f, statusLabel.Font.Size);

                // 9→14: 継承コントロールが19ptにならない。
                session.Settings.UiFontSize = 14;
                applyUiFontSize.Invoke(form, null);
                Assert.Equal(14f, form.Font.Size);
                Assert.Equal(14f, navButton.Font.Size);
                Assert.Equal(13f, navFileLabel.Font.Size);
                Assert.Equal(14f, statusLabel.Font.Size);

                // 14→9: 6ptにならず9へ戻る。
                session.Settings.UiFontSize = 9;
                applyUiFontSize.Invoke(form, null);
                Assert.Equal(9f, form.Font.Size);
                Assert.Equal(9f, navButton.Font.Size);
                Assert.Equal(8f, navFileLabel.Font.Size);
                Assert.Equal(9f, statusLabel.Font.Size);
            }
            finally
            {
                UiTheme.SetBaseFontSize(previous);
            }
        });
    }

    [Fact]
    public void WaveformPanelBadgeFontCacheIsNulledNotDisposedOnFontChange()
    {
        RunSta(() =>
        {
            using var panel = new OtoShelf.Audio.WaveformPanel();
            var cachedBadgeFont = typeof(OtoShelf.Audio.WaveformPanel)
                .GetField("cachedBadgeFont", BindingFlags.NonPublic | BindingFlags.Instance)!;

            var font = UiTheme.CreateFont();
            var fontSize = font.Size;
            panel.Font = font;
            cachedBadgeFont.SetValue(panel, font);
            Assert.Same(font, cachedBadgeFont.GetValue(panel));

            // フォント変更で参照は null化されるが、親フォント自体は破棄されない。
            panel.Font = UiTheme.CreateFont(1f);
            Assert.Null(cachedBadgeFont.GetValue(panel));
            Assert.Equal(fontSize, font.Size);
            font.Dispose();
        });
    }

    // 期待値は 基準寸法 * フォントサイズ / 9（四捨五入、AwayFromZero）から手計算した。
    [InlineData(115, 9.0, 115)]
    [InlineData(115, 14.0, 179)] // 115*14/9 = 178.88 → 179
    [InlineData(115, 12.0, 153)] // 115*12/9 = 153.33 → 153
    [InlineData(38, 14.0, 59)] // 38*14/9 = 59.11 → 59
    [InlineData(26, 14.0, 40)] // 26*14/9 = 40.44 → 40
    [InlineData(24, 14.0, 37)] // 24*14/9 = 37.33 → 37
    [InlineData(82, 14.0, 128)] // 82*14/9 = 127.55 → 128
    [InlineData(44, 14.0, 68)] // 44*14/9 = 68.44 → 68
    [InlineData(62, 14.0, 96)] // 62*14/9 = 96.44 → 96
    [InlineData(115, 20.0, 179)] // フォントは14で止まる
    [InlineData(115, 5.0, 115)] // フォントは9で止まる
    [InlineData(115, double.NaN, 115)] // 不正値は既定9
    [InlineData(0, 14.0, 0)]
    [Theory]
    public void ScaleDimensionMatchesHandCalculation(int baseDimension, double fontSize, int expected) =>
        Assert.Equal(expected, UiTheme.ScaleDimension(baseDimension, fontSize));

    [Theory]
    [InlineData(9.0, 115, 38, 24, 26, 82)]
    [InlineData(14.0, 179, 59, 37, 40, 128)]
    public void NavDimensionsMatchHandCalculation(
        double fontSize, int navWidth, int navButtonHeight, int navFileLabelHeight, int statusBarHeight, int navIconHeight)
    {
        var dimensions = MainNavigationLayout.ComputeNavDimensions(fontSize);
        Assert.Equal(navWidth, dimensions.NavWidth);
        Assert.Equal(navButtonHeight, dimensions.NavButtonHeight);
        Assert.Equal(navFileLabelHeight, dimensions.NavFileLabelHeight);
        Assert.Equal(statusBarHeight, dimensions.StatusBarHeight);
        Assert.Equal(navIconHeight, dimensions.NavIconHeight);
    }

    [Theory]
    // フォント9: 従来値（幅96、高さ52+20+4=76、中心30、バー幅4、間隔3、文字上端52、文字高さ20）。
    [InlineData(9.0, 17, 96, 76, 30, 4, 3, 52, 20)]
    // フォント14: 幅149（149.33）、文字上端81（80.88）、文字高さ31（31.11）、高さ81+31+6=118、中心47（46.66）、バー幅6（6.22）、間隔5（4.66）。
    [InlineData(14.0, 26, 149, 118, 47, 6, 5, 81, 31)]
    // 実測40が計算31を上回る場合は実測を使う。高さ81+40+6=127。
    [InlineData(14.0, 40, 149, 127, 47, 6, 5, 81, 40)]
    // フォント9で実測25: 文字高さ25、高さ52+25+4=81。
    [InlineData(9.0, 25, 96, 81, 30, 4, 3, 52, 25)]
    public void NavWaveImageLayoutMatchesHandCalculation(
        double fontSize, int measuredTextHeight,
        int width, int height, int barCenterY, int barWidth, int barGap, int textTop, int textHeight)
    {
        var layout = MainNavigationLayout.ComputeNavWaveImageLayout(fontSize, measuredTextHeight);
        Assert.Equal(width, layout.Width);
        Assert.Equal(height, layout.Height);
        Assert.Equal(barCenterY, layout.BarCenterY);
        Assert.Equal(barWidth, layout.BarWidth);
        Assert.Equal(barGap, layout.BarGap);
        Assert.Equal(textTop, layout.TextTop);
        Assert.Equal(textHeight, layout.TextHeight);
    }

    // 列幅の期待値は 基準幅 * フォントサイズ / 9（四捨五入、AwayFromZero）から手計算した。
    [InlineData(160, 9.0, 160)]
    [InlineData(160, 14.0, 249)] // 160*14/9 = 248.88 → 249（素材名）
    [InlineData(48, 14.0, 75)] // 48*14/9 = 74.66 → 75（形式）
    [InlineData(55, 14.0, 86)] // 55*14/9 = 85.55 → 86（Hz）
    [InlineData(30, 14.0, 47)] // 30*14/9 = 46.66 → 47（★）
    [InlineData(170, 14.0, 264)] // 170*14/9 = 264.44 → 264（状態）
    [InlineData(125, 12.0, 167)] // 125*12/9 = 166.66 → 167（波形）
    [InlineData(160, 20.0, 249)] // フォントは14で止まる
    [InlineData(160, 5.0, 160)] // フォントは9で止まる
    [InlineData(160, double.NaN, 160)] // 不正値は既定9
    [InlineData(10, 9.0, 20)] // 幅の下限20で止まる
    [InlineData(10, 14.0, 20)] // 10*14/9 = 15.55 → 16、下限20で止まる
    [Theory]
    public void AudioListScaledColumnWidthMatchesHandCalculation(int baseWidth, double fontSize, int expected) =>
        Assert.Equal(expected, AudioListView.ComputeScaledColumnWidth(baseWidth, fontSize));

    [Theory]
    [InlineData(false, 9.0, 44)]
    [InlineData(false, 14.0, 68)]
    [InlineData(true, 9.0, 62)]
    [InlineData(true, 14.0, 96)]
    public void SummaryLabelHeightMatchesHandCalculation(bool hasComparison, double fontSize, int expected) =>
        Assert.Equal(expected, CharacterAnalyticsDialog.ComputeSummaryLabelHeight(hasComparison, fontSize));

    [Fact]
    public void MainFormDimensionsFollowFontSizeAndNavImageRegenerates()
    {
        RunSta(() =>
        {
            var previous = UiTheme.BaseFontSize;
            try
            {
                using var form = new MainForm();
                form.AutoScaleMode = AutoScaleMode.None;
                form.CreateControl();
                var session = GetField<ProjectSession>(form, "session");
                var applyUiFontSize = typeof(MainForm)
                    .GetMethod("ApplyUiFontSize", BindingFlags.NonPublic | BindingFlags.Instance)!;
                // ナビ部品は MainNavigationController へ分離済みのため、そちらから取る。
                var navigation = GetField<object>(form, "navigation");
                var navigationPanel = GetField<Panel>(navigation, "navigationPanel");
                var statusPanel = GetField<Panel>(form, "statusPanel");
                var navButton = GetField<Button>(navigation, "cutNavButton");
                var navFileLabel = GetField<Label>(navigation, "navFileLabel");
                var statusLabel = GetField<Label>(form, "status");
                var navIcon = GetField<PictureBox>(navigation, "navIcon");

                session.Settings.UiFontSize = 9;
                applyUiFontSize.Invoke(form, null);
                form.PerformLayout();
                Assert.Equal(115, navigationPanel.Width);
                Assert.Equal(38, navButton.Height);
                Assert.Equal(24, navFileLabel.Height);
                Assert.Equal(26, statusPanel.Height);
                Assert.True(statusLabel.AutoEllipsis);
                Assert.Equal(96, navIcon.Image!.Width);
                using (var font = UiTheme.CreateFont(1f, FontStyle.Bold))
                {
                    var expectedLayout = MainNavigationLayout.ComputeNavWaveImageLayout(
                        9, TextRenderer.MeasureText(".wav", font).Height);
                    Assert.Equal(expectedLayout.Height, navIcon.Image.Height);
                    // アイコン高さは従来82と、画像高さ+6の大きい方になる。
                    Assert.Equal(Math.Max(82, expectedLayout.Height + 6), navIcon.Height);
                }

                // 14では比例値になり、ナビ画像は作り直されて文字領域が広がる。
                session.Settings.UiFontSize = 14;
                applyUiFontSize.Invoke(form, null);
                form.PerformLayout();
                Assert.Equal(179, navigationPanel.Width);
                Assert.Equal(59, navButton.Height);
                Assert.Equal(37, navFileLabel.Height);
                Assert.Equal(40, statusPanel.Height);
                Assert.Equal(149, navIcon.Image!.Width);
                using (var font = UiTheme.CreateFont(1f, FontStyle.Bold))
                {
                    var expectedLayout = MainNavigationLayout.ComputeNavWaveImageLayout(
                        14, TextRenderer.MeasureText(".wav", font).Height);
                    Assert.Equal(expectedLayout.Height, navIcon.Image.Height);
                    Assert.True(navIcon.Height >= navIcon.Image.Height);
                }

                // 9へ戻すと従来値へ戻る。
                session.Settings.UiFontSize = 9;
                applyUiFontSize.Invoke(form, null);
                form.PerformLayout();
                Assert.Equal(115, navigationPanel.Width);
                Assert.Equal(38, navButton.Height);
                Assert.Equal(24, navFileLabel.Height);
                Assert.Equal(26, statusPanel.Height);
                Assert.Equal(96, navIcon.Image!.Width);
            }
            finally
            {
                UiTheme.SetBaseFontSize(previous);
            }
        });
    }

    [Fact]
    public void AudioListColumnWidthsFollowFontSizeAndKeepManualWidths()
    {
        RunSta(() =>
        {
            var session = new ProjectSession();
            using var host = new Form { AutoScaleMode = AutoScaleMode.None, ClientSize = new Size(1100, 700) };
            var view = new AudioListView(session);
            host.Controls.Add(view);
            host.CreateControl();
            host.Show();
            host.ClientSize = new Size(1100, 700);
            host.PerformLayout();

            var listView = Descendants(host).OfType<ListView>().Single();
            var nameColumn = listView.Columns.Cast<ColumnHeader>().Single(column => column.Text == "素材名");
            var statusColumn = listView.Columns.Cast<ColumnHeader>().Single(column => column.Text == "状態");
            var starColumn = listView.Columns.Cast<ColumnHeader>().Single(column => column.Text == "★");
            var previewHeader = GetField<Panel>(view, "previewHeaderPanel");
            var previewStatus = GetField<Label>(view, "audioPreviewStatus");

            // フォント9pt相当では基準幅（160 / 170 / 30）と従来の高さ（30 / 26）。
            Assert.Equal(160, nameColumn.Width);
            Assert.Equal(170, statusColumn.Width);
            Assert.Equal(30, starColumn.Width);
            Assert.Equal(30, previewHeader.Height);
            Assert.Equal(26, previewStatus.Height);

            // フォント14pt: 160→249、170→264、30→47、高さ30→47、26→40。
            view.Font = new Font(view.Font.FontFamily, 14f);
            Assert.Equal(249, nameColumn.Width);
            Assert.Equal(264, statusColumn.Width);
            Assert.Equal(47, starColumn.Width);
            Assert.Equal(47, previewHeader.Height);
            Assert.Equal(40, previewStatus.Height);

            // 手で変えた列幅はフォント変更で上書きされない。
            nameColumn.Width = 300;
            view.Font = new Font(view.Font.FontFamily, 9f);
            Assert.Equal(300, nameColumn.Width);
            Assert.Equal(170, statusColumn.Width);
            Assert.Equal(30, starColumn.Width);
            Assert.Equal(30, previewHeader.Height);
            Assert.Equal(26, previewStatus.Height);
            host.Hide();
        });
    }

    [Fact]
    public void CharacterAnalyticsDialogScalesSummaryLabelsAndGrid()
    {
        RunSta(() =>
        {
            var previous = UiTheme.SetBaseFontSize(14);
            try
            {
                using var dialog = new CharacterAnalyticsDialog(new OnsoProject());
                dialog.AutoScaleMode = AutoScaleMode.None;
                dialog.CreateControl();

                // 要約ラベルは44→68、BPMグリッドは152→236、音源コンボは220→342。
                var summaryLabels = Descendants(dialog).OfType<Label>()
                    .Where(label => label.Text.StartsWith("対象音素", StringComparison.Ordinal))
                    .ToArray();
                Assert.Equal(2, summaryLabels.Length);
                Assert.All(summaryLabels, label => Assert.Equal(68, label.Height));
                var grid = Descendants(dialog).OfType<DataGridView>().Single();
                Assert.Equal(236, grid.Height);
                var sourceBox = Descendants(dialog).OfType<ComboBox>()
                    .Single(box => box.Items.Cast<object>().Any(item => item.ToString() == "すべての音源"));
                Assert.Equal(342, sourceBox.Width);
            }
            finally
            {
                UiTheme.SetBaseFontSize(previous);
            }
        });
    }

    [Theory]
    // フォント9: 従来値（左54、上28、幅800-54-14=732、高さ300-28-26=246）。
    [InlineData(800, 300, 9.0, 54, 28, 732, 246)]
    // フォント14: 左84（54*14/9）、上44（43.55→44）、右22（21.77→22）、下40（40.44→40）。
    [InlineData(800, 300, 14.0, 84, 44, 694, 216)]
    public void PitchPreviewPlotBoundsMatchHandCalculation(
        int width, int height, double fontSize, int left, int top, int plotWidth, int plotHeight)
    {
        var bounds = OtoShelf.Audio.AudioPitchPreviewPanel.ComputePlotBounds(width, height, fontSize);
        Assert.Equal(new Rectangle(left, top, plotWidth, plotHeight), bounds);
    }

    private static T GetField<T>(object target, string name) =>
        (T)target.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(target)!;

    /// <summary>MainForm.ApplyUiFontSize と同じ手順（基本サイズ変更→delta適用）を行う。</summary>
    private static void ApplyDeltaLikeMainForm(Form form, double newSize)
    {
        var previousSize = UiTheme.SetBaseFontSize(newSize);
        var delta = UiTheme.BaseFontSize - previousSize;
        if (Math.Abs(delta) >= 0.01f)
            UiControlHelpers.ApplyUiFontSizeDelta(form, delta);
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
