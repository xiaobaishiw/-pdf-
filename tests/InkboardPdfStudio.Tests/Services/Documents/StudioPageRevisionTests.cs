using System.IO;
using System.Windows;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.Services.Ocr;
using InkboardPdfStudio.ViewModels;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;
using PdfRect = iText.Kernel.Geom.Rectangle;

namespace InkboardPdfStudio.Tests.Services.Documents;

internal static class StudioPageRevisionTests
{
    public static void Run()
    {
        var temp = Directory.CreateTempSubdirectory("inkboard-page-history-");
        var prior = AppContext.GetData("Inkboard.VersionsPath");
        var cache = AppContext.GetData("Inkboard.OcrCachePath");
        try
        {
            AppContext.SetData("Inkboard.VersionsPath", Path.Combine(temp.FullName, "vault"));
            AppContext.SetData("Inkboard.OcrCachePath", Path.Combine(temp.FullName, "recognition"));
            Failures(Path.Combine(temp.FullName,"failures.pdf"));
            Revisions(Path.Combine(temp.FullName, "pages.pdf"));
            Rotated(Path.Combine(temp.FullName,"rotated.pdf"));
            InSession(Path.Combine(temp.FullName,"session.pdf"));
        }
        finally
        {
            AppContext.SetData("Inkboard.VersionsPath", prior);
            AppContext.SetData("Inkboard.OcrCachePath", cache);
            temp.Delete(true);
        }
    }

    private static void InSession(string path)
    {
        for (var count=2;count<=18;count++)
        for (var source=1;source<=count;source++)
        for (var gap=0;gap<=count;gap++)
        {
            var list=Enumerable.Range(1,count).ToList();
            list.Insert(gap,-1);
            list.Remove(source);
            TestAssert.Equal(list.IndexOf(-1)+1,InkboardPdfStudio.Views.Controls.PageManagerOverlay.DropPage(source,gap,count));
        }
        StudioTextTests.CreateDocument(path);
        var ocr = new StudioAreaSelectionTests.CountingOcr();
        var vm = StudioReopenTests.Create(ocr);
        vm.OpenDocument(path);
        vm.ActiveOcrCache.GetAwaiter().GetResult();
        vm.StartRecognition([1]);
        vm.ActiveRecognition.GetAwaiter().GetResult();
        vm.CopiedPageNumber=2;
        vm.CopyPageTransactionalAsync(1,1).GetAwaiter().GetResult();
        TestAssert.True(vm.TotalPages==3 && vm.CopiedPageNumber==3 && vm.RememberedPageCount==2 && vm.CanUndo);
        vm.MovePageTransactionalAsync(3,1).GetAwaiter().GetResult();
        TestAssert.True(vm.CopiedPageNumber==1);
        vm.DeletePageTransactionalAsync(1).GetAwaiter().GetResult();
        TestAssert.True(vm.CopiedPageNumber==0 && vm.TotalPages==2 && vm.HasPageRecognition(1));
        TestAssert.True(!vm.HasLocalVersions && !vm.HasStoredOcr && vm.CanUndo);
        var after=File.ReadAllBytes(path);
        void Check(bool undo,int count,int[] ocrPages)
        {
            TestAssert.True(undo?vm.Undo():vm.Redo(),"navigation missing");
            TestAssert.True(vm.ActiveVersionSwitch.GetAwaiter().GetResult(),vm.RecognitionMessage);
            TestAssert.True(vm.TotalPages==count && vm.Thumbnails.Count==count);
            TestAssert.True(Enumerable.Range(1,count).Where(vm.HasPageRecognition).SequenceEqual(ocrPages));
            TestAssert.True(!vm.HasStoredOcr && !vm.HasLocalVersions && ocr.Calls==1);
        }
        Check(true,3,[2,3]);
        Check(true,3,[1,2]);
        Check(true,2,[1]);
        TestAssert.True(!vm.CanUndo && vm.HasUnsavedChanges);
        Check(false,3,[1,2]);
        Check(false,3,[2,3]);
        Check(false,2,[1,2]);
        TestAssert.True(!vm.HasUnsavedChanges && !vm.CanRedo && after.SequenceEqual(File.ReadAllBytes(path)));
        Check(true,3,[2,3]);
        vm.SaveDocument();
        TestAssert.True(!vm.HasUnsavedChanges && !after.SequenceEqual(File.ReadAllBytes(path)));
        Check(true,2,[1,2]);
        Check(false,3,[2,3]);
        vm.OpenDocument(path);
        vm.ActiveOcrCache.GetAwaiter().GetResult();
        TestAssert.True(!vm.CanUndo && !vm.HasLocalVersions && !vm.HasStoredOcr && vm.RememberedPageCount==0);
        vm.InsertBlankPageTransactionalAsync(1,600,800).GetAwaiter().GetResult();
        var reference=File.ReadAllBytes(path);
        File.AppendAllText(path,"\\n%changed");
        TestAssert.True(vm.Undo() && !vm.ActiveVersionSwitch.GetAwaiter().GetResult() && vm.TotalPages==4);
        TestAssert.True(File.ReadAllBytes(path).Length>reference.Length);
        Console.WriteLine("PAGE in-memory undo/redo through copy, move and delete, OCR, explicit restore save, close, conflict and all drop positions for 2..18 pages passed");
    }

