using OtoShelf.Models;

namespace OtoShelf.Tests;

/// <summary>
/// UIフォントサイズ設定のテスト。期待値は AppSettings の定数
/// （既定9、範囲9〜14）と UiTheme.CreateFont の相対オフセットから手計算した。
/// </summary>
public sealed class FontSizeSettingsTests
{
    [Fact]
    public void UiThemeClampsBaseFontSizeAndCreatesRelativeFonts()
    {
        var previous = UiTheme.SetBaseFontSize(9);
        try
        {
            // 既定9では従来の固定値と一致する（9 / 8.5 / 10 / 14太字）。
            Assert.Equal(9f, UiTheme.BaseFontSize);
            using var baseFont = UiTheme.CreateFont();
            Assert.Equal(9f, baseFont.Size);
            using var smallFont = UiTheme.CreateFont(-0.5f);
            Assert.Equal(8.5f, smallFont.Size);
            using var titleFont = UiTheme.CreateFont(5f, FontStyle.Bold);
            Assert.Equal(14f, titleFont.Size);
            Assert.Equal(FontStyle.Bold, titleFont.Style);

            // 範囲外はクランプされる。
            UiTheme.SetBaseFontSize(20);
            Assert.Equal(14f, UiTheme.BaseFontSize);
            UiTheme.SetBaseFontSize(3);
            Assert.Equal(9f, UiTheme.BaseFontSize);
            UiTheme.SetBaseFontSize(double.NaN);
            Assert.Equal(9f, UiTheme.BaseFontSize);

            // 12では相対オフセットがそのまま乗る。
            UiTheme.SetBaseFontSize(12);
            using var scaled = UiTheme.CreateFont(1f);
            Assert.Equal(13f, scaled.Size);
        }
        finally
        {
            UiTheme.SetBaseFontSize(previous);
        }
    }

    [Fact]
    public void AppSettingsNormalizeClampsNewFields()
    {
        var settings = new AppSettings
        {
            WaveformRowDurationSeconds = 100,
            WaveformAmplitudeScale = 0.1,
            UiFontSize = 30
        };
        settings.Normalize();
        Assert.Equal(30.0, settings.WaveformRowDurationSeconds);
        Assert.Equal(0.5, settings.WaveformAmplitudeScale);
        Assert.Equal(14.0, settings.UiFontSize);

        var invalid = new AppSettings
        {
            WaveformRowDurationSeconds = double.NaN,
            WaveformAmplitudeScale = double.PositiveInfinity,
            UiFontSize = double.NaN
        };
        invalid.Normalize();
        Assert.Equal(5.0, invalid.WaveformRowDurationSeconds);
        Assert.Equal(1.0, invalid.WaveformAmplitudeScale);
        Assert.Equal(9.0, invalid.UiFontSize);
    }

    [Fact]
    public void AppSettingsRoundTripsNewFieldsAndLoadsOldJson()
    {
        var directory = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), $"otoshelf-fontsize-{Guid.NewGuid():N}"));
        try
        {
            var path = Path.Combine(directory.FullName, "settings.json");
            var settings = new AppSettings
            {
                WaveformRowDurationSeconds = 2.5,
                WaveformAmplitudeScale = 2.0,
                AudioListFolderSplitterDistance = 300,
                AudioListPreviewSplitterDistance = 500,
                AudioCutSplitterDistance = 150,
                UiFontSize = 11.5
            };
            AppSettingsStore.Save(settings, path);
            var loaded = AppSettingsStore.Load(path);
            Assert.Equal(2.5, loaded.WaveformRowDurationSeconds);
            Assert.Equal(2.0, loaded.WaveformAmplitudeScale);
            Assert.Equal(300, loaded.AudioListFolderSplitterDistance);
            Assert.Equal(500, loaded.AudioListPreviewSplitterDistance);
            Assert.Equal(150, loaded.AudioCutSplitterDistance);
            Assert.Equal(11.5, loaded.UiFontSize);

            // 新規フィールドの無い旧JSONは既定値で読める。
            File.WriteAllText(path, """{"AutoSaveProject":true,"ClipMarginMilliseconds":50}""");
            var oldLoaded = AppSettingsStore.Load(path);
            Assert.True(oldLoaded.AutoSaveProject);
            Assert.Equal(5.0, oldLoaded.WaveformRowDurationSeconds);
            Assert.Equal(1.0, oldLoaded.WaveformAmplitudeScale);
            Assert.Null(oldLoaded.AudioListFolderSplitterDistance);
            Assert.Null(oldLoaded.AudioCutSplitterDistance);
            Assert.Equal(9.0, oldLoaded.UiFontSize);

            // Cloneにも新規フィールドが引き継がれる。
            var clone = settings.Clone();
            Assert.Equal(2.5, clone.WaveformRowDurationSeconds);
            Assert.Equal(500, clone.AudioListPreviewSplitterDistance);
            Assert.Equal(11.5, clone.UiFontSize);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(15, 46)] // 既定フォント高さでは従来の46
    [InlineData(19, 50)]
    [InlineData(23, 54)]
    [InlineData(5, 36)] // 5+31。下限30はフォント高さが負の場合のみ効く
    public void GridRowHeightFollowsFontHeight(int fontHeight, int expected) =>
        Assert.Equal(expected, LyricTableView.ComputeGridRowHeight(fontHeight));

    [Fact]
    public void ApplyUiFontSizeDeltaResizesExplicitUiFontsOnly()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var form = new Form { Font = UiTheme.CreateFont() };
                var explicitLabel = new Label { Font = UiTheme.CreateFont(1f, FontStyle.Bold) };
                var ambientLabel = new Label();
                var otherFontLabel = new Label { Font = new Font("Consolas", 10f) };
                form.Controls.Add(explicitLabel);
                form.Controls.Add(ambientLabel);
                form.Controls.Add(otherFontLabel);

                UiControlHelpers.ApplyUiFontSizeDelta(form, 3f);

                // フォーム（明示9）と明示ラベル（10太字）は+3、スタイル保持。
                Assert.Equal(12f, form.Font.Size);
                Assert.Equal(13f, explicitLabel.Font.Size);
                Assert.Equal(FontStyle.Bold, explicitLabel.Font.Style);
                // 明示フォントの無いラベルは親のフォントに追従する（12）。
                Assert.Equal(12f, ambientLabel.Font.Size);
                // UIフォント以外は変更しない。
                Assert.Equal(10f, otherFontLabel.Font.Size);
                Assert.Equal("Consolas", otherFontLabel.Font.FontFamily.Name);
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "The STA test thread did not finish within 30 seconds.");
        Assert.Null(failure);
    }
}
