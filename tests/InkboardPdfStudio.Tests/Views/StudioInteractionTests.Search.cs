using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using InkboardPdfStudio.ViewModels;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.Tests.Services.Documents;
using InkboardPdfStudio.Views;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    private static async Task ExerciseSearch(Window window, EditorLayout layout, string path)
    {
        path = Path.ChangeExtension(path, "repeated.pdf");
        StudioTextTests.CreateDocument(path, repeatedPhrase: true);
        var vm = new EditorViewModel();
        var before = File.ReadAllBytes(path);
        layout.DataContext = vm;
        vm.OpenDocument(path);
        window.Show();
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await vm.ActiveOcrCache;
        await Settle();
        vm.StartRecognition([1, 2]);
        await vm.ActiveRecognition;
        var recognition = vm.ActiveRecognition;
        var thumbnails = vm.IsThumbnailSidebarVisible;
        var study = layout.Study;
        ApplicationCommands.Find.Execute(null, layout);
        await Settle();
        var find = layout.FindBar;
        find.Query.Text = "识 别";
        await InvokeButton(find, "全部结果");
        await study.ActiveLoad;
        await Settle();
        TestAssert.True(!find.IsVisible && study.IsVisible && !layout.ThumbnailList.IsVisible);
        TestAssert.True(study.Results.Items.Count == 2 && !vm.HasTextRange && vm.CurrentPageNumber == 1, study.Status.Text);
        TestAssert.True(study.Results.Items.Cast<TextSearchHit>().All(h => h.Match == "识别" && h.SourceLabel == "识别文字"));
        await InvokeButton(study, "下一处结果");
        await study.ActiveJump;
        await Settle();
        TestAssert.True(vm.SelectedText == "识别" && vm.CurrentPageNumber == 1);
        Rect Bounds(FrameworkElement element) =>
            element.TransformToAncestor(layout).TransformBounds(new Rect(element.RenderSize));
        TestAssert.True(!layout.RecognitionNotice.IsVisible ||
            !Bounds(layout.SelectionTools).IntersectsWith(Bounds(layout.RecognitionNotice)), "OCR status covers the selection toolbar");
        Capture(layout, "search-light");
        await InvokeButton(study, "下一处结果");
        await study.ActiveJump;
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await Settle();
        TestAssert.True(vm.SelectedText == "识别" && vm.CurrentPageNumber == 2);
        ThemeManager.Shared.SetMode(AppThemeMode.Dark);
        window.Width = 940;
        window.Height = 690;
        await Settle();
        Capture(layout, "search-dark");
        await InvokeButton(study, "上一处结果");
        await study.ActiveJump;
        TestAssert.True(vm.CurrentPageNumber == 1 && vm.SelectedText == "识别");
        TestAssert.True(vm.ExcludeOcrSelection(vm.ActiveTextRange!));
        await study.ActiveLoad;
        await Settle();
        TestAssert.True(study.Results.Items.Count == 1 && study.Results.Items[0] is TextSearchHit { PageNumber: 2 });
        TestAssert.True(vm.Undo());
        await study.ActiveLoad;
        TestAssert.Equal(2, study.Results.Items.Count);
        study.Query.Text = "old phrase";
        study.Query.Text = "InKboArd";
        await study.ActiveLoad;
        await Settle();
        TestAssert.True(study.Results.Items.Count == 1 && study.Results.Items[0] is TextSearchHit { SourceLabel: "原生文字" });
        study.ImagesOnly.IsChecked = true;
        study.ImagesOnly.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        await study.ActiveLoad;
        TestAssert.True(study.Results.Items.Count == 0 && study.Hint.Text.Contains("没有匹配"));
        Capture(layout, "search-empty");
        await InvokeButton(study, "清空关键词");
        study.Query.Text = "中";
        study.Close();
        await study.ActiveLoad;
        await Settle();
        TestAssert.True(!study.IsVisible && study.Results.Items.Count == 0 && study.Query.Text == "");
        TestAssert.True(vm.IsThumbnailSidebarVisible == thumbnails && layout.ThumbnailList.IsVisible == thumbnails);
        TestAssert.True(ReferenceEquals(recognition, vm.ActiveRecognition) && before.SequenceEqual(File.ReadAllBytes(path)) && !vm.HasUnsavedChanges);
        ThemeManager.Shared.SetMode(AppThemeMode.Light);
        Console.WriteLine("SEARCH WPF compact to panel, no implicit navigation, both directions, edit/undo refreshed, rapid typing, filter, close");
    }

    // Opt in with an explicit local fixture. Never include its name, text or pixels in the results.
    private static async Task ExerciseSearchReference(Window window, EditorLayout layout, EditorViewModel vm, string home)
    {
        var src = Environment.GetEnvironmentVariable("INKBOARD_TEST_PDF")!;
        var term = Environment.GetEnvironmentVariable("INKBOARD_TEST_TERM")!;
        var pages = Environment.GetEnvironmentVariable("INKBOARD_TEST_SCAN_PAGES");
        var path = Path.Combine(home, "reference.pdf");
        File.Copy(src, path);
        static byte[] Digest(string file) => SHA256.HashData(File.ReadAllBytes(file));
        var before = Digest(path);
        vm.OpenDocument(path);
        window.Show();
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await vm.ActiveOcrCache;
        await Settle();
        if (!string.IsNullOrWhiteSpace(pages))
        {
            vm.StartRecognition(EditorViewModel.ParsePageRange(pages, vm.TotalPages));
            await vm.ActiveRecognition;
        }
        var recognition = vm.ActiveRecognition;
        var study = layout.Study;
        ApplicationCommands.Find.Execute(null, layout);
        await Settle();
        TestAssert.True(layout.FindBar.IsVisible, "Find command unavailable on fixture");
        layout.FindBar.Query.Text = term;
        var sw = Stopwatch.StartNew();
        var all = Find<Button>(layout.FindBar).Single(b => Equals(b.Content, "全部结果"));
        all.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await study.ActiveLoad;
        var ms = sw.Elapsed.TotalMilliseconds;
        await Settle();
        TestAssert.True(study.IsVisible && !vm.HasTextRange && vm.CurrentPageNumber == 1);
        var hits = study.Results.Items.Cast<TextSearchHit>().ToArray();
        TestAssert.True(hits.Length > 0, "Expected a matching reference");
        var tested = hits.GroupBy(h => h.PageNumber).Select(group => group.Last()).ToArray();
        Console.WriteLine($"SEARCH pages={vm.TotalPages} results={hits.Length} matchedPages={tested.Length} index={ms:F1}ms");
        vm.ZoomToPageZoom(1.45);
        await Settle();
        int visits = 0;
        PageTextRange? penExample = null;
        foreach (var hit in tested.Reverse())
        {
            study.Results.SelectedItem = hit;
            await study.ActiveJump;
            await vm.EnsureCurrentPagePreviewLoadedAsync();
            await Settle();
            var area = layout.Workspace.TextSelectionBounds(layout.Workspace);
            var visible = new Rect(layout.Workspace.RenderSize);
            var center = area.IsEmpty ? default : new Point(area.X + area.Width / 2, area.Y + area.Height / 2);
            Console.WriteLine($"SEARCH page={hit.PageNumber} navigation={vm.CurrentPageNumber} visible={!area.IsEmpty && visible.Contains(center)}");
            TestAssert.True(study.IsVisible && vm.CurrentPageNumber == hit.PageNumber && !area.IsEmpty &&
                visible.Contains(center) && vm.ActiveTextRange?.Atoms.First() == hit.First, "Incorrect jump or hidden selection");
            if (vm.ActiveTextRange is { Quads.Count: 1, IsUncertain: false } chosen)
                penExample = chosen;
            visits++;
        }
        var page = vm.CurrentPageNumber;
        var offset = layout.Workspace.PageScrollViewer.VerticalOffset;
        study.ContentsTab.IsChecked = true;
        study.ContentsTab.RaiseEvent(new RoutedEventArgs(RadioButton.ClickEvent));
        await study.ActiveContents;
        await Settle();
        TestAssert.True(study.OutlineSource.Text == "页首摘录" && study.Entries.Items.Count == vm.TotalPages);
        var from = study.Entries.SelectedItem as InkboardPdfStudio.Services.Documents.ContentsEntry;
        TestAssert.True(from?.PageNumber == page && Math.Abs(layout.Workspace.PageScrollViewer.VerticalOffset - offset) < 3);
        study.Entries.SelectedIndex = vm.TotalPages - 1;
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await Settle();
        TestAssert.True(vm.CurrentPageNumber == vm.TotalPages && layout.Workspace.TravelBack.IsEnabled);
        await InvokeButton(layout.Workspace, "返回原处");
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await Settle();
        var delta = Math.Abs(layout.Workspace.PageScrollViewer.VerticalOffset - offset);
        Console.WriteLine($"CONTENTS on {vm.TotalPages} pages, back to page {page}, offset error={delta:F2} DIPs");
        TestAssert.True(vm.CurrentPageNumber == page && delta < 3);
        if (Environment.GetEnvironmentVariable("INKBOARD_TEST_STROKES") is { Length: > 0 } expected)
        {
            var counts = expected.Split(',').Select(int.Parse).ToArray();
            var timer = Stopwatch.StartNew();
            study.NotesTab.IsChecked = true;
            study.NotesTab.RaiseEvent(new RoutedEventArgs(RadioButton.ClickEvent));
            await study.ActiveNotes;
            var items = study.Notes.Items.Cast<InkboardPdfStudio.Services.Documents.ReviewItem>().ToArray();
            var actual = Enumerable.Range(1, vm.TotalPages).Select(p => items.Where(r => r.PageNumber == p).Sum(r => r.Strokes)).ToArray();
            Console.WriteLine($"NOTES {items.Length} rows, ink={actual.Sum()}, pages={actual.Count(c => c > 0)}, index={timer.Elapsed.TotalMilliseconds:F1}ms");
            TestAssert.True(counts.SequenceEqual(actual), $"Review ink count mismatch {string.Join(',', actual)}");
            var last = items.Last(i => i.Strokes > 0);
            study.Notes.SelectedItem = last;
            await vm.EnsureCurrentPagePreviewLoadedAsync();
            await Settle();
            TestAssert.True(vm.CurrentPageNumber == last.PageNumber && vm.CurrentPageInkStrokes.Count == actual[last.PageNumber - 1]);
            CheckNotePosition(layout, last);
            await ExerciseReferenceRound(layout, vm, items);
            var output = Path.Combine(home, "review.md");
            vm.ShowExportDialog = dialog => { dialog.FileName = output; return true; };
            await InvokeButton(study, "导出重点摘录");
            TestAssert.True(await study.ActiveReviewExport);
            var notes = File.ReadAllText(output);
            TestAssert.True(notes.Contains($"· {counts.Sum()} 笔") && !notes.Contains(home));
            for (int number = 1; number <= counts.Length; number++)
            {
                var heading = $"## 第 {number} 页";
                TestAssert.True(notes.Contains(heading) == items.Any(r => r.PageNumber == number));
            }
            Console.WriteLine($"PASS MD reference {items.Length} rows, {counts.Sum()} strokes, page headings cross-checked");
        }
        TestAssert.True(ReferenceEquals(recognition, vm.ActiveRecognition) && !vm.HasUnsavedChanges &&
            before.SequenceEqual(Digest(path)) && before.SequenceEqual(Digest(src)));
        if (Environment.GetEnvironmentVariable("INKBOARD_TEST_PEN_EXCERPT") == "1")
        {
            var selected = penExample ?? throw new InvalidOperationException("No eligible single-line example.");
            vm.SelectPage(selected.PageNumber);
            await vm.EnsureCurrentPagePreviewLoadedAsync();
            await Settle();
            var initial = vm.CurrentPageInkStrokes.Count;
            var index = (await vm.ReadTextPageAsync(selected.PageNumber))!;
            StudioHighlighterTests.Draw(vm,index,selected.Quads.Single(),reverse:true);
            await study.ActiveNotes;
            await Settle();
            study.NoteQuery.Text = selected.Text;
            var highlighted = study.Notes.Items.Cast<InkboardPdfStudio.Services.Documents.ReviewItem>()
                .Single(item => item.Label == "荧光笔" && item.Quote == selected.Text && item.PageNumber == selected.PageNumber);
            study.Notes.SelectedItem = highlighted;
            await Settle();
            CheckNotePosition(layout,highlighted);
            TestAssert.True(vm.CurrentPageInkStrokes.Count == initial + 1 && vm.Undo());
            await study.ActiveNotes;
            TestAssert.True(vm.CurrentPageInkStrokes.Count == initial && vm.Redo());
            await study.ActiveNotes;
            TestAssert.True(vm.CurrentPageInkStrokes.Count == initial + 1 && vm.Undo());
            await study.ActiveNotes;
            TestAssert.True(vm.CurrentPageInkStrokes.Count == initial && ReferenceEquals(recognition,vm.ActiveRecognition) &&
                before.SequenceEqual(Digest(path)) && before.SequenceEqual(Digest(src)));
            Console.WriteLine($"PASS HIGHLIGHTER reference p{selected.PageNumber}, OCR={selected.HasOcr}, length={selected.Text.Length}, quote, focus, undo redo and original intact");
        }
        if (Environment.GetEnvironmentVariable("INKBOARD_TEST_WRITING") == "1")
        {
            study.NoteQuery.Clear();
            await study.ActiveNotes;
            await ExerciseWritingReference(layout,vm);
            TestAssert.True(before.SequenceEqual(Digest(path)) && before.SequenceEqual(Digest(src)) &&
                ReferenceEquals(recognition, vm.ActiveRecognition));
        }
        study.Close();
        Console.WriteLine($"PASS SEARCH WPF {visits} destinations at 145%, no rescans or file changes");
    }
}