    private static void Failures(string path)
    {
        StudioObjectTests.Make(path);
        var original = File.ReadAllBytes(path);
        var originalTmp = path + ".tmp";
        File.WriteAllText(originalTmp,"unrelated");
        var revision = new PdfFileRevision(original);
        var request = new PdfPageChange(2,-1,n=>n==2?-1:1);
        var content = new HandwritingDocumentState(path, []);
        var operations = new PageOperationService();
        var trials = 0;
        void Try(Action<string> act, byte[] expected)
        {
            bool attempted = false;
            bool stopped = false;
            try
            {
                PdfHandwritingPersistenceService.ChangePages(path, revision, request, working =>
                {
                    TestAssert.True(!string.Equals(path,working,StringComparison.OrdinalIgnoreCase));
                    attempted = true;
                    act(working);
                }, content);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException)
            {
                stopped = true;
            }
            TestAssert.True(attempted && stopped && File.ReadAllBytes(path).SequenceEqual(expected), "rollback " + trials);
            TestAssert.True(File.ReadAllText(originalTmp) == "unrelated", "collision with existing .tmp");
            TestAssert.True(!Directory.GetFiles(Path.GetDirectoryName(path)!, ".inkboard-*.tmp*").Any());
            trials++;
        }
        Try(stage =>
        {
            operations.DeletePage(stage,2);
            throw new IOException("interrupted after changed page tree");
        }, original);
        Try(_ => { },original);
        Try(stage => operations.DeletePage(stage,1),original); // Same count, wrong page.
        var elsewhere = original.Concat("\n% new external revision\n"u8.ToArray()).ToArray();
        Try(stage =>
        {
            operations.DeletePage(stage,2);
            File.WriteAllBytes(path,elsewhere);
        }, elsewhere);
        TestAssert.True(revision.Current.Bytes!.SequenceEqual(original));
        Console.WriteLine("PAGE atomic interruption, wrong count, same-count wrong page, second writer and .tmp collision guarded");
    }

    internal static void WithNotes(string path)
    {
        StudioObjectTests.Make(path);
        var strokes = new StrokeCollection
        {
            new Stroke(new StylusPointCollection
            {
                new StylusPoint(370,208,.4f), new StylusPoint(380,220,.9f), new StylusPoint(409,215,.6f)
            }) { DrawingAttributes = new DrawingAttributes { Color=Colors.DarkGreen, Width=4, Height=4 } }
        };
        var id = Guid.NewGuid().ToString("N");
        var state = new HandwritingDocumentState(path, [InkSnapshotCache.Capture(strokes,1,760,514)],
            [new(1,450,170,"only on this page", Id:Guid.NewGuid().ToString("N"))],
            [new(1,242,282,78,28,Colors.Navy)],
            [new(1,498,310,90,97,id)], null,
            new PdfStudioState([new(Guid.NewGuid().ToString("N"),1,PdfTextMarkKind.Highlight,Colors.Yellow,
                [55,478,143,478,55,458,143,458])],[]))
        {
            PictureAssets = new Dictionary<string,BitmapSource> { [id]=StudioTextTests.SpeedCard() }
        };
        new PdfHandwritingPersistenceService().SaveEditableState(path,state);
    }

