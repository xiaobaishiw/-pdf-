using System.Windows;
using InkboardPdfStudio.Services.PdfEngine;
using InkboardPdfStudio.Services.Text;
using iText.Kernel.Pdf;

namespace InkboardPdfStudio.Services.Documents;

internal sealed record LocalDestination(int Page, Point? Fraction);

/// <summary>Resolve page references only. Nothing from the PDF is passed to an action executor.</summary>
internal sealed class LocalDestinations(PdfDocument pdf, PdfEnginePageLayout[] layouts, CancellationToken token)
{
    private Dictionary<string, PdfObject>? _names;

    internal LocalDestination? Read(PdfDictionary item, ref bool limited, bool link = false)
    {
        var destination = item.Get(PdfName.Dest);
        if (link && (item.ContainsKey(PdfName.AA) || item.ContainsKey(PdfName.A) && item.ContainsKey(PdfName.Dest)))
            return null;
        if (destination == null && item.GetAsDictionary(PdfName.A) is { } action &&
            PdfName.GoTo.Equals(action.GetAsName(PdfName.S)))
        {
            if (link && (action.ContainsKey(PdfName.Next) || action.ContainsKey(PdfName.F))) return null;
            destination = action.Get(PdfName.D);
        }
        if (destination is PdfString or PdfName)
        {
            var key = NameOf(destination);
            if (key.Length is 0 or > 1024) return null;
            var catalog = pdf.GetCatalog().GetPdfObject();
            var legacy = destination is PdfName name
                ? catalog.GetAsDictionary(PdfName.Dests)?.Get(name) : null;
            _names ??= ReadNames(catalog, token, ref limited);
            destination = legacy ?? _names.GetValueOrDefault(key);
        }
        if (destination is PdfDictionary wrapper) destination = wrapper.Get(PdfName.D);
        if (destination is not PdfArray array || array.Size() < 2 || array.GetAsDictionary(0) is not { } page ||
            link && (!IsLocalView(array) || page.GetIndirectReference() == null)) return null;
        var number = pdf.GetPageNumber(page);
        if (number < 1 || number > layouts.Length) return null;
        return new(number, Location(array, layouts[number - 1].Coordinates));
    }

    private static bool IsLocalView(PdfArray array)
    {
        var kind = array.GetAsName(1)?.GetValue();
        var length = kind switch
        {
            "Fit" or "FitB" => 2,
            "FitH" or "FitBH" or "FitV" or "FitBV" => 3,
            "XYZ" => 5,
            "FitR" => 6,
            _ => 0
        };
        if (array.Size() != length) return false;
        for (var i = 2; i < length; i++)
        {
            if (kind != "FitR" && array.Get(i) is PdfNull) continue;
            if (array.GetAsNumber(i) is not { } n || !double.IsFinite(n.DoubleValue())) return false;
        }
        return true;
    }

    private static string NameOf(PdfObject? key) => key switch
    {
        PdfString value => value.ToUnicodeString(),
        PdfName name => name.GetValue(),
        _ => ""
    };

    private static Dictionary<string, PdfObject> ReadNames(PdfDictionary catalog, CancellationToken token, ref bool limited)
    {
        var names = new Dictionary<string, PdfObject>(StringComparer.Ordinal);
        var root = catalog.GetAsDictionary(PdfName.Names)?.GetAsDictionary(PdfName.Dests);
        if (root == null) return names;
        var todo = new Stack<PdfDictionary>();
        var seen = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
        todo.Push(root);
        var budget = 65536;
        while (todo.TryPop(out var node))
        {
            token.ThrowIfCancellationRequested();
            if (!seen.Add(node)) { limited = true; continue; }
            if (node.GetAsArray(PdfName.Kids) is { } kids)
                for (var i = 0; i < kids.Size(); i++)
                {
                    if (--budget < 0) { limited = true; return names; }
                    if (kids.GetAsDictionary(i) is { } child) todo.Push(child);
                }
            if (node.GetAsArray(PdfName.Names) is not { } values) continue;
            for (var i = 0; i + 1 < values.Size(); i += 2)
            {
                if (--budget < 0) { limited = true; return names; }
                if ((i & 255) == 0) token.ThrowIfCancellationRequested();
                var key = NameOf(values.Get(i));
                if (key.Length is > 0 and <= 1024 && values.Get(i + 1) is { } dest) names.TryAdd(key, dest);
            }
        }
        return names;
    }

    private static Point? Location(PdfArray array, PageCoordinates page)
    {
        double? Coordinate(int i) => array.Size() > i && array.GetAsNumber(i)?.DoubleValue() is double value &&
            double.IsFinite(value) ? value : null;
        var kind = array.GetAsName(1)?.GetValue();
        double? left = kind is "XYZ" or "FitR" or "FitV" or "FitBV" ? Coordinate(2) : null;
        double? top = kind switch
        {
            "XYZ" => Coordinate(3),
            "FitR" => Coordinate(5),
            "FitH" or "FitBH" => Coordinate(2),
            _ => null
        };
        if (left == null && top == null) return null;
        var point = page.FromPdf(left ?? page.X, top ?? page.Y + page.Height);
        return new(Math.Clamp(point.X / page.Size.Width, 0, 1), Math.Clamp(point.Y / page.Size.Height, 0, 1));
    }
}
