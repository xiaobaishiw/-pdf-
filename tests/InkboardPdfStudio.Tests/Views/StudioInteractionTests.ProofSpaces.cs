using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.Tests.Services.Documents;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;
using InkboardPdfStudio.Views.Controls;
using iText.Kernel.Pdf;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    private sealed class SpacingReader : IPdfOfflineOcrService, IPageOcrEngine
    {
        internal int Calls { get; private set; }
        internal TextLine Row { get; set; } = null!;

        public Task<OcrPageResult> ReadAsync(BitmapSource bitmap, OcrRequest request,
            IProgress<OcrProgress>? progress, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            Calls++;
            var line = Row.Map(p => new Point(p.X * bitmap.PixelWidth / 780d, p.Y * bitmap.PixelHeight / 318d));
            return Task.FromResult(new OcrPageResult([line]));
        }

        public Task<PdfTextSelectionResult> RecognizeAsync(ImageSource image, Rect region, Size size,
            CancellationToken cancellation = default) => throw new InvalidOperationException();
    }

    private static async Task ExerciseProofSpaces(Window window, EditorLayout layout, string path)
    {
        var (pdf, title) = StudioScanFixtures.Market(true);
        File.WriteAllBytes(path, pdf);
        var heading = title.Bounds;
        double Position(int n) => n == 0 ? heading.X :
            heading.X + StudioScanFixtures.Type(title.Text[..n], 58).WidthIncludingTrailingWhitespace;
        var reader = new SpacingReader
        {
            Row = new TextLine(title.Atoms.Select((atom, i) => atom with
            {
                Quad = TextQuad.FromRect(new Rect(Position(i), heading.Y, Position(i + 1) - Position(i), heading.Height)),
                Confidence = atom.IsSpace ? .55 : .997
            }).ToArray())
        };
        var vm = new EditorViewModel(new PdfDocumentService(), new PdfFileDialogService(),
            new PdfThumbnailService(), new PdfPageImageService(), new PdfTextSelectionService(), reader);
        using var tab = new DocumentTabViewModel(Guid.NewGuid(), vm);
        layout.DataContext = vm;
        vm.OpenDocument(path);
        vm.SelectTool(EditorToolKind.Select);
        window.Show();
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await vm.ActiveOcrCache;
        TestAssert.True(await vm.SetRememberOcrAsync(true));
        vm.StartRecognition([1]);
        await vm.ActiveRecognition;
        await Settle();
        var proof = layout.Proof;
        async Task Start(bool expected)
        {
            var options = Find<RecognitionOptions>(layout).Single(x => x.IsVisible);
            options.Review.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, options.Review));
            await proof.ActiveReview;
            await Settle();
            TestAssert.Equal(expected, proof.IsVisible, "Uncertain internal space was missed or returned after confirmation.");
            if (!expected) return;
            TestAssert.True(proof.ValueField.Text == title.Text && proof.Status.Text.Contains("1 个空格") &&
                proof.Cues.Data is { } geometry && geometry.Bounds.Height > 3 && proof.NextRow.IsVisible);
        }
        await Start(true);
        Capture(layout, "proof-space-light");
        await InvokeButton(proof, "跳过此行");
        await proof.ActiveReview;
        TestAssert.True(!proof.IsVisible && !vm.CanUndo);
        ThemeManager.Shared.SetMode(AppThemeMode.Dark);
        await Start(true);
        Capture(layout, "proof-space-dark");
        await InvokeButton(proof, "确认并继续");
        await proof.ActiveReview;
        await vm.ActiveOcrCache;
        TestAssert.True(!proof.IsVisible && vm.CanUndo && !vm.HasUnsavedChanges);
        await Start(false);
        TestAssert.True(vm.Undo());
        await Start(true);
        await InvokeButton(proof, "结束校对");
        TestAssert.True(vm.Redo());
        await vm.ActiveOcrCache;
        vm.OpenDocument(path);
        await vm.ActiveOcrCache;
        await Start(false);
        var restored = (await vm.ReadTextPageAsync(1))!.Lines.Single(l => l.HasOcr);
        TestAssert.True(restored.Text == title.Text && restored.Atoms.All(a => a.Corrected && a.Confidence == 1));
        TestAssert.True(reader.Calls == 1 && !vm.HasUnsavedChanges && FileContent.Matches(path, pdf));
        Console.WriteLine("PASS SPACE single uncertain separator, bracket, skip, confirm, undo/redo, cache reopen and no new OCR or source change");

        // Both pages have low-confidence spaces. Only the page selected
        // in the handout should be reviewed, even when the viewer starts on page 1.
        var pair = Path.ChangeExtension(path, ".pair.pdf");
        using (var source = new PdfDocument(new PdfReader(new MemoryStream(pdf))))
        using (var target = new PdfDocument(new PdfWriter(pair)))
        {
            foreach (var note in new[] { "first note", "other note" })
            {
                var page = source.CopyPagesTo(1, 1, target).Single();
                var comment = new iText.Kernel.Pdf.Annot.PdfTextAnnotation(new iText.Kernel.Geom.Rectangle(20, 20, 12, 12));
                comment.SetContents(note);
                page.AddAnnotation(comment);
            }
        }
        var original = File.ReadAllBytes(pair);
        vm.OpenDocument(pair);
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await vm.ActiveOcrCache;
        vm.StartRecognition([1, 2]);
        await vm.ActiveRecognition;
        var job = vm.ActiveRecognition;
        vm.SelectPage(1);
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        var study = layout.Study;
        await InvokeButton(layout, "查看重点");
        await study.ActiveNotes;
        study.NoteQuery.Text = "other";
        await Settle();
        TestAssert.True(vm.HasOcrToReview(1) && vm.HasOcrToReview(2));
        TestAssert.Equal(1, study.Notes.Items.Count);
        await InvokeButton(study, "导出复习讲义");
        TestAssert.True(!study.ReviewHandoutText.IsVisible && study.HandoutPages.Text == "1 页  ·  2");
        study.SearchableBody.IsChecked = true;
        await Settle();
        TestAssert.True(study.ReviewHandoutText.IsVisible);
        await InvokeButton(study, "校对入选页");
        await proof.ActiveReview;
        TestAssert.True(proof.IsVisible && vm.CurrentPageNumber == 2 && proof.PageInfo.Text.Contains("第 2 页"));
        await InvokeButton(proof, "确认并继续");
        await proof.ActiveReview;
        await study.ActiveNotes;
        await Settle();
        TestAssert.True(!proof.IsVisible && !vm.HasOcrToReview(2) && vm.HasOcrToReview(1));
        TestAssert.True(study.HandoutOptions.IsVisible && study.SearchableBody.IsChecked == false &&
            study.SearchableHint.Text.Contains("重新勾选"));
        Capture(layout, "proof-scope-reset");
        study.SearchableBody.IsChecked = true;
        await Settle();
        TestAssert.True(!study.ReviewHandoutText.IsVisible && study.SearchableHint.Text.Contains("遮挡"));
        study.NoteQuery.Text = "";
        TestAssert.True(study.SearchableBody.IsChecked == false);
        study.SearchableBody.IsChecked = true;
        await Settle();
        TestAssert.True(study.ReviewHandoutText.IsVisible);
        await InvokeButton(study, "校对入选页");
        await proof.ActiveReview;
        TestAssert.True(proof.IsVisible && vm.CurrentPageNumber == 1);
        await InvokeButton(proof, "结束校对");
        TestAssert.True(!proof.IsVisible && vm.HasOcrToReview(1) && !vm.HasOcrToReview(2));
        TestAssert.Same(job, vm.ActiveRecognition);
        TestAssert.True(!vm.HasUnsavedChanges && FileContent.Matches(pair, original));
        Console.WriteLine("PASS SCOPE review only the selected sheet, content change resets consent, cancel preserves the other row");
    }
}
