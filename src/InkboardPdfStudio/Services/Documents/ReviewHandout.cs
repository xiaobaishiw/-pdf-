using System.IO;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.Services.Ocr;
using iText.IO.Image;
using iText.Kernel.Geom;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;
using iText.Kernel.Pdf.Navigation;
using iText.Kernel.Pdf.Xobject;
using PDFtoImage;
using SkiaSharp;

namespace InkboardPdfStudio.Services.Documents;

/// <summary>Fresh image pages with vector ink. Never copy page trees, actions or attachments.</summary>
internal static class ReviewHandout
{
    internal sealed record Sheet(int Number, float Width, float Height, int Pixels);
    internal sealed record Result(int Pages, int Summary, bool MissingGlyphs, int Searchable, int SkippedLines);
    internal readonly record struct Progress(string Message, int CompletedSheets);

    internal static Result Write(string source, string destination, HandwritingDocumentState state,
        ReviewSelection selection, bool includeNotes, IProgress<Progress>? progress, CancellationToken token,
        IReadOnlyDictionary<int, RecognizedPage>? searchable = null)
    {
        if (selection.Pages.Length == 0) throw new InvalidDataException("尚未选择需要导出的页。");
        var sheets = new List<Sheet>();
        var summary = 0;
        var navigation = includeNotes ? new HandoutNavigation() : null;
        var missing = false;
        var text = searchable == null ? null : new HandoutText(state, searchable);
        ExportFile.WriteStream(source, destination, ".pdf", output =>
        {
            var background = PdfHandwritingPersistenceService.HandoutBackground(source, state, selection.Pages, token);
            using var reader = PdfReaders.Open(background.Bytes);
            using var input = new PdfDocument(reader);
            foreach (var number in selection.Pages)
            {
                token.ThrowIfCancellationRequested();
                var sourcePage = input.GetPage(number);
                if (text != null) PdfSearchLayer.CheckPage(sourcePage, number, token);
                sheets.Add(Measure(sourcePage, number));
            }
            if (text == null) input.Close();

            using var writer = new PdfWriter(output);
            writer.SetCloseStream(false);
            using var pdf = new PdfDocument(writer);
            pdf.GetDocumentInfo().SetTitle("复习讲义");
            var outline = pdf.GetOutlines(false);
            var inks = state.Pages.ToDictionary(p => p.PageNumber);
            var shapes = (state.Shapes ?? []).ToLookup(p => p.PageNumber);
            using var renders = new SheetRenderer(background, token);
            for (var i = 0; i < sheets.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                var sheet = sheets[i];
                progress?.Report(new($"正在导出讲义 {i + 1} / {sheets.Count} · 原第 {sheet.Number} 页", i));
                var png = renders.Read(sheet);
                token.ThrowIfCancellationRequested();
                var page = pdf.AddNewPage(new PageSize(sheet.Width, sheet.Height));
                navigation?.Register(sheet.Number, page);
                outline.AddOutline($"原第 {sheet.Number} 页").AddDestination(PdfExplicitDestination.CreateFit(page));
                var image = new PdfImageXObject(ImageDataFactory.Create(png));
                new PdfCanvas(page).AddXObjectFittedIntoRectangle(image, new Rectangle(0, 0, sheet.Width, sheet.Height));
                image.Flush();
                var ink = inks.GetValueOrDefault(sheet.Number);
                if (i + 1 < sheets.Count && ink is { Strokes.Count: >= 20 })
                    renders.Prepare(sheets[i + 1]);
                PdfHandwritingPersistenceService.DrawHandoutObjects(page, ink, shapes[sheet.Number], token);
                text?.Append(input.GetPage(sheet.Number), sheet.Number, page, ink, token);
                page.Flush();
            }
            text?.Complete(pdf, token);
            if (text is { SearchablePages: 0 })
                throw new InvalidDataException("入选页没有可用正文。请先识别或校对，或取消勾选「正文可搜索」。");
            if (navigation != null)
            {
                token.ThrowIfCancellationRequested();
                progress?.Report(new("正在排版重点摘录…", sheets.Count));
                missing = ReviewAppendix.Append(pdf, selection, token, navigation);
                summary = pdf.GetNumberOfPages() - sheets.Count;
                navigation.Complete(sheets.Count, summary);
            }
            token.ThrowIfCancellationRequested();
            progress?.Report(new("正在检查讲义…", sheets.Count));
        }, path => Verify(path, sheets, summary, text, navigation, token), token, state.FileRevision?.Current);
        return new(sheets.Count, summary, missing, text?.SearchablePages ?? 0, text?.SkippedLines ?? 0);
    }

