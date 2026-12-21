using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Annot;
using iText.Kernel.Pdf.Canvas;
using iText.Kernel.Pdf.Xobject;
using InkboardPdfStudio.Editor.Ink;
using PdfRect = iText.Kernel.Geom.Rectangle;

namespace InkboardPdfStudio.Services.Text;

/// <summary>Keep imported pictures movable in Inkboard and visible in standard viewers using stamp appearances.</summary>
internal static class PdfPictureStore
{
    internal const string Prefix = "Inkboard:Image:";
    private static readonly PdfName Preview = new("InkboardImage");

    internal static IReadOnlyDictionary<string, BitmapSource> Read(PdfDocument pdf, HandwritingDocumentState state)
    {
        var images = new Dictionary<string, BitmapSource>(StringComparer.Ordinal);
        if (state.Images is not { Count: > 0 }) return images;
        foreach (var group in state.Images.GroupBy(i => i.PageNumber))
        {
            if (group.Key < 1 || group.Key > pdf.GetNumberOfPages()) continue;
            var wanted = group.Select(i => i.ImageId).ToHashSet();
            foreach (var stamp in pdf.GetPage(group.Key).GetAnnotations().Where(a => PdfMarkupWriter.Owned(a, Prefix)))
            {
                var id = stamp.GetName().ToUnicodeString()[Prefix.Length..];
                if (!wanted.Contains(id) || images.ContainsKey(id) || stamp.GetPdfObject().GetAsStream(Preview) is not { } stream) continue;
                try
                {
                    var width = stream.GetAsNumber(PdfName.Width)?.IntValue() ?? 0;
                    var height = stream.GetAsNumber(PdfName.Height)?.IntValue() ?? 0;
                    if (width < 1 || height < 1 || (long)width * height > 40_000_000) continue;
                    var rgb = stream.GetBytes();
                    var alpha = stream.GetAsStream(PdfName.SMask)?.GetBytes();
                    if (rgb.Length != width * height * 3 || alpha != null && alpha.Length != width * height) continue;
                    var pixels = new byte[width * height * 4];
                    for (var i = 0; i < width * height; i++)
                    {
                        pixels[4 * i] = rgb[i * 3 + 2];
                        pixels[4 * i + 1] = rgb[i * 3 + 1];
                        pixels[4 * i + 2] = rgb[i * 3];
                        pixels[4 * i + 3] = alpha?[i] ?? 255;
                    }
                    var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
                    bitmap.Freeze();
                    images[id] = bitmap;
                }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    // Legacy files may still have the separate local resource.
                    Infrastructure.DebugLog.Write($"Picture recovery failed ({error.GetType().Name}).");
                }
            }
        }
        return images;
    }

    internal static void Update(PdfDocument pdf, HandwritingDocumentState state, bool flatten)
    {
        if (state.PictureAssets is null) return;
        var available = new Dictionary<string, PdfImageXObject>();
        var previous = new List<(PdfPage Page, PdfAnnotation Stamp)>();
        for (int n = 1; n <= pdf.GetNumberOfPages(); n++)
        {
            var page = pdf.GetPage(n);
            foreach (var annotation in page.GetAnnotations().Where(a => PdfMarkupWriter.Owned(a, Prefix)))
            {
                var id = annotation.GetName().ToUnicodeString()[Prefix.Length..];
                if (annotation.GetPdfObject().GetAsStream(Preview) is { } stream)
                    available.TryAdd(id, new PdfImageXObject(stream));
                previous.Add((page, annotation));
            }
        }
        foreach (var (page, stamp) in previous) page.RemoveAnnotation(stamp);
        foreach (var item in state.Images ?? [])
        {
            if (item.PageNumber < 1 || item.PageNumber > pdf.GetNumberOfPages() || item.Width <= 0 || item.Height <= 0)
                throw new InvalidDataException("图片的页面或位置无效。");
            if (!available.TryGetValue(item.ImageId, out var image))
            {
                if (!state.PictureAssets.TryGetValue(item.ImageId, out var asset))
                    throw new InvalidDataException("找不到旧版文档引用的图片，已停止保存以免丢失内容。");
                image = Create(pdf, asset);
                available.Add(item.ImageId, image);
            }
            var page = pdf.GetPage(item.PageNumber);
            var space = PageCoordinates.FromPage(page);
            var rotate = Matrix.Identity;
            rotate.RotateAt(item.Rotation, item.X + item.Width / 2, item.Y + item.Height / 2);
            var q = TextQuad.FromRect(new(item.X, item.Y, item.Width, item.Height)).Map(rotate.Transform).Map(space.ToPdf);
            var box = q.Bounds;
            var dx = q.BottomRight - q.BottomLeft;
            var dy = q.TopLeft - q.BottomLeft;
            void Draw(PdfCanvas canvas, double x, double y)
            {
                canvas.SaveState().AddXObjectWithTransformationMatrix(image, (float)dx.X, (float)dx.Y, (float)dy.X, (float)dy.Y,
                    (float)(q.BottomLeft.X - x), (float)(q.BottomLeft.Y - y)).RestoreState();
                canvas.Release();
            }
            if (flatten) Draw(new PdfCanvas(page, true), 0, 0);
            else
            {
                var rect = new PdfRect((float)box.X, (float)box.Y, (float)box.Width, (float)box.Height);
                var stamp = new PdfStampAnnotation(rect);
                var form = new PdfFormXObject(new PdfRect(0, 0, rect.GetWidth(), rect.GetHeight()));
                Draw(new PdfCanvas(form, pdf), box.X, box.Y);
                stamp.SetName(new PdfString(Prefix + item.ImageId));
                stamp.SetNormalAppearance(form.GetPdfObject());
                stamp.GetPdfObject().Put(PdfMarkupWriter.Owner, PdfMarkupWriter.OwnerValue);
                stamp.GetPdfObject().Put(Preview, image.GetPdfObject());
                stamp.SetFlag(PdfAnnotation.PRINT);
                page.AddAnnotation(stamp);
            }
        }
    }

    private static PdfImageXObject Create(PdfDocument pdf, BitmapSource asset)
    {
        var source = asset.Format == PixelFormats.Bgra32 ? asset : new FormatConvertedBitmap(asset, PixelFormats.Bgra32, null, 0);
        var width = source.PixelWidth;
        var height = source.PixelHeight;
        var count = checked(width * height);
        var pixels = new byte[checked(count * 4)];
        source.CopyPixels(pixels, width * 4, 0);
        var rgb = new byte[count * 3];
        var alpha = new byte[count];
        var transparent = false;
        for (int i = 0; i < count; i++)
        {
            rgb[i * 3] = pixels[4 * i + 2];
            rgb[i * 3 + 1] = pixels[4 * i + 1];
            rgb[i * 3 + 2] = pixels[4 * i];
            alpha[i] = pixels[4 * i + 3];
            transparent |= alpha[i] != 255;
        }
        PdfStream Layer(byte[] data, PdfName mode)
        {
            var stream = new PdfStream(data);
            stream.Put(PdfName.Type, PdfName.XObject);
            stream.Put(PdfName.Subtype, PdfName.Image);
            stream.Put(PdfName.Width, new PdfNumber(width));
            stream.Put(PdfName.Height, new PdfNumber(height));
            stream.Put(PdfName.BitsPerComponent, new PdfNumber(8));
            stream.Put(PdfName.ColorSpace, mode);
            stream.MakeIndirect(pdf);
            return stream;
        }
        var picture = Layer(rgb, PdfName.DeviceRGB);
        if (transparent) picture.Put(PdfName.SMask, Layer(alpha, PdfName.DeviceGray));
        return new PdfImageXObject(picture);
    }
}
