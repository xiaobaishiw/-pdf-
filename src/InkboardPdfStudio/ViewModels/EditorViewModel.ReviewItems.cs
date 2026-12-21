using System.Windows;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.PdfEngine;
using InkboardPdfStudio.Services.Text;

namespace InkboardPdfStudio.ViewModels;

public sealed partial class EditorViewModel
{
    internal event EventHandler? ReviewContentChanged;
    internal event EventHandler? RecallChanged;
    private RecallFrame? _recall;
    internal RecallFrame? Recall => _recall?.Document == _documentVersion ? _recall : null;

    internal void DisplayRecall(RecallFrame? frame)
    {
        if (frame == null && _recall == null) return;
        _recall = frame;
        RecallChanged?.Invoke(this, EventArgs.Empty);
    }

    private ReviewAgain _again = new();
    internal (int Document, int Edit, long Text) ReviewRevision => (_documentVersion, _documentChangeVersion, _textIndexRevision);

    // Keep the expensive parse only while the panel is open. An immutable PDF
    // snapshot changes on structural edits; pen work alone never reparses it.
    internal sealed class ReviewBrowser(EditorViewModel editor, bool includeAreaCandidates = false)
    {
        private PdfEngineDocument? _source;
        private ReviewCollection? _original;
        internal (int Document, int Edit, long Text)? Revision { get; private set; }
        internal bool IsCurrentFor(EditorViewModel owner) => ReferenceEquals(editor, owner) && Current;
        internal bool Current => Revision == editor.ReviewRevision && editor.IsPdfDocument && editor.HasDocument && !editor.IsPdfEditing;

        internal async Task<ReviewAgainIndex> IndexAgainAsync(ReviewCollection collection, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var rows = collection.Items;
            var pages = rows.Where(ReviewBatch.Grouped).Select(x => x.PageNumber).Distinct();
            var snapshots = CapturePages(pages);
            await editor.OpenAgainListAsync().WaitAsync(token);
            if (!Current) throw new OperationCanceledException(token);
            var list = editor._again;
            return await Task.Run(() => ReviewAgainIndex.Build(list, rows, snapshots, token), token);
        }

        internal ReviewBatch CaptureBatch(ReviewItem[] items, int? available = null)
        {
            var pages = items.Where(ReviewBatch.Grouped).Select(i => i.PageNumber).Distinct();
            return new(editor._documentVersion, items, CapturePages(pages), available);
        }

        internal async Task<ReviewBatch.Match?> CheckBatchAsync(
            ReviewBatch batch, ReviewItem[] current, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!Current || batch.Document != editor._documentVersion) return null;
            var pages = CapturePages(batch.InkPages);
            return await Task.Run(() => batch.Reconcile(current, pages, token), token);
        }

        private Dictionary<int, HandwritingPageState> CapturePages(IEnumerable<int> pages)
        {
            var captured = new Dictionary<int, HandwritingPageState>();
            foreach (var page in pages)
            {
                if (!editor._pageInkStrokes.TryGetValue(page, out var strokes) || strokes.Count == 0 ||
                    editor.PageSpace(page) is not { } space) continue;
                var size = editor.TryGetDocumentPageLayoutMetrics(page, out var w, out var h) && w > 0 && h > 0
                    ? new Size(w, h) : space.Size;
                captured[page] = InkSnapshotCache.Capture(strokes, page, size.Width, size.Height);
            }
            return captured;
        }

        internal async Task<ReviewCollection?> ReadAsync(CancellationToken token)
        {
            Revision = null;
            if (editor._currentDocument?.EngineDocument is not { } source || editor.IsPdfEditing) return null;
            await editor._restoreOcr.WaitAsync(token);
            var revision = editor.ReviewRevision;
            bool Valid() => ReferenceEquals(editor._currentDocument?.EngineDocument, source) && revision == editor.ReviewRevision &&
                editor.IsPdfDocument && editor.HasDocument && !editor.IsPdfEditing;
            if (_original == null || source != _source)
            {
                ReviewCollection result;
                try { result = await Task.Run(() => ReviewCollection.FromPdf(source, token), token); }
                catch (Exception ex) when (ex is not OperationCanceledException) { result = new([], 1, false); }
                token.ThrowIfCancellationRequested();
                if (!Valid()) return null;
                _source = source;
                _original = result;
            }
            token.ThrowIfCancellationRequested();
            if (!Valid()) return null;
            var ink = new Dictionary<ReviewItem, PageHighlighters>();
            var resolved = new Dictionary<ReviewItem, ReviewItem[]>();
            var all = editor.CaptureReviewItems(ink, token);
            if (includeAreaCandidates) all.AddRange(editor.CaptureReviewAreas(token));
            all.AddRange(_original.Items);
            var unavailable = _original.Unavailable;
            var excerptPages = all.Where(i => !i.IsArea && (i.Quads.Length > 0 || ink.ContainsKey(i))).GroupBy(i => i.PageNumber).ToArray();
            foreach (var group in excerptPages)
            {
                token.ThrowIfCancellationRequested();
                if (!Valid()) return null;
                try
                {
                    var index = await editor.ReadTextPageAsync(group.Key, token);
                    if (index == null) { unavailable++; continue; }
                    await Task.Run(() =>
                    {
                        foreach (var item in group)
                        {
                            token.ThrowIfCancellationRequested();
                            if (ink.TryGetValue(item, out var highlighters))
                            {
                                resolved[item] = highlighters.Resolve(index, token);
                                continue;
                            }
                            if (index.MarkedRange(group.Key, item.Quads, token) is { Text.Length: > 0 } range)
                                resolved[item] = [item with { Quote = range.Text, Mask = RecallMask.From(range, index.Space.Size) }];
                        }
                    }, token);
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { unavailable++; }
            }
            token.ThrowIfCancellationRequested();
            if (!Valid()) return null;
            var rows = new List<ReviewItem>(all.Count);
            foreach (var item in all)
            {
                if (resolved.TryGetValue(item, out var entries)) rows.AddRange(entries);
                else rows.Add(item);
            }
            var sorted = rows.OrderBy(i => i.PageNumber).ThenBy(i => i.Fraction.Y).ThenBy(i => i.Fraction.X).ToArray();
            Revision = revision;
            return new(sorted, unavailable, _original.Limited);
        }
    }

