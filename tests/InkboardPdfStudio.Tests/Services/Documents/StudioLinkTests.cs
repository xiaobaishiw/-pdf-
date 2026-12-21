using System.IO;
using System.Windows;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.ViewModels;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static class StudioLinkTests
{
    internal static void Create(string path)
    {
        StudioContentsTests.MakeContents(path);
        using var original = new MemoryStream(File.ReadAllBytes(path));
        using var pdf = new PdfDocument(new PdfReader(original), new PdfWriter(path));
        PdfDictionary Add(int page, double left, double bottom, double right, double top)
        {
            var owner = pdf.GetPage(page).GetPdfObject();
            var links = owner.GetAsArray(PdfName.Annots);
            if (links == null) owner.Put(PdfName.Annots, links = new());
            var link = new PdfDictionary();
            link.MakeIndirect(pdf);
            link.Put(PdfName.Type, PdfName.Annot);
            link.Put(PdfName.Subtype, PdfName.Link);
            link.Put(PdfName.Rect, new PdfArray(new[]{left, bottom, right, top}));
            link.Put(PdfName.Border, new PdfArray(new float[]{0,0,0}));
            links.Add(link);
            return link;
        }
        PdfArray Destination(int page, bool fit = false)
        {
            var dest = new PdfArray();
            dest.Add(pdf.GetPage(page).GetPdfObject());
            dest.Add(fit ? PdfName.Fit : PdfName.XYZ);
            if (!fit)
            {
                dest.Add(new PdfNumber(150));
                dest.Add(new PdfNumber(340));
                dest.Add(PdfNull.PDF_NULL);
            }
            return dest;
        }
        PdfDictionary Action(PdfDictionary link, PdfName kind, PdfObject destination)
        {
            var action = new PdfDictionary();
            action.Put(PdfName.S, kind);
            action.Put(PdfName.D, destination);
            link.Put(PdfName.A, action);
            return action;
        }

        // Lesson 1, fifth line is both text and a link. Its visible underline
        // deliberately covers selectable words, so click and drag must coexist.
        new PdfCanvas(pdf.GetPage(1)).SetStrokeColorRgb(.1f,.35f,.7f).SetLineWidth(.7f)
            .MoveTo(40, 494).LineTo(315, 494).Stroke();
        Action(Add(1, 39, 492, 320, 513), PdfName.GoTo, new PdfString("lesson-11"));
        Add(1, 39, 226, 320, 247).Put(PdfName.Dest, Destination(1));
        Add(11, 36, 380, 321, 404).Put(PdfName.Dest, Destination(6));
        Add(6, 146, 330, 192, 431).Put(PdfName.Dest, new PdfName("entry13"));
        Add(13, 20, 310, 290, 361).Put(PdfName.Dest, Destination(1, fit: true));

        // Each following entry is inert even though most contain a valid page reference.
        foreach (var kind in new[] { PdfName.URI, PdfName.GoToR, PdfName.Launch, PdfName.JavaScript })
            Action(Add(2,20,14,100,57), kind, Destination(4));
        var chained = Action(Add(2,22,15,120,60), PdfName.GoTo, Destination(4));
        chained.Put(PdfName.Next, new PdfDictionary());
        var extra = Add(2,22,15,120,60);
        extra.Put(PdfName.AA, new PdfDictionary());
        extra.Put(PdfName.Dest, Destination(3));
        var mixed = Add(2,22,15,120,60);
        mixed.Put(PdfName.Dest, Destination(5));
        Action(mixed, PdfName.URI, Destination(4));
        foreach (var flag in new[]{1,2,32})
        {
            var hidden = Add(2,22,15,120,60);
            hidden.Put(PdfName.F, new PdfNumber(flag));
            hidden.Put(PdfName.Dest, Destination(4));
        }
        Add(2,0,0,0,0).Put(PdfName.Dest, Destination(3));
        Add(2,-300,-200,-10,-9).Put(PdfName.Dest, Destination(3));
        Add(2,10,10,89,99).Put(PdfName.Dest,new PdfString("missing"));
        var invalid = Destination(7, true);
        invalid.Add(new PdfNumber(16));
        Add(2,20,14,100,57).Put(PdfName.Dest, invalid);
        Add(3,15,10,90,200).Put(PdfName.Dest,Destination(1,true));
        Add(3,65,110,180,300).Put(PdfName.Dest,Destination(4,true));
        var lines = Add(5, 32, 110, 280, 212);
        lines.Put(PdfName.Dest, Destination(3, true));
        lines.Put(PdfName.QuadPoints, new PdfArray(new double[]
        {
            40, 210, 250, 210, 40, 192, 250, 192,
            50, 130, 184, 152, 181, 136, 47, 114
        }));
        var line = Add(5, 30, 90, 225, 108);
        line.Put(PdfName.Dest, Destination(3, true));
        line.Put(PdfName.QuadPoints, new PdfArray(new double[]{44,100,82,100,75,100,61,100}));
        // A sheet without text must also support local jumps without OCR.
        pdf.GetPage(14).GetPdfObject().Remove(PdfName.Contents);
        new PdfCanvas(pdf.GetPage(14)).Rectangle(50, 550, 160, 44).Stroke();
        Add(14, 50, 550, 210, 594).Put(PdfName.Dest, Destination(7, true));
    }

    public static void Run()
    {
        var temp = Directory.CreateTempSubdirectory("inkboard-links-");
        try
        {
            var path = Path.Combine(temp.FullName, "links.pdf");
            Create(path);
            var data = File.ReadAllBytes(path);
            var doc = new PdfDocumentService().LoadDocument(path).EngineDocument!;
            TestAssert.True(doc.PageLayouts[1].Links.Length == 0, "Unsafe or invalid target");
            TestAssert.True(doc.PageLayouts.Sum(x=>x.Links.Length) == 9);
            var engine = new StudioAreaSelectionTests.CountingOcr();
            var editor = StudioReopenTests.Create(engine);
            using var tab = new DocumentTabViewModel(Guid.NewGuid(), editor);
            editor.OpenDocument(path);
            editor.SelectTool(EditorToolKind.Select);
            void Check(int page, double x, double y, int target, Point? fraction = null)
            {
                var space = doc.PageLayouts[page-1].Coordinates;
                foreach (var view in new[] { space.Size, new Size(space.Size.Width*2.4, space.Size.Height*2.4) })
                {
                    var at = space.ToView(space.FromPdf(x, y), view);
                    var hit = editor.LinkAt(page, at, view);
                    TestAssert.True((hit?.Target.Page ?? 0) == target, $"Page {page} -> {hit?.Target.Page}, expected {target}");
                    if (fraction != null)
                        TestAssert.True((fraction.Value-hit!.Target.Fraction!.Value).Length < .001);
                }
            }
            Check(1,89,503,11,new Point(40d/600,365d/800));
            Check(2,44,35,0);
            Check(3,71,156,0);
            Check(3,110,180,4);
            Check(5,70,205,3);
            Check(5,70,170,0);
            Check(5,75,128,3);
            Check(5,166,120,0);
            Check(5,76,104,0);
            Check(11,44,400,6,new Point(340d/800,150d/600));
            Check(6,164,345,13,new Point(.2,.5));
            Check(13,110,315,1);
            Check(14,110,565,7);
            Check(1,89,489,0);
            Check(1,47,235,1,new Point(.25,.575));
            editor.SelectTool(EditorToolKind.Pen);
            Check(1,89,503,0);
            TestAssert.True(engine.Calls == 0 && !editor.HasUnsavedChanges);
            TestAssert.True(data.SequenceEqual(File.ReadAllBytes(path)));
            Console.WriteLine("PASS LINKS direct, named, GoTo, XYZ, Fit, crop, rotation, scale, overlap, invalid and external skips");
            var changed = Path.Combine(temp.FullName, "working.pdf");
            File.Copy(path, changed);
            editor.OpenDocument(changed);
            editor.EnsureCurrentPagePreviewLoadedAsync().GetAwaiter().GetResult();
            editor.ActiveOcrCache.GetAwaiter().GetResult();
            StudioReviewItemsTests.AddInk(editor);
            TestAssert.True(editor.Undo() && editor.Redo());
            editor.SaveDocument();
            TestAssert.True(!editor.HasUnsavedChanges);
            editor.OpenDocument(changed);
            editor.SelectTool(EditorToolKind.Select);
            TestAssert.Equal(1, editor.CurrentPageInkStrokes.Count);
            Check(1,89,503,11,new Point(40d/600,365d/800));
            Check(5,75,128,3);
            new PageOperationService().MovePage(changed,11,4);
            editor.OpenDocument(changed);
            editor.SelectTool(EditorToolKind.Select);
            doc = new PdfDocumentService().LoadDocument(changed).EngineDocument!;
            Check(1,89,503,4,new Point(40d/600,365d/800));
            Check(4,44,400,7,new Point(340d/800,150d/600));
            Check(7,164,345,13,new Point(.2,.5));
            Check(2,44,35,0);
            TestAssert.Equal(1, editor.CurrentPageInkStrokes.Count);
            TestAssert.True(engine.Calls == 0 && !editor.HasUnsavedChanges && data.SequenceEqual(File.ReadAllBytes(path)));
            Console.WriteLine("PASS LINKS ink undo, redo, save, reopen, move sheet 11 to 4, rebound named and direct page references");
        }
        finally { temp.Delete(true); }
    }
}
