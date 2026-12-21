using System.IO;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Text;
using iText.Kernel.Pdf;

namespace InkboardPdfStudio.Services.PdfEngine;

/// <summary>Only page and thumbnail previews use this plan. The OCR, editing,
/// signing checks, file transactions and embedded metadata all read the source.</summary>
internal readonly record struct AnnotationDisplay(bool Visible, bool Mixed, HashSet<int>? Legacy)
{
    internal static bool Managed(PdfDictionary data) =>
        PdfMarkupWriter.OwnerValue.Equals(data.GetAsName(PdfMarkupWriter.Owner)) &&
        data.GetAsString(PdfName.NM)?.ToUnicodeString() is { } name &&
        (name.StartsWith(PdfMarkupWriter.InkPrefix, StringComparison.Ordinal) ||
         name.StartsWith(PdfMarkupWriter.MarkPrefix, StringComparison.Ordinal) ||
         name.StartsWith(PdfPictureStore.Prefix, StringComparison.Ordinal));

    private static bool VisibleMarkup(PdfDictionary data) =>
        ((data.GetAsNumber(PdfName.F)?.IntValue() ?? 0) & 35) == 0 &&
        data.GetAsName(PdfName.Subtype)?.GetValue() is "Highlight" or "Underline" or "StrikeOut" or
            "Squiggly" or "Text" or "FreeText" or "Ink" or "Stamp" or "Square" or "Circle" or
            "Line" or "Polygon" or "PolyLine" or "Caret";

    internal static AnnotationDisplay Inspect(PdfPage page, int number,
        PdfHandwritingPersistenceService.LegacyInkReader oldInk, Lazy<bool> attached, PageLinks? links = null)
    {
        try
        {
            if (page.GetPdfObject().GetAsArray(PdfName.Annots) is not { } items ||
                items.Size() > 100_000) return default;
            var external = false;
            var own = false;
            HashSet<int>? legacy = null;
            for (int i = 0; i < items.Size(); i++)
            {
                if (items.GetAsDictionary(i) is not { } data) continue;
                if (Managed(data) && attached.Value) { own = true; continue; }
                if (PdfName.Ink.Equals(data.GetAsName(PdfName.Subtype)) && oldInk.Matches(page, number, data))
                {
                    (legacy ??= []).Add(i);
                    own = true;
                    continue;
                }
                if (links != null && PdfName.Link.Equals(data.GetAsName(PdfName.Subtype)))
                    links.Collect(number, data);
                if (VisibleMarkup(data)) external = true;
            }
            return new(external, own && external, legacy);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // An incomplete annotation must not prevent opening the page.
            return default;
        }
    }

    // A mixed page must never bake the saved Inkboard layers into the bitmap.
    // Read into a separate cursor and copy just this page with third-party
    // markup. Never change the PDF backing any edit, save or OCR operation.
    internal byte[] Isolate(byte[] source, int number, CancellationToken token)
    {
        using var reader = PdfReaders.Open(source);
        using var original = new PdfDocument(reader);
        if (reader.IsEncrypted()) throw new InvalidDataException();
        var page = original.GetPage(number);
        var data = page.GetPdfObject();
        if (data.GetAsArray(PdfName.Annots) is not { } array || array.Size() > 100_000)
            throw new InvalidDataException();
        var retained = new PdfArray();
        for (int i = 0; i < array.Size(); i++)
        {
            if ((i & 127) == 0) token.ThrowIfCancellationRequested();
            if (array.GetAsDictionary(i) is not { } item || Legacy?.Contains(i) == true ||
                Managed(item) || !VisibleMarkup(item)) continue;
            retained.Add(item);
        }
        data.Put(PdfName.Annots, retained);
        using var buffer = new MemoryStream();
        using (var result = new PdfDocument(new PdfWriter(buffer, new WriterProperties()
            .SetCompressionLevel(CompressionConstants.NO_COMPRESSION))))
        {
            token.ThrowIfCancellationRequested();
            result.AddPage(page.CopyTo(result));
        }
        token.ThrowIfCancellationRequested();
        return buffer.ToArray();
    }
}
