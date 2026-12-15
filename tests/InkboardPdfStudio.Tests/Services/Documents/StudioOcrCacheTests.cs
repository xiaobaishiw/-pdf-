using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using iText.Kernel.Pdf;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.ViewModels;
using CountingOcr = InkboardPdfStudio.Tests.Services.Documents.StudioAreaSelectionTests.CountingOcr;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static class StudioOcrCacheTests
{
    private static readonly Rect Row = new(36, 202, 130, 44);
    private static readonly Rect Left = new(39, 208, 40, 29);

    private static EditorViewModel Open(string path, CountingOcr ocr, bool wait = true)
    {
        var vm = new EditorViewModel(new PdfDocumentService(), new PdfFileDialogService(),
            new PdfThumbnailService(), new PdfPageImageService(), new PdfTextSelectionService(), ocr);
        vm.OpenDocument(path);
        if (wait) vm.ActiveOcrCache.GetAwaiter().GetResult();
        return vm;
    }

    private static void Recognize(EditorViewModel vm, Rect? area = null, bool force = false)
    {
        vm.StartRecognition([1], force, area);
        vm.ActiveRecognition.GetAwaiter().GetResult();
        vm.ActiveOcrCache.GetAwaiter().GetResult();
    }

    private static void Enable(EditorViewModel vm)
    {
        TestAssert.True(vm.CanRememberOcr, vm.OcrCacheHint);
        TestAssert.True(vm.SetRememberOcrAsync(true).GetAwaiter().GetResult(), vm.RecognitionMessage);
        TestAssert.True(vm.RememberOcrResults);
    }

    public static void Run()
    {
        if (Environment.GetEnvironmentVariable("INKBOARD_TEST_CACHE_READER") is { Length: > 0 } folder)
        {
            AppContext.SetData("Inkboard.OcrCachePath", Path.Combine(folder, "records"));
            var engine = new CountingOcr();
            var file = Environment.GetEnvironmentVariable("INKBOARD_TEST_CACHE_FILE") ?? "机密课件.pdf";
            var text = Environment.GetEnvironmentVariable("INKBOARD_TEST_CACHE_TEXT") ?? "本地识别中文";
            var restored = Open(Path.Combine(folder, file), engine, wait: false);
            Recognize(restored, Row);
            TestAssert.True(restored.RememberOcrResults && restored.HasPageRecognition(1));
            TestAssert.Equal(text, restored.SelectedText);
            TestAssert.Equal(0, engine.Calls);
            return;
        }
        var temp = Directory.CreateTempSubdirectory("inkboard-ocr-cache-");
        var cache = Path.Combine(temp.FullName, "records");
        var previous = AppContext.GetData("Inkboard.OcrCachePath");
        AppContext.SetData("Inkboard.OcrCachePath", cache);
        try
        {
            var path = Path.Combine(temp.FullName, "机密课件.pdf");
            StudioTextTests.CreateDocument(path);
            var before = SHA256.HashData(File.ReadAllBytes(path));
            var ocr = new CountingOcr();
            var vm = Open(path, ocr);
            TestAssert.True(!vm.RememberOcrResults);
            Recognize(vm);
            TestAssert.Equal(1, ocr.Calls);
            TestAssert.True(!Directory.Exists(cache) && !Open(path, ocr).HasPageRecognition(1));
            Enable(vm);
            Recognize(vm, Left);
            TestAssert.True(vm.CorrectOcrSelection("本地"));
            vm.ActiveOcrCache.GetAwaiter().GetResult();
            TestAssert.True(!vm.HasUnsavedChanges);
            CheckSeparateProcess(temp.FullName);
            var record = Directory.GetFiles(cache).Single();
            var data = File.ReadAllBytes(record);
            TestAssert.True(!Path.GetFileName(record).Contains("机密课件") && data.Length > 0);
            foreach (var secret in new[] { path, "离线识别中文", "本地识别中文" })
                foreach (var encoding in new[] { Encoding.UTF8, Encoding.Unicode })
                    TestAssert.True(data.AsSpan().IndexOf(encoding.GetBytes(secret)) < 0);

            var reopened = Open(path, ocr, wait: false);
            var watch = Stopwatch.StartNew();
            Recognize(reopened, Row);
            TestAssert.True(reopened.RememberOcrResults && reopened.HasAdditionalText(1), reopened.RecognitionMessage);
            TestAssert.Equal("本地识别中文", reopened.SelectedText);
            TestAssert.Equal(1, ocr.Calls);
            Console.WriteLine($"PASS OCR persistent hit + select {watch.ElapsedMilliseconds}ms, {data.Length} bytes, no inference");
            TestAssert.True(vm.Undo());
            vm.ActiveOcrCache.GetAwaiter().GetResult();
            var undone = Open(path, ocr);
            Recognize(undone, Row);
            TestAssert.Equal("离线识别中文", undone.SelectedText);
            TestAssert.True(vm.Redo());
            vm.ActiveOcrCache.GetAwaiter().GetResult();
            TestAssert.True(before.SequenceEqual(SHA256.HashData(File.ReadAllBytes(path))));
            var other = Path.Combine(temp.FullName, "同内容不同路径.pdf");
            File.Copy(path, other);
            TestAssert.True(!Open(other, ocr).RememberOcrResults);

            var fresh = Open(path, ocr);
            Recognize(fresh, Row);
            TestAssert.Equal("本地识别中文", fresh.SelectedText);
            fresh.ApplyTextMark(PdfTextMarkKind.Highlight);
            fresh.SaveDocument();
            fresh.ActiveOcrCache.GetAwaiter().GetResult();
            CheckSeparateProcess(temp.FullName);
            var saved = Open(path, ocr);
            TestAssert.True(saved.HasAdditionalText(1) && saved.RememberOcrResults, fresh.RecognitionMessage);
            TestAssert.Equal(1, saved.Studio.Marks.Count);
            Recognize(saved, Row);
            TestAssert.Equal("本地识别中文", saved.SelectedText);
            TestAssert.Equal(1, ocr.Calls);
            TestAssert.True(saved.SetRememberOcrAsync(false).GetAwaiter().GetResult());
            TestAssert.True(!saved.RememberOcrResults && saved.HasAdditionalText(1) && !File.Exists(record));
            Recognize(reopened, Row, force: true);
            TestAssert.True(!File.Exists(record) && !reopened.RememberOcrResults, "A stale tab restored a cleared record.");
            TestAssert.True(!Open(path, ocr).HasPageRecognition(1));
            TestAssert.True(Directory.GetFiles(cache).Length == 0);

            PartialAndClear(path, cache);
            CorruptionAndChanges(path, cache, other);
            Console.WriteLine("PASS OCR cache privacy, corrections, save, stale tabs, clear, invalidation");
        }
        finally
        {
            AppContext.SetData("Inkboard.OcrCachePath", previous);
            temp.Delete(true);
        }
    }

    internal static void CheckSeparateProcess(string folder, string file = "机密课件.pdf", string text = "本地识别中文")
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!)
        {
            CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true
        };
        if (Path.GetFileNameWithoutExtension(start.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(typeof(StudioOcrCacheTests).Assembly.Location);
        start.Environment["INKBOARD_TEST_FILTER"] = "StudioOcrCache";
        start.Environment["INKBOARD_TEST_CACHE_READER"] = folder;
        start.Environment["INKBOARD_TEST_CACHE_FILE"] = file;
        start.Environment["INKBOARD_TEST_CACHE_TEXT"] = text;
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        TestAssert.True(process.WaitForExit(60000), "Cache reader did not exit.");
        TestAssert.Equal(0, process.ExitCode, output.GetAwaiter().GetResult());
        Console.WriteLine("OCRTEST another process restored the corrected text without rerunning OCR");
    }

    private static void PartialAndClear(string path, string cache)
    {
        var ocr = new CountingOcr();
        var vm = Open(path, ocr);
        vm.OcrOrientation = 0;
        Enable(vm);
        Recognize(vm, Row);
        TestAssert.Equal(1, ocr.Calls);
        vm = Open(path, ocr);
        TestAssert.Equal(0, vm.OcrOrientation);
        Recognize(vm, Left);
        TestAssert.Equal("离线", vm.SelectedText);
        TestAssert.Equal(1, ocr.Calls);
        Recognize(vm, new Rect(30, 301, 120, 40));
        TestAssert.Equal(2, ocr.Calls);
        vm = Open(path, ocr);
        Recognize(vm, new Rect(30, 301, 120, 40));
        TestAssert.Equal(2, ocr.Calls);
        vm.OcrOrientation = 180;
        Recognize(vm, Row);
        TestAssert.Equal(3, ocr.Calls);
        vm.ClearRecognition();
        vm.ActiveOcrCache.GetAwaiter().GetResult();
        TestAssert.True(!vm.RememberOcrResults && !vm.HasPageRecognition(1) && !Directory.GetFiles(cache).Any());
        var enabling = vm.SetRememberOcrAsync(true);
        vm.ClearRecognition();
        vm.ActiveOcrCache.GetAwaiter().GetResult();
        enabling.GetAwaiter().GetResult();
        TestAssert.True(!vm.RememberOcrResults && !Directory.GetFiles(cache).Any());
    }

    private static void CorruptionAndChanges(string path, string cache, string other)
    {
        var ocr = new CountingOcr();
        var vm = Open(path, ocr);
        Recognize(vm);
        Enable(vm);
        var record = Directory.GetFiles(cache).Single();
        var bytes = File.ReadAllBytes(record);
        bytes[^1] ^= 1;
        File.WriteAllBytes(record, bytes);
        var broken = Open(path, ocr);
        TestAssert.True(!broken.RememberOcrResults && !broken.HasPageRecognition(1));
        Enable(broken);
        Recognize(broken);
        File.SetLastWriteTimeUtc(record, DateTime.UtcNow.AddDays(-31));
        TestAssert.True(!Open(path, ocr).RememberOcrResults && !File.Exists(record));
        var final = Open(path, ocr);
        Enable(final);
        Recognize(final);
        File.Copy(other, path, true);
        var replaced = Open(path, ocr);
        TestAssert.True(!replaced.RememberOcrResults && !replaced.HasPageRecognition(1));
        replaced.ClearRecognition();
        replaced.ActiveOcrCache.GetAwaiter().GetResult();
        TestAssert.True(!File.Exists(record));
        File.WriteAllText(Path.Combine(cache, "user.txt"), "unrelated");
        var invalid = Path.Combine(cache, "user.txt");
        AppContext.SetData("Inkboard.OcrCachePath", invalid);
        var readOnly = Open(path, ocr);
        Recognize(readOnly);
        TestAssert.True(!readOnly.SetRememberOcrAsync(true).GetAwaiter().GetResult());
        TestAssert.True(!readOnly.RememberOcrResults && readOnly.HasAdditionalText(1));
        TestAssert.Equal("unrelated", File.ReadAllText(invalid));
    }
}
