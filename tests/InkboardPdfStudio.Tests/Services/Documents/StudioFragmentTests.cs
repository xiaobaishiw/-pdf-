using System.IO;
using System.Windows;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Tests.Services.Documents;

internal static class StudioFragmentTests
{
    public static void Run()
    {
        var directory = Directory.CreateTempSubdirectory("inkboard-word-edit-");
        var oldCache = AppContext.GetData("Inkboard.OcrCachePath");
        AppContext.SetData("Inkboard.OcrCachePath", Path.Combine(directory.FullName, "cache"));
        try
        {
            RejectJoinedCharacters();
            CheckInlineSample(Path.Combine(directory.FullName, "inline.pdf"));
            foreach (var chinese in new[] { false, true })
            {
                var path = Path.Combine(directory.FullName, chinese ? "chinese.pdf" : "english.pdf");
                if (chinese) StudioGuideTests.Guide(path);
                else StudioTextTests.CreateTitleSlide(path, jpeg: true);
                CheckPhrase(path, chinese);
            }
        }
        finally
        {
            AppContext.SetData("Inkboard.OcrCachePath", oldCache);
            directory.Delete(true);
        }
    }

    private static void CheckInlineSample(string path)
    {
        StudioTextTests.CreateDocument(path);
        var vm = new EditorViewModel();
        using var tab = new DocumentTabViewModel(Guid.NewGuid(), vm);
        vm.OpenDocument(path);
        vm.StartRecognition([1]);
        vm.ActiveRecognition.GetAwaiter().GetResult();
        var page = vm.ReadTextPageAsync(1).GetAwaiter().GetResult()!;
        var line = page.Lines.Single(l => l.Text.Contains("离线识别中文"));
        void Select(int end)
        {
            vm.SelectTool(EditorToolKind.Select);
            vm.SelectTextAsync(1, line.Atoms[0].Quad.Center, line.Atoms[end - 1].Quad.Center,
                page.Space.Size).GetAwaiter().GetResult();
        }
        void Begin()
        {
            Select(2);
            TestAssert.True(vm.EditScanLineAsync(convert: true).GetAwaiter().GetResult(), vm.RecognitionMessage);
            TestAssert.Equal("离线", vm.BoxDraft!.Text);
        }
        void Finish()
        {
            vm.ContentPreview.GetAwaiter().GetResult();
            vm.ActiveEditLoad.GetAwaiter().GetResult();
            vm.FinishEditing();
        }
        Select(line.Atoms.Count);
        vm.ApplyTextMark(PdfTextMarkKind.Highlight);
        var highlight = vm.Studio.Marks.Single().Quads(page.Space).Single();
        Begin();
        var home = vm.DraftBounds;
        var ink = vm.BoxDraft!.Style;
        var emphasis = ink with { Bold = true, Foreground = Colors.Blue };
        vm.UpdateDraft("离线版", ink, [new TextStyleSpan(2, 1, emphasis)]);
        var larger = vm.BoxDraft!;
        TestAssert.True(vm.CanFitOriginalWidth && vm.FitOriginalWidthAsync().GetAwaiter().GetResult(), vm.RecognitionMessage);
        var narrow = vm.BoxDraft!;
        Console.WriteLine($"FIT {home} => {narrow.Bounds} ink {string.Join("/", PdfTextLayout.Create(narrow, new PdfEditFonts()).PaintedAreas)} protected {string.Join("/", vm.EditTarget!.ScanChange!.Fragment!.ProtectedInk)}");
        TestAssert.True(narrow.Width == home.Width && narrow.Style.Size < ink.Size && narrow.StyleAt(2).Bold &&
            narrow.StyleAt(2).Foreground == Colors.Blue && !narrow.StyleAt(1).Bold);
        TestAssert.True(vm.Undo() && vm.BoxDraft == larger);
        TestAssert.True(vm.Redo() && vm.BoxDraft == narrow);
        TestAssert.True(vm.ApplyEditAsync().GetAwaiter().GetResult(), vm.RecognitionMessage);
        Finish();
        var fitted = vm.ReadTextPageAsync(1).GetAwaiter().GetResult()!;
        TestAssert.True(fitted.Lines.Any(l => !l.HasOcr && l.Text == "离线版") &&
            fitted.Lines.Any(l => l.HasOcr && l.Text == "识别中文"));
        TestAssert.True(vm.Undo());
        vm.ContentPreview.GetAwaiter().GetResult();
        Begin();
        var collision = home;
        collision.Offset(home.Width * .8, 0);
        vm.SetDraftPosition(collision);
        TestAssert.True(!vm.ApplyEditAsync().GetAwaiter().GetResult() && vm.RecognitionMessage.Contains("邻字"),
            vm.RecognitionMessage);
        vm.SetDraftPosition(home);
        TestAssert.True(vm.ApplyEditAsync().GetAwaiter().GetResult(), vm.RecognitionMessage);
        Finish();
        var split = vm.Studio.Marks.Single().Quads(page.Space).ToArray();
        TestAssert.Equal(2, split.Length);
        TestAssert.True(line.Atoms.All(a => split.Count(q => q.Contains(a.Quad.Center)) == 1));
        TestAssert.True(vm.Undo());
        vm.ContentPreview.GetAwaiter().GetResult();
        TestAssert.Equal(highlight, vm.Studio.Marks.Single().Quads(page.Space).Single());
        Begin();
        TestAssert.True(vm.DeleteEditAsync().GetAwaiter().GetResult(), vm.RecognitionMessage);
        Finish();
        void CheckRemainder()
        {
            var after = vm.ReadTextPageAsync(1).GetAwaiter().GetResult()!;
            TestAssert.True(after.Lines.Any(l => l.HasOcr && l.Text == "识别中文"));
            var kept = vm.Studio.Marks.Single().Quads(page.Space).Single();
            for (int i = 0; i < line.Atoms.Count; i++)
                TestAssert.Equal(i >= 2, kept.Contains(line.Atoms[i].Quad.Center));
        }
        CheckRemainder();
        TestAssert.True(vm.Undo());
        vm.ContentPreview.GetAwaiter().GetResult();
        TestAssert.Equal(highlight, vm.Studio.Marks.Single().Quads(page.Space).Single());
        TestAssert.True(vm.Redo());
        vm.ContentPreview.GetAwaiter().GetResult();
        CheckRemainder();
    }

