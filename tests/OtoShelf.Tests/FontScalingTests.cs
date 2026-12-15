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
                form.CreateControl();
                var session = (ProjectSession)typeof(MainForm)
                    .GetField("session", BindingFlags.NonPublic | BindingFlags.Instance)!
                    .GetValue(form)!;
                var applyUiFontSize = typeof(MainForm)
                    .GetMethod("ApplyUiFontSize", BindingFlags.NonPublic | BindingFlags.Instance)!;

                var navButton = Descendants(form).OfType<Button>().Single(button => button.Text == "Audio Cut");
                var navFileLabel = Descendants(form).OfType<Label>()
                    .Single(label => label.AccessibleName == "選択中の音声ファイル名");
                var statusLabel = Descendants(form).OfType<Label>()
                    .Single(label => label.Text.StartsWith("プロジェクトを開くか", StringComparison.Ordinal));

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
