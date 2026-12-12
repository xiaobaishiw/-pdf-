using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SkiaSharp;
using ImageDecode = InkboardPdfStudio.Services.Documents.ImageDecodeService;

namespace InkboardPdfStudio.Tests.Services.Documents;

/// <summary>
/// 插入图片解码回归：WebP 等 WPF 不支持的格式必须经 Skia 回退成功；
/// 空文件/损坏文件/不存在必须给出可操作错误，而不是裸 GDI+/格式异常。
/// </summary>
public static class ImageDecodeServiceTests
{
    public static void Run()
    {
        ValidPng_ShouldLoadAndRoundTrip();
        WebP_ShouldDecodeThroughTheSkiaFallback();
        EmptyFile_ShouldReportAnActionableError();
        MissingFile_ShouldReportAnActionableError();
        GarbageFile_ShouldReportAnActionableError();
        PayloadSniffing_ShouldRecognizeCommonImageMagics();
        LoadFromBytes_ShouldDecodeClipboardPayloads();
        NormalizeToRenderable_MustKeepNonPbgra32SourcesOpaque();
        NormalizeToRenderable_MustRepairDeadAlphaFromClipboardDibs();
    }

    /// <summary>
    /// 真实回归（全透明→全黑的完整链路）：Windows 剪贴板 32 位 DIB 常把 alpha 整通道留 0。
    /// 归一必须在预乘之前修复 alpha 且保留颜色——否则先预乘抹零再补 alpha 就是全黑图片。
    /// </summary>
    private static void NormalizeToRenderable_MustRepairDeadAlphaFromClipboardDibs()
    {
        const int width = 5;
        const int height = 4;
        var pixels = new byte[width * height * 4];
        for (var index = 0; index < pixels.Length; index += 4)
        {
            pixels[index] = 30;
            pixels[index + 1] = 144;
            pixels[index + 2] = 255;
            pixels[index + 3] = 0; // 剪贴板 DIB 的典型病态：alpha 整通道为 0
        }

        foreach (var format in new[] { PixelFormats.Bgra32, PixelFormats.Pbgra32 })
        {
            var source = BitmapSource.Create(
                width, height, 96, 96, format, null, pixels, width * 4);

            var normalized = ImageDecode.NormalizeToRenderable(source);
            var repaired = new byte[width * height * 4];
            normalized.CopyPixels(repaired, width * 4, 0);
            for (var index = 0; index < repaired.Length; index += 4)
            {
                // 不透明且颜色未被抹零：这正是“全透明/全黑”两次回归的共同锁。
                TestAssert.Equal((byte)30, repaired[index]);
                TestAssert.Equal((byte)144, repaired[index + 1]);
                TestAssert.Equal((byte)255, repaired[index + 2]);
                TestAssert.Equal((byte)255, repaired[index + 3]);
            }
        }

        // 有真实 alpha 的图片必须原样保留（直通语义），不能被强制抹平。
        pixels[3] = 128;
        pixels[0] = 100;
        var partial = BitmapSource.Create(
            width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        var kept = ImageDecode.NormalizeToRenderable(partial);
        var keptPixels = new byte[width * height * 4];
        kept.CopyPixels(keptPixels, width * 4, 0);
        TestAssert.Equal((byte)128, keptPixels[3]);
        TestAssert.Equal((byte)100, keptPixels[0]);
    }


    /// <summary>
    /// 真实回归：Bgr24/Bgr32/Indexed8 来源（JPEG 解码帧、DIB、剪贴板 InteropBitmap）
    /// 直接按带 alpha 布局拷贝时，填充字节会被当成 alpha=0——
    /// 图片“插入成功”却渲染成全透明。归一后必须不透明、颜色不变。
    /// </summary>
    private static void NormalizeToRenderable_MustKeepNonPbgra32SourcesOpaque()
    {
        const int width = 4;
        const int height = 3;
        var bgr = new byte[width * height * 3];
        Array.Fill(bgr, (byte)200);
        var source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr24, null, bgr, width * 3);

        var normalized = ImageDecode.NormalizeToRenderable(source);
        TestAssert.Equal(PixelFormats.Bgra32, normalized.Format);
        TestAssert.True(normalized.IsFrozen, "归一结果必须冻结（渲染与后台保存都依赖它）。");

        var pixels = new byte[width * height * 4];
        normalized.CopyPixels(pixels, width * 4, 0);
        for (var index = 0; index < pixels.Length; index += 4)
        {
            TestAssert.Equal((byte)200, pixels[index]);
            TestAssert.Equal((byte)255, pixels[index + 3]);
        }
    }


