using OtoShelf;
using OtoShelf.Models;

namespace OtoShelf.Tests;

/// <summary>
/// 設定ダイアログのボタン行固定と保存ボタンの回帰テスト。
/// 期待値はレイアウト定義からの手計算に基づく。
/// ボタン行の高さ = 上余白8 + ボタン上マージン3 + ボタン高さ + ボタン下マージン3 + 下余白12
/// = ボタン高さ + 26。ボタン下端からボタン行下端までの距離は 3 + 12 = 15。
/// </summary>
[Collection("UI")]
public sealed class SettingsDialogLayoutTests
{
    // 内容500 + ボタン行40 = 540。上限900未満なので540。
    [InlineData(500, 40, 900, 540)]
    // 内容860 + ボタン行40 = 900。上限と一致するので900。
    [InlineData(860, 40, 900, 900)]
    // 内容880 + ボタン行40 = 920。上限900を超えるので900で止まる。
    [InlineData(880, 40, 900, 900)]
    // 内容0 + ボタン行40 = 40。
    [InlineData(0, 40, 900, 40)]
    // 内容1200 + ボタン行50 = 1250。上限700を超えるので700で止まる。
    [InlineData(1200, 50, 700, 700)]
    [Theory]
    public void ComputeClientHeightMatchesHandCalculation(
        int contentHeight,
        int buttonRowHeight,
        int maxClientHeight,
        int expected)
    {
        Assert.Equal(
            expected,
            SettingsDialog.ComputeClientHeight(contentHeight, buttonRowHeight, maxClientHeight));
    }

    // 幅の期待値は 540 * フォントサイズ / 9（四捨五入、AwayFromZero）から手計算した。
    [InlineData(9.0, 1920, 540)] // 540*9/9 = 540
    [InlineData(12.0, 1920, 720)] // 540*12/9 = 720
    [InlineData(14.0, 1920, 840)] // 540*14/9 = 840
    [InlineData(14.0, 800, 760)] // 上限 800-40 = 760 で止まる
    [InlineData(14.0, 500, 460)] // 上限 500-40 = 460 で止まる
    [InlineData(9.0, 400, 360)] // 上限 400-40 = 360 で止まる
    [InlineData(14.0, 300, 320)] // 上限 300-40 = 260 は下限320を下回るため320
    [InlineData(20.0, 1920, 840)] // フォントは14で止まる
    [InlineData(5.0, 1920, 540)] // フォントは9で止まる
    [InlineData(double.NaN, 1920, 540)] // 不正値は既定9
    [Theory]
    public void ComputeDialogWidthMatchesHandCalculation(double fontSize, int workingAreaWidth, int expected) =>
        Assert.Equal(expected, SettingsDialog.ComputeDialogWidth(fontSize, workingAreaWidth));