    internal static Sheet Measure(PdfPage sourcePage, int number)
    {
        var space = PageCoordinates.FromPage(sourcePage);
        var w = space.Size.Width * space.UserUnit;
        var h = space.Size.Height * space.UserUnit;
        if (!double.IsFinite(w + h) || w < 1 || h < 1 || w > 14400 || h > 14400)
            throw new InvalidDataException($"第 {number} 页的尺寸不适合导出，请检查页面大小。");
        // 180 dpi, bounded by a long edge and pixel budget for posters.
        var scale = Math.Min(2.5, Math.Min(4096 / Math.Max(w, h), Math.Sqrt(9_000_000 / (w * h))));
        return new(number, (float)w, (float)h, (int)Math.Ceiling(Math.Max(w, h) * scale));
    }

    // Overlap one normal-size background with expensive vector work. The PDF
    // writer always stays on one thread, and only the immutable input is shared.
    // Drain the pending render before the temporary output can be released.
    private sealed class SheetRenderer(PdfHandwritingPersistenceService.HandoutSource source,
        CancellationToken token) : IDisposable
    {
        private readonly CancellationTokenSource _stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        private Task<byte[]>? _pending;
        private int _pendingNumber;

        public void Prepare(Sheet sheet)
        {
            if (sheet.Pixels > 2800 || Environment.ProcessorCount < 4 || token.IsCancellationRequested)
                return;
            var memory = GC.GetGCMemoryInfo();
            if (memory.MemoryLoadBytes + 128L * 1024 * 1024 > memory.HighMemoryLoadThresholdBytes)
                return;
            _pendingNumber = sheet.Number;
            _pending = Render(source, sheet, _stop.Token);
        }

        public byte[] Read(Sheet sheet)
        {
            if (_pending != null && _pendingNumber != sheet.Number)
                throw new InvalidDataException("讲义待处理页与所选页面不一致。");
            var task = _pending ?? Render(source, sheet, token);
            _pending = null;
            return task.GetAwaiter().GetResult();
        }

        public void Dispose()
        {
            if (_pending is { } task)
            {
                // We only get here with work outstanding when the writer failed
                // or was cancelled. Preserve that exception and observe this task.
                _stop.Cancel();
                ((Task)task).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing).GetAwaiter().GetResult();
            }
            _stop.Dispose();
        }
    }

    internal static Task<byte[]> Render(PdfHandwritingPersistenceService.HandoutSource background,
        Sheet sheet, CancellationToken token) =>
        PdfRenderGate.RunAsync(async () =>
        {
            var options = new RenderOptions
            {
                Dpi = 180,
                Width = sheet.Width >= sheet.Height ? sheet.Pixels : null,
                Height = sheet.Width < sheet.Height ? sheet.Pixels : null,
                WithAspectRatio = true,
                BackgroundColor = SKColors.White,
                WithAnnotations = background.WithAnnotations,
                AntiAliasing = PdfAntiAliasing.All,
                UseTiling = true
            };
            await foreach (var bitmap in Conversion.ToImagesAsync(background.Bytes, new[] { sheet.Number - 1 }, null,
                options, token).ConfigureAwait(false))
            {
                using (bitmap)
                {
                    token.ThrowIfCancellationRequested();
                    if (Math.Abs(bitmap.Width - (double)bitmap.Height * sheet.Width / sheet.Height) >
                        Math.Max(3, bitmap.Width * .004) || (long)bitmap.Width * bitmap.Height > 10_000_000)
                        throw new InvalidDataException($"无法核对第 {sheet.Number} 页的方向或裁剪区域。");
                    return Encode(bitmap, token);
                }
            }
            throw new InvalidDataException("原页面渲染失败，未导出讲义。");
        }, token);

    // A white PDF page is normally fully opaque, but PDFium tags the bitmap
    // as premultiplied. Prove opacity before borrowing a three-channel view.
    // Otherwise iText decodes every RGBA sample and emits a second mask image.
    internal static byte[] Encode(SKBitmap source, CancellationToken token)
    {
        static bool Opaque(SKBitmap bitmap, CancellationToken token)
        {
            if (bitmap.AlphaType == SKAlphaType.Opaque) return true;
            if (bitmap.ColorType is not (SKColorType.Bgra8888 or SKColorType.Rgba8888)) return false;
            var pixels = bitmap.GetPixelSpan();
            for (var y = 0; y < bitmap.Height; y++)
            {
                if ((y & 63) == 0) token.ThrowIfCancellationRequested();
                var row = pixels.Slice(y * bitmap.RowBytes, bitmap.Width * 4);
                for (var x = 3; x < row.Length; x += 4)
                    if (row[x] != 255) return false;
            }
            return true;
        }

        using var view = new SKBitmap();
        var opaque = Opaque(source, token) && view.InstallPixels(source.Info.WithAlphaType(SKAlphaType.Opaque),
            source.GetPixels(), source.RowBytes);
        using var png = (opaque ? view : source).Encode(SKEncodedImageFormat.Png, 100);
        GC.KeepAlive(source);
        return png?.ToArray() ?? throw new InvalidDataException("无法生成讲义页面。");
    }

    private static void Verify(string path, List<Sheet> sheets, int summary, HandoutText? text,
        HandoutNavigation? navigation, CancellationToken token)
    {
        using var reader = new PdfReader(path);
        using var pdf = new PdfDocument(reader);
        var catalog = pdf.GetCatalog().GetPdfObject();
        if (reader.HasRebuiltXref() || reader.IsEncrypted() || pdf.GetNumberOfPages() != sheets.Count + summary ||
            catalog.ContainsKey(PdfName.AF) || catalog.ContainsKey(PdfName.AcroForm) || catalog.ContainsKey(PdfName.OpenAction) ||
            catalog.ContainsKey(PdfName.AA) || catalog.GetAsDictionary(PdfName.Names)?.ContainsKey(PdfName.JavaScript) == true ||
            catalog.GetAsDictionary(PdfName.Names)?.ContainsKey(PdfName.EmbeddedFiles) == true)
            throw new InvalidDataException("讲义完整性检查未通过。");
        for (var i = 0; i < pdf.GetNumberOfPages(); i++)
        {
            token.ThrowIfCancellationRequested();
            var page = pdf.GetPage(i + 1);
            var size = page.GetPageSize();
            if (page.GetContentStreamCount() == 0 || page.GetPdfObject().ContainsKey(PdfName.AA) ||
                i < sheets.Count && (page.GetPdfObject().ContainsKey(PdfName.Annots) ||
                    Math.Abs(size.GetWidth() - sheets[i].Width) > .05 ||
                    Math.Abs(size.GetHeight() - sheets[i].Height) > .05 ||
                    page.GetResources().GetResource(PdfName.XObject)?.Size() != 1))
                throw new InvalidDataException($"讲义第 {i + 1} 页校验失败，未覆盖目标。");
            if (i < sheets.Count) text?.Verify(page, sheets[i].Number, token);
            else if (navigation != null) navigation.Check(page, i + 1);
            else throw new InvalidDataException("讲义中出现预期之外的摘录页。");
        }
    }
}
