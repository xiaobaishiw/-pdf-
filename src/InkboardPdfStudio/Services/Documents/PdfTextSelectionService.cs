using System.IO;
using System.Windows;
using iText.Kernel.Geom;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas.Parser;
using iText.Kernel.Pdf.Canvas.Parser.Data;
using iText.Kernel.Pdf.Canvas.Parser.Filter;
using iText.Kernel.Pdf.Canvas.Parser.Listener;
using InkPdfDocumentInfo = InkboardPdfStudio.Models.PdfDocumentInfo;
using InkboardPdfStudio.Services.PdfEngine;

namespace InkboardPdfStudio.Services.Documents;

public sealed class PdfTextSelectionService : IPdfTextSelectionService
{
    public async Task<string> ExtractTextAsync(InkPdfDocumentInfo document, int pageNumber, Rect selectionBounds, Size displaySize, CancellationToken cancellationToken = default)
        => (await SelectTextAsync(document, pageNumber, selectionBounds, displaySize, cancellationToken).ConfigureAwait(false)).Text;

    public Task<PdfTextSelectionResult> SelectTextAsync(InkPdfDocumentInfo document, int pageNumber, Rect selectionBounds, Size displaySize, CancellationToken cancellationToken = default)
        => PdfRenderGate.RunAsync(() => Task.FromResult(SelectTextCore(document, pageNumber, selectionBounds, displaySize, cancellationToken)), cancellationToken);

    private static PdfTextSelectionResult SelectTextCore(InkPdfDocumentInfo document, int pageNumber, Rect selectionBounds, Size displaySize, CancellationToken cancellationToken)
    {
        if (pageNumber < 1 || pageNumber > document.PageCount)
        {
            throw new ArgumentOutOfRangeException(nameof(pageNumber), pageNumber, "The requested page is outside the document range.");
        }

        if (displaySize.Width <= 0 || displaySize.Height <= 0)
        {
            return PdfTextSelectionResult.Empty;
        }

        if (selectionBounds.Width <= 0 || selectionBounds.Height <= 0)
        {
            return PdfTextSelectionResult.Empty;
        }

        var normalizedSelection = NormalizeSelection(selectionBounds, displaySize);
        if (normalizedSelection.Width <= 0 || normalizedSelection.Height <= 0)
        {
            return PdfTextSelectionResult.Empty;
        }

        PdfPage page;
        Rectangle pageSize;
        if (document.EngineDocument is PdfEngineDocument engineDocument)
        {
            var layout = engineDocument.PageLayouts[pageNumber - 1];
            using var reader = new PdfReader(engineDocument.OpenReadStream());
            using var pdfDocument = new PdfDocument(reader);
            page = pdfDocument.GetPage(pageNumber);
            pageSize = new Rectangle(0, 0, (float)layout.Width, (float)layout.Height);

            var pdfSelection = MapSelectionToPdfRegion(normalizedSelection, displaySize, pageSize);
            if (pdfSelection.GetWidth() <= 0 || pdfSelection.GetHeight() <= 0)
            {
                return PdfTextSelectionResult.Empty;
            }

            cancellationToken.ThrowIfCancellationRequested();

            var strategy = new LocationTextExtractionStrategy();
            var listener = new FilteredTextEventListener(strategy, new TextRegionEventFilter(pdfSelection));
            var selectedText = PdfTextExtractor.GetTextFromPage(page, listener).Trim();
            if (string.IsNullOrWhiteSpace(selectedText))
            {
                return PdfTextSelectionResult.Empty;
            }

            var highlightBounds = CollectHighlightBounds(page, pageSize, pdfSelection, displaySize);
            return new PdfTextSelectionResult(selectedText, highlightBounds);
        }

        var fullPath = System.IO.Path.GetFullPath(document.FilePath);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("The selected PDF file does not exist.", fullPath);
        }

