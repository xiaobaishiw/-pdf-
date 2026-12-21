using System.Runtime.CompilerServices;
using System.Windows.Ink;

namespace InkboardPdfStudio.Editor.Ink;

/// <summary>UI-thread snapshots shared by save, recovery and undo. A collected page must not
/// keep its live StrokeCollection (or the editor) alive through a shared stroke.</summary>
internal sealed class InkSnapshotCache
{
    private static readonly ConditionalWeakTable<StrokeCollection, InkSnapshotCache> Pages = new();
    private static readonly ConditionalWeakTable<HandwritingPageState, object> CapturedPages = new();
    private static readonly object Captured = new();

    // Only snapshots created here own a read-only stroke list and read-only point lists.
    // A record copied with "with", deserialized from disk or constructed by a caller is untrusted.
    internal static bool IsCaptured(HandwritingPageState page) => CapturedPages.TryGetValue(page, out _);

    // Preserve the authored point precision of an unchanged PDF page. WPF's compressed ISF
    // can quantize coordinates during a round trip. Only bind a successfully decoded collection.
    internal static HandwritingPageState FreezeRestored(HandwritingPageState page)
    {
        if (string.IsNullOrEmpty(page.SerializedInk) || page.Strokes.Count == 0) return page;
        var strokes = page.Strokes.Select(s => s with { Points = Array.AsReadOnly(s.Points.ToArray()) }).ToArray();
        var frozen = page with { Strokes = Array.AsReadOnly(strokes) };
        CapturedPages.Add(frozen, Captured);
        return frozen;
    }

    internal static void BindRestored(StrokeCollection strokes, HandwritingPageState page)
    {
        if (!IsCaptured(page) || page.Strokes.Count != strokes.Count) return;
        var entry = Pages.GetValue(strokes, static items => new(items));
        entry._encoded = page.SerializedInk;
        entry._snapshot = page;
    }

    private string? _encoded;
    private HandwritingPageState? _snapshot;

    private InkSnapshotCache(StrokeCollection collection)
    {
        collection.StrokesChanged += CollectionChanged;
        collection.PropertyDataChanged += Invalidate;
        foreach (var stroke in collection) Watch(stroke);
    }

    private void Watch(Stroke stroke)
    {
        stroke.Invalidated += Invalidate;
        stroke.PropertyDataChanged += Invalidate;
        stroke.DrawingAttributesChanged += Invalidate;
    }

    private void CollectionChanged(object? sender, StrokeCollectionChangedEventArgs args)
    {
        Invalidate(sender, args);
        foreach (var stroke in args.Removed)
        {
            stroke.Invalidated -= Invalidate;
            stroke.PropertyDataChanged -= Invalidate;
            stroke.DrawingAttributesChanged -= Invalidate;
        }
        foreach (var stroke in args.Added) Watch(stroke);
    }

    private void Invalidate(object? sender, EventArgs args)
    {
        _snapshot = null;
        _encoded = null;
    }

    internal static string? Encode(StrokeCollection collection)
    {
        if (collection.Count == 0) return null;
        var entry = Pages.GetValue(collection, static strokes => new(strokes));
        return entry._encoded ??= HandwritingInkCodec.Encode(collection);
    }

    internal static bool CanShare(StrokeCollection collection, int number, double width, double height) =>
        Pages.TryGetValue(collection, out var entry) && entry._snapshot is { } saved &&
        saved.PageNumber == number && saved.LayoutWidth == width && saved.LayoutHeight == height;

    internal static HandwritingPageState Capture(StrokeCollection? collection, int number, double width, double height)
    {
        if (collection is null || collection.Count == 0)
            return new(number, Array.Empty<HandwritingStroke>(), width, height);

        var entry = Pages.GetValue(collection, static strokes => new(strokes));
        if (entry._snapshot is { } cached && cached.PageNumber == number &&
            cached.LayoutWidth == width && cached.LayoutHeight == height)
            return cached;

        var strokes = HandwritingStrokeCollectionConverter.Convert(collection, number);
        var snapshot = new HandwritingPageState(number, strokes, width, height, Encode(collection), collection.Count,
            strokes.Sum(stroke => stroke.Points.Count));
        CapturedPages.Add(snapshot, Captured);
        return entry._snapshot = snapshot;
    }
}
