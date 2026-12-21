using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Input;

namespace InkboardPdfStudio.Tests.Editor.Ink;

// Opt-in evaluation of saved ISF/JSON, optionally producing a separate comparison copy. No user file is shipped with the tests.
// Reuses the saved pressures unchanged so the comparison isolates geometry.
internal static class RemotePenPathStudy
{
    internal static int Run()
    {
        var source = Environment.GetEnvironmentVariable("INKBOARD_TEST_PEN_PDF")
            ?? throw new ArgumentException("Set INKBOARD_TEST_PEN_PDF to an editable Inkboard PDF.");
        var page = new PdfHandwritingPersistenceService().LoadEditableState(source)
            .Pages.First(p => p.Strokes.Count > 0);
        var raw = page.Strokes.Where(s => s.Tool == EditorToolKind.Pen && s.Points.Count > 0)
            .Select(s => new Stroke(new StylusPointCollection(s.Points.Select(p =>
                new StylusPoint(p.X,p.Y,(float)p.Pressure))), new DrawingAttributes
                { Color=s.Color, Width=s.Thickness, Height=s.Thickness, FitToCurve=s.SmoothLines })).ToArray();
        if (raw.Length == 0) throw new ArgumentException("No freehand strokes.");
        var committed = raw.Select(s=>s.Clone()).ToArray();
        var live = raw.Select(s=>s.Clone()).ToArray();
        int changed = 0;
        for (int j=0; j<raw.Length; j++)
        {
            var filter = new RemoteInkPath.Preview();
            if (RemoteInkPath.Apply(committed[j])) changed++;
            var combined = raw[j].Clone();
            var reference = raw[j].Clone();
            InkPressureSmoothing.Apply(reference,responsive:true);
            RemoteInkPath.Apply(reference);
            RemoteInkPath.Apply(combined,includePressure:true);
            TestAssert.True(combined.StylusPoints.SequenceEqual(reference.StylusPoints),
                "Combined publication changed a pressure or coordinate.");
            var points = live[j].StylusPoints;
            for (int i=0; i<points.Count; i++)
            {
                var p=points[i];
                var q=filter.Push(new Point(p.X,p.Y));
                p.X=q.X; p.Y=q.Y;
                points[i]=p;
                TestAssert.Equal(raw[j].StylusPoints[i].PressureFactor, committed[j].StylusPoints[i].PressureFactor);
            }
            TestAssert.Equal(raw[j].StylusPoints.Count,committed[j].StylusPoints.Count);
            TestAssert.Equal(raw[j].StylusPoints[0],committed[j].StylusPoints[0]);
            TestAssert.Equal(raw[j].StylusPoints[^1],committed[j].StylusPoints[^1]);
        }
        Console.WriteLine($"Strokes={raw.Length}, adjusted={changed}, points={raw.Sum(s=>s.StylusPoints.Count)}; all pressures and endpoints retained.");
        if (Environment.GetEnvironmentVariable("INKBOARD_TEST_PEN_COPY") is { Length: > 0 } copy)
            WriteComparisonCopy(source,copy,committed);
        var output = Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES");
        var groups = (Environment.GetEnvironmentVariable("INKBOARD_TEST_PEN_GROUPS") ?? "")
            .Split(';',StringSplitOptions.RemoveEmptyEntries);
        var all = Enumerable.Range(0,raw.Length).ToArray();
        foreach(var group in groups.Append("all"))
        {
            var range = group.Split('-');
            var idx = group == "all" ? all :
                Enumerable.Range(int.Parse(range[0]),int.Parse(range[^1])-int.Parse(range[0])+1).ToArray();
            foreach(var (name,strokes) in new[]{("saved",raw),("live",live),("new",committed)})
            {
                double angles=0, arc=0, shift=0;
                int turns=0, kinks=0, axis=0, same=0, total=0;
                foreach(var j in idx)
                {
                    Vector? last=null;
                    var sp=strokes[j].StylusPoints;
                    for(int i=1;i<sp.Count;i++)
                    {
                        var a = new Point(sp[i].X,sp[i].Y);
                        var original=raw[j].StylusPoints[i];
                        shift=Math.Max(shift,(a-new Point(original.X,original.Y)).Length);
                        var v=a-new Point(sp[i-1].X,sp[i-1].Y);
                        total++;
                        if (v.LengthSquared < 1e-12) { same++; continue; }
                        if (Math.Abs(v.X)<1e-6 || Math.Abs(v.Y)<1e-6) axis++;
                        arc+=v.Length;
                        if(last.HasValue)
                        {
                            double angle=Math.Abs(Vector.AngleBetween(v,last.Value));
                            if (angle>=44.999) kinks++;
                            turns++;
                            angles+=angle*angle;
                        }
                        last=v;
                    }
                }
                Console.WriteLine($"{group} {name} directionRMS={Math.Sqrt(angles/Math.Max(1,turns)):F3} deg, turns>=45={kinks}/{turns}, length={arc:F2}, shiftMax={shift:F4}, same={same}/{total}, axis={axis}");
            }
            if (!string.IsNullOrWhiteSpace(output))
            {
                Directory.CreateDirectory(output);
                Draw(Path.Combine(output,$"path-{group}.png"),idx,raw,live,committed);
            }
        }
        var timings = new List<double>();
        for(int round=0;round<24;round++)
        {
            foreach (var s in raw)
            {
                var sample=s.Clone();
                long tick=Stopwatch.GetTimestamp();
                RemoteInkPath.Apply(sample);
                if (round>=4) timings.Add(Stopwatch.GetElapsedTime(tick).TotalMilliseconds);
            }
        }
        Console.WriteLine("Path correction only " + PenSessionTrace.Stats(timings));
        return 0;
    }