    private static void RejectJoinedCharacters()
    {
        var atoms = "ABC".Select((c, index) => new TextAtom(c.ToString(), TextQuad.FromRect(new Rect(index * 10, 0, 10, 14)),
            TextOrigin.Recognized)).ToArray();
        var line = new TextLine(atoms);
        var middle = ScanTextFragment.Create(line, [atoms[1]])!;
        var map = new ScanRestoration(line.Bounds, 30, 14, Enumerable.Repeat((byte)1, 420).ToArray(),
            Colors.White, Colors.White, Colors.White, Colors.White);
        var ink = new ScanInkSeparation.Result(map, Colors.Black, line.Bounds, [], new("Arial", false, false), false);
        TestAssert.True(ScanTextFragment.Create(line, [atoms[0], atoms[2]]) is null);
        try { middle.Isolate(ink, CancellationToken.None); }
        catch (InvalidDataException error) when (error.Message.Contains("分界")) { return; }
        throw new InvalidOperationException("A joined glyph was cut without a paper gap.");
    }

    private static void CheckEmbedded(string path, bool chinese)
    {
        int number = chinese ? 2 : 1;
        var before = File.ReadAllBytes(path);
        var vm = new EditorViewModel();
        using var tab = new DocumentTabViewModel(Guid.NewGuid(), vm);
        vm.OpenDocument(path);
        vm.SelectPage(number);
        PageTextIndex Read()
        {
            vm.ContentPreview.GetAwaiter().GetResult();
            vm.ActiveEditLoad.GetAwaiter().GetResult();
            var page = vm.ReadTextPageAsync(number).GetAwaiter().GetResult()!;
            TestAssert.True(!page.Lines.Any(l => l.HasOcr), "Search layer was scanned again");
            return page;
        }
        bool Hidden(TextLine line) => line.Atoms.All(a => a.Origin == TextOrigin.EmbeddedOcr);
        string word = chinese ? "周一" : "COMPUTER";
        string next = chinese ? "下午" : "INTRODUCTION";
        string edit = chinese ? "周五" : "VECTORS";
        string second = chinese ? "上午" : "WELCOME";
        var original = Read().Lines.Single(l => Hidden(l) && l.Text.Contains(chinese ? "安排在周一下午" : word));
        void Change(string find, string replacement, Vector? move)
        {
            vm.SelectTool(EditorToolKind.Select);
            var page = Read();
            var line = page.Lines.Single(l => Hidden(l) && l.Bounds.IntersectsWith(original.Bounds) && l.Text.Contains(find));
            var offset = line.Text.IndexOf(find, StringComparison.Ordinal);
            vm.SelectTextAsync(number, line.Atoms[offset].Quad.Slice(.15, .35).Center,
                line.Atoms[offset + find.Length - 1].Quad.Slice(.65, .85).Center, page.Space.Size).GetAwaiter().GetResult();
            TestAssert.Equal(find, vm.SelectedText);
            TestAssert.True((move.HasValue ? vm.MoveSelectedScanTextAsync(vm.ActiveTextRange!, move.Value) :
                vm.EditScanLineAsync(convert: true)).GetAwaiter().GetResult(), vm.RecognitionMessage);
            var box = vm.BoxDraft!;
            TestAssert.Equal(find, box.Text.Trim());
            if (find.Length == 1) Console.WriteLine($"GLYPH {find} {box.Style.Family} {box.Style.Size}pt {box.Bounds}");
            TestAssert.True(box.Replaces.Count > 0);
            vm.UpdateDraft(replacement, box.Style);
            TestAssert.True(vm.ApplyEditAsync().GetAwaiter().GetResult(), vm.RecognitionMessage);
            Read();
            vm.FinishEditing();
        }
        void Verify(int steps)
        {
            var page = Read();
            var hidden = string.Join("|", page.Lines.Where(l => Hidden(l) &&
                (!chinese || l.Bounds.IntersectsWith(original.Bounds))).Select(l => l.Text));
            if (chinese) TestAssert.True(page.Lines.Any(l => Hidden(l) && l.Text.Contains(word) &&
                !l.Bounds.IntersectsWith(original.Bounds)), "An unrelated occurrence was lost");
            var visible = page.Lines.Where(l => !Hidden(l)).Select(l => l.Text).ToArray();
            TestAssert.True(hidden.Contains(word) == (steps == 0) && hidden.Contains(next) == (steps < 2), hidden);
            // Readers may group adjacent native runs into one continuous sentence.
            var native = string.Join("|", visible);
            TestAssert.Equal(steps > 0 ? 1 : 0, native.Split(edit).Length - 1, native);
            TestAssert.Equal(steps > 1 ? 1 : 0, native.Split(second).Length - 1, native);
            if (!chinese)
            {
                TestAssert.True(hidden.Contains(" TO") && hidden.Contains("ORGANIZATION") && hidden.Contains("CCIT"), hidden);
                if (steps >= 1)
                    TestAssert.True(page.Lines.Single(l => l.Text == edit).Bounds.Y > original.Bounds.Bottom + 80);
            }
            else
            {
                var range = page.Select(number, original.Atoms[0].Quad.Center, original.Atoms[^1].Quad.Center);
                TestAssert.Equal(steps == 0 ? original.Text : steps == 1 ? "下次讨论安排在周五下午" : "下次讨论安排在周五上午", range?.Text);
            }
        }
        Verify(0);
        if (chinese)
        {
            Change("周", "週", null);
            var current = Read();
            var sentence = current.Select(number, original.Atoms[0].Quad.Center, original.Atoms[^1].Quad.Center);
            Console.WriteLine("SINGLE " + string.Join(" | ", current.Lines.Where(l => l.Bounds.IntersectsWith(original.Bounds))
                .Select(l => $"{l.Text} at {l.Bounds}")));
            TestAssert.Equal("下次讨论安排在週一下午", sentence?.Text);
            var found = vm.FindTextAsync("在週一下午").GetAwaiter().GetResult();
            TestAssert.Equal("在週一下午", found?.Text);
            TestAssert.True(PageTextSearch.Search(current, number, "在周一下午", false, null, default).Next == null);
            vm.ClearTextRange();
            Change("一", "三", null);
            var editedPair = Read().Select(number, original.Atoms[0].Quad.Center, original.Atoms[^1].Quad.Center);
            TestAssert.Equal("下次讨论安排在週三下午", editedPair?.Text);
            TestAssert.True(vm.Undo());
            var reverted = Read().Select(number, original.Atoms[0].Quad.Center, original.Atoms[^1].Quad.Center);
            TestAssert.Equal("下次讨论安排在週一下午", reverted?.Text);
            TestAssert.True(vm.Undo());
            Verify(0);
        }
        Change(word, edit, chinese ? null : new Vector(-85, 210));
        Verify(1);
        Change(next, second, null);
        Verify(2);
        TestAssert.True(before.AsSpan().SequenceEqual(File.ReadAllBytes(path)));
        TestAssert.True(vm.Undo()); Verify(1);
        TestAssert.True(vm.Undo()); Verify(0);
        TestAssert.True(vm.Redo()); Verify(1);
        TestAssert.True(vm.Redo()); Verify(2);
        vm.SaveDocument();
        TestAssert.True(!vm.HasUnsavedChanges);
        vm.OpenDocument(path);
        vm.SelectPage(number);
        Verify(2);
        StudioInlineTests.CopySample(path, chinese ? "search-word-zh" : "search-word-en");
        Console.WriteLine($"SEARCH LAYER {word} independent removal, second change, undo ×2, redo ×2, reopen OK");
    }

