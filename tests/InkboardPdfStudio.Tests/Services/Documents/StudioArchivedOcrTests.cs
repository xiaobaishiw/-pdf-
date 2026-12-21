using System.IO;
using System.Security.Cryptography;
using System.Windows.Media;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Tests.Services.Documents;

internal static class StudioArchivedOcrTests
{
    public static void Run()
    {
        var temp = Directory.CreateTempSubdirectory("inkboard-history-ocr-");
        var old = AppContext.GetData("Inkboard.OcrCachePath");
        var prior = AppContext.GetData("Inkboard.VersionsPath");
        try
        {
            var cache = Directory.CreateDirectory(Path.Combine(temp.FullName,"ocr"));
            AppContext.SetData("Inkboard.OcrCachePath",cache.FullName);
            AppContext.SetData("Inkboard.VersionsPath",Path.Combine(temp.FullName,"versions"));
            var ocr = new StudioAreaSelectionTests.CountingOcr();
            EditorViewModel Open(string path)
            {
                var editor = StudioReopenTests.Create(ocr);
                editor.OpenDocument(path);
                editor.ActiveVersions.GetAwaiter().GetResult();
                editor.ActiveOcrCache.GetAwaiter().GetResult();
                return editor;
            }
            var path=Path.Combine(temp.FullName,"pair.pdf");
            StudioTextTests.CreateDocument(path);
            var vm=Open(path);
            void Shift() => vm.AddWhiteMarginAsync(7,"left",Colors.White,true).GetAwaiter().GetResult();
            void Step(bool undo, int expected)
            {
                TestAssert.True(undo ? vm.Undo() : vm.Redo());
                TestAssert.True(vm.ActiveVersionSwitch.GetAwaiter().GetResult(),vm.RecognitionMessage);
                TestAssert.True(vm.RememberOcrResults && vm.RememberedPageCount==expected,
                    $"Wrong history frame: {vm.RememberedPageCount}, wanted {expected}");
            }
            vm.StartRecognition([1]);
            vm.ActiveRecognition.GetAwaiter().GetResult();
            TestAssert.True(vm.SetLocalVersionsAsync(true).GetAwaiter().GetResult());
            Shift();
            TestAssert.True(!cache.EnumerateFiles().Any(),"history alone must never store OCR");
            TestAssert.True(vm.SetRememberOcrAsync(true).GetAwaiter().GetResult());
            var primary=cache.GetFiles("*.ibocr").Single().FullName;
            var first=File.ReadAllBytes(primary);
            var date=File.GetLastWriteTimeUtc(primary).AddDays(-2);
            File.SetLastWriteTimeUtc(primary,date);
            Shift();
            var entry=cache.GetFiles("*.ivocr").Single().FullName;
            TestAssert.True(first.SequenceEqual(File.ReadAllBytes(entry)), "unchanged pre-save replaced ciphertext");
            TestAssert.True(File.GetLastWriteTimeUtc(entry)==date, "unexpected expiry renewal");
            var pdf=SHA256.HashData(File.ReadAllBytes(path));
            var head=File.ReadAllBytes(primary);
            vm=Open(path);
            Step(true,1);
            Step(false,1);
            // A different PDF revision, damaged ciphertext, or expired copy
            // may disable OCR here, but must not prevent PDF undo or affect the tip.
            File.WriteAllBytes(entry,head);
            Step(true,0);
            Step(false,1);
            first[^1]^=3;
            File.WriteAllBytes(entry,first);
            Step(true,0);
            Step(false,1);
            first[^1]^=3;
            File.WriteAllBytes(entry,first);
            File.SetLastWriteTimeUtc(entry,DateTime.UtcNow.AddDays(-31));
            Step(true,0);
            Step(false,1);
            TestAssert.True(head.SequenceEqual(File.ReadAllBytes(primary)));
            TestAssert.True(pdf.SequenceEqual(SHA256.HashData(File.ReadAllBytes(path))));
            Shift();
            TestAssert.True(!File.Exists(entry) && cache.GetFiles("*.ivocr").Length==1);
            var other=Path.Combine(cache.FullName,"unrelated.ivocr");
            File.WriteAllText(other,"unrelated");
            var stale=Open(path);
            TestAssert.True(vm.SetRememberOcrAsync(false).GetAwaiter().GetResult());
            TestAssert.True(cache.GetFiles().Single().FullName==other && vm.HasLocalVersions);
            TestAssert.True(stale.Undo() && stale.ActiveVersionSwitch.GetAwaiter().GetResult());
            TestAssert.True(stale.RememberedPageCount==0);
            TestAssert.True(stale.Redo() && stale.ActiveVersionSwitch.GetAwaiter().GetResult());
            stale.AddWhiteMarginAsync(9,"left",Colors.White,true).GetAwaiter().GetResult();
            TestAssert.True(!stale.RememberOcrResults && cache.GetFiles().Single().FullName==other);
            TestAssert.Equal(1,ocr.Calls);
            Console.WriteLine("OCR history: opt-in pair, expiry, foreign hash, corruption, stale tab after clear and unrelated file preserved");
        }
        finally
        {
            AppContext.SetData("Inkboard.OcrCachePath",old);
            AppContext.SetData("Inkboard.VersionsPath",prior);
            temp.Delete(true);
        }
    }
}
