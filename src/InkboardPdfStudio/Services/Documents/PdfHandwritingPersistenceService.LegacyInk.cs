using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Text;
using iText.Kernel.Pdf;
using InkboardPdfStudio.Services.PdfEngine;

namespace InkboardPdfStudio.Services.Documents;

public sealed partial class PdfHandwritingPersistenceService
{
    // v0.2.2 did not tag its ink. Use the same strict test when suppressing
    // saved appearances in the viewer as when migrating them on a save.
    private sealed record LegacyLine(StrokeProjection Ink, System.Windows.Media.Color Color)
    {
        internal bool Matches(PdfDictionary data, PdfArray path)
        {
            static bool Near(PdfArray a, int i, double n, double tolerance = .0051) =>
                a.GetAsNumber(i) is { } v && Math.Abs(v.DoubleValue() - n) < tolerance;

            var bounds = Ink.Bounds;
            if (path.Size() != Ink.PagePoints.Count * 2 ||
                data.GetAsArray(PdfName.C) is not { } color || color.Size() != 3 ||
                !Near(color, 0, Color.R / 255d, .00006) || !Near(color, 1, Color.G / 255d, .00006) ||
                !Near(color, 2, Color.B / 255d, .00006) ||
                data.GetAsArray(PdfName.Rect) is not { } rect || rect.Size() != 4 ||
                !Near(rect, 0, bounds.GetLeft(), .02) || !Near(rect, 1, bounds.GetBottom(), .02) ||
                !Near(rect, 2, bounds.GetRight(), .02) || !Near(rect, 3, bounds.GetTop(), .02)) return false;
            for (int i = 0; i < Ink.PagePoints.Count; i++)
            {
                var point = Ink.PagePoints[i];
                if (!Near(path, i * 2, point.X) || !Near(path, i * 2 + 1, point.Y)) return false;
            }
            return true;
        }
    }

    private static PdfArray? LegacyPath(PdfDictionary data)
    {
        if (data.ContainsKey(PdfName.NM) || data.ContainsKey(PdfMarkupWriter.Owner) ||
            data.ContainsKey(PdfName.T) || data.ContainsKey(PdfName.Contents) ||
            data.GetAsNumber(PdfName.F)?.IntValue() != 4 ||
            data.GetAsDictionary(PdfName.AP)?.GetAsStream(PdfName.N) == null ||
            data.GetAsArray(PdfName.Border) is not { } border || border.Size() != 3 ||
            border.GetAsNumber(0)?.DoubleValue() != 0 || border.GetAsNumber(1)?.DoubleValue() != 0 ||
            border.GetAsNumber(2)?.DoubleValue() != 0 ||
            data.GetAsArray(PdfName.InkList) is not { } list || list.Size() != 1) return null;
        return list.GetAsArray(0);
    }

    // Compute membership before removing any annotations. A single tagged ink
    // means the page has already been migrated. An anonymous lookalike must
    // survive irrespective of its order relative to the tagged stroke.
    private static HashSet<PdfDictionary> LegacyMembers(PdfPage page, HandwritingPageState oldPage)
    {
        if (page.GetPdfObject().GetAsArray(PdfName.Annots) is not { } items) return [];
        var candidates = new List<(PdfDictionary Data, PdfArray Path)>();
        for (int i = 0; i < items.Size(); i++)
        {
            if (items.GetAsDictionary(i) is not { } data ||
                !PdfName.Ink.Equals(data.GetAsName(PdfName.Subtype))) continue;
            if (AnnotationDisplay.Managed(data)) return [];
            if (LegacyPath(data) is { } path) candidates.Add((data, path));
        }
        if (candidates.Count == 0) return [];
        var old = new InkTransform(page, oldPage, legacy: true);
        var available = new List<LegacyLine>();
        foreach (var stroke in oldPage.Strokes)
            if (ProjectStroke(old, stroke, false) is { } projection)
                available.Add(new(projection, stroke.Color));

        var result = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
        var used = new List<LegacyLine>();
        foreach (var (data, path) in candidates)
        {
            var index = available.FindIndex(item => item.Matches(data, path));
            if (index >= 0)
            {
                result.Add(data);
                used.Add(available[index]);
                available.RemoveAt(index);
            }
            // More indistinguishable annotations than strokes in the companion
            // data. Retain every original appearance on this ambiguous page.
            else if (used.Exists(item => item.Matches(data, path))) return [];
        }
        return result;
    }

    internal sealed class LegacyInkReader(PdfDocument source)
    {
        private Dictionary<int, HandwritingPageState>? _pages;
        private HashSet<PdfDictionary>? _members;
        private int _lastPage;
        internal bool Matches(PdfPage page, int number, PdfDictionary data)
        {
            if (LegacyPath(data) is null || !source.GetCatalog().GetPdfObject().ContainsKey(PdfName.AF))
                return false;
            if (_pages == null)
            {
                var payload = TryReadAssociatedPayload(source);
                _pages = payload == null ? [] : HandwritingDocumentStateSerializer.Deserialize(payload)
                    .Pages.ToDictionary(p => p.PageNumber);
            }
            if (_lastPage != number)
            {
                _members = null;
                _lastPage = number;
            }
            return _pages.TryGetValue(number, out var old) &&
                (_members ??= LegacyMembers(page, old)).Contains(data);
        }
    }
}
