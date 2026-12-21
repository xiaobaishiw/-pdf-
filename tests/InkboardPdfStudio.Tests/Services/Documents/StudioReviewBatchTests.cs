using System.Windows;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Text;

namespace InkboardPdfStudio.Tests.Services.Documents;

internal static class StudioReviewBatchTests
{
    public static void Run()
    {
        var a = new ReviewItem(1, ReviewKind.Comment, "批注", "重复", new Point(.5, .2), Colors.SeaGreen);
        var b = a with { };
        var q = TextQuad.FromRect(new Rect(12,18,57,13));
        var mark = new ReviewItem(2, ReviewKind.Mark, "高亮", "", new(.48,.19)) { Quote = "用户没有改过的内容", Quads = [q] };
        var pen = new ReviewItem(2, ReviewKind.Ink, "手写笔迹", "", new(.3,.4), Colors.Blue, 1);
        var line = new HandwritingStroke(2,EditorToolKind.Pen, Colors.Black, 3.2,.97,true,
            [new(25,31,.5),new(47,32,.63),new(65,41,.59)]);
        var page = new HandwritingPageState(2,[line],600,800);
        Dictionary<int,HandwritingPageState> Ink(HandwritingPageState state) => new() { [2] = state };
        var batch = new ReviewBatch(2, [a,b,mark,pen], Ink(page));
        var top = a with { Fraction = new(.21,.19) };
        var added = page with { Strokes = [line, line with { Color = Colors.Olive }] };
        var expanded = pen with { Accent = Colors.Olive, Fraction = new(.14,.12), Strokes = 2 };
        var nowA = a with { };
        var nowB = b with { };
        var live = batch.Reconcile([top, nowA, nowB, expanded, mark with { Quads = [q] }],Ink(added),default)!;
        TestAssert.True(live.Added && live.Links.Count == 4 && ReferenceEquals(live.Links[a],nowA) &&
            ReferenceEquals(live.Links[b],nowB) && ReferenceEquals(live.Links[pen],expanded));
        TestAssert.True(batch.Reconcile([top,a,mark,pen],Ink(page),default) == null);
        TestAssert.True(batch.Reconcile([a,b,mark with { Quote = "用户改过的内容" },pen],Ink(page),default) == null);
        TestAssert.True(batch.Reconcile([a,b,mark with { Quads = [q.Slice(.3,1)] },pen],Ink(page),default) == null);
        TestAssert.True(batch.Reconcile([a,b,mark with { Accent = Colors.Gold },pen],Ink(page),default) == null);
        TestAssert.True(batch.Reconcile([a,b,mark,pen],Ink(page with { LayoutHeight = 780 }),default) == null);
        var changed = page with { Strokes = [line with { Points = [line.Points[0],new(53,36,.63),line.Points[2]] }] };
        TestAssert.True(batch.Reconcile([a,b,mark,pen],Ink(changed),default) == null);
        TestAssert.True(batch.Reconcile([a,b,mark,pen],Ink(page),default) is { Added:false });
        TestAssert.True(batch.Reconcile([a,b,mark,pen],new Dictionary<int,HandwritingPageState>(),default) == null);
        var large = Enumerable.Range(1,20_000).Select(i => a with { PageNumber = i }).ToArray();
        var mixed = new ReviewBatch(3, large, new Dictionary<int,HandwritingPageState>());
        TestAssert.True(mixed.Reconcile(large.Reverse().ToArray(),Ink(page),default)?.Links.Count == 20_000);
        var cancelled = false;
        try { mixed.Reconcile(large, Ink(page), new CancellationToken(true)); }
        catch (OperationCanceledException) { cancelled = true; }
        TestAssert.True(cancelled);
        Console.WriteLine("PASS BATCH live ink prefix, duplicate identities, altered geometry and color, deleted or revised questions, cancellation, 20000 entries");
    }
}