    private static void Revisions(string path)
    {
        WithNotes(path);
        var startState = new PdfHandwritingPersistenceService().LoadEditableState(path);
        var change = new PdfPageChange(2,1,n=>n==1?1:3,1);
        var mapped = change.MoveAnnotations(startState);
        var originalId = startState.Images!.Single().ImageId;
        var copiedId = mapped.Images!.Single(i=>i.PageNumber==2).ImageId;
        var letter = new TextAtom("文",TextQuad.FromRect(new Rect(.1,.2,.5,.6)),TextOrigin.InsertedImage,
            .99,ObjectId:originalId) { Corrected=true };
        var recognition = new RecognizedPage(new PageCoordinates(0,0,760,514,0),[],
            [new RecognizedImage(originalId,[new TextLine([letter])])],true,-1);
        var remapped = change.MoveRecognition(new(-1,new Dictionary<int,RecognizedPage> { [1]=recognition }));
        TestAssert.True(originalId != copiedId && remapped.Pages[1].Inserted.Single().LocalLines[0].Atoms[0]==letter);
        var clone = remapped.Pages[2].Inserted.Single();
        TestAssert.True(clone.Id==copiedId && clone.LocalLines[0].Atoms.Single()==(letter with { ObjectId=copiedId }));
        var vm = new EditorViewModel();
        void Wait()
        {
            vm.ActiveVersions.GetAwaiter().GetResult();
            vm.ActiveOcrCache.GetAwaiter().GetResult();
            vm.ContentPreview.GetAwaiter().GetResult();
            vm.ActiveEditLoad.GetAwaiter().GetResult();
        }
        void Open()
        {
            vm.OpenDocument(path); Wait();
            vm.SelectTool(EditorToolKind.Select);
        }
        void Step(bool undo, int pages)
        {
            TestAssert.True(undo ? vm.CanUndo && vm.Undo() : vm.CanRedo && vm.Redo(), "page history not available");
            TestAssert.True(vm.ActiveVersionSwitch.GetAwaiter().GetResult(), vm.RecognitionMessage);
            Wait();
            TestAssert.True(vm.TotalPages == pages && vm.Thumbnails.Count == pages);
        }
        void Check(int page, int dx=0, int dy=0, int count=1)
        {
            vm.SelectPage(page);
            TestAssert.True(vm.CurrentPageInkStrokes.Count == 1 && vm.CurrentPageCommentAnnotations.Count == 1 &&
                vm.CurrentPageShapeAnnotations.Count == 1 && vm.CurrentPageImageAnnotations.Count == 1, "missing notes");
            var p = vm.CurrentPageInkStrokes.Single().StylusPoints[0];
            TestAssert.True(Math.Abs(p.X-370-dx)<.12 && Math.Abs(p.Y-208-dy)<.12, $"ISF {p.X} {p.Y} vs {dx},{dy}");
            var state = vm.CaptureCurrentHandwritingDocumentState();
            var ink = state.Pages.Single(i=>i.PageNumber==page);
            var stroke = ink.Strokes.Single();
            TestAssert.True(stroke.PageNumber==page && Math.Abs(stroke.Points[0].X-370-dx)<.12);
            TestAssert.True(Math.Abs(state.Comments!.Single(i=>i.PageNumber==page).X-450-dx)<.03);
            TestAssert.True(Math.Abs(state.Shapes!.Single(i=>i.PageNumber==page).Y-282-dy)<.03);
            TestAssert.True(Math.Abs(state.Images!.Single(i=>i.PageNumber==page).X-498-dx)<.03);
            TestAssert.True(vm.Studio.Marks.Count==count && vm.Studio.Marks.Count(m=>m.PageNumber==page)==1);
            TestAssert.True(vm.Studio.Boxes.Count == 3*count && vm.Studio.Boxes.Any(b=>b.PageNumber==page &&
                Math.Abs(b.X-54-dx)<.01 && Math.Abs(b.Y-155-dy)<.01),"missing shifted box");
        }
        Open();
        vm.EnterPdfEditing(); Wait();
        StudioObjectTests.CreateThree(vm).GetAwaiter().GetResult();
        vm.SaveDocument(); vm.FinishEditing();
        Open(); Check(1);
        TestAssert.True(vm.SetRememberOcrAsync(true).GetAwaiter().GetResult());
        TestAssert.True(vm.SetLocalVersionsAsync(true).GetAwaiter().GetResult());
        vm.InsertBlankPageTransactionalAsync(1, 810, 620).GetAwaiter().GetResult();
        TestAssert.True(vm.TotalPages==3 && vm.CurrentPageNumber==2 && vm.RememberOcrResults);
        var expanded = File.ReadAllBytes(path);
        Check(1);
        Open();
        Step(true,2); Check(1);
        TestAssert.True(File.ReadAllBytes(path).SequenceEqual(expanded));
        Step(false,3); Check(1);
        Step(true,2);
        vm.SaveDocument(); Open();
        using (var pdf = new PdfDocument(new PdfReader(path))) TestAssert.Equal(2,pdf.GetNumberOfPages());
        TestAssert.True(vm.RememberOcrResults && vm.Versions?.Head.Pages==2);
        Step(true,3);
        vm.SaveDocument(); Open(); Check(1);
        vm.MovePageTransactionalAsync(1,3).GetAwaiter().GetResult();
        Check(3);
        vm.AddWhiteMarginAsync(41,"left",Colors.White,false).GetAwaiter().GetResult();
        Check(3,41);
        vm.AddWhiteMarginAsync(29,"top",Colors.White,true).GetAwaiter().GetResult();
        Open(); Check(3,41,29);
        vm.CopyPageTransactionalAsync(3,1).GetAwaiter().GetResult();
        Open();
        TestAssert.True(vm.TotalPages==4 && vm.RememberOcrResults);
        Check(2,41,29,2); Check(4,41,29,2);
        TestAssert.True(vm.Studio.Boxes.Select(b=>b.Id).Distinct().Count()==6);
        TestAssert.True(vm.Studio.Marks.Select(m=>m.Id).Distinct().Count()==2);
        TestAssert.True(vm.CaptureCurrentHandwritingDocumentState().Images!.Select(i=>i.ImageId).Distinct().Count()==2);
        vm.SelectPage(2); vm.EnterPdfEditing(); Wait();
        TestAssert.True(vm.SelectEditBlock(vm.EditBlocks.Single(b=>b.TextBox?.Text=="Alpha")));
        vm.UpdateDraft("Clone",vm.BoxDraft!.Style);
        TestAssert.True(vm.ApplyEditAsync().GetAwaiter().GetResult(),vm.RecognitionMessage);
        Wait(); vm.SaveDocument(); vm.FinishEditing(); Open();
        TestAssert.True(vm.Studio.Boxes.Any(b=>b.PageNumber==2 && b.Text=="Clone") &&
            vm.Studio.Boxes.Any(b=>b.PageNumber==4 && b.Text=="Alpha"));
        using(var pdf = new PdfDocument(new PdfReader(path)))
        {
            foreach(int page in new[]{2,4})
            {
                var analysis = PdfPageAnalysis.Read(pdf.GetPage(page),default);
                TestAssert.True(analysis.Lines.Any(l=>l.Text== (page==2?"Clone":"Alpha")));
                var notes = pdf.GetPage(page).GetAnnotations();
                foreach(var type in new[]{PdfName.Ink,PdfName.Highlight,PdfName.Stamp})
                    TestAssert.Equal(1,notes.Count(a=>type.Equals(a.GetSubtype())));
            }
        }
        vm.DeletePageTransactionalAsync(2).GetAwaiter().GetResult();
        Check(3,41,29);
        Step(true,4); Check(4,41,29,2);
        Step(false,3); Check(3,41,29);
        TestAssert.True(!vm.HasUnsavedChanges && vm.Versions?.Saved.Length==8);
        Console.WriteLine("PAGE INSERT 2->3, cold undo/save 3->2->3, move, left and top margins, copy, independent edit, delete, undo and redo passed with ink, comment, shape, picture, mark, boxes");
    }

