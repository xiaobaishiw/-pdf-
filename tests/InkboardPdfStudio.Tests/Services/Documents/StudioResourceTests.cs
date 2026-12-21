using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using iText.IO.Image;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;
using iText.Kernel.Pdf.Xobject;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static partial class StudioTextTests
{
    internal static byte[] Pattern(bool replacement=false)
    {
        var visual=new DrawingVisual();
        using(var ctx=visual.RenderOpen())
        {
            ctx.DrawRectangle(Brushes.White,null,new(0,0,560,208));
            ctx.DrawRectangle(Brushes.Red,null,new(0,0,80,70));
            ctx.DrawRectangle(Brushes.Blue,null,new(0,145,80,63));
            ctx.DrawRectangle(Brushes.Green,null,new(480,145,80,63));
            ctx.DrawRectangle(Brushes.Gold,null,new(480,0,80,70));
            var title=new FormattedText(replacement?"AFTER":"BEFORE",CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
                new Typeface("Arial"),64,Brushes.Black,1);
            ctx.DrawText(title,new(116,60));
        }
        var raster=new RenderTargetBitmap(560,208,96,96,PixelFormats.Pbgra32);
        raster.Render(visual);
        return Encode(new FormatConvertedBitmap(raster,PixelFormats.Rgb24,null,0));
    }

    internal static void Twins(string path)
    {
        using var pdf=new PdfDocument(new PdfWriter(path));
        var page=pdf.AddNewPage(new iText.Kernel.Geom.PageSize(810,536));
        var canvas=new PdfCanvas(page);
        var image=new PdfImageXObject(ImageDataFactory.Create(Pattern()));
        canvas.AddXObjectFittedIntoRectangle(image,new(50,236,280,104));
        canvas.AddXObjectFittedIntoRectangle(image,new(465,236,280,104));
    }
}

public static class StudioResourceTests
{
    internal static void CheckTwins(string path,int width,int height,byte r,byte g,byte b)
    {
        using var pdf=new PdfDocument(new PdfReader(path));
        var page=pdf.GetPage(1);
        var image=PdfPageAnalysis.Read(page,default).Images.OrderBy(i=>i.Quad.Bounds.X).ToArray();
        TestAssert.True(image.Length==2 && image[0].Name!=image[1].Name,"shared image resource changed in place");
        for(int n=0;n<2;n++)
        {
            var stream=(PdfStream)page.GetResources().GetResourceObject(PdfName.XObject,new PdfName(image[n].Name));
            TestAssert.Equal(n==0?width:560,stream.GetAsNumber(PdfName.Width).IntValue());
            TestAssert.Equal(n==0?height:208,stream.GetAsNumber(PdfName.Height).IntValue());
            var bytes=stream.GetBytes();
            TestAssert.True(bytes[0]==(n==0?r:255) && bytes[1]==(n==0?g:0) && bytes[2]==(n==0?b:0),
                $"wrong rotation {n} rgb={bytes[0]}/{bytes[1]}/{bytes[2]}");
        }
    }

    public static void Run()
    {
        var folder=Directory.CreateTempSubdirectory("inkboard-graphics-");
        try
        {
            var path=Path.Combine(folder.FullName,"twins.pdf");
            var pic=Path.Combine(folder.FullName,"replacement.png");
            File.WriteAllBytes(pic,StudioTextTests.Pattern(true));
            StudioTextTests.Twins(path);
            var original=File.ReadAllBytes(path);
            var vm=new EditorViewModel();
            void Wait(){vm.ContentPreview.GetAwaiter().GetResult();vm.ActiveEditLoad.GetAwaiter().GetResult();}
            void Apply()
            {
                TestAssert.True(vm.ApplyEditAsync().GetAwaiter().GetResult(),vm.RecognitionMessage);
                Wait();
            }
            void Open(){vm.OpenDocument(path);vm.SelectTool(EditorToolKind.Select);}
            void Edit()
            {
                vm.EnterPdfEditing();Wait();
                var block=vm.EditBlocks.OrderBy(i=>i.Bounds.X).First(b=>b.Kind==PdfBlockKind.Picture);
                TestAssert.True(vm.SelectEditBlock(block),block.ReadOnlyReason);
            }
            void Modify(string command,Rect? crop=null)=>
                TestAssert.True(vm.ChangePictureAsync(command,crop,pic).GetAwaiter().GetResult(),vm.RecognitionMessage);
            int Count()=>vm.ReadTextPageAsync(1).GetAwaiter().GetResult()!.Lines.Count(l=>l.Text.Contains("BEFORE"));
            Open();vm.StartRecognition([1]);vm.ActiveRecognition.GetAwaiter().GetResult();
            TestAssert.Equal(2,Count());
            Edit();
            var frame=vm.DraftBounds;
            Modify("cw");
            TestAssert.True(vm.DraftBounds.Width==104 && vm.DraftBounds.Height==280 && vm.HasDraftChanges);
            TestAssert.True(vm.Undo() && !vm.HasDraftChanges && vm.DraftBounds==frame && vm.Redo());
            Modify("crop",new Rect(0,0,.75,.8));
            var cropped=vm.DraftBounds;
            TestAssert.True(cropped.Width==78 && cropped.Height==224);
            _=vm.CompareEditAsync(default).GetAwaiter().GetResult();
            Apply();
            TestAssert.Equal(1,Count());
            TestAssert.True(vm.Undo());Wait();TestAssert.Equal(2,Count());
            TestAssert.True(vm.Redo());Wait();TestAssert.Equal(1,Count());
            TestAssert.True(File.ReadAllBytes(path).SequenceEqual(original));
            vm.SaveDocument();vm.FinishEditing();
            CheckTwins(path,156,448,0,0,255);
            Open();Edit();
            TestAssert.True((vm.DraftBounds.Location-cropped.Location).Length<.1);
            TestAssert.True(!vm.ChangePictureAsync("crop",new Rect(.9,0,.2,1)).GetAwaiter().GetResult() && !vm.HasDraftChanges);
            TestAssert.True(!vm.ChangePictureAsync("replace",path:path).GetAwaiter().GetResult() && !vm.HasDraftChanges);
            Modify("replace");Modify("flipH");Apply();
            vm.SaveDocument();vm.FinishEditing();
            CheckTwins(path,560,208,255,215,0);
            Open();Edit();Modify("ccw");Modify("flipV");
            TestAssert.True(vm.Undo() && vm.Undo() && !vm.HasDraftChanges);
            Console.WriteLine("IMAGE shared resource, crop+rotate, replacement, flip, OCR invalidation/restoration and independent readback OK");
        }
        finally{folder.Delete(true);}
    }
}
