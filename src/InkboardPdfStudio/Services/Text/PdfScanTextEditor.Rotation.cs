using System.Windows;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Ink;

namespace InkboardPdfStudio.Services.Text;

internal static partial class PdfScanTextEditor
{
    // Do not interpret square OCR boxes as evidence of script direction. Require
    // a consistent baseline AND down-axis before inspecting the original pixels.
    private static double ReadingAngle(TextLine line)
    {
        var chars = line.Atoms.Where(a => !a.IsSpace).ToArray();
        if (chars.Length < 2 || line.Confidence < .86 || line.Text.Count(char.IsLetterOrDigit) < 2)
            throw Restricted("无法确认短标签的文字方向，请选择清晰的完整行");
        var chord = chars[^1].Quad.TopRight - chars[0].Quad.TopLeft;
        var degrees = Math.Atan2(chord.Y,chord.X)*180/Math.PI;
        var turn = Math.Round(degrees / 90) * 90;
        var height = chars.Average(a=>a.Quad.Height);
        var axes = new TextAxes(turn);
        if (chord.Length < height * 1.12)
            throw Restricted("方向变化过大，请单独选取一行印刷文字");
        if (turn == 0 || Math.Abs(degrees - turn) > 3 || Math.Abs(axes.Align(chord).Y) > height * .18)
        {
            if (line.Confidence < .92 || line.Text.Count(char.IsLetterOrDigit) < 4 ||
                chord.Length < height * 2 || Math.Abs(degrees) < .1)
                throw Restricted("无法确认短标签的倾角，请选取清晰的完整行");
            turn = degrees;
            axes = new TextAxes(turn);
        }
        foreach (var ch in chars)
        {
            var along = axes.Align(ch.Quad.Direction);
            var down = axes.Align(ch.Quad.BottomLeft-ch.Quad.TopLeft);
            if (!(along.X>0 && down.Y>.5) || Math.Abs(along.Y) > along.X*.065 ||
                Math.Abs(down.X)>down.Y*.13 || down.Y < height*.65 || down.Y > height*1.35)
                throw Restricted("这行文字有透视或多个方向，请分开选择");
        }
        return turn;
    }

    private static Rect OrientedWindow(TextLine row, IReadOnlyList<TextLine> near, Rect page,
        double angle, bool extended)
    {
        if (angle == 0) return Window(row,near,page,extended);
        var axes = new TextAxes(angle);
        var local = Window(row.Map(axes.Align), near.Where(l=>l.Bounds!=row.Bounds)
            .Select(l=>l.Map(axes.Align)).ToArray(),axes.Align(page),extended);
        return Rect.Intersect(page,axes.Project(local));
    }

    // Reshape only the checked window. Transposing integer pixels is reversible
    // for all three quarter turns, even when a line straddles two image tiles.
    private static ScanInkSeparation.Result QuarterTurn(Color[] pixels,int w,int h,Rect grid,
        TextLine row, bool jpeg, CancellationToken token, bool verifyMargin, double angle, ref ScanTextFragment? fragment)
    {
        var axes = new TextAxes(angle);
        int width = Math.Abs(angle)==90 ? h : w;
        int height = Math.Abs(angle)==90 ? w : h;
        int Index(int u, int v) => angle switch
        {
            90 => u*w+(w-1-v),
            -90 => (h-1-u)*w+v,
            _ => (h-1-v)*w+(w-1-u)
        };
        var aligned = new Color[pixels.Length];
        for (int y=0; y<height; y++)
        {
            if ((y & 31)==0) token.ThrowIfCancellationRequested();
            for (int x=0; x<width; x++) aligned[y*width+x]=pixels[Index(x,y)];
        }
        var flat=ScanInkSeparation.Analyze(aligned,width,height,axes.Align(grid),row.Map(axes.Align),
            jpeg,token,verifyMargin);
        if (!(flat.UprightScore <= (row.Confidence>=.94 && row.Text.Length>=3 ? .165 : .12)))
            throw Restricted("无法核对旋转文字的完整字形");

        if (fragment != null)
            (flat, fragment) = fragment.IsolateRotated(flat, axes, aligned, jpeg, token);
        var input=flat.Map;
        var mask=new byte[pixels.Length];
        var rgb=input.IsSolid && input.RuleColors==null ? null : new byte[pixels.Length*3];
        for (int y=0; y<height; y++)
        {
            if ((y & 31)==0) token.ThrowIfCancellationRequested();
            for (int x=0; x<width; x++)
            {
                var dst=Index(x,y);
                mask[dst]=input.Mask[y*width+x];
                if (rgb==null) continue;
                var c=input.At(x,y);
                rgb[3*dst]=c.R; rgb[3*dst+1]=c.G; rgb[3*dst+2]=c.B;
            }
        }
        var paper=input.TL;
        var map=new ScanRestoration(grid,w,h,mask,paper,paper,paper,paper){RestoredRgb=rgb, HasShadow=input.HasShadow};
        return flat with
        {
            Map=map, AlignedInk=flat.Ink, Ink=axes.Project(flat.Ink),
            GuardedInk=flat.GuardedInk.Select(axes.Project).ToArray()
        };
    }

    private static PdfTextBox PlaceRotated(PdfTextBox local, Rect ink, Rect paint, double angle, Rect page)
    {
        var axes = new TextAxes(angle);
        var frame = axes.Project(new Rect(ink.Left-paint.Left,ink.Top-paint.Top,local.Width,local.Height));
        var fitted = local with { X=frame.Left, Y=frame.Top, Rotation=angle };
        var bounds = page;
        bounds.Inflate(.05,.05);
        if (!bounds.Contains(fitted.Bounds))
            throw Restricted("旋转文字的边框超出本页");
        return fitted;
    }
}