    private static void PayloadSniffing_ShouldRecognizeCommonImageMagics()
    {
        TestAssert.True(ImageDecode.LooksLikeImagePayload(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }), "PNG magic");
        TestAssert.True(ImageDecode.LooksLikeImagePayload(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0, 0, 0, 0 }), "JPEG magic");
        TestAssert.True(ImageDecode.LooksLikeImagePayload(new byte[] { (byte)'B', (byte)'M', 0, 0, 0, 0, 0, 0 }), "BMP magic");
        TestAssert.True(ImageDecode.LooksLikeImagePayload(new byte[] { (byte)'G', (byte)'I', (byte)'F', (byte)'8', 0, 0, 0, 0 }), "GIF magic");
        TestAssert.True(
            ImageDecode.LooksLikeImagePayload(new byte[] { 40, 0, 0, 0, 0, 0, 0, 0 }),
            "DIB (BITMAPINFOHEADER) payloads must be recognized even without a BMP file header.");
        TestAssert.True(
            ImageDecode.LooksLikeImagePayload(new byte[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F', 0, 0, 0, 0, (byte)'W', (byte)'E', (byte)'B', (byte)'P' }),
            "WEBP magic");
        TestAssert.True(
            !ImageDecode.LooksLikeImagePayload(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }),
            "非图像载荷不得误判。");
    }

    private static void LoadFromBytes_ShouldDecodeClipboardPayloads()
    {
        var source = CreateTestBitmap(12, 9);
        byte[] pngBytes;
        using (var buffer = new MemoryStream())
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            encoder.Save(buffer);
            pngBytes = buffer.ToArray();
        }

        var loaded = InkboardPdfStudio.Services.Documents.ImageDecodeService.LoadFromBytes(pngBytes, "PNG");
        TestAssert.Equal(12, loaded.PixelWidth);
        TestAssert.Equal(9, loaded.PixelHeight);
        TestAssert.True(loaded.IsFrozen, "内存解码结果必须已冻结。");

        try
        {
            InkboardPdfStudio.Services.Documents.ImageDecodeService.LoadFromBytes(new byte[] { 1, 2, 3, 4 }, "junk");
            throw new InvalidOperationException("垃圾字节必须报错。");
        }
        catch (InvalidDataException)
        {
        }
    }

    private static string CreateTempDirectory()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            "inkboard-image-decode-tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static void ValidPng_ShouldLoadAndRoundTrip()
    {
        var directory = CreateTempDirectory();
        try
        {
            var path = Path.Combine(directory, "sample.png");
            var source = CreateTestBitmap(24, 18);
            InkboardPdfStudio.Services.Documents.ImageDecodeService.SaveBitmapSource(source, path);

            var loaded = InkboardPdfStudio.Services.Documents.ImageDecodeService.LoadFromFile(path);
            TestAssert.Equal(24, loaded.PixelWidth);
            TestAssert.Equal(18, loaded.PixelHeight);
            TestAssert.True(loaded.IsFrozen, "解码结果必须已冻结，否则后台线程编码会抛跨线程访问异常。");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static void WebP_ShouldDecodeThroughTheSkiaFallback()
    {
        var directory = CreateTempDirectory();
        try
        {
            var path = Path.Combine(directory, "sample.webp");
            using (var surface = SKSurface.Create(new SKImageInfo(32, 20)))
            {
                surface.Canvas.Clear(SKColors.CornflowerBlue);
                using var image = surface.Snapshot();
                using var data = image.Encode(SKEncodedImageFormat.Webp, 90);
                using var stream = File.Create(path);
                data.SaveTo(stream);
            }

            // WPF 解码器不认识 WebP——必须由 Skia 回退解出。
            var loaded = InkboardPdfStudio.Services.Documents.ImageDecodeService.LoadFromFile(path);
            TestAssert.Equal(32, loaded.PixelWidth);
            TestAssert.Equal(20, loaded.PixelHeight);
            TestAssert.True(loaded.IsFrozen, "Skia 回退的解码结果同样必须已冻结。");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static void EmptyFile_ShouldReportAnActionableError()
    {
        var directory = CreateTempDirectory();
        try
        {
            var path = Path.Combine(directory, "empty.png");
            File.WriteAllBytes(path, Array.Empty<byte>());
            try
            {
                InkboardPdfStudio.Services.Documents.ImageDecodeService.LoadFromFile(path);
                throw new InvalidOperationException("空文件必须报错。");
            }
            catch (InvalidDataException ex)
            {
                TestAssert.True(
                    ex.Message.Contains("0 字节", StringComparison.Ordinal) &&
                    ex.Message.Contains("empty.png", StringComparison.Ordinal),
                    "空文件错误必须点名文件并提示云同步场景。");
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static void MissingFile_ShouldReportAnActionableError()
    {
        var directory = CreateTempDirectory();
        try
        {
            var path = Path.Combine(directory, "missing.png");
            try
            {
                InkboardPdfStudio.Services.Documents.ImageDecodeService.LoadFromFile(path);
                throw new InvalidOperationException("缺失文件必须报错。");
            }
            catch (FileNotFoundException)
            {
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static void GarbageFile_ShouldReportAnActionableError()
    {
        var directory = CreateTempDirectory();
        try
        {
            var path = Path.Combine(directory, "garbage.png");
            File.WriteAllBytes(path, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 });
            try
            {
                InkboardPdfStudio.Services.Documents.ImageDecodeService.LoadFromFile(path);
                throw new InvalidOperationException("损坏文件必须报错。");
            }
            catch (InvalidDataException ex)
            {
                TestAssert.True(
                    ex.Message.Contains("garbage.png", StringComparison.Ordinal),
                    "损坏文件错误必须点名文件。");
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static BitmapSource CreateTestBitmap(int width, int height)
    {
        var pixels = new byte[width * height * 4];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = 30;
            pixels[i + 1] = 144;
            pixels[i + 2] = 255;
            pixels[i + 3] = 255;
        }

        var bitmap = BitmapSource.Create(
            width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, width * 4);
        bitmap.Freeze();
        return bitmap;
    }
}
