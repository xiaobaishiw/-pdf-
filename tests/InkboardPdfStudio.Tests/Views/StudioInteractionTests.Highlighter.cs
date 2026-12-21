using System.IO;
using System.Windows;
using System.Windows.Controls;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Tests.Services.Documents;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    private static async Task ExerciseHighlighter(Window window, EditorLayout layout, EditorViewModel vm, string path)
    {
        var before = File.ReadAllBytes(path);
        vm.OpenDocument(path);
        window.Show();
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await vm.ActiveOcrCache;
        await Settle();
        vm.StartRecognition([1]);
        await vm.ActiveRecognition;
        TestAssert.True(await vm.SetRememberOcrAsync(true));
        var recognition = vm.ActiveRecognition;
        var page = (await vm.ReadTextPageAsync(1))!;
        var title = (await vm.FindTextAsync("Inkboard PDF Studio"))!;
        var phrase = (await vm.FindTextAsync("离线识别中文"))!;
        vm.ClearTextRange();
        vm.ZoomToPageZoom(1.65);
        await Settle();
        StudioHighlighterTests.Draw(vm, page, title.Quads.Single());
        StudioHighlighterTests.Draw(vm, page, phrase.Quads.Single(), reverse:true);
        StudioHighlighterTests.Draw(vm, page, phrase.Quads.Single());
        StudioReviewItemsTests.AddInk(vm, true, 338);
        var study = layout.Study;
        await InvokeButton(layout,"查看重点");
        await study.ActiveNotes;
        await Settle();
        ReviewItem[] Markers() => study.Notes.Items.Cast<ReviewItem>().Where(r => r.Label == "荧光笔").ToArray();
        var entries = Markers();
        TestAssert.True(entries.Length == 3 && entries.Sum(e => e.Strokes) == 4 &&
            entries[0].Quote == title.Text && entries[1].Quote == phrase.Text && entries[1].Strokes == 2 && entries[2].Quote == "",
            string.Join("|",entries.Select(e => $"{e.DisplayText}/{e.Strokes}")));
        study.Ink.IsChecked = true;
        study.Ink.RaiseEvent(new RoutedEventArgs(RadioButton.ClickEvent));
        study.NoteQuery.Text = "离 线";
        TestAssert.True(study.Notes.Items.Count == 1 && study.ReviewStatus.Text.Contains("2 笔"));
        var item = Markers().Single();
        study.Notes.SelectedItem = item;
        await Settle();
        CheckNotePosition(layout, item);
        Capture(layout,"marker-list");
        await InvokeButton(study,"开始复习");
        await Settle();
        TestAssert.True(study.RoundQuote.Text == phrase.Text && study.RoundDetail.Text.Contains("荧光笔"));
        CheckNotePosition(layout,item);
        Capture(layout,"marker-round");
        await InvokeButton(study,"再看");
        await InvokeButton(study,"返回列表");
        TestAssert.True(study.ReviewFlags!.Contains(Markers().Single()));
        StudioReviewItemsTests.AddInk(vm, y: 310);
        await study.ActiveNotes;
        TestAssert.True(study.ReviewFlags!.Contains(Markers().Single()), "A margin note must not erase a flagged quotation.");
        TestAssert.True(vm.Undo());
        await study.ActiveNotes;
        TestAssert.True(study.ReviewFlags!.Contains(Markers().Single()));
        var output = Path.ChangeExtension(path,"pen.md");
        vm.ShowExportDialog = d => { d.FileName = output; return true; };
        await InvokeButton(study,"导出重点摘录");
        TestAssert.True(await study.ActiveReviewExport);
        var md = File.ReadAllText(output);
        TestAssert.True(md.Contains("荧光笔摘录") && md.Split(phrase.Text).Length == 2 && !md.Contains(title.Text));
        output = Path.ChangeExtension(path,"pen.pdf");
        await InvokeButton(study,"导出复习讲义");
        study.AppendNotes.IsChecked = true;
        await InvokeButton(study,"导出讲义 PDF");
        TestAssert.True(await study.ActiveReviewExport);
        var check = new EditorViewModel();
        check.OpenDocument(output);
        var notes = await check.ReadTextPageAsync(2);
        TestAssert.True(check.TotalPages == 2 && notes!.Lines.Any(l => l.Text == phrase.Text) &&
            !notes.Lines.Any(l => l.Text.Contains(title.Text)));
        if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is { Length: > 0 } folder)
            File.Copy(output, Path.Combine(folder,"handout-highlighter.pdf"), true);
        TestAssert.True(vm.HasUnsavedChanges && ReferenceEquals(recognition,vm.ActiveRecognition) &&
            before.SequenceEqual(File.ReadAllBytes(path)));
        study.NoteQuery.Text = "";
        TestAssert.True(vm.Undo());
        await study.ActiveNotes;
        TestAssert.True(Markers().Length == 2 && Markers().Sum(e => e.Strokes) == 3);
        TestAssert.True(vm.Redo());
        await study.ActiveNotes;
        TestAssert.True(Markers().Length == 3 && Markers().Sum(e => e.Strokes) == 4);
        vm.SaveDocument();
        await vm.ActiveOcrCache;
        if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is { Length: > 0 } samples)
            File.Copy(path, Path.Combine(samples,"saved-highlighter.pdf"), true);
        study.Close();
        vm.OpenDocument(path);
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await vm.ActiveOcrCache;
        await InvokeButton(layout,"查看重点");
        await study.ActiveNotes;
        await Settle();
        TestAssert.True(!vm.HasUnsavedChanges && Markers().Length == 3 &&
            Markers().Single(e => e.Strokes == 2).Quote == phrase.Text);
        ThemeManager.Shared.SetMode(AppThemeMode.Dark);
        await Settle();
        Capture(layout,"marker-reopen");
        study.Close();
        Console.WriteLine("PASS HIGHLIGHTER WPF offline OCR, native text, 165%, duplicate ink, locate, filtered self-test, Markdown and appendix, undo redo, save reopen");
    }
}
