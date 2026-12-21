using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views.Controls;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static class StudioComparisonTests
{
    private static string Hash(ImageSource source)
    {
        var image = (BitmapSource)source;
        var pixels = new byte[image.PixelWidth * image.PixelHeight * 4];
        image.CopyPixels(pixels, image.PixelWidth * 4, 0);
        return Convert.ToHexString(SHA256.HashData(pixels));
    }

    private static void CheckEdgeMarkers()
    {
        // Neither dimension divides evenly into the 4px difference cells.
        // Verify the changed centre, not its orange outline one tile away.
        const int w = 401, h = 701;
        var pixels = Enumerable.Repeat(-1,w*h).ToArray();
        BitmapSource Render() => BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,pixels,w*4);
        var original = Render();
        pixels[697*w+397] = unchecked((int)0xFF123456);
        var difference = PdfEditDifference.Create(original,Render(),default)!;
        var row = (int)(697.5*difference.PixelHeight/h);
        var col = (int)(397.5*difference.PixelWidth/w);
        var cell = new int[1];
        difference.CopyPixels(new Int32Rect(col,row,1,1),cell,4,0);
        TestAssert.Equal(0x2AFF9C22,cell[0]);
        TestAssert.True(difference.IsFrozen);
    }

    public static void Run()
    {
        CheckEdgeMarkers();
        var temp = Directory.CreateTempSubdirectory("inkboard-comparison-");
        try
        {
            var path = Path.Combine(temp.FullName,"sample.pdf");
            StudioTextTests.CreateTitleSlide(path);
            var original = File.ReadAllBytes(path);
            var vm = new EditorViewModel();
            vm.OpenDocument(path);
            vm.SelectPage(2);
            vm.SelectTool(EditorToolKind.Select);
            vm.EnterPdfEditing();
            void Wait()
            {
                vm.ContentPreview.GetAwaiter().GetResult();
                vm.ActiveEditLoad.GetAwaiter().GetResult();
            }
            EditorViewModel.EditComparison Compare(CancellationToken token = default)
                => vm.CompareEditAsync(token).GetAwaiter().GetResult();
            string Print() => Hash(new PdfPageImageService().RenderPageAsync(
                new PdfDocumentService().LoadDocument(path), 2, 1.8).GetAwaiter().GetResult());
            void Rejected(string expected)
            {
                try { Compare(); }
                catch (InvalidDataException ex) when (ex.Message.Contains(expected)) { return; }
                throw new InvalidOperationException("Expected rejection " + expected);
            }
            Wait();
            var before = Print();
            var block = vm.EditBlocks.Single(b => b.TextBox != null);
            TestAssert.True(vm.SelectEditBlock(block));
            Rejected("先修改");
            var style = vm.BoxDraft!.Style;
            vm.UpdateDraft(" ",style);
            Rejected("输入");
            vm.UpdateDraft("First edit",style);
            using var stop = new CancellationTokenSource();
            var declined = Compare(stop.Token);
            stop.Cancel();
            TestAssert.True(!declined.Apply());
            var canceled = false;
            try { Compare(stop.Token); }
            catch (OperationCanceledException) { canceled = true; }
            TestAssert.True(canceled && vm.HasDraftChanges && vm.Studio.Boxes.Count == 0);
            var stale = Compare();
            vm.UpdateDraft("Second edit",style with {Bold=true});
            TestAssert.True(!stale.Apply() && vm.BoxDraft!.Text == "Second edit" && !vm.IsApplyingEdit);
            var history = vm.ReadHistory()!;
            var first = Compare();
            var savedChecks=vm.ChecksStarted;
            var sameDraft=Compare();
            TestAssert.True(vm.ChecksStarted==savedChecks && ReferenceEquals(first.Before,sameDraft.Before)
                && ReferenceEquals(first.After,sameDraft.After),"Repeated comparison rendered identical pixels twice");
            TestAssert.Equal(before,Hash(first.Before));
            TestAssert.True(Hash(first.Before) != Hash(first.After) && first.Page == 2);
            TestAssert.Same(vm.Studio.Marks,first.BeforeMarks);
            TestAssert.Equal(history.Steps.Count,vm.ReadHistory()!.Steps.Count);
            TestAssert.True(first.Apply() && !first.Apply(), "A preview can only be applied once");
            Wait();
            TestAssert.True(vm.Studio.Boxes.Single().Text == "Second edit" && vm.CanUndo);
            var picture = vm.EditBlocks.Single(b => b.Kind == PdfBlockKind.Picture);
            TestAssert.True(vm.SelectEditBlock(picture));
            var bounds = picture.Bounds;
            bounds.Offset(54, 12);
            vm.SetDraftPosition(bounds);
            var second = Compare();
            TestAssert.Equal(Hash(first.After),Hash(second.Before));
            TestAssert.True(second.Region.Contains(picture.Bounds) && second.Region.Contains(bounds));
            TestAssert.True(Hash(second.Before) != Hash(second.After));
            TestAssert.True(second.Apply());
            Wait();
            TestAssert.True(vm.Undo());
            Wait();
            TestAssert.True(vm.Studio.Boxes.Single().Text == "Second edit" && vm.Studio.ImagePlacements.Count == 0);
            TestAssert.True(vm.Undo());
            Wait();
            TestAssert.True(!vm.HasUnsavedChanges && !vm.CanUndo && vm.CanRedo);
            TestAssert.True(vm.Redo());
            Wait();
            TestAssert.True(vm.Redo());
            Wait();
            TestAssert.True(original.SequenceEqual(File.ReadAllBytes(path)));
            vm.SaveDocument();
            TestAssert.True(!vm.HasUnsavedChanges);
            TestAssert.Equal(Hash(second.After),Print());
            var same = (BitmapSource)second.After;
            TestAssert.True(PdfEditDifference.Create(same,same,default)==null);
            TestAssert.True(PdfEditDifference.Create((BitmapSource)first.Before,same,default)!=null);
            Console.WriteLine("COMPARE two sequential edits on p2, cancellation, stale draft, repeat apply, undo/redo, exact rendered SHA256 after save OK");

            vm.OpenDocument(path);
            vm.SelectPage(2);
            vm.EnterPdfEditing();
            Wait();
            var draft = vm.EditBlocks.Single(b=>b.TextBox!=null);
            var other = vm.EditBlocks.Single(b=>b.Kind == PdfBlockKind.Picture);
            TestAssert.True(vm.SelectEditBlock(draft));
            vm.UpdateDraft("Blocked",vm.BoxDraft!.Style);
            var crowded = vm.DraftBounds;
            crowded.Location = other.Bounds.Location + new Vector(5, 6);
            vm.SetDraftPosition(crowded);
            Rejected("遮住");
            TestAssert.True(vm.HasDraftChanges && !vm.ApplyEditAsync().GetAwaiter().GetResult());
            vm.CancelEditStep();
            TestAssert.True(!vm.HasUnsavedChanges);
            TestAssert.Equal(Hash(second.After),Print());
            Console.WriteLine("COMPARE overlap refused in both workflows, prior PDF unchanged OK");
        }
        finally { temp.Delete(true); }
    }
}
