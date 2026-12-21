using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.Services.Ocr;
using InkboardPdfStudio.Services.Text;
using iText.IO.Image;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static class StudioLabelGapTests
{
    private static BitmapSource Pair(bool line = false, bool emptySecond = false)
    {
        const int w=196, h=70;
        var data=Enumerable.Repeat((byte)255,w*h*4).ToArray();
        void Ink(int x,int y) => Array.Clear(data,(y*w+x)*4,3);
        string[] letters=["01010000101","10110000101","11110000101","10110000101","10111100010"];
        foreach (var offset in new[] {14,106})
        {
            if (emptySecond && offset>100) break;
            for(int y=0; y<35; y++)
            for(int x=0; x<66; x++)
                if(letters[y/7][x/6]=='1') Ink(x+offset,y+18);
        }
        if (line) for(int x=54; x<133; x++) Ink(x,44);
        var bitmap=BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,data,w*4);
        bitmap.Freeze();
        return bitmap;
    }

    public static void Run()
    {
        StudioTrimmedLabelTests.Run();
        var space=new PageCoordinates(0,0,196,70,0);
        var bitmap=Pair();
        TextLine Label(Rect rect,double confidence=.99,bool corrected=false,TextOrigin origin=TextOrigin.Recognized) =>
            new("ALU".Select((c,i)=>new TextAtom(c.ToString(),TextQuad.FromRect(rect).Slice(i/3d,(i+1)/3d),
                origin,confidence) { Corrected=corrected }).ToArray());
        var left=new Rect(9,8,96,52);
        var right=new Rect(75,8,101,52);
        TextLine[] raw=[Label(left),Label(right)];
        var merged=PageTextIndex.MergeRecognized([],raw).ToArray();
        TestAssert.Equal("LU",merged[1].Text);
        var result=OcrLabelGaps.Refine(raw,bitmap,space.Bounds,default);
        void Check(PageTextIndex index)
        {
            TestAssert.Equal(2,index.Lines.Count);
            TestAssert.True(index.Lines[0].Bounds.Right<index.Lines[1].Bounds.Left);
            TestAssert.Equal("ALU",index.Within(1,new Rect(0,0,92,70))!.Text);
            TestAssert.Equal("ALU",index.Within(1,new Rect(92,0,104,70))!.Text);
        }
        Check(new PageTextIndex(space,PageTextIndex.MergeRecognized([],result)));
        var native=Label(result[0].Bounds,origin:TextOrigin.Native);
        Check(new PageTextIndex(space,PageTextIndex.MergeRecognized([native],result)));
        void Same(TextLine[] pair,BitmapSource? source=null) =>
            TestAssert.Same(pair,OcrLabelGaps.Refine(pair,source??bitmap,space.Bounds,default));
        Same(raw,Pair(line:true));
        Same(raw,Pair(emptySecond:true));
        Same([raw[0],Label(right,.84)]);
        Same([Label(left,corrected:true),raw[1]]);
        Same([raw[0],raw[0]]);
        Same([native,raw[1]]);

        var dir=Directory.CreateTempSubdirectory("inkboard-labels-");
        var old=AppContext.GetData("Inkboard.OcrCachePath");
        try
        {
            var path=Path.Combine(dir.FullName,"old-cache.pdf");
            AppContext.SetData("Inkboard.OcrCachePath",dir.FullName);
            using(var pdf=new PdfDocument(new PdfWriter(path)))
            {
                var png=new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(bitmap));
                using var stream=new MemoryStream();
                png.Save(stream);
                var page=pdf.AddNewPage(new iText.Kernel.Geom.PageSize(196,70));
                new PdfCanvas(page).AddImageFittedIntoRectangle(ImageDataFactory.Create(stream.ToArray()),
                    new iText.Kernel.Geom.Rectangle(0,0,196,70),false);
            }
            var cache=new OcrResultCache(path);
            var digest=SHA256.HashData(File.ReadAllBytes(path));
            var snapshot=new OcrCacheSnapshot(-1,new Dictionary<int,RecognizedPage>{[1]=new(space,raw,[],true,-1)});
            cache.StoreAsync(new Lazy<byte[]>(()=>digest),snapshot,true).GetAwaiter().GetResult();
            var ocr=new StudioAreaSelectionTests.CountingOcr();
            var vm=StudioReopenTests.Create(ocr);
            vm.OpenDocument(path);
            vm.ActiveOcrCache.GetAwaiter().GetResult();
            TestAssert.True(vm.RememberOcrResults && vm.RememberedPageCount==1);
            Check(vm.ReadTextPageAsync(1).GetAwaiter().GetResult()!);
            TestAssert.True(ocr.Calls==0 && digest.SequenceEqual(SHA256.HashData(File.ReadAllBytes(path))));
        }
        finally
        {
            AppContext.SetData("Inkboard.OcrCachePath",old);
            dir.Delete(true);
        }
    }
}
