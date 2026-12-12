using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SkiaSharp;

namespace InkboardPdfStudio.Services.Documents;

/// <summary>
/// 插入图片的稳健解码服务（PDF 批注与白板共用）：
/// - WPF 解码器优先；不认识的格式（WebP 等）回退 SkiaSharp 解码；
/// - 云同步占位/0 字节/被短暂占用等常见失败都转成带文件名的可操作错误；
/// - IO 瞬时失败（OneDrive 水合、杀毒扫描）自动重试一次。
/// </summary>
public static class ImageDecodeService
{
    private const int IoRetryDelayMs = 60;

    public static BitmapSource LoadFromFile(string imagePath)
    {
        if (string.IsNullOrWhiteSpace(imagePath))
        {
            throw new ArgumentException("图片路径为空。", nameof(imagePath));
        }

        var fileInfo = new FileInfo(imagePath);
        if (!fileInfo.Exists)
        {
            throw new FileNotFoundException($"图片文件不存在：{imagePath}", imagePath);
        }

        if (fileInfo.Length == 0)
        {
            throw new InvalidDataException(
                $"图片文件是空文件（0 字节）：{Path.GetFileName(imagePath)}。" +
                "如果它位于 OneDrive/网盘目录，请先等文件同步完成再插入。");
        }

        Exception? lastIoFailure = null;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                using var stream = new FileStream(imagePath, FileMode.Open, FileAccess.Read, FileShare.Read);
                return DecodeWithWpf(stream, imagePath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 云同步占位文件/短暂被占用：稍候重试一次。
                lastIoFailure = ex;
                Thread.Sleep(IoRetryDelayMs);
            }
            catch (Exception ex) when (ex is NotSupportedException or FileFormatException or ArgumentException)
            {
                // WPF 不认识或拒绝的格式（WebP、部分杂牌截图格式等）：交给 Skia 回退。
                return DecodeWithSkia(imagePath, ex);
            }
        }

