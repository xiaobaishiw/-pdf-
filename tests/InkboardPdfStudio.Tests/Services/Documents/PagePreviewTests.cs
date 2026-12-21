using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.PdfEngine;
using iText.Kernel.Geom;
using iText.Kernel.Pdf;

namespace InkboardPdfStudio.Tests.Services.Documents;

internal static class PagePreviewTests
{
    internal static void Run()
    {
        CacheRespectsByteAndPageLimits();
        ScheduleProtectsVisiblePages();
        PreviewLimitsDoNotChangePageGeometry();
    }

    private static void CacheRespectsByteAndPageLimits()
    {
        static BitmapSource Image(int width)
        {
            var bitmap = new WriteableBitmap(width, 10, 96, 96, PixelFormats.Bgra32, null);
            bitmap.Freeze();
            return bitmap;
        }
        var cache = new PageImageCache(3, 1000);
        var one = Image(10);
        cache.Store((1, 72), one);
        cache.Store((2, 72), Image(10));
        TestAssert.True(cache.TryGet((1, 72), out var recent));
        TestAssert.Same(one, recent);
        cache.Store((3, 72), Image(10));
        TestAssert.True(!cache.TryGet((2, 72), out _), "Least recently used image was retained over budget.");
        TestAssert.True(cache.TryGet((1, 72), out _));
        TestAssert.Equal(800L, cache.Bytes);
        cache.Store((3, 72), Image(2));
        TestAssert.Equal(480L, cache.Bytes);
        cache.Store((7, 150), Image(30));
        TestAssert.True(!cache.TryGet((7, 150), out _));
        TestAssert.Equal(480L, cache.Bytes);
        cache.Store((3, 240), Image(3));
        cache.Store((4, 72), Image(3));
        TestAssert.Equal(3, cache.Count);
        TestAssert.True(!cache.TryGet((1, 72), out _));
        cache.Invalidate([3]);
        TestAssert.Equal(1, cache.Count);
        TestAssert.True(cache.TryGet((4, 72), out _), "Editing another page must not flush this bitmap.");
        TestAssert.Equal(120L, cache.Bytes);
        cache.Clear();
        TestAssert.Equal(0L, cache.Bytes);
        TestAssert.Equal(0, cache.Count);
    }

    private static void ScheduleProtectsVisiblePages()
    {
        var pages = PagePreviewPlan.Schedule(12, 12, 15, 1000, _ => 20, 100);
        TestAssert.True(pages.SequenceEqual([12, 13, 14, 15, 11]), "Prefetch outranked a visible page.");
        TestAssert.True(PagePreviewPlan.Schedule(3, 1, 5, 8, _ => 100, 50).SequenceEqual([3, 4, 2, 5, 1]));
        TestAssert.True(PagePreviewPlan.Schedule(1000, 1000, 1000, 1000, _ => 1).SequenceEqual([1000, 999, 998]));
        TestAssert.True(PagePreviewPlan.Schedule(1, 1, 1, 1, _ => 1).SequenceEqual([1]));
        TestAssert.Equal(240, PagePreviewPlan.RenderDpi(2));
        TestAssert.Equal(240, PagePreviewPlan.RenderDpi(8));
        TestAssert.Equal(108, PagePreviewPlan.RenderDpi(1));
        TestAssert.True(!PagePreviewPlan.For(595, 842, 4).Limited);
        TestAssert.True(PagePreviewPlan.For(6000, 3000, 4).Bytes <= 4 * PagePreviewPlan.MaxPixels);
    }

    private static void PreviewLimitsDoNotChangePageGeometry()
    {
        var folder = Directory.CreateTempSubdirectory("inkboard-preview-");
        var path = System.IO.Path.Combine(folder.FullName, "posters.pdf");
        try
        {
            using (var pdf = new PdfDocument(new PdfWriter(path)))
            {
                pdf.AddNewPage(new PageSize(2400, 1600));
                pdf.AddNewPage(new PageSize(120, 6000));
                pdf.AddNewPage(new PageSize(6000, 120)).SetRotation(90);
            }
            var engine = new CommercialPdfEngine();
            var document = engine.OpenDocument(path);
            for (var page = 1; page <= 3; page++)
            {
                var layout = engine.GetPageLayout(document, page);
                var bitmap = (BitmapSource)engine.RenderPage(document, page, 4).GetAwaiter().GetResult();
                Console.WriteLine($"PREVIEW {layout.Width}x{layout.Height}pt -> {bitmap.PixelWidth}x{bitmap.PixelHeight}px");
                TestAssert.True(bitmap.IsFrozen);
                TestAssert.True(Math.Max(bitmap.PixelWidth, bitmap.PixelHeight) <= PagePreviewPlan.MaxEdge);
                TestAssert.True((long)bitmap.PixelWidth * bitmap.PixelHeight <= PagePreviewPlan.MaxPixels);
                TestAssert.True(Math.Abs(bitmap.PixelWidth - bitmap.PixelHeight * layout.Width / layout.Height) <= 2);
                TestAssert.Equal(page == 1 ? 2400d : 120d, layout.Width);
                TestAssert.Equal(page == 1 ? 1600d : 6000d, layout.Height);
            }
        }
        finally { folder.Delete(true); }
    }
}