    [Fact]
    public void FontSizeSettingIsInDisplayGroupAndOutputBitsUsesStyleInput()
    {
        RunSta(() =>
        {
            var previous = UiTheme.SetBaseFontSize(14);
            try
            {
                using var dialog = new SettingsDialog(new AppSettings { UiFontSize = 14 });
                dialog.AutoScaleMode = AutoScaleMode.None;
                dialog.CreateControl();

                var groups = Descendants(dialog).OfType<GroupBox>().ToArray();
                var displayGroup = groups.Single(group => group.Text == "表示");
                var outputGroup = groups.Single(group => group.Text.StartsWith("音声出力", StringComparison.Ordinal));

                // UIフォントサイズは「表示」グループにあり、「音声出力 / D&D」にはない。
                var fontSizeBox = Descendants(displayGroup).OfType<NumericUpDown>()
                    .Single(box => box.AccessibleName == "UIフォントサイズ");
                Assert.DoesNotContain(
                    Descendants(outputGroup).OfType<NumericUpDown>(),
                    box => box.AccessibleName == "UIフォントサイズ");

                // 出力形式は StyleInput を通る（OwnerDrawFixed になる）。
                var outputBitsBox = Descendants(outputGroup).OfType<ComboBox>().Single();
                Assert.Equal(DrawMode.OwnerDrawFixed, outputBitsBox.DrawMode);
                Assert.Equal(FlatStyle.Flat, outputBitsBox.FlatStyle);

                // 各行の RowStyle は AutoSize で明示される（表示:2行、音声出力:7行、全体:4行）。
                var displayLayout = Descendants(displayGroup).OfType<TableLayoutPanel>().Single();
                Assert.Equal(2, displayLayout.RowStyles.Count);
                Assert.All(displayLayout.RowStyles.Cast<RowStyle>(), style => Assert.Equal(SizeType.AutoSize, style.SizeType));
                var outputLayout = Descendants(outputGroup).OfType<TableLayoutPanel>().Single();
                Assert.Equal(7, outputLayout.RowStyles.Count);
                Assert.All(outputLayout.RowStyles.Cast<RowStyle>(), style => Assert.Equal(SizeType.AutoSize, style.SizeType));
                var rootLayout = dialog.Controls.OfType<Panel>().Single(panel => panel.AutoScroll)
                    .Controls.OfType<TableLayoutPanel>().Single();
                Assert.Equal(4, rootLayout.RowStyles.Count);
                Assert.All(rootLayout.RowStyles.Cast<RowStyle>(), style => Assert.Equal(SizeType.AutoSize, style.SizeType));

                // ラベルと入力欄は Anchor=Left で垂直中央に揃う。
                Assert.Equal(AnchorStyles.Left, fontSizeBox.Anchor);
                var fontSizeLabel = Descendants(displayGroup).OfType<Label>()
                    .Single(label => label.Text == "UIフォントサイズ");
                Assert.Equal(AnchorStyles.Left, fontSizeLabel.Anchor);

                // 幅はフォント14の計算値（作業領域でクランプ）になる。
                Assert.Equal(
                    SettingsDialog.ComputeDialogWidth(14, Screen.PrimaryScreen!.WorkingArea.Width),
                    dialog.Width);
            }
            finally
            {
                UiTheme.SetBaseFontSize(previous);
            }
        });
    }

    [Fact]
    public void SaveButtonIsAcceptButtonWithSaveText()
    {
        RunSta(() =>
        {
            using var dialog = new SettingsDialog(new AppSettings());
            // 非表示のままでは PerformClick が発動しないため、表示してからクリックする。
            dialog.Show();
            dialog.PerformLayout();

            var buttons = Descendants(dialog).OfType<Button>().ToArray();
            var saveButton = buttons.Single(button => button.Text == "保存");
            Assert.DoesNotContain(buttons, button => button.Text == "OK");
            Assert.Same(saveButton, dialog.AcceptButton);

            // 保存ボタンのクリックで従来どおり DialogResult.OK になる。
            // クリックでダイアログは閉じるため、以降の Hide は不要である。
            saveButton.PerformClick();
            Assert.Equal(DialogResult.OK, dialog.DialogResult);
        });
    }

