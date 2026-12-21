using System.IO;
using System.Text;
using System.Windows;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static class StudioReviewExportTests
{
    public static void Run()
    {
        var temp = Directory.CreateTempSubdirectory("inkboard-notes-");
        var old = AppContext.GetData("Inkboard.OcrCachePath");
        AppContext.SetData("Inkboard.OcrCachePath", Path.Combine(temp.FullName, "cache"));
        try
        {
            var source = Path.Combine(temp.FullName, "讲义【第三章】 [test].pdf");
            var target = Path.Combine(temp.FullName, "讲义重点.md");
            StudioTextTests.CreateDocument(source);
            var input = File.ReadAllBytes(source);
            ReviewItem[] mixed =
            [
                new(5, ReviewKind.Comment, "文字批注", "中英混排 🖋️\r\n# 复习\n+ 考试\n1. 新增\n\n🏳️", new Point()),
                new(1, ReviewKind.Mark, "下划线", "补充 & 备注", new Point(), External: true) { Quote = "計算機組成原理" },
                new(1, ReviewKind.Ink, "荧光笔", "不导出隐藏文字", new Point(), Strokes: 27),
                new(3, ReviewKind.Mark, "高亮", "", new Point()),
                new(3, ReviewKind.Comment, "批注", "![x](https://example.invalid/f.png) <script>x</script> \u202e\n***\n~~~cmd\nwww.example.invalid user@example.invalid", new Point())
            ];
            var selected = new ReviewSelection(mixed, true, true);
            var utf8 = new UTF8Encoding(false, true);
            var text = utf8.GetString(selected.Markdown(source, default));
            TestAssert.True(text.StartsWith("# 讲义重点\n\n", StringComparison.Ordinal) &&
                text.Contains("当前筛选 · 3 页 · 5 条 · 27 笔") && text.Contains("部分重点未能完整读取") &&
                text.IndexOf("## 第 1 页", StringComparison.Ordinal) < text.IndexOf("## 第 3 页", StringComparison.Ordinal) &&
                text.IndexOf("## 第 3 页", StringComparison.Ordinal) < text.IndexOf("## 第 5 页", StringComparison.Ordinal));
            TestAssert.True(text.Contains("計算機組成原理") && text.Contains("补充 &amp; 备注") &&
                text.Contains("中英混排 🖋️") && text.Contains("请查看原文位置"));
            foreach (var unsafePart in new[] { temp.FullName, "不导出隐藏文字", "![", "](https", "https://", "<script", "www.", "@example", "\u202e", "~~~cmd", "***" })
                TestAssert.True(!text.Contains(unsafePart), unsafePart);
            File.WriteAllText(target, "先前的笔记");
            ExportFile.Write(source, target, ".md", () => selected.Markdown(source, default), default);
            TestAssert.Equal(text, File.ReadAllText(target, utf8));
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is { Length: > 0 } folder)
                File.Copy(target, Path.Combine(folder, "review-mixed.md"), true);
            Console.WriteLine("PASS MD UTF-8, page order, notes, bilingual quotes, missing text, partial results, markup and path isolation");

            var vm = StudioReopenTests.Create(new());
            vm.OpenDocument(source);
            vm.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();
            var browser = new EditorViewModel.ReviewBrowser(vm);
            var initial = browser.ReadAsync(default).GetAwaiter().GetResult()!;
            var rows = new ReviewSelection(initial.Items.ToArray(), false, false);
            StudioReviewItemsTests.AddComment(vm, "新的重点");
            bool Export(ReviewSelection selection, string path, CancellationToken ct = default) =>
                vm.ExportNotesAsync(selection, browser, path, ct).GetAwaiter().GetResult();
            TestAssert.True(!Export(rows, target) && text == File.ReadAllText(target));
            var current = browser.ReadAsync(default).GetAwaiter().GetResult()!;
            var comments = new ReviewSelection(current.Items.Where(x => x.Kind == ReviewKind.Comment).ToArray(), true, false);
            TestAssert.True(!Export(new([], true, false), target) && !Export(comments, target, new CancellationToken(true)));
            TestAssert.True(!Export(comments, source) && !Export(comments, target + ".pdf"));
            using (var occupied = File.OpenRead(target)) TestAssert.True(!Export(comments, target));
            TestAssert.Equal(text, File.ReadAllText(target));
            TestAssert.True(Export(comments, target) && File.ReadAllText(target).Contains("新的重点"));
            TestAssert.True(FileContent.Matches(source, input) && vm.HasUnsavedChanges);
            TestAssert.True(vm.Undo() && !browser.Current && vm.Redo());
            TestAssert.True(!Directory.EnumerateFiles(temp.FullName, ".inkboard-*.tmp").Any());
            Console.WriteLine("PASS MD stale snapshot, empty selection, extension, occupied destination and cancellation preserve old files, successful filtered export keeps history");
        }
        finally
        {
            AppContext.SetData("Inkboard.OcrCachePath", old);
            temp.Delete(true);
        }
    }
}
