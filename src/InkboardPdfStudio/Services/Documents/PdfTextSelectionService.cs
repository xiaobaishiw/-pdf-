using System.IO;
using System.Windows;
using iText.Kernel.Pdf;
using InkboardPdfStudio.Services.PdfEngine;
using InkboardPdfStudio.Services.Text;
using InkPdfDocumentInfo = InkboardPdfStudio.Models.PdfDocumentInfo;

namespace InkboardPdfStudio.Services.Documents;

/// <summary>PDF parsing never runs on the pointer thread. Reuse a page until the source snapshot changes.</summary>
public sealed class PdfTextSelectionService : IPdfTextSelectionService
{
    private readonly object _lock = new();
    private readonly Dictionary<(PdfEngineDocument Document, int Page), (PdfPageAnalysis Analysis, PageTextIndex Index)> _cache = new();
    private readonly LinkedList<(PdfEngineDocument Document, int Page)> _lru = new();
    private const int Capacity = 64;

    public void Invalidate(PdfEngineDocument? document)
    {
        lock (_lock)
        {
            foreach (var key in _cache.Keys.Where(k => k.Document == document).ToArray())
            {
                _cache.Remove(key);
                _lru.Remove(key);
            }
        }
    }

    public bool TryGetPage(InkPdfDocumentInfo document, int page, out PdfPageAnalysis analysis, out PageTextIndex index)
    {
        lock (_lock)
        {
            if (document.EngineDocument is { } snapshot && _cache.TryGetValue((snapshot, page), out var value))
            {
                _lru.Remove((snapshot, page));
                _lru.AddFirst((snapshot, page));
                (analysis, index) = value;
                return true;
            }
        }
        analysis = null!;
        index = null!;
        return false;
    }

    public async Task<(PdfPageAnalysis Analysis, PageTextIndex Index)> ReadPageAsync(InkPdfDocumentInfo document,
        int page, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (page < 1 || page > document.PageCount) throw new ArgumentOutOfRangeException(nameof(page));
        if (TryGetPage(document, page, out var analysis, out var index)) return (analysis, index);
        return await PdfRenderGate.RunAsync(() =>
        {
            token.ThrowIfCancellationRequested();
            using var reader = new PdfReader(document.EngineDocument?.OpenReadStream() ?? File.OpenRead(document.FilePath));
            using var pdf = new PdfDocument(reader);
            var content = PdfPageAnalysis.Read(pdf.GetPage(page), token);
            var text = new PageTextIndex(content.Space, content.Lines);
            token.ThrowIfCancellationRequested();
            if (document.EngineDocument is { } snapshot)
            {
                lock (_lock)
                {
                    if (_cache.TryAdd((snapshot, page), (content, text))) _lru.AddFirst((snapshot, page));
                    if (_lru.Count > Capacity)
                    {
                        _cache.Remove(_lru.Last!.Value);
                        _lru.RemoveLast();
                    }
                }
            }
            return Task.FromResult((content, text));
        }, token).ConfigureAwait(false);
    }

    public async Task<string> ExtractTextAsync(InkPdfDocumentInfo document, int pageNumber, Rect selectionBounds,
        Size displaySize, CancellationToken cancellationToken = default)
    {
        // Preserve the region extractor's complete-fragment contract for noninteractive callers.
        // Interactive drag, copy and markup all use the same character range instead.
        if (!Valid(selectionBounds, displaySize)) return string.Empty;
        var (_, page) = await ReadPageAsync(document, pageNumber, cancellationToken).ConfigureAwait(false);
        var region = page.Space.FromView(selectionBounds, displaySize);
        return string.Join(Environment.NewLine, page.Lines.Where(l => l.Bounds.IntersectsWith(region))
            .Select(l => l.Text.Trim())).Trim();
    }

    public async Task<bool> HasTextAtAsync(InkPdfDocumentInfo document, int pageNumber, Rect probeBounds, Size displaySize,
        CancellationToken cancellationToken = default)
    {
        if (pageNumber < 1 || pageNumber > document.PageCount || !Valid(probeBounds, displaySize)) return false;
        var (_, page) = await ReadPageAsync(document, pageNumber, cancellationToken).ConfigureAwait(false);
        var rect = page.Space.FromView(probeBounds, displaySize);
        return page.Hit(rect.TopLeft + new Vector(rect.Width / 2, rect.Height / 2), Math.Min(2, rect.Height / 2));
    }

    public async Task<PdfTextSelectionResult> SelectTextAsync(InkPdfDocumentInfo document, int pageNumber, Rect selectionBounds,
        Size displaySize, CancellationToken cancellationToken = default)
    {
        if (!Valid(selectionBounds, displaySize)) return PdfTextSelectionResult.Empty;
        var (_, page) = await ReadPageAsync(document, pageNumber, cancellationToken).ConfigureAwait(false);
        var range = page.Within(pageNumber, page.Space.FromView(selectionBounds, displaySize));
        return range is null ? PdfTextSelectionResult.Empty :
            new(range.Text, range.Quads.Select(q => page.Space.ToView(q.Bounds, displaySize)).ToArray());
    }

    private static bool Valid(Rect bounds, Size size) => bounds.Width > 0 && bounds.Height > 0 && size.Width > 0 && size.Height > 0;
}