    private static void CheckPhrase(string path, bool chinese)
    {
        var pageNumber = chinese ? 2 : 1;
        string part = chinese ? "周一" : "COMPUTER";
        string updated = chinese ? "周五" : "VECTORS";
        var original = File.ReadAllBytes(path);
        var vm = new EditorViewModel();
        using var tab = new DocumentTabViewModel(Guid.NewGuid(), vm);
        vm.OpenDocument(path);
        vm.ActiveOcrCache.GetAwaiter().GetResult();
        vm.SelectPage(pageNumber);
        vm.StartRecognition([pageNumber]);
        vm.ActiveRecognition.GetAwaiter().GetResult();
        TestAssert.True(vm.SetRememberOcrAsync(true).GetAwaiter().GetResult());
        PageTextIndex Index() => vm.ReadTextPageAsync(pageNumber).GetAwaiter().GetResult()!;
        var page = Index();
        var searchable = Path.Combine(Path.GetDirectoryName(path)!, chinese ? "layer-zh.pdf" : "layer-en.pdf");
        TestAssert.True(vm.ExportSearchableAsync(searchable).GetAwaiter().GetResult(), vm.RecognitionMessage);
        CheckEmbedded(searchable, chinese);
        var source = page.Lines.First(l => l.Text.Contains(chinese ? "安排在周一下午" : part));
        var from = source.Text.IndexOf(part, StringComparison.Ordinal);
        TestAssert.Equal(source.Text.Length, source.Atoms.Count);
        vm.SelectTextAsync(pageNumber, source.Atoms[from].Quad.Center, source.Atoms[from + part.Length - 1].Quad.Center,
            page.Space.Size).GetAwaiter().GetResult();
        TestAssert.Equal(part, vm.SelectedText);
        TestAssert.True(vm.EditScanLineAsync(convert: true).GetAwaiter().GetResult(), vm.RecognitionMessage);
        var box = vm.BoxDraft!;
        TestAssert.Equal(part, box.Text);
        TestAssert.Equal(0, vm.InitialCharacter);
        TestAssert.Equal(part.Length, vm.InitialLength);
        TestAssert.True(box.Width < source.Bounds.Width * .70);
        if (!chinese) TestAssert.True(box.Style.Foreground.R > box.Style.Foreground.B + 70);
        Console.WriteLine($"FRAGMENT {part} {box.Style.Family} {box.Style.Size}pt {box.Style.Foreground} {box.Bounds}");
        if (!chinese)
        {
            var moved = vm.DraftBounds;
            moved.Offset(-85, 210);
            vm.SetDraftPosition(moved);
        }
        vm.UpdateDraft(updated, box.Style);
        TestAssert.True(vm.ApplyEditAsync().GetAwaiter().GetResult(), vm.RecognitionMessage);
        vm.ContentPreview.GetAwaiter().GetResult();
        vm.ActiveEditLoad.GetAwaiter().GetResult();
        vm.FinishEditing();
        void Verify(PageTextIndex read)
        {
            var all = string.Join("|", read.Lines.Select(l => l.Text));
            var remaining = read.Lines.Where(l => l.HasOcr).Select(l => l.Text).ToArray();
            TestAssert.True(read.Lines.Count(l => !l.HasOcr && l.Text == updated) == 1, all);
            TestAssert.True(remaining.Any(s => s == source.Text[..from].Trim()), all);
            if (chinese)
            {
                TestAssert.True(remaining.Any(s => s == "下午"), all);
                var selection = read.Select(pageNumber, source.Atoms[0].Quad.Center, source.Atoms[^1].Quad.Center);
                TestAssert.Equal("下次讨论安排在周五下午", selection?.Text);
            }
            else TestAssert.True(remaining.Any(s => s == "ORGANIZATION"), all);
            TestAssert.True(!remaining.Any(s => s == source.Text), "Stale full OCR line remains selectable.");
        }
        Verify(Index());
        TestAssert.True(original.AsSpan().SequenceEqual(File.ReadAllBytes(path)));
        TestAssert.True(vm.Undo());
        vm.ContentPreview.GetAwaiter().GetResult();
        var undo = Index();
        TestAssert.True(undo.Lines.Count(l => l.HasOcr && l.Text == source.Text) == 1);
        TestAssert.Equal(page.Lines.Count, undo.Lines.Count);
        TestAssert.True(vm.Redo());
        vm.ContentPreview.GetAwaiter().GetResult();
        Verify(Index());
        if (chinese)
        {
            // A second edit touches the boundary of the first repair. Both glyphs must
            // remain independent through two steps of undo and redo.
            var tail = Index().Lines.Single(l => l.HasOcr && l.Text == "下午");
            vm.SelectTool(EditorToolKind.Select);
            vm.SelectTextAsync(pageNumber, tail.Atoms[0].Quad.Center, tail.Atoms[^1].Quad.Center,
                page.Space.Size).GetAwaiter().GetResult();
            TestAssert.Equal("下午", vm.SelectedText);
            TestAssert.True(vm.EditScanLineAsync(convert: true).GetAwaiter().GetResult(), vm.RecognitionMessage);
            vm.UpdateDraft("上午", vm.BoxDraft!.Style);
            TestAssert.True(vm.ApplyEditAsync().GetAwaiter().GetResult(), vm.RecognitionMessage);
            vm.ContentPreview.GetAwaiter().GetResult();
            vm.ActiveEditLoad.GetAwaiter().GetResult();
            vm.FinishEditing();
            void CheckBoth()
            {
                var range = Index().Select(pageNumber, source.Atoms[0].Quad.Center, source.Atoms[^1].Quad.Center);
                TestAssert.Equal("下次讨论安排在周五上午", range?.Text);
            }
            CheckBoth();
            TestAssert.True(vm.Undo());
            vm.ContentPreview.GetAwaiter().GetResult();
            Verify(Index());
            TestAssert.True(vm.Undo());
            vm.ContentPreview.GetAwaiter().GetResult();
            TestAssert.Equal(page.Lines.Count, Index().Lines.Count);
            TestAssert.True(Index().Lines.Any(l => l.HasOcr && l.Text == source.Text));
            TestAssert.True(vm.Redo());
            vm.ContentPreview.GetAwaiter().GetResult();
            Verify(Index());
            TestAssert.True(vm.Redo());
            vm.ContentPreview.GetAwaiter().GetResult();
            CheckBoth();
            TestAssert.True(vm.Undo());
            vm.ContentPreview.GetAwaiter().GetResult();
            Verify(Index());
        }
        vm.SaveDocument();
        vm.ActiveOcrCache.GetAwaiter().GetResult();
        TestAssert.True(!vm.HasUnsavedChanges);
        vm.OpenDocument(path);
        vm.ActiveOcrCache.GetAwaiter().GetResult();
        TestAssert.True(vm.RememberOcrResults);
        Verify(Index());
        TestAssert.True(vm.SetRememberOcrAsync(false).GetAwaiter().GetResult());
        if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is { Length: > 0 } destination)
        {
            Directory.CreateDirectory(destination);
            File.WriteAllBytes(Path.Combine(destination, "before-" + Path.GetFileName(path)), original);
            File.Copy(path, Path.Combine(destination, "after-" + Path.GetFileName(path)), true);
        }
    }
}
