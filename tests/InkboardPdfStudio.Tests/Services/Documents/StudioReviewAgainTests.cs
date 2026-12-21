using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Text;

namespace InkboardPdfStudio.Tests.Services.Documents;

internal static class StudioReviewAgainTests
{
    public static void Run()
    {
        var state = new ReviewAgain();
        var part = new ReviewItem(1, ReviewKind.Comment, "批注", "重复条目", new Point(.1, .3), Colors.Gold);
        var twin = part with { };
        var mark = part with { Kind = ReviewKind.Mark, Quote = "简体 繁體 English", Quads =
            [TextQuad.FromRect(new Rect(20, 30, 100, 26))] };
        var ink = new ReviewItem(2, ReviewKind.Ink, "手写笔迹", "", new Point(.2, .2), Strokes: 1);
        Dictionary<int, HandwritingPageState> Geometry(double y) => new()
        {
            [2] = new(2, [new HandwritingStroke(2, EditorToolKind.Pen, Colors.Black, 2, 1, true,
                [new(4, 8, .54), new(11, y, .76)])], 600, 800)
        };
        ReviewAgainIndex Build(ReviewItem[] rows, double y = 11.5) =>
            ReviewAgainIndex.Build(state, rows, Geometry(y), default);
        var all = new[] { part, twin, mark, ink };
        var first = Build(all);
        TestAssert.True(!first.Set(twin, true) && first.Set(twin, true) && !first.Contains(part));
        TestAssert.True(!first.Set(ink, true) && !first.Set(mark, true));
        var round = new ReviewRound([twin, part], first);
        TestAssert.True(round.Answer(false) && !first.Contains(twin) && first.Contains(ink));
        TestAssert.True(round.Back() && first.Contains(twin) && !round.Back());
        TestAssert.True(round.Answer(true) && round.Answer(true) && round.Complete && first.Selected().Count == 4);
        TestAssert.True(round.Back() && !first.Contains(part) && first.Contains(twin));
        TestAssert.True(round.Answer(false) && round.Repeat() && round.Answer(false) && !first.Contains(twin));
        TestAssert.True(round.Back() && first.Contains(twin) && round.Answer(true) && state.Count == 3);
        var reloaded = all.Select(row => row with { Quads = row.Quads.ToArray() }).ToArray();
        var check = Build(reloaded);
        TestAssert.True(!check.Contains(reloaded[0]) && reloaded.Skip(1).All(check.Contains) && !check.Contains(twin));
        TestAssert.True(ReviewAgainIndex.Build(new(), reloaded, Geometry(11.5), default).Selected().Count == 0);
        TestAssert.True(Build([part, mark, ink]).Selected().Count == 2);
        TestAssert.True(Build([part, twin, part with { }, mark, ink]).Selected().Count == 2);
        TestAssert.True(Build([mark with { Quote = "changed" }]).Selected().Count == 0);
        TestAssert.True(Build([mark with { Partial = true }]).Selected().Count == 0);
        TestAssert.True(Build([mark with { External = true }]).Selected().Count == 0);
        TestAssert.True(Build([mark with { Fraction = new Point(.11, .3) }]).Selected().Count == 0);
        TestAssert.True(Build([mark with { Quads = [TextQuad.FromRect(new(20.01, 30, 100, 26))] }]).Selected().Count == 0);
        TestAssert.True(Build([ink], 11.50001).Selected().Count == 0 && Build([ink]).Contains(ink));
        state.ClearOrRestore();
        TestAssert.True(state.Count == 0 && state.CanRestore && check.Selected().Count == 0);
        state.ClearOrRestore();
        TestAssert.True(!state.CanRestore && check.Selected().Count == 3);
        state.ClearOrRestore();
        first.Set(mark, true);
        TestAssert.True(!state.CanRestore && state.Count == 1);
        try
        {
            ReviewAgainIndex.Build(state, all, Geometry(11.5), new CancellationToken(true));
            throw new Exception("Cancelled build succeeded");
        }
        catch (OperationCanceledException) { }
        var rows = Enumerable.Range(1, 20_000).Select(n => part with { PageNumber = n }).ToArray();
        var before = Stopwatch.StartNew();
        var many = Build(rows);
        for (int i = 0; i < rows.Length; i += 2) many.Set(rows[i], true);
        TestAssert.True(many.Selected().Count == 10_000);
        Console.WriteLine($"PASS REVIEW AGAIN 20000 rows, 10000 flags {before.ElapsedMilliseconds}ms, duplicate identity, back, repeat, clear/restore, changed text and ink");
    }
}
