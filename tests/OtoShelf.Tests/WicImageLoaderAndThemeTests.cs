using System.Drawing.Imaging;
using OtoShelf;

namespace OtoShelf.Tests;

[Collection("UI")]
public sealed class WicImageLoaderAndThemeTests
{
    [Fact]
    public void LoadBitmapReadsPngAndJpegWithExpectedDimensionsAndColor()
    {
        var dir = CreateTempDirectory();
        try
        {
            var pngPath = Path.Combine(dir, "sample.png");
            var jpgPath = Path.Combine(dir, "sample.jpg");
            using (var source = new Bitmap(24, 16, PixelFormat.Format32bppArgb))
            {
                using (var graphics = Graphics.FromImage(source))
                    graphics.Clear(Color.Orange);
                source.Save(pngPath, ImageFormat.Png);
                source.Save(jpgPath, ImageFormat.Jpeg);
            }

            using var loadedPng = WicImageLoader.LoadBitmap(pngPath);
            Assert.Equal(24, loadedPng.Width);
            Assert.Equal(16, loadedPng.Height);
            var pixel = loadedPng.GetPixel(0, 0);
            Assert.Equal(255, pixel.A);
            Assert.Equal(255, pixel.R);
            Assert.Equal(165, pixel.G);
            Assert.Equal(0, pixel.B);

            using var loadedJpg = WicImageLoader.LoadBitmap(jpgPath);
            Assert.Equal(24, loadedJpg.Width);
            Assert.Equal(16, loadedJpg.Height);
        }
        finally
        {
            DeleteDirectorySafe(dir);
        }
    }

    [Fact]
    public void LoadWithWicDecodesPngWithoutMarshalingCrash()
    {
        var dir = CreateTempDirectory();
        try
        {
            var pngPath = Path.Combine(dir, "wic-sample.png");
            using (var source = new Bitmap(32, 20, PixelFormat.Format32bppArgb))
            {
                using (var graphics = Graphics.FromImage(source))
                    graphics.Clear(Color.Orange);
                source.Save(pngPath, ImageFormat.Png);
            }

            using var loaded = WicImageLoader.LoadWithWic(pngPath);
            Assert.Equal(32, loaded.Width);
            Assert.Equal(20, loaded.Height);
            var pixel = loaded.GetPixel(0, 0);
            Assert.Equal(255, pixel.A);
            Assert.Equal(255, pixel.R);
            Assert.Equal(165, pixel.G);
            Assert.Equal(0, pixel.B);
        }
        finally
        {
            DeleteDirectorySafe(dir);
        }
    }

    [Fact]
    public void LoadBitmapAppliesExifOrientationForJpeg()
    {
        var dir = CreateTempDirectory();
        try
        {
            var jpgPath = Path.Combine(dir, "rotated.jpg");
            using (var baseImg = new Bitmap(20, 10, PixelFormat.Format32bppArgb))
            {
                using (var graphics = Graphics.FromImage(baseImg))
                    graphics.Clear(Color.RoyalBlue);
                baseImg.Save(jpgPath, ImageFormat.Jpeg);
            }

            var rotatedPath = Path.Combine(dir, "rotated-exif.jpg");
            using (var img = Image.FromFile(jpgPath))
            {
                var prop = img.PropertyItems.Length > 0 ? img.PropertyItems[0] : null;
                if (prop is null)
                    return;
                prop.Id = 0x0112;
                prop.Type = 3; // SHORT
                prop.Len = 2;
                prop.Value = BitConverter.GetBytes((ushort)6); // Rotate 90 CW
                img.SetPropertyItem(prop);
                img.Save(rotatedPath, ImageFormat.Jpeg);
            }

            using var loaded = WicImageLoader.LoadBitmap(rotatedPath);
            Assert.Equal(10, loaded.Width);
            Assert.Equal(20, loaded.Height);
        }
        finally
        {
            DeleteDirectorySafe(dir);
        }
    }

    [Fact]
    public void LoadBitmapThrowsForMissingFile()
    {
        var missingPath = Path.Combine(Path.GetTempPath(), $"otoshelf-missing-{Guid.NewGuid():N}.png");
        Assert.Throws<FileNotFoundException>(() => WicImageLoader.LoadBitmap(missingPath));
    }

    [Fact]
    public void LoadBitmapThrowsForInvalidData()
    {
        var dir = CreateTempDirectory();
        try
        {
            var badPath = Path.Combine(dir, "corrupt.png");
            File.WriteAllText(badPath, "not an image");
            Assert.ThrowsAny<Exception>(() => WicImageLoader.LoadBitmap(badPath));
        }
        finally
        {
            DeleteDirectorySafe(dir);
        }
    }

