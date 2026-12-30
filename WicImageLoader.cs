using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace OtoShelf;

/// <summary>
/// 画像ファイル（PNG / JPG / JPEG / WebP / BMP / GIF / TIFF）をファイルロックなしで読み込む。
/// GDI+ 非対応の WebP 等は Windows Imaging Component (WIC) 経由でデコードする。
/// </summary>
internal static class WicImageLoader
{
    private const int MaximumDimension = 8192;
    private const long MaximumFileSizeBytes = 64L * 1024 * 1024;
    /// <summary>プロジェクトへ埋め込むカスタムアイコン画像の最大辺（px）。</summary>
    internal const int MaxCustomIconDimension = 128;
    private const int ExifOrientationPropertyId = 0x0112;
    private static readonly Guid WicImagingFactoryClsid = new("CACAF262-9370-4615-A13B-9F5539DA4C0A");
    private static readonly Guid WicPixelFormat32bppBgra = new("6FDDC324-4E03-4BFE-B185-3D77768DC90F");

    public static Bitmap LoadBitmap(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path);
        var fileInfo = new FileInfo(fullPath);
        if (!fileInfo.Exists)
            throw new FileNotFoundException("画像ファイルが見つかりません。", fullPath);
        if (fileInfo.Length > MaximumFileSizeBytes)
            throw new InvalidDataException($"画像ファイルが大きすぎます（上限 {MaximumFileSizeBytes / (1024 * 1024)} MB）。");

        var extension = Path.GetExtension(fullPath);

