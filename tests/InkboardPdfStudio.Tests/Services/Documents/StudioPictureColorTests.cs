using System.IO;
using System.Windows;
using iText.IO.Image;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;
using iText.Kernel.Pdf.Xobject;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Tests.Services.Documents;

internal static class StudioPictureColorTests
{
    private static readonly PdfName Intent=new("Intent");
    private static readonly PdfName Interpolate=new("Interpolate");

    public static void Run()
    {
        var temp=Directory.CreateTempSubdirectory("inkboard-picture-color-");
        try
        {
            foreach (var kind in new[]{"rgb","gray","srgb","replacement"})
                Exercise(kind,temp.FullName);
            Console.WriteLine("COLOR shared image, RGB, grayscale, sRGB ICC, intent, interpolation, exact samples and external replacement OK");
        }
        finally { temp.Delete(true); }
    }

    private static void Exercise(string kind,string folder)
    {
        const int w=232, h=152;
        var path=Path.Combine(folder,kind+".pdf");
        var channels=kind is "gray" or "replacement"?1:3;
        var bytes=Enumerable.Range(0,w*h*channels).Select(i=>(byte)((i*7+i/11+99)%251)).ToArray();
        using(var pdf=new PdfDocument(new PdfWriter(path)))
        {
            var page=pdf.AddNewPage(new iText.Kernel.Geom.PageSize(810,536));
            var canvas=new PdfCanvas(page);
            var pic=new PdfImageXObject(ImageDataFactory.Create(w,h,channels,8,bytes,null));
            pic.GetPdfObject().Put(Interpolate,PdfBoolean.TRUE);
            pic.GetPdfObject().Put(Intent,new PdfName("Saturation"));
            canvas.AddXObjectFittedIntoRectangle(pic,new(56,236,w,h));
            canvas.AddXObjectFittedIntoRectangle(pic,new(478,236,w,h));
        }
        if (kind=="srgb") File.WriteAllBytes(path,StudioProfileTests.WithSrgb(File.ReadAllBytes(path)));
        var vm=new EditorViewModel();
        vm.OpenDocument(path);
        vm.SelectTool(EditorToolKind.Select);
        vm.EnterPdfEditing();
        vm.ActiveEditLoad.GetAwaiter().GetResult();
        var first=vm.EditBlocks.Where(b=>b.Kind==PdfBlockKind.Picture).OrderBy(b=>b.Bounds.X).First();
        TestAssert.True(vm.SelectEditBlock(first),first.ReadOnlyReason);
        if (kind=="replacement")
        {
            var input = Path.Combine(folder,"other.png");
            File.WriteAllBytes(input, StudioTextTests.Pattern(true));
            TestAssert.True(vm.ChangePictureAsync("replace",null,input).GetAwaiter().GetResult(),vm.RecognitionMessage);
        }
        TestAssert.True(vm.ChangePictureAsync("flipH").GetAwaiter().GetResult(),vm.RecognitionMessage);
        if (kind!="replacement")
            TestAssert.True(vm.ChangePictureAsync("flipV").GetAwaiter().GetResult(),vm.RecognitionMessage);
        TestAssert.True(vm.ApplyEditAsync().GetAwaiter().GetResult(),vm.RecognitionMessage);
        vm.ContentPreview.GetAwaiter().GetResult();
        vm.SaveDocument();
        vm.FinishEditing();
        using var doc=new PdfDocument(new PdfReader(path));
        var saved=doc.GetPage(1);
        var uses=PdfPageAnalysis.Read(saved,default).Images.OrderBy(i=>i.Quad.Bounds.X).ToArray();
        PdfStream Picture(int i)=>(PdfStream)saved.GetResources().GetResourceObject(PdfName.XObject,new PdfName(uses[i].Name));
        var left=Picture(0);
        var right=Picture(1);
        TestAssert.True(right.GetBytes().SequenceEqual(bytes));
        TestAssert.True(right.GetAsBoolean(Interpolate)?.GetValue()==true);
        if (kind=="replacement")
        {
            TestAssert.True(left.GetBytes().Length==560*208*3 && !left.ContainsKey(Interpolate));
            TestAssert.True(left.GetAsName(Intent)?.GetValue()!="Saturation");
            return;
        }
        if (kind=="srgb")
        {
            var a=left.GetAsArray(PdfName.ColorSpace);
            var b=right.GetAsArray(PdfName.ColorSpace);
            TestAssert.True(a?.GetAsName(0)?.Equals(PdfName.ICCBased)==true && b!=null &&
                a.GetAsStream(1).GetBytes().SequenceEqual(b.GetAsStream(1).GetBytes()),"sRGB profile not retained");
        }
        else TestAssert.True((channels==1 ? PdfName.DeviceGray : PdfName.DeviceRGB).Equals(left.Get(PdfName.ColorSpace)),
            $"unexpected {kind} transform target {left.Get(PdfName.ColorSpace)}");
        TestAssert.True(left.GetAsBoolean(Interpolate)?.GetValue()==true && left.GetAsName(Intent)?.GetValue()=="Saturation");
        var flipped=left.GetBytes();
        TestAssert.Equal(bytes.Length,flipped.Length);
        for (int i=0;i<flipped.Length;i+=channels)
            TestAssert.True(bytes.AsSpan(bytes.Length-i-channels,channels).SequenceEqual(flipped.AsSpan(i,channels)));
    }
}