    [Fact]
    public void FontSize14KeepsButtonRowFullyVisible()
    {
        RunSta(() =>
        {
            var previous = UiTheme.SetBaseFontSize(14);
            try
            {
                using var dialog = new SettingsDialog(new AppSettings { UiFontSize = 14 });
                dialog.AutoScaleMode = AutoScaleMode.None;
                var intendedClientSize = dialog.ClientSize;
                dialog.Show();
                // 表示時のDPIスケーリングで大きさが変わる環境があるため、表示後に意図した大きさへ戻す。
                dialog.ClientSize = intendedClientSize;
                dialog.PerformLayout();

                var scrollPanel = dialog.Controls.OfType<Panel>().Single(panel => panel.AutoScroll);
                var layout = scrollPanel.Controls.OfType<TableLayoutPanel>().Single();
                var buttonRow = dialog.Controls.OfType<FlowLayoutPanel>().Single(panel => panel.Dock == DockStyle.Bottom);
                var saveButton = Descendants(dialog).OfType<Button>().Single(button => button.Text == "保存");

                // ボタンは圧縮されず、希望高さのまま表示される。
                Assert.Equal(saveButton.PreferredSize.Height, saveButton.Height);
                // ボタン行の高さ = 8 + 3 + ボタン高さ + 3 + 12 = ボタン高さ + 26。
                Assert.Equal(8, buttonRow.Padding.Top);
                Assert.Equal(12, buttonRow.Padding.Bottom);
                Assert.Equal(3, saveButton.Margin.Top);
                Assert.Equal(3, saveButton.Margin.Bottom);
                Assert.Equal(saveButton.Height + 26, buttonRow.Height);
                // ボタン行はクライアント領域の下端に接し、ボタン下端は行の下端から15上にある。
                Assert.Equal(dialog.ClientSize.Height, buttonRow.Bottom);
                Assert.Equal(buttonRow.Height - 15, saveButton.Bottom);
                // スクロール領域はボタン行の残り全部で、内容は圧縮されない。
                Assert.Equal(0, scrollPanel.Top);
                Assert.Equal(dialog.ClientSize.Height - buttonRow.Height, scrollPanel.Height);
                Assert.True(layout.Height >= scrollPanel.Height);

                // フォント9の内容よりフォント14の内容が高い（高さが内容へ追従する）。
                UiTheme.SetBaseFontSize(9);
                using var dialog9 = new SettingsDialog(new AppSettings());
                dialog9.AutoScaleMode = AutoScaleMode.None;
                var intendedClientSize9 = dialog9.ClientSize;
                dialog9.Show();
                dialog9.ClientSize = intendedClientSize9;
                dialog9.PerformLayout();
                var layout9 = dialog9.Controls.OfType<Panel>().Single(panel => panel.AutoScroll)
                    .Controls.OfType<TableLayoutPanel>().Single();
                Assert.True(layout.Height > layout9.Height);
                dialog9.Hide();

                // 高さをボタン行 + 100 まで縮めると、ボタン行は保たれたまま
                // スクロール領域だけが100になり、内容がスクロール可能になる。
                dialog.ClientSize = new Size(dialog.ClientSize.Width, buttonRow.Height + 100);
                dialog.PerformLayout();
                Assert.Equal(100, scrollPanel.Height);
                Assert.Equal(saveButton.Height + 26, buttonRow.Height);
                Assert.Equal(dialog.ClientSize.Height, buttonRow.Bottom);
                Assert.True(layout.Height > scrollPanel.Height);
                Assert.True(scrollPanel.VerticalScroll.Visible);
                dialog.Hide();
            }
            finally
            {
                UiTheme.SetBaseFontSize(previous);
            }
        });
    }

    [Fact]
    public void ResetOnlyResetsDialogItemsAndKeepsZoomAndPanePositions()
    {
        RunSta(() =>
        {
            var current = new AppSettings
            {
                // ダイアログ項目（既定値と違う値）
                AutoSaveProject = true,
                AutoPlayOnTableSelect = false,
                ClipMarginMilliseconds = 250,
                ClipFadeMilliseconds = 7,
                ClipOutputBits = 24,
                UiFontSize = 12,
                WaveOutputPath = @"C:\waves\custom",
                // ダイアログ外の項目（ズーム値とペイン位置、ウィンドウ幅）
                WaveformRowDurationSeconds = 12.5,
                WaveformAmplitudeScale = 2.5,
                AudioListFolderSplitterDistance = 400,
                AudioListPreviewSplitterDistance = 300,
                AudioCutSplitterDistance = 500,
                WindowWidth = 1440
            };

            using var dialog = new SettingsDialog(current);
            // 非表示のままでは PerformClick が発動しないため、表示してからクリックする。
            dialog.Show();
            dialog.PerformLayout();

            var resetButton = Descendants(dialog).OfType<Button>().Single(button => button.Text == "初期化");
            resetButton.PerformClick();

            // 初期化はダイアログの入力欄だけを戻し、保存までは結果へ反映しない。
            Assert.Equal(250, dialog.ResultSettings.ClipMarginMilliseconds);

            (dialog.AcceptButton as Button)?.PerformClick();

            var saved = dialog.ResultSettings;
            // ダイアログ項目は既定値へ戻る。
            Assert.False(saved.AutoSaveProject);
            Assert.True(saved.AutoPlayOnTableSelect);
            Assert.Equal(100, saved.ClipMarginMilliseconds);
            Assert.Equal(2, saved.ClipFadeMilliseconds);
            Assert.Equal(16, saved.ClipOutputBits);
            Assert.Equal(9.0, saved.UiFontSize);
            Assert.Equal(AppSettings.DefaultWaveOutputPath, saved.WaveOutputPath);
            // ズーム値とペイン位置は戻らない。
            Assert.Equal(12.5, saved.WaveformRowDurationSeconds);
            Assert.Equal(2.5, saved.WaveformAmplitudeScale);
            Assert.Equal(400, saved.AudioListFolderSplitterDistance);
            Assert.Equal(300, saved.AudioListPreviewSplitterDistance);
            Assert.Equal(500, saved.AudioCutSplitterDistance);
            Assert.Equal(1440, saved.WindowWidth);
        });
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
