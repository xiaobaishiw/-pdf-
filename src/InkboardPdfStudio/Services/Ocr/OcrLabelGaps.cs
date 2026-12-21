using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.Models;
using InkboardPdfStudio.Services.Text;

namespace InkboardPdfStudio.Services.Ocr;

// Detector padding can put the first character of a second, repeated label
// over the last character of its neighbour. Do not weaken native/OCR dedup.
// Narrow the two OCR quads only after seeing two complete, similar silhouettes
// and a clear gutter on the rendered page. Editing separately checks the raw
// image and its neighbouring strokes, even after the hit targets are adjusted.
internal static class OcrLabelGaps
{
    private static IEnumerable<(int Left,int Right)> Candidates(IReadOnlyList<TextLine> lines)
    {
        var candidates = Enumerable.Range(0,lines.Count).Where(i=>lines[i].Atoms.Count is >=2 and <=16 &&
            !lines[i].Excluded && lines[i].Confidence >= .94 && !lines[i].Atoms.Any(a=>a.Corrected))
            .GroupBy(i=>lines[i].Text,StringComparer.Ordinal);
        foreach (var same in candidates)
        {
            if (same.Count() < 2 || !same.Key.All(char.IsAsciiLetterOrDigit)) continue;
            var sorted = same.OrderBy(i=>lines[i].Bounds.Left).ToArray();
            for (var index=0; index<sorted.Length-1; index++)
            {
                var i=sorted[index];
                var a=lines[i];
                for (var j=index+1; j<Math.Min(sorted.Length,index+10); j++)
                {
                    var other=sorted[j];
                    var b=lines[other];
                    var overlap=a.Bounds.Right-b.Bounds.Left;
                    if (overlap <= 0) break;
                    if (overlap < Math.Min(a.Bounds.Width,b.Bounds.Width)*.06 ||
                        !PdfScanTextEditor.CanTestColumn(a,b,overlap) ||
                        Math.Min(a.Bounds.Width,b.Bounds.Width)<Math.Max(a.Bounds.Width,b.Bounds.Width)*.7 ||
                        !a.Atoms.Any(l=>b.Atoms.Any(r=>PageTextIndex.OverlapsText(l,r)))) continue;
                    yield return (i,other);
                }
            }
        }
    }

    internal static IReadOnlyList<TextLine> Refine(IReadOnlyList<TextLine> lines, BitmapSource bitmap,
        Rect frame, CancellationToken token)
    {
        TextLine[]? result = null;
        foreach (var (i,j) in Candidates(lines))
        {
            token.ThrowIfCancellationRequested();
            var a = (result ?? lines)[i];
            var b = (result ?? lines)[j];
            if (!TryCut(a.Bounds,b.Bounds,bitmap,frame,out var cut)) continue;
            var padding = Math.Min(a.Bounds.Height,b.Bounds.Height)*.04;
            var left = a.Map(p => new Point(a.Bounds.Left + (p.X-a.Bounds.Left)*
                (cut-padding-a.Bounds.Left)/a.Bounds.Width,p.Y));
            var right = b.Map(p => new Point(b.Bounds.Right - (b.Bounds.Right-p.X)*
                (b.Bounds.Right-cut-padding)/b.Bounds.Width,p.Y));
            if (left.Bounds.Width < a.Bounds.Width*.65 || right.Bounds.Width < b.Bounds.Width*.65 ||
                left.Bounds.Right >= right.Bounds.Left) continue;
            result ??= lines.ToArray();
            result[i] = left;
            result[j] = right;
        }
        return result ?? lines;
    }

    internal static async Task<RecognizedPage> FromCacheAsync(PdfDocumentInfo document, int number,
        RecognizedPage page, CancellationToken token)
    {
        if (!Candidates(page.Lines).Any()) return page;
        var bitmap = await OcrPageReader.Rasterize(document,number,page.Space,token).ConfigureAwait(false);
        var lines = Refine(page.Lines,bitmap,page.Space.Bounds,token);
        return ReferenceEquals(lines,page.Lines) ? page : page with { Lines=lines };
    }