        using (var reader = new PdfReader(fullPath))
        using (var pdfDocument = new PdfDocument(reader))
        {
            page = pdfDocument.GetPage(pageNumber);
            pageSize = page.GetPageSizeWithRotation();

            var pdfSelection = MapSelectionToPdfRegion(normalizedSelection, displaySize, pageSize);
            if (pdfSelection.GetWidth() <= 0 || pdfSelection.GetHeight() <= 0)
            {
                return PdfTextSelectionResult.Empty;
            }

            cancellationToken.ThrowIfCancellationRequested();

            var strategy = new LocationTextExtractionStrategy();
            var listener = new FilteredTextEventListener(strategy, new TextRegionEventFilter(pdfSelection));
            var selectedText = PdfTextExtractor.GetTextFromPage(page, listener).Trim();
            if (string.IsNullOrWhiteSpace(selectedText))
            {
                return PdfTextSelectionResult.Empty;
            }

            var highlightBounds = CollectHighlightBounds(page, pageSize, pdfSelection, displaySize);
            return new PdfTextSelectionResult(selectedText, highlightBounds);
        }
    }

    private static IReadOnlyList<Rect> CollectHighlightBounds(PdfPage page, Rectangle pageSize, Rectangle pdfSelection, Size displaySize)
    {
        var collector = new TextGlyphCollector();
        var processor = new PdfCanvasProcessor(collector);
        processor.ProcessPageContent(page);

        var displayRects = collector.Glyphs
            .Where(glyph => glyph.Bounds.Overlaps(pdfSelection))
            .Select(glyph => MapPdfRectToDisplayRect(glyph.Bounds, pageSize, displaySize))
            .Where(rect => rect.Width > 0 && rect.Height > 0)
            .ToList();

        if (displayRects.Count == 0)
        {
            return Array.Empty<Rect>();
        }

        return MergeDisplayRects(displayRects);
    }

    private static Rect NormalizeSelection(Rect selectionBounds, Size displaySize)
    {
        var left = Math.Clamp(selectionBounds.Left, 0, displaySize.Width);
        var top = Math.Clamp(selectionBounds.Top, 0, displaySize.Height);
        var right = Math.Clamp(selectionBounds.Right, 0, displaySize.Width);
        var bottom = Math.Clamp(selectionBounds.Bottom, 0, displaySize.Height);

        var normalizedLeft = Math.Min(left, right);
        var normalizedTop = Math.Min(top, bottom);
        var normalizedRight = Math.Max(left, right);
        var normalizedBottom = Math.Max(top, bottom);

        return new Rect(
            normalizedLeft,
            normalizedTop,
            Math.Max(0, normalizedRight - normalizedLeft),
            Math.Max(0, normalizedBottom - normalizedTop));
    }

    private static Rectangle MapSelectionToPdfRegion(Rect selectionBounds, Size displaySize, Rectangle pageSize)
    {
        var pageWidth = pageSize.GetWidth();
        var pageHeight = pageSize.GetHeight();

        var left = (selectionBounds.Left / displaySize.Width) * pageWidth;
        var right = (selectionBounds.Right / displaySize.Width) * pageWidth;
        var top = pageHeight - ((selectionBounds.Top / displaySize.Height) * pageHeight);
        var bottom = pageHeight - ((selectionBounds.Bottom / displaySize.Height) * pageHeight);

        return new Rectangle(
            (float)left,
            (float)bottom,
            (float)Math.Max(0, right - left),
            (float)Math.Max(0, top - bottom));
    }

    private static Rect MapPdfRectToDisplayRect(Rectangle pdfRect, Rectangle pageSize, Size displaySize)
    {
        var pageWidth = Math.Max(1f, pageSize.GetWidth());
        var pageHeight = Math.Max(1f, pageSize.GetHeight());

        var left = (pdfRect.GetLeft() / pageWidth) * displaySize.Width;
        var right = (pdfRect.GetRight() / pageWidth) * displaySize.Width;
        var top = displaySize.Height - ((pdfRect.GetTop() / pageHeight) * displaySize.Height);
        var bottom = displaySize.Height - ((pdfRect.GetBottom() / pageHeight) * displaySize.Height);

        return new Rect(
            left,
            top,
            Math.Max(0, right - left),
            Math.Max(0, bottom - top));
    }

    private static IReadOnlyList<Rect> MergeDisplayRects(IEnumerable<Rect> rects)
    {
        const double horizontalGapTolerance = 4;
        const double lineTolerance = 4;

        var ordered = rects
            .OrderBy(rect => rect.Top)
            .ThenBy(rect => rect.Left)
            .ToList();

        if (ordered.Count == 0)
        {
            return Array.Empty<Rect>();
        }

        var merged = new List<Rect>();
        foreach (var rect in ordered)
        {
            if (merged.Count == 0)
            {
                merged.Add(rect);
                continue;
            }

            var last = merged[^1];
            var sameLine = Math.Abs(rect.Top - last.Top) <= lineTolerance;
            var closeEnough = rect.Left <= last.Right + horizontalGapTolerance;

            if (sameLine && closeEnough)
            {
                merged[^1] = Unite(last, rect);
                continue;
            }

            merged.Add(rect);
        }

        return merged;
    }

    private static Rect Unite(Rect left, Rect right)
    {
        var mergedLeft = Math.Min(left.Left, right.Left);
        var mergedTop = Math.Min(left.Top, right.Top);
        var mergedRight = Math.Max(left.Right, right.Right);
        var mergedBottom = Math.Max(left.Bottom, right.Bottom);

        return new Rect(
            mergedLeft,
            mergedTop,
            Math.Max(0, mergedRight - mergedLeft),
            Math.Max(0, mergedBottom - mergedTop));
    }

    private static Rectangle Unite(Rectangle left, Rectangle right)
    {
        var mergedLeft = Math.Min(left.GetLeft(), right.GetLeft());
        var mergedBottom = Math.Min(left.GetBottom(), right.GetBottom());
        var mergedRight = Math.Max(left.GetRight(), right.GetRight());
        var mergedTop = Math.Max(left.GetTop(), right.GetTop());

        return new Rectangle(
            (float)mergedLeft,
            (float)mergedBottom,
            (float)Math.Max(0, mergedRight - mergedLeft),
            (float)Math.Max(0, mergedTop - mergedBottom));
    }

    private sealed class TextGlyphCollector : IEventListener
    {
        private static readonly ICollection<EventType> SupportedEvents = new[] { EventType.RENDER_TEXT };
        private readonly List<PdfTextGlyph> _glyphs = new();

        public IReadOnlyList<PdfTextGlyph> Glyphs => _glyphs;

        public void EventOccurred(IEventData data, EventType type)
        {
            if (type != EventType.RENDER_TEXT || data is not TextRenderInfo textRenderInfo)
            {
                return;
            }

            foreach (var characterRenderInfo in textRenderInfo.GetCharacterRenderInfos())
            {
                var text = characterRenderInfo.GetText();
                if (string.IsNullOrEmpty(text))
                {
                    continue;
                }

                var ascent = characterRenderInfo.GetAscentLine().GetBoundingRectangle();
                var descent = characterRenderInfo.GetDescentLine().GetBoundingRectangle();
                var bounds = Unite(ascent, descent);

                if (bounds.GetWidth() <= 0 || bounds.GetHeight() <= 0)
                {
                    continue;
                }

                _glyphs.Add(new PdfTextGlyph(text, bounds));
            }
        }

        public ICollection<EventType> GetSupportedEvents() => SupportedEvents;
    }

    private sealed record PdfTextGlyph(string Text, Rectangle Bounds);
}
