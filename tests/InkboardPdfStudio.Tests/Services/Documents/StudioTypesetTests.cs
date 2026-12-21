using System.IO;
using System.Windows;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static class StudioTypesetTests
{
    public static void Run()
    {
        var format=PdfTextStyle.Default with { Size=14,Family="Arial" };
        var box=new PdfTextBox("alignment",1,"Left\nRight",30,30,226,130,format);
        var faces=new PdfEditFonts();
        PdfTextLayout Arrange(PdfParagraphStyle style) => PdfTextLayout.Create(box with {Paragraph=style},faces);
        var simple=Arrange(new());
        var middle=Arrange(new(PdfParagraphAlignment.Center));
        var right=Arrange(new(PdfParagraphAlignment.Right));
        var indent=Arrange(new(FirstLineEm:2,Before:6,After:3));
        TestAssert.True(middle.PaintedAreas[0].Left>110 &&
            Math.Abs(2*middle.PaintedAreas[0].Left-right.PaintedAreas[0].Left-simple.PaintedAreas[0].Left)<.05 &&
            Math.Abs(indent.PaintedAreas[0].Left-simple.PaintedAreas[0].Left-28)<.05 &&
            Math.Abs(indent.PaintedAreas[1].Top-simple.PaintedAreas[1].Top-15)<.05);
        var chinese=PdfTextLayout.Create(box with {Width=75, Text="排版对齐检查换行",
            Paragraph=new(PdfParagraphAlignment.Justify)},faces);
        TestAssert.True(chinese.RowCount>=2 && string.Concat(chinese.RowText)=="排版对齐检查换行");
        var rich=box with {Text="Heading\nFirst\nSecond\nEnd",Formatting=[new(14,6,format with {Bold=true})]};
        var numbered=ParagraphActions.List(rich,8,12,"number");
        TestAssert.Equal("Heading\n1. First\n2. Second\nEnd",numbered.Box.Text);
        var bullet=ParagraphActions.List(numbered.Box,numbered.Start,numbered.Length,"bullet");
        TestAssert.Equal("Heading\n• First\n• Second\nEnd",bullet.Box.Text);
        var plain=ParagraphActions.List(bullet.Box,bullet.Start,bullet.Length,"unlist");
        TestAssert.True(plain.Box.Text==rich.Text && plain.Box.Formatting.SequenceEqual(rich.Formatting));
        TestAssert.True(ParagraphActions.List(numbered.Box,14,0,"unlist").Start==11);
        TestAssert.True(!ParagraphActions.CanSplit(box with { Text="a\U0001F331b" },2) &&
            !ParagraphActions.CanSplit(box with { Text="ae\u0301b" },2));
        var (first,second)=ParagraphActions.Split(rich with {SplitAt=14},faces);
        TestAssert.True(first.Text=="Heading\nFirst" && second.Text=="Second\nEnd" &&
            second.StyleAt(0).Bold && second.Bounds.Y>first.Bounds.Bottom);

        var temp=Directory.CreateTempSubdirectory("inkboard-typeset-");
        try
        {
            var path=Path.Combine(temp.FullName,"paragraphs.pdf");
            StudioTextTests.CreateTitleSlide(path);
            var initial=File.ReadAllBytes(path);
            var vm=new EditorViewModel();
            void Wait(){vm.ContentPreview.GetAwaiter().GetResult();vm.ActiveEditLoad.GetAwaiter().GetResult();}
            void Begin(){vm.OpenDocument(path);vm.SelectPage(2);vm.EnterPdfEditing();Wait();}
            void Commit(){TestAssert.True(vm.ApplyEditAsync().GetAwaiter().GetResult(),vm.RecognitionMessage);Wait();}
            Begin();
            vm.BeginAddText("First\nSecond");
            vm.PlaceText(new(382,96));
            void Do(string action)=>TestAssert.True(vm.ArrangeParagraph(action),action+" "+vm.RecognitionMessage);
            Do("Right");Do("before");Do("after");Do("indent");Do("wrap");
            vm.SetDraftSelection(5,0); Do("split");
            TestAssert.True(vm.Undo() && vm.BoxDraft!.SplitAt==0 && vm.Redo() && vm.BoxDraft!.SplitAt==5);
            Commit();
            TestAssert.True(vm.Studio.Boxes.Count==2 && vm.Studio.Boxes.Any(b=>b.Text=="First") &&
                vm.Studio.Boxes.Any(b=>b.Text=="Second") && vm.Undo() && vm.Studio.Boxes.Count==0 &&
                vm.Redo() && vm.Studio.Boxes.Count==2);
            Wait();
            TestAssert.True(File.ReadAllBytes(path).SequenceEqual(initial));
            vm.SaveDocument();
            vm.FinishEditing();
            Begin();
            TestAssert.True(vm.Studio.Boxes.Count==2 && vm.Studio.Boxes.All(b=>
                b.Paragraph==new PdfParagraphStyle(PdfParagraphAlignment.Right,1,3,3,true)), "lost paragraph on reopen");
            var block=vm.EditBlocks.Single(b=>b.TextBox?.Text=="First");
            TestAssert.True(vm.SelectEditBlock(block));
            Do("join");
            TestAssert.True(vm.Undo() && vm.BoxDraft!.Text=="First" && vm.Redo() && vm.BoxDraft!.Text=="First\nSecond");
            Commit();
            TestAssert.True(vm.Studio.Boxes.Count==1 && vm.Undo() && vm.Studio.Boxes.Count==2 && vm.Redo());
            Wait();
            vm.SaveDocument(); vm.FinishEditing();
            Begin();
            TestAssert.True(vm.Studio.Boxes.Single().Text=="First\nSecond");
            var page=vm.ReadTextPageAsync(2).GetAwaiter().GetResult()!;
            var actual=string.Join("",page.Lines.Select(l=>l.Text));
            TestAssert.True(actual.Split("Second").Length==2 && actual.Contains("First") && actual.Contains("Original"),actual);
            TestAssert.True(vm.SelectEditBlock(vm.EditBlocks.Single(b=>b.TextBox?.Text=="First\nSecond")));
            var selected=vm.BoxDraft!;
            vm.UpdateDraft(new string('W',235),selected.Style);
            TestAssert.True(!vm.FitParagraphAsync().GetAwaiter().GetResult() &&
                vm.BoxDraft!.Style.Size==selected.Style.Size,"Automatic fitting silently reduced text below the minimum");
            Console.WriteLine("TYPESET mixed runs, CJK, lists, split/join, two saves, reopen, PDF index, size limit and undo/redo OK");
        }
        finally{temp.Delete(true);}
    }
}
