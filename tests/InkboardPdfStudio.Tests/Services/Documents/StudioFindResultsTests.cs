using System.IO;
using System.Windows;
using InkboardPdfStudio.Services.Text;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static class StudioFindResultsTests
{
    private static TextLine Line(string text, int x, int y, TextOrigin origin = TextOrigin.Native) =>
        new(text.Select((c, i) => new TextAtom(c.ToString(),
            TextQuad.FromRect(new Rect(x + i * 8, y, 8, 12)), origin)).ToArray());

    private static void Matches()
    {
        var page = new PageTextIndex(new(0, 0, 600, 800, 0),
            [Line("banana", 30, 20), Line("Ｏﬃce 讲义", 30, 70), Line("复習", 30, 87, TextOrigin.Recognized),
             Line("left", 30, 145), Line("right", 330, 145)]);
        PageTextSearch.Batch Match(string query, int offset = 0, bool imagesOnly = false) =>
            PageTextSearch.FindAll(page, 2, PageTextSearch.Normalize(query), offset, 1, imagesOnly, default);
        var first = Match("ana");
        var second = Match("ana", first.NextOffset!.Value);
        TestAssert.True(first.Hits.Single().Before == "b" && second.Hits.Single().Before == "ban");
        TestAssert.True(!second.NextOffset.HasValue && Match("ana", imagesOnly: true).Hits.Count == 0);
        var back = PageTextSearch.Search(page, 2, "ana", true, second.Hits.Single().Resolve(page), default);
        TestAssert.Equal(first.Hits[0].First, back.Next!.Atoms[0]);
        var match = Match("office 讲义 复習", imagesOnly: true).Hits.Single();
        TestAssert.Equal("混排", match.SourceLabel);
        TestAssert.True(match.Resolve(page) is { PageNumber: 2, Lines.Count: 2, HasOcr: true });
        TestAssert.True(Match("f").Hits.Count == 1 && Match("ff").Hits.Count == 1);
        TestAssert.True(Match("leftright").Hits.Count == 0);
        TestAssert.True(Match("aＯﬃce").Hits.Count == 0);
        var repeated = new PageTextIndex(new(0, 0, 600, 800, 0),
            Enumerable.Range(0, 10).Select(i => Line(new string('x', 56), 10, 120 + i * 20)));
        var seen = new HashSet<TextAnchor>();
        int? start = 0;
        while (start.HasValue)
        {
            var part = PageTextSearch.FindAll(repeated, 1, "x", start.Value, 150, false, default);
            TestAssert.True(part.Hits.Count <= 150 && part.Hits.All(h => seen.Add(h.Start)));
            start = part.NextOffset;
        }
        TestAssert.Equal(560, seen.Count);
        TestAssert.True(match.Resolve(repeated) == null);
    }

    public static void Run()
    {
        Matches();
        var temp = Directory.CreateTempSubdirectory("inkboard-find-");
        try
        {
            var path = Path.Combine(temp.FullName, "study.pdf");
            StudioTextTests.CreateDocument(path);
            var before = File.ReadAllBytes(path);
            var engine = new StudioAreaSelectionTests.CountingOcr();
            var vm = StudioReopenTests.Create(engine);
            vm.OpenDocument(path);
            vm.ActiveOcrCache.GetAwaiter().GetResult();
            var hits = new List<TextSearchHit>();
            var basic = vm.BeginTextSearch("ＰＤＦ", false)!;
            basic.FetchAsync(100, hits.AddRange, default).GetAwaiter().GetResult();
            TestAssert.True(basic.Valid && !basic.HasMore && hits.Single().SourceLabel == "原生文字" && engine.Calls == 0);
            TestAssert.True(!vm.HasTextRange && vm.CurrentPageNumber == 1);
            vm.StartRecognition([1, 2]);
            vm.ActiveRecognition.GetAwaiter().GetResult();
            TestAssert.True(!basic.Valid);
            var calls = engine.Calls;
            var search = vm.BeginTextSearch("识 别", true)!;
            hits.Clear();
            search.FetchAsync(1, hits.AddRange, default).GetAwaiter().GetResult();
            TestAssert.True(search.Valid && search.HasMore && hits.Count == 1 && hits[0].PageNumber == 1);
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            try
            {
                search.FetchAsync(1, hits.AddRange, cancelled.Token).GetAwaiter().GetResult();
                throw new Exception("Cancelled request continued");
            }
            catch (OperationCanceledException) { }
            search.FetchAsync(1, hits.AddRange, default).GetAwaiter().GetResult();
            TestAssert.True(search.Valid && !search.HasMore && hits.Count == 2 && hits[1].PageNumber == 2);
            var selected = search.RevealAsync(hits[1], default).GetAwaiter().GetResult()!;
            TestAssert.True(vm.CurrentPageNumber == 2 && vm.SelectedText == "识别" && vm.ExcludeOcrSelection(selected));
            TestAssert.True(!search.Valid && search.RevealAsync(hits[1], default).GetAwaiter().GetResult() == null);
            TestAssert.True(!vm.HasTextRange && vm.Undo());
            hits.Clear();
            var restored = vm.BeginTextSearch("识别", false)!;
            restored.FetchAsync(100, hits.AddRange, default).GetAwaiter().GetResult();
            TestAssert.True(hits.Count == 2 && restored.Valid && restored.FailedPages == 0);
            vm.ClearRecognition();
            TestAssert.True(!restored.Valid && engine.Calls == calls && !vm.HasUnsavedChanges);
            TestAssert.True(before.SequenceEqual(File.ReadAllBytes(path)));
            Console.WriteLine("SEARCH 560 paginated anchors, soft wraps, columns, ligatures, two pages, cancellation, invalidation and undo");
        }
        finally { temp.Delete(true); }
    }
}
