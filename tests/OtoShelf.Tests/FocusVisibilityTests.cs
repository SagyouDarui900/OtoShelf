using System.Reflection;
using OtoShelf;
using OtoShelf.Audio;

namespace OtoShelf.Tests;

/// <summary>
/// フォーカス視認性・選択色・色の集約（項目3-3）のテスト。
/// 期待値は UiTheme の色定義からの手計算に基づく。
/// 選択色: フォーカスあり (58,78,120)、フォーカスなし (46,48,66)。
/// フォーカス枠色: (150,200,255)。通常枠色: (78,82,108)、プライマリ枠色: (84,130,194)。
/// 再生カーソル色: (230,255,95,95)。再生済み重ね塗り: (28,255,95,95)。
/// </summary>
[Collection("UI")]
public sealed class FocusVisibilityTests
{
    [Fact]
    public void SelectionBackgroundSwitchesWithFocus()
    {
        Assert.Equal(Color.FromArgb(58, 78, 120), UiTheme.GetSelectionBackground(hasFocus: true));
        Assert.Equal(Color.FromArgb(46, 48, 66), UiTheme.GetSelectionBackground(hasFocus: false));
        Assert.NotEqual(
            UiTheme.GetSelectionBackground(hasFocus: true),
            UiTheme.GetSelectionBackground(hasFocus: false));
    }

    [Fact]
    public void WaveformAndPitchColorsAreAggregatedInUiTheme()
    {
        Assert.Equal(Color.FromArgb(230, 255, 95, 95), UiTheme.PlaybackCursorColor);
        Assert.Equal(Color.FromArgb(28, 255, 95, 95), UiTheme.PlayedOverlayColor);
        Assert.Equal(Color.FromArgb(100, 235, 150), UiTheme.PitchCurveColor);
        Assert.Equal(Color.FromArgb(46, 152, 224), UiTheme.WaveformLineColor);
        Assert.Equal(Color.FromArgb(115, 46, 152, 224), UiTheme.WaveformLineFaintColor);
        Assert.Equal(Color.FromArgb(150, 200, 255), UiTheme.FocusBorderColor);
        Assert.Equal(Color.FromArgb(84, 130, 194), UiTheme.NavAccentColor);

        RunSta(() =>
        {
            using var preview = new AudioPitchPreviewPanel();
            // ピッチプレビューのペン・ブラシは UiTheme の値を参照する。
            Assert.Equal(UiTheme.PlaybackCursorColor, InstancePenColor(preview, "cursorPen"));
            Assert.Equal(UiTheme.PlaybackCursorColor, InstanceBrushColor(preview, "cursorBrush"));
            Assert.Equal(UiTheme.PlayedOverlayColor, InstanceBrushColor(preview, "playedBrush"));
            Assert.Equal(UiTheme.PitchCurveColor, InstancePenColor(preview, "pitchPen"));
            Assert.Equal(UiTheme.WaveformLineFaintColor, InstancePenColor(preview, "wavePen"));
            Assert.Equal(UiTheme.PitchGridLineColor, InstancePenColor(preview, "gridPen"));
            Assert.Equal(UiTheme.TextPrimary, InstanceBrushColor(preview, "legendBrush"));

            using var panel = new WaveformPanel();
            Assert.Equal(UiTheme.WaveformLineColor, panel.ForeColor);
        });
    }

    [Fact]
    public void ButtonFocusChangesBorderAndRestoresOnLostFocus()
    {
        RunSta(() =>
        {
            using var form = new Form();
            var normal = new Button { Text = "通常" };
            var primary = new Button { Text = "主要" };
            UiControlHelpers.StyleButton(normal);
            UiControlHelpers.StyleButton(primary, primary: true);
            form.Controls.Add(normal);
            form.Controls.Add(primary);
            form.Show();
            Application.DoEvents();

            // 表示直後は先頭のボタンへフォーカスが移るため、先に primary へ移して
            // フォーカスを失った側の復元から確認する。
            primary.Focus();
            Assert.True(primary.Focused);
            Assert.Equal(Color.FromArgb(78, 82, 108), normal.FlatAppearance.BorderColor);
            Assert.Equal(2, normal.FlatAppearance.BorderSize);

            normal.Focus();
            Assert.True(normal.Focused);
            Assert.Equal(Color.FromArgb(150, 200, 255), normal.FlatAppearance.BorderColor);
            Assert.Equal(2, normal.FlatAppearance.BorderSize);

            primary.Focus();
            Assert.True(primary.Focused);
            Assert.Equal(Color.FromArgb(150, 200, 255), primary.FlatAppearance.BorderColor);
            Assert.Equal(2, primary.FlatAppearance.BorderSize);
            // フォーカスを失ったボタンは通常時の枠色へ戻る。枠の太さは常に2pxで変わらない。
            Assert.Equal(Color.FromArgb(78, 82, 108), normal.FlatAppearance.BorderColor);
            Assert.Equal(2, normal.FlatAppearance.BorderSize);

            normal.Focus();
            Assert.Equal(Color.FromArgb(84, 130, 194), primary.FlatAppearance.BorderColor);
            Assert.Equal(2, primary.FlatAppearance.BorderSize);
            form.Hide();
        });
    }