    private static bool TryCut(Rect a,Rect b,BitmapSource image,Rect frame,out double cut)
    {
        cut = 0;
        if (image.Format != PixelFormats.Bgra32 && image.Format != PixelFormats.Pbgra32 &&
            image.Format != PixelFormats.Bgr32) return false;
        var sx = image.PixelWidth/frame.Width;
        var sy = image.PixelHeight/frame.Height;
        int X(double x) => (int)Math.Round((x-frame.Left)*sx);
        int Y(double y) => (int)Math.Round((y-frame.Top)*sy);
        var x0 = X(a.Left);
        var y0 = Y(Math.Min(a.Top,b.Top));
        int w = X(b.Right)-x0, h = Y(Math.Max(a.Bottom,b.Bottom))-y0;
        if (x0 < 0 || y0 < 0 || w is <32 or >1200 || h is <16 or >256 ||
            x0+w>image.PixelWidth || y0+h>image.PixelHeight) return false;
        var samples = new byte[w*h*4];
        image.CopyPixels(new Int32Rect(x0,y0,w,h),samples,w*4,0);
        int Light(int x,int y)
        {
            int start = (y*w+x)*4;
            return Math.Min(samples[start],Math.Min(samples[start+1],samples[start+2]));
        }
        int start = Math.Max(1, X(b.Left)-x0);
        int end = Math.Min(w-1, X(a.Right)-x0);
        var span = Math.Min(a.Height,b.Height)*sy;
        int best=0, middle=0;
        for (int x=start; x<end;)
        {
            if (!Paper(x)) { x++; continue; }
            int first=x++;
            while (x<end && Paper(x)) x++;
            if (x-first>best)
            {
                best=x-first;
                middle=(x+first)/2;
            }
        }
        bool Paper(int x)
        {
            for (int y=1; y<h-1; y++) if (Light(x,y)<225) return false;
            return true;
        }
        if (best < Math.Max(5,span*.14) || Math.Abs(middle-(start+end)*.5)>span*.26) return false;
        if (!Read(a,0,middle,out var firstWord) || !Read(b,middle,w,out var secondWord)) return false;
        if (Math.Min(firstWord.Width,secondWord.Width) < .73*Math.Max(firstWord.Width,secondWord.Width) ||
            Math.Min(firstWord.Height,secondWord.Height) < .73*Math.Max(firstWord.Height,secondWord.Height)) return false;
        int intersection=0,union=0;
        for (int y=0; y<20; y++)
        for (int x=0; x<48; x++)
        {
            bool Ink(Int32Rect r) => Light(r.X+(2*x+1)*r.Width/96,r.Y+(2*y+1)*r.Height/40)<160;
            var l=Ink(firstWord); var r=Ink(secondWord);
            if (l && r) intersection++;
            if (l || r) union++;
        }
        if (union<100 || union>760 || intersection<union*.49) return false;
        cut = frame.Left+(x0+middle)/sx;
        return cut>a.Left && cut<b.Right;

        bool Read(Rect expected,int from,int to,out Int32Rect bounds)
        {
            int minX=to, maxX=-1, minY=h, maxY=-1;
            var top=Y(expected.Top)-y0;
            var bottom=Y(expected.Bottom)-y0;
            for (int y=top; y<bottom; y++)
            for (int x=from; x<to; x++)
            {
                if (Light(x,y)>=149) continue;
                minX=Math.Min(minX,x); maxX=Math.Max(maxX,x);
                minY=Math.Min(minY,y); maxY=Math.Max(maxY,y);
            }
            bounds=default;
            if (maxX-minX<expected.Width*sx*.5 || maxY-minY<expected.Height*sy*.32 ||
                maxY-minY>expected.Height*sy*.94) return false;
            bounds=new Int32Rect(minX,minY,maxX-minX+1,maxY-minY+1);
            return true;
        }
    }
}