    private static void Rotated(string path)
    {
        using (var pdf = new PdfDocument(new PdfWriter(path)))
        {
            var page=pdf.AddNewPage();
            page.SetRotation(90);
            new PdfCanvas(page).MoveTo(15,15).LineTo(40,30).Stroke();
            pdf.AddNewPage().SetCropBox(new PdfRect(25,25,350,500));
        }
        var vm = new EditorViewModel();
        vm.OpenDocument(path);
        vm.CopyPageTransactionalAsync(1,2).GetAwaiter().GetResult();
        var first = vm.PageSpace(1);
        TestAssert.True(first?.Rotation==90 && vm.PageSpace(3)==first);
        vm.SelectPage(3);
        vm.AddWhiteMarginAsync(54,"left",Colors.White,false).GetAwaiter().GetResult();
        TestAssert.True(Math.Abs(vm.PageSpace(3)!.Value.Size.Width-first!.Value.Size.Width-54)<.01);
        var before = File.ReadAllBytes(path);
        vm.SelectPage(2);
        bool blocked=false;
        try { vm.AddWhiteMarginAsync(30,"top",Colors.White,false).GetAwaiter().GetResult(); }
        catch(InvalidDataException) { blocked=true; }
        TestAssert.True(blocked && File.ReadAllBytes(path).SequenceEqual(before), "crop must not expose hidden content");
        Console.WriteLine("PAGE rotated duplicate keeps geometry; cropped content protected");
    }
}
