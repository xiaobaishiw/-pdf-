using System.IO;
using System.Windows;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Ocr;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.ViewModels;
using static InkboardPdfStudio.Tests.Services.Documents.StudioScanFixtures;

namespace InkboardPdfStudio.Tests.Services.Documents;

internal static class StudioProofTests
{
    public static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("inkboard-proof-");
        var path=Path.Combine(folder.FullName,"trial.pdf");
        StudioTextTests.CreateDocument(path);
        var original=File.ReadAllBytes(path);
        var recognizer=new StudioAreaSelectionTests.CountingOcr {Confidence=.62};
        var vm=StudioReopenTests.Create(recognizer);
        using var tab=new DocumentTabViewModel(Guid.NewGuid(),vm);
        vm.OpenDocument(path);
        vm.ActiveOcrCache.GetAwaiter().GetResult();
        vm.SelectTool(EditorToolKind.Select);
        vm.StartRecognition([1]);
        vm.ActiveRecognition.GetAwaiter().GetResult();
        var view=new Size(600,800);
        var region=new Rect(36,202,130,44);
        void Select(Rect area) => vm.SelectTextRectangleAsync(1,area,view).GetAwaiter().GetResult();
        Select(region);
        var range=vm.ActiveTextRange!;
        TestAssert.True(vm.HasUncertainText && vm.CanAdjustProof(range));
        var frame=ProofRegion.Frame(range);
        var bad=ProofRegion.Adjust(frame,new Vector(300,0),1,1,0);
        TestAssert.True(!vm.CorrectOcrSelection(range.Text,bad,true) && !vm.CanUndo);
        TestAssert.True(vm.CorrectOcrSelection(range.Text,frame,true));
        TestAssert.True(!vm.HasUncertainText && !vm.HasUnsavedChanges && vm.CanUndo);
        TestAssert.True(vm.ActiveTextRange!.Atoms.All(a=>a.Corrected && a.Confidence==1));
        TestAssert.True(vm.Undo());
        Select(region);
        TestAssert.True(vm.HasUncertainText && vm.Redo());
        Select(region);
        var shifted=ProofRegion.Adjust(frame,new Vector(1,1),1,.95,1);
        TestAssert.True(vm.CorrectOcrSelection("离线识别汉字",shifted,true));
        TestAssert.True(vm.SelectedText=="离线识别汉字" && vm.ActiveTextRange!.Atoms.All(a=>a.Corrected));
        TestAssert.True((ProofRegion.Frame(vm.ActiveTextRange!).Center-shifted.Center).Length<.0001);
        Select(new(39,208,40,29));
        TestAssert.True(!vm.CanAdjustProof(vm.ActiveTextRange!) && !vm.CorrectOcrSelection("两个",shifted,true));
        TestAssert.True(vm.SetRememberOcrAsync(true).GetAwaiter().GetResult());
        vm.ActiveOcrCache.GetAwaiter().GetResult();
        var other=StudioReopenTests.Create(recognizer);
        using var otherTab=new DocumentTabViewModel(Guid.NewGuid(),other);
        other.OpenDocument(path);
        other.ActiveOcrCache.GetAwaiter().GetResult();
        other.SelectTool(EditorToolKind.Select);
        other.SelectTextRectangleAsync(1,region,view).GetAwaiter().GetResult();
        TestAssert.Equal("离线识别汉字",other.SelectedText);
        TestAssert.True((ProofRegion.Frame(other.ActiveTextRange!).Center-shifted.Center).Length<.02);
        TestAssert.True(!other.HasUncertainText && recognizer.Calls==1 && File.ReadAllBytes(path).SequenceEqual(original));
        Label();
        Console.WriteLine("PROOF same-text acceptance, undo, redo, partial guard, local adjustment and encrypted reopen OK");
    }

    private static void Label()
    {
        // Detector included a horizontal leader next to a single letter.
        byte[] PageWith(bool ink, bool cross=false) => Page(230,160,dc=>{
            dc.DrawRectangle(Brushes.White,null,new(0,0,230,160));
            if (ink) dc.DrawText(Type("A",48),new(40,27));
            dc.DrawLine(new Pen(Brushes.Black,2),new(cross?12:86,55),new(190,55));
        });
        var line=Row("A",new Rect(39,30,61,51));
        var pdf=PageWith(true);
        var safe=PdfScanTextEditor.Inspect(pdf,1,[line],[line],PdfStudioState.Empty,default);
        var moved=PdfContentEditor.Apply(pdf,PdfStudioState.Empty with
        {
            ScanChanges=safe.Changes,Boxes=[safe.Box with {X=120,Y=101,Text="E",Modified=true}]
        });
        var clean=StudioSeparationTests.Raster(PageWith(false),1,230,160).GetAwaiter().GetResult();
        var result=StudioSeparationTests.Raster(moved,1,230,160).GetAwaiter().GetResult();
        var baseline=StudioSeparationTests.Raster(pdf,1,230,160).GetAwaiter().GetResult();
        var worst=0;
        int changed=0;
        for (int y=0;y<88;y++) for (int x=0;x<230;x++)
            for(int c=0;c<3;c++){int i=(y*230+x)*4+c;worst=Math.Max(worst,Math.Abs(result[i]-clean[i]));if(Math.Abs(result[i]-baseline[i])>40)changed++;}
        Console.WriteLine($"LABEL changed channels {changed} residual {worst}");
        TestAssert.True(changed>100 && worst<4,$"label and leader residual {worst}");
        void Reject(byte[] data,TextLine row)
        {
            try { PdfScanTextEditor.Inspect(data,1,[row],[row],PdfStudioState.Empty,default); }
            catch(InvalidDataException){return;}
            throw new InvalidOperationException("unproven label was accepted");
        }
        Reject(PageWith(true,true),line);
        Reject(pdf,Row("Q",line.Bounds));
    }
}