    [Fact]
    public void UiThemeLightOrangeProvidesReadableContrastColorsAndRestoresDark()
    {
        var previousMode = UiTheme.CurrentMode;
        try
        {
            UiTheme.ApplyTheme(AppThemeMode.Dark);
            var darkMedian = UiTheme.ChartMedianColor;
            var darkVoiced = UiTheme.PhoneticVoicedColor;
            var darkError = UiTheme.ErrorTextColor;
            var darkLink = UiTheme.LinkColor;

            UiTheme.ApplyTheme(AppThemeMode.LightOrange);
            Assert.Equal(AppThemeMode.LightOrange, UiTheme.CurrentMode);
            Assert.NotEqual(darkMedian, UiTheme.ChartMedianColor);
            Assert.NotEqual(darkVoiced, UiTheme.PhoneticVoicedColor);
            Assert.NotEqual(darkError, UiTheme.ErrorTextColor);
            Assert.NotEqual(darkLink, UiTheme.LinkColor);

            // ライト背景に対して文字・中央値・リンク・音声学色が暗い十分なコントラストを持つ。
            Assert.True(UiTheme.ChartMedianColor.R < 100 && UiTheme.ChartMedianColor.G < 100 && UiTheme.ChartMedianColor.B < 100);
            Assert.True(RelativeLuminance(UiTheme.LinkColor) < 0.25);
            Assert.True(RelativeLuminance(UiTheme.PhoneticVoicedColor) < 0.25);
            Assert.True(RelativeLuminance(UiTheme.PhoneticDevoicedColor) < 0.25);
            Assert.True(RelativeLuminance(UiTheme.PhoneticNasalColor) < 0.25);
            Assert.True(RelativeLuminance(UiTheme.ErrorTextColor) < 0.25);
        }
        finally
        {
            UiTheme.ApplyTheme(previousMode);
        }
    }

    [Fact]
    public void MainNavigationControllerSetCustomIconAcceptsLoadedBitmapAndDisposesCleanly()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var workArea = new Panel();
                var pages = new[] { new Panel(), new Panel(), new Panel() };
                foreach (var page in pages)
                    workArea.Controls.Add(page);

                string? iconData = null;
                using var controller = new MainNavigationController(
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
                        CustomIconDataProvider: () => iconData));

                using var host = new Form();
                var navPanel = controller.BuildNavigationPanel();
                host.Controls.Add(workArea);
                host.Controls.Add(navPanel);
                host.CreateControl();

                // モデルを先に更新してから SetCustomIcon を呼ぶ（バグ A の修正順序）。
                using (var loaded = new Bitmap(32, 32, PixelFormat.Format32bppArgb))
                {
                    using (var graphics = Graphics.FromImage(loaded))
                        graphics.Clear(Color.Orange);
                    iconData = WicImageLoader.EncodePngBase64(loaded);
                    controller.SetCustomIcon(
                        MainNavigationController.ComputeCustomIconKey(iconData, null),
                        loaded);
                }
                controller.UpdateBadge();

                // 呼び出し元の Bitmap 破棄後も PictureBox.Image が有効に保持されている。
                var picture = navPanel.Controls.OfType<PictureBox>().Single();
                Assert.NotNull(picture.Image);
                Assert.True(picture.Image!.Width > 0);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null)
            throw new InvalidOperationException("STA テストが失敗しました。", failure);
    }

    [Fact]
    public void ResizeToMaxDimensionKeepsAspectAndCapsAt128()
    {
        using var wide = new Bitmap(256, 64, PixelFormat.Format32bppArgb);
        using var resized = WicImageLoader.ResizeToMaxDimension(wide);
        Assert.Equal(128, resized.Width);
        Assert.Equal(32, resized.Height);

        using var small = new Bitmap(48, 48, PixelFormat.Format32bppArgb);
        using var kept = WicImageLoader.ResizeToMaxDimension(small);
        Assert.Equal(48, kept.Width);
        Assert.Equal(48, kept.Height);
    }

    [Fact]
    public void EncodePngBase64ProducesDecodablePng()
    {
        using var source = new Bitmap(32, 32, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(source))
            graphics.Clear(Color.Red);
        var base64 = WicImageLoader.EncodePngBase64(source);

        var bytes = Convert.FromBase64String(base64);
        Assert.Equal(0x89, bytes[0]);
        Assert.Equal((byte)'P', bytes[1]);
        Assert.Equal((byte)'N', bytes[2]);
        Assert.Equal((byte)'G', bytes[3]);
        using var stream = new MemoryStream(bytes);
        using var decoded = new Bitmap(stream);
        Assert.Equal(32, decoded.Width);
        Assert.Equal(32, decoded.Height);
        Assert.Equal(Color.Red.ToArgb(), decoded.GetPixel(16, 16).ToArgb());
    }

    [Fact]
    public void DecodeCustomIconDataRejectsOversizedDimensions()
    {
        using var oversized = new Bitmap(8193, 1, PixelFormat.Format32bppArgb);
        var base64 = WicImageLoader.EncodePngBase64(oversized);
        Assert.Throws<InvalidDataException>(() => MainNavigationController.DecodeCustomIconData(base64));
    }

    private static double RelativeLuminance(Color color)
    {
        static double Channel(byte value)
        {
            var s = value / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);
    }

    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), $"otoshelf-wic-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static void DeleteDirectorySafe(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch
        {
            // 一時ディレクトリ削除失敗はテスト結果に影響させない。
        }
    }
}
