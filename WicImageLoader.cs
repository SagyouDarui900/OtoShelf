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
    private static readonly Guid WicImagingFactoryClsid = new("CACAF262-9370-4615-A13B-9F5539DA4C0A");
    private static readonly Guid WicPixelFormat32bppBgra = new("6FDDC324-4E03-4BFE-B185-3D77768DC90F");

    public static Bitmap LoadBitmap(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path);
        var extension = Path.GetExtension(fullPath);

        if (!string.Equals(extension, ".webp", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var bytes = File.ReadAllBytes(fullPath);
                using var stream = new MemoryStream(bytes, writable: false);
                using var source = Image.FromStream(stream, useEmbeddedColorManagement: true, validateImageData: true);
                ValidateDimensions(source.Width, source.Height);
                var copy = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppArgb);
                using (var graphics = Graphics.FromImage(copy))
                    graphics.DrawImage(source, 0, 0, source.Width, source.Height);
                return copy;
            }
            catch (Exception ex) when (ex is ArgumentException or ExternalException or OutOfMemoryException)
            {
                // GDI+ で開けない形式（拡張子偽装の WebP 等）は WIC で再試行する。
                AppLog.Write("image-load-gdi", ex, $"WIC へフォールバックします: {fullPath}");
            }
        }

        return LoadWithWic(fullPath);
    }

    private static Bitmap LoadWithWic(string fullPath)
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
            ValidateDimensions((int)width, (int)height);

            factory.CreateFormatConverter(out converter);
            var format = WicPixelFormat32bppBgra;
            converter.Initialize(
                frame,
                ref format,
                0, // WICBitmapDitherTypeNone
                IntPtr.Zero,
                0.0,
                0); // WICBitmapPaletteTypeCustom

            var stride = checked((int)width * 4);
            var pixels = new byte[checked(stride * (int)height)];
            var rect = new WicRect { X = 0, Y = 0, Width = (int)width, Height = (int)height };
            converter.CopyPixels(ref rect, (uint)stride, (uint)pixels.Length, pixels);

            var bitmap = new Bitmap((int)width, (int)height, PixelFormat.Format32bppArgb);
            var data = bitmap.LockBits(
                new Rectangle(0, 0, (int)width, (int)height),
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
                    for (var y = 0; y < (int)height; y++)
                        Marshal.Copy(pixels, y * stride, data.Scan0 + y * data.Stride, stride);
                }
            }
            finally
            {
                bitmap.UnlockBits(data);
            }

            return bitmap;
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

    private static void ValidateDimensions(int width, int height)
    {
        if (width <= 0 || height <= 0 || width > MaximumDimension || height > MaximumDimension)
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
        void CopyPixels(ref WicRect prc, uint cbStride, uint cbBufferSize, [Out] byte[] pbBuffer);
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
        new void CopyPixels(ref WicRect prc, uint cbStride, uint cbBufferSize, [Out] byte[] pbBuffer);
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
        new void CopyPixels(ref WicRect prc, uint cbStride, uint cbBufferSize, [Out] byte[] pbBuffer);

        void Initialize(
            IWicBitmapSource pISource,
            ref Guid dstFormat,
            uint dither,
            IntPtr pIPalette,
            double alphaThresholdPercent,
            uint paletteTranslate);
    }
}