        if (!string.Equals(extension, ".webp", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                // サイズ検査と読み込みを同じストリームで行う。FileInfo での事前検査だけでは、
                // 検査後にファイルが伸びた場合に上限を超えて読み込む（TOCTOU）。
                byte[] bytes;
                using (var fileStream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (fileStream.Length > MaximumFileSizeBytes)
                        throw new InvalidDataException($"画像ファイルが大きすぎます（上限 {MaximumFileSizeBytes / (1024 * 1024)} MB）。");
                    bytes = new byte[checked((int)fileStream.Length)];
                    fileStream.ReadExactly(bytes);
                }
                using var stream = new MemoryStream(bytes, writable: false);
                using var source = Image.FromStream(stream, useEmbeddedColorManagement: true, validateImageData: true);
                ValidateDimensions(source.Width, source.Height);
                ApplyExifOrientation(source);
                var copy = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppArgb);
                try
                {
                    using var graphics = Graphics.FromImage(copy);
                    graphics.DrawImage(source, 0, 0, source.Width, source.Height);
                    return copy;
                }
                catch
                {
                    copy.Dispose();
                    throw;
                }
            }
            catch (Exception ex) when (ex is ArgumentException or ExternalException or OutOfMemoryException)
            {
                // GDI+ で開けない形式（拡張子偽装の WebP 等）は WIC で再試行する。
                AppLog.Write(AppLogCategories.ImageLoadGdi, ex, $"WIC へフォールバックします: {fullPath}");
            }
        }

        return LoadWithWic(fullPath);
    }

    /// <summary>ビットマップを最大辺 MaxCustomIconDimension へ縮小する（アスペクト比維持、拡大はしない）。</summary>
    internal static Bitmap ResizeToMaxDimension(Bitmap source, int maxDimension = MaxCustomIconDimension)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (maxDimension < 1)
            throw new ArgumentOutOfRangeException(nameof(maxDimension));
        var scale = Math.Min(1.0, (double)maxDimension / Math.Max(source.Width, source.Height));
        var width = Math.Max(1, (int)Math.Round(source.Width * scale));
        var height = Math.Max(1, (int)Math.Round(source.Height * scale));
        var resized = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        try
        {
            using var graphics = Graphics.FromImage(resized);
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.DrawImage(source, 0, 0, width, height);
            return resized;
        }
        catch
        {
            resized.Dispose();
            throw;
        }
    }

    /// <summary>ビットマップを PNG 形式で Base64 文字列にする。</summary>
    internal static string EncodePngBase64(Bitmap source)
    {
        ArgumentNullException.ThrowIfNull(source);
        using var stream = new MemoryStream();
        source.Save(stream, ImageFormat.Png);
        return Convert.ToBase64String(stream.ToArray());
    }

    private static void ApplyExifOrientation(Image image)
    {
        try
        {
            if (Array.IndexOf(image.PropertyIdList, ExifOrientationPropertyId) < 0)
                return;
            var item = image.GetPropertyItem(ExifOrientationPropertyId);
            if (item?.Value is null || item.Value.Length < 2)
                return;

            var orientation = BitConverter.ToUInt16(item.Value, 0);
            var flip = orientation switch
            {
                2 => RotateFlipType.RotateNoneFlipX,
                3 => RotateFlipType.Rotate180FlipNone,
                4 => RotateFlipType.Rotate180FlipX,
                5 => RotateFlipType.Rotate90FlipX,
                6 => RotateFlipType.Rotate90FlipNone,
                7 => RotateFlipType.Rotate270FlipX,
                8 => RotateFlipType.Rotate270FlipNone,
                _ => RotateFlipType.RotateNoneFlipNone
            };
            if (flip != RotateFlipType.RotateNoneFlipNone)
                image.RotateFlip(flip);
        }
        catch (Exception ex) when (ex is ArgumentException or ExternalException)
        {
            AppLog.Write(AppLogCategories.ImageExifOrientation, ex);
        }
    }

    internal static Bitmap LoadWithWic(string fullPath)
    {
        var factoryType = Type.GetTypeFromCLSID(WicImagingFactoryClsid)
            ?? throw new NotSupportedException("この環境では Windows Imaging Component (WIC) を利用できません。");
        var factoryObj = Activator.CreateInstance(factoryType)
            ?? throw new NotSupportedException("WIC イメージングファクトリを作成できませんでした。");
        var factory = (IWicImagingFactory)factoryObj;

        IWicBitmapDecoder? decoder = null;
        IWicBitmapFrameDecode? frame = null;
        IWicFormatConverter? converter = null;
        try
        {
            factory.CreateDecoderFromFilename(
                fullPath,
                IntPtr.Zero,
                0x80000000u, // GENERIC_READ
                0,           // WICDecodeMetadataCacheOnDemand
                out decoder);
            decoder.GetFrame(0, out frame);
            frame.GetSize(out var width, out var height);
            ValidateDimensions(width, height);

            factory.CreateFormatConverter(out converter);
            var format = WicPixelFormat32bppBgra;
            converter.Initialize(
                frame,
                ref format,
                0, // WICBitmapDitherTypeNone
                IntPtr.Zero,
                0.0,
                0); // WICBitmapPaletteTypeCustom

            var pixelWidth = (int)width;
            var pixelHeight = (int)height;
            var stride = checked(pixelWidth * 4);
            var bufferSize = checked(stride * pixelHeight);
            var pixels = new byte[bufferSize];
            var rect = new WicRect { X = 0, Y = 0, Width = pixelWidth, Height = pixelHeight };
            var pinned = GCHandle.Alloc(pixels, GCHandleType.Pinned);
            try
            {
                converter.CopyPixels(ref rect, (uint)stride, (uint)bufferSize, pinned.AddrOfPinnedObject());
            }
            finally
            {
                pinned.Free();
            }

            var bitmap = new Bitmap(pixelWidth, pixelHeight, PixelFormat.Format32bppArgb);
            try
            {
                var data = bitmap.LockBits(
                    new Rectangle(0, 0, pixelWidth, pixelHeight),
                    ImageLockMode.WriteOnly,
                    PixelFormat.Format32bppArgb);
                try
                {
                    if (data.Stride == stride)
                    {
                        Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
                    }
                    else
                    {
                        for (var y = 0; y < pixelHeight; y++)
                            Marshal.Copy(pixels, y * stride, data.Scan0 + y * data.Stride, stride);
                    }
                }
                finally
                {
                    bitmap.UnlockBits(data);
                }

                return bitmap;
            }
            catch
            {
                bitmap.Dispose();
                throw;
            }
        }
        finally
        {
            if (converter is not null)
                Marshal.ReleaseComObject(converter);
            if (frame is not null)
                Marshal.ReleaseComObject(frame);
            if (decoder is not null)
                Marshal.ReleaseComObject(decoder);
            Marshal.ReleaseComObject(factory);
        }
    }

    internal static void ValidateDimensions(int width, int height)
    {
        if (width <= 0 || height <= 0 || width > MaximumDimension || height > MaximumDimension)
            throw new InvalidDataException($"画像サイズが対応範囲外です（{width}x{height}）。");
    }

    private static void ValidateDimensions(uint width, uint height)
    {
        if (width == 0 || height == 0 || width > MaximumDimension || height > MaximumDimension)
            throw new InvalidDataException($"画像サイズが対応範囲外です（{width}x{height}）。");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WicRect
    {
        public int X;
        public int Y;
        public int Width;
        public int Height;
    }

    [ComImport]
    [Guid("EC5EC8A9-C395-4314-9C77-54D7A935FF70")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IWicImagingFactory
    {
        void CreateDecoderFromFilename(
            [MarshalAs(UnmanagedType.LPWStr)] string wzFilename,
            IntPtr pguidVendor,
            uint dwDesiredAccess,
            uint metadataOptions,
            out IWicBitmapDecoder ppIDecoder);

        void CreateDecoderFromStream_Placeholder();
        void CreateDecoderFromFileHandle_Placeholder();
        void CreateComponentInfo_Placeholder();
        void CreateDecoder_Placeholder();
        void CreateEncoder_Placeholder();
        void CreatePalette_Placeholder();
        void CreateFormatConverter(out IWicFormatConverter ppIFormatConverter);
    }

    [ComImport]
    [Guid("9EDDE9E7-8DEE-47EA-99DF-E6FAF2ED44BF")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IWicBitmapDecoder
    {
        void QueryCapability_Placeholder();
        void Initialize_Placeholder();
        void GetContainerFormat_Placeholder();
        void GetDecoderInfo_Placeholder();
        void CopyPalette_Placeholder();
        void GetMetadataQueryReader_Placeholder();
        void GetPreview_Placeholder();
        void GetColorContexts_Placeholder();
        void GetThumbnail_Placeholder();
        void GetFrameCount(out uint pcCount);
        void GetFrame(uint index, out IWicBitmapFrameDecode ppIBitmapFrame);
    }

    [ComImport]
    [Guid("00000120-A8F2-4877-BA0A-FD2B6645FB94")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IWicBitmapSource
    {
        void GetSize(out uint puiWidth, out uint puiHeight);
        void GetPixelFormat(out Guid pPixelFormat);
        void GetResolution(out double pDpiX, out double pDpiY);
        void CopyPalette(IntPtr pIPalette);
        void CopyPixels(ref WicRect prc, uint cbStride, uint cbBufferSize, IntPtr pbBuffer);
    }

    [ComImport]
    [Guid("3B16811B-6A43-4EC9-A813-3D930C13B940")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IWicBitmapFrameDecode : IWicBitmapSource
    {
        new void GetSize(out uint puiWidth, out uint puiHeight);
        new void GetPixelFormat(out Guid pPixelFormat);
        new void GetResolution(out double pDpiX, out double pDpiY);
        new void CopyPalette(IntPtr pIPalette);
        new void CopyPixels(ref WicRect prc, uint cbStride, uint cbBufferSize, IntPtr pbBuffer);
    }

    [ComImport]
    [Guid("00000301-A8F2-4877-BA0A-FD2B6645FB94")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IWicFormatConverter : IWicBitmapSource
    {
        new void GetSize(out uint puiWidth, out uint puiHeight);
        new void GetPixelFormat(out Guid pPixelFormat);
        new void GetResolution(out double pDpiX, out double pDpiY);
        new void CopyPalette(IntPtr pIPalette);
        new void CopyPixels(ref WicRect prc, uint cbStride, uint cbBufferSize, IntPtr pbBuffer);

        void Initialize(
            IWicBitmapSource pISource,
            ref Guid dstFormat,
            uint dither,
            IntPtr pIPalette,
            double alphaThresholdPercent,
            uint paletteTranslate);
    }
}
