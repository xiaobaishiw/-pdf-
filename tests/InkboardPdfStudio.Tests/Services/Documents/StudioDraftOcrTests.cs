using System.IO;
using System.Security.Cryptography;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Ocr;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Tests.Services.Documents;

internal static class StudioDraftOcrTests
{
    public static void Run()
    {
        var root = Directory.CreateTempSubdirectory("inkboard-recovery-ocr-");
        var previous = AppContext.GetData("Inkboard.OcrCachePath");
        var previousVersions = AppContext.GetData("Inkboard.VersionsPath");
        try
        {
            var cache = root.CreateSubdirectory("cache");
            AppContext.SetData("Inkboard.OcrCachePath", cache.FullName);
            AppContext.SetData("Inkboard.VersionsPath", Path.Combine(root.FullName, "history"));
            var path = Path.Combine(root.FullName, "case.pdf");
            StudioTextTests.CreateDocument(path);
            var original = SHA256.HashData(File.ReadAllBytes(path));
            var vm = new EditorViewModel();
            void Wait()
            {
                vm.ActiveVersions.GetAwaiter().GetResult();
                vm.ActiveOcrCache.GetAwaiter().GetResult();
                vm.ActiveEditLoad.GetAwaiter().GetResult();
                vm.ContentPreview.GetAwaiter().GetResult();
            }
            void Open()
            {
                vm = new EditorViewModel();
                vm.OpenDocument(path);
                Wait();
                vm.SelectTool(EditorToolKind.Select);
            }
            PageTextIndex Read(int page = 1) => vm.ReadTextPageAsync(page).GetAwaiter().GetResult()!;
            void Select(string text)
            {
                var index = Read();
                var row = index.Lines.Single(l => l.Text.Trim() == text);
                vm.SelectTextAsync(1, row.Atoms[0].Quad.Center, row.Atoms[^1].Quad.Center,
                    index.Space.Size).GetAwaiter().GetResult();
                TestAssert.Equal(text, vm.SelectedText);
            }
            void Restore()
            {
                var recognized = vm.ActiveRecognition;
                TestAssert.True(vm.HasPendingRecovery);
                TestAssert.True(vm.RestoreVersionAsync(vm.Versions!.Recovery!).GetAwaiter().GetResult(), vm.RecognitionMessage);
                Wait();
                TestAssert.Same(recognized, vm.ActiveRecognition);
                TestAssert.True(vm.HasUnsavedChanges);
            }
            void NativeDraft(string text)
            {
                vm.SelectPage(1);
                Select("Inkboard PDF Studio");
                vm.EditSelectedText();
                Wait();
                vm.UpdateDraft(text, vm.BoxDraft!.Style);
                TestAssert.True(vm.SaveRecoveryPointAsync().GetAwaiter().GetResult(), vm.VersionMessage);
                Wait();
            }
            void CheckDraftLines()
            {
                TestAssert.True(vm.RememberOcrResults && vm.RememberedPageCount == 2, "Two pages must return with the draft");
                var lines = Read().Lines;
                TestAssert.True(lines.Single(l => l.Text == "Offline image 2026").Atoms.All(a => a.Corrected));
                TestAssert.True(lines.All(l => l.Text != "离线识别中文") &&
                    lines.Count(l => !l.HasOcr && l.Text == "本地编辑测试") == 1);
                TestAssert.True(Read(2).Lines.Any(l => l.HasOcr && l.Text == "HELLO WORLD"));
            }
            string DraftFile() => cache.GetFiles("*." + vm.Versions!.Recovery!.Id.ToString("N") + ".ivocr").Single().FullName;
            Open();
            vm.StartRecognition([1, 2]);
            vm.ActiveRecognition.GetAwaiter().GetResult();
            Select("Offline image 2026");
            TestAssert.True(vm.CorrectOcrSelection(vm.SelectedText, null, true));
            vm.ClearTextRange();
            TestAssert.True(vm.SetRememberOcrAsync(true).GetAwaiter().GetResult());
            TestAssert.True(vm.SetLocalVersionsAsync(true).GetAwaiter().GetResult());
            Wait();
            var primary = cache.GetFiles("*.ibocr").Single().FullName;
            var authenticated = File.ReadAllBytes(primary);
            var stamp = File.GetLastWriteTimeUtc(primary).AddDays(-1);
            File.SetLastWriteTimeUtc(primary, stamp);
            Select("离线识别中文");
            TestAssert.True(vm.EditScanLineAsync().GetAwaiter().GetResult(), vm.RecognitionMessage);
            Wait();
            vm.UpdateDraft("本地编辑测试", vm.BoxDraft!.Style);
            TestAssert.True(vm.SaveRecoveryPointAsync().GetAwaiter().GetResult(), vm.VersionMessage);
            Wait();
            TestAssert.True(vm.HasDraftChanges && vm.BoxDraft?.Text == "本地编辑测试");
            TestAssert.True(Read().Lines.Any(l => l.HasOcr && l.Text == "离线识别中文"), "Idle capture changed the live OCR page");
            TestAssert.True(authenticated.SequenceEqual(File.ReadAllBytes(primary)));
            Open();
            var first = vm.Versions!.Recovery!;
            Restore();
            CheckDraftLines();
            var archive = DraftFile();
            var encrypted = File.ReadAllBytes(archive);
            TestAssert.True(File.GetLastWriteTimeUtc(archive) == stamp && !encrypted.SequenceEqual(authenticated));
            TestAssert.True(encrypted.AsSpan().IndexOf("Offline image"u8) < 0);
            TestAssert.True(original.SequenceEqual(SHA256.HashData(File.ReadAllBytes(path))));
            // An old live page cannot be substituted for a draft, even when the path matches.
            File.WriteAllBytes(archive, authenticated);
            Open(); Restore();
            TestAssert.True(vm.RememberedPageCount == 0 && Read().Lines.Any(l => l.Text == "本地编辑测试"));
            File.WriteAllBytes(archive, encrypted);
            File.SetLastWriteTimeUtc(archive, DateTime.UtcNow.AddDays(-31));
            Open(); Restore();
            TestAssert.True(vm.RememberedPageCount == 0 && vm.RememberOcrResults);
            File.WriteAllBytes(archive, encrypted);
            File.SetLastWriteTimeUtc(archive, stamp);
            Open(); Restore(); CheckDraftLines();
            vm.SaveDocument(); Wait();
            TestAssert.True(!vm.HasUnsavedChanges && vm.Versions!.Recovery == null && !File.Exists(archive));
            Open(); CheckDraftLines();
            TestAssert.True(vm.Undo() && vm.ActiveVersionSwitch.GetAwaiter().GetResult());
            Wait();
            TestAssert.True(Read().Lines.Any(l => l.Text == "离线识别中文" && l.HasOcr));
            TestAssert.True(vm.Redo() && vm.ActiveVersionSwitch.GetAwaiter().GetResult());
            Wait(); CheckDraftLines();
            NativeDraft("Revision");
            var replaced = DraftFile();
            vm.UpdateDraft("Later", vm.BoxDraft!.Style);
            TestAssert.True(vm.SaveRecoveryPointAsync().GetAwaiter().GetResult());
            var latest = DraftFile();
            TestAssert.True(!File.Exists(replaced) && latest != replaced && vm.Versions!.Recovery != first);
            Open();
            TestAssert.True(vm.DropLocalDraftAsync(vm.Versions!.Recovery!).GetAwaiter().GetResult());
            TestAssert.True(!File.Exists(latest) && cache.GetFiles("*.ivocr").Length == 1);
            NativeDraft("Private");
            Open();
            vm.ClearRecognition(); Wait();
            TestAssert.True(!vm.HasStoredOcr && !cache.GetFiles().Any());
            Restore();
            TestAssert.True(vm.RememberedPageCount == 0 && !vm.RememberOcrResults && !vm.HasStoredOcr);
            TestAssert.True(vm.Studio.Boxes.Any(b => b.Text == "Private"));
            ImageDraft(Path.Combine(root.FullName, "twins.pdf"), cache);
            Console.WriteLine("DRAFT OCR projected scan, neighbours, encrypted record, expiry, substitution, discard, clear, save and cold undo/redo OK");
        }
        finally
        {
            AppContext.SetData("Inkboard.OcrCachePath", previous);
            AppContext.SetData("Inkboard.VersionsPath", previousVersions);
            root.Delete(true);
        }
    }

