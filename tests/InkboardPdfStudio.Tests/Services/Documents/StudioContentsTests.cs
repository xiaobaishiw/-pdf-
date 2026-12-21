using System.IO;
using System.Windows;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.ViewModels;
using iText.IO.Font;
using iText.IO.Font.Constants;
using iText.Kernel.Font;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static class StudioContentsTests
{
    internal static void MakeContents(string path, bool cycle = false)
    {
        using var pdf = new PdfDocument(new PdfWriter(path));
        var font = PdfFontFactory.CreateFont(StandardFonts.HELVETICA);
        for (var i = 1; i <= 14; i++)
        {
            var page = pdf.AddNewPage(new iText.Kernel.Geom.PageSize(600, 800));
            var canvas = new PdfCanvas(page);
            canvas.BeginText().SetFontAndSize(font, 9).MoveText(40, 773).ShowText("COURSE NOTES").EndText();
            canvas.BeginText().SetFontAndSize(font, 24).MoveText(40, 724).ShowText($"Lesson {i}   /   Data flow").EndText();
            for (var j = 0; j < 15; j++)
                canvas.BeginText().SetFontAndSize(font, 13).MoveText(40, 650 - j * 38)
                    .ShowText($"{i}.{j+1}      Instruction cycle and memory access").EndText();
            if (i == 6) page.SetRotation(90);
            if (i == 13) page.SetCropBox(new(10, 20, 550, 740));
        }
        PdfDictionary Node(string title)
        {
            var node = new PdfDictionary();
            node.MakeIndirect(pdf);
            node.Put(PdfName.Title, new PdfString(title, PdfEncodings.UNICODE_BIG));
            return node;
        }

        void Children(PdfDictionary parent, params PdfDictionary[] items)
        {
            parent.Put(PdfName.First, items[0]);
            parent.Put(PdfName.Last, items[^1]);
            parent.Put(PdfName.Count, new PdfNumber(items.Length));
            for (var i = 0; i < items.Length; i++)
            {
                items[i].Put(PdfName.Parent, parent);
                if (i > 0) items[i].Put(PdfName.Prev, items[i-1]);
                if (i < items.Length - 1) items[i].Put(PdfName.Next, items[i+1]);
            }
        }

        PdfArray Destination(int number, double x, double y)
        {
            var target = new PdfArray();
            target.Add(pdf.GetPage(number).GetPdfObject());
            target.Add(PdfName.XYZ);
            target.Add(new PdfNumber(x));
            target.Add(new PdfNumber(y));
            target.Add(PdfNull.PDF_NULL);
            return target;
        }

        var toc = Node("课程目录");
        toc.Put(PdfName.Type, PdfName.Outlines);
        pdf.GetCatalog().GetPdfObject().Put(PdfName.Outlines, toc);
        var overview = Node("01  指令周期");
        overview.Put(PdfName.Dest, Destination(1, 32, 750));
        var rotate = Node("数据通路与控制信号");
        rotate.Put(PdfName.Dest, Destination(6, 150, 340));
        var named = Node("存储层次与缓存");
        var go = new PdfDictionary();
        go.Put(PdfName.S, PdfName.GoTo);
        go.Put(PdfName.D, new PdfString("lesson-11"));
        named.Put(PdfName.A, go);
        pdf.AddNamedDestination("lesson-11", Destination(11, 40, 435));
        Children(overview, rotate, named);
        var third = Node("02  虚拟地址映射");
        var wrapped = new PdfDictionary();
        wrapped.Put(PdfName.D, Destination(13, 120, 390));
        var legacy = new PdfDictionary();
        legacy.Put(new PdfName("entry13"), wrapped);
        pdf.GetCatalog().GetPdfObject().Put(PdfName.Dests, legacy);
        third.Put(PdfName.Dest, new PdfName("entry13"));
        var external = Node("Outside document");
        var action = new PdfDictionary();
        action.Put(PdfName.S, PdfName.URI);
        action.Put(PdfName.URI, new PdfString("https://example.invalid/"));
        external.Put(PdfName.A, action);
        var broken = Node("Missing destination");
        broken.Put(PdfName.Dest, new PdfString("absent"));
        var appendix = Node("附录");
        appendix.Put(PdfName.Dest, Destination(14, 22, 775));
        Children(toc, overview, third, external, broken, appendix);
        if (cycle) appendix.Put(PdfName.Next, overview);
    }

    public static void Run()
    {
        var temp = Directory.CreateTempSubdirectory("inkboard-contents-");
        try
        {
            var path = Path.Combine(temp.FullName, "contents.pdf");
            MakeContents(path, cycle: true);
            var before = File.ReadAllBytes(path);
            var document = new PdfDocumentService().LoadDocument(path).EngineDocument!;
            using var cancel = new CancellationTokenSource();
            cancel.Cancel();
            try
            {
                DocumentContents.Read(document, cancel.Token);
                throw new Exception("Cancelled request continued");
            }
            catch (OperationCanceledException) { }
            var result = DocumentContents.Read(document, default);
            TestAssert.True(result.Limited && result.Skipped == 2, $"limited={result.Limited}, skipped={result.Skipped}");
            var rows = result.Entries;
            TestAssert.True(rows.Select(e => e.PageNumber).SequenceEqual([1, 6, 11, 13, 14]));
            TestAssert.True(rows[2].Depth == 1 && rows[2].Title == "存储层次与缓存");
            TestAssert.True((rows[1].Fraction!.Value - new Point(340.0/800, 150.0/600)).Length < .001);
            TestAssert.True((rows[3].Fraction!.Value - new Point(.2, .5)).Length < .001);
            TestAssert.True(before.SequenceEqual(File.ReadAllBytes(path)));
            var engine = new StudioAreaSelectionTests.CountingOcr();
            var editor = StudioReopenTests.Create(engine);
            editor.OpenDocument(path);
            var preview = editor.ReadPagePreviewAsync(2, default).GetAwaiter().GetResult();
            TestAssert.True(preview!.Title.Contains("Lesson 2"), preview.Title);
            var rotated = editor.ReadPagePreviewAsync(6, default).GetAwaiter().GetResult();
            TestAssert.True(rotated!.Title.Contains("Lesson 6"), rotated.Title);
            var simple = Path.Combine(temp.FullName, "scan.pdf");
            StudioTextTests.CreateDocument(simple);
            editor.OpenDocument(simple);
            var empty = editor.ReadContentsAsync(default).GetAwaiter().GetResult()!;
            TestAssert.True(empty.Entries.Count == 0 && !empty.Limited);
            TestAssert.True(editor.ReadPagePreviewAsync(2, default).GetAwaiter().GetResult()!.PageNumber == 2);
            TestAssert.True(engine.Calls == 0 && !editor.HasUnsavedChanges);
            Console.WriteLine("CONTENTS local and named destinations, nesting, rotation, crop, cycles, external skip, title fallback passed");
        }
        finally { temp.Delete(true); }
    }
}
