using System.Buffers.Binary;
using System.IO;
using System.Text;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Text;
using iText.Kernel.Pdf;
using SkiaSharp;
using static InkboardPdfStudio.Tests.Services.Documents.StudioScanFixtures;

namespace InkboardPdfStudio.Tests.Services.Documents;

internal static class StudioProfileTests
{
    // A deterministic RGB matrix with shared sampled curves. No dependency on
    // profiles installed on the machine and no personal image in the fixture.
    private static byte[] Profile(string mode = "")
    {
        const int first = 216, curve = first + 4*20, levels = 1024;
        var bytes = new byte[curve+12+levels*2];
        void U32(int index, int value) => BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(index),value);
        void Tag(int index, string tag) => Encoding.ASCII.GetBytes(tag).CopyTo(bytes,index);
        void Fixed(int index, double d) => U32(index,(int)Math.Round(d*65536));
        U32(0,bytes.Length);
        bytes[8]=2; bytes[9]=0x10;
        Tag(12,"mntrRGB XYZ ");
        Tag(36,"acsp");
        Fixed(68,.9642); Fixed(72,1); Fixed(76,.8249);
        U32(128,7);
        string[] tags = ["rXYZ","gXYZ","bXYZ","wtpt","rTRC","gTRC","bTRC"];
        var matrix=(mode=="p3"?SKColorSpaceXyz.DisplayP3:SKColorSpaceXyz.Srgb).Values;
        for(int i=0;i<tags.Length;i++)
        {
            var at=132+i*12;
            Tag(at,tags[i]);
            var position = i<4 ? first+i*20 : curve;
            U32(at+4,position);
            U32(at+8,i<4?20:12+levels*2);
            if(i>=4) continue;
            Tag(position,"XYZ ");
            for(int j=0;j<3;j++)
                Fixed(position+4*(j+2),i==3 ? new[]{.9642,1,.8249}[j] : matrix[j*3+i]);
        }
        Tag(curve,"curv");
        U32(curve+8,levels);
        for(int j=0;j<levels;j++)
        {
            var t=j/(levels-1f);
            var value = mode=="linear" ? t : SKColorSpaceTransferFn.Srgb.Transform(t);
            BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(curve+12+j*2),(ushort)Math.Round(value*65535));
        }
        if(mode=="cmyk") Tag(16,"CMYK");
        if(mode=="lut") Tag(132+12*3,"A2B0");
        if(mode=="bad tag") U32(136,bytes.Length);
        if(mode=="oversize") U32(0,8_000_000);
        return mode=="truncated" ? bytes[..228] : bytes;
    }

    internal static byte[] WithSrgb(byte[] pdf, string mode = "")
    {
        using var result = new MemoryStream();
        using (var doc = new PdfDocument(new PdfReader(new MemoryStream(pdf)),new PdfWriter(result)))
        {
            var profile = new PdfStream(Profile(mode));
            profile.Put(PdfName.N,new PdfNumber(mode=="channels"?4:3));
            profile.Put(PdfName.Alternate,mode=="alt"?PdfName.DeviceCMYK:PdfName.DeviceRGB);
            if(mode=="range") profile.Put(PdfName.Range,new PdfArray(new int[]{0,1,0,1,0,2}));
            if(mode=="raw") profile.SetCompressionLevel(CompressionConstants.NO_COMPRESSION);
            profile.MakeIndirect(doc);
            var cs = new PdfArray();
            cs.Add(PdfName.ICCBased);
            cs.Add(profile);
            var images=doc.GetPage(1).GetResources().GetResource(PdfName.XObject);
            images.GetAsStream(images.KeySet().Single()).Put(PdfName.ColorSpace,cs);
        }
        return result.ToArray();
    }

    public static void Run()
    {
        var (pdf,row) = Market(true,true);
        foreach(var mode in new[]{"","raw","jpeg"})
        {
            var source=WithSrgb(mode=="jpeg" ? Market(true,false,true).Pdf : pdf,mode);
            var pristine=source.ToArray();
            var candidate=PdfScanTextEditor.Inspect(source,1,[row],[row],PdfStudioState.Empty,default);
            var content=PdfContentEditor.Apply(source,PdfStudioState.Empty with { ScanChanges = candidate.Changes });
            TestAssert.True(source.SequenceEqual(pristine));
            using var after = new PdfDocument(new PdfReader(new MemoryStream(content)));
            var images=after.GetPage(1).GetResources().GetResource(PdfName.XObject);
            foreach(var key in images.KeySet())
            {
                var space=images.GetAsStream(key).GetAsArray(PdfName.ColorSpace);
                TestAssert.Equal(PdfName.ICCBased,space.GetAsName(0));
                TestAssert.True(space.GetAsStream(1).GetBytes().SequenceEqual(Profile()));
            }
            byte[] Render(byte[] data) => StudioSeparationTests.Raster(data,1).GetAwaiter().GetResult();
            var before=Render(source);
            var result=Render(content);
            int removed=0,exterior=0;
            for(int y=0;y<318;y++)
            for(int x=0;x<780;x++)
            {
                var pos=4*(y*780+x);
                for(int c=0;c<3;c++)
                {
                    var difference=Math.Abs(result[pos+c]-before[pos+c]);
                    if (x is < 49 or > 600 || y is < 42 or >= 130) exterior=Math.Max(exterior,difference);
                    else if(difference>100) removed++;
                }
            }
            Console.WriteLine($"ICC {mode} changed channels {removed} protected {exterior}, exact profile retained");
            TestAssert.True(removed>8000 && exterior==0);
        }
        foreach (var mode in new[]{"p3","linear","cmyk","channels","alt","range","lut","bad tag","oversize","truncated"})
        {
            var source=WithSrgb(pdf,mode);
            try { PdfScanTextEditor.Inspect(source,1,[row],[row],PdfStudioState.Empty,default); }
            catch(InvalidDataException e) when (e.Message.Contains("色彩空间")) { continue; }
            throw new InvalidDataException("Unexpectedly edited profile "+mode);
        }
        Console.WriteLine("ICC ten incompatible or invalid profiles retained");
    }
}