    private static void ImageDraft(string path, DirectoryInfo cache)
    {
        // Two placements of the same resource. Only the left one is about to
        // be rotated. The right-hand recognition must survive independently.
        StudioTextTests.Twins(path);
        var original = File.ReadAllBytes(path);
        EditorViewModel Open()
        {
            var vm = new EditorViewModel();
            vm.OpenDocument(path);
            vm.ActiveVersions.GetAwaiter().GetResult();
            vm.ActiveOcrCache.GetAwaiter().GetResult();
            vm.SelectTool(EditorToolKind.Select);
            return vm;
        }
        var editor = Open();
        int Words() => editor.ReadTextPageAsync(1).GetAwaiter().GetResult()!.Lines.Count(
            line => line.HasOcr && line.Text.Contains("BEFORE"));
        void Rotate()
        {
            editor.EnterPdfEditing();
            editor.ActiveEditLoad.GetAwaiter().GetResult();
            var image = editor.EditBlocks.Where(b => b.Kind == PdfBlockKind.Picture).MinBy(b => b.Bounds.X)!;
            TestAssert.True(editor.SelectEditBlock(image));
            TestAssert.True(editor.ChangePictureAsync("cw").GetAwaiter().GetResult());
            TestAssert.True(editor.SaveRecoveryPointAsync().GetAwaiter().GetResult());
        }
        editor.StartRecognition([1]);
        editor.ActiveRecognition.GetAwaiter().GetResult();
        TestAssert.Equal(2, Words());
        TestAssert.True(editor.SetLocalVersionsAsync(true).GetAwaiter().GetResult());
        Rotate();
        TestAssert.True(!cache.EnumerateFiles().Any(), "Version opt-in alone enabled OCR");
        TestAssert.Equal(2, Words());
        editor.CancelEditStep();
        editor.FinishEditing();
        TestAssert.True(editor.DropLocalDraftAsync(editor.Versions!.Recovery!).GetAwaiter().GetResult());
        TestAssert.True(editor.SetRememberOcrAsync(true).GetAwaiter().GetResult());
        Rotate();
        TestAssert.Equal(2, Words());
        editor = Open();
        TestAssert.Equal(2, Words());
        TestAssert.True(editor.RestoreVersionAsync(editor.Versions!.Recovery!).GetAwaiter().GetResult());
        TestAssert.Equal(1, Words());
        TestAssert.True(editor.Undo() && editor.ActiveVersionSwitch.GetAwaiter().GetResult());
        TestAssert.Equal(2, Words());
        TestAssert.True(editor.Redo() && editor.ActiveVersionSwitch.GetAwaiter().GetResult());
        TestAssert.Equal(1, Words());
        TestAssert.True(original.SequenceEqual(File.ReadAllBytes(path)));
        Console.WriteLine("DRAFT single-use image, opt-in, isolated projection and version navigation OK");
    }
}
