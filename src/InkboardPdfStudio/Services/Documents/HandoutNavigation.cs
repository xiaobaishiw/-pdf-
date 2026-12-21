using System.IO;
using iText.IO.Font;
using iText.Kernel.Pdf;

namespace InkboardPdfStudio.Services.Documents;

/// <summary>Only headings drawn in this export may link back to its own fresh
/// body pages. Never import annotations, actions or names from the source.</summary>
internal sealed class HandoutNavigation
{
    private readonly record struct Sheet(int Index, PdfIndirectReference Reference);
    private readonly record struct Heading(int Sheet, float X, float Y, float Width, float Height)
    {
        internal string Label => $"前往正文第 {Sheet} 页";
        internal float[] Rectangle => [X, Y, X + Width, Y + Height];
    }

    private readonly Dictionary<int, Sheet> _sheets = [];
    private readonly Dictionary<int, List<Heading>> _headings = [];
    private int _lastSheet;

    internal void Register(int number, PdfPage generated)
    {
        var index = generated.GetDocument().GetNumberOfPages();
        if (index != _sheets.Count + 1) throw Unexpected();
        _sheets.Add(number, new(index, generated.GetPdfObject().GetIndirectReference()));
    }

    internal string Link(PdfPage appendix, int sourceNumber, float x, float y, float width, float height)
    {
        var pdf = appendix.GetDocument();
        var index = pdf.GetNumberOfPages();
        if (index <= _sheets.Count || !_sheets.TryGetValue(sourceNumber, out var sheet) ||
            sheet.Index < Math.Max(_lastSheet, 1) || sheet.Index > _lastSheet + 1)
            throw Unexpected();
        _lastSheet = sheet.Index;
        var heading = new Heading(sheet.Index, x, y, width, height);
        var page = appendix.GetPdfObject();
        if (!_headings.TryGetValue(index, out var list))
        {
            _headings.Add(index, list = []);
            if (page.ContainsKey(PdfName.Annots)) throw Unexpected();
            page.Put(PdfName.Annots, new PdfArray());
        }
        list.Add(heading);

        GeneratedPageLink.Add(pdf, page, sheet.Reference, heading.Rectangle, heading.Label);
        return heading.Label;
    }

    internal void Complete(int pages, int appendix)
    {
        if (_lastSheet != pages || _sheets.Count != pages || _headings.Count != appendix) throw Unexpected();
        // Keep the verification manifest independent of the PDF writer.
        _sheets.Clear();
    }

    internal void Check(PdfPage page, int number)
    {
        var pdf = page.GetDocument();
        var owner = page.GetPdfObject();
        if (!_headings.TryGetValue(number, out var expected) ||
            owner.GetAsArray(PdfName.Annots) is not { } items || items.Size() != expected.Count)
            throw Unexpected();

        for (var i = 0; i < items.Size(); i++)
        {
            var heading = expected[i];
            if (!GeneratedPageLink.Valid(items.GetAsDictionary(i), owner,
                    pdf.GetPage(heading.Sheet).GetPdfObject().GetIndirectReference(), heading.Rectangle, heading.Label))
                throw Unexpected();
        }
    }

    private static InvalidDataException Unexpected() => new("摘录页与讲义正文的链接校验失败，未覆盖目标。");
}

/// <summary>A plain, in-file destination with an explicit page object. The
/// caller supplies the rectangle of the label it actually painted. The same
/// strict seven entries are required after reopening the finished file.</summary>
internal static class GeneratedPageLink
{
    internal static void Add(PdfDocument pdf, PdfDictionary page, PdfIndirectReference target, float[] rectangle, string label)
    {
        var link = new PdfDictionary();
        link.MakeIndirect(pdf);
        link.Put(PdfName.Type, PdfName.Annot);
        link.Put(PdfName.Subtype, PdfName.Link);
        link.Put(PdfName.P, page.GetIndirectReference());
        link.Put(PdfName.Rect, new PdfArray(rectangle));
        link.Put(PdfName.Border, new PdfArray(new float[] { 0, 0, 0 }));
        link.Put(PdfName.Contents, new PdfString(label, PdfEncodings.UNICODE_BIG));
        link.Put(PdfName.Dest, new PdfArray { target, PdfName.Fit });
        page.GetAsArray(PdfName.Annots).Add(link);
    }

    internal static bool Valid(PdfDictionary? link, PdfDictionary owner, PdfIndirectReference target,
        float[] rectangle, string label)
    {
        if (link == null || link is PdfStream || link.Size() != 7 ||
            !PdfName.Annot.Equals(link.GetAsName(PdfName.Type)) ||
            !PdfName.Link.Equals(link.GetAsName(PdfName.Subtype)) ||
            link.GetAsDictionary(PdfName.P)?.GetIndirectReference() != owner.GetIndirectReference() ||
            link.GetAsString(PdfName.Contents)?.ToUnicodeString() != label ||
            !Matches(link.GetAsArray(PdfName.Rect), rectangle) ||
            !Matches(link.GetAsArray(PdfName.Border), [0, 0, 0]) ||
            link.GetAsArray(PdfName.Dest) is not { } destination || destination.Size() != 2 ||
            destination.GetAsDictionary(0)?.GetIndirectReference() != target ||
            !PdfName.Fit.Equals(destination.GetAsName(1)))
            return false;
        return true;
    }

    private static bool Matches(PdfArray? values, float[] expected)
    {
        if (values == null || values.Size() != expected.Length) return false;
        for (var i = 0; i < expected.Length; i++)
            if (values.GetAsNumber(i)?.DoubleValue() != expected[i]) return false;
        return true;
    }
}
