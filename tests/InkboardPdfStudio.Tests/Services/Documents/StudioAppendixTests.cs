using System.IO;
using System.Windows;
using InkboardPdfStudio.Services.Documents;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas.Parser;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static class StudioAppendixTests
{
    public static void Run()
    {
        var paragraph = string.Join('\n', Enumerable.Range(1, 75).Select(i =>
            $"ITEM{i:D3}  計算機組成與結構  复习例题中的取址过程。Compare the address and the instruction. END{i:D3}"));
        var selection = new ReviewSelection(
        [
            new(4, ReviewKind.Comment, "文字批注", paragraph, new Point()),
            new(4, ReviewKind.Comment, "文字批注", new string('A', 221), new Point()),
            new(25, ReviewKind.Mark, "高亮", "缺字 \U0010ffff 校验", new Point()),
            new(25, ReviewKind.Ink, "手写笔迹", "", new Point(), Strokes: 13)
        ], true, true);
        using var output = new MemoryStream();
        using (var pdf = new PdfDocument(new PdfWriter(output)))
        {
            TestAssert.True(ReviewAppendix.Append(pdf, selection, default));
        }
        var bytes = output.ToArray();
        using var copy = new PdfDocument(new PdfReader(new MemoryStream(bytes)));
        var count = copy.GetNumberOfPages();
        TestAssert.True(count is >= 3 and <= 10);
        var text = string.Join('\n', Enumerable.Range(1, count)
            .Select(n => PdfTextExtractor.GetTextFromPage(copy.GetPage(n))));
        foreach (var i in Enumerable.Range(1, 75))
            foreach (var id in new[] { $"ITEM{i:D3}", $"END{i:D3}" })
                TestAssert.True(text.Split(id).Length == 2, $"Lost or duplicated {id}");
        TestAssert.True(text.Contains("[U+10FFFF]") && text.Contains("缺字") && text.Contains("部分内容") &&
            text.Contains("13 笔") && text.Contains("续"));
        if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is { Length: > 0 } folder)
            File.WriteAllBytes(Path.Combine(folder, "handout-appendix-long.pdf"), bytes);
        Console.WriteLine($"PASS HANDOUT long CJK notes and English wrap, 75 pairs preserved across {count} pages, unavailable glyph indicated.");
    }
}