    [Fact]
    public void StyleButtonTwiceDoesNotDuplicateFocusHandler()
    {
        RunSta(() =>
        {
            using var form = new Form();
            var button = new Button { Text = "対象" };
            var other = new Button { Text = "他" };
            UiControlHelpers.StyleButton(button);
            UiControlHelpers.StyleButton(button);
            UiControlHelpers.StyleButton(other);
            form.Controls.Add(button);
            form.Controls.Add(other);
            form.Show();
            Application.DoEvents();

            // 表示直後は先頭のボタンへフォーカスが移り枠色が変わるため、
            // 先に other へ移して通常時の枠へ戻してから確認する。
            other.Focus();
            Assert.Equal(Color.FromArgb(78, 82, 108), button.FlatAppearance.BorderColor);

            // ハンドラーを1回外す。二重に付いていれば1回外しても残り、
            // フォーカス時に枠色が変わってしまう。
            button.GotFocus -= UiControlHelpers.OnButtonGotFocus;
            button.Focus();
            Assert.True(button.Focused);
            Assert.Equal(Color.FromArgb(78, 82, 108), button.FlatAppearance.BorderColor);
            Assert.Equal(2, button.FlatAppearance.BorderSize);
            form.Hide();
        });
    }

    [Fact]
    public void StyleButtonSetsScaledMinimumSizeAndPadding()
    {
        RunSta(() =>
        {
            using var font = new Font(UiTheme.UiFontFamilyName, 9f);
            using var form = new Form { Font = font };
            var button = new Button { Text = "★", AutoSize = true };
            UiControlHelpers.StyleButton(button);
            form.Controls.Add(button);
            var quickPanel = new FlowLayoutPanel();
            form.Controls.Add(quickPanel);
            UiControlHelpers.AddQuickLyricButton(quickPanel, "Del", () => { });
            form.Show();
            Application.DoEvents();

            // 9ptでは最小幅36px・最小高さ28px、余白は (10,4,10,4) になる。
            Assert.Equal(new Padding(10, 4, 10, 4), button.Padding);
            Assert.Equal(36, button.MinimumSize.Width);
            Assert.Equal(28, button.MinimumSize.Height);
            Assert.True(button.Width >= 36);
            Assert.True(button.Height >= 28);

            // クイック歌詞ボタンも同じ最小高さを持つ（横余白だけ狭い）。
            var quickButton = Assert.Single(quickPanel.Controls.OfType<Button>());
            Assert.Equal(new Padding(6, 4, 6, 4), quickButton.Padding);
            Assert.Equal(28, quickButton.MinimumSize.Height);
            Assert.True(quickButton.Height >= 28);
            form.Hide();
        });
    }

    [Fact]
    public void NavButtonActiveShowsAccentBarAndBoldText()
    {
        RunSta(() =>
        {
            using var form = new Form();
            var button = new Button { Text = "Audio Cut", Size = new Size(100, 38) };
            UiControlHelpers.StyleNavButton(button);
            form.Controls.Add(button);
            form.Show();

            UiControlHelpers.SetNavButtonActive(button, active: true);
            Assert.Equal(Color.FromArgb(64, 72, 104), button.BackColor);
            Assert.True((button.Font.Style & FontStyle.Bold) != 0);

            using var activeBitmap = new Bitmap(100, 38);
            using (var graphics = Graphics.FromImage(activeBitmap))
            {
                UiControlHelpers.OnNavButtonPaint(
                    button,
                    new PaintEventArgs(graphics, new Rectangle(0, 0, 100, 38)));
            }

            // 左端3pxのアクセントバーが描かれ、バー外は描かれない。
            Assert.Equal(Color.FromArgb(84, 130, 194), activeBitmap.GetPixel(1, 19));
            Assert.Equal(0, activeBitmap.GetPixel(10, 19).A);

            UiControlHelpers.SetNavButtonActive(button, active: false);
            Assert.Equal(Color.FromArgb(38, 40, 58), button.BackColor);
            Assert.True((button.Font.Style & FontStyle.Bold) == 0);

            using var inactiveBitmap = new Bitmap(100, 38);
            using (var graphics = Graphics.FromImage(inactiveBitmap))
            {
                UiControlHelpers.OnNavButtonPaint(
                    button,
                    new PaintEventArgs(graphics, new Rectangle(0, 0, 100, 38)));
            }

            Assert.Equal(0, inactiveBitmap.GetPixel(1, 19).A);
            form.Hide();
        });
    }

    private static Color InstancePenColor(AudioPitchPreviewPanel target, string fieldName)
    {
        var field = typeof(AudioPitchPreviewPanel).GetField(
            fieldName,
            BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(field);
        var pen = Assert.IsType<Pen>(field!.GetValue(target));
        return pen.Color;
    }

    private static Color InstanceBrushColor(AudioPitchPreviewPanel target, string fieldName)
    {
        var field = typeof(AudioPitchPreviewPanel).GetField(
            fieldName,
            BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(field);
        var brush = Assert.IsType<SolidBrush>(field!.GetValue(target));
        return brush.Color;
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