        throw new IOException(
            $"无法读取图片文件（可能正被其它程序占用或仍在云同步）：{Path.GetFileName(imagePath)}。请稍后重试。",
            lastIoFailure);
    }

    /// <summary>
    /// 归一为“可渲染/可存储”的冻结直通 Bgra32 位图。
    ///
    /// 两条真实缺陷共同决定这里的做法：
    /// 1) 32 位剪贴板 DIB 常把 alpha 整通道留 0——忠实转换得到“全透明”图片；
    /// 2) 预乘语义下 alpha=0 的来源会把颜色先抹成 0——补完 alpha 就成了“全黑”图片。
    /// 因此全程使用直通（非预乘）色彩：alpha 可以事后修复而不伤颜色；输出统一 Bgra32。
    /// </summary>
    public static BitmapSource NormalizeToRenderable(BitmapSource source)
    {
        if (source.IsFrozen && source.Format == PixelFormats.Bgra32 && !HasDeadAlphaChannel(source))
        {
            return source;
        }

        var width = source.PixelWidth;
        var height = source.PixelHeight;
        if (width <= 0 || height <= 0)
        {
            throw new InvalidDataException("The image has no valid pixel dimensions.");
        }

        var stride = width * 4;
        var pixels = new byte[stride * height];
        if (source.Format == PixelFormats.Bgra32)
        {
            source.CopyPixels(pixels, stride, 0);
        }
        else if (source.Format == PixelFormats.Pbgra32)
        {
            source.CopyPixels(pixels, stride, 0);
            // 预乘还原为直通色；alpha=0 的点保留原色字节，交给 alpha 修复。
            UnpremultiplyInPlace(pixels);
        }
        else
        {
            // 无 alpha 或其它格式：转直通 Bgra32，alpha 由转换器置 255，绝无预乘问题。
            var converted = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            converted.CopyPixels(pixels, stride, 0);
        }

        RepairDeadAlphaChannel(pixels);
        var writable = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
        writable.WritePixels(new Int32Rect(0, 0, width, height), pixels, stride, 0);
        writable.Freeze();
        return writable;
    }

    /// <summary>预乘 BGRA 还原为直通 BGRA；alpha=0/255 无需换算。</summary>
    private static void UnpremultiplyInPlace(byte[] pixels)
    {
        for (var index = 0; index + 3 < pixels.Length; index += 4)
        {
            var alpha = pixels[index + 3];
            if (alpha is 0 or 255)
            {
                continue;
            }

            pixels[index] = (byte)Math.Min(255, pixels[index] * 255 / alpha);
            pixels[index + 1] = (byte)Math.Min(255, pixels[index + 1] * 255 / alpha);
            pixels[index + 2] = (byte)Math.Min(255, pixels[index + 2] * 255 / alpha);
        }
    }

    /// <summary>
    /// Windows 剪贴板的 32 位 DIB 常把 alpha 字节整通道留 0（截图/扫描类来源），
    /// 转换/渲染/保存都会变成“全透明图片”。整幅 alpha 都为 0 视为“无透明度来源”，
    /// 强制不透明且不动颜色；有真实 alpha 的图片原样保留。
    /// </summary>
    private static void RepairDeadAlphaChannel(byte[] pixels)
    {
        var maxAlpha = 0;
        for (var index = 3; index < pixels.Length; index += 4)
        {
            if (pixels[index] > maxAlpha)
            {
                maxAlpha = pixels[index];
            }
        }

        if (maxAlpha != 0)
        {
            return;
        }

        for (var index = 3; index < pixels.Length; index += 4)
        {
            pixels[index] = 255;
        }
    }

    private static bool HasDeadAlphaChannel(BitmapSource source)
    {
        var width = source.PixelWidth;
        var height = source.PixelHeight;
        if (width <= 0 || height <= 0)
        {
            return false;
        }

        var pixels = new byte[width * height * 4];
        source.CopyPixels(pixels, width * 4, 0);
        for (var index = 3; index < pixels.Length; index += 4)
        {
            if (pixels[index] != 0)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>是否为 DIB 裸位图载荷（BITMAPINFOHEADER=40 / V4=108 / V5=124，无 BMP 文件头）。</summary>
    public static bool LooksLikeDibPayload(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 40)
        {
            return false;
        }

        var headerSize = payload[0] | (payload[1] << 8) | (payload[2] << 16) | (payload[3] << 24);
        return headerSize is 40 or 108 or 124;
    }

    /// <summary>编码为 PNG 字节（剪贴板载荷/序列化用）。失败返回 null。</summary>
    public static byte[]? EncodeToPngBytes(BitmapSource source)
    {
        try
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(NormalizeToRenderable(source)));
            using var buffer = new MemoryStream();
            encoder.Save(buffer);
            return buffer.ToArray();
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or IOException)
        {
            return null;
        }
    }

    /// <summary>WPF 编码写盘；编码器按扩展名选择，未知扩展名回退 PNG。</summary>
    public static void SaveBitmapSource(BitmapSource source, string filePath)
    {
        var directory = Path.GetDirectoryName(filePath);
        if (string.IsNullOrWhiteSpace(directory))
        {
            throw new InvalidOperationException("图片存储目录不可用。");
        }

        Directory.CreateDirectory(directory);
        var temporaryPath = $"{filePath}.{Guid.NewGuid():N}.tmp";
        BitmapEncoder encoder = Path.GetExtension(filePath).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => new JpegBitmapEncoder { QualityLevel = 95 },
            ".bmp" => new BmpBitmapEncoder(),
            ".tiff" => new TiffBitmapEncoder(),
            _ => new PngBitmapEncoder(),
        };
        try
        {
            encoder.Frames.Add(BitmapFrame.Create(source));
            using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                encoder.Save(stream);
            }

            File.Move(temporaryPath, filePath, overwrite: true);
        }
        finally
        {
            try
            {
                File.Delete(temporaryPath);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>从内存字节解码（剪贴板流/任意格式名都适用）：WPF 优先、Skia 回退。</summary>
    public static BitmapSource LoadFromBytes(byte[] payload, string? hintName = null)
    {
        if (payload is not { Length: > 0 })
        {
            throw new InvalidDataException("图像数据为空。");
        }

        var displayName = string.IsNullOrWhiteSpace(hintName) ? "剪贴板图像" : hintName;
        Exception? wpfFailure;
        try
        {
            using var stream = new MemoryStream(payload, writable: false);
            return FreezeOrCopy(DecodeWithWpf(stream, displayName));
        }
        catch (Exception ex) when (ex is NotSupportedException or FileFormatException or ArgumentException)
        {
            wpfFailure = ex;
        }

        try
        {
            using var skiaBitmap = SKBitmap.Decode(payload);
            return ConvertSkiaBitmap(skiaBitmap, displayName, wpfFailure!);
        }
        catch (Exception skiaFailure) when (skiaFailure is not InvalidDataException)
        {
            throw new InvalidDataException(
                $"无法解码图片：{displayName}。数据可能已损坏或格式不受支持。",
                new AggregateException(wpfFailure!, skiaFailure));
        }
    }

    /// <summary>常见图像文件魔数：用于在未知格式名下识别“这个载荷是不是图片”。</summary>
    public static bool LooksLikeImagePayload(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 8)
        {
            return false;
        }

        // PNG
        if (payload[0] == 0x89 && payload[1] == 0x50 && payload[2] == 0x4E && payload[3] == 0x47)
        {
            return true;
        }

        // JPEG
        if (payload[0] == 0xFF && payload[1] == 0xD8 && payload[2] == 0xFF)
        {
            return true;
        }

        // BMP
        if (payload[0] == (byte)'B' && payload[1] == (byte)'M')
        {
            return true;
        }

        // GIF
        if (payload[0] == (byte)'G' && payload[1] == (byte)'I' && payload[2] == (byte)'F')
        {
            return true;
        }

        // TIFF (little/big endian)
        if ((payload[0] == (byte)'I' && payload[1] == (byte)'I' && payload[2] == 0x2A) ||
            (payload[0] == (byte)'M' && payload[1] == (byte)'M' && payload[2] == 0x00))
        {
            return true;
        }

        // DIB（BITMAPINFOHEADER=40 / V4=108 / V5=124，无 BMP 文件头的裸位图）
        var headerSize = payload[0] | (payload[1] << 8) | (payload[2] << 16) | (payload[3] << 24);
        if (headerSize is 40 or 108 or 124)
        {
            return true;
        }

        // WEBP (RIFF....WEBP)
        return payload[0] == (byte)'R' && payload[1] == (byte)'I' && payload[2] == (byte)'F' && payload[3] == (byte)'F'
               && payload.Length >= 12 &&
               payload[8] == (byte)'W' && payload[9] == (byte)'E' && payload[10] == (byte)'B' && payload[11] == (byte)'P';
    }

    private static BitmapSource DecodeWithWpf(Stream stream, string imagePath)
    {
        var decoder = BitmapDecoder.Create(
            stream,
            BitmapCreateOptions.PreservePixelFormat,
            BitmapCacheOption.OnLoad);
        if (decoder.Frames.Count == 0)
        {
            throw new InvalidDataException($"文件不包含可解码的图像帧：{Path.GetFileName(imagePath)}");
        }

        return FreezeOrCopy(decoder.Frames[0]);
    }

    /// <summary>解码结果必须可跨线程使用：能冻结就冻结，否则像素级拷贝成 WriteableBitmap 再冻结。</summary>
    private static BitmapSource FreezeOrCopy(BitmapSource source)
    {
        if (source.IsFrozen)
        {
            return source;
        }

        if (source.CanFreeze)
        {
            source.Freeze();
            return source;
        }

        var width = source.PixelWidth;
        var height = source.PixelHeight;
        var stride = width * 4;
        var pixels = new byte[stride * height];
        source.CopyPixels(pixels, stride, 0);
        var writable = new WriteableBitmap(width, height, 96, 96, PixelFormats.Pbgra32, null);
        writable.WritePixels(new Int32Rect(0, 0, width, height), pixels, stride, 0);
        writable.Freeze();
        return writable;
    }

    private static BitmapSource DecodeWithSkia(string imagePath, Exception wpfFailure)
    {
        using var bitmap = SKBitmap.Decode(imagePath);
        return ConvertSkiaBitmap(bitmap, Path.GetFileName(imagePath), wpfFailure);
    }

    private static BitmapSource ConvertSkiaBitmap(SKBitmap? bitmap, string displayName, Exception wpfFailure)
    {
        try
        {
            if (bitmap is null)
            {
                throw new InvalidDataException("Skia 解码器无法识别该数据。");
            }

            // 统一到预乘 BGRA，与 WriteableBitmap(Pbgra32) 的内存布局一致，透明边缘不发黑。
            SKBitmap? converted = null;
            var source = bitmap;
            if (bitmap.ColorType != SKColorType.Bgra8888 || bitmap.AlphaType != SKAlphaType.Premul)
            {
                converted = new SKBitmap(new SKImageInfo(
                    bitmap.Width,
                    bitmap.Height,
                    SKColorType.Bgra8888,
                    SKAlphaType.Premul));
                if (!bitmap.CopyTo(converted))
                {
                    throw new InvalidDataException("Skia 像素格式转换失败。");
                }

                source = converted;
            }

            try
            {
                var writable = new WriteableBitmap(
                    source.Width, source.Height, 96, 96, PixelFormats.Pbgra32, null);
                writable.WritePixels(
                    new Int32Rect(0, 0, source.Width, source.Height),
                    source.GetPixels(),
                    source.RowBytes * source.Height,
                    source.RowBytes);
                writable.Freeze();
                return writable;
            }
            finally
            {
                converted?.Dispose();
            }
        }
        catch (Exception skiaFailure)
        {
            throw new InvalidDataException(
                $"无法解码图片：{displayName}。数据可能已损坏或格式不受支持。",
                new AggregateException(wpfFailure, skiaFailure));
        }
    }
}
