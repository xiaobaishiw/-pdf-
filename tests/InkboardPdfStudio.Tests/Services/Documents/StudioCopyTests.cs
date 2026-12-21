using System.IO;
using System.Windows;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static class StudioCopyTests
{
    public static void Run()
    {
        var temp = Directory.CreateTempSubdirectory("inkboard-copy-");
        var old = AppContext.GetData("Inkboard.OcrCachePath");
        AppContext.SetData("Inkboard.OcrCachePath", Path.Combine(temp.FullName, "cache"));
        try
        {
            string FileIn(string name) => Path.Combine(temp.FullName, name);
            var path = FileIn("讲义 test.pdf");
            var copy = FileIn("导出 - 副本.pdf");
            StudioTextTests.CreateDocument(path);
            var bytes = File.ReadAllBytes(path);
            var time = File.GetLastWriteTimeUtc(path);
            var ocr = new StudioAreaSelectionTests.CountingOcr();
            var vm = StudioReopenTests.Create(ocr);
            vm.OpenDocument(path);
            vm.ActiveOcrCache.GetAwaiter().GetResult();
            vm.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();
            bool Export(string p, CancellationToken token = default) => vm.ExportCopyAsync(p, token).GetAwaiter().GetResult();
            void Original()
            {
                TestAssert.True(FileContent.Matches(path, bytes) && File.GetLastWriteTimeUtc(path) == time);
                TestAssert.True(vm.DocumentPath == path && !vm.IsExporting && !vm.IsSaving);
                TestAssert.True(!Directory.EnumerateFiles(temp.FullName, ".inkboard-*.tmp").Any());
            }
            TestAssert.True(Export(copy), vm.RecognitionMessage);
            TestAssert.True(FileContent.Matches(copy, bytes) && !vm.HasUnsavedChanges);
            Original();
            TestAssert.True(vm.FindTextAsync("Inkboard PDF").GetAwaiter().GetResult() != null);
            vm.ApplyTextMark(PdfTextMarkKind.Highlight);
            vm.ClearTextRange();
            StudioReviewItemsTests.AddComment(vm, "重新梳理这条指令");
            StudioReviewItemsTests.AddInk(vm);
            TestAssert.True(vm.HasUnsavedChanges);
            TestAssert.True(!Export(path) && !Export(Path.Combine(temp.FullName,".",Path.GetFileName(path).ToUpperInvariant())));
            TestAssert.True(!Export(FileIn("file.inkboard")) && !Export(path + ":note.pdf"));
            TestAssert.True(!Export(copy, new CancellationToken(true)));
            TestAssert.True(!Export(FileIn("missing/sub.pdf")));
            using (var hold = File.Open(copy, FileMode.Open, FileAccess.Read, FileShare.Read))
                TestAssert.True(!Export(copy), "Replace should fail if a reader forbids deletion");
            TestAssert.True(FileContent.Matches(copy, bytes));
            Original();
            TestAssert.True(Export(copy), vm.RecognitionMessage);
            TestAssert.True(vm.HasUnsavedChanges && vm.CurrentPageInkStrokes.Count == 1);
            var state = PdfHandwritingPersistenceService.ReadSnapshot(copy, File.ReadAllBytes(copy));
            TestAssert.True(state.Comments?.Single().Text == "重新梳理这条指令" && state.TextStudio?.Marks.Count == 1);
            TestAssert.True(vm.Undo() && vm.CurrentPageInkStrokes.Count == 0);
            TestAssert.True(vm.Redo() && vm.CurrentPageInkStrokes.Count == 1);
            Original();
            var changed = bytes.ToArray();
            changed[^1] = (byte)(changed[^1] ^ 1);
            var copyBytes = File.ReadAllBytes(copy);
            File.WriteAllBytes(path, changed);
            File.SetLastWriteTimeUtc(path, time);
            TestAssert.True(!Export(copy) && FileContent.Matches(path, changed) && FileContent.Matches(copy, copyBytes));
            File.WriteAllBytes(path, bytes);
            File.SetLastWriteTimeUtc(path, time);
            Original();
            vm.SaveDocument();
            TestAssert.True(!vm.HasUnsavedChanges && !FileContent.Matches(path, bytes));
            TestAssert.True(ocr.Calls == 0);
            Console.WriteLine("PASS COPY untouched PDF exact, changed copy and undo, path aliases, locked target, canceled, external same-size change and later explicit save");

            var recovery = new WhiteboardRecoveryService(FileIn("recovery"));
            var boards = new WhiteboardDocumentService();
            path = FileIn("白板.inkboard");
            copy = FileIn("白板副本.inkboard");
            boards.Create(path);
            vm = StudioReopenTests.Create(ocr, recovery: recovery);
            vm.OpenDocument(path);
            bytes = File.ReadAllBytes(path);
            time = File.GetLastWriteTimeUtc(path);
            StudioReviewItemsTests.AddInk(vm);
            recovery.Save(path, boards.Load(path));
            TestAssert.True(!Export(path) && !Export(FileIn("白板.pdf")));
            TestAssert.True(Export(copy), vm.RecognitionMessage);
            var boardCopy = boards.Load(copy);
            TestAssert.True(boardCopy.Content.SourcePath == copy && vm.HasUnsavedChanges);
            TestAssert.True(File.Exists(recovery.GetRecoveryPath(path)));
            var other = StudioReopenTests.Create(ocr, recovery: recovery);
            other.OpenDocument(copy);
            TestAssert.True(other.CurrentPageInkStrokes.Count == 1 && !other.HasUnsavedChanges);
            TestAssert.True(vm.Undo() && vm.CurrentPageInkStrokes.Count == 0 && vm.Redo());
            Original();
            Console.WriteLine("PASS COPY whiteboard opened separately, dirty state, recovery and redo retained");

            path = FileIn("图层.pdf");
            copy = FileIn("图层副本.pdf");
            StudioTextTests.CreateDocument(path);
            bytes = File.ReadAllBytes(path);
            time = File.GetLastWriteTimeUtc(path);
            vm = StudioReopenTests.Create(ocr, recovery: recovery);
            vm.OpenDocument(path);
            vm.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();
            vm.AddCommentAnnotation(new Point(80, 80));
            vm.LayerNameDraft = "图层草稿";
            vm.CreateLayerCommand.Execute(null);
            TestAssert.True(vm.IsEmbeddedWhiteboardDocument);
            StudioReviewItemsTests.AddInk(vm);
            TestAssert.True(!Export(FileIn("图层.inkboard")));
            TestAssert.True(Export(copy), vm.RecognitionMessage);
            TestAssert.True(vm.IsEmbeddedWhiteboardDocument && vm.HasUnsavedChanges);
            Original();
            var layer = PdfHandwritingPersistenceService.ReadSnapshot(copy, File.ReadAllBytes(copy)).Layers!.Single();
            TestAssert.True(layer.Content.Pages.Count > 0);
            Console.WriteLine("PASS COPY inside a PDF whiteboard layer, exported parent PDF, original unchanged");
        }
        finally
        {
            AppContext.SetData("Inkboard.OcrCachePath", old);
            temp.Delete(true);
        }
    }
}
