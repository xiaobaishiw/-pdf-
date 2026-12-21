using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using iText.Kernel.Pdf;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static class StudioAreaSelectionTests
{
    public static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("inkboard-area-");
        try
        {
            var path = Path.Combine(folder.FullName, "mixed.pdf");
            StudioTextTests.CreateDocument(path);
            var before = SHA256.HashData(File.ReadAllBytes(path));
            var ocr = new CountingOcr();
            var vm = new EditorViewModel(new PdfDocumentService(), new PdfFileDialogService(),
                new PdfThumbnailService(), new PdfPageImageService(), new PdfTextSelectionService(), ocr);
            vm.OpenDocument(path);
            var busy = 0;
            vm.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(vm.IsOcrBusy) && vm.IsOcrBusy) busy++;
            };
            var view = new Size(600, 800);
            var row = new Rect(36, 202, 130, 44);
            var left = new Rect(39, 208, 40, 29);
            var blank = new Rect(40, 601, 180, 80);

            void Box(Rect area, string text, int expectedCalls, double scale = 1, bool force = false)
            {
                var bounds = new Rect(area.X * scale, area.Y * scale, area.Width * scale, area.Height * scale);
                vm.ChooseOcrArea(force);
                vm.SelectTextAsync(1, bounds.BottomRight, bounds.TopLeft,
                    new Size(view.Width * scale, view.Height * scale)).GetAwaiter().GetResult();
                vm.ActiveRecognition.GetAwaiter().GetResult();
                TestAssert.Equal(expectedCalls, ocr.Calls, $"Expected {expectedCalls} OCR calls, got {ocr.Calls} for {area}.");
                TestAssert.Equal(expectedCalls, busy, "A cache hit showed the OCR busy state.");
                TestAssert.Equal(text, vm.SelectedText);
                TestAssert.True(!vm.IsOcrBusy && !vm.IsChoosingOcrArea && !vm.IsRecognitionModeEnabled);
            }

            Box(new Rect(20, 25, 360, 65), "Inkboard PDF Studio", 0);
            vm.StartRecognition([1]);
            vm.ActiveRecognition.GetAwaiter().GetResult();
            TestAssert.Equal(1, ocr.Calls);
            var index = vm.ReadTextPageAsync(1).GetAwaiter().GetResult()!;
            Box(row, "离线识别中文", 1);
            Box(left, "离线", 1, 2.75);
            TestAssert.Same(index, vm.ReadTextPageAsync(1).GetAwaiter().GetResult()!);
            TestAssert.True(vm.CorrectOcrSelection("本地"));
            Box(row, "本地识别中文", 1);
            Box(blank, "", 1);
            TestAssert.True(vm.Undo());
            Box(row, "离线识别中文", 1);
            TestAssert.True(vm.Redo());
            Box(row, "本地识别中文", 1);
            vm.ChooseOcrArea(force: true);
            vm.CancelRecognition();
            Box(row, "本地识别中文", 1);

            vm.ClearRecognition();
            Box(row, "离线识别中文", 2);
            Box(left, "离线", 2);
            Box(row, "离线识别中文", 2, 1.35);
            Box(blank, "", 3);
            Box(blank, "", 3);
            Box(row, "离线识别中文", 3);
            // Disconnected scans must not incorrectly cover the space between them.
            Box(new Rect(40, 320, 65, 55), "", 4);
            vm.StartRecognition([1]);
            vm.ActiveRecognition.GetAwaiter().GetResult();
            Box(blank, "", 5);
            Box(row, "离线识别中文", 6, force: true);
            Box(blank, "", 6);
            Box(row, "离线识别中文", 6);
            vm.OcrOrientation = 180;
            Box(row, "离线识别中文", 7);
            Box(left, "离线", 7);
            // A fresh region at a different orientation isn't a new whole-page scan.
            Box(blank, "", 8);
            vm.ChooseOcrArea();
            vm.CancelRecognition();
            TestAssert.True(!vm.IsChoosingOcrArea && !vm.IsOcrBusy);
            TestAssert.Equal(8, ocr.Calls);
            TestAssert.True(!vm.HasUnsavedChanges && before.SequenceEqual(SHA256.HashData(File.ReadAllBytes(path))));

            // Evict the first page from both the merged-text and PDF parsing caches.
            var large = Path.Combine(folder.FullName, "many-pages.pdf");
            using (var pdf = new PdfDocument(new PdfReader(path), new PdfWriter(large)))
                for (var i = 0; i < 65; i++) pdf.AddNewPage();
            vm.OpenDocument(large);
            vm.StartRecognition([1]);
            vm.ActiveRecognition.GetAwaiter().GetResult();
            for (var i = 3; i <= 67; i++) vm.ReadTextPageAsync(i).GetAwaiter().GetResult();
            Box(row, "离线识别中文", 9);
            TestAssert.Equal(1, vm.CurrentPageNumber);
            TestAssert.True(!vm.HasUnsavedChanges);
        }
        finally { folder.Delete(true); }
    }

    // Exercise page rasterization, selection and the model boundary, with predictable
    // glyph locations and an exact count of neural recognition requests.
    internal sealed class CountingOcr : IPdfOfflineOcrService, IPageOcrEngine
    {
        public double Confidence { get; init; } = 1;
        public Rect? Glyph { get; init; }
        public int Calls { get; private set; }
        public Task<OcrPageResult> ReadAsync(BitmapSource bitmap, OcrRequest request,
            IProgress<OcrProgress>? progress, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            Calls++;
            var r = Glyph ?? new Rect(40,210,19,25);
            var atoms = "离线识别中文".Select((ch, i) =>
                new TextAtom(ch.ToString(), TextQuad.FromRect(new Rect((r.X + i * (r.Width+1)) * bitmap.PixelWidth / 600d,
                    r.Y * bitmap.PixelHeight / 800d, r.Width * bitmap.PixelWidth / 600d,
                    r.Height * bitmap.PixelHeight / 800d)), TextOrigin.Recognized, Confidence))
                .Where(a => request.Regions!.Any(r => r.Contains(a.Quad.Center))).ToArray();
            return Task.FromResult(atoms.Length == 0 ? OcrPageResult.Empty : new OcrPageResult([new TextLine(atoms)]));
        }

        public Task<PdfTextSelectionResult> RecognizeAsync(ImageSource pageImage, Rect selectionBounds,
            Size displaySize, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Unexpected legacy OCR request");
    }
}
