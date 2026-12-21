using System.IO;
using System.Windows;
using iText.IO.Font.Constants;
using iText.Kernel.Font;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.ViewModels;
using PageSize = iText.Kernel.Geom.PageSize;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static class StudioObjectTests
{
    internal static void Make(string path)
    {
        using var pdf=new PdfDocument(new PdfWriter(path));
        var page=pdf.AddNewPage(new PageSize(760,514));
        var canvas=new PdfCanvas(page);
        var font=PdfFontFactory.CreateFont(StandardFonts.HELVETICA);
        canvas.BeginText().SetFontAndSize(font,18).MoveText(55,462).ShowText("Original A").EndText();
        canvas.BeginText().SetFontAndSize(font,18).MoveText(410,454).ShowText("Original B").EndText();
        canvas.MoveTo(10,406).LineTo(741,406).Stroke();
        pdf.AddNewPage(new PageSize(760,514));
    }

    internal static async Task CreateThree(EditorViewModel vm)
    {
        foreach(var (text,where) in new[]{("Alpha",new Point(54,155)),("Bravo",new Point(92,255)),("Charlie",new Point(69,391))})
        {
            vm.BeginAddText(text);vm.PlaceText(where);
            TestAssert.True(await vm.ApplyEditAsync(),vm.RecognitionMessage);
            await vm.ContentPreview;await vm.ActiveEditLoad;
        }
    }

    private static void CheckAlignmentGuides()
    {
        var page = new Rect(0, 0, 792, 612);
        var box = new PdfEditBlock("a", 1, new Rect(594, 433, 31, 22), PdfBlockKind.Text, null);
        var second = box with { Id = "b", Bounds = new Rect(602, 474, 18, 13) };
        var delta = new Vector(-102, -379);
        var line = new Rect(490.31, 186, 26, 4);
        var atom = new TextAtom("-", TextQuad.FromRect(line), TextOrigin.Recognized, .63);
        PdfEditBlock Recognition(params TextAtom[] atoms) => new("ocr", 1, line, PdfBlockKind.Recognized, null)
        {
            SourceLines = [new TextLine(atoms)]
        };
        ObjectSnap Move(PdfEditBlock candidate, bool multi = false, double radius = 4) =>
            ObjectArrangement.Snap(multi ? [box, second] : [box], [box, second, candidate], page, delta, radius);

        // A dashed rule mistaken for a letter must not pull a text frame away
        // from its intended position, even when a group is being moved.
        foreach (var multi in new[] { false, true })
        {
            TestAssert.True(Move(Recognition(atom), multi) == new ObjectSnap(delta),
                "An uncertain OCR mark attracted a moving object.");
            var certain = atom with { Value = "T", Confidence = .99 };
            TestAssert.True(Move(Recognition(certain, atom), multi) == new ObjectSnap(delta));
            TestAssert.True(Move(Recognition(), multi) == new ObjectSnap(delta));
            TestAssert.True(Move(Recognition(certain) with { ReadOnlyReason = "protected" }, multi) == new ObjectSnap(delta));
            TestAssert.True(Move(Recognition(certain), multi, 0) == new ObjectSnap(delta));
            foreach (var target in new[]
            {
                Recognition(certain),
                Recognition(certain, atom with { Value = " " }),
                Recognition(atom with { Value = "T", Corrected = true }),
                box with { Id = "native", Bounds = line }
            })
            {
                var snapped = Move(target, multi);
                TestAssert.True(snapped.X == line.Left && snapped.Y == null &&
                    Math.Abs(box.Bounds.Left + snapped.Offset.X - line.Left) < .001 &&
                    snapped.Offset.Y == delta.Y, "A trusted alignment guide was lost.");
            }
        }
    }

    public static void Run()
    {
        CheckAlignmentGuides();
        var temp=Directory.CreateTempSubdirectory("inkboard-objects-");
        try
        {
            var path=Path.Combine(temp.FullName,"objects.pdf");
            Make(path);
            var original=File.ReadAllBytes(path);
            var vm=new EditorViewModel();
            void Wait(){vm.ContentPreview.GetAwaiter().GetResult();vm.ActiveEditLoad.GetAwaiter().GetResult();}
            void Begin(){vm.OpenDocument(path);vm.SelectTool(EditorToolKind.Select);vm.EnterPdfEditing();Wait();}
            void Do(string command,Vector delta=default)
            {
                TestAssert.True(vm.ArrangeObjectsAsync(command,delta).GetAwaiter().GetResult(),command+" "+vm.RecognitionMessage);
                Wait();
            }
            void Select(params string[] names)=>vm.PickObjects(vm.EditBlocks.Where(b=>names.Contains(b.TextBox?.Text)));
            Begin();
            CreateThree(vm).GetAwaiter().GetResult();
            TestAssert.True(vm.ToggleObjects());
            Select("Alpha","Bravo","Charlie");
            TestAssert.True(vm.Picked.Count==3);
            var before=vm.Studio.Boxes.ToArray();
            Do("left");
            TestAssert.True(vm.Studio.Boxes.All(b=>b.X==54));
            TestAssert.True(vm.Undo() && vm.Studio.Boxes.SequenceEqual(before) && vm.Redo());
            Wait();Select("Alpha","Bravo","Charlie");
            Do("distributeY");
            var sorted=vm.Studio.Boxes.OrderBy(b=>b.Y).ToArray();
            TestAssert.True(Math.Abs(sorted[2].Y-2*sorted[1].Y+sorted[0].Y)<.01);
            Do("move",new(30,10));
            var moved=vm.Studio;
            TestAssert.True(vm.Picked.Count==3 && vm.Studio.Boxes.All(b=>b.X==84));
            TestAssert.True(!vm.ArrangeObjectsAsync("move",new(-90,0)).GetAwaiter().GetResult() && vm.Studio==moved);
            TestAssert.True(!vm.ArrangeObjectsAsync("top").GetAwaiter().GetResult() && vm.Studio==moved,
                "Alignment placed one label on another");
            Do("group");
            Do("lock");
            TestAssert.True(!vm.CanEditObjects && !vm.ArrangeObjectsAsync("delete").GetAwaiter().GetResult());
            TestAssert.True(vm.Studio.Boxes.All(b=>b.Locked && b.GroupId==vm.Studio.Boxes[0].GroupId && b.GroupId!=null));
            TestAssert.True(File.ReadAllBytes(path).SequenceEqual(original));
            vm.SaveDocument();vm.FinishEditing();Begin();
            TestAssert.True(!vm.SelectEditBlock(vm.EditBlocks.Single(b=>b.TextBox?.Text=="Bravo")));
            vm.ToggleObjects();Select("Bravo");
            TestAssert.True(vm.Picked.Count==3 && !vm.CanEditObjects);
            Do("lock");Do("ungroup");Select("Alpha");
            TestAssert.True(vm.Picked.Count==1 && vm.CopyObjects());
            Do("duplicate");
            TestAssert.True(vm.Studio.Boxes.Count(b=>b.Text=="Alpha")==2 && vm.Picked.Count==1);
            Do("delete");
            TestAssert.True(vm.Studio.Boxes.Count==3 && vm.Undo() && vm.Studio.Boxes.Count==4 && vm.Redo());
            Wait();Select("Original A","Original B");
            TestAssert.True(vm.Picked.Count==2);
            Do("move",new(22,13));
            TestAssert.True(vm.Undo() && vm.Studio.Boxes.Count==3 && vm.Redo() && vm.Studio.Boxes.Count==5);
            Wait();
            vm.SelectPage(2);Wait();
            TestAssert.True(vm.Picked.Count==0);
            if(!vm.ObjectMode)vm.ToggleObjects();
            Do("paste");
            TestAssert.True(vm.Studio.Boxes.Count(b=>b.PageNumber==2)==1);
            vm.SaveDocument();vm.FinishEditing();Begin();
            TestAssert.True(vm.Studio.Boxes.Count==6 && vm.Studio.Boxes.All(b=>!b.Locked && b.GroupId==null));
            var text=string.Join("",vm.ReadTextPageAsync(1).GetAwaiter().GetResult()!.Lines.Select(l=>l.Text));
            foreach(var word in new[]{"Original A","Original B","Alpha","Bravo","Charlie"})
                TestAssert.True(text.Split(word).Length==2,text);
            Console.WriteLine("OBJECT selection, distribution, group+lock, undo+redo, overlap/bounds rejection, cross-page paste and native round trip OK");
        }
        finally{temp.Delete(true);}
    }
}
