using System.IO;
using System.Windows;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Text;
using static InkboardPdfStudio.Tests.Services.Documents.StudioScanFixtures;

namespace InkboardPdfStudio.Tests.Services.Documents;

internal static class StudioLabelTests
{
    public static void Run()
    {
        var source=Row("BOX",new Rect(39,33,66,30));
        var next=Row("NET",new Rect(86,34,66,30));
        byte[] Make(bool draw, bool joint, bool jpeg) => Page(232,140,c=>
        {
            c.DrawRectangle(Brushes.White,null,new(0,0,232,140));
            if(draw)c.DrawText(Type("BOX",24),new(40,33));
            c.DrawText(Type("NET",24),new(106,34));
            c.DrawLine(new Pen(Brushes.Teal,2),new(22,72),new(195,72));
            if(joint)c.DrawLine(new Pen(Brushes.Black,2),new(86,48),new(114,48));
        },jpeg);
        foreach(bool jpeg in new[]{false,true})
        {
            var data=Make(true,false,jpeg);
            var plan=PdfScanTextEditor.Inspect(data,1,[source],[source,next],PdfStudioState.Empty,default);
            TestAssert.True(plan.Changes.Any(c=>c.GuardedInk.Count>0));
            byte[] after=PdfContentEditor.Apply(data,PdfStudioState.Empty with
            {
                ScanChanges=plan.Changes,
                Boxes=[plan.Box with {Text="RED",X=92,Y=95,Modified=true}]
            });
            var orig=StudioSeparationTests.Raster(data,1,232,140).GetAwaiter().GetResult();
            var saved=StudioSeparationTests.Raster(after,1,232,140).GetAwaiter().GetResult();
            int near=0,leader=0,changed=0;
            for(int y=30;y<75;y++)
            for(int x=15;x<205;x++)
            for(int k=0;k<3;k++)
            {
                var i=(y*232+x)*4+k;
                int delta=Math.Abs(orig[i]-saved[i]);
                if(x>=103)near=Math.Max(near,delta);
                if(y>=70)leader=Math.Max(leader,delta);
                if(x<96 && delta>40)changed++;
            }
            Console.WriteLine($"COLUMN jpeg={jpeg} nearby max={near} line={leader} changed={changed}");
            TestAssert.True(near<=(jpeg?2:0)&&leader<=(jpeg?2:0)&&changed>200);
            try
            {
                PdfScanTextEditor.Inspect(Make(true,true,jpeg),1,[source],[source,next],PdfStudioState.Empty,default);
                throw new InvalidOperationException("Joined labels accepted");
            }
            catch (InvalidDataException) { }
        }
    }
}
