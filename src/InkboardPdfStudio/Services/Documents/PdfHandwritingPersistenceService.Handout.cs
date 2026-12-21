using System.IO;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Text;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;

namespace InkboardPdfStudio.Services.Documents;

public sealed partial class PdfHandwritingPersistenceService
{
    internal sealed record HandoutSource(byte[] Bytes, bool WithAnnotations);

    // The live ink and shapes are always drawn separately. If *every* annotation
    // in the chosen pages is an owned ink appearance, we can ask PDFium to
    // skip those appearances without rewriting a large PDF into a second buffer.
    // Foreign annotations, widgets, older unidentified ink, live pictures or
    // text marks require the normal flattening path.
    private static bool CanRenderInkOnly(byte[] bytes, IReadOnlyList<int> pages, CancellationToken token)
    {
        using var reader = PdfReaders.Open(bytes);
        using var pdf = new PdfDocument(reader);
        if (reader.IsEncrypted() || pdf.GetCatalog().GetPdfObject().ContainsKey(PdfName.AcroForm))
            return false;
        bool? attached = null;
        foreach (var number in pages)
        {
            token.ThrowIfCancellationRequested();
            if (number < 1 || number > pdf.GetNumberOfPages()) return false;
            var data = pdf.GetPage(number).GetPdfObject();
            if (!data.ContainsKey(PdfName.Annots)) continue;
            if (data.GetAsArray(PdfName.Annots) is not { } entries || entries.Size() > 100_000) return false;
            if (entries.Size() > 0 && !(attached ??= HasEditableAttachment(pdf))) return false;
            for (int i = 0; i < entries.Size(); i++)
            {
                if ((i & 63) == 0) token.ThrowIfCancellationRequested();
                if (entries.GetAsDictionary(i) is not { } entry ||
                    !PdfName.Ink.Equals(entry.GetAsName(PdfName.Subtype)) ||
                    !PdfMarkupWriter.OwnerValue.Equals(entry.GetAsName(PdfMarkupWriter.Owner)) ||
                    entry.GetAsString(PdfName.NM)?.ToUnicodeString()
                        .StartsWith(PdfMarkupWriter.InkPrefix, StringComparison.Ordinal) != true)
                    return false;
            }
        }
        return !reader.HasRebuiltXref();
    }

    internal static HandoutSource HandoutBackground(string input, HandwritingDocumentState snapshot,
        IReadOnlyList<int> pages, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (pages.Count > 0 && snapshot.RestoredLayout == null && snapshot.EditedContent == null &&
            snapshot.FileRevision?.Current.Bytes is { } original &&
            snapshot.Images is not { Count: > 0 } && snapshot.TextStudio?.Marks is not { Count: > 0 } &&
            CanRenderInkOnly(original, pages, token))
            return new(original, WithAnnotations: false);

        // This intermediate document never leaves memory. Remove saved Inkboard
        // appearances before applying the current (possibly unsaved) layers.
        using var data = new MemoryStream();
        using (var pdf = new PdfDocument(OpenSource(input, snapshot), new PdfWriter(data)))
        {
            if (pdf.GetReader().IsEncrypted() || pages.Count == 0 ||
                pages.Any(n => n < 1 || n > pdf.GetNumberOfPages()))
                throw new InvalidDataException("当前文档无法导出所选页。");
            token.ThrowIfCancellationRequested();
            PreserveDetachedAnnotations(pdf, token);
            RemoveInkAnnotations(pdf);
            token.ThrowIfCancellationRequested();
            PdfPictureStore.Update(pdf, snapshot, flatten: true);
            token.ThrowIfCancellationRequested();
            PdfMarkupWriter.Update(pdf, snapshot.TextStudio, flatten: true);
            RemoveAssociatedPayload(pdf);
        }
        token.ThrowIfCancellationRequested();
        return new(data.ToArray(), WithAnnotations: true);
    }

    // New pages are upright with origin (0,0). Reproject live handwriting
    // directly onto that coordinate system, regardless of source rotation.
    internal static void DrawHandoutObjects(PdfPage page, HandwritingPageState? ink,
        IEnumerable<HandwritingShapeState> shapes, CancellationToken token)
    {
        if (ink != null) DrawPageStrokes(page, ink, token);
        var space = PageCoordinates.FromPage(page);
        var layout = ink is { LayoutWidth: > 0, LayoutHeight: > 0 }
            ? new System.Windows.Size(ink.LayoutWidth, ink.LayoutHeight) : space.Size;
        PdfCanvas? canvas = null;
        foreach (var shape in shapes)
        {
            token.ThrowIfCancellationRequested();
            if (shape.Width <= 0 || shape.Height <= 0) continue;
            var bounds = ShapeBounds(space, layout, shape);
            PaintShape(canvas ??= new PdfCanvas(page), bounds, shape, ShapeScale(space, layout));
        }

        // These streams belong to the fresh handout page. Never re-encode
        // content streams taken from the source PDF.
        for (var i = 0; i < page.GetContentStreamCount(); i++)
            PdfInkCompression.Pack(page.GetContentStream(i), token: token);
    }
}