    // The panel explicitly requests these candidates for its opt-in filter.
    // A regular review or handout never gets extra questions merely because
    // the author drew a rectangle around part of a page.
    private IEnumerable<ReviewItem> CaptureReviewAreas(CancellationToken token)
    {
        foreach (var (page, shapes) in _pageShapeAnnotations)
        {
            if (page < 1 || page > TotalPages || shapes.Count == 0 || PageSpace(page) == null ||
                !TryGetDocumentPageLayoutMetrics(page, out var w, out var h) || !(w > 0 && h > 0)) continue;
            foreach (var box in shapes)
            {
                token.ThrowIfCancellationRequested();
                if (box.PageNumber != page || !(box.BaseWidth > 0 && box.BaseHeight > 0) ||
                    (box.StrokeColor.A == 0 && box.FillColor.A == 0)) continue;
                var rect = new Rect(box.BaseX, box.BaseY, box.BaseWidth, box.BaseHeight);
                if (RecallMask.Box(rect, new(w, h)) is not { } area) continue;
                yield return new ReviewItem(page, ReviewKind.Mark, "矩形框", "查看框内图文", area.Focus, box.StrokeColor)
                    { Quads = [TextQuad.FromRect(rect)], Mask = area };
            }
        }
    }

    // Snapshot WPF objects on their dispatcher. Do not commit a pending stroke,
    // change pages or force the active selection to produce a list of notes.
    private List<ReviewItem> CaptureReviewItems(Dictionary<ReviewItem, PageHighlighters> ink, CancellationToken token)
    {
        var rows = new List<ReviewItem>();
        foreach (var mark in _studio.Marks)
        {
            token.ThrowIfCancellationRequested();
            if (PageSpace(mark.PageNumber) is not { } space) continue;
            var quads = mark.Quads(space).Where(q => space.Bounds.IntersectsWith(q.Bounds)).ToArray();
            if (quads.Length == 0) continue;
            var label = mark.Kind switch
            {
                PdfTextMarkKind.Highlight => "高亮", PdfTextMarkKind.Underline => "下划线", _ => "删除线"
            };
            rows.Add(new(mark.PageNumber, ReviewKind.Mark, label, "",
                ReviewItem.Relative(quads[0].Center, space.Size), mark.Color) { Quads = quads });
        }
        foreach (var (page, comments) in _pageCommentAnnotations)
        {
            if (page < 1 || page > TotalPages || comments.Count == 0 || PageSpace(page) is not { } space) continue;
            foreach (var note in comments)
            {
                token.ThrowIfCancellationRequested();
                if (note == PendingComment || (note.IsTextComment && string.IsNullOrWhiteSpace(note.Text))) continue;
                var placement = ReviewItem.Relative(new Point(note.BaseX, note.BaseY), space.Size);
                rows.Add(new(page, ReviewKind.Comment, note.IsLayerComment ? "图层批注" : "文字批注",
                    note.Text.Trim(), placement, note.MarkerColor));
            }
        }
        var pointsLeft = 500_000;
        foreach (var (page, strokes) in _pageInkStrokes)
        {
            if (page < 1 || page > TotalPages || strokes.Count == 0 || PageSpace(page) is not { } space) continue;
            var size = TryGetDocumentPageLayoutMetrics(page, out var width, out var height) && width > 0 && height > 0
                ? new Size(width, height) : space.Size;
            foreach (var group in strokes.GroupBy(s => s.DrawingAttributes.IsHighlighter))
            {
                token.ThrowIfCancellationRequested();
                var first = group.MinBy(s => s.StylusPoints[0].Y)!;
                var start = first.StylusPoints[0];
                var point = ReviewItem.Relative(new Point(start.X, start.Y), size);
                var item = new ReviewItem(page, ReviewKind.Ink, group.Key ? "荧光笔" : "手写笔迹", "",
                    point, first.DrawingAttributes.Color, group.Count()) { Highlighter = group.Key };
                rows.Add(item);
                if (group.Key && PageHighlighters.Capture(item, group, space, size, ref pointsLeft, token) is { } paths)
                    ink.Add(item, paths);
            }
        }
        return rows;
    }
}