    private static void WriteComparisonCopy(string source, string destination, Stroke[] corrected)
    {
        // Never reuse the source document or replace any existing output. This
        // fixture is intentionally limited to one simple unlayered stylus page.
        var store = new PdfHandwritingPersistenceService();
        var input = store.LoadEditableState(source);
        var page = input.Pages.Single();
        if (!destination.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ||
            input.Layers is { Count: > 0 } || page.Strokes.Count != corrected.Length ||
            page.Strokes.Any(s => s.Tool != EditorToolKind.Pen || s.Points.Count == 0))
            throw new ArgumentException("Comparison copy requires a single pen-only page and a new PDF path.");
        var strokes = page.Strokes.Select((s, i) =>
        {
            var path = corrected[i].StylusPoints;
            TestAssert.Equal(s.Points.Count,path.Count);
            return s with { Points = s.Points.Select((p, n) => p with { X = path[n].X, Y = path[n].Y }).ToArray() };
        }).ToArray();
        // The original ISF encodes the uncorrected points. Rebuild the editable
        // stroke from the same pressure, color, width and timestamps instead.
        var updated = page with { Strokes = strokes, SerializedInk = null,
            SerializedInkPointCount = 0, SerializedInkStrokeCount = 0 };
        File.Copy(source, destination, overwrite:false);
        store.SaveEditableState(destination, input with { Pages = [updated] });
        var reread = store.LoadEditableState(destination).Pages.Single();
        TestAssert.Equal(strokes.Length,reread.Strokes.Count);
        for (int i=0; i<strokes.Length; i++)
        {
            var expected = strokes[i];
            var actual = reread.Strokes[i];
            TestAssert.Equal(expected with { Points = actual.Points },actual);
            TestAssert.True(expected.Points.SequenceEqual(actual.Points));
        }
        Console.WriteLine("PASS editable comparison copy, every coordinate, pressure, timestamp and style verified.");
    }

    private static void Draw(string path,int[] idx, Stroke[] raw,Stroke[] live,Stroke[] after)
    {
        var box=Rect.Empty;
        foreach (var i in idx) box.Union(raw[i].GetBounds());
        const int w=1420;
        double z=Math.Min((w-110)/box.Width, 420/box.Height);
        var height=(int)Math.Ceiling(box.Height*z)+95;
        var visual = new DrawingVisual();
        using (var dc=visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White,null,new Rect(0,0,w,3*height));
            var rows=new[]{("原始笔迹",raw),("实时预览的坐标处理",live),("新版收笔",after)};
            for(int j=0;j<3;j++)
            {
                var (label,strokes)=rows[j];
                var text=new FormattedText(label,CultureInfo.GetCultureInfo("zh-CN"),
                    FlowDirection.LeftToRight,new Typeface("Microsoft YaHei UI"),23,
                    new SolidColorBrush(j==0?Color.FromRgb(60,74,100):Color.FromRgb(0,106,78)),1);
                int y=j*height;
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(242,246,248)),null,new Rect(0,y,w,48));
                dc.DrawText(text,new Point(30,y+8));
                dc.PushTransform(new MatrixTransform(z,0,0,z,55-box.X*z,y+70-box.Y*z));
                foreach(var i in idx) strokes[i].Draw(dc);
                dc.Pop();
            }
        }
        var image=new RenderTargetBitmap(w,height*3,96,96,PixelFormats.Pbgra32);
        image.Render(visual);
        var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var file=File.Create(path);
        encoder.Save(file);
    }
}
