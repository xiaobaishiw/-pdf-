using InkboardPdfStudio.Services.PdfEngine;
using InkboardPdfStudio.Services.Text;
using iText.Kernel.Pdf;

namespace InkboardPdfStudio.Services.Documents;

public sealed partial class PdfHandwritingPersistenceService
{
    // A PDF processor may preserve /Annots but discard associated files.
    // The owner tag alone cannot recreate an editable layer in that case.
    internal static bool HasEditableAttachment(PdfDocument pdf)
    {
        var files = pdf.GetAssociatedFiles();
        if (files == null) return false;
        for (int i = files.Size() - 1; i >= 0; --i)
        {
            var spec = files.GetAsDictionary(i);
            if (spec != null && IsInkboardPayload(spec) && PayloadStream(spec) != null) return true;
        }
        return false;
    }

    // Called only on the output document before replacing any live layers.
    // Keep the names, appearance streams, geometry, colors and reply links.
    // Remove only our private claim to manage these annotations. Otherwise
    // the new attachment would hide them on the next open, including in
    // older readers that understand Inkboard's ownership convention.
    private static void PreserveDetachedAnnotations(PdfDocument pdf, CancellationToken token = default)
    {
        if (HasEditableAttachment(pdf)) return;
        for (var n = 1; n <= pdf.GetNumberOfPages(); n++)
        {
            token.ThrowIfCancellationRequested();
            if (pdf.GetPage(n).GetPdfObject().GetAsArray(PdfName.Annots) is not { } entries) continue;
            for (var i = 0; i < entries.Size(); i++)
            {
                if ((i & 127) == 0) token.ThrowIfCancellationRequested();
                if (entries.GetAsDictionary(i) is not { } item || !AnnotationDisplay.Managed(item)) continue;
                item.Remove(PdfMarkupWriter.Owner);
                item.SetModified();
            }
        }
    }
}
